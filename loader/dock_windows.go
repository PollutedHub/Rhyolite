//go:build windows

package main

import (
	"encoding/json"
	"fmt"
	"math"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
	"unsafe"
)

var (
	procCombineRgn       = gdi32DLL.NewProc("CombineRgn")
	procEnumChildWindows = user32DLL.NewProc("EnumChildWindows")
	procGetWindow        = user32DLL.NewProc("GetWindow")
	procIsWindow         = user32DLL.NewProc("IsWindow")
)

const (
	wsCaption      = 0x00C00000
	wsThickFrame   = 0x00040000
	wsMaximize     = 0x01000000
	wsPopup        = 0x80000000
	wsExToolWindow = 0x00000080
	wsExAppWindow  = 0x00040000
	gwlStyle       = ^uintptr(15) // -16
	gwlExStyle     = ^uintptr(19) // -20
	swpNoSize      = 0x0001
	swpNoMove      = 0x0002
	swpNoZOrder    = 0x0004
	swpNoActivate  = 0x0010
	swpFrame       = 0x0020
	swpNoOwnerZ    = 0x0200
)

type dockedWin struct {
	HWND   uintptr `json:"hwnd"`
	Style  uintptr `json:"style"`
	Ex     uintptr `json:"ex"`
	Rect   winRect `json:"rect"`
	WasMax bool    `json:"wasMax"`
	last   winRect
	region string // region set on it ("" = none)
}

var docked = struct {
	sync.Mutex
	m      map[uint32]*dockedWin
	app    uintptr
	widget uintptr
	zmode  uintptr // 1: on top (app in use); otherwise the program they sit under
}{m: map[uint32]*dockedWin{}}

func dockPath() string { return filepath.Join(filepath.Dir(dataPath()), "docked.json") }

// (docked locked)
func saveDocked() {
	if len(docked.m) == 0 {
		os.Remove(dockPath())
		return
	}
	data, _ := json.Marshal(docked.m)
	os.WriteFile(dockPath(), data, 0o644)
}

// windows left in the app when it closed unexpectedly get their title bar and taskbar button back
// After an update (keep) they stay where they are: the app's window comes back on Instances and
// carries on placing them (out of sight until then). If it doesn't within 60 s, they go back too.
func restoreDocked(keep bool) {
	data, err := os.ReadFile(dockPath())
	if err != nil {
		return
	}
	var saved map[uint32]*dockedWin
	if json.Unmarshal(data, &saved) == nil {
		for pid, d := range saved {
			if ok, _, _ := procIsWindow.Call(d.HWND); ok == 0 || windowPID(d.HWND) != pid {
				delete(saved, pid)
			}
		}
		if keep && len(saved) > 0 {
			docked.Lock()
			for pid, d := range saved {
				docked.m[pid] = d
				// out of sight until the app's Instances tab places them again
				w, hh := d.Rect.R-d.Rect.L, d.Rect.B-d.Rect.T
				if w <= 0 {
					w, hh = 640, 360
				}
				d.last = winRect{-32000, -32000, -32000 + w, -32000 + hh}
				procSetWindowPos.Call(d.HWND, 0, uintptr(d.last.L), uintptr(d.last.T), uintptr(w), uintptr(hh), swpNoZOrder|swpNoActivate)
			}
			saveDocked()
			docked.Unlock()
			go func() {
				time.Sleep(60 * time.Second)
				dock.Lock()
				running := dock.running
				dock.Unlock()
				if !running {
					undockAll()
				}
			}()
			return
		}
		for _, d := range saved {
			putBack(d)
		}
	}
	os.Remove(dockPath())
}

func dockedPIDs() []uint32 {
	docked.Lock()
	defer docked.Unlock()
	out := []uint32{}
	for pid := range docked.m {
		out = append(out, pid)
	}
	return out
}

func eachChild(parent uintptr, fn func(h uintptr) bool) {
	enumLock.Lock()
	defer enumLock.Unlock()
	enumFn = fn
	procEnumChildWindows.Call(parent, enumCallback, 0)
	enumFn = nil
}

// the app's own window (an Edge / Chrome app window titled ...RhyoliteLoader, not a browser tab)
func findAppWindow() uintptr {
	var found uintptr
	eachWindow(func(h uintptr) bool {
		if !visible(h) || windowText(procGetClassNameW, h) != "Chrome_WidgetWin_1" {
			return true
		}
		t := windowText(procGetWindowTextW, h)
		if strings.HasSuffix(t, "RhyoliteLoader") {
			found = h
			return false
		}
		return true
	})
	return found
}

// where the page is drawn inside the app window
func pageArea(app uintptr) (winRect, bool) {
	var best uintptr
	var bestArea int32
	eachChild(app, func(h uintptr) bool {
		if windowText(procGetClassNameW, h) == "Chrome_RenderWidgetHostHWND" && visible(h) {
			r := clientRect(h)
			if a := (r.R - r.L) * (r.B - r.T); a > bestArea {
				best, bestArea = h, a
			}
		}
		return true
	})
	if best == 0 {
		return winRect{}, false
	}
	return clientRect(best), true
}

