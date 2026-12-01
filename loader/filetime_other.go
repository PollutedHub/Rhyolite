//go:build !windows

package main

import (
	"os"
	"time"
)

func fileCreated(path string) (time.Time, bool) {
	info, err := os.Stat(path)
	if err != nil {
		return time.Time{}, false
	}
	return info.ModTime(), true
}
