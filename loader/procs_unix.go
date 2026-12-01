//go:build !windows

package main

// Roblox processes on macOS (the Roblox app) and Linux (Sober, or Roblox under Wine).
// What these systems allow: see how much RAM / CPU each uses, close it, lower or raise its
// priority, cap its FPS through the bridge (CPU limiter Auto), and on Linux choose its CPU cores.
// Capping or clearing RAM is Windows-only.

import (
	"fmt"
	"os/exec"
	"runtime"
	"sync"
	"syscall"
	"time"
)

// one Roblox as the system reports it
type rawProc struct {
	pid     uint32
	started int64  // unix ms
	rss     uint64 // bytes
	cpu     uint64 // CPU time so far, 100 ns units
}

type unixLimit struct {
	CPU      int
	Mode     string
	Cores    []int
	Priority string
	Note     string
}

var (
	procLock   sync.Mutex
	cpuSamples = map[uint32][2]uint64{} // pid -> CPU time, unix ns
	uLimits    = map[uint32]*unixLimit{}
	cleaned    = map[uint32]bool{}
)

// nice values for the priority choices (raising above normal needs admin rights)
var niceFor = map[string]int{"idle": 19, "below": 10, "normal": 0, "above": -5, "high": -10}

func hiddenCmd(name string, args ...string) *exec.Cmd { return exec.Command(name, args...) }

func noteLaunched() {
	if fakeOn {
		fake_noteLaunched()
	}
}

func listProcesses() []Proc {
	if fakeOn {
		return fake_listProcesses()
	}
	raw := robloxProcs()
	procLock.Lock()
	defer procLock.Unlock()
	now := uint64(time.Now().UnixNano())
	out := []Proc{}
	alive := map[uint32]bool{}
	for _, r := range raw {
		alive[r.pid] = true
		p := Proc{PID: r.pid, Started: r.started, RAM: r.rss, CoreCount: runtime.NumCPU()}
		if s, ok := cpuSamples[r.pid]; ok && r.cpu >= s[0] && now > s[1] {
			p.CPU = float64(r.cpu-s[0]) / 1e7 / (float64(now-s[1]) / 1e9) / float64(runtime.NumCPU()) * 100
		}
		cpuSamples[r.pid] = [2]uint64{r.cpu, now}
		if l := uLimits[r.pid]; l != nil {
			p.CPULimit, p.Note = l.CPU, l.Note
			p.CPUMode, p.Cores, p.Priority = l.Mode, l.Cores, l.Priority
		}
		p.UserID = userForProcess(r.pid, r.started)
		p.Name, p.Display = userName(p.UserID)
		if p.PlaceID = placeForProcess(r.pid); p.PlaceID != 0 {
			if g := placeInfo(p.PlaceID); g != nil {
				p.Game, p.GameIcon = g.Name, g.Icon
			}
		}
		out = append(out, p)
	}
	for pid := range cpuSamples {
		if !alive[pid] {
			delete(cpuSamples, pid)
			delete(uLimits, pid)
			delete(cleaned, pid)
			forgetUser(pid)
		}
	}
	return out
}

func isRoblox(pid uint32) bool {
	if fakeOn {
		return fake_isRoblox(pid)
	}
	_, ok := robloxProc(pid)
	return ok
}

func setNice(pid uint32, nice int) error {
	return syscall.Setpriority(syscall.PRIO_PROCESS, int(pid), nice)
}

func limitProcess(req LimitRequest) (string, error) {
	if fakeOn {
		return fake_limitProcess(req)
	}
	if !isRoblox(req.PID) {
		return "", fmt.Errorf("that isn't a Roblox process")
	}
	note := ""
	if req.RAM > 0 {
		note = "RAM limits are Windows-only"
	}
	cores := runtime.NumCPU()
	fixed := len(req.Cores) > 0 && coresSupported()
	if fixed {
		setCores(req.PID, req.Cores)
	}
	limited := req.CPU > 0 && req.CPU < 100
	// Strict: the exact cap (paused for part of every 50 ms)
	if limited && req.Mode == "strict" {
		setStrict(req.PID, req.CPU)
	} else {
		setStrict(req.PID, 0)
	}
	// Smooth on a Mac: the efficiency cores (Apple Silicon), slower and cooler
	setBackground(req.PID, limited && req.Mode == "smooth" && !coresSupported())
	switch {
	case limited && req.Mode == "auto":
		n := cores
		if fixed {
			n = len(req.Cores)
		}
		setAutoCPU(req.PID, req.CPU, n, fixed || !coresSupported())
	case limited && req.Mode == "smooth":
		setAutoCPU(req.PID, 0, 0, false)
		if !fixed && coresSupported() {
			setCoreCount(req.PID, (req.CPU*cores+99)/100)
		}
	default:
		setAutoCPU(req.PID, 0, 0, false)
		if !fixed && coresSupported() {
			setCoreCount(req.PID, cores)
		}
	}
	if nice, ok := niceFor[req.Priority]; ok {
		if err := setNice(req.PID, nice); err != nil && nice < 0 {
			note = "Higher priority needs admin rights"
		}
	}
	procLock.Lock()
	var keep []int
	if fixed {
		keep = req.Cores
	}
	uLimits[req.PID] = &unixLimit{CPU: req.CPU, Mode: req.Mode, Cores: keep, Priority: req.Priority, Note: note}
	procLock.Unlock()
	return note, nil
}

func trimProcess(pid uint32) (uint64, uint64, error) {
	if fakeOn {
		return fake_trimProcess(pid)
	}
	return 0, 0, fmt.Errorf("clearing RAM is Windows-only")
}

func trimTo(pid uint32, targetMB int) (uint64, uint64, error) {
	if fakeOn {
		return fake_trimTo(pid, targetMB)
	}
	return trimProcess(pid)
}

// CPU cleaner: low priority while it's on
func setCPUClean(pid uint32, on bool) {
	if fakeOn {
		return
	}
	nice := 0
	if on {
		nice = 10
	}
	setNice(pid, nice)
	if !coresSupported() {
		setBackground(pid, on) // a Mac: efficiency cores while it's on
	}
}

func killProcess(pid uint32) error {
	if fakeOn {
		return fake_killProcess(pid)
	}
	if !isRoblox(pid) {
		return fmt.Errorf("that isn't a Roblox process")
	}
	if err := syscall.Kill(int(pid), syscall.SIGTERM); err != nil {
		return err
	}
	go func() {
		time.Sleep(3 * time.Second)
		if isRoblox(pid) {
			syscall.Kill(int(pid), syscall.SIGKILL)
		}
	}()
	return nil
}

func closeAllRoblox() {
	if fakeOn {
		fake_closeAllRoblox()
		return
	}
	for _, r := range robloxProcs() {
		killProcess(r.pid)
	}
}

func processCPUTime(pid uint32) (uint64, bool) {
	if fakeOn {
		return fake_processCPUTime(pid)
	}
	r, ok := robloxProc(pid)
	return r.cpu, ok
}

// lets it use the last n cores (Linux)
func setCoreCount(pid uint32, n int) {
	if fakeOn {
		fake_setCoreCount(pid, n)
		return
	}
	total := runtime.NumCPU()
	if n < 1 {
		n = 1
	}
	if n > total {
		n = total
	}
	var list []int
	for c := total - n; c < total; c++ {
		list = append(list, c)
	}
	setCores(pid, list)
}
