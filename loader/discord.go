package main

// Discord Rich Presence: shows on your Discord profile what you're doing in Roblox (the game you're
// playing) or Roblox Studio (the place, the script you're viewing, what you're editing).
//
// It talks to the Discord app on this PC over its local IPC pipe (no Discord login or token here).
// Discord needs an Application ID; you make one (free) at discord.com/developers and paste it in.
// Studio details come from the Rhyolite Presence plugin, which posts them to this app.

import (
	"bytes"
	"crypto/rand"
	_ "embed"
	"encoding/binary"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"runtime"
	"strings"
	"sync"
	"time"
)

type DiscordSettings struct {
	Enabled       bool   `json:"enabled"`
	AppID         string `json:"appId"`
	ShowGame      bool   `json:"showGame"`
	ShowStudio    bool   `json:"showStudio"`
	ShowScripts   bool   `json:"showScripts"`   // script names in Studio
	ShowInstances bool   `json:"showInstances"` // selected instance names in Studio
	ShowButton    bool   `json:"showButton"`    // "View game" button
	ShowApp       bool   `json:"showApp"`       // what you're doing in RhyoliteLoader ("Browsing Games")
	ShowExecutor  bool   `json:"showExecutor"`  // the executor the bridge runs in
}

// RhyoliteLoader's own Discord application, from the update manifest (so nobody needs their own).
// Remembered on this PC for when GitHub can't be reached.
var defaultDiscord struct {
	sync.Mutex
	id string
}

func defaultDiscordPath() string { return filepath.Join(filepath.Dir(dataPath()), "discord-app.txt") }

func setDefaultDiscordID(id string) {
	id = strings.TrimSpace(id)
	if !appIDPattern.MatchString(id) {
		return
	}
	defaultDiscord.Lock()
	changed := defaultDiscord.id != id
	defaultDiscord.id = id
	defaultDiscord.Unlock()
	if changed {
		os.WriteFile(defaultDiscordPath(), []byte(id), 0o644)
	}
}

// RhyoliteLoader's Discord application (the update manifest can change it without a new build)
const builtInDiscordID = "1577298871292403802"

func defaultDiscordID() string {
	defaultDiscord.Lock()
	defer defaultDiscord.Unlock()
	if defaultDiscord.id == "" {
		defaultDiscord.id = builtInDiscordID
		if data, err := os.ReadFile(defaultDiscordPath()); err == nil && appIDPattern.Match(bytes.TrimSpace(data)) {
			defaultDiscord.id = string(bytes.TrimSpace(data))
		}
	}
	return defaultDiscord.id
}

// the Application ID in use: RhyoliteLoader's own Discord app
func (s DiscordSettings) appID() string {
	return defaultDiscordID()
}

// --- what you're doing in the app, reported by its window ---

var appActivity struct {
	sync.Mutex
	text, detail string
	at           time.Time
	since        time.Time
}

