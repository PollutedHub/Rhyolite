using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// launch.json (the same file the Go version used)
public sealed class LaunchSettings {
    [JsonPropertyName("render")] public string Render { get; set; } = "auto";   // auto, d3d11, vulkan, opengl
    [JsonPropertyName("gpu")] public string GpuPref { get; set; } = "";       // "" system default, "power" integrated/power-saving, "perf" discrete/high-performance
    [JsonPropertyName("fullscreen")] public bool Fullscreen { get; set; }
    [JsonPropertyName("exclusive")] public bool Exclusive { get; set; }         // Alt+Enter = exclusive fullscreen
    [JsonPropertyName("cover")] public bool Cover { get; set; }                 // RhyoliteLoader's loading screen
    [JsonPropertyName("coverSet")] public bool CoverSet { get; set; }           // Cover was chosen (otherwise it's on)
    [JsonPropertyName("noTray")] public bool NoTray { get; set; }
    [JsonPropertyName("headless")] public bool Headless { get; set; }
    [JsonPropertyName("trueHeadless")] public bool TrueHeadless { get; set; } // route to the native C++ client instead of hiding real Roblox
    [JsonPropertyName("quality")] public int Quality { get; set; }              // 0 = Roblox's, 1-21
    [JsonPropertyName("textures")] public int Textures { get; set; }            // 0 = normal, 1-4
    [JsonPropertyName("msaa")] public int Msaa { get; set; }                    // 0 auto, 1 off, 2/4/8
    [JsonPropertyName("noGrass")] public bool NoGrass { get; set; }
    [JsonPropertyName("graySky")] public bool GraySky { get; set; }
    [JsonPropertyName("lowMesh")] public bool LowMesh { get; set; }
    [JsonPropertyName("fps")] public int Fps { get; set; }
    [JsonPropertyName("noDpiScale")] public bool NoDpiScale { get; set; }
    [JsonPropertyName("pauseVoxels")] public bool PauseVoxels { get; set; }
    [JsonPropertyName("stillGrass")] public bool StillGrass { get; set; }
    public LaunchSettings Copy() => (LaunchSettings)MemberwiseClone();
}

/// Launching Roblox and the settings written into its files just before it starts.
public static class Launch {
    static readonly object mu = new();
    static string SettingsPath => Paths.File("launch.json");
    public static event Action<long>? Launching;   // place (the loading screen shows up)
    public static event Action? LaunchingHeadless;

    static readonly string[] Managed = [
        "FFlagDebugGraphicsPreferD3D11", "FFlagDebugGraphicsPreferVulkan", "FFlagDebugGraphicsPreferOpenGL", "FFlagDebugGraphicsDisableDirect3D11",
        "FFlagHandleAltEnterFullscreenManually", "DFIntDebugFRMQualityLevelOverride", "DFFlagTextureQualityOverrideEnabled", "DFIntTextureQualityOverride",
        "FIntDebugForceMSAASamples", "FIntFRMMinGrassDistance", "FIntFRMMaxGrassDistance", "FFlagDebugSkyGray",
        "DFIntCSGLevelOfDetailSwitchingDistance", "DFIntCSGLevelOfDetailSwitchingDistanceL12", "DFIntCSGLevelOfDetailSwitchingDistanceL23", "DFIntCSGLevelOfDetailSwitchingDistanceL34",
        "DFFlagDisableDPIScale", "DFFlagDebugPauseVoxelizer", "FIntGrassMovementReducedMotionFactor"];

    public static LaunchSettings Load() {
        LaunchSettings? s = null;
        try { s = JsonSerializer.Deserialize<LaunchSettings>(File.ReadAllText(SettingsPath)); } catch { }
        s ??= new LaunchSettings();
        if (s.Render is not ("d3d11" or "vulkan" or "opengl")) s.Render = "auto";
        if (s.GpuPref is not ("power" or "perf")) s.GpuPref = "";
        if (!s.CoverSet) s.Cover = true; // the loading screen is on until it's switched off
        return s;
    }
    static (LaunchSettings s, DateTime at) cache;
    public static LaunchSettings Cached() { lock (mu) { if (DateTime.UtcNow - cache.at > TimeSpan.FromSeconds(2)) cache = (Load(), DateTime.UtcNow); return cache.s; } }

