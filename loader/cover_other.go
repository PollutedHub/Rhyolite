//go:build !windows

package main

// Not Windows: there's no Roblox window to cover. The log watching still runs (for tests).

var coverShownFor uint32 // the Roblox the cover would be over (tests read it)

func robloxStarts() map[uint32]int64 {
	out := map[uint32]int64{}
	if fakeOn {
		for _, p := range fake_listProcesses() {
			out[p.PID] = p.Started
		}
		return out
	}
	for _, r := range robloxProcs() { // (not listProcesses: that looks up accounts, which calls this)
		out[r.pid] = r.started
	}
	return out
}

func overlayShow(pid uint32)            { coverShownFor = pid }
func overlayHide()                      { coverShownFor = 0 }
func overlayIdle()                      {}
func trayCheck(starts map[uint32]int64) {}

func overlayKill() {}

func robloxLooksLoaded(pid uint32) (bool, bool) { return false, false }

func hideWindowsOf(pid uint32) []uintptr { return nil }
func showWindows(list []uintptr)         {}
func gameWindowsOf(pid uint32) []uintptr { return nil }
func setLowPower(pid uint32, on bool)    {}
