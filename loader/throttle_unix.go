//go:build !windows

package main

// Strict CPU cap on macOS / Linux: like Windows' hard cap, Roblox is paused for part of every 50 ms
// so it uses no more than its share (it can stutter at tight caps, as on Windows). The share it gets
// to run is steered by how much of the machine it really uses.
// Roblox is always resumed: when the cap is removed, when it changes, when the app quits, and when
// the app starts (in case it ever closed mid-pause).

import (
	"math"
	"os"
	"os/signal"
	"runtime"
	"sync"
	"syscall"
	"time"
)

var throttles = struct {
	sync.Mutex
	m map[uint32]chan struct{}
}{m: map[uint32]chan struct{}{}}

func init() {
	if fakeOn {
		return
	}
	// a Roblox left paused by an earlier run (if it ever stopped mid-pause) runs again
	go func() {
		for _, r := range robloxProcs() {
			syscall.Kill(int(r.pid), syscall.SIGCONT)
		}
	}()
	// quitting (Ctrl+C, logout...) resumes every Roblox first
	go func() {
		c := make(chan os.Signal, 1)
		signal.Notify(c, syscall.SIGINT, syscall.SIGTERM, syscall.SIGHUP)
		<-c
		releaseThrottles()
		os.Exit(0)
	}()
}

func releaseThrottles() {
	throttles.Lock()
	for pid, stop := range throttles.m {
		close(stop)
		delete(throttles.m, pid)
		syscall.Kill(int(pid), syscall.SIGCONT)
	}
	throttles.Unlock()
}

// sets (pct > 0) or removes (0) the strict cap
func setStrict(pid uint32, pct int) {
	throttles.Lock()
	if stop, ok := throttles.m[pid]; ok {
		close(stop)
		delete(throttles.m, pid)
	}
	if pct <= 0 || pct >= 100 {
		throttles.Unlock()
		syscall.Kill(int(pid), syscall.SIGCONT)
		return
	}
	stop := make(chan struct{})
	throttles.m[pid] = stop
	throttles.Unlock()
	go throttle(pid, float64(pct)/100, stop)
}

func strictOn(pid uint32) bool {
	throttles.Lock()
	defer throttles.Unlock()
	_, ok := throttles.m[pid]
	return ok
}

func throttle(pid uint32, target float64, stop chan struct{}) {
	debug := os.Getenv("RHYOLITELOADER_DEBUG_THROTTLE") != ""
	why := "stopped"
	defer func() {
		syscall.Kill(int(pid), syscall.SIGCONT)
		if debug {
			coverNote("throttle %d (%.2f) ended: %s", pid, target, why)
		}
	}()
	const period = 50 * time.Millisecond
	cpus := float64(runtime.NumCPU())
	share := 1.0   // part of each period it may run
	running := 0.0 // its real CPU use (fraction of the whole machine), averaged
	lastCPU, ok := processCPUTime(pid)
	if !ok {
		why = "not found at start"
		return
	}
	lastCheck := time.Now()
	for {
		run := time.Duration(float64(period) * share)
		syscall.Kill(int(pid), syscall.SIGCONT)
		select {
		case <-stop:
			return
		case <-time.After(run):
		}
		if share < 1 {
			if err := syscall.Kill(int(pid), syscall.SIGSTOP); err != nil {
				why = "pause failed: " + err.Error()
				return // it closed
			}
			select {
			case <-stop:
				return
			case <-time.After(period - run):
			}
		}
		// every half second: how much of the machine it really used, and steer the share to the target
		if since := time.Since(lastCheck); since >= 500*time.Millisecond {
			cpu, ok := processCPUTime(pid)
			if !ok {
				why = "not found"
				return
			}
			if cpu >= lastCPU {
				used := float64(cpu-lastCPU) / 1e7 / since.Seconds() / cpus
				if running == 0 {
					running = used
				} else {
					running = running*0.5 + used*0.5
				}
				if running > 0.001 {
					share *= math.Pow(target/running, 0.7)
				} else if share < 1 {
					share *= 1.2
				}
				if share > 1 {
					share = 1
				}
				if share < 0.04 {
					share = 0.04 // always a little time to run (network, sound)
				}
			}
			lastCPU, lastCheck = cpu, time.Now()
			if debug {
				coverNote("throttle %d: target %.3f used %.3f share %.3f", pid, target, running, share)
			}
		}
	}
}
