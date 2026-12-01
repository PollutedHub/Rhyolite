//go:build !windows

package main

// The app window on macOS / Linux: the first Chromium-family browser found, in app mode (its own
// window, no tabs or address bar), with its own profile. Firefox and others can't do app mode, so
// without one the page opens in the default browser instead.

import (
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
)

func appWindowArgs(profile string) []string {
	return []string{
		"--app=" + PageURL,
		"--window-size=1100,760",
		"--user-data-dir=" + profile,
		"--no-first-run",
		"--no-default-browser-check",
		"--class=RhyoliteLoader", // Linux: groups the window under the app's own icon
	}
}

func unixAppWindow() *exec.Cmd {
	profile := filepath.Join(appDataDir(), "window")
	try := func(path string, pre []string, prof string) *exec.Cmd {
		cmd := exec.Command(path, append(pre, appWindowArgs(prof)...)...)
		if cmd.Start() != nil {
			return nil
		}
		return cmd
	}
	if runtime.GOOS == "darwin" {
		for _, base := range []string{"/Applications", filepath.Join(homeDir(), "Applications")} {
			for _, app := range [][2]string{
				{"Google Chrome.app", "Google Chrome"}, {"Microsoft Edge.app", "Microsoft Edge"},
				{"Brave Browser.app", "Brave Browser"}, {"Chromium.app", "Chromium"}, {"Vivaldi.app", "Vivaldi"},
			} {
				path := filepath.Join(base, app[0], "Contents", "MacOS", app[1])
				if fileExists(path) {
					if cmd := try(path, nil, profile); cmd != nil {
						return cmd
					}
				}
			}
		}
		return nil
	}
	// Linux: installed normally
	for _, name := range []string{"google-chrome-stable", "google-chrome", "chromium", "chromium-browser", "microsoft-edge-stable", "microsoft-edge", "brave-browser", "brave", "vivaldi-stable", "vivaldi"} {
		path, err := exec.LookPath(name)
		if err != nil {
			continue
		}
		prof := profile
		if filepath.Dir(path) == "/snap/bin" { // a Snap can only write inside its own folder
			prof = filepath.Join(homeDir(), "snap", filepath.Base(path), "common", "RhyoliteLoader-window")
		}
		if cmd := try(path, nil, prof); cmd != nil {
			return cmd
		}
	}
	// or as a Flatpak
	if flatpak, err := exec.LookPath("flatpak"); err == nil {
		for _, id := range []string{"com.google.Chrome", "org.chromium.Chromium", "com.microsoft.Edge", "com.brave.Browser", "com.vivaldi.Vivaldi", "io.github.ungoogled_software.ungoogled_chromium"} {
			if fileExists("/var/lib/flatpak/app/"+id) || fileExists(filepath.Join(homeDir(), ".local/share/flatpak/app", id)) {
				// its own data folder is always writable from inside the Flatpak
				prof := filepath.Join(homeDir(), ".var", "app", id, "data", "RhyoliteLoader-window")
				os.MkdirAll(prof, 0o755)
				if cmd := try(flatpak, []string{"run", id}, prof); cmd != nil {
					return cmd
				}
			}
		}
	}
	return nil
}

// Linux: an entry in the app menu (and its icon), pointing at this program wherever it's kept
func installDesktopEntry() {
	if runtime.GOOS != "linux" || fakeOn {
		return
	}
	exe, err := os.Executable()
	if err != nil || filepath.Dir(exe) == os.TempDir() {
		return
	}
	icon := filepath.Join(appDataDir(), "icon.png")
	if data, err := webFiles.ReadFile("web/logo.png"); err == nil {
		os.WriteFile(icon, data, 0o644)
	}
	base := os.Getenv("XDG_DATA_HOME")
	if base == "" {
		base = filepath.Join(homeDir(), ".local", "share")
	}
	dir := filepath.Join(base, "applications")
	os.MkdirAll(dir, 0o755)
	entry := "[Desktop Entry]\nType=Application\nName=RhyoliteLoader\nComment=Rhyolite UIs, Roblox launcher and tools\n" +
		"Exec=\"" + exe + "\"\nIcon=" + icon + "\nTerminal=false\nCategories=Game;Utility;\nStartupWMClass=RhyoliteLoader\n"
	path := filepath.Join(dir, "rhyoliteloader.desktop")
	if old, err := os.ReadFile(path); err != nil || string(old) != entry {
		os.WriteFile(path, []byte(entry), 0o644)
	}
}
