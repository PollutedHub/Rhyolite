//go:build linux

package main

import (
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
	"unsafe"
)

var bootTime = func() int64 {
	data, _ := os.ReadFile("/proc/stat")
	for _, line := range strings.Split(string(data), "\n") {
		if strings.HasPrefix(line, "btime ") {
			n, _ := strconv.ParseInt(strings.TrimSpace(line[6:]), 10, 64)
			return n
		}
	}
	return 0
}()

const clockTicks = 100 // USER_HZ on every Linux

// Roblox here: Sober (its main process is called "sober"), or Roblox's Windows player under Wine
func isRobloxProcess(pid string) bool {
	comm, err := os.ReadFile("/proc/" + pid + "/comm")
	if err != nil {
		return false
	}
	name := strings.TrimSpace(string(comm))
	if name == "sober" {
		return true
	}
	if strings.HasPrefix(name, "RobloxPlayerBet") {
		return true
	}
	cmd, _ := os.ReadFile("/proc/" + pid + "/cmdline")
	first := strings.SplitN(string(cmd), "\x00", 2)[0]
	return strings.HasSuffix(strings.ToLower(filepath.Base(strings.ReplaceAll(first, "\\", "/"))), "robloxplayerbeta.exe")
}

func robloxProcs() []rawProc {
	entries, _ := os.ReadDir("/proc") // (can come back partial while other programs start / stop: use what came)
	self := strconv.Itoa(os.Getpid())
	page := uint64(os.Getpagesize())
	var out []rawProc
	for _, e := range entries {
		name := e.Name()
		if name[0] < '0' || name[0] > '9' || name == self || !isRobloxProcess(name) {
			continue
		}
		r, ok := readProc(name, page)
		if !ok {
			continue
		}
		out = append(out, r)
	}
	return out
}

func coresSupported() bool { return true }

// sched_setaffinity
func setCores(pid uint32, cores []int) {
	var mask [16]uint64
	any := false
	for _, c := range cores {
		if c >= 0 && c < 1024 {
			mask[c/64] |= 1 << uint(c%64)
			any = true
		}
	}
	if !any {
		return
	}
	syscall.RawSyscall(syscall.SYS_SCHED_SETAFFINITY, uintptr(pid), unsafe.Sizeof(mask), uintptr(unsafe.Pointer(&mask[0])))
}

func setBackground(pid uint32, on bool) {}

func readProc(name string, page uint64) (rawProc, bool) {
	stat, err := os.ReadFile("/proc/" + name + "/stat")
	if err != nil {
		return rawProc{}, false
	}
	s := string(stat)
	i := strings.LastIndexByte(s, ')')
	if i < 0 {
		return rawProc{}, false
	}
	f := strings.Fields(s[i+1:])
	if len(f) < 20 {
		return rawProc{}, false
	}
	utime, _ := strconv.ParseUint(f[11], 10, 64)
	stime, _ := strconv.ParseUint(f[12], 10, 64)
	start, _ := strconv.ParseInt(f[19], 10, 64)
	pid, _ := strconv.ParseUint(name, 10, 32)
	r := rawProc{pid: uint32(pid), cpu: (utime + stime) * (1e7 / clockTicks)}
	r.started = bootTime*1000 + start*1000/clockTicks
	if statm, err := os.ReadFile("/proc/" + name + "/statm"); err == nil {
		if parts := strings.Fields(string(statm)); len(parts) > 1 {
			pages, _ := strconv.ParseUint(parts[1], 10, 64)
			r.rss = pages * page
		}
	}
	return r, true
}

// one Roblox, read directly (no need to look through every process)
func robloxProc(pid uint32) (rawProc, bool) {
	name := strconv.FormatUint(uint64(pid), 10)
	if !isRobloxProcess(name) {
		return rawProc{}, false
	}
	return readProc(name, uint64(os.Getpagesize()))
}
