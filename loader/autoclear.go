package main

// Auto clear (on a Launched card): every N seconds, trim a Roblox's RAM down to a target (or as far
// as possible), and the CPU cleaner (Windows' power-saving mode and a lower priority for it).

import (
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"sync"
	"time"
)

type autoClearSet struct {
	Every  int  `json:"every"`  // seconds; 0 = off
	Target int  `json:"target"` // MB to clear down to; 0 = as low as it goes
	CPU    bool `json:"cpu"`    // CPU cleaner
	last   time.Time
	note   string
}

var autoClear = struct {
	sync.Mutex
	m map[uint32]*autoClearSet
}{m: map[uint32]*autoClearSet{}}

func autoClearFor(pid uint32) (every, target int, cpu bool, note string) {
	autoClear.Lock()
	defer autoClear.Unlock()
	if a := autoClear.m[pid]; a != nil {
		return a.Every, a.Target, a.CPU, a.note
	}
	return 0, 0, false, ""
}

func mb(b uint64) string {
	if b >= 1<<30 {
		return fmt.Sprintf("%.1f GB", float64(b)/(1<<30))
	}
	return fmt.Sprintf("%d MB", b>>20)
}

func watchAutoClear() {
	for {
		time.Sleep(time.Second)
		alive := map[uint32]bool{}
		for pid := range robloxStarts() {
			alive[pid] = true
		}
		type job struct {
			pid    uint32
			target int
		}
		var jobs []job
		autoClear.Lock()
		for pid, a := range autoClear.m {
			if !alive[pid] {
				delete(autoClear.m, pid)
				continue
			}
			if a.Every > 0 && time.Since(a.last) >= time.Duration(a.Every)*time.Second {
				a.last = time.Now()
				jobs = append(jobs, job{pid, a.Target})
			}
		}
		autoClear.Unlock()
		for _, j := range jobs {
			before, after, err := trimTo(j.pid, j.target)
			note := ""
			if err != nil {
				note = err.Error()
			} else if before > after {
				note = fmt.Sprintf("Cleared %s → %s at %s", mb(before), mb(after), time.Now().Format("15:04:05"))
				if before-after >= 20<<20 { // a real drop, not a few MB
					go alertCleared(j.pid, before, after)
				}
			} else {
				note = fmt.Sprintf("Already at %s (%s)", mb(after), time.Now().Format("15:04:05"))
			}
			autoClear.Lock()
			if a := autoClear.m[j.pid]; a != nil {
				a.note = note
			}
			autoClear.Unlock()
		}
	}
}

// POST /roblox/autoclear {pid, every, target, cpu}
func serveAutoClear(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PID    uint32 `json:"pid"`
		Every  int    `json:"every"`
		Target int    `json:"target"`
		CPU    bool   `json:"cpu"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	if !isRoblox(body.PID) {
		http.Error(w, "that isn't a Roblox process", http.StatusBadRequest)
		return
	}
	if body.Every < 0 || body.Every > 3600 || body.Target < 0 || body.Target > 64000 {
		http.Error(w, "out of range", http.StatusBadRequest)
		return
	}
	if body.Every > 0 && body.Every < 5 {
		body.Every = 5
	}
	autoClear.Lock()
	a := autoClear.m[body.PID]
	if a == nil {
		a = &autoClearSet{}
		autoClear.m[body.PID] = a
	}
	cpuChanged := a.CPU != body.CPU
	a.Every, a.Target, a.CPU = body.Every, body.Target, body.CPU
	if a.Every == 0 {
		a.note = ""
	} else {
		a.last = time.Time{} // clear now, then on the interval
	}
	autoClear.Unlock()
	if cpuChanged {
		setCPUClean(body.PID, body.CPU)
	}
	rememberFor(body.PID, func(s *InstanceSettings) { s.Every, s.Target, s.CPUClean = body.Every, body.Target, body.CPU })
	w.WriteHeader(http.StatusNoContent)
}
