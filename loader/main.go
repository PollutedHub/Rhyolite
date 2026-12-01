// RhyoliteLoader: a desktop window for Rhyolite UIs.
//
// It serves the app page on http://127.0.0.1:47821 and opens it as its own window
// (Edge / Chrome app mode). The Rhyolite Remote Bridge running in your executor
// connects to ws://127.0.0.1:47821/game; the window connects to /ui. Messages are
// passed between the two, so toggles in the window change the game and back.
package main

import (
	"bytes"
	"embed"
	"encoding/json"
	"io/fs"
	"log"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"time"
)

const Port = "47821"
const Address = "127.0.0.1:" + Port
const PageURL = "http://" + Address + "/"

//go:embed web
var webFiles embed.FS

// Hub passes messages between the game (one bridge) and the app windows.
type Hub struct {
	mu       sync.Mutex
	game     *WSConn
	uis      map[*WSConn]bool
	hello    []byte
	libs     []byte
	layout   []byte
	update   []byte
	mirrors  map[string][]byte // live views by id
	values   map[string]json.RawMessage
	lastSeen time.Time
	devices  map[*WSConn]*Device // every connected Roblox; game is the one the app controls
	nextID   int
}

func NewHub() *Hub {
	return &Hub{uis: map[*WSConn]bool{}, values: map[string]json.RawMessage{}, mirrors: map[string][]byte{}, lastSeen: time.Now(), devices: map[*WSConn]*Device{}}
}

func (h *Hub) broadcast(msg []byte) {
	for ui := range h.uis {
		ui.WriteText(msg)
	}
}

func status(connected bool) []byte {
	b, _ := json.Marshal(map[string]any{"type": "game", "connected": connected})
	return b
}

// activate makes conn the Roblox the app shows and controls (h.mu held).
func (h *Hub) activate(conn *WSConn) {
	h.game = conn
	dev := h.devices[conn]
	h.hello, h.libs, h.layout = nil, nil, nil
	h.values = map[string]json.RawMessage{}
	h.mirrors = map[string][]byte{}
	h.broadcast(status(true))
	if dev != nil && dev.hello != nil {
		h.hello = dev.hello
		h.broadcast(dev.hello)
	}
	// ask it to send everything again (older bridges know "refresh")
	conn.WriteText([]byte(`{"type":"activate"}`))
	conn.WriteText([]byte(`{"type":"refresh"}`))
	h.broadcastDevices()
}

