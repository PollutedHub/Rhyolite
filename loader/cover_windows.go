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
	procSystemParametersInfoW    = user32DLL.NewProc("SystemParametersInfoW")
	procSetWindowRgn             = user32DLL.NewProc("SetWindowRgn")
	procGetWindowLongPtrW        = user32DLL.NewProc("GetWindowLongPtrW")
	procGetDpiForWindow          = user32DLL.NewProc("GetDpiForWindow")
	procDwmGetWindowAttribute    = syscall.NewLazyDLL("dwmapi.dll").NewProc("DwmGetWindowAttribute")
	procCreateRectRgn            = syscall.NewLazyDLL("gdi32.dll").NewProc("CreateRectRgn")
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
	free      bool     // no Roblox window yet: placed on its own
	lastArea  [4]int32 // where Roblox's game area last was (where it'll likely open again)
	region    [4]int32 // the part of the cover window left visible (its page area)
	parked    bool     // moved off screen instead of hidden (re-showing a hidden browser window isn't reliable)
	following bool
	lastShown time.Time
	startedAt time.Time
}

const coverTitle = "Rhyolite Loading"

// the loading window: by its title, or the browser window of the process that was started for it
func findCoverWindow(pid uint32) uintptr {
	var found, byProcess uintptr
	eachWindow(func(h uintptr) bool {
		if windowText(procGetClassNameW, h) != "Chrome_WidgetWin_1" {
			return true
		}
		if strings.Contains(windowText(procGetWindowTextW, h), coverTitle) {
			found = h
			return false
		}
		if byProcess == 0 && windowPID(h) == pid && visible(h) {
			r := rectOf(h)
			if r.R-r.L > 200 && r.B-r.T > 150 {
				byProcess = h
			}
		}
		return true
	})
	if found == 0 {
		found = byProcess
	}
	return found
}

// Where the cover goes before Roblox has a window: where Roblox's game area was last time, or a
// 16:9 box in the middle of the main screen.
func freeArea() (x, y, w, h int32) {
	if a := cover.lastArea; a[2] > 0 {
		return a[0], a[1], a[2], a[3]
	}
	var work winRect
	procSystemParametersInfoW.Call(0x0030, 0, uintptr(unsafe.Pointer(&work)), 0) // SPI_GETWORKAREA
	ww, wh := work.R-work.L, work.B-work.T
	if ww <= 0 || wh <= 0 {
		ww, wh = 1280, 720
	}
	w = ww * 3 / 4
	h = w * 9 / 16
	if h > wh*3/4 {
		h = wh * 3 / 4
		w = h * 16 / 9
	}
	return work.L + (ww-w)/2, work.T + (wh-h)/2, w, h
}

