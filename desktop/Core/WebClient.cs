using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// The WebClient: rhyoblox (github.com/PollutedHub/rhyoblox), a native build of Roblox's own web player.
/// Installed into the app's folder from rhyoblox's "latest" release, and started as a saved account in a game.
/// It is Roblox's own client code, unchanged: nothing here injects into it or runs scripts in it.
///
/// Folder (AppData/webclient):
///   app/            the unpacked release (rhyoblox.exe, its DLLs, data/)
///   build-id.txt    the installed build (the release's commit)
///   profiles/<id>/  each account's own browser storage, so several accounts can run at once
///   runs/           a log and a live status file per launch (the newest 30 are kept)
public static class WebClient {
    const string Repo = "PollutedHub/rhyoblox";
    /// passed as AccountLauncher.Start's exe: start the account in the WebClient
    public const string Marker = "webclient:";
    const string ZipName = "rhyoblox-windows-x64.zip";
    static string ZipUrl => $"https://github.com/{Repo}/releases/download/latest/{ZipName}";
    static string IdUrl => $"https://github.com/{Repo}/releases/download/latest/build-id.txt";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader" } } };

    public static string Dir => Paths.File("webclient");
    public static string AppDir => Path.Combine(Dir, "app");
    public static string Exe => Path.Combine(AppDir, "rhyoblox.exe");
    /// game files (textures, meshes, sounds) every account uses; carried over by Install
    static string ContentDir(string app) => Path.Combine(app, "data", "content");
    static string IdFile => Path.Combine(Dir, "build-id.txt");
    public static string RunsDir => Path.Combine(Dir, "runs");
    public static bool Supported => OperatingSystem.IsWindows();
    public static bool Installed => File.Exists(Exe);
    public static string InstalledBuild { get { try { return File.ReadAllText(IdFile).Trim(); } catch { return ""; } } }
    public static string Short(string build) => build.Length > 7 ? build[..7] : build;

    public static event Action? Changed;
    /// a WebClient started with the loading screen in its window: (pid, place)
    public static event Action<uint, long>? Covered;
    static void Fire() { try { Changed?.Invoke(); } catch { } }

    /* ---------- settings (data.json "webclient") ---------- */
    public sealed class Settings {
        public int Width = 1280, Height = 720;
        public int FpsCap;            // 0 = the client's own pacing
        public int BgFps = 15;        // while its window isn't focused (0 = same as focused)
        public bool Headless;         // no window, no sound, 10 FPS, below-normal priority
        public bool FullHeadless;     // on top of Headless: no GPU work, no render-only asset fetches,
                                      // no audio, full engine FPS. For mass-farming (50-150 MB RAM,
                                      // 1-3% CPU per instance).
        public bool Mute;
        public bool ExitOnLeave;      // close it when the player leaves the game
        public bool AutoUpdate = true;
        public string Priority = "";  // "" | below | idle
        public int CpuCap;            // % of the PC, 0 = none (picks cores, so it stays smooth)
        public bool EcoMode;          // Windows' power-saving mode for the process
        public int TrimEvery;         // s, 0 = off: moves unused memory out of RAM on a timer
        public bool AutoRejoin;       // start it again if it closes on its own (not when you close it)
        public bool InPicker = true;  // Accounts' Launch offers the WebClient next to Roblox
        public int MemorySaver = 1;   // 0 off, 1 balanced (lowest textures, fewer engine threads), 2 max (also smallest mips, no lighting)
    }
    static JsonObject Node => Data.Options["webclient"] is JsonObject o ? o : (JsonObject)(Data.Options["webclient"] = new JsonObject())!;
    public static Settings Get() {
        var o = Data.Options.Obj("webclient");
        return new Settings {
            Width = (int)Math.Clamp(o.Long("width", 1280), 320, 7680), Height = (int)Math.Clamp(o.Long("height", 720), 240, 4320),
            FpsCap = (int)Math.Clamp(o.Long("fpsCap", 0), 0, 1000), BgFps = (int)Math.Clamp(o.Long("bgFps", 15), 0, 1000),
            Headless = o.Bool("headless"), FullHeadless = o.Bool("fullHeadless"),
            Mute = o.Bool("mute"), ExitOnLeave = o.Bool("exitOnLeave"), AutoUpdate = o.Bool("autoUpdate", true),
            Priority = o.Str("priority") is "below" or "idle" ? o.Str("priority") : "",
            CpuCap = (int)Math.Clamp(o.Long("cpuCap", 0), 0, 100), EcoMode = o.Bool("eco"), TrimEvery = (int)Math.Clamp(o.Long("trimEvery", 0), 0, 3600),
            AutoRejoin = o.Bool("autoRejoin"), InPicker = o.Bool("inPicker", true),
            MemorySaver = (int)Math.Clamp(o.Long("memorySaver", 1), 0, 2),
        };
    }
    /// (no Changed: nothing listening to it shows these, and redrawing for every switch made the page flash)
    public static void Set(Action<JsonObject> change) { change(Node); Data.Save(); }

