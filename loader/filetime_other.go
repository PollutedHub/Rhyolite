//go:build !windows

package main

import (
	"os"
	"regexp"
	"time"
)

var logStamp = regexp.MustCompile(`\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z`)

// when a Roblox log was started: the first timestamp written in it (Linux has no reliable file
// creation time, and Sober reuses its file names); the file's time if it has none
func fileCreated(path string) (time.Time, bool) {
	f, err := os.Open(path)
	if err != nil {
		return time.Time{}, false
	}
	defer f.Close()
	buf := make([]byte, 16<<10)
	n, _ := f.Read(buf)
	if m := logStamp.Find(buf[:n]); m != nil {
		if t, err := time.Parse(time.RFC3339Nano, string(m)); err == nil {
			return t, true
		}
	}
	info, err := f.Stat()
	if err != nil {
		return time.Time{}, false
	}
	return info.ModTime(), true
}