func serveAppActivity(w http.ResponseWriter, r *http.Request) {
	var body struct {
		Activity string `json:"activity"`
		Detail   string `json:"detail"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	appActivity.Lock()
	if body.Activity != appActivity.text || appActivity.since.IsZero() {
		appActivity.since = time.Now()
	}
	appActivity.text, appActivity.detail, appActivity.at = cut(body.Activity, 80), cut(body.Detail, 60), time.Now()
	appActivity.Unlock()
	w.WriteHeader(http.StatusNoContent)
}

// "Editing OffLoad (Tap Sim Reborn)"; empty when the app window hasn't said for a while
func currentAppActivity() (string, time.Time) {
	appActivity.Lock()
	defer appActivity.Unlock()
	if appActivity.text == "" || time.Since(appActivity.at) > 70*time.Second {
		return "", time.Time{}
	}
	text := appActivity.text
	if appActivity.detail != "" {
		text += " (" + appActivity.detail + ")"
	}
	return text, appActivity.since
}

var theHub *Hub

// the Roblox the app controls, as the bridge reports it
func bridgeDevice() *Device {
	if theHub == nil {
		return nil
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	if d := theHub.devices[theHub.game]; d != nil {
		copy := *d
		return &copy
	}
	return nil
}

var appIDPattern = regexp.MustCompile(`^\d{15,22}$`)

func discordPath() string { return filepath.Join(filepath.Dir(dataPath()), "discord.json") }

func loadDiscordSettings() DiscordSettings {
	s := DiscordSettings{ShowGame: true, ShowStudio: true, ShowScripts: true, ShowInstances: true, ShowButton: true, ShowApp: true, ShowExecutor: true}
	if data, err := os.ReadFile(discordPath()); err == nil {
		json.Unmarshal(data, &s)
	}
	s.AppID = strings.TrimSpace(s.AppID)
	return s
}

// --- Studio, reported by the plugin ---

type StudioState struct {
	Place         string `json:"place"`
	PlaceID       int64  `json:"placeId"`
	Script        string `json:"script"`
	ScriptClass   string `json:"scriptClass"`
	Selected      string `json:"selected"`
	SelectedClass string `json:"selectedClass"`
	SelectedCount int    `json:"selectedCount"`
	Playing       bool   `json:"playing"`
	at            time.Time
	since         time.Time
}

var studio struct {
	sync.Mutex
	state     StudioState
	place     string
	playingAt time.Time
}

//go:embed plugin/RhyolitePresence.lua
var presencePlugin []byte

func studioPluginPath() string {
	if runtime.GOOS == "darwin" && os.Getenv("RHYOLITELOADER_TEST_ROBLOX") == "" {
		return filepath.Join(homeDir(), "Documents", "Roblox", "Plugins", "RhyolitePresence.lua")
	}
	local := os.Getenv("LOCALAPPDATA")
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		local = dir
	}
	return filepath.Join(local, "Roblox", "Plugins", "RhyolitePresence.lua")
}

func pluginInstalled() bool {
	_, err := os.Stat(studioPluginPath())
	return err == nil
}

// installs (or removes) the Studio plugin; only when asked to in the app
func serveStudioPlugin(w http.ResponseWriter, r *http.Request) {
	var body struct {
		Remove bool `json:"remove"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<10)).Decode(&body)
	path := studioPluginPath()
	var err error
	if body.Remove {
		err = os.Remove(path)
		if os.IsNotExist(err) {
			err = nil
		}
	} else if err = os.MkdirAll(filepath.Dir(path), 0o755); err == nil {
		err = os.WriteFile(path, presencePlugin, 0o644)
	}
	w.Header().Set("Content-Type", "application/json")
	if err != nil {
		json.NewEncoder(w).Encode(map[string]any{"error": err.Error()})
		return
	}
	json.NewEncoder(w).Encode(map[string]any{"installed": pluginInstalled(), "path": path})
}

func serveStudio(w http.ResponseWriter, r *http.Request) {
	var s StudioState
	if json.NewDecoder(io.LimitReader(r.Body, 1<<14)).Decode(&s) != nil {
		http.Error(w, "bad json", http.StatusBadRequest)
		return
	}
	studio.Lock()
	now := time.Now()
	if s.Playing {
		// from the plugin inside a play test: the rest comes from the editing copy
		studio.playingAt = now
		studio.state.Playing = true
		studio.state.at = now
		studio.Unlock()
		w.WriteHeader(http.StatusNoContent)
		return
	}
	s.Playing = time.Since(studio.playingAt) < 8*time.Second
	s.at = now
	s.since = studio.state.since
	if studio.place != s.Place || time.Since(studio.state.at) > 2*time.Minute {
		s.since = now // a new Studio session
	}
	studio.place = s.Place
	studio.state = s
	studio.Unlock()
	w.WriteHeader(http.StatusNoContent)
}

// --- the Discord IPC connection ---

type discordConn struct {
	rw     io.ReadWriteCloser
	appID  string
	user   string
	closed chan struct{}
}

var discord struct {
	sync.Mutex
	conn    *discordConn
	status  string
	last    string // last activity sent (only changes are sent)
	retryAt time.Time
	note    string              // why the last activity was shown plainer
	games   map[uint32][2]int64 // pid -> place, unix seconds it started playing there
}

func writeFrame(w io.Writer, op uint32, payload any) error {
	body, err := json.Marshal(payload)
	if err != nil {
		return err
	}
	var buf bytes.Buffer
	binary.Write(&buf, binary.LittleEndian, op)
	binary.Write(&buf, binary.LittleEndian, uint32(len(body)))
	buf.Write(body)
	_, err = w.Write(buf.Bytes())
	return err
}

func readFrame(r io.Reader) (uint32, []byte, error) {
	var head [8]byte
	if _, err := io.ReadFull(r, head[:]); err != nil {
		return 0, nil, err
	}
	op := binary.LittleEndian.Uint32(head[:4])
	n := binary.LittleEndian.Uint32(head[4:])
	if n > 1<<20 {
		return 0, nil, errors.New("frame too big")
	}
	body := make([]byte, n)
	_, err := io.ReadFull(r, body)
	return op, body, err
}

func nonce() string {
	b := make([]byte, 16)
	rand.Read(b)
	return hex.EncodeToString(b)
}

