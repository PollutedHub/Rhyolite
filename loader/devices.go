package main

// Devices: every Roblox connected through the bridge (this PC, or a phone / other computer on the
// same Wi-Fi when that's switched on), with what kind of device it is.
//
// Phones and other computers connect to a second port, 47822, that only serves the game
// connection and needs the pairing code shown in the app. The app itself stays on 127.0.0.1.

import (
	"crypto/rand"
	"crypto/subtle"
	"encoding/json"
	"io"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"sync"
	"time"
)

const LanPort = "47822"

type Device struct {
	ID       int       `json:"id"`
	Player   string    `json:"player"`
	Display  string    `json:"display"`
	UserID   int64     `json:"userId"`
	Place    int64     `json:"place"`
	Platform string    `json:"platform"` // Roblox's own name for it: Windows, OSX, IOS, Android, ...
	Executor string    `json:"executor"`
	Touch    bool      `json:"touch"`
	Keyboard bool      `json:"keyboard"`
	Console  bool      `json:"console"`
	Bridge   string    `json:"bridge"`
	Remote   bool      `json:"remote"`  // connected over Wi-Fi, not from this PC
	Address  string    `json:"address"` // where it connected from
	Since    int64     `json:"since"`
	Active   bool      `json:"active"`
	Loaded   bool      `json:"loaded"` // the game has finished loading
	FpsCap   bool      `json:"fpsCap"` // its executor can cap the FPS (CPU limiter's Auto mode uses it)
	FPS      int       `json:"-"`      // live FPS the bridge reports
	FPSAt    time.Time `json:"-"`
	hello    []byte
}

func (d *Device) fromHello(msg []byte) {
	var h struct {
		Player   string `json:"player"`
		Display  string `json:"display"`
		UserID   int64  `json:"userId"`
		Place    int64  `json:"place"`
		Bridge   string `json:"bridge"`
		Platform string `json:"platform"`
		Executor string `json:"executor"`
		Touch    bool   `json:"touch"`
		Keyboard bool   `json:"keyboard"`
		Console  bool   `json:"console"`
		Loaded   bool   `json:"loaded"`
		FpsCap   bool   `json:"fpscap"`
	}
	if json.Unmarshal(msg, &h) != nil {
		return
	}
	d.Player, d.Display, d.UserID, d.Place, d.Bridge = h.Player, h.Display, h.UserID, h.Place, h.Bridge
	d.Platform, d.Executor, d.Touch, d.Keyboard, d.Console = h.Platform, h.Executor, h.Touch, h.Keyboard, h.Console
	d.Loaded, d.FpsCap = h.Loaded, h.FpsCap
	d.hello = msg
}

// devicesMessage lists the connected devices (h.mu held).
func (h *Hub) devicesMessage() []byte {
	list := []Device{}
	for c, d := range h.devices {
		copy := *d
		copy.Active = c == h.game
		list = append(list, copy)
	}
	sort.Slice(list, func(i, j int) bool { return list[i].ID < list[j].ID })
	lan.Lock()
	on := lan.listener != nil
	lan.Unlock()
	b, _ := json.Marshal(map[string]any{"type": "devices", "devices": list, "lan": on})
	return b
}

func (h *Hub) broadcastDevices() {
	h.broadcast(h.devicesMessage())
}

// --- connections over Wi-Fi ---

type lanSaved struct {
	Enabled bool   `json:"enabled"`
	Code    string `json:"code"`
}

var lan struct {
	sync.Mutex
	listener net.Listener
	saved    lanSaved
	loaded   bool
	err      string
}

func lanPath() string { return filepath.Join(filepath.Dir(dataPath()), "devices.json") }

func newCode() string {
	const letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789" // no 0/O, 1/I
	b := make([]byte, 6)
	rand.Read(b)
	for i := range b {
		b[i] = letters[int(b[i])%len(letters)]
	}
	return string(b)
}

// (lan locked)
func loadLan() {
	if lan.loaded {
		return
	}
	lan.loaded = true
	if data, err := os.ReadFile(lanPath()); err == nil {
		json.Unmarshal(data, &lan.saved)
	}
	if len(lan.saved.Code) != 6 {
		lan.saved.Code = newCode()
	}
}

func saveLan() {
	data, _ := json.Marshal(lan.saved)
	os.WriteFile(lanPath(), data, 0o600)
}

// private network addresses of this PC (what to type on the phone)
func lanAddresses() []string {
	var out []string
	addrs, _ := net.InterfaceAddrs()
	for _, a := range addrs {
		ipnet, ok := a.(*net.IPNet)
		if !ok || ipnet.IP.IsLoopback() {
			continue
		}
		if ip := ipnet.IP.To4(); ip != nil && ip.IsPrivate() {
			out = append(out, ip.String())
		}
	}
	return out
}

// (lan locked)
func startLan(hub *Hub) {
	if lan.listener != nil {
		return
	}
	listener, err := net.Listen("tcp", ":"+LanPort)
	if err != nil {
		lan.err = "Couldn't open port " + LanPort + ": " + err.Error()
		return
	}
	lan.err = ""
	lan.listener = listener
	mux := http.NewServeMux()
	mux.HandleFunc("/game", func(w http.ResponseWriter, r *http.Request) {
		lan.Lock()
		code := lan.saved.Code
		lan.Unlock()
		given := strings.ToUpper(strings.TrimSpace(r.URL.Query().Get("code")))
		if r.Header.Get("Origin") != "" || subtle.ConstantTimeCompare([]byte(given), []byte(code)) != 1 {
			time.Sleep(700 * time.Millisecond) // slows down guessing
			http.Error(w, "wrong pairing code", http.StatusForbidden)
			return
		}
		conn, err := Upgrade(w, r)
		if err != nil {
			return
		}
		host, _, _ := net.SplitHostPort(r.RemoteAddr)
		hub.handleGame(conn, true, host)
	})
	mux.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		http.Error(w, "not found", http.StatusNotFound)
	})
	go (&http.Server{Handler: mux}).Serve(listener)
}

// (lan locked)
func stopLan() {
	if lan.listener != nil {
		lan.listener.Close()
		lan.listener = nil
	}
}

func startLanFromSaved(hub *Hub) {
	lan.Lock()
	loadLan()
	if lan.saved.Enabled {
		startLan(hub)
	}
	lan.Unlock()
}

func serveLan(hub *Hub) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		lan.Lock()
		loadLan()
		if r.Method == http.MethodPost {
			var body struct {
				Enabled bool `json:"enabled"`
				NewCode bool `json:"newCode"`
			}
			json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
			if body.NewCode {
				lan.saved.Code = newCode()
			}
			lan.saved.Enabled = body.Enabled
			if body.Enabled {
				startLan(hub)
			} else {
				stopLan()
			}
			saveLan()
		}
		out := map[string]any{
			"enabled":   lan.listener != nil,
			"code":      lan.saved.Code,
			"port":      LanPort,
			"addresses": lanAddresses(),
			"error":     lan.err,
		}
		lan.Unlock()
		if r.Method == http.MethodPost {
			hub.mu.Lock()
			hub.broadcastDevices()
			hub.mu.Unlock()
		}
		w.Header().Set("Content-Type", "application/json")
		json.NewEncoder(w).Encode(out)
	}
}
