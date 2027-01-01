package main

// Talks to Roblox's public (no-auth) GET APIs so the Games tab can browse and open games, and
// launches / closes Roblox on this PC. No account tokens are touched anywhere: Launch opens the
// game as whatever account is already signed into the Roblox app, via Roblox's own deep link.

import (
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	neturl "net/url"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"runtime"
	"strconv"
	"strings"
	"sync"
	"time"
)

var robloxClient = &http.Client{Timeout: 15 * time.Second}

type Game struct {
	PlaceID    int64  `json:"placeId"`
	UniverseID int64  `json:"universeId"`
	Name       string `json:"name"`
	Playing    int64  `json:"playing"`
	Up         int64  `json:"up"`
	Down       int64  `json:"down"`
	Icon       string `json:"icon,omitempty"`
	Creator    string `json:"creator,omitempty"`
	Desc       string `json:"desc,omitempty"`
}

func robloxGet(url string, out any) error {
	req, _ := http.NewRequest(http.MethodGet, url, nil)
	req.Header.Set("Accept", "application/json")
	resp, err := robloxClient.Do(req)
	if err != nil {
		return err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return fmt.Errorf("%s: %s", url, resp.Status)
	}
	return json.NewDecoder(io.LimitReader(resp.Body, 4<<20)).Decode(out)
}

// icons for several universes at once -> universeId -> image url
func fetchIcons(ids []int64) map[int64]string {
	out := map[int64]string{}
	if len(ids) == 0 {
		return out
	}
	parts := make([]string, len(ids))
	for i, id := range ids {
		parts[i] = strconv.FormatInt(id, 10)
	}
	url := "https://thumbnails.roblox.com/v1/games/icons?universeIds=" + strings.Join(parts, ",") +
		"&size=256x256&format=Png&returnPolicy=PlaceHolder"
	var body struct {
		Data []struct {
			TargetID int64  `json:"targetId"`
			State    string `json:"state"`
			ImageURL string `json:"imageUrl"`
		} `json:"data"`
	}
	if robloxGet(url, &body) == nil {
		for _, d := range body.Data {
			if d.State == "Completed" && d.ImageURL != "" {
				out[d.TargetID] = d.ImageURL
			}
		}
	}
	return out
}

// placeId -> universeId
func placeToUniverse(placeID int64) (int64, error) {
	var body struct {
		UniverseID int64 `json:"universeId"`
	}
	err := robloxGet(fmt.Sprintf("https://apis.roblox.com/universes/v1/places/%d/universe", placeID), &body)
	return body.UniverseID, err
}

func gameDetails(universeIDs []int64) map[int64]*Game {
	out := map[int64]*Game{}
	if len(universeIDs) == 0 {
		return out
	}
	parts := make([]string, len(universeIDs))
	for i, id := range universeIDs {
		parts[i] = strconv.FormatInt(id, 10)
	}
	ids := strings.Join(parts, ",")

	var det struct {
		Data []struct {
			ID          int64  `json:"id"`
			RootPlaceID int64  `json:"rootPlaceId"`
			Name        string `json:"name"`
			Playing     int64  `json:"playing"`
			Description string `json:"description"`
			Creator     struct {
				Name string `json:"name"`
			} `json:"creator"`
		} `json:"data"`
	}
	if robloxGet("https://games.roblox.com/v1/games?universeIds="+ids, &det) == nil {
		for _, d := range det.Data {
			out[d.ID] = &Game{PlaceID: d.RootPlaceID, UniverseID: d.ID, Name: d.Name, Playing: d.Playing, Desc: d.Description, Creator: d.Creator.Name}
		}
	}
	var votes struct {
		Data []struct {
			ID        int64 `json:"id"`
			UpVotes   int64 `json:"upVotes"`
			DownVotes int64 `json:"downVotes"`
		} `json:"data"`
	}
	if robloxGet("https://games.roblox.com/v1/games/votes?universeIds="+ids, &votes) == nil {
		for _, v := range votes.Data {
			if g := out[v.ID]; g != nil {
				g.Up, g.Down = v.UpVotes, v.DownVotes
			}
		}
	}
	return out
}

