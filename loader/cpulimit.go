package main

// CPU limiter, Auto mode: instead of a fixed rule, it watches how much CPU each limited Roblox
// really uses every second and steers it to the % you set:
//   - with the bridge running in that Roblox (and an executor that can cap FPS) it lowers or raises
//     the FPS: Roblox's CPU use follows its frame rate, so this is the cheapest way to cut it, with
//     no stutter (frames just come a bit less often)
//   - otherwise, or when the FPS is already at its lowest, it gives Roblox fewer or more CPU cores
// Nothing is ever paused, so there are no freezes like a hard cap has.

import (
	"math"
	"runtime"
	"strconv"
	"sync"
	"time"
)

type autoCPU struct {
	target   float64 // % of the whole CPU
	coresMax int     // cores it may get at most (the ones you picked, or all)
	cores    int     // cores it has now
	fixed    bool    // you picked the cores: only the FPS is steered
	fps      int     // FPS cap sent to the bridge (0 = none)
	lean     bool    // FPS at its lowest and still over: 3D off + lowest graphics too
	lastCPU  uint64  // process CPU time (100 ns) at lastAt
	lastAt   time.Time
	smooth   float64 // averaged CPU %
	over     int     // seconds in a row over / under the target
	under    int
	bridgeAt map[*WSConn]string // what each bridge was last sent
}

var autoCPUs = struct {
	sync.Mutex
	m map[uint32]*autoCPU
}{m: map[uint32]*autoCPU{}}

// called by limitProcess: starts / changes / stops Auto for that Roblox
func setAutoCPU(pid uint32, target int, coresMax int, fixed bool) {
	autoCPUs.Lock()
	a := autoCPUs.m[pid]
	if target <= 0 || target >= 100 {
		delete(autoCPUs.m, pid)
		autoCPUs.Unlock()
		if a != nil {
			autoCPUs.Lock()
			a.lean = false
			autoCPUs.Unlock()
			sendCPUFps(pid, a, 0) // the FPS (and 3D) go back to normal
		}
		return
	}
	if a == nil {
		a = &autoCPU{bridgeAt: map[*WSConn]string{}}
		autoCPUs.m[pid] = a
		// start near where it needs to be, then steer from there
		a.cores = int(math.Ceil(float64(target)*float64(coresMax)/100)) + 1
	}
	if a.target != float64(target) {
		a.lean = false // a new limit: start again from the FPS
	}
	a.target, a.coresMax, a.fixed = float64(target), coresMax, fixed
	if a.cores > coresMax || fixed {
		a.cores = coresMax
	}
	if a.cores < 1 {
		a.cores = 1
	}
	a.over, a.under = 0, 0
	autoCPUs.Unlock()
	if !fixed {
		setCoreCount(pid, a.cores)
	}
}

func autoCPUOf(pid uint32) (cores, fps int, on bool) {
	autoCPUs.Lock()
	defer autoCPUs.Unlock()
	if a := autoCPUs.m[pid]; a != nil {
		return a.cores, a.fps, true
	}
	return 0, 0, false
}

func autoLean(pid uint32) bool {
	autoCPUs.Lock()
	defer autoCPUs.Unlock()
	a := autoCPUs.m[pid]
	return a != nil && a.lean
}

