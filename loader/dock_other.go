//go:build !windows

package main

import "sync"

// Not Windows: there are no Roblox windows to place. The layout is kept so tests can check it.
var dockSeen = struct {
	sync.Mutex
	pids []uint32
}{}

func restoreDocked(keep bool) {}

func dockedPIDs() []uint32 {
	dockSeen.Lock()
	defer dockSeen.Unlock()
	return append([]uint32{}, dockSeen.pids...)
}

func undockAll() {
	dockSeen.Lock()
	dockSeen.pids = nil
	dockSeen.Unlock()
}

func dockTick(l dockLayout) {
	if l.Hold {
		return
	}
	var pids []uint32
	for _, s := range l.Slots {
		pids = append(pids, s.PID)
	}
	dockSeen.Lock()
	dockSeen.pids = pids
	dockSeen.Unlock()
}

func hasGameWindow(pid uint32) bool { return true } // (no way to check here; it's in the list)

func foregroundPID() uint32 {
	if fakeOn {
		return 4242
	}
	return 0
}
