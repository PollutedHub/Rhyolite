package main

// Which account is in each Roblox window. Roblox writes a log file for every window it opens,
// and the log records the user who joined. A process is matched to the log created when it started,
// and only the user ID is read from it. Names come from Roblox's public users API.

import (
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"sync"
	"time"
)

var (
	userLock   sync.Mutex
	pidUsers   = map[uint32]int64{}    // pid -> user id (found)
	pidLogs    = map[uint32]string{}   // pid -> its log file
	pidPlaces  = map[uint32][2]int64{} // pid -> place id, unix time it was read
	gameInfo   = map[int64]*Game{}     // place id -> name / icon
	gameAsked  = map[int64]bool{}
	pidChecked = map[uint32]time.Time{} // pid -> last time we looked and didn't find one
	userNames  = map[int64][2]string{}  // user id -> name, display name
	nameAsked  = map[int64]bool{}
)

var userIDPattern = regexp.MustCompile(`(?i)(?:"userId"\s*:\s*|userid[:= ]+)(\d{3,})`)

// every Roblox log file (all of this system's log folders)
func robloxLogFiles() []string {
	var out []string
	for _, dir := range robloxLogDirs() {
		entries, err := os.ReadDir(dir)
		if err != nil {
			continue
		}
		for _, e := range entries {
			if !e.IsDir() && filepath.Ext(e.Name()) == ".log" {
				out = append(out, filepath.Join(dir, e.Name()))
			}
		}
	}
	return out
}

func forgetUser(pid uint32) {
	userLock.Lock()
	delete(pidUsers, pid)
	delete(pidChecked, pid)
	delete(pidLogs, pid)
	delete(pidPlaces, pid)
	userLock.Unlock()
}

// startedMs: the process start time (unix ms)
func userForProcess(pid uint32, startedMs int64) int64 {
	path := logForPID(pid, startedMs)
	userLock.Lock()
	if id, ok := pidUsers[pid]; ok && pidLogs[pid] == path {
		userLock.Unlock()
		return id
	}
	if t, ok := pidChecked[pid]; ok && time.Since(t) < 3*time.Second && pidLogs[pid] == path {
		userLock.Unlock()
		return 0
	}
	pidChecked[pid] = time.Now()
	userLock.Unlock()

	id := userInLog(path)
	userLock.Lock()
	if pidLogs[pid] != path {
		delete(pidPlaces, pid) // matched to a different log now
	}
	pidLogs[pid] = path
	if id != 0 {
		pidUsers[pid] = id
	} else {
		delete(pidUsers, pid)
	}
	userLock.Unlock()
	return id
}

// Every open Roblox gets its own log: the one it has open when the system can say (exact), otherwise
// the log created closest to when it started, closest pairs first, and no log is given to two processes (several Roblox started
// around the same time used to all get the same one, so they showed the same account).
var logAssign = struct {
	sync.Mutex
	at time.Time
	m  map[uint32]string
}{m: map[uint32]string{}}

func logForPID(pid uint32, startedMs int64) string {
	logAssign.Lock()
	defer logAssign.Unlock()
	if path, ok := logAssign.m[pid]; ok && time.Since(logAssign.at) < 4*time.Second {
		return path
	}
	if time.Since(logAssign.at) < 700*time.Millisecond {
		return logAssign.m[pid]
	}
	starts := robloxStarts()
	if _, ok := starts[pid]; !ok {
		starts[pid] = startedMs
	}
	type cand struct {
		pid  uint32
		path string
		diff time.Duration
	}
	var cands []cand
	pids := map[uint32]bool{}
	for p := range starts {
		pids[p] = true
	}
	// first: the log each Roblox actually has open (exact)
	var recent []string
	for _, path := range robloxLogFiles() {
		if created, ok := fileCreated(path); ok && time.Since(created) < 7*24*time.Hour {
			for _, st := range starts {
				if d := created.Sub(time.UnixMilli(st)); d > -5*time.Second {
					recent = append(recent, path)
					break
				}
			}
		}
	}
	owners := logOwners(recent, pids)
	{
		for _, path := range robloxLogFiles() {
			if _, owned := owners[path]; owned {
				continue // belongs to the Roblox that has it open
			}
			created, ok := fileCreated(path)
			if !ok {
				continue
			}
			for p, st := range starts {
				// the log is created a moment after the process starts
				diff := created.Sub(time.UnixMilli(st))
				if diff < -5*time.Second || diff > 90*time.Second {
					continue
				}
				if diff < 0 {
					diff = -diff
				}
				cands = append(cands, cand{p, path, diff})
			}
		}
	}
	sort.Slice(cands, func(i, j int) bool { return cands[i].diff < cands[j].diff })
	m := map[uint32]string{}
	used := map[string]bool{}
	owned := make([]string, 0, len(owners))
	for path := range owners {
		owned = append(owned, path)
	}
	newest := func(p string) time.Time { t, _ := fileCreated(p); return t }
	sort.Slice(owned, func(i, j int) bool { return newest(owned[i]).After(newest(owned[j])) })
	for _, path := range owned { // a Roblox with two logs open: its newest
		if p := owners[path]; m[p] == "" {
			m[p], used[path] = path, true
		}
	}
	// then: the rest by start time (a Roblox whose log couldn't be checked)
	for _, c := range cands {
		if _, done := m[c.pid]; done || used[c.path] {
			continue
		}
		m[c.pid], used[c.path] = c.path, true
	}
	logAssign.m, logAssign.at = m, time.Now()
	return m[pid]
}

func findUserInLogs(startedMs int64) int64 { return userInLog(findLogFor(startedMs)) }