// puts the cover's page area exactly over Roblox's game area, or on its own until Roblox has a
// window (cover locked)
func placeCover() {
	h, target := cover.hwnd, cover.target
	if h == 0 {
		return
	}
	// What to cover, in screen pixels (visible edges, without Windows' invisible resize borders):
	//   - Roblox in a window: all of it, title bar included; the loading window's own title bar
	//     lies exactly over Roblox's
	//   - Roblox fullscreen (no title bar): its whole screen, with the loading window's title bar
	//     cut off (it sits above the screen)
	//   - no Roblox window yet: where Roblox was last time, title bar showing
	var want winRect
	cutTitle := false
	if cover.free || target == 0 {
		x, y, w, hgt := freeArea()
		want = winRect{x, y, x + w, y + hgt}
	} else {
		if iconic(target) {
			return
		}
		if hasTitleBar(target) {
			want = visibleRect(target)
		} else {
			x, y, w, hgt := clientArea(target)
			want = winRect{x, y, x + w, y + hgt}
			cutTitle = true
		}
		if want.R-want.L < 50 || want.B-want.T < 50 {
			return
		}
		cover.lastArea = [4]int32{want.L, want.T, want.R - want.L, want.B - want.T}
	}
	wr, vr := rectOf(h), visibleRect(h)
	bl, bt, br, bb := vr.L-wr.L, vr.T-wr.T, wr.R-vr.R, wr.B-vr.B // invisible borders
	title := int32(0)
	if cutTitle {
		title = coverTitleHeight(h, vr)
		want.T -= title
	}
	nx, ny := want.L-bl, want.T-bt
	nw, nh := (want.R-want.L)+bl+br, (want.B-want.T)+bt+bb
	if wr.L != nx || wr.T != ny || wr.R-wr.L != nw || wr.B-wr.T != nh {
		const noZOrderNoActivate = 0x0004 | 0x0010
		procSetWindowPos.Call(h, 0, uintptr(nx), uintptr(ny), uintptr(nw), uintptr(nh), noZOrderNoActivate)
	}
	// fullscreen: only the page is visible (title bar cut); otherwise nothing is cut
	region := [4]int32{}
	if cutTitle {
		region = [4]int32{bl, bt + title, bl + (want.R - want.L), bt + (want.B - want.T)}
	}
	if cover.region != region {
		cover.region = region
		if region == ([4]int32{}) {
			procSetWindowRgn.Call(h, 0, 1)
		} else if rgn, _, _ := procCreateRectRgn.Call(uintptr(region[0]), uintptr(region[1]), uintptr(region[2]), uintptr(region[3])); rgn != 0 {
			if ok, _, _ := procSetWindowRgn.Call(h, rgn, 1); ok == 0 {
				coverNote("couldn't cut the loading window's title bar")
			}
		}
	}
}

// the window's visible edges (Windows 10/11 windows have invisible resize borders around them)
func visibleRect(h uintptr) winRect {
	var r winRect
	if procDwmGetWindowAttribute.Find() == nil {
		if res, _, _ := procDwmGetWindowAttribute.Call(h, 9, uintptr(unsafe.Pointer(&r)), unsafe.Sizeof(r)); res == 0 { // DWMWA_EXTENDED_FRAME_BOUNDS
			return r
		}
	}
	return rectOf(h)
}

func hasTitleBar(h uintptr) bool {
	style, _, _ := procGetWindowLongPtrW.Call(h, ^uintptr(15)) // GWL_STYLE (-16)
	return style&0x00C00000 == 0x00C00000                      // WS_CAPTION
}

// The loading window's title bar height: its height minus the page's (the page reports its own
// size in pixels); before it has, the usual height for this display's scaling.
func coverTitleHeight(h uintptr, vr winRect) int32 {
	if page := coverPageHeight(); page > 0 {
		if t := (vr.B - vr.T) - page; t >= 0 && t < 120 {
			return t
		}
	}
	dpi := uint32(96)
	if procGetDpiForWindow.Find() == nil {
		if d, _, _ := procGetDpiForWindow.Call(h); d > 0 {
			dpi = uint32(d)
		}
	}
	return int32(32 * dpi / 96)
}

