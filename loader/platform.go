package main

// Where things are on each system.
//   - Windows: Roblox (and bootstrappers like Bloxstrap)
//   - macOS: the Roblox app (/Applications/Roblox.app)
//   - Linux: Sober (Roblox's Android build running natively, a Flatpak), the usual way to play there

import (
	"os"
	"path/filepath"
	"runtime"
)

const soberID = "org.vinegarhq.Sober"

func homeDir() string {
	h, _ := os.UserHomeDir()
	return h
}

// RhyoliteLoader's own folder (settings, saved data)
func appDataDir() string {
	var dir string
	switch runtime.GOOS {
	case "windows":
		dir = filepath.Join(os.Getenv("LOCALAPPDATA"), "RhyoliteLoader")
	case "darwin":
		dir = filepath.Join(homeDir(), "Library", "Application Support", "RhyoliteLoader")
	default:
		base := os.Getenv("XDG_DATA_HOME")
		if base == "" {
			base = filepath.Join(homeDir(), ".local", "share")
		}
		dir = filepath.Join(base, "RhyoliteLoader")
		// earlier test builds kept it here
		if old := filepath.Join(homeDir(), ".rhyoliteloader"); dirExists(old) && !dirExists(dir) {
			os.MkdirAll(filepath.Dir(dir), 0o755)
			os.Rename(old, dir)
		}
	}
	os.MkdirAll(dir, 0o755)
	return dir
}

func dirExists(p string) bool {
	st, err := os.Stat(p)
	return err == nil && st.IsDir()
}

func soberDir(parts ...string) string {
	return filepath.Join(append([]string{homeDir(), ".var", "app", soberID}, parts...)...)
}

// folders Roblox writes its logs to (newest version of each client)
func robloxLogDirs() []string {
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		return []string{filepath.Join(dir, "Roblox", "logs")}
	}
	switch runtime.GOOS {
	case "windows":
		return []string{filepath.Join(os.Getenv("LOCALAPPDATA"), "Roblox", "logs")}
	case "darwin":
		return []string{filepath.Join(homeDir(), "Library", "Logs", "Roblox")}
	default:
		return []string{soberDir("data", "sober", "sober_logs"), soberDir("data", "sober", "appData", "logs")}
	}
}

// Roblox's own settings file(s) (FPS cap, fullscreen, ...)
func globalSettingsFiles() []string {
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		return []string{filepath.Join(dir, "Roblox", "GlobalBasicSettings_13.xml")}
	}
	switch runtime.GOOS {
	case "windows":
		local := os.Getenv("LOCALAPPDATA")
		return []string{
			filepath.Join(local, "Roblox", "GlobalBasicSettings_13.xml"),
			filepath.Join(local, "Packages", "ROBLOXCORPORATION.ROBLOX_55nm5eh3cm0pr", "LocalState", "GlobalBasicSettings_13.xml"),
		}
	case "darwin":
		return []string{filepath.Join(homeDir(), "Library", "Roblox", "GlobalBasicSettings_13.xml")}
	default:
		return []string{soberDir("data", "sober", "appData", "GlobalBasicSettings_13.xml")}
	}
}

// The Roblox player apps on a Mac (where ClientSettings goes): Roblox.app in Applications, the
// RobloxPlayer.app Roblox keeps in ~/Library/Roblox, and player apps nested inside Roblox.app
func macRobloxApps() []string {
	var out []string
	seen := map[string]bool{}
	add := func(app string) {
		if !seen[app] && dirExists(filepath.Join(app, "Contents", "MacOS")) {
			seen[app] = true
			out = append(out, app)
		}
	}
	var look func(dir string, depth int)
	look = func(dir string, depth int) {
		entries, err := os.ReadDir(dir)
		if err != nil || depth > 4 {
			return
		}
		for _, e := range entries {
			if !e.IsDir() {
				continue
			}
			p := filepath.Join(dir, e.Name())
			if filepath.Ext(e.Name()) == ".app" {
				name := e.Name()
				if name == "Roblox.app" || name == "RobloxPlayer.app" {
					add(p)
				}
				look(filepath.Join(p, "Contents", "MacOS"), depth+1) // nested player apps
				continue
			}
			look(p, depth+1)
		}
	}
	for _, p := range []string{"/Applications/Roblox.app", filepath.Join(homeDir(), "Applications", "Roblox.app")} {
		if dirExists(p) {
			add(p)
			look(filepath.Join(p, "Contents", "MacOS"), 1)
		}
	}
	look(filepath.Join(homeDir(), "Library", "Roblox"), 0)
	return out
}

func soberInstalled() bool {
	return dirExists(soberDir()) || fileExists("/var/lib/flatpak/app/"+soberID) || fileExists(filepath.Join(homeDir(), ".local/share/flatpak/app", soberID))
}

func fileExists(p string) bool {
	_, err := os.Stat(p)
	return err == nil
}

// What this system can do (the app hides the rest)
type Features struct {
	Platform   string `json:"platform"`   // windows, darwin, linux
	Client     string `json:"client"`     // Roblox, Sober
	Dock       bool   `json:"dock"`       // Instances: Roblox windows inside the app
	Cover      bool   `json:"cover"`      // RhyoliteLoader's loading screen over Roblox
	Headless   bool   `json:"headless"`   // hide Roblox's window
	RAMLimit   bool   `json:"ramLimit"`   // RAM limit / clear RAM / auto clear
	Cores      bool   `json:"cores"`      // choose CPU cores
	Strict     bool   `json:"strict"`     // exact CPU cap
	Smooth     bool   `json:"smooth"`     // fewer cores (Windows / Linux) or efficiency cores (Mac)
	RAMSaver   bool   `json:"ramSaver"`   // lower graphics to save RAM (where RAM can't be capped)
	Audio      bool   `json:"audio"`      // Synthesiser hears what's playing
	RenderMode bool   `json:"renderMode"` // DirectX / Vulkan / OpenGL choice
	Tray       bool   `json:"tray"`       // Roblox's system tray setting
	Exclusive  bool   `json:"exclusive"`  // Alt+Enter exclusive fullscreen
}

func features() Features {
	goos := runtime.GOOS
	if os.Getenv("RHYOLITELOADER_FAKE_PROCS") != "" {
		goos = "windows" // test mode: every page, as on Windows
	}
	switch goos {
	case "windows":
		return Features{Platform: "windows", Client: "Roblox", Dock: true, Cover: true, Headless: true, RAMLimit: true, Cores: true, Strict: true, Smooth: true, Audio: true, RenderMode: true, Tray: true, Exclusive: true}
	case "darwin":
		return Features{Platform: "darwin", Client: "Roblox", Strict: true, Smooth: true, RAMSaver: true}
	case "linux":
		return Features{Platform: "linux", Client: "Sober", Cores: true, Strict: true, Smooth: true, RAMSaver: true, Audio: true}
	}
	return Features{Platform: runtime.GOOS, Client: "Roblox"}
}
