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
	"path/filepath"
	"regexp"
	"strconv"
	"sync"
	"time"
)

type loadState struct {
	PID     uint32 `json:"pid"`
	Step    int    `json:"step"` // 0 starting Roblox, 1 joining the server, 2 loading the game, 3 ready
	Stage   string `json:"stage"`
	PlaceID int64  `json:"placeId"`
	Since   int64  `json:"since"`  // unix ms this launch / join started (the page starts over when it changes)
	StepAt  int64  `json:"stepAt"` // unix ms the current step started
	Loaded  int64  `json:"loaded"` // unix ms it finished (0 while loading)
	begun   time.Time
	joined  time.Time
	doneAt  time.Time
	leftAt  time.Time // left a server; finishes unless it joins another soon (teleports)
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
	seen    map[uint32]bool // Roblox processes seen so far (a new one means Roblox is starting)
	ticked  bool
}

// noteLaunch: the app is launching Roblox; the cover goes up straight away ("Starting Roblox")
func noteLaunch(place int64) {
	if !cachedLaunchSettings().Cover {
		coverNote("launch (place %d): loading screen is switched off", place)
		return
	}
	coverNote("launch (place %d): loading screen up", place)
	now := time.Now()
	loading.Lock()
	loading.active = &loadState{Step: 0, Stage: "Starting Roblox", PlaceID: place, Since: now.UnixMilli(), StepAt: now.UnixMilli(), begun: now}
	loading.skipped = false
	loading.Unlock()
}

// (loading locked) moves the current launch to a step, keeping the same launch for the page
func (st *loadState) to(step int, stage string, now time.Time) {
	st.Step, st.Stage, st.StepAt = step, stage, now.UnixMilli()
}

// (loading locked) is there a launch / join in progress that this pid's lines belong to
func (st *loadState) waitingFor(pid uint32) bool {
	return st != nil && st.Loaded == 0 && (st.PID == pid || st.PID == 0)
}

