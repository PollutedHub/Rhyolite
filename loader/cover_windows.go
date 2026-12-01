//go:build windows

package main

// The loading-screen cover: an Edge / Chrome app window (its own profile, so it's its own process)
// that sits exactly over the game area of the Roblox window. It's made an owned window of Roblox, so
// it stays just above Roblox (not above other apps) and minimises with it.

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"syscall"
	"time"
	"unsafe"
)

var (
	procGetWindowThreadProcessId = user32DLL.NewProc("GetWindowThreadProcessId")
	procGetClientRect            = user32DLL.NewProc("GetClientRect")
	procGetWindowRect            = user32DLL.NewProc("GetWindowRect")
	procClientToScreen           = user32DLL.NewProc("ClientToScreen")
	procSetWindowPos             = user32DLL.NewProc("SetWindowPos")
	procSetWindowLongPtrW        = user32DLL.NewProc("SetWindowLongPtrW")
	procGetForegroundWindow      = user32DLL.NewProc("GetForegroundWindow")
	procSetDpiAwarenessContext   = user32DLL.NewProc("SetProcessDpiAwarenessContext")
)

type winRect struct{ L, T, R, B int32 }
type winPoint struct{ X, Y int32 }

func init() {
	// real pixel positions, so the cover lines up on scaled displays
	if procSetDpiAwarenessContext.Find() == nil {
		procSetDpiAwarenessContext.Call(^uintptr(3)) // PER_MONITOR_AWARE_V2 (-4)
	}
}

func windowPID(h uintptr) uint32 {
	var pid uint32
	procGetWindowThreadProcessId.Call(h, uintptr(unsafe.Pointer(&pid)))
	return pid
}

func visible(h uintptr) bool {
	v, _, _ := procIsWindowVisible.Call(h)
	return v != 0
}

func iconic(h uintptr) bool {
	v, _, _ := procIsIconic.Call(h)
	return v != 0
}

func rectOf(h uintptr) winRect {
	var r winRect
	procGetWindowRect.Call(h, uintptr(unsafe.Pointer(&r)))
	return r
}

// game area of a window, in screen pixels
func clientArea(h uintptr) (x, y, w, hgt int32) {
	var r winRect
	procGetClientRect.Call(h, uintptr(unsafe.Pointer(&r)))
	p := winPoint{}
	procClientToScreen.Call(h, uintptr(unsafe.Pointer(&p)))
	return p.X, p.Y, r.R - r.L, r.B - r.T
}

// One callback for every window walk: Go can only make a limited number of them, so a new one
// per walk (several a second) would crash the app after a while.
var (
	enumLock     sync.Mutex
	enumFn       func(h uintptr) bool
	enumCallback = syscall.NewCallback(func(h, _ uintptr) uintptr {
		if enumFn != nil && !enumFn(h) {
			return 0
		}
		return 1
	})
)

// calls fn for each top-level window until it returns false
func eachWindow(fn func(h uintptr) bool) {
	enumLock.Lock()
	defer enumLock.Unlock()
	enumFn = fn
	procEnumWindows.Call(enumCallback, 0)
	enumFn = nil
}

// visible top-level windows of a process
func windowsOf(pid uint32) []uintptr {
	var out []uintptr
	eachWindow(func(h uintptr) bool {
		if windowPID(h) == pid && visible(h) {
			out = append(out, h)
		}
		return true
	})
	return out
}

// Roblox's game window (class WINDOWSCLIENT), or its biggest window
func robloxWindow(pid uint32) uintptr {
	var best uintptr
	var bestArea int32
	for _, h := range windowsOf(pid) {
		if windowText(procGetClassNameW, h) == "WINDOWSCLIENT" {
			return h
		}
		r := rectOf(h)
		if a := (r.R - r.L) * (r.B - r.T); a > bestArea {
			best, bestArea = h, a
		}
	}
	return best
}

func robloxStarts() map[uint32]int64 {
	out := map[uint32]int64{}
	for _, pid := range robloxPIDs() {
		if h, err := syscall.OpenProcess(accessQueryLimited, false, pid); err == nil {
			var created, exited, kernel, user syscall.Filetime
			if syscall.GetProcessTimes(h, &created, &exited, &kernel, &user) == nil {
				out[pid] = created.Nanoseconds() / 1e6
			}
			syscall.CloseHandle(h)
		}
	}
	return out
}

var cover struct {
	sync.Mutex
	cmd       *exec.Cmd
	exited    bool
	hwnd      uintptr
	target    uintptr
	shown     bool
	owner     uintptr
	following bool
	lastShown time.Time
	startedAt time.Time
}

const coverTitle = "Rhyolite Loading"

func findCoverWindow() uintptr {
	var found uintptr
	eachWindow(func(h uintptr) bool {
		if windowText(procGetClassNameW, h) == "Chrome_WidgetWin_1" && strings.HasPrefix(windowText(procGetWindowTextW, h), coverTitle) {
			found = h
			return false
		}
		return true
	})
	return found
}