func dockWindow(pid uint32, h uintptr) *dockedWin {
	style, _, _ := procGetWindowLongPtrW.Call(h, gwlStyle)
	ex, _, _ := procGetWindowLongPtrW.Call(h, gwlExStyle)
	d := &dockedWin{HWND: h, Style: style, Ex: ex, WasMax: style&wsMaximize != 0}
	if d.WasMax {
		procShowWindow.Call(h, 9) // restore first, so the saved size is the normal one
	}
	procGetWindowRect.Call(h, uintptr(unsafe.Pointer(&d.Rect)))
	// no title bar / border, and no taskbar button while it's in the app
	procShowWindow.Call(h, 0)
	// a borderless "popup" window (like Roblox's own fullscreen): Windows doesn't hold it to a
	// minimum size, so it can shrink to fit its tile
	procSetWindowLongPtrW.Call(h, gwlStyle, (style&^(wsCaption|wsThickFrame|wsMaximize))|wsPopup)
	procSetWindowLongPtrW.Call(h, gwlExStyle, (ex|wsExToolWindow)&^wsExAppWindow)
	procShowWindow.Call(h, 4) // SW_SHOWNOACTIVATE
	procSetWindowPos.Call(h, 0, 0, 0, 0, 0, swpNoMove|swpNoSize|swpNoZOrder|swpNoActivate|swpFrame)
	return d
}

func putBack(d *dockedWin) {
	h := d.HWND
	procSetWindowRgn.Call(h, 0, 1)                                                       // whole window again
	procSetWindowPos.Call(h, ^uintptr(1), 0, 0, 0, 0, swpNoMove|swpNoSize|swpNoActivate) // not on top any more
	procShowWindow.Call(h, 0)
	procSetWindowLongPtrW.Call(h, gwlStyle, d.Style&^wsMaximize)
	procSetWindowLongPtrW.Call(h, gwlExStyle, d.Ex)
	r := d.Rect
	procSetWindowPos.Call(h, 0, uintptr(r.L), uintptr(r.T), uintptr(r.R-r.L), uintptr(r.B-r.T), swpNoZOrder|swpNoActivate|swpFrame)
	procShowWindow.Call(h, 4)
	if d.WasMax {
		procShowWindow.Call(h, 3) // maximised again
	}
}

func undockAll() {
	docked.Lock()
	docked.zmode = 0
	list := docked.m
	docked.m = map[uint32]*dockedWin{}
	saveDocked()
	docked.Unlock()
	for pid, d := range list {
		if ok, _, _ := procIsWindow.Call(d.HWND); ok != 0 && windowPID(d.HWND) == pid {
			putBack(d)
		}
	}
}