// Walks arbitrary JSON looking for game-shaped objects, so it survives Roblox changing the
// exact search response shape. Collects universeId + rootPlaceId + name (+ playerCount, votes).
func walkGames(v any, seen map[int64]bool, into *[]*Game) {
	switch t := v.(type) {
	case map[string]any:
		uni := asInt(t["universeId"])
		if uni == 0 {
			uni = asInt(t["universeID"])
		}
		place := asInt(t["rootPlaceId"])
		if place == 0 {
			place = asInt(t["placeId"])
		}
		name, _ := t["name"].(string)
		if uni != 0 && place != 0 && name != "" && !seen[uni] {
			seen[uni] = true
			*into = append(*into, &Game{
				UniverseID: uni, PlaceID: place, Name: name,
				Playing: asInt(t["playerCount"]) + asInt(t["playing"]),
				Up:      asInt(t["totalUpVotes"]), Down: asInt(t["totalDownVotes"]),
			})
		}
		for _, child := range t {
			walkGames(child, seen, into)
		}
	case []any:
		for _, child := range t {
			walkGames(child, seen, into)
		}
	}
}

func asInt(v any) int64 {
	switch n := v.(type) {
	case float64:
		return int64(n)
	case json.Number:
		i, _ := n.Int64()
		return i
	case string:
		i, _ := strconv.ParseInt(n, 10, 64)
		return i
	}
	return 0
}

var placeInText = regexp.MustCompile(`(?:games/|placeId=|^)(\d{5,})`)

func parsePlaceID(s string) int64 {
	s = strings.TrimSpace(s)
	if m := placeInText.FindStringSubmatch(s); m != nil {
		id, _ := strconv.ParseInt(m[1], 10, 64)
		return id
	}
	return 0
}

func searchGames(query string) ([]*Game, error) {
	query = strings.TrimSpace(query)

	// a place id or a game URL -> just that one game
	if id := parsePlaceID(query); id != 0 && (query == strconv.FormatInt(id, 10) || strings.Contains(query, "roblox.com")) {
		g, err := gameByPlace(id)
		if err != nil {
			return nil, err
		}
		return []*Game{g}, nil
	}

	url := "https://apis.roblox.com/search-api/omni-search?pageType=Games&sessionId=rhyolite&searchQuery=" +
		urlEscape(query)
	if query == "" {
		// no query: a popular default so the tab isn't empty
		url = "https://apis.roblox.com/search-api/omni-search?pageType=Games&sessionId=rhyolite&searchQuery=simulator"
	}
	var raw any
	if err := robloxGet(url, &raw); err != nil {
		return nil, err
	}
	var games []*Game
	walkGames(raw, map[int64]bool{}, &games)
	if len(games) > 36 {
		games = games[:36]
	}
	// icons + accurate player counts
	ids := make([]int64, len(games))
	for i, g := range games {
		ids[i] = g.UniverseID
	}
	icons := fetchIcons(ids)
	for _, g := range games {
		g.Icon = icons[g.UniverseID]
	}
	return games, nil
}

func gameByPlace(placeID int64) (*Game, error) {
	uni, err := placeToUniverse(placeID)
	if err != nil || uni == 0 {
		return nil, fmt.Errorf("couldn't find that place")
	}
	details := gameDetails([]int64{uni})
	g := details[uni]
	if g == nil {
		g = &Game{PlaceID: placeID, UniverseID: uni, Name: "Place " + strconv.FormatInt(placeID, 10)}
	}
	if g.PlaceID == 0 {
		g.PlaceID = placeID
	}
	g.Icon = fetchIcons([]int64{uni})[uni]
	return g, nil
}

func urlEscape(s string) string {
	return strings.NewReplacer(" ", "%20", "&", "%26", "?", "%3F", "#", "%23", "+", "%2B").Replace(s)
}

var fakeGames = os.Getenv("RHYOLITELOADER_FAKE_GAMES") != ""

func fakeGameList() []*Game {
	return []*Game{
		{PlaceID: 72858262610964, UniverseID: 1, Name: "Tap Simulator REBORN", Playing: 30500, Up: 93000, Down: 7000},
		{PlaceID: 292439477, UniverseID: 2, Name: "Prison Life", Playing: 3000, Up: 85000, Down: 15000},
		{PlaceID: 2788229376, UniverseID: 3, Name: "Dungeon Quest Reborn", Playing: 663, Up: 96000, Down: 4000},
	}
}

func serveSearch(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Content-Type", "application/json")
	if fakeGames {
		json.NewEncoder(w).Encode(map[string]any{"games": fakeGameList()})
		return
	}
	games, err := searchGames(r.URL.Query().Get("q"))
	if err != nil {
		w.WriteHeader(http.StatusOK)
		json.NewEncoder(w).Encode(map[string]any{"games": []*Game{}, "error": "Couldn't reach Roblox. Search, or paste a place ID or game link."})
		return
	}
	json.NewEncoder(w).Encode(map[string]any{"games": games})
}

