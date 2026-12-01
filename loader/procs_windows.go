//go:build windows

package main

// Roblox processes on this PC: list them (uptime, RAM, CPU), end one, and limit how much RAM / CPU
// one may use. Only RobloxPlayerBeta.exe processes are ever touched.

import (
	"fmt"
	"os/exec"
	"runtime"
	"sort"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"
	"unsafe"
)

var (
	kernel32DLL          = syscall.NewLazyDLL("kernel32.dll")
	procGetMemInfo       = kernel32DLL.NewProc("K32GetProcessMemoryInfo")
	procSetWorkingSetEx  = kernel32DLL.NewProc("SetProcessWorkingSetSizeEx")
	procCreateJobObject  = kernel32DLL.NewProc("CreateJobObjectW")
	procSetJobInfo       = kernel32DLL.NewProc("SetInformationJobObject")
	procAssignJob        = kernel32DLL.NewProc("AssignProcessToJobObject")
	procSetPriorityClass = kernel32DLL.NewProc("SetPriorityClass")
	procEmptyWorkingSet  = kernel32DLL.NewProc("K32EmptyWorkingSet")
)

const (
	accessQueryLimited = 0x1000
	accessSetQuota     = 0x0100
	accessSetInfo      = 0x0200
	accessTerminate    = 0x0001
)

type memoryCounters struct {
	Cb                         uint32
	PageFaultCount             uint32
	PeakWorkingSetSize         uintptr
	WorkingSetSize             uintptr
	QuotaPeakPagedPoolUsage    uintptr
	QuotaPagedPoolUsage        uintptr
	QuotaPeakNonPagedPoolUsage uintptr
	QuotaNonPagedPoolUsage     uintptr
	PagefileUsage              uintptr
	PeakPagefileUsage          uintptr
}

type cpuSample struct {
	total uint64
	at    time.Time
}

var (
	procLock   sync.Mutex
	cpuSamples = map[uint32]cpuSample{}
	limits     = map[uint32]*procLimit{}
	jobs       = map[uint32]syscall.Handle{}
)

func hiddenCmd(name string, args ...string) *exec.Cmd {
	cmd := exec.Command(name, args...)
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: 0x08000000}
	return cmd
}

func noteLaunched() {}

func robloxPIDs() []uint32 {
	snap, err := syscall.CreateToolhelp32Snapshot(syscall.TH32CS_SNAPPROCESS, 0)
	if err != nil {
		return nil
	}
	defer syscall.CloseHandle(snap)
	var entry syscall.ProcessEntry32
	entry.Size = uint32(unsafe.Sizeof(entry))
	var out []uint32
	for err = syscall.Process32First(snap, &entry); err == nil; err = syscall.Process32Next(snap, &entry) {
		if strings.EqualFold(syscall.UTF16ToString(entry.ExeFile[:]), "RobloxPlayerBeta.exe") && !exited(entry.ProcessID, entry.Threads) {
			out = append(out, entry.ProcessID)
		}
	}
	return out
}

// A Roblox that has closed can stay in Windows' process list while any program still holds a
// handle to it (an executor, a crash handler, our own Strict cap job): no threads, ~1 MB, 0% CPU,
// and closing it does nothing. Those aren't running, so they aren't listed.
func exited(pid uint32, threads uint32) bool {
	if threads == 0 {
		return true
	}
	h, err := syscall.OpenProcess(accessQueryLimited, false, pid)
	if err != nil {
		return false // can't tell; keep it
	}
	defer syscall.CloseHandle(h)
	var code uint32
	return syscall.GetExitCodeProcess(h, &code) == nil && code != 259 // STILL_ACTIVE
}

func isRoblox(pid uint32) bool {
	for _, p := range robloxPIDs() {
		if p == pid {
			return true
		}
	}
	return false
}

func filetime(f syscall.Filetime) uint64 {
	return uint64(f.HighDateTime)<<32 | uint64(f.LowDateTime)
}

