//go:build !windows

package main

import (
	"io"
	"net"
	"os"
	"path/filepath"
	"strconv"
)

// Linux / macOS Discord: a unix socket. Discord installed normally, as a Flatpak or as a Snap each
// put it in a different folder.
func openDiscordPipe(i int) (io.ReadWriteCloser, error) {
	name := "discord-ipc-" + strconv.Itoa(i)
	var dirs []string
	for _, env := range []string{"XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP"} {
		if d := os.Getenv(env); d != "" {
			dirs = append(dirs, d)
		}
	}
	dirs = append(dirs, "/tmp")
	var tried []string
	for _, d := range dirs {
		tried = append(tried, d, filepath.Join(d, "app", "com.discordapp.Discord"), filepath.Join(d, "app", "dev.vencord.Vesktop"), filepath.Join(d, "snap.discord"))
	}
	var last error
	for _, d := range tried {
		c, err := net.Dial("unix", filepath.Join(d, name))
		if err == nil {
			return c, nil
		}
		last = err
	}
	return nil, last
}

func studioRunning() bool { return os.Getenv("RHYOLITELOADER_FAKE_STUDIO") != "" }
