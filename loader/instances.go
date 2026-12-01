package main

// Settings per Roblox account (Launched cards): the limiter, auto clear, CPU cleaner and 3D off are
// saved for the account a Roblox is signed into, and set again by themselves whenever a Roblox for
// that account opens.

import (
	"encoding/json"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"sync"
	"time"
)

type InstanceSettings struct {
	RAM      int    `json:"ram"`
	CPU      int    `json:"cpu"`
	Mode     string `json:"mode"`
	Cores    []int  `json:"cores"`
	Priority string `json:"priority"`
	Every    int    `json:"every"`
	Target   int    `json:"target"`
	CPUClean bool   `json:"cpuClean"`
	No3D     bool   `json:"no3d"`
	RAMSaver int    `json:"ramSaver"` // macOS / Linux: graphics lowered to save RAM (0-4)
}

var instances = struct {
	sync.Mutex
	saved   map[int64]*InstanceSettings // account -> settings
	loaded  bool
	applied map[uint32]bool             // Roblox processes its account's settings were set on
	no3d    map[uint32]bool             // 3D off for this Roblox
	told    map[uint32]map[*WSConn]bool // bridges told about 3D off
	saver   map[uint32]int              // RAM saver level for this Roblox
	toldRS  map[uint32]map[*WSConn]int  // RAM saver level each bridge was sent (+1)
}{saved: map[int64]*InstanceSettings{}, applied: map[uint32]bool{}, no3d: map[uint32]bool{}, told: map[uint32]map[*WSConn]bool{},
	saver: map[uint32]int{}, toldRS: map[uint32]map[*WSConn]int{}}

func instancesPath() string { return filepath.Join(filepath.Dir(dataPath()), "instances.json") }

// (instances locked)
func loadInstances() {
	if instances.loaded {
		return
	}
	instances.loaded = true
	if data, err := os.ReadFile(instancesPath()); err == nil {
		json.Unmarshal(data, &instances.saved)
	}
}

// (instances locked)
func saveInstances() {
	data, _ := json.MarshalIndent(instances.saved, "", "  ")
	os.WriteFile(instancesPath(), data, 0o644)
}

// the account a Roblox process is signed into (0 while it isn't known yet)
func accountOf(pid uint32) int64 {
	started, ok := robloxStarts()[pid]
	if !ok {
		return 0
	}
	return userOf(pid, started)
}

func userOf(pid uint32, started int64) int64 {
	if id := userForProcess(pid, started); id != 0 {
		return id
	}
	return fakeUser(pid)
}

// remembers a change made on a card for that Roblox's account
func rememberFor(pid uint32, change func(s *InstanceSettings)) {
	user := accountOf(pid)
	if user == 0 {
		return
	}
	instances.Lock()
	defer instances.Unlock()
	loadInstances()
	s := instances.saved[user]
	if s == nil {
		s = &InstanceSettings{Mode: "auto"}
		instances.saved[user] = s
	}
	change(s)
	instances.applied[pid] = true // it already has them
	saveInstances()
}

func setNo3D(pid uint32, on bool) {
	instances.Lock()
	if on {
		instances.no3d[pid] = true
	} else {
		delete(instances.no3d, pid)
	}
	delete(instances.told, pid)
	instances.Unlock()
	if !on {
		tellNo3D(pid, false)
	}
}

func isNo3D(pid uint32) bool {
	instances.Lock()
	defer instances.Unlock()
	return instances.no3d[pid]
}