func listProcesses() []Proc {
	procLock.Lock()
	defer procLock.Unlock()
	alive := map[uint32]bool{}
	out := []Proc{}
	for _, pid := range robloxPIDs() {
		alive[pid] = true
		p := Proc{PID: pid}
		if h, err := syscall.OpenProcess(accessQueryLimited, false, pid); err == nil {
			var created, exited, kernel, user syscall.Filetime
			if syscall.GetProcessTimes(h, &created, &exited, &kernel, &user) == nil {
				p.Started = created.Nanoseconds() / 1e6
				total := filetime(kernel) + filetime(user)
				now := time.Now()
				if s, ok := cpuSamples[pid]; ok && total >= s.total {
					if elapsed := now.Sub(s.at).Seconds(); elapsed > 0 {
						p.CPU = float64(total-s.total) / 1e7 / elapsed / float64(runtime.NumCPU()) * 100
					}
				}
				cpuSamples[pid] = cpuSample{total, now}
			}
			var m memoryCounters
			m.Cb = uint32(unsafe.Sizeof(m))
			if r, _, _ := procGetMemInfo.Call(uintptr(h), uintptr(unsafe.Pointer(&m)), uintptr(m.Cb)); r != 0 {
				p.RAM = uint64(m.WorkingSetSize)
			}
			syscall.CloseHandle(h)
		}
		if l := limits[pid]; l != nil {
			p.RAMLimit, p.CPULimit, p.Note = l.RAM, l.CPU, l.Note
			p.CPUMode, p.Cores, p.Priority = l.Mode, l.Cores, l.Priority
		}
		p.CoreCount = runtime.NumCPU()
		if p.Started != 0 {
			p.UserID = userForProcess(pid, p.Started)
			p.Name, p.Display = userName(p.UserID)
			if p.PlaceID = placeForProcess(pid); p.PlaceID != 0 {
				if g := placeInfo(p.PlaceID); g != nil {
					p.Game, p.GameIcon = g.Name, g.Icon
				}
			}
		}
		out = append(out, p)
	}
	for pid := range cpuSamples {
		if !alive[pid] {
			forget(pid)
		}
	}
	sort.Slice(out, func(i, j int) bool { return out[i].Started < out[j].Started })
	return out
}

func forget(pid uint32) {
	delete(cpuSamples, pid)
	forgetUser(pid)
	delete(limits, pid)
	if job, ok := jobs[pid]; ok {
		syscall.CloseHandle(job)
		delete(jobs, pid)
	}
}

func setPriority(pid uint32, class uintptr) {
	if h, err := syscall.OpenProcess(accessSetInfo, false, pid); err == nil {
		procSetPriorityClass.Call(uintptr(h), class)
		syscall.CloseHandle(h)
	}
}

func setJobRate(job syscall.Handle, pct int) bool {
	info := struct{ Flags, Rate uint32 }{}
	if pct > 0 {
		info.Flags = 0x1 | 0x4 // enable + hard cap
		info.Rate = uint32(pct * 100)
	}
	r, _, _ := procSetJobInfo.Call(uintptr(job), 15, uintptr(unsafe.Pointer(&info)), unsafe.Sizeof(info))
	return r != 0
}

var (
	procSetAffinity = kernel32DLL.NewProc("SetProcessAffinityMask")
	procGetAffinity = kernel32DLL.NewProc("GetProcessAffinityMask")
)

var priorityClass = map[string]uintptr{"idle": 0x40, "below": 0x4000, "normal": 0x20, "above": 0x8000, "high": 0x80}

// all the cores this PC lets the process use
func systemCores(h syscall.Handle) uintptr {
	var proc, sys uintptr
	if r, _, _ := procGetAffinity.Call(uintptr(h), uintptr(unsafe.Pointer(&proc)), uintptr(unsafe.Pointer(&sys))); r != 0 && sys != 0 {
		return sys
	}
	n := runtime.NumCPU()
	if n >= 64 {
		return ^uintptr(0)
	}
	return uintptr(1)<<uint(n) - 1
}

func coreList(mask uintptr) []int {
	var out []int
	for i := 0; i < 64; i++ {
		if mask&(uintptr(1)<<uint(i)) != 0 {
			out = append(out, i)
		}
	}
	return out
}