// connects and says hello with the Application ID (gives up if Discord doesn't answer)
func dialDiscord(appID string) (*discordConn, error) {
	type result struct {
		c   *discordConn
		err error
	}
	done := make(chan result, 1)
	go func() {
		c, err := dialDiscordNow(appID)
		done <- result{c, err}
	}()
	select {
	case r := <-done:
		return r.c, r.err
	case <-time.After(8 * time.Second):
		go func() {
			if r := <-done; r.c != nil {
				r.c.markClosed()
			}
		}()
		return nil, errors.New("Discord didn't answer (is it fully open?)")
	}
}

func dialDiscordNow(appID string) (*discordConn, error) {
	var rw io.ReadWriteCloser
	var err error
	for i := 0; i < 10; i++ {
		if rw, err = openDiscordPipe(i); err == nil {
			break
		}
	}
	if rw == nil {
		return nil, errors.New("Discord isn't open on this PC")
	}
	if err := writeFrame(rw, 0, map[string]any{"v": 1, "client_id": appID}); err != nil {
		rw.Close()
		return nil, err
	}
	op, body, err := readFrame(rw)
	if err != nil {
		rw.Close()
		return nil, errors.New("Discord closed the connection (check the Application ID)")
	}
	var ready struct {
		Evt  string `json:"evt"`
		Code int    `json:"code"`
		Msg  string `json:"message"`
		Data struct {
			Code    int    `json:"code"`
			Message string `json:"message"`
			User    struct {
				Username   string `json:"username"`
				GlobalName string `json:"global_name"`
			} `json:"user"`
		} `json:"data"`
	}
	json.Unmarshal(body, &ready)
	if op == 2 || ready.Evt != "READY" {
		msg := ready.Msg
		if msg == "" {
			msg = ready.Data.Message
		}
		rw.Close()
		if msg == "" {
			msg = "Discord didn't accept it"
		}
		return nil, fmt.Errorf("%s (check the Application ID)", msg)
	}
	c := &discordConn{rw: rw, appID: appID, closed: make(chan struct{})}
	c.user = ready.Data.User.GlobalName
	if c.user == "" {
		c.user = ready.Data.User.Username
	}
	return c, nil
}

// Sends the activity and reads Discord's answer to it. Done one at a time: on Windows the pipe
// can't read and write at once (a waiting read would block the send).
func (c *discordConn) setActivity(activity any) error {
	n := nonce()
	result := make(chan error, 1)
	go func() {
		err := writeFrame(c.rw, 1, map[string]any{
			"cmd":   "SET_ACTIVITY",
			"args":  map[string]any{"pid": os.Getpid(), "activity": activity},
			"nonce": n,
		})
		for i := 0; err == nil && i < 8; i++ {
			op, body, rerr := readFrame(c.rw)
			if rerr != nil {
				err = rerr
				break
			}
			if op == 2 {
				err = errors.New("Discord closed the connection")
				break
			}
			var reply struct {
				Nonce string `json:"nonce"`
				Evt   string `json:"evt"`
				Data  struct {
					Message string `json:"message"`
				} `json:"data"`
			}
			json.Unmarshal(body, &reply)
			if reply.Nonce != n {
				continue // something else Discord sent
			}
			if reply.Evt == "ERROR" {
				result <- discordRefused(reply.Data.Message)
				return
			}
			break
		}
		result <- err
	}()
	select {
	case err := <-result:
		if err != nil {
			if _, refused := err.(discordRefused); !refused {
				c.markClosed()
			}
		}
		return err
	case <-time.After(8 * time.Second):
		c.markClosed()
		return errors.New("Discord didn't answer")
	}
}

// Discord read the activity but said no (the connection is fine)
type discordRefused string

func (e discordRefused) Error() string { return "Discord said: " + string(e) }

func (c *discordConn) markClosed() {
	select {
	case <-c.closed:
	default:
		close(c.closed)
		c.rw.Close()
	}
}

func (c *discordConn) alive() bool {
	select {
	case <-c.closed:
		return false
	default:
		return true
	}
}

func cut(s string, n int) string {
	r := []rune(s)
	if len(r) > n {
		return string(r[:n-1]) + "…"
	}
	return s
}

const rhyoliteLogo = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/web/logo.png"

