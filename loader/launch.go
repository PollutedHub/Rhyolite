package main

// Launch settings: render mode and fullscreen, applied to Roblox's own settings files before a
// launch (and when they're saved, so a Roblox started some other way uses them too).
//
// Render mode uses Roblox's ClientAppSettings.json, which only reads the flags on Roblox's
// allowlist; the ones used here (D3D11 / Vulkan / OpenGL preference, Alt+Enter fullscreen) are on it.
// Fullscreen is the Fullscreen setting in GlobalBasicSettings_13.xml, the same one Roblox's menu sets.

import (
	"encoding/json"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"runtime"
	"sort"
	"strings"
	"sync"
)

type LaunchSettings struct {
	Render     string `json:"render"`     // "auto", "d3d11", "vulkan", "opengl"
	Fullscreen bool   `json:"fullscreen"` // start Roblox in fullscreen
	Exclusive  bool   `json:"exclusive"`  // Alt+Enter switches to exclusive fullscreen
	Cover      bool   `json:"cover"`      // RhyoliteLoader's loading screen over Roblox's
	CoverSet   bool   `json:"coverSet"`   // Cover was chosen in the app (otherwise it's on)
	NoTray     bool   `json:"noTray"`     // closing Roblox's window ends it (no system tray)
	Headless   bool   `json:"headless"`   // launches run hidden with as little load as possible
}

var launchLock sync.Mutex

// flags this app manages; others in the file are left alone
var managedFlags = []string{
	"FFlagDebugGraphicsPreferD3D11",
	"FFlagDebugGraphicsPreferVulkan",
	"FFlagDebugGraphicsPreferOpenGL",
	"FFlagDebugGraphicsDisableDirect3D11",
	"FFlagHandleAltEnterFullscreenManually",
}

func launchPath() string {
	return filepath.Join(filepath.Dir(dataPath()), "launch.json")
}

func loadLaunchSettings() LaunchSettings {
	s := LaunchSettings{Render: "auto"}
	if data, err := os.ReadFile(launchPath()); err == nil {
		json.Unmarshal(data, &s)
	}
	switch s.Render {
	case "d3d11", "vulkan", "opengl":
	default:
		s.Render = "auto"
	}
	if !s.CoverSet {
		s.Cover = true // the loading screen is on until it's switched off
	}
	return s
}

func (s LaunchSettings) flags() map[string]string {
	f := map[string]string{}
	switch s.Render {
	case "d3d11":
		f["FFlagDebugGraphicsPreferD3D11"] = "True"
	case "vulkan":
		f["FFlagDebugGraphicsPreferVulkan"] = "True"
		f["FFlagDebugGraphicsDisableDirect3D11"] = "True"
	case "opengl":
		f["FFlagDebugGraphicsPreferOpenGL"] = "True"
		f["FFlagDebugGraphicsDisableDirect3D11"] = "True"
	}
	if s.Exclusive {
		f["FFlagHandleAltEnterFullscreenManually"] = "False"
	}
	return f
}

// Where Roblox reads ClientAppSettings.json: every installed version folder, plus the
// Modifications folder of bootstrappers (they copy it into Roblox on each launch).
func clientSettingsFiles() (files []string, installs []string) {
	local := os.Getenv("LOCALAPPDATA")
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		local = dir
	}
	versionRoots := []string{filepath.Join(local, "Roblox", "Versions")}
	for _, env := range []string{"ProgramFiles(x86)", "ProgramFiles"} {
		if base := os.Getenv(env); base != "" && os.Getenv("RHYOLITELOADER_TEST_ROBLOX") == "" {
			versionRoots = append(versionRoots, filepath.Join(base, "Roblox", "Versions"))
		}
	}
	for _, root := range versionRoots {
		entries, err := os.ReadDir(root)
		if err != nil {
			continue
		}
		for _, e := range entries {
			dir := filepath.Join(root, e.Name())
			if _, err := os.Stat(filepath.Join(dir, "RobloxPlayerBeta.exe")); err == nil {
				files = append(files, filepath.Join(dir, "ClientSettings", "ClientAppSettings.json"))
				if len(installs) == 0 || installs[len(installs)-1] != "Roblox" {
					installs = append(installs, "Roblox")
				}
			}
		}
	}
	for _, name := range []string{"Bloxstrap", "Fishstrap", "Voidstrap", "Froststrap"} {
		dir := filepath.Join(local, name)
		if st, err := os.Stat(dir); err == nil && st.IsDir() {
			files = append(files, filepath.Join(dir, "Modifications", "ClientSettings", "ClientAppSettings.json"))
			installs = append(installs, name)
		}
	}
	return files, installs
}