    public static List<string> Save(LaunchSettings s) {
        lock (mu) { File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s)); cache = default; }
        return Apply();
    }

    static Dictionary<string, string> Flags(LaunchSettings s) {
        var f = new Dictionary<string, string>();
        var render = OperatingSystem.IsWindows() ? s.Render : "auto"; bool exclusive = OperatingSystem.IsWindows() && s.Exclusive;
        switch (render) {
            case "d3d11": f["FFlagDebugGraphicsPreferD3D11"] = "True"; break;
            case "vulkan": f["FFlagDebugGraphicsPreferVulkan"] = "True"; f["FFlagDebugGraphicsDisableDirect3D11"] = "True"; break;
            case "opengl": f["FFlagDebugGraphicsPreferOpenGL"] = "True"; f["FFlagDebugGraphicsDisableDirect3D11"] = "True"; break;
        }
        if (exclusive) f["FFlagHandleAltEnterFullscreenManually"] = "False";
        if (s.Quality is >= 1 and <= 21) f["DFIntDebugFRMQualityLevelOverride"] = s.Quality.ToString();
        if (s.Textures is >= 1 and <= 4) { f["DFFlagTextureQualityOverrideEnabled"] = "True"; f["DFIntTextureQualityOverride"] = (s.Textures - 1).ToString(); }
        if (s.Msaa is 1 or 2 or 4 or 8) f["FIntDebugForceMSAASamples"] = s.Msaa.ToString();
        if (s.NoGrass) { f["FIntFRMMinGrassDistance"] = "0"; f["FIntFRMMaxGrassDistance"] = "0"; }
        if (s.GraySky) f["FFlagDebugSkyGray"] = "True";
        if (s.NoDpiScale) f["DFFlagDisableDPIScale"] = "True";
        if (s.PauseVoxels) f["DFFlagDebugPauseVoxelizer"] = "True";
        if (s.StillGrass) f["FIntGrassMovementReducedMotionFactor"] = "0";
        if (s.LowMesh) foreach (var k in new[] { "", "L12", "L23", "L34" }) f["DFIntCSGLevelOfDetailSwitchingDistance" + k] = "0";
        // headless launching (Windows): nothing is looked at, so everything that holds memory goes as low as it can:
        // lowest quality, lowest textures, no anti-aliasing, no grass, plain sky, lowest-detail models, lighting paused
        if (s.Headless && OperatingSystem.IsWindows()) {
            f["DFIntDebugFRMQualityLevelOverride"] = "1";
            f["DFFlagTextureQualityOverrideEnabled"] = "True"; f["DFIntTextureQualityOverride"] = "0";
            f["FIntDebugForceMSAASamples"] = "1";
            f["FIntFRMMinGrassDistance"] = "0"; f["FIntFRMMaxGrassDistance"] = "0";
            f["FFlagDebugSkyGray"] = "True";
            f["DFFlagDebugPauseVoxelizer"] = "True";
            foreach (var k in new[] { "", "L12", "L23", "L34" }) f["DFIntCSGLevelOfDetailSwitchingDistance" + k] = "0";
        }
        return f;
    }

    static bool Test => Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_ROBLOX") is { Length: > 0 };
    static string Local => Test ? Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_ROBLOX")! : Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";

    public static List<string> MacRobloxApps() {
        var outp = new List<string>(); var seen = new HashSet<string>();
        void Add(string app) { if (seen.Add(app) && Directory.Exists(Path.Combine(app, "Contents", "MacOS"))) outp.Add(app); else seen.Add(app); }
        void Look(string dir, int depth) {
            if (depth > 4) return;
            string[] subs; try { subs = Directory.GetDirectories(dir); } catch { return; }
            foreach (var p in subs) {
                var name = Path.GetFileName(p);
                if (name.EndsWith(".app")) { if (name is "Roblox.app" or "RobloxPlayer.app") Add(p); Look(Path.Combine(p, "Contents", "MacOS"), depth + 1); continue; }
                Look(p, depth + 1);
            }
        }
        foreach (var p in new[] { "/Applications/Roblox.app", Path.Combine(Paths.Home, "Applications", "Roblox.app") })
            if (Directory.Exists(p)) { Add(p); Look(Path.Combine(p, "Contents", "MacOS"), 1); }
        Look(Path.Combine(Paths.Home, "Library", "Roblox"), 0);
        return outp;
    }
    public const string SoberId = "org.vinegarhq.Sober";
    public static bool SoberInstalled => Directory.Exists(Paths.SoberDir()) || Directory.Exists("/var/lib/flatpak/app/" + SoberId) || Directory.Exists(Path.Combine(Paths.Home, ".local/share/flatpak/app", SoberId));

    /// Roblox's ClientAppSettings.json files (every installed version, and Bloxstrap & co), and what's installed
    static (List<string> files, List<string> installs) ClientSettingsFiles() {
        var files = new List<string>(); var installs = new List<string>();
        if (!Test) {
            if (OperatingSystem.IsMacOS()) { foreach (var app in MacRobloxApps()) { files.Add(Path.Combine(app, "Contents", "MacOS", "ClientSettings", "ClientAppSettings.json")); installs.Add("Roblox"); } return (files, installs); }
            if (OperatingSystem.IsLinux()) { if (SoberInstalled) installs.Add("Sober"); return (files, installs); }
        }
        var roots = new List<string> { Path.Combine(Local, "Roblox", "Versions") };
        if (!Test) foreach (var env in new[] { "ProgramFiles(x86)", "ProgramFiles" }) if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } b) roots.Add(Path.Combine(b, "Roblox", "Versions"));
        foreach (var root in roots) {
            string[] dirs; try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var dir in dirs) if (File.Exists(Path.Combine(dir, "RobloxPlayerBeta.exe"))) {
                files.Add(Path.Combine(dir, "ClientSettings", "ClientAppSettings.json"));
                if (installs.Count == 0 || installs[^1] != "Roblox") installs.Add("Roblox");
            }
        }
        foreach (var name in new[] { "Bloxstrap", "Fishstrap", "Voidstrap", "Froststrap" }) {
            var dir = Path.Combine(Local, name);
            if (Directory.Exists(dir)) { files.Add(Path.Combine(dir, "Modifications", "ClientSettings", "ClientAppSettings.json")); installs.Add(name); }
        }
        return (files, installs);
    }

    /// RhyoliteLoader's flags in one ClientAppSettings.json; other flags in it are kept
    static void WriteFlags(string path, Dictionary<string, string> want) {
        var cur = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal); bool existed = false;
        try { if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject o) { existed = true; foreach (var (k, v) in o) cur[k] = v?.DeepClone(); } } catch { existed = File.Exists(path); }
        bool changed = false;
        foreach (var k in Managed) if (cur.TryGetValue(k, out var v) && (!want.TryGetValue(k, out var keep) || v?.ToString() != keep)) { cur.Remove(k); changed = true; }
        foreach (var (k, v) in want) if (!cur.TryGetValue(k, out var c) || c?.ToString() != v) { cur[k] = v; changed = true; }
        if (!changed || (!existed && cur.Count == 0)) return;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var sb = new StringBuilder("{\n"); int i = 0;
            foreach (var (k, v) in cur) sb.Append("  ").Append(JsonSerializer.Serialize(k)).Append(": ").Append(v?.ToJsonString() ?? "null").Append(++i < cur.Count ? ",\n" : "\n");
            File.WriteAllText(path, sb.Append("}\n").ToString());
        } catch { }
    }
    /// Sober keeps its flags in its config.json ("fflags", typed values)
    static void WriteSoberFlags(Dictionary<string, string> want) {
        var path = Paths.SoberDir("config", "sober", "config.json");
        JsonObject cfg; try { cfg = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new Exception(); } catch { return; } // not set up yet, or unreadable: never overwrite
        var flags = cfg["fflags"] as JsonObject ?? new JsonObject();
        JsonNode Typed(string v) => v is "True" or "true" ? true : v is "False" or "false" ? false : int.TryParse(v, out var n) ? n : v;
        bool changed = false;
        foreach (var k in Managed) if (flags.ContainsKey(k) && !want.ContainsKey(k)) { flags.Remove(k); changed = true; }
        foreach (var (k, v) in want) { var t = Typed(v); if (flags[k]?.ToJsonString() != t.ToJsonString()) { flags[k] = t; changed = true; } }
        if (!changed) return;
        cfg["fflags"] = flags.DeepClone();
        try { File.WriteAllText(path, cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }

    /// Roblox's GlobalBasicSettings (fullscreen, tray, frame rate)
    static string[] GlobalSettingsFiles() {
        if (Test) return [Path.Combine(Local, "Roblox", "GlobalBasicSettings_13.xml")];
        if (OperatingSystem.IsWindows()) return [Path.Combine(Local, "Roblox", "GlobalBasicSettings_13.xml"), Path.Combine(Local, "Packages", "ROBLOXCORPORATION.ROBLOX_55nm5eh3cm0pr", "LocalState", "GlobalBasicSettings_13.xml")];
        if (OperatingSystem.IsMacOS()) return [Path.Combine(Paths.Home, "Library", "Roblox", "GlobalBasicSettings_13.xml")];
        return [Paths.SoberDir("data", "sober", "appData", "GlobalBasicSettings_13.xml")];
    }
    static readonly Regex FullscreenRe = new(@"(<bool name=""Fullscreen"">)(true|false)(</bool>)");
    static readonly Regex TrayRe = new(@"(<bool name=""[^""]*[Tt]ray[^""]*"">)true(</bool>)");
    static readonly Regex FramerateRe = new(@"(<int name=""FramerateCap"">)(-?\d+)(</int>)");
    static void Rewrite(Func<string, string?> change) {
        foreach (var path in GlobalSettingsFiles()) {
            try { var data = File.ReadAllText(path); var next = change(data); if (next != null && next != data) File.WriteAllText(path, next); } catch { }
        }
    }
    static void WriteFramerate(int fps) {
        var origPath = Paths.File("framerate_orig.txt");
        string? orig = File.Exists(origPath) ? File.ReadAllText(origPath).Trim() : null;
        Rewrite(data => {
            var m = FramerateRe.Match(data); if (!m.Success) return null;
            if (fps > 0) { if (orig == null) { File.WriteAllText(origPath, m.Groups[2].Value); orig = m.Groups[2].Value; } return FramerateRe.Replace(data, "${1}" + fps + "${3}"); }
            return orig != null ? FramerateRe.Replace(data, "${1}" + orig + "${3}") : null; // the user's own cap back
        });
        if (fps <= 0 && orig != null) try { File.Delete(origPath); } catch { }
    }

    /// written just before Roblox starts (only once the settings were changed in the app)
    public static List<string> Apply() {
        lock (mu) {
            var s = Load(); var (files, installs) = ClientSettingsFiles();
            if (!File.Exists(SettingsPath)) return installs; // never set in the app: Roblox's files stay as they are
            var want = Flags(s);
            foreach (var f in files) WriteFlags(f, want);
            if (OperatingSystem.IsLinux()) WriteSoberFlags(want);
            if (s.Fullscreen) Rewrite(d => FullscreenRe.IsMatch(d) ? FullscreenRe.Replace(d, "${1}true${3}") : null);
            if (s.NoTray && OperatingSystem.IsWindows()) Rewrite(d => TrayRe.IsMatch(d) ? TrayRe.Replace(d, "${1}false${2}") : null);
            WriteFramerate(s.Fps);
            if (OperatingSystem.IsWindows()) foreach (var exe in files.Select(PlayerExeFor).Where(x => x != "").Distinct()) SetGpuPreference(exe, s.GpuPref);
            return installs;
        }
    }

    /// a ClientAppSettings.json path -> the RobloxPlayerBeta.exe that reads it
    static string PlayerExeFor(string settingsPath) {
        try { var exe = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(settingsPath))!, "RobloxPlayerBeta.exe"); return File.Exists(exe) ? exe : ""; } catch { return ""; }
    }

    /// The same per-app "Graphics preference" Windows Settings > Display > Graphics sets: a registry value
    /// under the current user, keyed by the exe's full path. No admin needed, nothing hidden from the user -
    /// it shows up in Windows' own Graphics settings page, next to anything set there by hand.
    public static void SetGpuPreference(string exe, string pref) {
        try {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences");
            if (pref == "power") k.SetValue(exe, "GpuPreference=1;");
            else if (pref == "perf") k.SetValue(exe, "GpuPreference=2;");
            else k.DeleteValue(exe, false);
        } catch { }
    }

    static readonly Regex PlaceInText = new(@"(?:games/|placeId=|^)(\d{5,})");
    public static long ParsePlace(string s) { var m = PlaceInText.Match(s.Trim()); return m.Success && long.TryParse(m.Groups[1].Value, out var id) ? id : 0; }

    public static void Start(long place, string job, string link) {
        string target;
        if (link.StartsWith("roblox://") || link.StartsWith("roblox-player:") || link.StartsWith("https://www.roblox.com/") || link.StartsWith("https://roblox.com/")) target = link;
        else if (place != 0) { target = $"roblox://experiences/start?placeId={place}"; if (job != "") target += "&gameInstanceId=" + Uri.EscapeDataString(job); }
        else throw new Exception("nothing to launch");
        Apply();
        if (place == 0) place = ParsePlace(link);
        if (Cached().Headless) LaunchingHeadless?.Invoke(); else Launching?.Invoke(place);
        if (Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_LAUNCH") is { Length: > 0 } testPath) { (Procs.Os as FakeProcs)?.Launched(); File.WriteAllText(testPath, target + "\n"); return; }
        // Native headless path: when Headless is on and the standalone C++ client
        // is present (or can be fetched), spawn it instead of launching Roblox.
        // No GPU, ~4 MB per instance. Falls through to the old hide-the-window
        // path if the binary can't be obtained.
        if (Cached().TrueHeadless && place != 0) {
            string diag = $"{DateTime.Now:HH:mm:ss.fff} native-headless: TrueHeadless=on place={place}; ";
            try {
                diag += $"binary-path={NativeHeadless.BinaryPath}; ";
                diag += $"file-exists={File.Exists(NativeHeadless.BinaryPath)}; ";
                var ok = Task.Run(() => NativeHeadless.EnsureAsync()).GetAwaiter().GetResult();
                diag += ok ? "ensure=ok; " : "ensure=NOT_OK; ";
                if (ok) {
                    var acct = AccountStore.All().FirstOrDefault();
                    diag += acct == null ? "no-account; " : $"account={acct.UserId}; ";
                    var cookie = acct != null ? AccountStore.Cookie(acct) : null;
                    diag += string.IsNullOrEmpty(cookie) ? "no-cookie; " : $"cookie-len={cookie!.Length}; ";
                    if (!string.IsNullOrEmpty(cookie)) {
                        var pid = NativeHeadless.Spawn(place, cookie!);
                        try { File.AppendAllText(Paths.File("native_headless.log"), diag + $"SPAWNED pid {pid}\n"); } catch { }
                        return;
                    }
                }
            } catch (Exception ex) { diag += "exception: " + ex.GetType().Name + ": " + ex.Message + "; "; }
            try { File.AppendAllText(Paths.File("native_headless.log"), diag + "FALLBACK\n"); } catch { }
        }
        if (OperatingSystem.IsWindows()) AccountLauncher.AllowMultiple(); // (Multi Roblox: the ones already open stay)
        if (OperatingSystem.IsWindows() && AccountSettings.Get().Multi) MultiRoblox.BeforeLaunch();
        // Windows: through the link's registered program with Explorer as its parent (not counted as Rhyolite's in Task Manager)
        if (OperatingSystem.IsWindows() && !target.StartsWith("https://") && target.IndexOf(':') is > 0 and var colon
            && Detached.HandlerLine(target[..colon], target) is { } h && Detached.StartLine(h.cmd, h.dir)) return;
        ProcessStartInfo psi;
        if (OperatingSystem.IsWindows()) psi = new ProcessStartInfo(target) { UseShellExecute = true };
        else if (OperatingSystem.IsMacOS()) psi = new ProcessStartInfo("open", [target]); // the Roblox app handles roblox:// links
        else if (SoberInstalled && FindOnPath("flatpak") is { } flatpak) psi = new ProcessStartInfo(flatpak, ["run", SoberId, "--", target]);
        else psi = new ProcessStartInfo("xdg-open", [target]);
        Process.Start(psi)?.Dispose();
    }
    static string? FindOnPath(string exe) {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) { var p = Path.Combine(dir, exe); if (File.Exists(p)) return p; }
        return null;
    }

    /* ---------- finding games ---------- */
    static void Walk(JsonNode? v, HashSet<long> seen, List<GameInfo> into) {
        if (v is JsonObject o) {
            long uni = o.Long("universeId"); if (uni == 0) uni = o.Long("universeID");
            long place = o.Long("rootPlaceId"); if (place == 0) place = o.Long("placeId");
            var name = o.Str("name");
            if (uni != 0 && place != 0 && name != "" && seen.Add(uni))
                into.Add(new GameInfo { UniverseId = uni, PlaceId = place, Name = name, Playing = o.Long("playerCount") + o.Long("playing"), Up = o.Long("totalUpVotes"), Down = o.Long("totalDownVotes"), Genre = o.Str("genreL1") });
            foreach (var (_, c) in o) Walk(c, seen, into);
        } else if (v is JsonArray a) foreach (var c in a) Walk(c, seen, into);
    }
    public static async Task<List<GameInfo>> Search(string query) => (await SearchPage(query, "")).games;
    /// one page of games: with a search, Roblox's search (40 a page); without one, Roblox's own lists (trending,
    /// most playing, up and coming...: a few hundred a page). next: what to pass for the page after ("" = no more)
    public static async Task<(List<GameInfo> games, string next)> SearchPage(string query, string token) {
        query = query.Trim();
        if (Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_GAMES") != null)
            return ([new() { PlaceId = 72858262610964, UniverseId = 1, Name = "Tap Simulator REBORN", Playing = 30500, Up = 93000, Down = 7000 }, new() { PlaceId = 292439477, UniverseId = 2, Name = "Prison Life", Playing = 3000, Up = 85000, Down = 15000 }], "");
        var id = ParsePlace(query);
        if (id != 0 && (query == id.ToString() || query.Contains("roblox.com"))) return (await RobloxWeb.GameByPlace(id) is { } g ? [g] : [], "");
        bool explore = query == "" || query.Equals("popular", StringComparison.OrdinalIgnoreCase);
        var url = explore
            ? "https://apis.roblox.com/explore-api/v1/get-sorts?sessionId=rhyolite&device=computer&country=all" + (token != "" ? "&sortsPageToken=" + Uri.EscapeDataString(token) : "")
            : "https://apis.roblox.com/search-api/omni-search?pageType=Games&sessionId=rhyolite&searchQuery=" + Uri.EscapeDataString(query) + (token != "" ? "&pageToken=" + Uri.EscapeDataString(token) : "");
        var raw = await RobloxWeb.Get(url);
        var games = new List<GameInfo>(); Walk(raw, new(), games);
        var next = raw?[explore ? "nextSortsPageToken" : "nextPageToken"]?.ToString() ?? "";
        if (games.Count == 0) next = "";
        var icons = await RobloxWeb.Icons(games.Select(x => x.UniverseId));
        foreach (var g in games) g.Icon = icons.GetValueOrDefault(g.UniverseId, "");
        return (games, next);
    }
}

/// data.json: groups, launch target and app options (the same file the Go version used)
public static class Data {
    static JsonObject? data;
    static readonly object mu = new();
    static string FilePath => Paths.File("data.json");
    public static JsonObject All { get { lock (mu) { if (data != null) return data; try { data = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject; } catch { } return data ??= new JsonObject(); } } }
    public static JsonObject Options { get { var a = All; if (a["options"] is not JsonObject o) a["options"] = o = new JsonObject(); return o; } }
    public static void Save() { lock (mu) try { File.WriteAllText(FilePath, All.ToJsonString()); } catch { } }
}