func (h *Hub) handleGame(conn *WSConn, remote bool, addr string) {
	h.mu.Lock()
	h.nextID++
	dev := &Device{ID: h.nextID, Remote: remote, Address: addr, Since: time.Now().UnixMilli()}
	h.devices[conn] = dev
	// the newest Roblox is shown; the others stay connected and can be picked in Devices
	h.game = conn
	h.hello, h.libs, h.layout = nil, nil, nil
	h.values = map[string]json.RawMessage{}
	h.mirrors = map[string][]byte{}
	h.broadcast(status(true))
	h.broadcastDevices()
	h.mu.Unlock()

	for {
		msg, err := conn.ReadMessage()
		if err != nil {
			break
		}
		var head struct {
			Type   string                     `json:"type"`
			ID     json.RawMessage            `json:"id"`
			Values map[string]json.RawMessage `json:"values"`
		}
		if json.Unmarshal(msg, &head) != nil {
			continue
		}
		h.mu.Lock()
		if head.Type == "hello" {
			dev.fromHello(msg)
			h.broadcastDevices()
		}
		if head.Type == "loaded" {
			dev.Loaded = true
			var lm struct {
				Place int64 `json:"place"`
			}
			if json.Unmarshal(msg, &lm) == nil && lm.Place != 0 {
				dev.Place = lm.Place
			}
		}
		if head.Type == "loaded" || (head.Type == "hello" && dev.Loaded) {
			noteBridgeLoaded(dev.Place)
		}
		if head.Type == "stats" {
			// live numbers from the bridge (Instances tiles)
			var st struct {
				FPS int `json:"fps"`
			}
			if json.Unmarshal(msg, &st) == nil {
				dev.FPS, dev.FPSAt = st.FPS, time.Now()
			}
			h.mu.Unlock()
			continue
		}
		if head.Type == "exec" || head.Type == "check" || head.Type == "output" {
			// script editor replies: from any device, marked with which one
			var m map[string]any
			if json.Unmarshal(msg, &m) == nil {
				m["device"] = dev.ID
				if b, err := json.Marshal(m); err == nil {
					h.broadcast(b)
				}
			}
			h.mu.Unlock()
			continue
		}
		if h.game != conn {
			h.mu.Unlock()
			continue // not the one shown: only its device details are kept
		}
		switch head.Type {
		case "hello":
			h.hello = msg
		case "libs":
			h.libs = msg
		case "layout":
			h.layout = msg
			h.values = map[string]json.RawMessage{}
		case "mirror":
			// live views come as changes; only a whole one is kept for windows that open later
			if bytes.Contains(msg[:min(len(msg), 200)], []byte(`"full":true`)) || !bytes.Contains(msg[:min(len(msg), 200)], []byte(`"full":`)) {
				h.mirrors[string(head.ID)] = msg
			}
		case "values":
			for k, v := range head.Values {
				h.values[k] = v
			}
		}
		h.broadcast(msg)
		h.mu.Unlock()
	}

	h.mu.Lock()
	delete(h.devices, conn)
	if h.game == conn {
		h.game = nil
		// switch to the newest one still connected
		var next *WSConn
		for c, d := range h.devices {
			if next == nil || d.ID > h.devices[next].ID {
				next = c
			}
		}
		if next != nil {
			h.activate(next)
		} else {
			h.broadcast(status(false))
		}
	}
	h.broadcastDevices()
	h.mu.Unlock()
	conn.Close()
}

func (h *Hub) handleUI(conn *WSConn) {
	h.mu.Lock()
	h.uis[conn] = true
	conn.WriteText(status(h.game != nil))
	version, _ := json.Marshal(map[string]any{"type": "version", "version": Version, "features": features()})
	conn.WriteText(version)
	for _, m := range [][]byte{h.hello, h.libs, h.layout, h.update} {
		if m != nil {
			conn.WriteText(m)
		}
	}
	if len(h.values) > 0 {
		b, _ := json.Marshal(map[string]any{"type": "values", "values": h.values})
		conn.WriteText(b)
	}
	for _, m := range h.mirrors {
		conn.WriteText(m)
	}
	if h.game != nil {
		h.game.WriteText([]byte(`{"type":"refresh"}`)) // live views: send them whole again for this window
	}
	conn.WriteText(h.devicesMessage())
	h.mu.Unlock()

	for {
		msg, err := conn.ReadMessage()
		if err != nil {
			break
		}
		var head struct {
			Type   string `json:"type"`
			ID     int    `json:"id"`
			Device int    `json:"device"`
			Source string `json:"source"`
			Tag    string `json:"tag"`
		}
		json.Unmarshal(msg, &head)
		if head.Type == "execute" || head.Type == "check" {
			// script editor: to the device picked in the editor (or the one shown)
			h.mu.Lock()
			var target *WSConn
			for c, d := range h.devices {
				if d.ID == head.Device || (head.Device == 0 && c == h.game) {
					target = c
				}
			}
			h.mu.Unlock()
			if target == nil {
				b, _ := json.Marshal(map[string]any{"type": "exec", "tag": head.Tag, "ok": false, "error": "That device isn't connected any more", "device": head.Device, "check": head.Type == "check"})
				conn.WriteText(b)
				continue
			}
			kind := "exec"
			if head.Type == "check" {
				kind = "check"
			}
			b, _ := json.Marshal(map[string]any{"type": kind, "source": head.Source, "tag": head.Tag})
			target.WriteText(b)
			continue
		}
		if head.Type == "useDevice" {
			h.mu.Lock()
			for c, d := range h.devices {
				if d.ID == head.ID && c != h.game {
					h.activate(c)
				}
			}
			h.mu.Unlock()
			continue
		}
		h.mu.Lock()
		game := h.game
		h.mu.Unlock()
		if game == nil {
			b, _ := json.Marshal(map[string]any{"type": "error", "text": "Roblox isn't connected. Run the bridge line in your executor first."})
			conn.WriteText(b)
			continue
		}
		game.WriteText(msg)
	}

	h.mu.Lock()
	delete(h.uis, conn)
	h.lastSeen = time.Now()
	h.mu.Unlock()
	conn.Close()
}

