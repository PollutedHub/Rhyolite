package main

// Loading screen: while Roblox joins a game (from the app, the Roblox app, or a teleport), a
// RhyoliteLoader window covers Roblox's own loading screen and shows the Rhyolite one instead.
// Joining / loaded is read from Roblox's log for that window, so no executor is needed.
//
// Also here: "no system tray" closes Roblox when its window is closed instead of letting it
// keep running in the tray.

import (
	"bytes"
	"encoding/json"
	"fmt"
	"net/http"
	"os"
	"regexp"
	"sync"
	"time"
)

type loadState struct {
	PID     uint32 `json:"pid"`
	Step    int    `json:"step"` // 1 joining the server, 2 loading the game, 3 ready
	Stage   string `json:"stage"`
	PlaceID int64  `json:"placeId"`
	Since   int64  `json:"since"`  // unix ms the join started
	Loaded  int64  `json:"loaded"` // unix ms it finished (0 while loading)
	begun   time.Time
	joined  time.Time
	doneAt  time.Time
}

type logTail struct {
	path   string
	offset int64
	rest   []byte
}

var loading struct {
	sync.Mutex
	tails   map[uint32]*logTail
	active  *loadState
	skipped bool
}

var (
	joinLine   = regexp.MustCompile(`! Joining game '[^']*' place (\d+)`)
	joinedHint = [][]byte{[]byte("serverId:"), []byte("Connection accepted"), []byte("UDMUX Address")}
	loadedHint = [][]byte{[]byte("game_join_loadtime"), []byte("GameJoinLoadTime")}
	leftHint   = [][]byte{[]byte("Time to disconnect replication data"), []byte("leaveUGCGame")}
)

func hasAny(line []byte, hints [][]byte) bool {
	for _, h := range hints {
		if bytes.Contains(line, h) {
			return true
		}
	}
	return false
}

// launch settings, cached (read every tick by the watcher)
var launchCache struct {
	sync.Mutex
	s  LaunchSettings
	at time.Time
}

func cachedLaunchSettings() LaunchSettings {
	launchCache.Lock()
	defer launchCache.Unlock()
	if time.Since(launchCache.at) > 2*time.Second {
		launchCache.s = loadLaunchSettings()
		launchCache.at = time.Now()
	}
	return launchCache.s
}

func forgetLaunchCache() {
	launchCache.Lock()
	launchCache.at = time.Time{}
	launchCache.Unlock()
}

func (st *loadState) finish(stage string) {
	if st.Loaded == 0 {
		st.Step, st.Stage = 3, stage
		st.doneAt = time.Now()
		st.Loaded = st.doneAt.UnixMilli()
	}
}