// the log Roblox created when this process started
func findLogFor(startedMs int64) string {
	started := time.UnixMilli(startedMs)
	best, bestDiff := "", time.Duration(1<<62)
	for _, path := range robloxLogFiles() {
		created, ok := fileCreated(path)
		if !ok {
			continue
		}
		// the log is created a moment after the process starts
		diff := created.Sub(started)
		if diff < -5*time.Second || diff > 90*time.Second {
			continue
		}
		if diff < 0 {
			diff = -diff
		}
		if diff < bestDiff {
			best, bestDiff = path, diff
		}
	}
	return best
}

func userInLog(path string) int64 {
	if path == "" {
		return 0
	}
	f, err := os.Open(path)
	if err != nil {
		return 0
	}
	defer f.Close()
	buf := make([]byte, 16<<20)
	n, _ := f.Read(buf)
	if m := userIDPattern.FindSubmatch(buf[:n]); m != nil {
		var id int64
		fmt.Sscan(string(m[1]), &id)
		return id
	}
	return 0
}

var placePattern = regexp.MustCompile(`(?i)(?:Joining game '[^']*' place |placeid[:= ]+|"placeId"\s*:\s*)(\d{3,})`)

// the place this Roblox is in now: the last one its log says it joined (so teleports count)
func placeForProcess(pid uint32) int64 {
	userLock.Lock()
	path := pidLogs[pid]
	cached, ok := pidPlaces[pid]
	userLock.Unlock()
	if path == "" {
		return 0
	}
	if ok && time.Now().Unix()-cached[1] < 8 {
		return cached[0]
	}
	var place int64
	if f, err := os.Open(path); err == nil {
		if info, err := f.Stat(); err == nil {
			start := info.Size() - 4<<20
			if start < 0 {
				start = 0
			}
			buf := make([]byte, info.Size()-start)
			if n, _ := f.ReadAt(buf, start); n > 0 {
				if all := placePattern.FindAllSubmatch(buf[:n], -1); len(all) > 0 {
					fmt.Sscan(string(all[len(all)-1][1]), &place)
				}
			}
		}
		f.Close()
	}
	userLock.Lock()
	pidPlaces[pid] = [2]int64{place, time.Now().Unix()}
	userLock.Unlock()
	return place
}

// game name and icon, looked up in the background and cached
func placeInfo(place int64) *Game {
	if place == 0 {
		return nil
	}
	userLock.Lock()
	defer userLock.Unlock()
	if g, ok := gameInfo[place]; ok {
		return g
	}
	if !gameAsked[place] {
		gameAsked[place] = true
		go func() {
			if g, err := gameByPlace(place); err == nil && g != nil {
				userLock.Lock()
				gameInfo[place] = g
				userLock.Unlock()
			} else {
				time.AfterFunc(30*time.Second, func() {
					userLock.Lock()
					delete(gameAsked, place)
					userLock.Unlock()
				})
			}
		}()
	}
	return nil
}

// cached; looked up in the background so the list never waits on Roblox
func userName(id int64) (string, string) {
	if id == 0 {
		return "", ""
	}
	userLock.Lock()
	defer userLock.Unlock()
	if n, ok := userNames[id]; ok {
		return n[0], n[1]
	}
	if !nameAsked[id] {
		nameAsked[id] = true
		go func() {
			var body struct {
				Name        string `json:"name"`
				DisplayName string `json:"displayName"`
			}
			if robloxGet(fmt.Sprintf("https://users.roblox.com/v1/users/%d", id), &body) == nil && body.Name != "" {
				userLock.Lock()
				userNames[id] = [2]string{body.Name, body.DisplayName}
				userLock.Unlock()
			} else {
				time.AfterFunc(30*time.Second, func() {
					userLock.Lock()
					delete(nameAsked, id)
					userLock.Unlock()
				})
			}
		}()
	}
	return "", ""
}

// remembers an account found another way (the bridge), for a Roblox whose log didn't say
func setPidUser(pid uint32, id int64) {
	userLock.Lock()
	pidUsers[pid] = id
	userLock.Unlock()
}

// Roblox still without an account: the bridges running on this PC say which accounts are in game.
// One left over for one Roblox (or one in the same game as it) must be that one.
func matchByBridge(procs []Proc) {
	if theHub == nil {
		return
	}
	known := map[int64]bool{}
	var missing []int
	for i, p := range procs {
		if p.UserID != 0 {
			known[p.UserID] = true
		} else if p.HasWindow || p.Headless {
			missing = append(missing, i)
		}
	}
	if len(missing) == 0 {
		return
	}
	type dev struct {
		user  int64
		place int64
	}
	var free []dev
	theHub.mu.Lock()
	for _, d := range theHub.devices {
		if !d.Remote && d.UserID != 0 && !known[d.UserID] {
			free = append(free, dev{d.UserID, d.Place})
		}
	}
	theHub.mu.Unlock()
	if len(free) == 0 {
		return
	}
	assign := func(i int, user int64) {
		procs[i].UserID = user
		setPidUser(procs[i].PID, user)
	}
	if len(free) == 1 {
		// one bridge, several Roblox without an account (a Mac's Roblox app + its player): the game
		// is the one using the most memory
		best := missing[0]
		for _, i := range missing {
			if procs[i].RAM > procs[best].RAM {
				best = i
			}
		}
		if len(missing) == 1 || procs[best].PlaceID == 0 || procs[best].PlaceID == free[0].place {
			assign(best, free[0].user)
			return
		}
	}
	for _, i := range missing {
		var hit []int64
		for _, d := range free {
			if procs[i].PlaceID != 0 && d.place == procs[i].PlaceID {
				hit = append(hit, d.user)
			}
		}
		if len(hit) == 1 {
			assign(i, hit[0])
		}
	}
}