// puts the cover's page area exactly over Roblox's game area (cover locked)
func placeCover() {
	h, target := cover.hwnd, cover.target
	if h == 0 || target == 0 || iconic(target) {
		return
	}
	x, y, w, hgt := clientArea(target)
	if w < 50 || hgt < 50 {
		return
	}
	// the cover's own frame (its title bar sits above the game area, over Roblox's title bar)
	wr := rectOf(h)
	cx, cy, cw, ch := clientArea(h)
	left, top := cx-wr.L, cy-wr.T
	extraW, extraH := (wr.R-wr.L)-cw, (wr.B-wr.T)-ch
	nx, ny, nw, nh := x-left, y-top, w+extraW, hgt+extraH
	if wr.L != nx || wr.T != ny || wr.R-wr.L != nw || wr.B-wr.T != nh {
		const noZOrderNoActivate = 0x0004 | 0x0010
		procSetWindowPos.Call(h, 0, uintptr(nx), uintptr(ny), uintptr(nw), uintptr(nh), noZOrderNoActivate)
	}
}

func overlayShow(pid uint32) {
	cover.Lock()
	defer cover.Unlock()
	target := robloxWindow(pid)
	if target == 0 {
		return // Roblox's window isn't up yet
	}
	cover.target = target
	if cover.cmd == nil || cover.exited {
		path, _ := findBrowser()
		if path == "" {
			return
		}
		x, y, w, h := clientArea(target)
		dir := filepath.Join(os.Getenv("LOCALAPPDATA"), "RhyoliteLoader", "cover")
		cmd := exec.Command(path,
			"--app="+PageURL+"loading.html",
			"--user-data-dir="+dir,
			"--window-position="+itoa(int(x))+","+itoa(int(y)-32),
			"--window-size="+itoa(int(w))+","+itoa(int(h)+32),
			"--no-first-run", "--no-default-browser-check", "--disable-features=Translate",
		)
		if cmd.Start() != nil {
			return
		}
		cover.cmd, cover.exited, cover.hwnd, cover.shown, cover.owner = cmd, false, 0, false, 0
		cover.startedAt = time.Now()
		go func(c *exec.Cmd) {
			c.Wait()
			cover.Lock()
			if cover.cmd == c {
				cover.exited, cover.hwnd, cover.shown = true, 0, false
			}
			cover.Unlock()
		}(cmd)
	}
	if cover.hwnd == 0 {
		cover.hwnd = findCoverWindow()
		if cover.hwnd == 0 {
			return
		}
		cover.shown = true // it opened visible
	}
	// owned by Roblox: stays just above it, hides when it's minimised
	if cover.owner != target {
		procSetWindowLongPtrW.Call(cover.hwnd, ^uintptr(7), target) // GWLP_HWNDPARENT (-8)
		cover.owner = target
	}
	if !cover.shown {
		procShowWindow.Call(cover.hwnd, 8) // SW_SHOWNA: show without taking focus
		cover.shown = true
	}
	cover.lastShown = time.Now()
	placeCover()
	if !cover.following {
		cover.following = true
		go func() {
			// follows Roblox's window smoothly while it's up
			for {
				time.Sleep(30 * time.Millisecond)
				cover.Lock()
				if !cover.shown || cover.hwnd == 0 {
					cover.following = false
					cover.Unlock()
					return
				}
				placeCover()
				cover.Unlock()
			}
		}()
	}
}

func overlayHide() {
	cover.Lock()
	defer cover.Unlock()
	if !cover.shown || cover.hwnd == 0 {
		return
	}
	front, _, _ := procGetForegroundWindow.Call()
	procShowWindow.Call(cover.hwnd, 0) // SW_HIDE
	cover.shown = false
	if front == cover.hwnd && cover.target != 0 {
		procSetForegroundWindow.Call(cover.target) // give the keyboard back to Roblox
	}
}

// closes the cover's browser after a while unused (it's kept ready for teleports)
func overlayIdle() {
	cover.Lock()
	defer cover.Unlock()
	if cover.cmd != nil && !cover.exited && !cover.shown && time.Since(cover.lastShown) > 3*time.Minute && time.Since(cover.startedAt) > time.Minute {
		cover.cmd.Process.Kill()
		cover.cmd = nil
		cover.hwnd = 0
	}
}

// --- no system tray ---

var trayState = map[uint32]*struct {
	had    bool
	goneAt time.Time
}{}

// A Roblox whose window was open and is now hidden (sent to the tray) for a few seconds is ended.
// A minimised window still counts as open.
func trayCheck(starts map[uint32]int64) {
	for pid := range starts {
		st := trayState[pid]
		if st == nil {
			st = &struct {
				had    bool
				goneAt time.Time
			}{}
			trayState[pid] = st
		}
		open := false
		for _, h := range windowsOf(pid) {
			r := rectOf(h)
			if iconic(h) || (r.R-r.L > 200 && r.B-r.T > 150) {
				open = true
				break
			}
		}
		switch {
		case open:
			st.had, st.goneAt = true, time.Time{}
		case st.had && st.goneAt.IsZero():
			st.goneAt = time.Now()
		case st.had && time.Since(st.goneAt) > 3*time.Second:
			killProcess(pid)
			delete(trayState, pid)
		}
	}
	for pid := range trayState {
		if _, ok := starts[pid]; !ok {
			delete(trayState, pid)
		}
	}
}

func itoa(n int) string {
	neg := n < 0
	if neg {
		n = -n
	}
	b := []byte{}
	for {
		b = append([]byte{byte('0' + n%10)}, b...)
		n /= 10
		if n == 0 {
			break
		}
	}
	if neg {
		b = append([]byte{'-'}, b...)
	}
	return string(b)
}

// closes the cover's browser (when the app quits)
func overlayKill() {
	cover.Lock()
	defer cover.Unlock()
	if cover.cmd != nil && !cover.exited {
		cover.cmd.Process.Kill()
	}
	cover.cmd = nil
}
