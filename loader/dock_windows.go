//go:build windows

package main

import (
	"encoding/json"
	"math"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"unsafe"
)

var (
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
}

var docked = struct {
	sync.Mutex
	m      map[uint32]*dockedWin
	app    uintptr
	widget uintptr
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
func restoreDocked() {
	data, err := os.ReadFile(dockPath())
	if err != nil {
		return
	}
	var saved map[uint32]*dockedWin
	if json.Unmarshal(data, &saved) == nil {
		for pid, d := range saved {
			if ok, _, _ := procIsWindow.Call(d.HWND); ok != 0 && windowPID(d.HWND) == pid {
				putBack(d)
			}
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

// is h above the app window in the z-order
func aboveApp(app uintptr, want map[uintptr]bool) bool {
	left := len(want)
	h := app
	for i := 0; i < 2000 && left > 0; i++ {
		prev, _, _ := procGetWindow.Call(h, 3) // GW_HWNDPREV: the window above
		if prev == 0 {
			break
		}
		if want[prev] {
			left--
		}
		h = prev
	}
	return left == 0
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
	}
	// when the app is clicked it comes to the front: put the Roblox windows back on top of it
	if !parked && len(hwnds) > 0 {
		if fg, _, _ := procGetForegroundWindow.Call(); fg == app && !aboveApp(app, hwnds) {
			// another program can't simply raise a window over the one in front, but making it
			// "always on top" and then not, leaves it at the front, above the app
			for h := range hwnds {
				procSetWindowPos.Call(h, ^uintptr(0), 0, 0, 0, 0, swpNoMove|swpNoSize|swpNoActivate) // HWND_TOPMOST (-1)
				procSetWindowPos.Call(h, ^uintptr(1), 0, 0, 0, 0, swpNoMove|swpNoSize|swpNoActivate) // HWND_NOTOPMOST (-2)
			}
		}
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