// what to show right now (nil: nothing)
func buildActivity(s DiscordSettings) map[string]any {
	now := time.Now()
	// Studio, if its plugin reported recently and Studio is still open
	if s.ShowStudio {
		studio.Lock()
		st := studio.state
		studio.Unlock()
		if !st.at.IsZero() && time.Since(st.at) < 25*time.Second && studioRunning() {
			place := st.Place
			if place == "" {
				place = "a place"
			}
			state := "Working on the place"
			switch {
			case st.Playing:
				state = "Play testing"
			case st.Script != "":
				if s.ShowScripts {
					state = "Viewing script " + st.Script
				} else {
					state = "Viewing a script"
				}
			case st.SelectedCount > 1:
				state = fmt.Sprintf("Editing %d instances", st.SelectedCount)
			case st.Selected != "":
				if s.ShowInstances {
					state = "Editing " + st.Selected
					if st.SelectedClass != "" && st.SelectedClass != st.Selected {
						state += " (" + st.SelectedClass + ")"
					}
				} else {
					state = "Editing instances"
				}
			}
			act := map[string]any{
				"type":       0,
				"details":    cut("Editing "+place+" in Roblox Studio", 128),
				"state":      cut(state, 128),
				"timestamps": map[string]any{"start": st.since.Unix()},
				"assets":     map[string]any{"large_image": rhyoliteLogo, "large_text": "Roblox Studio", "small_image": rhyoliteLogo, "small_text": "RhyoliteLoader"},
			}
			if st.PlaceID > 0 {
				if g := placeInfo(st.PlaceID); g != nil && g.Icon != "" {
					act["assets"] = map[string]any{"large_image": g.Icon, "large_text": cut(place, 128), "small_image": rhyoliteLogo, "small_text": "Roblox Studio · RhyoliteLoader"}
				}
			}
			return act
		}
	}
	appText, appSince := "", time.Time{}
	if s.ShowApp {
		appText, appSince = currentAppActivity()
	}
	executor := ""
	dev := bridgeDevice()
	if s.ShowExecutor && dev != nil && dev.Executor != "" && dev.Executor != "nil" {
		executor = dev.Executor
	}

	// a Roblox game: the one the bridge is in, else the newest Roblox window's
	if s.ShowGame {
		starts := robloxStarts()
		discord.Lock()
		if discord.games == nil {
			discord.games = map[uint32][2]int64{}
		}
		var bestPID uint32
		var best [2]int64
		for pid, started := range starts {
			userForProcess(pid, started) // finds its log
			place := placeForProcess(pid)
			if place == 0 {
				continue
			}
			g := discord.games[pid]
			if g[0] != place {
				g = [2]int64{place, now.Unix()}
				discord.games[pid] = g
			}
			if best[0] == 0 || g[1] > best[1] {
				bestPID, best = pid, g
			}
		}
		for pid := range discord.games {
			if _, ok := starts[pid]; !ok {
				delete(discord.games, pid)
			}
		}
		if dev != nil && dev.Place != 0 && (best[0] == 0 || dev.Place != best[0]) {
			// the bridge knows exactly which game (also for a phone / another PC)
			bestPID = 0
			best = [2]int64{dev.Place, dev.Since / 1000}
			for _, g := range discord.games {
				if g[0] == dev.Place {
					best[1] = g[1]
				}
			}
		}
		discord.Unlock()
		if best[0] != 0 {
			name, creator, icon := fmt.Sprintf("Place %d", best[0]), "", ""
			if g := placeInfo(best[0]); g != nil {
				name, creator, icon = g.Name, g.Creator, g.Icon
			}
			details := "Playing " + name
			// second line: what you're doing in RhyoliteLoader, and the executor
			var parts []string
			if appText != "" {
				parts = append(parts, appText)
			}
			if executor != "" {
				parts = append(parts, executor)
			}
			state := strings.Join(parts, " · ")
			if state == "" {
				state = "In game"
				if creator != "" {
					state = "by " + creator
				}
			}
			loading.Lock()
			if st := loading.active; st != nil && bestPID != 0 && st.PID == bestPID && st.Loaded == 0 {
				details, state = "Joining "+name, "Loading..."
			}
			loading.Unlock()
			large := name
			if creator != "" {
				large += " by " + creator
			}
			small := "RhyoliteLoader"
			if executor != "" {
				small += " · " + executor
			}
			act := map[string]any{
				"type":       0,
				"details":    cut(details, 128),
				"state":      cut(state, 128),
				"timestamps": map[string]any{"start": best[1]},
				"assets":     map[string]any{"large_image": rhyoliteLogo, "large_text": cut(large, 128), "small_image": rhyoliteLogo, "small_text": cut(small, 128)},
			}
			if icon != "" {
				act["assets"].(map[string]any)["large_image"] = icon
			}
			if s.ShowButton {
				act["buttons"] = []map[string]string{{"label": "View game", "url": fmt.Sprintf("https://www.roblox.com/games/%d", best[0])}}
			}
			return act
		}
	}
	// not in a game: what you're doing in the app
	if appText != "" {
		return map[string]any{
			"type":       0,
			"details":    cut(appText, 128),
			"state":      "RhyoliteLoader",
			"timestamps": map[string]any{"start": appSince.Unix()},
			"assets":     map[string]any{"large_image": rhyoliteLogo, "large_text": "RhyoliteLoader"},
		}
	}
	return nil
}

