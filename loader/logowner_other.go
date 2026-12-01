//go:build !windows

package main

// Which Roblox has each log file open (Roblox keeps its log open while it runs): Linux lists every
// process's open files in /proc, a Mac's lsof does the same. That beats pairing logs with processes
// by start time, which mixes accounts up when several Roblox start together.

import (
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"strings"
)

func logOwners(paths []string, pids map[uint32]bool) map[string]uint32 {
	want := map[string]bool{}
	for _, p := range paths {
		want[filepath.Clean(p)] = true
		if r, err := filepath.EvalSymlinks(p); err == nil {
			want[r] = true
		}
	}
	out := map[string]uint32{}
	found := func(pid uint32, file string) {
		file = filepath.Clean(file)
		if !want[file] {
			if r, err := filepath.EvalSymlinks(file); err != nil || !want[r] {
				return
			}
		}
		for _, p := range paths {
			if filepath.Clean(p) == file {
				out[p] = pid
				return
			}
			if r, err := filepath.EvalSymlinks(p); err == nil && r == file {
				out[p] = pid
				return
			}
		}
	}
	switch runtime.GOOS {
	case "linux":
		for pid := range pids {
			dir := "/proc/" + strconv.Itoa(int(pid)) + "/fd"
			fds, _ := os.ReadDir(dir)
			for _, fd := range fds {
				if target, err := os.Readlink(filepath.Join(dir, fd.Name())); err == nil && strings.HasSuffix(target, ".log") {
					found(pid, target)
				}
			}
		}
	case "darwin":
		var list []string
		for pid := range pids {
			list = append(list, strconv.Itoa(int(pid)))
		}
		if len(list) == 0 {
			break
		}
		data, _ := exec.Command("lsof", "-n", "-P", "-F", "pn", "-p", strings.Join(list, ",")).Output()
		var cur uint32
		for _, line := range strings.Split(string(data), "\n") {
			if len(line) < 2 {
				continue
			}
			switch line[0] {
			case 'p':
				n, _ := strconv.Atoi(line[1:])
				cur = uint32(n)
			case 'n':
				if cur != 0 && strings.HasSuffix(line, ".log") {
					found(cur, line[1:])
				}
			}
		}
	}
	return out
}
