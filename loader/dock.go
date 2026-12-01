package main

// Robloxes view: every open Roblox window shown as a tile inside the app. The Roblox windows stay
// real windows (so mouse, keyboard and controllers work as normal); the app places each one exactly
// over its tile, keeps them on top of the app as it moves / resizes, and hides their own title bar
// and taskbar button while they're in the app. Leaving the view (or closing the app) puts every
// window back how it was.

import (
	"encoding/json"
	"io"
	"net/http"
	"sync"
	"time"
)

type dockSlot struct {
	PID  uint32  `json:"pid"`
	X    float64 `json:"x"` // page pixels, from the top-left of the page
	Y    float64 `json:"y"`
	W    float64 `json:"w"`
	H    float64 `json:"h"`
	Hide bool    `json:"hide"` // in the app but not shown (another one is big / scrolled away): out of sight
	// partly scrolled out of view: only this part (page pixels, from the tile's top-left) shows
	Clip bool    `json:"clip"`
	CX   float64 `json:"cx"`
	CY   float64 `json:"cy"`
	CW   float64 `json:"cw"`
	CH   float64 `json:"ch"`
}

type dockLayout struct {
	On     bool       `json:"on"`
	Parked bool       `json:"parked"` // the view is covered (settings open): move them out of sight
	Hold   bool       `json:"hold"`   // on another tab (Keep Docked): keep the ones already in, out of sight
	VW     float64    `json:"vw"`     // page width (to turn page pixels into screen pixels)
	VH     float64    `json:"vh"`
	Slots  []dockSlot `json:"slots"`
	Holes  []dockRect `json:"holes"` // the app's popups: the Roblox windows are cut there so they show
}

type dockRect struct {
	X float64 `json:"x"`
	Y float64 `json:"y"`
	W float64 `json:"w"`
	H float64 `json:"h"`
}

var dock = struct {
	sync.Mutex
	layout  dockLayout
	seen    time.Time // last report from the page
	running bool
}{}

// POST /roblox/dock: the page's tiles (sent when they change, and every second while shown)
func serveDock(w http.ResponseWriter, r *http.Request) {
	var l dockLayout
	if err := json.NewDecoder(io.LimitReader(r.Body, 1<<16)).Decode(&l); err != nil {
		http.Error(w, "bad json", http.StatusBadRequest)
		return
	}
	dock.Lock()
	dock.layout, dock.seen = l, time.Now()
	start := l.On && !dock.running
	if start {
		dock.running = true
	}
	dock.Unlock()
	if start {
		go dockLoop()
	}
	if !l.On {
		undockAll()
	}
	w.Header().Set("Content-Type", "application/json")
	json.NewEncoder(w).Encode(map[string]any{"docked": dockedPIDs()})
}

func dockLoop() {
	for {
		time.Sleep(30 * time.Millisecond)
		dock.Lock()
		l := dock.layout
		// the page went away: no report for 3 s (a hidden / minimised page reports rarely, so then only
		// when the app window itself is gone)
		stale := (time.Since(dock.seen) > 3*time.Second && !l.Parked) || !uiConnected()
		if !l.On || stale {
			dock.running = false
			dock.layout.On = false
			dock.Unlock()
			undockAll()
			return
		}
		dock.Unlock()
		dockTick(l)
	}
}

func uiConnected() bool {
	if theHub == nil {
		return true
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	return len(theHub.uis) > 0 || time.Since(theHub.lastSeen) < 3*time.Second
}
