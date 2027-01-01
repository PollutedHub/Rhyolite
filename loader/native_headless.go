package main

// Native headless Roblox client: spawns the rhyolite_headless binary (built from
// native_headless/) instead of the real Roblox. No GPU, ~4 MB per instance,
// speaks the replication protocol directly, handles RSB1.
//
// When the headless toggle is on and the native binary is present next to the
// loader (or at RHYOLITE_NATIVE_HEADLESS_BIN), launches go through this path.
// Otherwise the existing hide-the-window fallback in headless.go takes over.

import (
	"bufio"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"sync"
	"time"
)

type nativeProc struct {
	cmd     *exec.Cmd
	pid     int
	placeID int64
	since   time.Time
}

var native struct {
	sync.Mutex
	procs map[int]*nativeProc
}

func nativeBinaryPath() string {
	if p := os.Getenv("RHYOLITE_NATIVE_HEADLESS_BIN"); p != "" {
		return p
	}
	name := "rhyolite_headless"
	if runtime.GOOS == "windows" {
		name += ".exe"
	}
	exe, err := os.Executable()
	if err != nil {
		return name
	}
	return filepath.Join(filepath.Dir(exe), name)
}

func nativeHeadlessAvailable() bool {
	p := nativeBinaryPath()
	if _, err := os.Stat(p); err != nil {
		return false
	}
	return true
}

func launchNativeHeadless(placeID int64, cookie string, buildHash string) (int, error) {
	if placeID == 0 {
		return 0, fmt.Errorf("native headless: place id required")
	}
	if cookie == "" {
		return 0, fmt.Errorf("native headless: .ROBLOSECURITY required")
	}
	bin := nativeBinaryPath()
	args := []string{
		"--place", strconv.FormatInt(placeID, 10),
		"--cookie", cookie,
	}
	if buildHash != "" {
		args = append(args, "--build-hash", buildHash)
	}
	cmd := exec.Command(bin, args...)
	cmd.Env = append(os.Environ(), "RHYOLITE_HEADLESS=1")
	stderr, _ := cmd.StderrPipe()
	if err := cmd.Start(); err != nil {
		return 0, fmt.Errorf("native headless spawn: %w", err)
	}
	go pipeLog(stderr, cmd.Process.Pid)

	native.Lock()
	if native.procs == nil {
		native.procs = map[int]*nativeProc{}
	}
	native.procs[cmd.Process.Pid] = &nativeProc{
		cmd:     cmd,
		pid:     cmd.Process.Pid,
		placeID: placeID,
		since:   time.Now(),
	}
	native.Unlock()

	coverNote("native headless: spawned pid %d for place %d", cmd.Process.Pid, placeID)
	go func() {
		_ = cmd.Wait()
		native.Lock()
		delete(native.procs, cmd.Process.Pid)
		native.Unlock()
		coverNote("native headless: pid %d exited", cmd.Process.Pid)
	}()
	return cmd.Process.Pid, nil
}

func pipeLog(r io.Reader, pid int) {
	sc := bufio.NewScanner(r)
	for sc.Scan() {
		coverNote("[native %d] %s", pid, sc.Text())
	}
}

func nativeHeadlessActive() bool {
	native.Lock()
	defer native.Unlock()
	return len(native.procs) > 0
}

func stopNativeHeadless(pid int) {
	native.Lock()
	p := native.procs[pid]
	native.Unlock()
	if p == nil {
		return
	}
	_ = p.cmd.Process.Kill()
}

// readRoblosecurity pulls the .ROBLOSECURITY cookie for the signed-in account
// from the loader's own store. OPERATOR: plug this into the real cookie path
// used by the rest of the loader (the Account settings page writes it).
func readRoblosecurity() (string, error) {
	if p := os.Getenv("RHYOLITE_COOKIE_FILE"); p != "" {
		b, err := os.ReadFile(p)
		if err != nil {
			return "", err
		}
		return string(b), nil
	}
	// fallback: ~/.rhyolite/roblosecurity
	home, err := os.UserHomeDir()
	if err != nil {
		return "", err
	}
	b, err := os.ReadFile(filepath.Join(home, ".rhyolite", "roblosecurity"))
	if err != nil {
		return "", err
	}
	return string(b), nil
}

func stopAllNativeHeadless() {
	native.Lock()
	pids := make([]int, 0, len(native.procs))
	for pid := range native.procs {
		pids = append(pids, pid)
	}
	native.Unlock()
	for _, pid := range pids {
		stopNativeHeadless(pid)
	}
}