// reads the new lines of a Roblox log
func readNew(t *logTail) [][]byte {
	f, err := os.Open(t.path)
	if err != nil {
		return nil
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil || info.Size() <= t.offset {
		return nil
	}
	size := info.Size() - t.offset
	if size > 8<<20 {
		t.offset = info.Size() - 8<<20
		size = 8 << 20
		t.rest = nil
	}
	buf := make([]byte, size)
	n, _ := f.ReadAt(buf, t.offset)
	t.offset += int64(n)
	data := append(t.rest, buf[:n]...)
	lines := bytes.Split(data, []byte("\n"))
	t.rest = append([]byte{}, lines[len(lines)-1]...)
	return lines[:len(lines)-1]
}

// one pass over the running Roblox windows' logs
func tickLoading(starts map[uint32]int64) {
	loading.Lock()
	defer loading.Unlock()
	if loading.tails == nil {
		loading.tails = map[uint32]*logTail{}
	}
	now := time.Now()
	for pid, started := range starts {
		t := loading.tails[pid]
		if t == nil {
			path := findLogFor(started)
			if path == "" {
				continue
			}
			t = &logTail{path: path}
			// a Roblox that was already running: only what it writes from now on
			if now.Sub(time.UnixMilli(started)) > 30*time.Second {
				if info, err := os.Stat(path); err == nil {
					t.offset = info.Size()
				}
			}
			loading.tails[pid] = t
		}
		for _, line := range readNew(t) {
			if m := joinLine.FindSubmatch(line); m != nil {
				var place int64
				fmt.Sscan(string(m[1]), &place)
				loading.active = &loadState{PID: pid, Step: 1, Stage: "Joining the server", PlaceID: place, Since: now.UnixMilli(), begun: now}
				loading.skipped = false
				continue
			}
			st := loading.active
			if st == nil || st.PID != pid || st.Loaded != 0 {
				continue
			}
			switch {
			case hasAny(line, loadedHint):
				st.finish("Ready")
			case hasAny(line, leftHint):
				st.finish("Left the game")
			case st.Step == 1 && hasAny(line, joinedHint):
				st.Step, st.Stage, st.joined = 2, "Loading the game", now
			}
		}
	}
	for pid := range loading.tails {
		if _, ok := starts[pid]; !ok {
			delete(loading.tails, pid)
		}
	}
	if st := loading.active; st != nil && st.Loaded == 0 {
		_, alive := starts[st.PID]
		switch {
		case !alive:
			st.finish("Closed")
		case st.Step == 2 && now.Sub(st.joined) > 35*time.Second:
			st.finish("Ready") // Roblox didn't log the end of loading; it's long done by now
		case now.Sub(st.begun) > 120*time.Second:
			st.finish("Ready")
		}
	}
}

// should the cover be up, and over which Roblox
func coverTarget() (uint32, bool) {
	loading.Lock()
	defer loading.Unlock()
	st := loading.active
	if st == nil || loading.skipped {
		return 0, false
	}
	// stays up a moment after loading so the page can fade out
	if st.Loaded != 0 && time.Since(st.doneAt) > 900*time.Millisecond {
		return 0, false
	}
	return st.PID, true
}

func watchLoading() {
	for {
		time.Sleep(200 * time.Millisecond)
		s := cachedLaunchSettings()
		if !s.Cover && !s.NoTray {
			overlayHide()
			overlayIdle()
			continue
		}
		starts := robloxStarts()
		if s.NoTray {
			trayCheck(starts)
		}
		if !s.Cover {
			overlayHide()
			overlayIdle()
			continue
		}
		tickLoading(starts)
		if pid, on := coverTarget(); on {
			overlayShow(pid)
		} else {
			overlayHide()
			overlayIdle()
		}
	}
}

// --- page endpoints ---

var thumbCache = struct {
	sync.Mutex
	m     map[int64]string
	asked map[int64]bool
}{m: map[int64]string{}, asked: map[int64]bool{}}

// the game's wide picture (its first thumbnail), looked up in the background
func gameThumb(place int64) string {
	thumbCache.Lock()
	defer thumbCache.Unlock()
	if u, ok := thumbCache.m[place]; ok {
		return u
	}
	if !thumbCache.asked[place] {
		thumbCache.asked[place] = true
		go func() {
			universe, err := placeToUniverse(place)
			if err != nil || universe == 0 {
				return
			}
			var body struct {
				Data []struct {
					Thumbnails []struct {
						State    string `json:"state"`
						ImageURL string `json:"imageUrl"`
					} `json:"thumbnails"`
				} `json:"data"`
			}
			url := fmt.Sprintf("https://thumbnails.roblox.com/v1/games/multiget/thumbnails?universeIds=%d&countPerUniverse=1&size=768x432&format=Png&isCircular=false", universe)
			if robloxGet(url, &body) == nil {
				for _, d := range body.Data {
					for _, t := range d.Thumbnails {
						if t.State == "Completed" && t.ImageURL != "" {
							thumbCache.Lock()
							thumbCache.m[place] = t.ImageURL
							thumbCache.Unlock()
							return
						}
					}
				}
			}
		}()
	}
	return ""
}

func serveLoading(w http.ResponseWriter, r *http.Request) {
	loading.Lock()
	var st loadState
	has := loading.active != nil
	if has {
		st = *loading.active
	}
	skipped := loading.skipped
	loading.Unlock()
	out := map[string]any{"active": has && !skipped}
	if has {
		out["state"] = st
		if g := placeInfo(st.PlaceID); g != nil {
			out["game"] = g
		}
		out["thumb"] = gameThumb(st.PlaceID)
	}
	w.Header().Set("Content-Type", "application/json")
	json.NewEncoder(w).Encode(out)
}

func serveLoadingSkip(w http.ResponseWriter, r *http.Request) {
	loading.Lock()
	loading.skipped = true
	loading.Unlock()
	w.WriteHeader(http.StatusNoContent)
}
