//go:build darwin

package main

import (
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
	"time"
)

// [[dd-]hh:]mm:ss(.cc) as ps prints it
func psDuration(s string) time.Duration {
	days := 0.0
	if i := strings.IndexByte(s, '-'); i >= 0 {
		days, _ = strconv.ParseFloat(s[:i], 64)
		s = s[i+1:]
	}
	parts := strings.Split(s, ":")
	total := 0.0
	for _, p := range parts {
		v, _ := strconv.ParseFloat(p, 64)
		total = total*60 + v
	}
	return time.Duration((days*86400 + total) * float64(time.Second))
}

// the Roblox app's player processes (RobloxPlayer)
func robloxProcs() []rawProc {
	out, err := exec.Command("ps", "-axo", "pid=,etime=,rss=,time=,comm=").Output()
	if err != nil {
		return nil
	}
	now := time.Now()
	var list []rawProc
	for _, line := range strings.Split(string(out), "\n") {
		f := strings.Fields(line)
		if len(f) < 5 {
			continue
		}
		comm := strings.Join(f[4:], " ")
		if !isMacRoblox(comm) {
			continue
		}
		pid, _ := strconv.ParseUint(f[0], 10, 32)
		rss, _ := strconv.ParseUint(f[2], 10, 64)
		list = append(list, rawProc{
			pid:     uint32(pid),
			started: now.Add(-psDuration(f[1])).UnixMilli(),
			rss:     rss * 1024,
			cpu:     uint64(psDuration(f[3]) / 100),
		})
	}
	return list
}

func coresSupported() bool { return false }

func setCores(pid uint32, cores []int) {} // macOS doesn't let apps pin cores

// The game on a Mac runs as RobloxPlayer (RobloxPlayer.app, which Roblox keeps in
// ~/Library/Roblox/UnzippedBundle or inside Roblox.app) or inside the Roblox app itself. Its
// helpers (menu bar item, installer, crash reporter) and Studio aren't games.
func isMacRoblox(path string) bool {
	base := filepath.Base(path)
	switch base {
	case "RobloxPlayer", "Roblox":
	default:
		return false
	}
	// (ps gives the full path; just a name is fine too)
	if base == "Roblox" && strings.Contains(path, "/") && !strings.Contains(path, ".app/Contents/MacOS/") {
		return false
	}
	lower := strings.ToLower(path)
	for _, skip := range []string{"menubar", "installer", "crash", "studio", "updater"} {
		if strings.Contains(strings.ToLower(base), skip) || strings.Contains(lower, skip+".app") {
			return false
		}
	}
	return true
}

// background state: macOS runs it on the efficiency cores (Apple Silicon) at low priority
func setBackground(pid uint32, on bool) {
	const prioDarwinProcess, prioDarwinBG = 4, 0x1000
	v := 0
	if on {
		v = prioDarwinBG
	}
	syscall.Setpriority(prioDarwinProcess, int(pid), v)
}

// one Roblox (ps for just that process)
func robloxProc(pid uint32) (rawProc, bool) {
	for _, r := range robloxProcs() {
		if r.pid == pid {
			return r, true
		}
	}
	return rawProc{}, false
}