var (
	joinLine   = regexp.MustCompile(`! Joining game '[^']*' place (\d+)`)
	joinedHint = [][]byte{[]byte("serverId:"), []byte("Connection accepted"), []byte("UDMUX Address")}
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

// A short log of what the loading screen did (RhyoliteLoader\cover.log), for when it doesn't show.
var coverLog struct {
	sync.Mutex
	last string
}

func coverNote(format string, args ...any) {
	line := fmt.Sprintf(format, args...)
	coverLog.Lock()
	defer coverLog.Unlock()
	if line == coverLog.last {
		return
	}
	coverLog.last = line
	path := filepath.Join(filepath.Dir(dataPath()), "cover.log")
	if info, err := os.Stat(path); err == nil && info.Size() > 256<<10 {
		os.Rename(path, path+".old")
	}
	if f, err := os.OpenFile(path, os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644); err == nil {
		f.WriteString(time.Now().Format("15:04:05.000") + " " + line + "\n")
		f.Close()
	}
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
		coverNote("done: %s (Roblox %d, after %s)", stage, st.PID, time.Since(st.begun).Round(time.Second))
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
	if loading.seen == nil {
		loading.seen = map[uint32]bool{}
	}
	now := time.Now()
	// a Roblox that just started (from the app, the website or anywhere): "Starting Roblox"
	for pid, started := range starts {
		if loading.seen[pid] {
			continue
		}
		loading.seen[pid] = true
		if !loading.ticked || now.Sub(time.UnixMilli(started)) > 20*time.Second {
			continue
		}
		coverNote("new Roblox process %d", pid)
		if st := loading.active; st != nil && st.Loaded == 0 && st.PID == 0 {
			st.PID = pid // the app's launch: this is its Roblox
		} else if st == nil || st.Loaded != 0 {
			loading.active = &loadState{PID: pid, Step: 0, Stage: "Starting Roblox", Since: now.UnixMilli(), StepAt: now.UnixMilli(), begun: now}
			loading.skipped = false
		}
	}
	for pid := range loading.seen {
		if _, ok := starts[pid]; !ok {
			delete(loading.seen, pid)
		}
	}
	loading.ticked = true

	for pid, started := range starts {
		t := loading.tails[pid]
		if t == nil {
			path := logForPID(pid, started)
			if path == "" {
				coverNote("no log found yet for Roblox %d", pid)
				continue
			}
			coverNote("reading %s for Roblox %d", filepath.Base(path), pid)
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
				coverNote("Roblox %d joining place %d", pid, place)
				if st := loading.active; st.waitingFor(pid) {
					// the same launch carries on: "Starting Roblox" now joining, or a teleport /
					// server move while it was still loading
					st.PID, st.PlaceID, st.leftAt = pid, place, time.Time{}
					st.to(1, "Joining the server", now)
				} else {
					loading.active = &loadState{PID: pid, Step: 1, Stage: "Joining the server", PlaceID: place, Since: now.UnixMilli(), StepAt: now.UnixMilli(), begun: now}
					loading.skipped = false
				}
				continue
			}
			st := loading.active
			if st == nil || st.PID != pid || st.Loaded != 0 {
				continue
			}
			switch {
			// (on a teleport the old server's disconnect is logged just after the new join)
			case hasAny(line, leftHint) && st.Step >= 1 && now.Sub(time.UnixMilli(st.StepAt)) > 4*time.Second:
				if st.leftAt.IsZero() {
					st.leftAt = now
					coverNote("Roblox %d left a server; waiting to see if it joins another", pid)
				}
			case st.Step == 1 && hasAny(line, joinedHint):
				st.to(2, "Loading the game", now)
				st.joined = now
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
		case st.PID == 0 && now.Sub(st.begun) > 45*time.Second:
			st.finish("Roblox didn't start") // the launch never opened Roblox
		case st.PID != 0 && !alive:
			st.finish("Closed")
		case !st.leftAt.IsZero() && now.Sub(st.leftAt) > 12*time.Second:
			st.finish("Left the game")
		case st.Step == 0 && now.Sub(st.begun) > 90*time.Second:
			st.finish("Ready") // Roblox opened but isn't joining a game (e.g. just the Roblox app)
		case st.Step >= 1 && now.Sub(time.UnixMilli(st.Since)) > 180*time.Second:
			st.finish("Ready") // never saw it finish; don't cover Roblox forever
		}
	}
}

// Roblox doesn't log when its own loading screen goes away, so after joining:
//   - the bridge (when it runs from autoexec) says when the game has loaded, or
//   - Roblox's window is looked at (behind the cover): its loading screen is a blurred picture,
//     and once the game shows, its top strip has sharp edges (Roblox's menu buttons, the game's UI).
//
// The cover stays until one of them says the game is showing.
var loadCheck struct {
	at      time.Time
	inGame  int // looks-loaded results in a row
	noImage int // captures that came back blank (capturing doesn't work for this window)
}

var bridgeLoaded = struct {
	sync.Mutex
	at map[int64]time.Time // place id -> when a bridge said that game finished loading
}{at: map[int64]time.Time{}}

// is a bridge (1.16 or newer) connected from this game that hasn't finished loading yet
func bridgeStillLoading(place int64) bool {
	if theHub == nil {
		return false
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	for _, d := range theHub.devices {
		// (a bridge from autoexec can connect before Roblox knows the place: 0)
		if (d.Place == place || d.Place == 0) && !d.Remote && !d.Loaded && bridgeAtLeast(d.Bridge, 1, 16) {
			return true
		}
	}
	return false
}

func bridgeAtLeast(v string, major, minor int) bool {
	var a, b int
	fmt.Sscanf(v, "%d.%d", &a, &b)
	return a > major || (a == major && b >= minor)
}

func noteBridgeLoaded(place int64) {
	bridgeLoaded.Lock()
	bridgeLoaded.at[place] = time.Now()
	bridgeLoaded.Unlock()
}

func checkLoaded() {
	loading.Lock()
	st := loading.active
	if st == nil || st.Loaded != 0 || st.Step < 1 {
		loadCheck.inGame = 0
		loading.Unlock()
		return
	}
	pid, place, stepAt := st.PID, st.PlaceID, time.UnixMilli(st.StepAt)
	since := time.UnixMilli(st.Since)
	loading.Unlock()

	bridgeLoaded.Lock()
	said, ok := bridgeLoaded.at[place]
	bridgeLoaded.Unlock()
	if ok && said.After(since) {
		finishActive(pid, "Ready", "the bridge says the game has loaded")
		return
	}
	// A bridge in this game (one that reports loading properly) knows best: while it says it's still
	// loading, what's on screen doesn't count (its own in-game loading screen looks "loaded")
	if bridgeStillLoading(place) {
		loadCheck.inGame = 0
		return
	}
	// look twice a second, from a moment after joining
	if time.Since(stepAt) < 3*time.Second || time.Since(loadCheck.at) < 450*time.Millisecond {
		return
	}
	loadCheck.at = time.Now()
	loaded, known := robloxLooksLoaded(pid)
	if !known {
		loadCheck.noImage++
		if loadCheck.noImage == 6 {
			coverNote("can't see Roblox's window (it may be minimised or capturing isn't allowed); waiting for the bridge or 3 minutes")
		}
		return
	}
	loadCheck.noImage = 0
	if !loaded {
		loadCheck.inGame = 0
		return
	}
	loadCheck.inGame++
	if loadCheck.inGame >= 2 {
		finishActive(pid, "Ready", "Roblox's loading screen has gone")
	}
}

func finishActive(pid uint32, stage, why string) {
	loading.Lock()
	if st := loading.active; st != nil && st.PID == pid && st.Loaded == 0 {
		coverNote("finished: %s", why)
		st.finish(stage)
	}
	loading.Unlock()
	loadCheck.inGame = 0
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
		if headlessActive() {
			tickHeadless(robloxStarts())
		}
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
		checkLoaded()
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

// the loading page's own size in screen pixels (it reports it with each poll)
var coverPage struct {
	sync.Mutex
	h int32
}

func coverPageHeight() int32 {
	coverPage.Lock()
	defer coverPage.Unlock()
	return coverPage.h
}

func serveLoading(w http.ResponseWriter, r *http.Request) {
	if v, err := strconv.Atoi(r.URL.Query().Get("ph")); err == nil && v > 0 && v < 20000 {
		coverPage.Lock()
		coverPage.h = int32(v)
		coverPage.Unlock()
	}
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
