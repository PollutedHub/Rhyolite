package main

// Auto update: on start, compare Version with loader/version.json on GitHub. If GitHub has a
// newer build, download it, check its SHA-256, swap it in for this exe and restart. The open
// window reconnects to the new process by itself.

import (
	"archive/tar"
	"archive/zip"
	"compress/gzip"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"os/exec"
	"runtime"
	"strconv"
	"strings"
	"sync"
	"time"
)

// Version of this build. Bump it (and loader/version.json) for every release.
var Version = "1.46.0"

const ManifestURL = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/version.json"

type Manifest struct {
	Version string `json:"version"`
	URL     string `json:"url"`
	SHA256  string `json:"sha256"`
	Notes   string `json:"notes"`
	// RhyoliteLoader's Discord application (Rich Presence); here so it can be set without a new build
	DiscordAppID string `json:"discordAppId"`
	// macOS / Linux builds, by "os-arch" (Windows uses URL / SHA256 above)
	Downloads map[string]Download `json:"downloads"`
}

type Download struct {
	URL    string `json:"url"`
	SHA256 string `json:"sha256"`
	Kind   string `json:"kind"` // "zip" (macOS .app), "tar.gz" (Linux)
}

// this system's download (Windows: the exe itself)
func (m *Manifest) mine() (Download, bool) {
	if runtime.GOOS == "windows" {
		return Download{URL: m.URL, SHA256: m.SHA256, Kind: "exe"}, m.URL != ""
	}
	d, ok := m.Downloads[runtime.GOOS+"-"+runtime.GOARCH]
	return d, ok && d.URL != ""
}

// newer reports whether version a is higher than b ("1.2.0" > "1.1.9").
func newer(a, b string) bool {
	pa, pb := strings.Split(a, "."), strings.Split(b, ".")
	for i := 0; i < len(pa) || i < len(pb); i++ {
		var x, y int
		if i < len(pa) {
			x, _ = strconv.Atoi(pa[i])
		}
		if i < len(pb) {
			y, _ = strconv.Atoi(pb[i])
		}
		if x != y {
			return x > y
		}
	}
	return false
}

// the newest commit on main, or "" if GitHub's API can't be reached (then the branch URL is used)
func latestCommit() string {
	req, _ := http.NewRequest(http.MethodGet, "https://api.github.com/repos/PollutedHub/Rhyolite/commits/main", nil)
	req.Header.Set("Accept", "application/vnd.github.sha")
	req.Header.Set("User-Agent", "RhyoliteLoader")
	resp, err := (&http.Client{Timeout: 10 * time.Second}).Do(req)
	if err != nil {
		return ""
	}
	defer resp.Body.Close()
	body, _ := io.ReadAll(io.LimitReader(resp.Body, 256))
	sha := strings.TrimSpace(string(body))
	if resp.StatusCode != http.StatusOK || len(sha) != 40 || strings.Trim(sha, "0123456789abcdef") != "" {
		return ""
	}
	return sha
}

func fetchManifest() (*Manifest, error) {
	client := &http.Client{Timeout: 10 * time.Second}
	source := ManifestURL
	local := false
	// testing only: a manifest served from this computer
	if test := os.Getenv("RHYOLITELOADER_TEST_MANIFEST"); strings.HasPrefix(test, "http://127.0.0.1:") {
		source, local = test, true
	}
	// GitHub's raw files can be up to 5 minutes stale on the branch URL, so read them from the
	// newest commit instead (a commit's files never change)
	sha := ""
	if !local {
		sha = latestCommit()
		if sha != "" {
			source = strings.Replace(ManifestURL, "refs/heads/main", sha, 1)
		}
	}
	resp, err := client.Get(fmt.Sprintf("%s?t=%d", source, time.Now().Unix()))
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("manifest: %s", resp.Status)
	}
	var m Manifest
	if err := json.NewDecoder(io.LimitReader(resp.Body, 1<<16)).Decode(&m); err != nil {
		return nil, err
	}
	if m.Version == "" || m.URL == "" || len(m.SHA256) != 64 {
		return nil, errors.New("manifest incomplete")
	}
	if !local && !strings.HasPrefix(m.URL, "https://raw.githubusercontent.com/PollutedHub/Rhyolite/") {
		return nil, errors.New("manifest points somewhere unexpected")
	}
	if sha != "" {
		m.URL = strings.Replace(m.URL, "refs/heads/main", sha, 1)
	}
	return &m, nil
}

type progressWriter struct {
	total, done int64
	last        int
	report      func(int)
}

func (p *progressWriter) Write(b []byte) (int, error) {
	p.done += int64(len(b))
	if p.total > 0 {
		if pct := int(p.done * 100 / p.total); pct != p.last {
			p.last = pct
			p.report(pct)
		}
	}
	return len(b), nil
}

func download(m *Manifest, to string, report func(int)) error {
	d, ok := m.mine()
	if !ok {
		return errors.New("no download for this system yet")
	}
	file := to
	if d.Kind != "exe" {
		file = to + ".download"
		defer os.Remove(file)
	}
	client := &http.Client{Timeout: 3 * time.Minute}
	url := d.URL
	if sha := latestCommit(); sha != "" && strings.Contains(url, "/refs/heads/main/") {
		url = strings.Replace(url, "refs/heads/main", sha, 1) // the newest files, never a cached older copy
	}
	resp, err := client.Get(fmt.Sprintf("%s?t=%d", url, time.Now().Unix()))
	if err != nil {
		return err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return fmt.Errorf("download: %s", resp.Status)
	}
	f, err := os.Create(file)
	if err != nil {
		return err
	}
	hash := sha256.New()
	progress := &progressWriter{total: resp.ContentLength, last: -1, report: report}
	_, err = io.Copy(io.MultiWriter(f, hash, progress), io.LimitReader(resp.Body, 150<<20))
	f.Close()
	if err != nil {
		os.Remove(file)
		return err
	}
	if !strings.EqualFold(hex.EncodeToString(hash.Sum(nil)), d.SHA256) {
		os.Remove(file)
		return errors.New("downloaded file didn't match (checksum)")
	}
	// macOS / Linux: the program is inside the download
	switch d.Kind {
	case "zip":
		err = extractZip(file, "RhyoliteLoader.app/Contents/MacOS/RhyoliteLoader", to)
	case "tar.gz":
		err = extractTarGz(file, "RhyoliteLoader", to)
	}
	if err != nil {
		os.Remove(to)
		return err
	}
	os.Chmod(to, 0o755) // needed off Windows; harmless on it
	report(100)
	return nil
}