// The app page and the bridge are the only things allowed to connect. Browsers always send an
// Origin header, so a web page you visit can't connect to the game endpoint or drive the app.
func originOK(r *http.Request, required bool) bool {
	origin := r.Header.Get("Origin")
	if origin == "" {
		return !required
	}
	return origin == "http://"+Address || origin == "http://localhost:"+Port
}

// The bridge: executors' WebSockets usually send no Origin, but some (often on macOS) send their
// own. Web pages always send an http(s) one (or "null"), so only those are refused, unless it's
// the app's own page.
func bridgeOriginOK(r *http.Request) bool {
	origin := strings.ToLower(strings.TrimSpace(r.Header.Get("Origin")))
	if origin == "" || originOK(r, false) {
		return true
	}
	if origin == "null" || strings.HasPrefix(origin, "http://") || strings.HasPrefix(origin, "https://") {
		return false
	}
	return true
}

var refusedAt time.Time

// tells the app a bridge couldn't connect (once a minute at most), so it's not a silent failure
func bridgeRefused(why string) {
	coverNote("bridge refused: %s", why)
	if theHub == nil || time.Since(refusedAt) < time.Minute {
		return
	}
	refusedAt = time.Now()
	sendAlert("bridge", "A bridge couldn't connect", why)
}

func findBrowser() (string, []string) {
	dataDir := filepath.Join(os.Getenv("LOCALAPPDATA"), "RhyoliteLoader", "window")
	args := []string{
		"--app=" + PageURL,
		"--window-size=1100,760",
		"--user-data-dir=" + dataDir,
		"--no-first-run",
		"--no-default-browser-check",
	}
	candidates := []string{
		filepath.Join(os.Getenv("ProgramFiles(x86)"), `Microsoft\Edge\Application\msedge.exe`),
		filepath.Join(os.Getenv("ProgramFiles"), `Microsoft\Edge\Application\msedge.exe`),
		filepath.Join(os.Getenv("ProgramFiles"), `Google\Chrome\Application\chrome.exe`),
		filepath.Join(os.Getenv("ProgramFiles(x86)"), `Google\Chrome\Application\chrome.exe`),
		filepath.Join(os.Getenv("LOCALAPPDATA"), `Google\Chrome\Application\chrome.exe`),
		filepath.Join(os.Getenv("LOCALAPPDATA"), `BraveSoftware\Brave-Browser\Application\brave.exe`),
	}
	for _, path := range candidates {
		if _, err := os.Stat(path); err == nil {
			return path, args
		}
	}
	return "", nil
}

// openWindow opens the app page as its own window (a Chromium-family browser in app mode). Returns
// the process (nil if it fell back to the default browser, where it opens as a tab).
func openWindow() *exec.Cmd {
	if runtime.GOOS != "windows" {
		if cmd := macNativeWindow(); cmd != nil {
			return cmd
		}
		if cmd := unixAppWindow(); cmd != nil {
			return cmd
		}
		if runtime.GOOS == "darwin" {
			exec.Command("open", PageURL).Start()
		} else {
			exec.Command("xdg-open", PageURL).Start()
		}
		return nil
	}
	if path, args := findBrowser(); path != "" {
		cmd := exec.Command(path, args...)
		if cmd.Start() == nil {
			return cmd
		}
	}
	exec.Command("rundll32", "url.dll,FileProtocolHandler", PageURL).Start()
	return nil
}

