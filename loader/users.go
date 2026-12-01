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
	pidUsers   = map[uint32]int64{}     // pid -> user id (found)
	pidChecked = map[uint32]time.Time{} // pid -> last time we looked and didn't find one
	userNames  = map[int64][2]string{}  // user id -> name, display name
	nameAsked  = map[int64]bool{}
)

var userIDPattern = regexp.MustCompile(`(?i)(?:"userId"\s*:\s*|userid[:= ]+)(\d{3,})`)

func robloxLogDir() string {
	return filepath.Join(os.Getenv("LOCALAPPDATA"), "Roblox", "logs")
}

func forgetUser(pid uint32) {
	userLock.Lock()
	delete(pidUsers, pid)
	delete(pidChecked, pid)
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

	id := findUserInLogs(startedMs)
	if id != 0 {
		userLock.Lock()
		pidUsers[pid] = id
		userLock.Unlock()
	}
	return id
}

func findUserInLogs(startedMs int64) int64 {
	entries, err := os.ReadDir(robloxLogDir())
	if err != nil {
		return 0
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
	if best == "" {
		return 0
	}
	f, err := os.Open(best)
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