    /* ---------- install / update / uninstall ---------- */
    public static async Task<string> LatestBuild(CancellationToken ct = default) {
        var s = (await http.GetStringAsync(IdUrl, ct)).Trim();
        return Regex.IsMatch(s, "^[0-9a-f]{7,40}$") ? s : throw new Exception("The WebClient release didn't say which build it is");
    }
    static int installing;
    public static bool Busy => Volatile.Read(ref installing) != 0;

    /// Downloads and unpacks the latest build. The old one stays until the new one is in place.
    public static async Task Install(Action<double, string> progress, CancellationToken ct) {
        if (!Supported) throw new Exception("The WebClient runs on Windows");
        if (Interlocked.Exchange(ref installing, 1) != 0) throw new Exception("Already installing");
        Fire(); // (the tab shows it's busy, also when the automatic update started it)
        try {
            if (Running().Count > 0) throw new Exception("Close the WebClient instances first (they run from this install)");
            Directory.CreateDirectory(Dir);
            progress(0, "Checking the latest build...");
            string build = "";
            try { build = await LatestBuild(ct); } catch (Exception e) when (e is not OperationCanceledException) { }
            var zip = Path.Combine(Dir, "download.zip"); var part = zip + ".part";
            using (var res = await http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct)) {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? 0, got = 0;
                await using var src = await res.Content.ReadAsStreamAsync(ct);
                await using (var dst = File.Create(part)) {
                    var buf = new byte[1 << 16]; int n; long shown = 0;
                    while ((n = await src.ReadAsync(buf, ct)) > 0) {
                        await dst.WriteAsync(buf.AsMemory(0, n), ct); got += n;
                        if (got - shown > 1 << 20 || got == total) { shown = got; progress(total > 0 ? got * .85 / total : .4, $"Downloading... {got >> 20} / {(total > 0 ? (total >> 20) + " MB" : "? MB")}"); }
                    }
                }
                if (total > 0 && got != total) throw new Exception("The download was cut short, try again");
            }
            File.Move(part, zip, true);
            progress(.88, "Unpacking...");
            var fresh = Path.Combine(Dir, "app-new"); var prev = Path.Combine(Dir, "app-prev");
            TryDelete(fresh);
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, fresh, true), ct);
            // the zip holds one folder (rhyoblox-windows-x64/); its contents are the app
            var inner = Directory.GetFiles(fresh, "rhyoblox.exe", SearchOption.AllDirectories).FirstOrDefault()
                        ?? throw new Exception("The download has no rhyoblox.exe in it");
            var root = Path.GetDirectoryName(inner)!;
            progress(.95, "Putting it in place...");
            TryDelete(prev);
            if (Directory.Exists(AppDir)) Directory.Move(AppDir, prev);
            try { Directory.Move(root, AppDir); }
            catch { if (Directory.Exists(prev) && !Directory.Exists(AppDir)) Directory.Move(prev, AppDir); throw; }
            await Task.Run(() => KeepDownloads(ContentDir(prev), ContentDir(AppDir)), CancellationToken.None);
            TryDelete(prev); TryDelete(fresh); try { File.Delete(zip); } catch { }
            if (build != "") File.WriteAllText(IdFile, build);
            progress(1, "Installed");
        } finally {
            Volatile.Write(ref installing, 0);
            Fire();
        }
    }
    public static void Uninstall() {
        if (Running().Count > 0) throw new Exception("Close the WebClient instances first");
        TryDelete(AppDir); TryDelete(Path.Combine(Dir, "app-prev")); TryDelete(Path.Combine(Dir, "app-new"));
        try { File.Delete(IdFile); } catch { }
        Fire();
    }
    static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

    /* ---------- shared downloads ---------- */
    // Roblox names these files after a hash of what's in them, so one copy is right for every account and every version
    const long SharedMax = 10L << 30;
    static bool IsShared(string file) => Regex.IsMatch(Path.GetFileName(file), @"^[0-9a-fA-F]{32,}(\.hdr)?$");
    /// the WebClient keeps them inside its own folder, which an update replaces: moved into the new one
    /// (only those: its own files, under plain names, differ from version to version)
    static void KeepDownloads(string from, string to) {
        try {
            if (!Directory.Exists(from)) return;
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Where(IsShared).ToList()) {
                try {
                    var t = Path.Combine(to, Path.GetRelativePath(from, f));
                    if (File.Exists(t)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Move(f, t);
                } catch { }
            }
        } catch { }
    }
    static List<FileInfo> SharedFiles() {
        try { var d = ContentDir(AppDir); return Directory.Exists(d) ? new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => IsShared(f.Name)).ToList() : new(); } catch { return new(); }
    }
    public static long SharedSize() { long n = 0; foreach (var f in SharedFiles()) try { n += f.Length; } catch { } return n; }
    public static void ClearShared() {
        if (Running().Count > 0) throw new Exception("Close the WebClients first");
        foreach (var f in SharedFiles()) try { f.Delete(); } catch { }
    }
    /// over 10 GB: the oldest go until it's at 8 (they're just downloaded again if a game needs them)
    static void TrimShared() {
        var all = SharedFiles(); long size = all.Sum(f => f.Length);
        if (size <= SharedMax) return;
        foreach (var f in all.OrderBy(f => f.LastWriteTimeUtc)) {
            if (size <= SharedMax * 8 / 10) break;
            try { long n = f.Length; f.Delete(); size -= n; } catch { }
        }
    }

    /* ---------- running instances ---------- */
    public sealed class Run {
        public uint Pid; public long UserId; public string Name = ""; public long Place; public string Job = "";
        public string StatusPath = "", LogPath = ""; public long Started; public bool Headless; public bool Stopping;
        /// started with Full headless: nothing is ever drawn, so there is no picture to show
        public bool Full;
        /// headless, but its window is being shown (View)
        public volatile bool Viewed;
        public string State = "starting"; public double Fps; public int FpsCap; public double FrameWorst; public double MemGb;
        public int ExitCode = int.MinValue; public string ExitReason = ""; public DateTime Ended;
        internal Process? Proc; internal SavedAccount? Account; internal int Rejoins;
        /// Game-tap sidecar: rhyoblox writes `<StatusPath>.game.json` at 10 Hz
        /// when a tap library is loaded. The inspector / logs panel reads it.
        public string GameTapPath => StatusPath == "" ? "" : StatusPath + ".game.json";
        /// Latest parsed tap snapshot, null when the sidecar does not exist yet.
        public TapSnapshot? Tap;
        /// Monotonic write time of the sidecar last read, for change detection.
        internal DateTime TapReadAt;
    }

    /// Parsed game-tap sidecar. See rhyoblox/docs/GAME-TAP.md for the schema.
    public sealed class TapSnapshot {
        public double Ts;
        public bool   Loaded;     // tap.loaded
        public string Source = ""; // tap.source
        public string Error = "";  // tap.error
        public string SelfName = "";
        public long   SelfUserId = -1;
        public double SelfHealth = -1;
        public double[]? SelfCFrame;   // 16 doubles, row-major, or null
        public bool   SelfStale;
        public List<TapPlayer> Players = new();
        public List<TapUi>     Uis = new();
    }
    public sealed class TapPlayer {
        public string Name = ""; public long UserId; public string Team = "";
        public double[]? CFrame; public double Health = -1; public double Distance = -1;
    }
    public sealed class TapUi {
        public string Name = ""; public string Class = ""; public bool Visible;
        public int AbsX, AbsY, AbsW, AbsH; public string Text = "";
    }

    /// Fires when any run's Tap property changes. UI subscribes and redraws.
    public static event Action? TapChanged;
    static readonly object mu = new();
    static readonly Dictionary<uint, Run> runs = new();
    static readonly List<Run> ended = new(); // the latest ones that closed, newest first (the tab shows why)

    public static bool Is(uint pid) { lock (mu) return runs.ContainsKey(pid); }
    public static Run? Of(uint pid) { lock (mu) return runs.GetValueOrDefault(pid); }
    public static long UserOf(uint pid) { lock (mu) return runs.TryGetValue(pid, out var r) ? r.UserId : 0; }
    public static long PlaceOf(uint pid) { lock (mu) return runs.TryGetValue(pid, out var r) && r.State != "left" ? r.Place : 0; }
    public static List<Run> Running() { lock (mu) return runs.Values.OrderBy(r => r.Started).ToList(); }
    public static List<Run> Ended() { lock (mu) return ended.ToList(); }
    public static void ClearEnded() { lock (mu) ended.Clear(); Fire(); }

    /// Starts the WebClient signed in as this account, in this game (and server, when job is set).
    /// The login goes to the client through its environment, never on its command line.
    public static uint Start(SavedAccount acc, string cookie, long place, string job, bool window = false) { // window: with its window, whatever the headless switches say
        if (!Supported) throw new AccountException("E501", "The WebClient runs on Windows");
        if (!Installed) throw new AccountException("E404", "Install the WebClient first (WebClient tab)");
        if (Busy) throw new AccountException("E409", "The WebClient is updating: try again in a minute");
        if (place <= 0) throw new AccountException("E400", "Pick a game: the WebClient joins a game directly");
        if (job != "" && !Regex.IsMatch(job, "^[0-9a-fA-F-]{36}$")) throw new AccountException("E400", "That server ID isn't valid");
        var s = Get();
        if (window) s.Headless = s.FullHeadless = false;
        if (s.FullHeadless) s.Headless = true; // (the client does the same: full implies headless)
        Directory.CreateDirectory(RunsDir);
        Prune();
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + acc.UserId;
        var log = Path.Combine(RunsDir, stamp + ".log"); var status = Path.Combine(RunsDir, stamp + ".json");
        var profile = Path.Combine(Dir, "profiles", acc.UserId.ToString(), "opfs");
        Directory.CreateDirectory(profile);
        string who = acc.Display != "" ? acc.Display : acc.Name;
        var psi = new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = AppDir, CreateNoWindow = true };
        void A(params string[] a) { foreach (var x in a) psi.ArgumentList.Add(x); }
        A("--place-id", place.ToString());
        if (job != "") A("--job-id", job);
        A("--title", "WebClient · " + (who != "" ? who : acc.UserId.ToString()));
        A("--status-file", status);
        if (!s.Headless) A("--window-size", $"{s.Width}x{s.Height}");
        // full headless on its own runs at 60 frames a second with nothing to show for it: most of its CPU
        int cap = s.FpsCap > 0 ? s.FpsCap : s.FullHeadless ? FullHeadlessFps : 0;
        if (cap > 0) A("--fps-cap", cap.ToString());
        if (s.BgFps > 0 && !s.Headless) A("--background-fps", s.BgFps.ToString());
        if (s.Headless) A("--headless");
        if (s.FullHeadless) A("--full-headless");
        if (s.Mute) A("--mute");
        if (s.ExitOnLeave) A("--exit-on-leave");
        psi.Environment["ROBLOX_ROBLOSECURITY"] = cookie;
        psi.Environment["WEBLOX_LOG_FILE"] = log;
        psi.Environment["WC_OPFS"] = profile;
        psi.Environment["WEBLOX_INPUT_PIPE"] = "1";
        // who this is, for the game-tap sidecar's self (the inspector shows it)
        if (acc.Name != "") psi.Environment["WEBLOX_TAP_SELF_NAME"] = acc.Name;
        if (acc.UserId > 0) psi.Environment["WEBLOX_TAP_SELF_USERID"] = acc.UserId.ToString();
        bool cover = !s.Headless && OperatingSystem.IsWindows() && Launch.Cached().Cover;
        if (cover) psi.Environment["WEBLOX_COVER"] = "1"; // Rhyolite's loading screen inside its window (WebClientCover) // background input (Input / InputLink): keys and clicks without focusing it
        // memory saver (rhyoblox: engine texture / quality settings, fewer job threads); headless defaults to max
        psi.Environment["WEBLOX_LOW_MEMORY"] = (s.Headless && s.MemorySaver == 1 ? 2 : s.MemorySaver).ToString();
        var p = Process.Start(psi) ?? throw new AccountException("E500", "Windows didn't start the WebClient");
        var run = new Run {
            Pid = (uint)p.Id, UserId = acc.UserId, Name = who, Place = place, Job = job, StatusPath = status, LogPath = log,
            Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Headless = s.Headless, Full = s.FullHeadless, FpsCap = cap, Proc = p, Account = acc,
        };
        lock (mu) runs[run.Pid] = run;
        Accounts.SetUser(run.Pid, acc.UserId);
        if (cover) Covered?.Invoke(run.Pid, place); // the UI draws the loading screen into its window
        p.Exited += (_, _) => Exited(run);
        p.EnableRaisingEvents = true; // (raises Exited straight away if it already ended)
        _ = Task.Run(() => ApplyHelpers(run, s));
        EnsureWatch();
        Fire();
        return run.Pid;
    }

    /// The CPU / RAM helpers, once Windows lists the process (they are this launch's own: an account's saved
    /// Roblox limits aren't changed by them)
    static async Task ApplyHelpers(Run run, Settings s) {
        for (int i = 0; i < 20 && !Procs.IsRoblox(run.Pid); i++) await Task.Delay(250);
        if (!Procs.IsRoblox(run.Pid)) return;
        try {
            if (s.CpuCap > 0 || s.Priority != "")
                Manager.Limit(new LimitRequest { Pid = run.Pid, Cpu = s.CpuCap, Mode = "smooth", Priority = s.Priority }, remember: false);
            if (s.TrimEvery > 0 || s.EcoMode) Manager.SetAutoClear(run.Pid, s.TrimEvery, 0, s.EcoMode, remember: false);
        } catch { }
    }

    /* ---------- viewing a headless one ---------- */
    public const int FullHeadlessFps = 20;
    // Headless only hides the client's window: it still draws into it, so showing the window shows the game
    static List<IntPtr> WindowsOf(uint pid) => Win32.All(h => Win32.Pid(h) == pid && Win32.ClassOf(h) == "SDL_app" && Win32.TextOf(h).EndsWith("rhyoblox", StringComparison.Ordinal));
    /// started headless, and its window isn't being shown
    public static bool IsHidden(uint pid) { lock (mu) return runs.TryGetValue(pid, out var r) && r.Headless && !r.Viewed; }
    /// shows a headless WebClient's window, or hides it again. False if this pid wasn't started headless
    public static bool Show(uint pid, bool show) {
        if (Of(pid) is not { Headless: true } r) return false;
        if (r.Full && show) throw new Exception("Full headless draws nothing, so there's no picture to show. Restart it with a window to see it");
        if (!OperatingSystem.IsWindows()) return true;
        if (show) {
            var w = WindowsOf(pid);
            if (w.Count == 0) throw new Exception("its window isn't ready yet: try again in a few seconds");
            r.Viewed = true;
            Win32.RevealAllOf(pid); Win32.Show(w);
        } else {
            r.Viewed = false;
            // (a docked one is let go of by Instances a moment later, which shows it again: hidden once more after that)
            _ = Task.Run(async () => { foreach (var ms in new[] { 0, 250, 500, 1000 }) { await Task.Delay(ms); HideAgain(r); } });
        }
        return true;
    }
    static void HideAgain(Run r) {
        if (!r.Headless || r.Viewed || !OperatingSystem.IsWindows()) return;
        Win32.ForgetWindows();
        if (Win32.VisibleOf(r.Pid).Count > 0) Win32.HideAllOf(r.Pid);
    }
    /// closes it and starts the same account in the same game (and server, if it was given one) with a window
    public static void Reopen(uint pid) {
        var r = Of(pid) ?? throw new Exception("that WebClient isn't running");
        var acc = r.Account ?? throw new Exception("its account isn't saved in Rhyolite");
        var cookie = AccountStore.Cookie(acc) ?? throw new Exception("sign in to this account again first");
        Stop(pid);
        for (int i = 0; i < 40 && Is(pid); i++) Thread.Sleep(250);
        if (Is(pid)) throw new Exception("it didn't close");
        Start(acc, cookie, r.Place, r.Job, window: true);
    }

    public static void MarkStopping(uint pid) { lock (mu) if (runs.TryGetValue(pid, out var r)) r.Stopping = true; }
    public static void Stop(uint pid) {
        Run? r; lock (mu) r = runs.GetValueOrDefault(pid);
        if (r == null) return;
        r.Stopping = true;
        try { r.Proc?.Kill(true); } catch { }
    }
    public static void StopAll() { foreach (var r in Running()) Stop(r.Pid); }

    static void Exited(Run run) {
        int code = int.MinValue;
        try { code = run.Proc!.ExitCode; } catch { }
        ReadStatus(run);
        run.ExitCode = code; run.Ended = DateTime.Now;
        var said = run.ExitReason;
        var disc = run.Stopping ? null : LastDisconnect(run.LogPath);
        var why = Explain(code, said, run.Stopping);
        if (disc != null) why += " · " + disc;
        run.ExitReason = why;
        lock (mu) { runs.Remove(run.Pid); ended.Insert(0, run); if (ended.Count > 20) ended.RemoveAt(ended.Count - 1); }
        try { run.Proc?.Dispose(); } catch { }
        Fire();
        // Auto rejoin: only when it ended on its own while in a game (not closed by you, not a failed join)
        // (leaving on purpose or closing its window isn't a reason; being disconnected or crashing is)
        bool meant = disc == null && (said == "left the game" || said == "window closed");
        if (!run.Stopping && !meant && Get().AutoRejoin && run.Account is { } acc && run.Rejoins < 5 && code != 2 && code != 3 && run.State != "join-failed") {
            _ = Task.Run(async () => {
                await Task.Delay(5000);
                try {
                    var cookie = AccountStore.Cookie(acc); if (cookie == null) return;
                    var pid = Start(acc, cookie, run.Place, "");
                    lock (mu) if (runs.TryGetValue(pid, out var nr)) nr.Rejoins = run.Rejoins + 1;
                } catch { }
            });
        }
    }

    /// what an exit code means (rhyoblox's own codes, then Windows' crash codes)
    public static string Explain(int code, string reason = "", bool stopped = false) {
        if (stopped) return "Closed from Rhyolite";
        uint u = unchecked((uint)code);
        string? known = u switch {
            0 => reason != "" ? reason : "Closed",
            2 => "Bad launch option (update the WebClient)",
            3 => "Couldn't start: see its log",
            7 => "The GPU stopped responding (driver reset or out of video memory)",
            0xC0000005 => "Crashed: access violation",
            0xC00000FD => "Crashed: stack overflow",
            0xC0000374 => "Crashed: heap corruption",
            0xC0000409 => "Crashed: fail-fast (often a fatal engine error)",
            0xC0000017 or 0xC000012D => "Windows ran out of memory (RAM + page file)",
            0xC0000135 => "A DLL is missing: reinstall the WebClient",
            0xC000001D => "Crashed: illegal instruction (CPU too old?)",
            0x40010004 => "Ended (closed or killed)",
            0xC000013A => "Ended (Ctrl+C)",
            _ => null,
        };
        if (known != null) return reason != "" && code != 0 ? known + " · " + reason : known;
        return code == int.MinValue ? (reason != "" ? reason : "Ended") : $"Ended with code 0x{u:X8}" + (reason != "" ? " · " + reason : "");
    }

    /// "Client has been disconnected with reason: ..." from the end of its log
    static string? LastDisconnect(string path) {
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long from = Math.Max(0, f.Length - 64 * 1024); f.Seek(from, SeekOrigin.Begin);
            var text = new StreamReader(f).ReadToEnd();
            var m = Regex.Matches(text, @"disconnected with reason:\s*([^\r\n""]{1,160})");
            return m.Count > 0 ? "Disconnected: " + m[^1].Groups[1].Value.Trim() : null;
        } catch { return null; }
    }

    static void ReadStatus(Run r) {
        try {
            using var f = new FileStream(r.StatusPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var o = J.Parse(new StreamReader(f).ReadToEnd()); if (o == null) return;
            r.State = o.Str("state", r.State); r.Fps = o.Num("fps"); r.FrameWorst = o.Num("frame_worst_ms"); r.MemGb = o.Num("mem_ws_gb");
            r.FpsCap = (int)o.Long("fps_cap", r.FpsCap);
            var why = o.Str("exit_reason"); if (why != "") r.ExitReason = why;
        } catch { }
    }

    /// Reads the game-tap sidecar if it has been updated since last read.
    /// Returns true when Tap changed (caller fires TapChanged).
    static bool ReadGameTap(Run r) {
        if (r.GameTapPath == "") return false;
        try {
            var fi = new FileInfo(r.GameTapPath);
            if (!fi.Exists) return false;
            if (fi.LastWriteTimeUtc <= r.TapReadAt) return false;
            r.TapReadAt = fi.LastWriteTimeUtc;
            using var f = new FileStream(r.GameTapPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var o = J.Parse(new StreamReader(f).ReadToEnd()); if (o == null) return false;
            var snap = new TapSnapshot { Ts = o.Num("ts") };
            var tap = o.Obj("tap");
            snap.Loaded = tap.Bool("loaded");
            snap.Source = tap.Str("source");
            snap.Error  = tap.Str("error");
            var self = o.Obj("self");
            snap.SelfName   = self.Str("name");
            snap.SelfUserId = self.Long("user_id", -1);
            snap.SelfHealth = self.Num("health", -1);
            snap.SelfStale  = self.Bool("stale");
            var scf = self["cframe"] as System.Text.Json.Nodes.JsonArray;
            if (scf != null && scf.Count == 16) {
                snap.SelfCFrame = new double[16];
                for (int i = 0; i < 16; i++) snap.SelfCFrame[i] = ReadDouble(scf[i]);
            }
            foreach (var pn in o.Arr("players")) {
                if (pn is not System.Text.Json.Nodes.JsonObject po) continue;
                var tp = new TapPlayer {
                    Name = po.Str("name"), UserId = po.Long("user_id"), Team = po.Str("team"),
                    Health = po.Num("health", -1), Distance = po.Num("distance", -1),
                };
                if (po["cframe"] is System.Text.Json.Nodes.JsonArray pcf && pcf.Count == 16) {
                    tp.CFrame = new double[16];
                    for (int j = 0; j < 16; j++) tp.CFrame[j] = ReadDouble(pcf[j]);
                }
                snap.Players.Add(tp);
            }
            foreach (var un in o.Arr("uis")) {
                if (un is not System.Text.Json.Nodes.JsonObject uo) continue;
                snap.Uis.Add(new TapUi {
                    Name = uo.Str("name"), Class = uo.Str("class"), Visible = uo.Bool("visible"),
                    AbsX = (int)uo.Long("abs_x"), AbsY = (int)uo.Long("abs_y"),
                    AbsW = (int)uo.Long("abs_w"), AbsH = (int)uo.Long("abs_h"),
                    Text = uo.Str("text"),
                });
            }
            r.Tap = snap;
            return true;
        } catch { return false; }
    }
    static double ReadDouble(System.Text.Json.Nodes.JsonNode? n) {
        if (n is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<double>(out var d)) return d;
        return 0;
    }

    /// Dedicated 500 ms poller for the game-tap sidecar, started lazily when a
    /// subscriber first asks. Runs only while at least one Run exists.
    static int tapWatching;
    public static void EnsureTapWatch() {
        if (Interlocked.Exchange(ref tapWatching, 1) != 0) return;
        new Thread(() => {
            while (true) {
                Thread.Sleep(500);
                List<Run> l; lock (mu) l = runs.Values.ToList();
                bool any = false;
                foreach (var r in l) any |= ReadGameTap(r);
                if (any) TapChanged?.Invoke();
            }
        }) { IsBackground = true, Name = "webclient game-tap" }.Start();
    }

    /// keeps each run's status fresh (every 2 s, as the client writes it)
    static int watching;
    static void EnsureWatch() {
        if (Interlocked.Exchange(ref watching, 1) != 0) return;
        new Thread(() => {
            while (true) {
                Thread.Sleep(2000);
                List<Run> l; lock (mu) l = runs.Values.ToList();
                bool any = false;
                foreach (var r in l) {
                    // one found again after Rhyolite restarted has no Process to say it ended
                    if (r.Proc == null && !Alive(r.Pid, r.Started)) { Exited(r); continue; }
                    HideAgain(r);
                    var before = (r.State, (int)r.Fps); ReadStatus(r); any |= before != (r.State, (int)r.Fps);
                }
                if (any) Fire();
            }
        }) { IsBackground = true, Name = "webclient status" }.Start();
    }
    /// (the status file says headless, not which kind: the client's log does, near its top)
    static bool SaysFull(string log) {
        try {
            using var f = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            for (int i = 0; i < 200 && f.ReadLine() is { } l; i++) if (l.Contains("[host] full-headless")) return true;
        } catch { }
        return false;
    }
    static bool Alive(uint pid, long started) {
        try { using var p = Process.GetProcessById((int)pid); return !p.HasExited && p.ProcessName.Equals("rhyoblox", StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }

    /// After Rhyolite restarts: the WebClients still running are found again from their status files
    /// (the file name ends with the account's id; the file holds the pid), so they keep their account and game.
    public static void Init() {
        if (!Supported) return;
        // Update automatically: a new build goes in when one is out and none is running (checked now, then every 6 h)
        new Thread(() => {
            Thread.Sleep(20_000);
            while (true) {
                try { if (Running().Count == 0) TrimShared(); } catch { }
                try {
                    if (Installed && Get().AutoUpdate && !Busy && Running().Count == 0) {
                        var b = LatestBuild().GetAwaiter().GetResult();
                        if (b != InstalledBuild && Running().Count == 0) Install((_, _) => { }, CancellationToken.None).GetAwaiter().GetResult();
                    }
                } catch { }
                Thread.Sleep(TimeSpan.FromHours(6));
            }
        }) { IsBackground = true, Name = "webclient update" }.Start();
        if (!Directory.Exists(RunsDir)) return;
        try {
            var procs = Process.GetProcessesByName("rhyoblox");
            var pids = procs.Select(p => (uint)p.Id).ToHashSet();
            foreach (var p in procs) p.Dispose();
            if (pids.Count == 0) return;
            foreach (var f in new DirectoryInfo(RunsDir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(60)) {
                try {
                    var o = J.Parse(File.ReadAllText(f.FullName)); if (o == null) continue;
                    uint pid = (uint)o.Long("pid"); if (!pids.Remove(pid)) continue;
                    var stem = Path.GetFileNameWithoutExtension(f.Name);
                    long user = long.TryParse(stem[(stem.LastIndexOf('-') + 1)..], out var u) ? u : 0;
                    var acc = AccountStore.All().FirstOrDefault(a => a.UserId == user);
                    var run = new Run {
                        Pid = pid, UserId = user, Name = acc == null ? "" : acc.Display != "" ? acc.Display : acc.Name, Place = o.Long("place"), Job = o.Str("job"),
                        StatusPath = f.FullName, LogPath = Path.ChangeExtension(f.FullName, ".log"), Headless = o.Bool("headless"),
                        Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - o.Long("uptime_s") * 1000, Account = acc,
                    };
                    ReadStatus(run);
                    run.Full = run.Headless && SaysFull(run.LogPath);
                    run.Viewed = run.Headless && Win32.VisibleOf(pid).Count > 0; // (was being shown when Rhyolite closed)
                    lock (mu) runs[pid] = run;
                    if (user != 0) Accounts.SetUser(pid, user);
                } catch { }
            }
            if (Running().Count > 0) { EnsureWatch(); Fire(); }
        } catch { }
    }

    /// the newest 30 runs' logs and status files are kept
    static void Prune() {
        try {
            var files = new DirectoryInfo(RunsDir).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(30).ToList();
            foreach (var f in files) { try { f.Delete(); File.Delete(Path.ChangeExtension(f.FullName, ".json")); } catch { } }
        } catch { }
    }

    /* ---------- background input: lines to the client's input pipe (rhyoblox 2026-12-09+) ---------- */
    static readonly Dictionary<uint, System.IO.Pipes.NamedPipeClientStream> pipes = new();
    static readonly object pipeMu = new();
    /// Sends input lines ("key down 44", "mouse move 0.5 0.5", "mouse down 1 0.5 0.5", "wheel 1") to a WebClient,
    /// whether or not it's in front. False if it has no input pipe (an older WebClient build).
    public static bool Input(uint pid, params string[] lines) {
        lock (pipeMu) {
            for (int attempt = 0; attempt < 2; attempt++) {
                try {
                    if (!pipes.TryGetValue(pid, out var p) || !p.IsConnected) {
                        p?.Dispose();
                        p = new System.IO.Pipes.NamedPipeClientStream(".", "rhyoblox-input-" + pid, System.IO.Pipes.PipeDirection.Out);
                        p.Connect(300);
                        pipes[pid] = p;
                    }
                    var bytes = System.Text.Encoding.ASCII.GetBytes(string.Join("\n", lines) + "\n");
                    p.Write(bytes, 0, bytes.Length); p.Flush();
                    return true;
                } catch {
                    if (pipes.Remove(pid, out var bad)) try { bad.Dispose(); } catch { }
                }
            }
            return false;
        }
    }
    /// A press of one key (SDL scancode), down then up
    public static bool Press(uint pid, int scancode, int holdMs = 80) {
        if (!Input(pid, $"key down {scancode}")) return false;
        Thread.Sleep(holdMs);
        return Input(pid, $"key up {scancode}");
    }
    /// Windows virtual key -> SDL scancode (USB HID usage), 0 when not mapped
    public static int Scancode(uint vk) {
        if (vk >= 0x41 && vk <= 0x5A) return 4 + (int)(vk - 0x41);
        if (vk >= 0x31 && vk <= 0x39) return 30 + (int)(vk - 0x31);
        if (vk == 0x30) return 39;
        if (vk >= 0x70 && vk <= 0x7B) return 58 + (int)(vk - 0x70);
        if (vk >= 0x61 && vk <= 0x69) return 89 + (int)(vk - 0x61);
        return vk switch {
            0x60 => 98, 0x0D => 40, 0x1B => 41, 0x08 => 42, 0x09 => 43, 0x20 => 44, 0xBD => 45, 0xBB => 46, 0xDB => 47, 0xDD => 48,
            0xDC => 49, 0xBA => 51, 0xDE => 52, 0xC0 => 53, 0xBC => 54, 0xBE => 55, 0xBF => 56, 0x14 => 57,
            0x2D => 73, 0x24 => 74, 0x21 => 75, 0x2E => 76, 0x23 => 77, 0x22 => 78, 0x27 => 79, 0x25 => 80, 0x28 => 81, 0x26 => 82,
            0x11 or 0xA2 => 224, 0x10 or 0xA0 => 225, 0x12 or 0xA4 => 226, 0xA3 => 228, 0xA1 => 229, 0xA5 => 230,
            _ => 0,
        };
    }

    /// a server ID in a link or text (gameInstanceId=..., or a bare GUID)
    public static string ParseJob(string s) { var m = Regex.Match(s ?? "", "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"); return m.Success ? m.Value.ToLowerInvariant() : ""; }
}