// RAM: a hard cap on its working set. CPU:
//   - smooth (default): it may use only as many cores as the % allows (the last ones, so core 0
//     stays free for Windows); nothing is paused, so no stutter
//   - strict: an exact hard cap (Windows pauses it when it goes over, which can stutter)
//
// Cores: chosen cores (override the smooth choice). Priority: as chosen.
func limitProcess(req LimitRequest) (string, error) {
	procLock.Lock()
	defer procLock.Unlock()
	pid := req.PID
	if !isRoblox(pid) {
		return "", fmt.Errorf("that isn't a Roblox process")
	}
	note := ""

	h, err := syscall.OpenProcess(accessSetQuota|accessSetInfo|accessQueryLimited, false, pid)
	if err != nil {
		return "", fmt.Errorf("Windows didn't allow changing that process")
	}
	defer syscall.CloseHandle(h)
	const minDisable, maxEnable, maxDisable = 0x2, 0x4, 0x8
	if req.RAM > 0 {
		r, _, e := procSetWorkingSetEx.Call(uintptr(h), 16<<20, uintptr(req.RAM)<<20, minDisable|maxEnable)
		if r == 0 {
			return "", fmt.Errorf("couldn't limit memory: %v", e)
		}
		procEmptyWorkingSet.Call(uintptr(h)) // drop down to the cap now, not gradually
	} else {
		procSetWorkingSetEx.Call(uintptr(h), 204800, 1413120, minDisable|maxDisable)
	}

	// cores
	all := systemCores(h)
	cores := coreList(all)
	mask := all
	chosen := uintptr(0)
	for _, c := range req.Cores {
		if c >= 0 && c < 64 && all&(uintptr(1)<<uint(c)) != 0 {
			chosen |= uintptr(1) << uint(c)
		}
	}
	strict := req.Mode == "strict"
	switch {
	case chosen != 0:
		mask = chosen
	case req.CPU > 0 && req.CPU < 100 && req.Mode == "smooth" && len(cores) > 1:
		n := (req.CPU*len(cores) + 99) / 100
		if n < 1 {
			n = 1
		}
		mask = 0
		for _, c := range cores[len(cores)-n:] {
			mask |= uintptr(1) << uint(c)
		}
	}
	if r, _, _ := procSetAffinity.Call(uintptr(h), mask); r == 0 {
		note = "Windows didn't allow choosing its cores"
	}

	// strict: the exact hard cap
	if req.CPU > 0 && req.CPU < 100 && strict {
		job, ok := jobs[pid]
		if !ok {
			if j, _, _ := procCreateJobObject.Call(0, 0); j != 0 {
				if hp, err := syscall.OpenProcess(accessSetQuota|accessTerminate, false, pid); err == nil {
					if r, _, _ := procAssignJob.Call(j, uintptr(hp)); r != 0 {
						job, ok = syscall.Handle(j), true
						jobs[pid] = job
					}
					syscall.CloseHandle(hp)
				}
				if !ok {
					syscall.CloseHandle(syscall.Handle(j))
				}
			}
		}
		if !(ok && setJobRate(job, req.CPU)) {
			note = "A strict CPU cap wasn't allowed here; use Smooth"
		}
	} else if job, ok := jobs[pid]; ok {
		setJobRate(job, 0)
	}

	if class, ok := priorityClass[req.Priority]; ok {
		procSetPriorityClass.Call(uintptr(h), class)
	}
	// Auto: steered every second from here on (cores / FPS)
	if req.Mode == "auto" && req.CPU > 0 && req.CPU < 100 {
		if chosen != 0 {
			setAutoCPU(pid, req.CPU, len(coreList(chosen)), true)
		} else {
			setAutoCPU(pid, req.CPU, len(cores), false)
		}
	} else {
		setAutoCPU(pid, 0, 0, false)
	}
	var keep []int
	if chosen != 0 {
		keep = coreList(chosen)
	}
	limits[pid] = &procLimit{RAM: req.RAM, CPU: req.CPU, Note: note, Mode: req.Mode, Cores: keep, Priority: req.Priority}
	return note, nil
}

func ramOf(pid uint32) uint64 {
	h, err := syscall.OpenProcess(accessQueryLimited, false, pid)
	if err != nil {
		return 0
	}
	defer syscall.CloseHandle(h)
	var m memoryCounters
	m.Cb = uint32(unsafe.Sizeof(m))
	if r, _, _ := procGetMemInfo.Call(uintptr(h), uintptr(unsafe.Pointer(&m)), uintptr(m.Cb)); r != 0 {
		return uint64(m.WorkingSetSize)
	}
	return 0
}

// Clear RAM: Windows moves the process's memory out of RAM; it stays running and takes back
// only what it uses. Returns RAM before and after.
func trimProcess(pid uint32) (uint64, uint64, error) {
	if !isRoblox(pid) {
		return 0, 0, fmt.Errorf("that isn't a Roblox process")
	}
	before := ramOf(pid)
	h, err := syscall.OpenProcess(accessSetQuota|accessQueryLimited, false, pid)
	if err != nil {
		return before, before, fmt.Errorf("Windows didn't allow changing that process")
	}
	defer syscall.CloseHandle(h)
	if r, _, e := procEmptyWorkingSet.Call(uintptr(h)); r == 0 {
		return before, before, fmt.Errorf("couldn't clear RAM: %v", e)
	}
	time.Sleep(150 * time.Millisecond)
	return before, ramOf(pid), nil
}

func killProcess(pid uint32) error {
	if !isRoblox(pid) {
		return fmt.Errorf("that isn't a Roblox process")
	}
	err := hiddenCmd("taskkill", "/F", "/T", "/PID", strconv.FormatUint(uint64(pid), 10)).Run()
	procLock.Lock()
	forget(pid)
	procLock.Unlock()
	return err
}