func extractZip(archive, name, to string) error {
	z, err := zip.OpenReader(archive)
	if err != nil {
		return err
	}
	defer z.Close()
	for _, f := range z.File {
		if f.Name != name {
			continue
		}
		r, err := f.Open()
		if err != nil {
			return err
		}
		defer r.Close()
		return writeFrom(r, to)
	}
	return errors.New("the download didn't have the app in it")
}

func extractTarGz(archive, name, to string) error {
	f, err := os.Open(archive)
	if err != nil {
		return err
	}
	defer f.Close()
	gz, err := gzip.NewReader(f)
	if err != nil {
		return err
	}
	tr := tar.NewReader(gz)
	for {
		h, err := tr.Next()
		if err != nil {
			return errors.New("the download didn't have the app in it")
		}
		if strings.TrimPrefix(h.Name, "./") == name {
			return writeFrom(tr, to)
		}
	}
}

func writeFrom(r io.Reader, to string) error {
	out, err := os.OpenFile(to, os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0o755)
	if err != nil {
		return err
	}
	_, err = io.Copy(out, io.LimitReader(r, 200<<20))
	if cerr := out.Close(); err == nil {
		err = cerr
	}
	return err
}

func updateMessage(state string, m *Manifest, text string) []byte {
	msg := map[string]any{"type": "update", "state": state, "current": Version, "text": text}
	if m != nil {
		msg["version"] = m.Version
		msg["notes"] = m.Notes
	}
	b, _ := json.Marshal(msg)
	return b
}

func (h *Hub) setUpdate(msg []byte) {
	h.mu.Lock()
	h.update = msg
	h.broadcast(msg)
	h.mu.Unlock()
}

// removes the exe left over from the last update
func cleanupOldExe() {
	if exe, err := os.Executable(); err == nil {
		for i := 0; i < 10; i++ {
			if err := os.Remove(exe + ".old"); err == nil || os.IsNotExist(err) {
				return
			}
			time.Sleep(500 * time.Millisecond)
		}
	}
}

var updating sync.Mutex

// checkForUpdate: on a successful update it starts the new exe and exits this one.
// manual: say so when there's nothing new (the footer's "check for updates").
var pendingUpdate *Manifest

// Finds a newer version and shows it in the app's notifications; it installs when you press Update.
func checkForUpdate(hub *Hub, release func(), manual bool) {
	if os.Getenv("RHYOLITELOADER_NO_UPDATE") != "" {
		return
	}
	if !updating.TryLock() {
		return // already checking / installing
	}
	defer updating.Unlock()
	m, err := fetchManifest()
	if err == nil {
		setDefaultDiscordID(m.DiscordAppID)
	}
	if err != nil {
		if manual {
			hub.setUpdate(updateMessage("failed", nil, "couldn't reach GitHub: "+err.Error()))
		}
		return
	}
	if !newer(m.Version, Version) {
		if manual {
			hub.setUpdate(updateMessage("current", m, ""))
		}
		return
	}
	if _, ok := m.mine(); !ok {
		return // not built for this system yet
	}
	pendingUpdate = m
	hub.setUpdate(updateMessage("available", m, ""))
}

// Downloads the update (reporting 0-100%), swaps it in and restarts.
func installUpdate(hub *Hub, release func()) {
	if !updating.TryLock() {
		return
	}
	defer updating.Unlock()
	m := pendingUpdate
	if m == nil {
		return
	}
	exe, err := os.Executable()
	if err != nil {
		return
	}
	fail := func(text string) { hub.setUpdate(updateMessage("failed", m, text)) }
	fresh := exe + ".new"
	err = download(m, fresh, func(pct int) {
		msg := updateMessage("downloading", m, "")
		var obj map[string]any
		json.Unmarshal(msg, &obj)
		obj["progress"] = pct
		b, _ := json.Marshal(obj)
		hub.setUpdate(b)
	})
	if err != nil {
		fail(err.Error())
		return
	}
	// Windows can't overwrite a running exe, but it can rename it.
	old := exe + ".old"
	os.Remove(old)
	if err := os.Rename(exe, old); err != nil {
		os.Remove(fresh)
		fail(err.Error())
		return
	}
	if err := os.Rename(fresh, exe); err != nil {
		os.Rename(old, exe)
		fail(err.Error())
		return
	}
	// the new process waits for the port, so start it first, then step aside
	cmd := exec.Command(exe, "--after-update")
	if err := cmd.Start(); err != nil {
		os.Rename(exe, fresh)
		os.Rename(old, exe)
		os.Remove(fresh)
		fail(err.Error())
		return
	}
	hub.setUpdate(updateMessage("restarting", m, ""))
	time.Sleep(400 * time.Millisecond)
	release()
	releaseThrottles() // (a capped Roblox runs freely until the new version caps it again)
	overlayKill()
	os.Exit(0)
}