func dockTick(l dockLayout) {
	docked.Lock()
	app := docked.app
	docked.Unlock()
	if ok, _, _ := procIsWindow.Call(app); app == 0 || ok == 0 || !visible(app) && !iconic(app) {
		app = findAppWindow()
		docked.Lock()
		docked.app = app
		docked.Unlock()
	}
	if app == 0 {
		return
	}
	parked := l.Parked || iconic(app) || !visible(app)
	area, ok := pageArea(app)
	if !ok {
		area = clientRect(app)
		if l.VW > 0 { // page sits at the bottom of the client area (the title bar is above it)
			sc := float64(area.R-area.L) / l.VW
			area.T = area.B - int32(math.Round(l.VH*sc))
		}
	}
	scale := 1.0
	if l.VW > 0 {
		scale = float64(area.R-area.L) / l.VW
	}

	want := map[uint32]dockSlot{}
	for _, s := range l.Slots {
		want[s.PID] = s
	}
	if l.Hold {
		docked.Lock()
		for pid := range docked.m {
			want[pid] = dockSlot{PID: pid, Hide: true}
		}
		docked.Unlock()
	}
	// windows that left the view (or Roblox closed)
	docked.Lock()
	var gone []*dockedWin
	for pid, d := range docked.m {
		alive, _, _ := procIsWindow.Call(d.HWND)
		if _, keep := want[pid]; !keep || alive == 0 {
			delete(docked.m, pid)
			if alive != 0 {
				gone = append(gone, d)
			}
		}
	}
	docked.Unlock()
	for _, d := range gone {
		putBack(d)
	}

	hwnds := map[uintptr]bool{}
	for pid, s := range want {
		docked.Lock()
		d := docked.m[pid]
		docked.Unlock()
		if d == nil {
			if isHeadless(pid) {
				continue
			}
			h := robloxWindow(pid)
			if h == 0 {
				continue
			}
			d = dockWindow(pid, h)
			docked.Lock()
			docked.m[pid] = d
			saveDocked()
			docked.Unlock()
		}
		hwnds[d.HWND] = true
		var r winRect
		if parked || s.Hide {
			w, hh := d.last.R-d.last.L, d.last.B-d.last.T
			if w <= 0 {
				w, hh = 640, 360
			}
			r = winRect{-32000, -32000, -32000 + w, -32000 + hh}
		} else {
			r = winRect{
				L: area.L + int32(math.Round(s.X*scale)), T: area.T + int32(math.Round(s.Y*scale)),
				R: area.L + int32(math.Round((s.X+s.W)*scale)), B: area.T + int32(math.Round((s.Y+s.H)*scale)),
			}
		}
		if r != d.last {
			d.last = r
			procSetWindowPos.Call(d.HWND, 0, uintptr(r.L), uintptr(r.T), uintptr(r.R-r.L), uintptr(r.B-r.T), swpNoZOrder|swpNoActivate|swpNoOwnerZ)
		}
		// the part that shows: cut to the scroll area, and around the app's popups
		var keepR winRect
		var holes []winRect
		if !parked && !s.Hide {
			keepR = winRect{0, 0, r.R - r.L, r.B - r.T}
			if s.Clip {
				keepR = winRect{
					L: int32(math.Round(s.CX * scale)), T: int32(math.Round(s.CY * scale)),
					R: int32(math.Round((s.CX + s.CW) * scale)), B: int32(math.Round((s.CY + s.CH) * scale)),
				}
			}
			for _, hl := range l.Holes {
				hr := winRect{
					L: area.L + int32(math.Round(hl.X*scale)) - r.L, T: area.T + int32(math.Round(hl.Y*scale)) - r.T,
					R: area.L + int32(math.Round((hl.X+hl.W)*scale)) - r.L, B: area.T + int32(math.Round((hl.Y+hl.H)*scale)) - r.T,
				}
				if hr.R > keepR.L && hr.L < keepR.R && hr.B > keepR.T && hr.T < keepR.B {
					holes = append(holes, hr)
				}
			}
		}
		sig := ""
		if s.Clip || len(holes) > 0 {
			sig = fmt.Sprint(keepR, holes)
		}
		if sig != d.region {
			d.region = sig
			if sig == "" {
				procSetWindowRgn.Call(d.HWND, 0, 1)
			} else if rgn, _, _ := procCreateRectRgn.Call(uintptr(keepR.L), uintptr(keepR.T), uintptr(keepR.R), uintptr(keepR.B)); rgn != 0 {
				for _, hr := range holes {
					if cut, _, _ := procCreateRectRgn.Call(uintptr(hr.L), uintptr(hr.T), uintptr(hr.R), uintptr(hr.B)); cut != 0 {
						procCombineRgn.Call(rgn, rgn, cut, 4) // RGN_DIFF
						procDeleteObject.Call(cut)
					}
				}
				procSetWindowRgn.Call(d.HWND, rgn, 1) // Windows owns the region from here
			}
		}
	}
	// While you're using the app or one of its Roblox windows, they're kept "always on top", so
	// clicking the app never covers them (no flash). When you switch to another program they drop to
	// just under it (still above the app).
	if !parked && len(hwnds) > 0 {
		fg, _, _ := procGetForegroundWindow.Call()
		ours := fg == app || hwnds[fg]
		docked.Lock()
		mode := docked.zmode
		docked.Unlock()
		switch {
		case ours:
			if mode != 1 || !allTopmost(hwnds) {
				for h := range hwnds {
					procSetWindowPos.Call(h, ^uintptr(0), 0, 0, 0, 0, swpNoMove|swpNoSize|swpNoActivate) // HWND_TOPMOST
				}
				mode = 1
			}
		case fg != 0 && !isTopmost(fg) && mode != fg:
			for h := range hwnds {
				procSetWindowPos.Call(h, fg, 0, 0, 0, 0, swpNoMove|swpNoSize|swpNoActivate) // just under it (no longer on top)
			}
			mode = fg
		}
		docked.Lock()
		docked.zmode = mode
		docked.Unlock()
	}
}

func clientRect(h uintptr) winRect {
	x, y, w, hh := clientArea(h)
	return winRect{x, y, x + w, y + hh}
}

// a Roblox with a window on screen (in the app or not); one closed to the tray has none
func hasGameWindow(pid uint32) bool {
	docked.Lock()
	_, in := docked.m[pid]
	docked.Unlock()
	return in || robloxWindow(pid) != 0
}

func isTopmost(h uintptr) bool {
	ex, _, _ := procGetWindowLongPtrW.Call(h, gwlExStyle)
	return ex&0x8 != 0 // WS_EX_TOPMOST
}

func allTopmost(list map[uintptr]bool) bool {
	for h := range list {
		if !isTopmost(h) {
			return false
		}
	}
	return true
}

// the process whose window you're using
func foregroundPID() uint32 {
	fg, _, _ := procGetForegroundWindow.Call()
	if fg == 0 {
		return 0
	}
	return windowPID(fg)
}

func releaseThrottles() {} // (Windows' cap is a job object)
