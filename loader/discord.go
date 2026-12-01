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
	ShowIdle      bool   `json:"showIdle"`      // "In RhyoliteLoader" when nothing else is going on
}

var appIDPattern = regexp.MustCompile(`^\d{15,22}$`)

func discordPath() string { return filepath.Join(filepath.Dir(dataPath()), "discord.json") }

func loadDiscordSettings() DiscordSettings {
	s := DiscordSettings{ShowGame: true, ShowStudio: true, ShowScripts: true, ShowInstances: true, ShowButton: true}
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
	conn     *discordConn
	status   string
	last     string // last activity sent (only changes are sent)
	retryAt  time.Time
	games    map[uint32][2]int64 // pid -> place, unix seconds it started playing there
	idleFrom int64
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

// connects and says hello with the Application ID
func dialDiscord(appID string) (*discordConn, error) {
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
	go func() {
		// answers have to be read so the pipe doesn't fill up
		for {
			op, _, err := readFrame(rw)
			if err != nil || op == 2 {
				break
			}
		}
		close(c.closed)
	}()
	return c, nil
}

func (c *discordConn) setActivity(activity any) error {
	return writeFrame(c.rw, 1, map[string]any{
		"cmd":   "SET_ACTIVITY",
		"args":  map[string]any{"pid": os.Getpid(), "activity": activity},
		"nonce": nonce(),
	})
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
	// a Roblox game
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
		discord.Unlock()
		if best[0] != 0 {
			name, creator, icon := fmt.Sprintf("Place %d", best[0]), "", ""
			if g := placeInfo(best[0]); g != nil {
				name, creator, icon = g.Name, g.Creator, g.Icon
			}
			details := "Playing " + name
			state := "In game"
			if creator != "" {
				state = "by " + creator
			}
			loading.Lock()
			if st := loading.active; st != nil && st.PID == bestPID && st.Loaded == 0 {
				details, state = "Joining "+name, "Loading..."
			}
			loading.Unlock()
			act := map[string]any{
				"type":       0,
				"details":    cut(details, 128),
				"state":      cut(state, 128),
				"timestamps": map[string]any{"start": best[1]},
				"assets":     map[string]any{"large_image": rhyoliteLogo, "large_text": cut(name, 128), "small_image": rhyoliteLogo, "small_text": "RhyoliteLoader"},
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
	if s.ShowIdle {
		discord.Lock()
		if discord.idleFrom == 0 {
			discord.idleFrom = now.Unix()
		}
		from := discord.idleFrom
		discord.Unlock()
		return map[string]any{
			"type":       0,
			"details":    "In RhyoliteLoader",
			"timestamps": map[string]any{"start": from},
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
		if !s.Enabled || !appIDPattern.MatchString(s.AppID) {
			if c != nil {
				c.setActivity(nil)
				c.rw.Close()
				discord.Lock()
				discord.conn, discord.last = nil, ""
				discord.Unlock()
			}
			if s.Enabled {
				setDiscordStatus("Paste your Discord Application ID")
			} else {
				setDiscordStatus("Off")
			}
			continue
		}
		if c != nil && (!c.alive() || c.appID != s.AppID) {
			c.rw.Close()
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
			conn, err := dialDiscord(s.AppID)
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
			if err != nil {
				c.rw.Close()
				discord.Lock()
				discord.conn, discord.last = nil, ""
				discord.Unlock()
				continue
			}
			discord.Lock()
			discord.last = string(key)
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
		"pluginInstalled": pluginInstalled(),
	})
}