func closeAllRoblox() {
	for _, name := range []string{"RobloxPlayerBeta.exe", "RobloxPlayer.exe"} {
		hiddenCmd("taskkill", "/F", "/T", "/IM", name).Run()
	}
}

// Trims a Roblox's RAM down to targetMB (0: as low as it goes). It's capped at the target for a
// moment, which makes Windows move the rest out straight away, then the cap goes back to how it was
// (its RAM limit if one is set, otherwise none). The game takes back what it needs.
func trimTo(pid uint32, targetMB int) (uint64, uint64, error) {
	if targetMB <= 0 {
		return trimProcess(pid)
	}
	if !isRoblox(pid) {
		return 0, 0, fmt.Errorf("that isn't a Roblox process")
	}
	before := ramOf(pid)
	if before <= uint64(targetMB)<<20 {
		return before, before, nil
	}
	h, err := syscall.OpenProcess(accessSetQuota|accessQueryLimited, false, pid)
	if err != nil {
		return before, before, fmt.Errorf("Windows didn't allow changing that process")
	}
	defer syscall.CloseHandle(h)
	const minDisable, maxEnable, maxDisable = 0x2, 0x4, 0x8
	target := uintptr(targetMB) << 20
	low := target / 2
	if low > 16<<20 {
		low = 16 << 20
	}
	if r, _, e := procSetWorkingSetEx.Call(uintptr(h), low, target, minDisable|maxEnable); r == 0 {
		return before, before, fmt.Errorf("couldn't clear RAM: %v", e)
	}
	time.Sleep(300 * time.Millisecond)
	after := ramOf(pid)
	procLock.Lock()
	l := limits[pid]
	procLock.Unlock()
	if l != nil && l.RAM > 0 {
		procSetWorkingSetEx.Call(uintptr(h), 16<<20, uintptr(l.RAM)<<20, minDisable|maxEnable)
	} else {
		procSetWorkingSetEx.Call(uintptr(h), 204800, 1413120, minDisable|maxDisable)
	}
	return before, after, nil
}

// CPU cleaner: Windows' power-saving mode ("efficiency mode") and below-normal priority, so Roblox
// gets less CPU when other things want it, and runs its threads on efficient settings
func setCPUClean(pid uint32, on bool) {
	if isHeadless(pid) {
		return // headless already runs it at idle priority in power-saving mode
	}
	h, err := syscall.OpenProcess(accessSetInfo|accessQueryLimited, false, pid)
	if err != nil {
		return
	}
	defer syscall.CloseHandle(h)
	class := uintptr(0x20) // NORMAL_PRIORITY_CLASS
	if on {
		class = 0x4000 // BELOW_NORMAL_PRIORITY_CLASS
	}
	procSetPriorityClass.Call(uintptr(h), class)
	if procSetProcessInformation.Find() == nil {
		state := struct{ Version, ControlMask, StateMask uint32 }{1, 1, 0}
		if on {
			state.StateMask = 1
		}
		procSetProcessInformation.Call(uintptr(h), 4, uintptr(unsafe.Pointer(&state)), unsafe.Sizeof(state))
	}
}

func fakeUser(pid uint32) int64 { return 0 }

// process CPU time so far (100 ns units)
func processCPUTime(pid uint32) (uint64, bool) {
	h, err := syscall.OpenProcess(accessQueryLimited, false, pid)
	if err != nil {
		return 0, false
	}
	defer syscall.CloseHandle(h)
	var created, exited, kernel, user syscall.Filetime
	if syscall.GetProcessTimes(h, &created, &exited, &kernel, &user) != nil {
		return 0, false
	}
	var code uint32
	if syscall.GetExitCodeProcess(h, &code) == nil && code != 259 { // STILL_ACTIVE
		return 0, false
	}
	return filetime(kernel) + filetime(user), true
}

// lets Roblox use its last n cores (core 0 stays free for Windows)
func setCoreCount(pid uint32, n int) {
	h, err := syscall.OpenProcess(accessSetInfo|accessQueryLimited, false, pid)
	if err != nil {
		return
	}
	defer syscall.CloseHandle(h)
	cores := coreList(systemCores(h))
	if n < 1 {
		n = 1
	}
	if n > len(cores) {
		n = len(cores)
	}
	var mask uintptr
	for _, c := range cores[len(cores)-n:] {
		mask |= uintptr(1) << uint(c)
	}
	procSetAffinity.Call(uintptr(h), mask)
}