// the account whose bridge steers this Roblox: its own, or the only bridge on this computer
// (a Mac's Roblox app and its player both count as Roblox, so which one the bridge is in isn't
// always known)
func leverUser(pid uint32) int64 {
	if user := accountOf(pid); user != 0 {
		return user
	}
	if theHub == nil {
		return 0
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	var only int64
	for _, d := range theHub.devices {
		if d.Remote || d.UserID == 0 {
			continue
		}
		if only != 0 && only != d.UserID {
			return 0
		}
		only = d.UserID
	}
	return only
}

// why the FPS can't be steered: "" (it can), "bridge" (no bridge in it), "fpscap" (its executor
// can't cap FPS)
func leverState(pid uint32) string {
	user := leverUser(pid)
	if user == 0 || theHub == nil {
		return "bridge"
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	found := false
	for _, d := range theHub.devices {
		if d.UserID == user && !d.Remote {
			found = true
			if d.FpsCap {
				return ""
			}
		}
	}
	if found {
		return "fpscap"
	}
	return "bridge"
}

// can the CPU limiter cap this Roblox's FPS (a bridge with setfpscap in it)
func fpsLever(pid uint32) bool { return leverState(pid) == "" }

func sendCPUFps(pid uint32, a *autoCPU, fps int) {
	user := leverUser(pid)
	if user == 0 || theHub == nil {
		return
	}
	autoCPUs.Lock()
	lean := a.lean && fps != 0
	autoCPUs.Unlock()
	msg := `{"type":"cpulimit","fps":` + strconv.Itoa(fps) + `,"lean":` + strconv.FormatBool(lean) + `}`
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	for c, d := range theHub.devices {
		if d.UserID != user || d.Remote {
			continue
		}
		autoCPUs.Lock()
		last, seen := a.bridgeAt[c]
		send := !seen || last != msg
		if send {
			a.bridgeAt[c] = msg
		}
		autoCPUs.Unlock()
		if send {
			c.WriteText([]byte(msg))
		}
	}
}

func watchAutoCPU() {
	for {
		time.Sleep(time.Second)
		autoCPUs.Lock()
		pids := make([]uint32, 0, len(autoCPUs.m))
		for pid := range autoCPUs.m {
			pids = append(pids, pid)
		}
		autoCPUs.Unlock()
		for _, pid := range pids {
			stepAutoCPU(pid)
		}
	}
}

func stepAutoCPU(pid uint32) {
	total, ok := processCPUTime(pid)
	autoCPUs.Lock()
	a := autoCPUs.m[pid]
	if a == nil {
		autoCPUs.Unlock()
		return
	}
	if !ok {
		delete(autoCPUs.m, pid) // it closed
		autoCPUs.Unlock()
		return
	}
	now := time.Now()
	if a.lastAt.IsZero() || total < a.lastCPU {
		a.lastCPU, a.lastAt = total, now
		autoCPUs.Unlock()
		return
	}
	usage := float64(total-a.lastCPU) / 1e7 / now.Sub(a.lastAt).Seconds() / float64(runtime.NumCPU()) * 100
	a.lastCPU, a.lastAt = total, now
	if a.smooth == 0 {
		a.smooth = usage
	} else {
		a.smooth = a.smooth*0.5 + usage*0.5
	}
	use, target := a.smooth, a.target
	switch {
	case use > target*1.08:
		a.over++
		a.under = 0
	case use < target*0.8:
		a.under++
		a.over = 0
	default:
		a.over, a.under = 0, 0
	}
	fps, cores, fixed, coresMax := a.fps, a.cores, a.fixed, a.coresMax
	over, under := a.over, a.under
	autoCPUs.Unlock()

	lever := fpsLever(pid)
	// FPS cap: 0 = none (Roblox runs at its usual rate, about 60)
	newFps, newCores := fps, cores
	if lever {
		base := float64(fps)
		if fps == 0 {
			base = 60
		}
		// CPU use follows the frame rate: aim straight for the target, a step at a time
		ratio := math.Max(0.55, math.Min(1.35, target/math.Max(use, 0.1)))
		switch {
		case over > 0:
			newFps = int(math.Round(base * ratio))
		case under >= 2 && fps != 0:
			newFps = int(math.Round(base * ratio))
			if newFps >= 60 {
				newFps = 0 // back to normal: no cap needed
			}
		}
		if newFps != 0 && newFps < 5 {
			newFps = 5
		}
	}
	// cores: when there's no FPS to steer with, or it's already as low as it goes
	if !fixed {
		if over >= 2 && (!lever || newFps == 5) && cores > 1 {
			newCores = cores - 1
		}
		if under >= 3 && cores < coresMax && (!lever || newFps == 0) {
			newCores = cores + 1
		}
	}

	autoCPUs.Lock()
	if autoCPUs.m[pid] == a {
		if lever {
			a.fps = newFps
			// as few frames as it goes and still over for a while: 3D off and lowest graphics too
			if newFps == 5 && over >= 4 && newCores == cores {
				a.lean = true
			}
		}
		if newCores != cores {
			a.cores = newCores
			a.over, a.under = 0, 0
		}
	}
	autoCPUs.Unlock()
	if newCores != cores {
		setCoreCount(pid, newCores)
	}
	if lever {
		sendCPUFps(pid, a, newFps) // only sent when it changed (and once to a bridge that connects)
	}
}