func setDiscordStatus(s string) {
	discord.Lock()
	discord.status = s
	discord.Unlock()
}

func watchDiscord() {
	for {
		time.Sleep(3 * time.Second)
		s := loadDiscordSettings()
		discord.Lock()
		c := discord.conn
		discord.Unlock()
		appID := s.appID()
		if !s.Enabled || appID == "" {
			if c != nil {
				c.setActivity(nil)
				c.markClosed()
				discord.Lock()
				discord.conn, discord.last = nil, ""
				discord.Unlock()
			}
			if s.Enabled {
				setDiscordStatus("Waiting for RhyoliteLoader's Discord app")
			} else {
				setDiscordStatus("Off")
			}
			continue
		}
		if c != nil && (!c.alive() || c.appID != appID) {
			c.markClosed()
			c = nil
			discord.Lock()
			discord.conn, discord.last = nil, ""
			discord.Unlock()
		}
		if c == nil {
			discord.Lock()
			wait := time.Now().Before(discord.retryAt)
			discord.Unlock()
			if wait {
				continue
			}
			conn, err := dialDiscord(appID)
			if err != nil {
				setDiscordStatus(err.Error())
				discord.Lock()
				discord.retryAt = time.Now().Add(15 * time.Second)
				discord.Unlock()
				continue
			}
			c = conn
			discord.Lock()
			discord.conn, discord.last = c, ""
			discord.Unlock()
		}
		act := buildActivity(s)
		key, _ := json.Marshal(act)
		discord.Lock()
		changed := string(key) != discord.last
		discord.Unlock()
		if changed {
			var err error
			if act == nil {
				err = c.setActivity(nil)
			} else {
				err = c.setActivity(act)
			}
			refusedNote := ""
			if refused, ok := err.(discordRefused); ok && act != nil {
				// try again plainer: no pictures or button (in case those were what it didn't like)
				plain := map[string]any{}
				for k, v := range act {
					if k != "assets" && k != "buttons" {
						plain[k] = v
					}
				}
				err = c.setActivity(plain)
				refusedNote = " (" + refused.Error() + "; showing it without pictures)"
			}
			if err != nil {
				setDiscordStatus("Couldn't update Discord: " + err.Error())
				c.markClosed()
				discord.Lock()
				discord.conn, discord.last = nil, ""
				discord.retryAt = time.Now().Add(10 * time.Second)
				discord.Unlock()
				continue
			}
			discord.Lock()
			discord.last = string(key)
			discord.note = refusedNote
			discord.Unlock()
		}
		status := "Connected to Discord"
		if c.user != "" {
			status += " as " + c.user
		}
		if act == nil {
			status += " · nothing to show right now"
		} else if d, ok := act["details"].(string); ok {
			status += " · showing \"" + d + "\""
		}
		discord.Lock()
		status += discord.note
		discord.Unlock()
		setDiscordStatus(status)
	}
}

func serveDiscord(w http.ResponseWriter, r *http.Request) {
	if r.Method == http.MethodPost {
		var s DiscordSettings
		if err := json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&s); err != nil {
			http.Error(w, "bad json", http.StatusBadRequest)
			return
		}
		s.AppID = strings.TrimSpace(s.AppID)
		data, _ := json.Marshal(s)
		os.WriteFile(discordPath(), data, 0o644)
		discord.Lock()
		discord.retryAt, discord.last = time.Time{}, ""
		discord.Unlock()
	}
	discord.Lock()
	status := discord.status
	discord.Unlock()
	studio.Lock()
	st := studio.state
	studio.Unlock()
	studioText := ""
	if !st.at.IsZero() && time.Since(st.at) < 25*time.Second {
		studioText = "Studio plugin connected (" + st.Place + ")"
	}
	w.Header().Set("Content-Type", "application/json")
	json.NewEncoder(w).Encode(map[string]any{
		"settings": loadDiscordSettings(), "status": status, "studio": studioText,
		"pluginInstalled": pluginInstalled(), "hasDefault": defaultDiscordID() != "",
	})
}