func writeFlags(path string, want map[string]string) error {
	current := map[string]any{}
	existed := false
	if data, err := os.ReadFile(path); err == nil {
		existed = true
		if json.Unmarshal(data, &current) != nil {
			current = map[string]any{} // unreadable: rewrite with ours only
		}
	}
	changed := false
	for _, k := range managedFlags {
		if _, ok := current[k]; ok {
			if v, keep := want[k]; !keep || current[k] != v {
				delete(current, k)
				changed = true
			}
		}
	}
	for k, v := range want {
		if current[k] != v {
			current[k] = v
			changed = true
		}
	}
	if !changed || (!existed && len(current) == 0) {
		return nil
	}
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return err
	}
	keys := make([]string, 0, len(current))
	for k := range current {
		keys = append(keys, k)
	}
	sort.Strings(keys)
	var b strings.Builder
	b.WriteString("{\n")
	for i, k := range keys {
		kj, _ := json.Marshal(k)
		vj, _ := json.Marshal(current[k])
		b.WriteString("  " + string(kj) + ": " + string(vj))
		if i < len(keys)-1 {
			b.WriteString(",")
		}
		b.WriteString("\n")
	}
	b.WriteString("}\n")
	return os.WriteFile(path, []byte(b.String()), 0o644)
}

var fullscreenSetting = regexp.MustCompile(`(<bool name="Fullscreen">)(true|false)(</bool>)`)

// Roblox's own "minimize to tray when closed" setting, whatever Roblox calls it in the file
var traySetting = regexp.MustCompile(`(<bool name="[^"]*[Tt]ray[^"]*">)true(</bool>)`)

func writeNoTray(on bool) {
	if !on {
		return
	}
	local := os.Getenv("LOCALAPPDATA")
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		local = dir
	}
	path := filepath.Join(local, "Roblox", "GlobalBasicSettings_13.xml")
	data, err := os.ReadFile(path)
	if err != nil || !traySetting.Match(data) {
		return
	}
	os.WriteFile(path, traySetting.ReplaceAll(data, []byte("${1}false${2}")), 0o644)
}

// Fullscreen in Roblox's settings file (only when asked for; otherwise Roblox keeps its own choice).
func writeFullscreen(on bool) {
	if !on {
		return
	}
	local := os.Getenv("LOCALAPPDATA")
	if dir := os.Getenv("RHYOLITELOADER_TEST_ROBLOX"); dir != "" {
		local = dir
	}
	for _, path := range []string{
		filepath.Join(local, "Roblox", "GlobalBasicSettings_13.xml"),
		filepath.Join(local, "Packages", "ROBLOXCORPORATION.ROBLOX_55nm5eh3cm0pr", "LocalState", "GlobalBasicSettings_13.xml"),
	} {
		data, err := os.ReadFile(path)
		if err != nil || !fullscreenSetting.Match(data) {
			continue
		}
		next := fullscreenSetting.ReplaceAll(data, []byte("${1}true${3}"))
		if string(next) != string(data) {
			os.WriteFile(path, next, 0o644)
		}
	}
}

// applyLaunchSettings writes the saved settings into Roblox. Returns what was found.
func applyLaunchSettings() []string {
	launchLock.Lock()
	defer launchLock.Unlock()
	if runtime.GOOS != "windows" && os.Getenv("RHYOLITELOADER_TEST_ROBLOX") == "" {
		return nil
	}
	s := loadLaunchSettings()
	files, installs := clientSettingsFiles()
	if _, err := os.Stat(launchPath()); err != nil {
		return installs // never set in the app: leave Roblox's files as they are
	}
	want := s.flags()
	for _, f := range files {
		writeFlags(f, want)
	}
	writeFullscreen(s.Fullscreen)
	writeNoTray(s.NoTray)
	return installs
}

func serveLaunchSettings(w http.ResponseWriter, r *http.Request) {
	if r.Method == http.MethodPost {
		var s LaunchSettings
		if err := json.NewDecoder(io.LimitReader(r.Body, 1<<14)).Decode(&s); err != nil {
			http.Error(w, "bad json", http.StatusBadRequest)
			return
		}
		launchLock.Lock()
		data, _ := json.Marshal(s)
		os.WriteFile(launchPath(), data, 0o644)
		launchLock.Unlock()
		forgetLaunchCache()
	}
	installs := applyLaunchSettings()
	w.Header().Set("Content-Type", "application/json")
	json.NewEncoder(w).Encode(map[string]any{"settings": loadLaunchSettings(), "installs": installs})
}
