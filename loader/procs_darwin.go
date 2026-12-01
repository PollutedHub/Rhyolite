//go:build darwin

package main

import (
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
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
		if filepath.Base(comm) != "RobloxPlayer" {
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