func serveGame(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Content-Type", "application/json")
	id, _ := strconv.ParseInt(r.URL.Query().Get("place"), 10, 64)
	if id == 0 {
		http.Error(w, "bad place", http.StatusBadRequest)
		return
	}
	if fakeGames {
		json.NewEncoder(w).Encode(fakeGameList()[0])
		return
	}
	g, err := gameByPlace(id)
	if err != nil {
		http.Error(w, err.Error(), http.StatusBadGateway)
		return
	}
	json.NewEncoder(w).Encode(g)
}

// Launch the game as the signed-in account, using Roblox's own deep link (no tokens).
func launchRoblox(placeID int64, jobID, link string) error {
	var target string
	switch {
	case strings.HasPrefix(link, "roblox://") || strings.HasPrefix(link, "roblox-player:"):
		target = link
	case strings.HasPrefix(link, "https://www.roblox.com/") || strings.HasPrefix(link, "https://roblox.com/"):
		target = link
	case placeID != 0:
		target = fmt.Sprintf("roblox://experiences/start?placeId=%d", placeID)
		if jobID != "" {
			target += "&gameInstanceId=" + urlEscape(jobID)
		}
	default:
		return fmt.Errorf("nothing to launch")
	}

	applyLaunchSettings() // render mode / fullscreen, written just before Roblox starts
	if placeID == 0 {
		placeID = parsePlaceID(link)
	}
	if cachedLaunchSettings().Headless {
		noteHeadlessLaunch() // runs hidden: no loading screen
		// Native headless path: if the standalone C++ client is present, use it
		// instead of launching the real Roblox. No GPU, ~4 MB per instance,
		// handles replication + RSB1 directly.
		if nativeHeadlessAvailable() {
			cookie := os.Getenv("RHYOLITE_ROBLOSECURITY")
			if cookie == "" {
				cookie, _ = readRoblosecurity()
			}
			buildHash := os.Getenv("RHYOLITE_BUILD_HASH")
			if _, err := launchNativeHeadless(placeID, cookie, buildHash); err == nil {
				noteLaunched()
				return nil
			} else {
				coverNote("native headless unavailable, falling back: %v", err)
			}
		}
	} else {
		noteLaunch(placeID) // loading screen up straight away
	}
	if path := os.Getenv("RHYOLITELOADER_TEST_LAUNCH"); path != "" {
		noteLaunched()
		return os.WriteFile(path, []byte(target+"\n"), 0o644)
	}
	switch runtime.GOOS {
	case "windows":
		return exec.Command("rundll32", "url.dll,FileProtocolHandler", target).Start()
	case "darwin":
		return exec.Command("open", target).Start() // the Roblox app handles roblox:// links
	default:
		// Sober (Flatpak) takes roblox:// links; otherwise whatever handles them on this system
		if soberInstalled() {
			if path, err := exec.LookPath("flatpak"); err == nil {
				return exec.Command(path, "run", soberID, "--", target).Start()
			}
		}
		return exec.Command("xdg-open", target).Start()
	}
}