func overlayShow(pid uint32) {
	cover.Lock()
	defer cover.Unlock()
	var target uintptr
	if pid != 0 {
		target = robloxWindow(pid)
	}
	// Roblox is still starting (no window yet): the cover shows on its own, then moves onto
	// Roblox's window the moment there is one
	cover.free = target == 0
	cover.target = target
	if cover.cmd == nil || cover.exited {
		path, _ := findBrowser()
		if path == "" {
			coverNote("no Edge / Chrome found for the loading window")
			return
		}
		var x, y, w, h int32
		if target != 0 {
			x, y, w, h = clientArea(target)
		} else {
			x, y, w, h = freeArea()
		}
		dir := filepath.Join(os.Getenv("LOCALAPPDATA"), "RhyoliteLoader", "cover")
		cmd := exec.Command(path,
			"--app="+PageURL+"loading.html",
			"--user-data-dir="+dir,
			"--window-position="+itoa(int(x))+","+itoa(int(y)-32),
			"--window-size="+itoa(int(w))+","+itoa(int(h)+32),
			"--no-first-run", "--no-default-browser-check", "--disable-features=Translate",
		)
		if err := cmd.Start(); err != nil {
			coverNote("couldn't start the loading window: %v", err)
			return
		}
		coverNote("loading window starting (%s)", filepath.Base(path))
		cover.cmd, cover.exited, cover.hwnd, cover.shown, cover.owner = cmd, false, 0, false, 0
		cover.region, cover.parked = [4]int32{}, false
		cover.startedAt = time.Now()
		go func(c *exec.Cmd) {
			c.Wait()
			cover.Lock()
			if cover.cmd == c {
				if cover.shown {
					// closed with its X while showing: same as Skip (don't bring it straight back)
					loading.Lock()
					loading.skipped = true
					loading.Unlock()
				}
				cover.exited, cover.hwnd, cover.shown, cover.parked = true, 0, false, false
			}
			cover.Unlock()
		}(cmd)
	}
	if cover.hwnd == 0 {
		cover.hwnd = findCoverWindow(uint32(cover.cmd.Process.Pid))
		if cover.hwnd == 0 {
			if time.Since(cover.startedAt) > 8*time.Second {
				coverNote("loading window opened but can't be found")
			}
			return
		}
		coverNote("loading window found")
		cover.shown = true // it opened visible
	}
	if target != 0 && cover.owner != target {
		coverNote("covering Roblox's window")
	}
	// owned by Roblox: stays just above it, hides when it's minimised
	if cover.owner != target {
		procSetWindowLongPtrW.Call(cover.hwnd, ^uintptr(7), target) // GWLP_HWNDPARENT (-8)
		cover.owner = target
		if target != 0 {
			const noMoveNoSizeNoActivate = 0x0001 | 0x0002 | 0x0010
			procSetWindowPos.Call(cover.hwnd, 0, 0, 0, 0, 0, noMoveNoSizeNoActivate) // HWND_TOP: above Roblox now
		}
	}
	if !cover.shown && cover.parked {
		cover.parked, cover.shown = false, true // placeCover below puts it back
	}
	if !cover.shown {
		if target == 0 {
			procShowWindow.Call(cover.hwnd, 5) // SW_SHOW: Roblox isn't open yet, so it can come to the front
			procSetForegroundWindow.Call(cover.hwnd)
		} else {
			procShowWindow.Call(cover.hwnd, 8) // SW_SHOWNA: show without taking focus from Roblox
		}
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
	// parked off screen, still running, so it's back instantly for the next join or teleport
	const noSizeNoZOrderNoActivate = 0x0001 | 0x0004 | 0x0010
	procSetWindowPos.Call(cover.hwnd, 0, uintptr(^uintptr(31999)), uintptr(^uintptr(31999)), 0, 0, noSizeNoZOrderNoActivate) // -32000
	cover.shown, cover.parked = false, true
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
		if isHeadless(pid) {
			continue // hidden on purpose
		}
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

// --- is Roblox's loading screen still up? ---

var (
	gdi32DLL                   = syscall.NewLazyDLL("gdi32.dll")
	procCreateCompatibleDC     = gdi32DLL.NewProc("CreateCompatibleDC")
	procCreateCompatibleBitmap = gdi32DLL.NewProc("CreateCompatibleBitmap")
	procSelectObject           = gdi32DLL.NewProc("SelectObject")
	procDeleteObject           = gdi32DLL.NewProc("DeleteObject")
	procDeleteDC               = gdi32DLL.NewProc("DeleteDC")
	procGetDIBits              = gdi32DLL.NewProc("GetDIBits")
	procGetDC                  = user32DLL.NewProc("GetDC")
	procReleaseDC              = user32DLL.NewProc("ReleaseDC")
	procPrintWindow            = user32DLL.NewProc("PrintWindow")
)

type bitmapInfoHeader struct {
	Size          uint32
	Width, Height int32
	Planes        uint16
	BitCount      uint16
	Compression   uint32
	SizeImage     uint32
	XPels, YPels  int32
	ClrUsed       uint32
	ClrImportant  uint32
	Colors        [4]byte
}

// a picture of the window's game area, even while the cover is over it (BGRA, top row first)
func captureClient(h uintptr) ([]byte, int, int, bool) {
	var r winRect
	procGetClientRect.Call(h, uintptr(unsafe.Pointer(&r)))
	w, hgt := int(r.R-r.L), int(r.B-r.T)
	if w < 100 || hgt < 100 {
		return nil, 0, 0, false
	}
	hdc, _, _ := procGetDC.Call(h)
	if hdc == 0 {
		return nil, 0, 0, false
	}
	defer procReleaseDC.Call(h, hdc)
	mem, _, _ := procCreateCompatibleDC.Call(hdc)
	if mem == 0 {
		return nil, 0, 0, false
	}
	defer procDeleteDC.Call(mem)
	bmp, _, _ := procCreateCompatibleBitmap.Call(hdc, uintptr(w), uintptr(hgt))
	if bmp == 0 {
		return nil, 0, 0, false
	}
	defer procDeleteObject.Call(bmp)
	old, _, _ := procSelectObject.Call(mem, bmp)
	done, _, _ := procPrintWindow.Call(h, mem, 1|2) // PW_CLIENTONLY | PW_RENDERFULLCONTENT
	procSelectObject.Call(mem, old)
	if done == 0 {
		return nil, 0, 0, false
	}
	bi := bitmapInfoHeader{Size: 40, Width: int32(w), Height: -int32(hgt), Planes: 1, BitCount: 32}
	pix := make([]byte, w*hgt*4)
	lines, _, _ := procGetDIBits.Call(mem, bmp, 0, uintptr(hgt), uintptr(unsafe.Pointer(&pix[0])), uintptr(unsafe.Pointer(&bi)), 0)
	if lines == 0 {
		return nil, 0, 0, false
	}
	return pix, w, hgt, true
}

// loaded: the game is showing (not Roblox's loading screen). known: the window could be looked at.
func robloxLooksLoaded(pid uint32) (loaded, known bool) {
	h := robloxWindow(pid)
	if h == 0 || iconic(h) {
		return false, false
	}
	pix, w, hgt, ok := captureClient(h)
	if !ok {
		return false, false
	}
	return looksLoaded(pix, w, hgt)
}

// --- headless client ---

var procSetProcessInformation = kernel32DLL.NewProc("SetProcessInformation")

// hides the process's visible windows; returns the ones it hid
func hideWindowsOf(pid uint32) []uintptr {
	var hid []uintptr
	for _, h := range windowsOf(pid) {
		procShowWindow.Call(h, 0) // SW_HIDE
		hid = append(hid, h)
	}
	return hid
}

// Roblox's game window(s), shown or hidden (to bring back one hidden before the app restarted)
func gameWindowsOf(pid uint32) []uintptr {
	var out []uintptr
	eachWindow(func(h uintptr) bool {
		if windowPID(h) == pid && windowText(procGetClassNameW, h) == "WINDOWSCLIENT" {
			out = append(out, h)
		}
		return true
	})
	return out
}

func showWindows(list []uintptr) {
	for _, h := range list {
		procShowWindow.Call(h, 5) // SW_SHOW
	}
}

// idle priority and Windows' power-saving mode ("efficiency mode"), or back to normal
func setLowPower(pid uint32, on bool) {
	h, err := syscall.OpenProcess(accessSetInfo|accessQueryLimited, false, pid)
	if err != nil {
		return
	}
	defer syscall.CloseHandle(h)
	class := uintptr(0x20) // NORMAL_PRIORITY_CLASS
	if on {
		class = 0x40 // IDLE_PRIORITY_CLASS
	}
	procSetPriorityClass.Call(uintptr(h), class)
	if procSetProcessInformation.Find() == nil {
		state := struct{ Version, ControlMask, StateMask uint32 }{1, 1, 0} // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
		if on {
			state.StateMask = 1
		}
		procSetProcessInformation.Call(uintptr(h), 4, uintptr(unsafe.Pointer(&state)), unsafe.Sizeof(state)) // ProcessPowerThrottling
	}
}