func main() {
	if len(os.Args) > 1 && os.Args[1] == "--window" {
		runNativeWindow(PageURL) // macOS: the app's own window (a second copy of the program)
		return
	}
	afterUpdate := len(os.Args) > 1 && os.Args[1] == "--after-update"

	listener, err := net.Listen("tcp", Address)
	if err != nil && afterUpdate {
		// the old version is still closing; wait for the port
		for i := 0; i < 60 && err != nil; i++ {
			time.Sleep(250 * time.Millisecond)
			listener, err = net.Listen("tcp", Address)
		}
	}
	if err != nil {
		// already running: ask it to look for an update too, then show its window
		req, _ := http.NewRequest(http.MethodPost, PageURL+"check-update", nil)
		req.Header.Set("X-Rhyolite", "1")
		if resp, err := (&http.Client{Timeout: 2 * time.Second}).Do(req); err == nil {
			resp.Body.Close()
		}
		// only one at a time: show the window that's already open
		if !focusExisting() {
			openWindow() // it's running but its window was closed
		}
		return
	}
	go cleanupOldExe()

	hub := NewHub()
	theHub = hub
	page, _ := fs.Sub(webFiles, "web")
	mux := http.NewServeMux()
	files := http.FileServer(http.FS(page))
	mux.Handle("/", http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		// never keep an old copy of the page: after an update the window must get the new one
		w.Header().Set("Cache-Control", "no-store")
		files.ServeHTTP(w, r)
	}))
	mux.HandleFunc("/asset/", serveAsset)
	mux.HandleFunc("/game", func(w http.ResponseWriter, r *http.Request) {
		if !bridgeOriginOK(r) {
			http.Error(w, "forbidden", http.StatusForbidden)
			bridgeRefused("it looked like a web page (Origin: " + r.Header.Get("Origin") + ")")
			return
		}
		conn, err := Upgrade(w, r)
		if err != nil {
			bridgeRefused(err.Error())
			return
		}
		hub.handleGame(conn, false, "this PC")
	})
	mux.HandleFunc("/ui", func(w http.ResponseWriter, r *http.Request) {
		if !originOK(r, true) {
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		conn, err := Upgrade(w, r)
		if err != nil {
			return
		}
		hub.handleUI(conn)
	})
	mux.HandleFunc("/quit", func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || !originOK(r, true) {
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		w.WriteHeader(http.StatusNoContent)
		go func() {
			time.Sleep(200 * time.Millisecond)
			undockAll()
			releaseThrottles()
			overlayKill()
			os.Exit(0)
		}()
	})

	server := &http.Server{Handler: mux}
	go func() {
		if err := server.Serve(listener); err != nil && !strings.Contains(err.Error(), "closed") {
			log.Println(err)
		}
	}()
	// "localhost" can mean the IPv6 address (often on macOS): answer there too
	if l6, err := net.Listen("tcp", "[::1]:"+Port); err == nil {
		go server.Serve(l6)
	}

	if afterUpdate {
		// the window that was open reconnects by itself; only open one if it doesn't
		go func() {
			time.Sleep(6 * time.Second)
			hub.mu.Lock()
			none := len(hub.uis) == 0
			hub.mu.Unlock()
			if none {
				openWindow()
			}
		}()
	} else {
		openWindow()
	}

	release := func() {
		server.Close()
		listener.Close()
	}
	checkNow := func(manual bool) { go checkForUpdate(hub, release, manual) }
	checkNow(false)
	// keep checking while it's open, not only at start
	go func() {
		for {
			time.Sleep(10 * time.Minute)
			checkNow(false)
		}
	}()
	// "check for updates" from the window, or from opening the exe again while it's running.
	// Browsers can't add the custom header to a cross-site request, so web pages can't trigger it.
	mux.HandleFunc("/install-update", func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || r.Header.Get("X-Rhyolite") != "1" || !originOK(r, false) {
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		go installUpdate(hub, release)
		w.WriteHeader(http.StatusNoContent)
	})
	mux.HandleFunc("/check-update", func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || r.Header.Get("X-Rhyolite") != "1" || !originOK(r, false) {
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		checkNow(true)
		w.WriteHeader(http.StatusNoContent)
	})

	// Roblox: reading is open (same-origin page only); actions that launch / close / save require the
	// header, which browsers can't add to a cross-site request, so a web page you visit can't fire them.
	guard := func(h http.HandlerFunc) http.HandlerFunc {
		return func(w http.ResponseWriter, r *http.Request) {
			if r.Method != http.MethodPost || r.Header.Get("X-Rhyolite") != "1" || !originOK(r, false) {
				http.Error(w, "forbidden", http.StatusForbidden)
				return
			}
			h(w, r)
		}
	}
	// GET reads: allow the app's own page (same-origin GETs send no Origin header in Chrome) and
	// block a foreign Origin. These only return public Roblox data or local game shortcuts.
	readable := func(h http.HandlerFunc) http.HandlerFunc {
		return func(w http.ResponseWriter, r *http.Request) {
			if !originOK(r, false) {
				http.Error(w, "forbidden", http.StatusForbidden)
				return
			}
			h(w, r)
		}
	}
	mux.HandleFunc("/roblox/search", readable(serveSearch))
	mux.HandleFunc("/roblox/game", readable(serveGame))
	mux.HandleFunc("/roblox/launch", guard(serveLaunch))
	mux.HandleFunc("/roblox/close", guard(serveClose))
	mux.HandleFunc("/roblox/processes", readable(serveProcs))
	mux.HandleFunc("/roblox/kill", guard(serveKill))
	mux.HandleFunc("/roblox/limit", guard(serveLimit))
	mux.HandleFunc("/roblox/trim", guard(serveTrim))
	mux.HandleFunc("/roblox/avatar/", readable(serveAvatar))
	mux.HandleFunc("/roblox/launch-settings", func(w http.ResponseWriter, r *http.Request) {
		if r.Method == http.MethodPost {
			guard(serveLaunchSettings)(w, r)
		} else {
			readable(serveLaunchSettings)(w, r)
		}
	})
	mux.HandleFunc("/devices/lan", func(w http.ResponseWriter, r *http.Request) {
		if r.Method == http.MethodPost {
			guard(serveLan(hub))(w, r)
		} else {
			readable(serveLan(hub))(w, r)
		}
	})
	mux.HandleFunc("/roblox/loading", readable(serveLoading))
	mux.HandleFunc("/roblox/headless", guard(serveHeadless))
	mux.HandleFunc("/roblox/autoclear", guard(serveAutoClear))
	mux.HandleFunc("/roblox/no3d", guard(serveNo3D))
	mux.HandleFunc("/roblox/ramsaver", guard(serveRAMSaver))
	mux.HandleFunc("/audio/levels", readable(serveAudio))
	mux.HandleFunc("/roblox/dock", guard(serveDock))
	serveHTTPBridge(mux, hub)
	go restoreDocked(afterUpdate)
	go installDesktopEntry()
	go watchInstances()
	go watchAutoCPU()
	go watchAlerts()
	go watchAutoClear()
	mux.HandleFunc("/roblox/loading/skip", guard(serveLoadingSkip))
	go func() {
		applyLaunchSettings() // Roblox may have updated (a new version folder) since last time
		startLanFromSaved(hub)
	}()
	go watchLoading()
	mux.HandleFunc("/discord", func(w http.ResponseWriter, r *http.Request) {
		if r.Method == http.MethodPost {
			guard(serveDiscord)(w, r)
		} else {
			readable(serveDiscord)(w, r)
		}
	})
	mux.HandleFunc("/studio", guard(serveStudio))
	mux.HandleFunc("/discord/app", guard(serveAppActivity))
	mux.HandleFunc("/studio/plugin", guard(serveStudioPlugin))
	go watchDiscord()
	mux.HandleFunc("/data", func(w http.ResponseWriter, r *http.Request) {
		if r.Method == http.MethodPost {
			guard(serveData)(w, r)
		} else {
			readable(serveData)(w, r)
		}
	})

	// Close when the window has been gone for a while (the page reconnects on reload,
	// so a short gap is fine).
	for {
		time.Sleep(3 * time.Second)
		hub.mu.Lock()
		empty := len(hub.uis) == 0
		idle := time.Since(hub.lastSeen)
		hub.mu.Unlock()
		if empty && idle > 12*time.Second {
			undockAll()
			releaseThrottles()
			overlayKill()
			os.Exit(0)
		}
		if !empty {
			hub.mu.Lock()
			hub.lastSeen = time.Now()
			hub.mu.Unlock()
		}
	}
}
