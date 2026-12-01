//go:build !windows

package main

// Not Windows: Roblox doesn't run here. With RHYOLITELOADER_FAKE_PROCS set, pretend processes exist
// so the Launched tab can be tested.

import (
	"fmt"
	"math"
	"os"
	"os/exec"
	"runtime"
	"sync"
	"time"
)

var (
	fakeLock  sync.Mutex
	fakeProcs []Proc
	fakeOn    = os.Getenv("RHYOLITELOADER_FAKE_PROCS") != ""
)

func init() {
	if fakeOn {
		fakeProcs = []Proc{
			{PID: 4242, Started: time.Now().Add(-115 * time.Second).UnixMilli(), RAM: 1800 << 20, CPU: 2.2, UserID: 9308567322, Name: "IXPureXSadness", Display: "IXPureSadness", PlaceID: 72858262610964, Game: "Tap Simulator REBORN"},
			{PID: 4343, Started: time.Now().Add(-600 * time.Second).UnixMilli(), RAM: 937 << 20, CPU: 0.9, UserID: 11117216138, Name: "pollutedbot", Display: "pollutedbot"},
		}
	}
}

func hiddenCmd(name string, args ...string) *exec.Cmd { return exec.Command(name, args...) }

func noteLaunched() {
	fakeLock.Lock()
	defer fakeLock.Unlock()
	if fakeOn {
		fakeProcs = append(fakeProcs, Proc{PID: uint32(5000 + len(fakeProcs)), Started: time.Now().UnixMilli(), RAM: 900 << 20, CPU: 12})
	}
}

func listProcesses() []Proc {
	fakeLock.Lock()
	defer fakeLock.Unlock()
	out := append([]Proc{}, fakeProcs...)
	for i := range out {
		out[i].CoreCount = 8
	}
	return out
}

func limitProcess(req LimitRequest) (string, error) {
	pid, ramMB, cpuPct := req.PID, req.RAM, req.CPU
	fakeLock.Lock()
	defer fakeLock.Unlock()
	for i := range fakeProcs {
		if fakeProcs[i].PID == pid {
			fakeProcs[i].RAMLimit, fakeProcs[i].CPULimit = ramMB, cpuPct
			fakeProcs[i].CPUMode, fakeProcs[i].Cores, fakeProcs[i].Priority = req.Mode, req.Cores, req.Priority
			if req.Mode == "auto" {
				go setAutoCPU(pid, cpuPct, 8, len(req.Cores) > 0)
			} else {
				go setAutoCPU(pid, 0, 0, false)
			}
			return "", nil
		}
	}
	return "", fmt.Errorf("that isn't a Roblox process")
}

func trimProcess(pid uint32) (uint64, uint64, error) {
	fakeLock.Lock()
	defer fakeLock.Unlock()
	for i := range fakeProcs {
		if fakeProcs[i].PID == pid {
			before := fakeProcs[i].RAM
			fakeProcs[i].RAM = before / 4
			return before, fakeProcs[i].RAM, nil
		}
	}
	return 0, 0, fmt.Errorf("that isn't a Roblox process")
}

func killProcess(pid uint32) error {
	fakeLock.Lock()
	defer fakeLock.Unlock()
	for i, p := range fakeProcs {
		if p.PID == pid {
			fakeProcs = append(fakeProcs[:i], fakeProcs[i+1:]...)
			return nil
		}
	}
	return fmt.Errorf("that isn't a Roblox process")
}

func closeAllRoblox() {
	fakeLock.Lock()
	fakeProcs = nil
	fakeLock.Unlock()
	if !fakeOn {
		exec.Command("pkill", "-f", "RobloxPlayer").Run()
	}
}

func isRoblox(pid uint32) bool {
	fakeLock.Lock()
	defer fakeLock.Unlock()
	for _, p := range fakeProcs {
		if p.PID == pid {
			return true
		}
	}
	return false
}

func trimTo(pid uint32, targetMB int) (uint64, uint64, error) { return trimProcess(pid) }
func setCPUClean(pid uint32, on bool)                         {}

// the account of a pretend process (tests)
func fakeUser(pid uint32) int64 {
	for _, p := range listProcesses() {
		if p.PID == pid {
			return p.UserID
		}
	}
	return 0
}

// pretend CPU time: a test process uses fakeCPU % of the machine, less with fewer cores / FPS
var fakeCPUTime = map[uint32]float64{}
var fakeCores = map[uint32]int{}

func processCPUTime(pid uint32) (uint64, bool) {
	fakeLock.Lock()
	defer fakeLock.Unlock()
	for _, p := range fakeProcs {
		if p.PID == pid {
			use := p.CPU
			if _, fps, on := autoCPUOf(pid); on && fps > 0 {
				use = use * (0.15 + 0.85*float64(fps)/60) // CPU follows the frame rate
			}
			if n := fakeCores[pid]; n > 0 {
				use = math.Min(use, float64(n)*100/float64(runtime.NumCPU()))
			}
			fakeCPUTime[pid] += use / 100 * float64(runtime.NumCPU()) * 1e7
			return uint64(fakeCPUTime[pid]), true
		}
	}
	return 0, false
}

func setCoreCount(pid uint32, n int) {
	fakeLock.Lock()
	fakeCores[pid] = n
	fakeLock.Unlock()
}
