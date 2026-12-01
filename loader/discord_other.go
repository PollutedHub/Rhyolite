//go:build !windows

package main

import (
	"io"
	"net"
	"os"
	"path/filepath"
	"strconv"
)

// Linux / macOS Discord: a unix socket (also used by tests with a fake Discord)
func openDiscordPipe(i int) (io.ReadWriteCloser, error) {
	dir := os.Getenv("XDG_RUNTIME_DIR")
	if dir == "" {
		dir = os.TempDir()
	}
	return net.Dial("unix", filepath.Join(dir, "discord-ipc-"+strconv.Itoa(i)))
}

func studioRunning() bool { return os.Getenv("RHYOLITELOADER_FAKE_STUDIO") != "" }
