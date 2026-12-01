package main

// Which account is in each Roblox window. Roblox writes a log file for every window it opens,
// and the log records the user who joined. A process is matched to the log created when it started,
// and only the user ID is read from it. Names come from Roblox's public users API.

import (
	"fmt"
	"os"
	"path/filepath"
	"regexp"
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

func robloxLogDir() string {
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		return filepath.Join(dir, "Roblox", "logs")
	}
	return filepath.Join(os.Getenv("LOCALAPPDATA"), "Roblox", "logs")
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
	userLock.Lock()
	if id, ok := pidUsers[pid]; ok {
		userLock.Unlock()
		return id
	}
	if t, ok := pidChecked[pid]; ok && time.Since(t) < 5*time.Second {
		userLock.Unlock()
		return 0
	}
	pidChecked[pid] = time.Now()
	userLock.Unlock()

	path := findLogFor(startedMs)
	id := userInLog(path)
	userLock.Lock()
	if path != "" {
		pidLogs[pid] = path
	}
	if id != 0 {
		pidUsers[pid] = id
	}
	userLock.Unlock()
	return id
}

func findUserInLogs(startedMs int64) int64 { return userInLog(findLogFor(startedMs)) }

// the log Roblox created when this process started
func findLogFor(startedMs int64) string {
	entries, err := os.ReadDir(robloxLogDir())
	if err != nil {
		return ""
	}
	started := time.UnixMilli(startedMs)
	best, bestDiff := "", time.Duration(1<<62)
	for _, e := range entries {
		if e.IsDir() || filepath.Ext(e.Name()) != ".log" {
			continue
		}
		path := filepath.Join(robloxLogDir(), e.Name())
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