func serveLaunch(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PlaceID int64  `json:"placeId"`
		JobID   string `json:"jobId"`
		Link    string `json:"link"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<16)).Decode(&body)
	if err := launchRoblox(body.PlaceID, body.JobID, body.Link); err != nil {
		http.Error(w, err.Error(), http.StatusBadRequest)
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

func serveClose(w http.ResponseWriter, r *http.Request) {
	if path := os.Getenv("RHYOLITELOADER_TEST_LAUNCH"); path != "" {
		os.WriteFile(path, []byte("CLOSE\n"), 0o644)
	}
	closeAllRoblox()
	w.WriteHeader(http.StatusNoContent)
}

// --- running Roblox processes (Launched tab) ---
type Proc struct {
	PID       uint32  `json:"pid"`
	Started   int64   `json:"started"` // unix ms
	RAM       uint64  `json:"ram"`     // bytes
	CPU       float64 `json:"cpu"`     // % of the whole PC
	RAMLimit  int     `json:"ramLimit"`
	CPULimit  int     `json:"cpuLimit"`
	CPUMode   string  `json:"cpuMode,omitempty"`
	Cores     []int   `json:"cores,omitempty"`
	Priority  string  `json:"priority,omitempty"`
	CoreCount int     `json:"coreCount"`
	Note      string  `json:"note,omitempty"`
	UserID    int64   `json:"userId,omitempty"`
	Name      string  `json:"name,omitempty"`
	Display   string  `json:"display,omitempty"`
	PlaceID   int64   `json:"placeId,omitempty"`
	Game      string  `json:"game,omitempty"`
	GameIcon  string  `json:"gameIcon,omitempty"`
	Headless  bool    `json:"headless,omitempty"`
	// auto clear / CPU cleaner (Launched card)
	AutoEvery  int    `json:"autoEvery"`
	AutoTarget int    `json:"autoTarget"`
	CPUClean   bool   `json:"cpuClean"`
	AutoNote   string `json:"autoNote,omitempty"`
	No3D       bool   `json:"no3d,omitempty"`
	HasWindow  bool   `json:"hasWindow,omitempty"` // a game window is open (not just a process left in the tray)
	Focused    bool   `json:"focused,omitempty"`   // it's the window you're using
	FPS        int    `json:"fps,omitempty"`       // live, from the bridge in it
	AutoCores  int    `json:"autoCores,omitempty"` // CPU limiter Auto: cores / FPS cap it has now
	AutoFps    int    `json:"autoFps,omitempty"`
	AutoWhy    string `json:"autoWhy,omitempty"`  // Auto can't steer the FPS: "bridge" / "fpscap"
	AutoLean   bool   `json:"autoLean,omitempty"` // Auto turned 3D off to reach the limit
	RAMSaver   int    `json:"ramSaver,omitempty"` // macOS / Linux RAM saver level (0-4)
	Bridge     bool   `json:"bridge,omitempty"`   // a bridge is connected in it
}

type procLimit struct {
	RAM, CPU int
	Note     string
	Mode     string // "auto" (steered to the %: FPS / cores), "smooth" (fixed cores) or "strict" (hard cap)
	Cores    []int  // cores it may use; empty = all (or chosen by a smooth limit)
	Priority string // idle / below / normal / above / high; "" = leave as is
}

// LimitRequest: what the limiter on a Launched card sets
type LimitRequest struct {
	PID      uint32 `json:"pid"`
	RAM      int    `json:"ram"` // MB, 0 = none
	CPU      int    `json:"cpu"` // % of the whole PC, 0 = none
	Mode     string `json:"mode"`
	Cores    []int  `json:"cores"`
	Priority string `json:"priority"`
}

func serveProcs(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Content-Type", "application/json")
	procs := listProcesses()
	fg := foregroundPID()
	for i := range procs {
		procs[i].HasWindow = hasGameWindow(procs[i].PID)
		procs[i].Headless = isHeadless(procs[i].PID)
	}
	matchByBridge(procs)
	for i := range procs {
		procs[i].Focused = procs[i].PID == fg
		if procs[i].UserID != 0 {
			fps, player, display, place := bridgeInfoPlace(procs[i].UserID)
			procs[i].FPS = fps
			if procs[i].Name == "" && procs[i].Display == "" {
				procs[i].Name, procs[i].Display = userName(procs[i].UserID)
			}
			if procs[i].PlaceID == 0 && place != 0 { // its log didn't say: the game the bridge is in
				procs[i].PlaceID = place
				if g := placeInfo(place); g != nil {
					procs[i].Game, procs[i].GameIcon = g.Name, g.Icon
				}
			}
			if procs[i].Name == "" {
				procs[i].Name = player
			}
			if procs[i].Display == "" {
				procs[i].Display = display
			}
		}
		procs[i].Headless = isHeadless(procs[i].PID)
		procs[i].AutoEvery, procs[i].AutoTarget, procs[i].CPUClean, procs[i].AutoNote = autoClearFor(procs[i].PID)
		procs[i].No3D = isNo3D(procs[i].PID)
		procs[i].RAMSaver = ramSaverOf(procs[i].PID)
		procs[i].HasWindow = hasGameWindow(procs[i].PID)
		var autoOn bool
		procs[i].AutoCores, procs[i].AutoFps, autoOn = autoCPUOf(procs[i].PID)
		if autoOn {
			procs[i].AutoWhy = leverState(procs[i].PID)
			procs[i].AutoLean = autoLean(procs[i].PID)
		}
		procs[i].Bridge = procs[i].UserID != 0 && hasBridge(procs[i].PID)
	}
	json.NewEncoder(w).Encode(map[string]any{"procs": procs})
}

func serveKill(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PID uint32 `json:"pid"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	if err := killProcess(body.PID); err != nil {
		http.Error(w, err.Error(), http.StatusBadRequest)
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

func serveTrim(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PID uint32 `json:"pid"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	before, after, err := trimProcess(body.PID)
	w.Header().Set("Content-Type", "application/json")
	if err != nil {
		w.WriteHeader(http.StatusBadRequest)
		json.NewEncoder(w).Encode(map[string]any{"error": err.Error()})
		return
	}
	json.NewEncoder(w).Encode(map[string]any{"before": before, "after": after})
}

func serveLimit(w http.ResponseWriter, r *http.Request) {
	var body LimitRequest
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	if body.RAM != 0 && body.RAM < 256 {
		body.RAM = 256
	}
	if body.CPU < 0 || body.CPU > 100 {
		body.CPU = 0
	}
	if body.Mode != "strict" && body.Mode != "smooth" {
		body.Mode = "auto"
	}
	switch body.Priority {
	case "", "idle", "below", "normal", "above", "high":
	default:
		body.Priority = ""
	}
	note, err := limitProcess(body)
	w.Header().Set("Content-Type", "application/json")
	if err != nil {
		w.WriteHeader(http.StatusBadRequest)
		json.NewEncoder(w).Encode(map[string]any{"error": err.Error()})
		return
	}
	rememberFor(body.PID, func(s *InstanceSettings) {
		s.RAM, s.CPU, s.Mode, s.Cores, s.Priority = body.RAM, body.CPU, body.Mode, body.Cores, body.Priority
	})
	json.NewEncoder(w).Encode(map[string]any{"note": note})
}

// /roblox/avatar/<userId>: the player's headshot, for the Launched cards
var avatarCache sync.Map

func serveAvatar(w http.ResponseWriter, r *http.Request) {
	id := strings.TrimPrefix(r.URL.Path, "/roblox/avatar/")
	if _, err := strconv.ParseUint(id, 10, 64); err != nil || len(id) > 20 {
		http.NotFound(w, r)
		return
	}
	if cached, ok := avatarCache.Load(id); ok {
		w.Header().Set("Content-Type", "image/png")
		w.Write(cached.([]byte))
		return
	}
	var body struct {
		Data []struct {
			State    string `json:"state"`
			ImageURL string `json:"imageUrl"`
		} `json:"data"`
	}
	if err := robloxGet("https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds="+id+"&size=150x150&format=Png&isCircular=false", &body); err != nil || len(body.Data) == 0 {
		http.NotFound(w, r)
		return
	}
	image := body.Data[0].ImageURL
	parsed, err := neturl.Parse(image)
	if err != nil || parsed.Scheme != "https" || !strings.HasSuffix(parsed.Hostname(), ".rbxcdn.com") {
		http.NotFound(w, r)
		return
	}
	resp, err := robloxClient.Get(image)
	if err != nil {
		http.NotFound(w, r)
		return
	}
	defer resp.Body.Close()
	data, err := io.ReadAll(io.LimitReader(resp.Body, 4<<20))
	if err != nil || resp.StatusCode != http.StatusOK {
		http.NotFound(w, r)
		return
	}
	avatarCache.Store(id, data)
	w.Header().Set("Content-Type", "image/png")
	w.Write(data)
}

// --- saved groups / options, on this PC only ---
var dataLock sync.Mutex

func dataPath() string {
	return filepath.Join(appDataDir(), "data.json")
}

func serveData(w http.ResponseWriter, r *http.Request) {
	dataLock.Lock()
	defer dataLock.Unlock()
	if r.Method == http.MethodPost {
		data, _ := io.ReadAll(io.LimitReader(r.Body, 12<<20)) // room for a custom loading background
		if !json.Valid(data) {
			http.Error(w, "bad json", http.StatusBadRequest)
			return
		}
		os.WriteFile(dataPath(), data, 0o644)
		w.WriteHeader(http.StatusNoContent)
		return
	}
	w.Header().Set("Content-Type", "application/json")
	data, err := os.ReadFile(dataPath())
	if err != nil || !json.Valid(data) {
		w.Write([]byte("{}"))
		return
	}
	w.Write(data)
}

// live FPS and names from the bridge running for that account on this PC
func bridgeInfo(user int64) (fps int, player, display string) {
	fps, player, display, _ = bridgeInfoPlace(user)
	return
}

func bridgeInfoPlace(user int64) (fps int, player, display string, place int64) {
	if theHub == nil {
		return
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	for _, d := range theHub.devices {
		if d.UserID == user && !d.Remote {
			if time.Since(d.FPSAt) < 6*time.Second {
				fps = d.FPS
			}
			return fps, d.Player, d.Display, d.Place
		}
	}
	return
}
