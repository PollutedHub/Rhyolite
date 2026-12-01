package main

// Alerts for the app's notifications: an instance going over its RAM / CPU limit, settling back
// under it, and auto clear freeing RAM. The app shows them (each kind can be turned off in
// Options > App settings).

import (
	"encoding/json"
	"fmt"
	"runtime"
	"sync"
	"time"
)

type alertState struct {
	overRAM, overCPU   bool
	ramSince, cpuSince time.Time // how long it's been over (or back under)
	lastCPU            uint64
	lastAt             time.Time
	cpu                float64
	lastCleared        time.Time
}

var alerts = struct {
	sync.Mutex
	m map[uint32]*alertState
}{m: map[uint32]*alertState{}}

func sendAlert(kind, title, text string) {
	if theHub == nil {
		return
	}
	b, _ := json.Marshal(map[string]any{"type": "alert", "kind": kind, "title": title, "text": text})
	theHub.mu.Lock()
	theHub.broadcast(b)
	theHub.mu.Unlock()
}

// the name an instance shows as
func instanceName(p Proc) string {
	switch {
	case p.Display != "":
		return p.Display
	case p.Name != "":
		return p.Name
	}
	return fmt.Sprintf("Roblox %d", p.PID)
}

// called by auto clear after it freed RAM (at most one alert every 2 minutes per instance)
func alertCleared(pid uint32, before, after uint64) {
	alerts.Lock()
	a := alerts.m[pid]
	if a == nil {
		a = &alertState{}
		alerts.m[pid] = a
	}
	if time.Since(a.lastCleared) < 2*time.Minute {
		alerts.Unlock()
		return
	}
	a.lastCleared = time.Now()
	alerts.Unlock()
	name := fmt.Sprintf("Roblox %d", pid)
	for _, p := range listProcesses() {
		if p.PID == pid {
			fillNames(&p)
			name = instanceName(p)
		}
	}
	sendAlert("cleared", "RAM cleared · "+name, fmt.Sprintf("%s → %s", mb(before), mb(after)))
}

func fillNames(p *Proc) {
	if p.UserID != 0 && (p.Name == "" || p.Display == "") {
		_, player, display := bridgeInfo(p.UserID)
		if p.Name == "" {
			p.Name = player
		}
		if p.Display == "" {
			p.Display = display
		}
	}
}

func watchAlerts() {
	for {
		time.Sleep(2 * time.Second)
		procs := listProcesses()
		alive := map[uint32]bool{}
		for _, p := range procs {
			alive[p.PID] = true
			if p.RAMLimit <= 0 && p.CPULimit <= 0 {
				continue
			}
			fillNames(&p)
			name := instanceName(p)
			total, ok := processCPUTime(p.PID)
			alerts.Lock()
			a := alerts.m[p.PID]
			if a == nil {
				a = &alertState{}
				alerts.m[p.PID] = a
			}
			now := time.Now()
			if ok && !a.lastAt.IsZero() && total >= a.lastCPU {
				use := float64(total-a.lastCPU) / 1e7 / now.Sub(a.lastAt).Seconds() / float64(runtime.NumCPU()) * 100
				if a.cpu == 0 {
					a.cpu = use
				} else {
					a.cpu = a.cpu*0.6 + use*0.4
				}
			}
			a.lastCPU, a.lastAt = total, now
			var msgs [][3]string
			// RAM: over its limit for 4 s; back under for 10 s
			if p.RAMLimit > 0 {
				over := float64(p.RAM) > float64(p.RAMLimit)*1.05*(1<<20)
				if over != a.overRAM {
					if a.ramSince.IsZero() {
						a.ramSince = now
					}
					wait := 4 * time.Second
					if !over {
						wait = 10 * time.Second
					}
					if now.Sub(a.ramSince) >= wait {
						a.overRAM, a.ramSince = over, time.Time{}
						if over {
							msgs = append(msgs, [3]string{"limit", "Over RAM limit · " + name, fmt.Sprintf("%s (limit %d MB)", mb(p.RAM), p.RAMLimit)})
						} else {
							msgs = append(msgs, [3]string{"normal", "RAM back under limit · " + name, fmt.Sprintf("%s (limit %d MB)", mb(p.RAM), p.RAMLimit)})
						}
					}
				} else {
					a.ramSince = time.Time{}
				}
			}
			// CPU: well over its % for 6 s; back under for 10 s
			if p.CPULimit > 0 && a.cpu > 0 {
				over := a.cpu > float64(p.CPULimit)*1.25+0.5
				if !over && a.overCPU && a.cpu > float64(p.CPULimit)*1.05 {
					over = true // not settled yet
				}
				if over != a.overCPU {
					if a.cpuSince.IsZero() {
						a.cpuSince = now
					}
					wait := 6 * time.Second
					if !over {
						wait = 10 * time.Second
					}
					if now.Sub(a.cpuSince) >= wait {
						a.overCPU, a.cpuSince = over, time.Time{}
						if over {
							msgs = append(msgs, [3]string{"limit", "Over CPU limit · " + name, fmt.Sprintf("%.1f%% (limit %d%%)", a.cpu, p.CPULimit)})
						} else {
							msgs = append(msgs, [3]string{"normal", "CPU settled · " + name, fmt.Sprintf("%.1f%% (limit %d%%)", a.cpu, p.CPULimit)})
						}
					}
				} else {
					a.cpuSince = time.Time{}
				}
			}
			alerts.Unlock()
			for _, m := range msgs {
				sendAlert(m[0], m[1], m[2])
			}
		}
		alerts.Lock()
		for pid := range alerts.m {
			if !alive[pid] {
				delete(alerts.m, pid)
			}
		}
		alerts.Unlock()
	}
}
