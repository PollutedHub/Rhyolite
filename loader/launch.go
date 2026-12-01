package main

// Launch settings: render mode and fullscreen, applied to Roblox's own settings files before a
// launch (and when they're saved, so a Roblox started some other way uses them too).
//
// Render mode uses Roblox's ClientAppSettings.json, which only reads the flags on Roblox's
// allowlist; the ones used here (D3D11 / Vulkan / OpenGL preference, Alt+Enter fullscreen) are on it.
// Fullscreen is the Fullscreen setting in GlobalBasicSettings_13.xml, the same one Roblox's menu sets.

import (
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"runtime"
	"sort"
	"strconv"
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
	// graphics set when Roblox starts (no executor needed; only flags on Roblox's allowlist)
	Quality  int  `json:"quality"`  // 0 = Roblox's own setting, 1 (lowest) - 21 (highest)
	Textures int  `json:"textures"` // 0 = normal, 1 lowest - 4 highest (texture quality 0-3)
	MSAA     int  `json:"msaa"`     // 0 = automatic, 1 = off, 2 / 4 / 8
	NoGrass  bool `json:"noGrass"`
	GraySky  bool `json:"graySky"`
	LowMesh  bool `json:"lowMesh"` // models drop to their lowest detail
	FPS      int  `json:"fps"`     // Roblox's max frame rate (0 = its own setting); fewer frames = less CPU
}

var launchLock sync.Mutex