// tells the bridges in that Roblox (same account, this PC) to turn 3D rendering off / on
func tellNo3D(pid uint32, on bool) {
	user := leverUser(pid)
	if user == 0 || theHub == nil {
		return
	}
	msg := []byte(`{"type":"no3d","on":false}`)
	if on {
		msg = []byte(`{"type":"no3d","on":true}`)
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	for c, d := range theHub.devices {
		if d.UserID != user || d.Remote {
			continue
		}
		instances.Lock()
		if instances.told[pid] == nil {
			instances.told[pid] = map[*WSConn]bool{}
		}
		done := instances.told[pid][c]
		instances.told[pid][c] = true
		instances.Unlock()
		if !on || !done {
			c.WriteText(msg)
		}
	}
}

// does that Roblox have a bridge connected (needed for 3D off)
func hasBridge(pid uint32) bool {
	user := leverUser(pid)
	if user == 0 || theHub == nil {
		return false
	}
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	for _, d := range theHub.devices {
		if d.UserID == user && !d.Remote {
			return true
		}
	}
	return false
}

func watchInstances() {
	for {
		time.Sleep(2 * time.Second)
		starts := robloxStarts()
		instances.Lock()
		loadInstances()
		for pid := range instances.applied {
			if _, ok := starts[pid]; !ok {
				delete(instances.applied, pid)
				delete(instances.no3d, pid)
				delete(instances.told, pid)
				delete(instances.saver, pid)
				delete(instances.toldRS, pid)
			}
		}
		var todo []uint32
		for pid := range starts {
			if !instances.applied[pid] {
				todo = append(todo, pid)
			}
		}
		var no3d []uint32
		for pid := range instances.no3d {
			no3d = append(no3d, pid)
		}
		instances.Unlock()

		for _, pid := range todo {
			user := userOf(pid, starts[pid])
			if user == 0 {
				continue // its account isn't known yet (Roblox writes it to its log shortly)
			}
			instances.Lock()
			s := instances.saved[user]
			instances.applied[pid] = true
			instances.Unlock()
			if s == nil {
				continue
			}
			copy := *s
			if copy.RAM > 0 || copy.CPU > 0 || len(copy.Cores) > 0 || (copy.Priority != "" && copy.Priority != "normal") {
				limitProcess(LimitRequest{PID: pid, RAM: copy.RAM, CPU: copy.CPU, Mode: copy.Mode, Cores: copy.Cores, Priority: copy.Priority})
			}
			if copy.Every > 0 || copy.CPUClean {
				autoClear.Lock()
				autoClear.m[pid] = &autoClearSet{Every: copy.Every, Target: copy.Target, CPU: copy.CPUClean}
				autoClear.Unlock()
				if copy.CPUClean {
					setCPUClean(pid, true)
				}
			}
			if copy.No3D {
				setNo3D(pid, true)
				no3d = append(no3d, pid)
			}
			if copy.RAMSaver > 0 {
				instances.Lock()
				instances.saver[pid] = copy.RAMSaver
				instances.Unlock()
			}
			coverNote("set saved settings for account %d on Roblox %d", user, pid)
		}
		// 3D off and the RAM saver reach bridges that connect later too
		for _, pid := range no3d {
			tellNo3D(pid, true)
		}
		instances.Lock()
		savers := map[uint32]int{}
		for pid, lv := range instances.saver {
			savers[pid] = lv
		}
		instances.Unlock()
		for pid, lv := range savers {
			tellRAMSaver(pid, lv)
		}
	}
}

// POST /roblox/no3d {pid, on}
func serveNo3D(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PID uint32 `json:"pid"`
		On  bool   `json:"on"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	if !isRoblox(body.PID) {
		http.Error(w, "that isn't a Roblox process", http.StatusBadRequest)
		return
	}
	setNo3D(body.PID, body.On)
	if body.On {
		tellNo3D(body.PID, true)
	}
	rememberFor(body.PID, func(s *InstanceSettings) { s.No3D = body.On })
	w.Header().Set("Content-Type", "application/json")
	json.NewEncoder(w).Encode(map[string]any{"bridge": hasBridge(body.PID)})
}

// RAM saver (macOS / Linux, where RAM can't be capped): the bridge lowers the graphics live, more
// at each level (1 a little ... 4 everything, 3D off)
func tellRAMSaver(pid uint32, level int) {
	user := leverUser(pid)
	if user == 0 || theHub == nil {
		return
	}
	msg := []byte(`{"type":"ramsaver","level":` + strconv.Itoa(level) + `}`)
	theHub.mu.Lock()
	defer theHub.mu.Unlock()
	for c, d := range theHub.devices {
		if d.UserID != user || d.Remote {
			continue
		}
		instances.Lock()
		if instances.toldRS[pid] == nil {
			instances.toldRS[pid] = map[*WSConn]int{}
		}
		send := instances.toldRS[pid][c] != level+1
		instances.toldRS[pid][c] = level + 1
		instances.Unlock()
		if send {
			c.WriteText(msg)
		}
	}
}

func ramSaverOf(pid uint32) int {
	instances.Lock()
	defer instances.Unlock()
	return instances.saver[pid]
}

// POST /roblox/ramsaver {pid, level}
func serveRAMSaver(w http.ResponseWriter, r *http.Request) {
	var body struct {
		PID   uint32 `json:"pid"`
		Level int    `json:"level"`
	}
	json.NewDecoder(io.LimitReader(r.Body, 1<<12)).Decode(&body)
	if !isRoblox(body.PID) {
		http.Error(w, "that isn't a Roblox process", http.StatusBadRequest)
		return
	}
	if body.Level < 0 {
		body.Level = 0
	}
	if body.Level > 4 {
		body.Level = 4
	}
	instances.Lock()
	if body.Level > 0 {
		instances.saver[body.PID] = body.Level
	} else {
		delete(instances.saver, body.PID)
	}
	instances.Unlock()
	tellRAMSaver(body.PID, body.Level)
	rememberFor(body.PID, func(s *InstanceSettings) { s.RAMSaver = body.Level })
	w.Header().Set("Content-Type", "application/json")
	json.NewEncoder(w).Encode(map[string]any{"bridge": hasBridge(body.PID)})
}
