package main

// Which Roblox has each log file open. Roblox keeps its log open while it runs, so Windows' Restart
// Manager (the thing behind "this file is in use by ...") says exactly which process a log belongs to.
// That beats pairing logs with processes by start time, which mixes accounts up when several Roblox
// start together.

import (
	"sync"
	"syscall"
	"time"
	"unsafe"
)

var (
	rstrtmgr        = syscall.NewLazyDLL("rstrtmgr.dll")
	procRmStart     = rstrtmgr.NewProc("RmStartSession")
	procRmRegister  = rstrtmgr.NewProc("RmRegisterResources")
	procRmGetList   = rstrtmgr.NewProc("RmGetList")
	procRmEnd       = rstrtmgr.NewProc("RmEndSession")
	ownerCache      = map[string]uint32{}    // a log's owner never changes
	ownerMiss       = map[string]time.Time{} // nobody had it open (looked again after a while)
	ownerCacheMutex sync.Mutex
)

type rmProcessInfo struct {
	PID         uint32
	Start       syscall.Filetime
	AppName     [256]uint16
	ServiceName [64]uint16
	AppType     uint32
	AppStatus   uint32
	TSSessionID uint32
	Restartable int32
}

// the process (among pids) that has this file open, or 0
func fileOwner(path string, pids map[uint32]bool) uint32 {
	if procRmStart.Find() != nil {
		return 0
	}
	var session uint32
	key := make([]uint16, 64)
	if r, _, _ := procRmStart.Call(uintptr(unsafe.Pointer(&session)), 0, uintptr(unsafe.Pointer(&key[0]))); r != 0 {
		return 0
	}
	defer procRmEnd.Call(uintptr(session))
	p, err := syscall.UTF16PtrFromString(path)
	if err != nil {
		return 0
	}
	files := []*uint16{p}
	if r, _, _ := procRmRegister.Call(uintptr(session), 1, uintptr(unsafe.Pointer(&files[0])), 0, 0, 0, 0); r != 0 {
		return 0
	}
	var info [16]rmProcessInfo
	needed, count, reasons := uint32(0), uint32(len(info)), uint32(0)
	r, _, _ := procRmGetList.Call(uintptr(session), uintptr(unsafe.Pointer(&needed)), uintptr(unsafe.Pointer(&count)), uintptr(unsafe.Pointer(&info[0])), uintptr(unsafe.Pointer(&reasons)))
	if r != 0 {
		return 0
	}
	for i := uint32(0); i < count && i < uint32(len(info)); i++ {
		if pids[info[i].PID] {
			return info[i].PID
		}
	}
	return 0
}

// log path -> the Roblox (among pids) that has it open
func logOwners(paths []string, pids map[uint32]bool) map[string]uint32 {
	out := map[string]uint32{}
	for _, path := range paths {
		ownerCacheMutex.Lock()
		pid, ok := ownerCache[path]
		missAt, missed := ownerMiss[path]
		ownerCacheMutex.Unlock()
		if ok {
			if pids[pid] {
				out[path] = pid
			}
			continue
		}
		if missed && time.Since(missAt) < 15*time.Second {
			continue
		}
		pid = fileOwner(path, pids)
		ownerCacheMutex.Lock()
		if pid != 0 {
			ownerCache[path] = pid
			delete(ownerMiss, path)
			out[path] = pid
		} else {
			ownerMiss[path] = time.Now()
		}
		ownerCacheMutex.Unlock()
	}
	return out
}
