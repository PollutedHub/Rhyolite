package main

// Headless client: a Roblox started from the app with "Headless client" on runs without being shown
// and with as little load as possible:
//   - its window is hidden (nothing drawn on screen, not on the taskbar)
//   - Windows runs it at idle priority in power-saving mode, and its RAM is trimmed regularly
//   - when the bridge runs in it: 3D rendering off, 5 FPS, lowest graphics, no sound
// Roblox can't run with no window or GPU at all, but this gets it close to nothing.
// The Launched page shows it, with a button to bring the window back.

import (
	"encoding/json"
	"io"
	"net/http"
	"sync"
	"time"
)

type headlessProc struct {
	since    time.Time
	user     int64
	trimmed  time.Time
	lowPower bool
	hidden   []uintptr        // windows hidden, shown again if it's made visible
	told     map[*WSConn]bool // bridges in it that were told to stop rendering
}

var headless struct {
	sync.Mutex
	procs   map[uint32]*headlessProc
	pending time.Time // a headless launch waiting for its Roblox to start
}

func isHeadless(pid uint32) bool {
	headless.Lock()
	defer headless.Unlock()
	_, ok := headless.procs[pid]
	return ok
}

// called when the app launches Roblox with "Headless client" on
func noteHeadlessLaunch() {
	headless.Lock()
	headless.pending = time.Now()
	headless.Unlock()
	coverNote("headless launch: waiting for its Roblox to start")
}

func headlessActive() bool {
	headless.Lock()
	defer headless.Unlock()
	return len(headless.procs) > 0 || !headless.pending.IsZero()
}

func tickHeadless(starts map[uint32]int64) {
	headless.Lock()
	if headless.procs == nil {
		headless.procs = map[uint32]*headlessProc{}
	}
	now := time.Now()
	// the launch's Roblox: one that started after it
	if !headless.pending.IsZero() {
		if now.Sub(headless.pending) > 60*time.Second {
			coverNote("headless: no new Roblox started (if Roblox was already open, the game joined that one instead)")
			headless.pending = time.Time{}
		} else {
			for pid, started := range starts {
				if _, ok := headless.procs[pid]; !ok && started >= headless.pending.UnixMilli()-3000 {
					headless.procs[pid] = &headlessProc{since: now, told: map[*WSConn]bool{}}
					headless.pending = time.Time{}
					coverNote("headless: Roblox %d", pid)
					break
				}
			}
		}
	}
	for pid := range headless.procs {
		if _, ok := starts[pid]; !ok {
			delete(headless.procs, pid)
		}
	}
	type job struct {
		pid     uint32
		started int64
		p       *headlessProc
	}
	var jobs []job
	for pid, p := range headless.procs {
		jobs = append(jobs, job{pid, starts[pid], p})
	}
	headless.Unlock()

	for _, j := range jobs {
		// keep its windows hidden (Roblox opens its main window a few seconds after starting)
		hidden := hideWindowsOf(j.pid)
		headless.Lock()
		j.p.hidden = append(j.p.hidden, hidden...)
		first := !j.p.lowPower
		j.p.lowPower = true
		trim := now.Sub(j.p.trimmed) > 30*time.Second
		if trim {
			j.p.trimmed = now
		}
		if j.p.user == 0 {
			j.p.user = userForProcess(j.pid, j.started)
		}
		user := j.p.user
		headless.Unlock()
		if first {
			setLowPower(j.pid, true)
		}
		if trim && now.Sub(j.p.since) > 20*time.Second {
			trimProcess(j.pid)
		}
		if user != 0 {
			tellBridges(j.p, user, true)
		}
	}
}

// tells the bridge(s) running in that Roblox (same account, this PC) to stop / start rendering
func tellBridges(p *headlessProc, user int64, on bool) {
	if theHub == nil {
		return
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	msg := []byte(`{"type":"headless","on":false}`)
	if on {
		msg = []byte(`{"type":"headless","on":true}`)
	}
	for c, d := range theHub.devices {
		if d.UserID != user || d.Remote {
			continue
		}
		headless.Lock()
		done := p.told[c]
		if on {
			p.told[c] = true
		}
		headless.Unlock()
		if on && done {
			continue
		}
		c.WriteText(msg)
	}
}

// POST /roblox/headless {pid, on}: make a running Roblox headless, or bring its window back
func serveHeadless(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PID uint32 `json:"pid"`
		On  bool   `json:"on"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	if !isRoblox(body.PID) {
		http.Error(w, "that isn't a Roblox process", http.StatusBadRequest)
		return
	}
	headless.Lock()
	if headless.procs == nil {
		headless.procs = map[uint32]*headlessProc{}
	}
	p := headless.procs[body.PID]
	if body.On && p == nil {
		headless.procs[body.PID] = &headlessProc{since: time.Now(), told: map[*WSConn]bool{}}
	}
	if !body.On && p != nil {
		delete(headless.procs, body.PID)
	}
	headless.Unlock()
	if !body.On && p != nil {
		showWindows(p.hidden)
		setLowPower(body.PID, false)
		if p.user != 0 {
			tellBridges(p, p.user, false)
		}
	}
	w.WriteHeader(http.StatusNoContent)
}
