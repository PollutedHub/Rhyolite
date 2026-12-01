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
	"os"
	"path/filepath"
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
	loaded  bool
}

// Headless Roblox are saved, so after the app updates / restarts it still knows which ones are
// hidden (and which windows), and can show them again
type savedHeadless struct {
	Started int64     `json:"started"`
	User    int64     `json:"user"`
	Hidden  []uintptr `json:"hidden"`
}

func headlessPath() string { return filepath.Join(filepath.Dir(dataPath()), "headless.json") }

// (headless locked)
func loadHeadless() {
	if headless.loaded {
		return
	}
	headless.loaded = true
	if headless.procs == nil {
		headless.procs = map[uint32]*headlessProc{}
	}
	var saved map[uint32]savedHeadless
	data, err := os.ReadFile(headlessPath())
	if err != nil || json.Unmarshal(data, &saved) != nil {
		return
	}
	starts := robloxStarts()
	for pid, s := range saved {
		// the same Roblox still running (a pid can be reused by a newer process)
		if started, ok := starts[pid]; ok && (s.Started == 0 || absDiff(started, s.Started) < 2000) {
			headless.procs[pid] = &headlessProc{since: time.Now().Add(-time.Minute), user: s.User, hidden: s.Hidden, told: map[*WSConn]bool{}, trimmed: time.Now()}
			coverNote("headless: still hidden from before the restart: Roblox %d", pid)
		}
	}
}

func absDiff(a, b int64) int64 {
	if a > b {
		return a - b
	}
	return b - a
}

// (headless locked)
func saveHeadless() {
	starts := map[uint32]int64{}
	if len(headless.procs) > 0 {
		starts = robloxStarts()
	}
	out := map[uint32]savedHeadless{}
	for pid, p := range headless.procs {
		out[pid] = savedHeadless{Started: starts[pid], User: p.user, Hidden: p.hidden}
	}
	data, _ := json.Marshal(out)
	os.WriteFile(headlessPath(), data, 0o644)
}

func isHeadless(pid uint32) bool {
	headless.Lock()
	defer headless.Unlock()
	loadHeadless()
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
	loadHeadless()
	return len(headless.procs) > 0 || !headless.pending.IsZero()
}

func tickHeadless(starts map[uint32]int64) {
	headless.Lock()
	loadHeadless()
	before := len(headless.procs)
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
			before = -1
		}
	}
	if before != len(headless.procs) {
		saveHeadless()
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
		changed := false
		for _, h := range hidden {
			if !containsWin(j.p.hidden, h) {
				j.p.hidden = append(j.p.hidden, h)
				changed = true
			}
		}
		first := !j.p.lowPower
		j.p.lowPower = true
		trim := now.Sub(j.p.trimmed) > 30*time.Second
		if trim {
			j.p.trimmed = now
		}
		if j.p.user == 0 {
			j.p.user = userForProcess(j.pid, j.started)
			changed = changed || j.p.user != 0
		}
		user := j.p.user
		if changed {
			saveHeadless()
		}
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

func containsWin(list []uintptr, h uintptr) bool {
	for _, x := range list {
		if x == h {
			return true
		}
	}
	return false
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
	loadHeadless()
	p := headless.procs[body.PID]
	if body.On && p == nil {
		headless.procs[body.PID] = &headlessProc{since: time.Now(), told: map[*WSConn]bool{}}
	}
	if !body.On {
		delete(headless.procs, body.PID)
	}
	saveHeadless()
	headless.Unlock()
	if !body.On {
		// its saved windows, and its game window even if the app lost track of it
		if p != nil {
			showWindows(p.hidden)
		}
		showWindows(gameWindowsOf(body.PID))
		setLowPower(body.PID, false)
		if p == nil {
			p = &headlessProc{told: map[*WSConn]bool{}}
		}
		user := p.user
		if user == 0 {
			user = accountOf(body.PID)
		}
		if user != 0 {
			tellBridges(p, user, false)
		}
	}
	w.WriteHeader(http.StatusNoContent)
}
