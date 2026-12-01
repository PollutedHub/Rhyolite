//go:build windows

package main

// Opening the exe again while it's running brings the existing window to the front instead of
// opening another one.

import (
	"os/exec"
	"strings"
	"syscall"
	"unsafe"
)

var (
	user32DLL               = syscall.NewLazyDLL("user32.dll")
	procEnumWindows         = user32DLL.NewProc("EnumWindows")
	procGetWindowTextW      = user32DLL.NewProc("GetWindowTextW")
	procGetClassNameW       = user32DLL.NewProc("GetClassNameW")
	procIsWindowVisible     = user32DLL.NewProc("IsWindowVisible")
	procIsIconic            = user32DLL.NewProc("IsIconic")
	procShowWindow          = user32DLL.NewProc("ShowWindow")
	procSetForegroundWindow = user32DLL.NewProc("SetForegroundWindow")
)

func windowText(proc *syscall.LazyProc, h uintptr) string {
	buf := make([]uint16, 256)
	proc.Call(h, uintptr(unsafe.Pointer(&buf[0])), uintptr(len(buf)))
	return syscall.UTF16ToString(buf)
}

// returns true if a RhyoliteLoader window was found and brought to the front
func focusExisting() bool {
	var found uintptr
	callback := syscall.NewCallback(func(h, _ uintptr) uintptr {
		if visible, _, _ := procIsWindowVisible.Call(h); visible == 0 {
			return 1
		}
		// our window is an Edge / Chrome app window whose title ends in "RhyoliteLoader"
		if windowText(procGetClassNameW, h) != "Chrome_WidgetWin_1" {
			return 1
		}
		if strings.Contains(windowText(procGetWindowTextW, h), "RhyoliteLoader") {
			found = h
			return 0
		}
		return 1
	})
	procEnumWindows.Call(callback, 0)
	if found == 0 {
		return false
	}
	if minimised, _, _ := procIsIconic.Call(found); minimised != 0 {
		procShowWindow.Call(found, 9) // restore
	}
	procSetForegroundWindow.Call(found)
	return true
}

func unixAppWindow() *exec.Cmd { return nil }
func installDesktopEntry()     {}