// flags this app manages; others in the file are left alone
var managedFlags = []string{
	"FFlagDebugGraphicsPreferD3D11",
	"FFlagDebugGraphicsPreferVulkan",
	"FFlagDebugGraphicsPreferOpenGL",
	"FFlagDebugGraphicsDisableDirect3D11",
	"FFlagHandleAltEnterFullscreenManually",
	"DFIntDebugFRMQualityLevelOverride",
	"DFFlagTextureQualityOverrideEnabled",
	"DFIntTextureQualityOverride",
	"FIntDebugForceMSAASamples",
	"FIntFRMMinGrassDistance",
	"FIntFRMMaxGrassDistance",
	"FFlagDebugSkyGray",
	"DFIntCSGLevelOfDetailSwitchingDistance",
	"DFIntCSGLevelOfDetailSwitchingDistanceL12",
	"DFIntCSGLevelOfDetailSwitchingDistanceL23",
	"DFIntCSGLevelOfDetailSwitchingDistanceL34",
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
	render := s.Render
	if runtime.GOOS != "windows" {
		render, s.Exclusive = "auto", false // Windows-only choices
	}
	switch render {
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
	if s.Quality >= 1 && s.Quality <= 21 {
		f["DFIntDebugFRMQualityLevelOverride"] = strconv.Itoa(s.Quality)
	}
	if s.Textures >= 1 && s.Textures <= 4 {
		f["DFFlagTextureQualityOverrideEnabled"] = "True"
		f["DFIntTextureQualityOverride"] = strconv.Itoa(s.Textures - 1)
	}
	switch s.MSAA {
	case 1, 2, 4, 8:
		f["FIntDebugForceMSAASamples"] = strconv.Itoa(s.MSAA)
	}
	if s.NoGrass {
		f["FIntFRMMinGrassDistance"] = "0"
		f["FIntFRMMaxGrassDistance"] = "0"
	}
	if s.GraySky {
		f["FFlagDebugSkyGray"] = "True"
	}
	if s.LowMesh {
		for _, k := range []string{"", "L12", "L23", "L34"} {
			f["DFIntCSGLevelOfDetailSwitchingDistance"+k] = "0"
		}
	}
	return f
}

// Where Roblox reads ClientAppSettings.json: every installed version folder, plus the
// Modifications folder of bootstrappers (they copy it into Roblox on each launch).
func clientSettingsFiles() (files []string, installs []string) {
	if os.Getenv("RHYOLITELOADER_TEST_ROBLOX") == "" {
		switch runtime.GOOS {
		case "darwin":
			for _, app := range macRobloxApps() {
				files = append(files, filepath.Join(app, "Contents", "MacOS", "ClientSettings", "ClientAppSettings.json"))
				installs = append(installs, "Roblox")
			}
			return files, installs
		case "linux":
			if soberInstalled() {
				installs = append(installs, "Sober") // its flags live in its config.json (writeSoberFlags)
			}
			return nil, installs
		}
	}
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
	if !on || runtime.GOOS != "windows" {
		return
	}
	for _, path := range globalSettingsFiles() {
		data, err := os.ReadFile(path)
		if err != nil || !traySetting.Match(data) {
			continue
		}
		os.WriteFile(path, traySetting.ReplaceAll(data, []byte("${1}false${2}")), 0o644)
	}
}

// Fullscreen in Roblox's settings file (only when asked for; otherwise Roblox keeps its own choice).
func writeFullscreen(on bool) {
	if !on {
		return
	}
	for _, path := range globalSettingsFiles() {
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

var framerateSetting = regexp.MustCompile(`(<int name="FramerateCap">)(-?\d+)(</int>)`)

// Roblox's own max frame rate setting, read when it starts. Your own value is kept and put back
// when this is set to "Roblox" again.
func writeFramerate(fps int) {
	origPath := filepath.Join(filepath.Dir(dataPath()), "framerate_orig.txt")
	orig, origErr := os.ReadFile(origPath)
	for _, path := range globalSettingsFiles() {
		data, err := os.ReadFile(path)
		if err != nil {
			continue
		}
		m := framerateSetting.FindSubmatch(data)
		if m == nil {
			continue
		}
		var next []byte
		if fps > 0 {
			if origErr != nil {
				os.WriteFile(origPath, m[2], 0o644)
				orig, origErr = m[2], nil
			}
			next = framerateSetting.ReplaceAll(data, []byte("${1}"+strconv.Itoa(fps)+"${3}"))
		} else if origErr == nil {
			next = framerateSetting.ReplaceAll(data, []byte("${1}"+string(orig)+"${3}"))
		} else {
			continue
		}
		if string(next) != string(data) {
			os.WriteFile(path, next, 0o644)
		}
	}
	if fps <= 0 && origErr == nil {
		os.Remove(origPath)
	}
}

// applyLaunchSettings writes the saved settings into Roblox. Returns what was found.
func applyLaunchSettings() []string {
	launchLock.Lock()
	defer launchLock.Unlock()
	s := loadLaunchSettings()
	files, installs := clientSettingsFiles()
	if _, err := os.Stat(launchPath()); err != nil {
		return installs // never set in the app: leave Roblox's files as they are
	}
	want := s.flags()
	for _, f := range files {
		writeFlags(f, want)
	}
	if runtime.GOOS == "linux" {
		writeSoberFlags(want)
	}
	writeFullscreen(s.Fullscreen)
	writeNoTray(s.NoTray)
	writeFramerate(s.FPS)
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

// Sober reads flags from the "fflags" part of its own config.json (with real true / numbers)
func writeSoberFlags(want map[string]string) {
	path := soberDir("config", "sober", "config.json")
	data, err := os.ReadFile(path)
	if err != nil {
		return // Sober not set up yet
	}
	var cfg map[string]json.RawMessage
	if json.Unmarshal(data, &cfg) != nil {
		return // never overwrite a config we can't read
	}
	flags := map[string]any{}
	if raw, ok := cfg["fflags"]; ok {
		json.Unmarshal(raw, &flags)
	}
	typed := func(v string) any {
		switch v {
		case "True", "true":
			return true
		case "False", "false":
			return false
		}
		if n, err := strconv.Atoi(v); err == nil {
			return n
		}
		return v
	}
	changed := false
	for _, k := range managedFlags {
		if _, ok := flags[k]; ok {
			if _, keep := want[k]; !keep {
				delete(flags, k)
				changed = true
			}
		}
	}
	for k, v := range want {
		if tv := typed(v); fmt.Sprint(flags[k]) != fmt.Sprint(tv) {
			flags[k] = tv
			changed = true
		}
	}
	if !changed {
		return
	}
	raw, _ := json.Marshal(flags)
	cfg["fflags"] = raw
	out, err := json.MarshalIndent(cfg, "", "    ")
	if err == nil {
		os.WriteFile(path, out, 0o644)
	}
}
