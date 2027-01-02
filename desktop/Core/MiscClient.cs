using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// MiscClient: the custom rove fork (PollutedHub/customroveforrhyolite). Semi-headless Roblox
/// client that Rhyolite drives like any other add-on. The Misc tab is its window.
///
/// Folder (&lt;addons&gt;/misc):
///   app/              the unpacked build (rove.exe + sibling files)
///   build-id.txt      the installed build
///   data/             per-session credential files and state
public static class MiscClient {
    const string Repo = "PollutedHub/customroveforrhyolite";
    const string Tag = "rove-latest";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader" } } };

    public static string Rid => OperatingSystem.IsWindows() ? "win-x64"
        : OperatingSystem.IsMacOS() ? (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64")
        : OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.X64 ? "linux-x64" : "";
    public static bool Supported => Rid != "";
    static string ZipUrl => $"https://github.com/{Repo}/releases/download/{Tag}/rove-{Rid}.zip";
    static string IdUrl => $"https://github.com/{Repo}/releases/download/{Tag}/build-id.txt";

    public static string Dir => Path.Combine(Addons.Root, "misc");
    public static string AppDir => Path.Combine(Dir, "app");
    public static string DataDir { get { var d = Path.Combine(Dir, "data"); Directory.CreateDirectory(d); return d; } }
    static string IdFile => Path.Combine(Dir, "build-id.txt");

    /// user override for the rove binary: Prefs "miscClientPath". Empty → installed app under AppDir.
    public static string BinaryOverride {
        get => Rhyolite.UI.Prefs.Get("miscClientPath");
        set { Rhyolite.UI.Prefs.Set("miscClientPath", value); }
    }

    public static string? ResolveBinary() {
        var ov = BinaryOverride;
        if (!string.IsNullOrWhiteSpace(ov) && File.Exists(ov)) return ov;
        if (!Directory.Exists(AppDir)) return null;
        string[] names = OperatingSystem.IsWindows() ? ["rove.exe", "Rove.exe"]
            : OperatingSystem.IsMacOS() ? ["rove", "Rove.app/Contents/MacOS/Rove"]
            : ["rove"];
        foreach (var n in names) {
            var p = Path.Combine(AppDir, n);
            if (File.Exists(p)) return p;
        }
        // deep search, one level down (release zips often have a subfolder)
        foreach (var sub in Directory.EnumerateDirectories(AppDir)) {
            foreach (var n in names) {
                var p = Path.Combine(sub, n);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    public static bool Installed => ResolveBinary() != null;
    public static string InstalledBuild { get { try { return File.ReadAllText(IdFile).Trim(); } catch { return ""; } } }
    public static string Short(string build) => build.Length > 7 ? build[..7] : build;

    public static event Action? Changed;
    static void Fire() { try { Changed?.Invoke(); } catch { } }

    /* ---------- install / update ---------- */

    public static async Task<string> LatestBuild(CancellationToken ct = default) {
        var s = (await http.GetStringAsync(IdUrl, ct)).Trim();
        return Regex.IsMatch(s, "^[0-9A-Za-z._-]{4,64}$") ? s : throw new Exception("The MiscClient release didn't say which build it is");
    }

    static int installing;
    public static bool Busy => Volatile.Read(ref installing) != 0;

    /// Downloads and unpacks the latest build. The old one stays until the new one is in place.
    public static async Task Install(Action<double, string> progress, CancellationToken ct) {
        if (!Supported) throw new Exception("MiscClient has no build for this system yet");
        if (Interlocked.Exchange(ref installing, 1) != 0) throw new Exception("Already installing");
        Fire();
        try {
            if (Running().Count > 0) throw new Exception("Stop your MiscClient sessions first (they run from this install)");
            Directory.CreateDirectory(Dir);
            progress(0, "Checking the latest build...");
            string build = "";
            try { build = await LatestBuild(ct); } catch (Exception e) when (e is not OperationCanceledException) { }
            var zip = Path.Combine(Dir, "download.zip"); var part = zip + ".part";
            using (var res = await http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct)) {
                if (res.StatusCode == System.Net.HttpStatusCode.NotFound)
                    throw new Exception($"MiscClient isn't published yet for {Rid}. Cut a '{Tag}' release with rove-{Rid}.zip first.");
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
            // locate rove binary inside the extracted tree
            string[] roveNames = OperatingSystem.IsWindows() ? ["rove.exe", "Rove.exe"] : ["rove"];
            string? inner = null;
            foreach (var n in roveNames) {
                inner = Directory.GetFiles(fresh, n, SearchOption.AllDirectories).FirstOrDefault();
                if (inner != null) break;
            }
            if (inner == null) throw new Exception("The download has no rove binary in it");
            Prepare(inner);
            var root = Path.GetDirectoryName(inner)!;
            progress(.95, "Putting it in place...");
            TryDelete(prev);
            if (Directory.Exists(AppDir)) Directory.Move(AppDir, prev);
            try { Directory.Move(root, AppDir); }
            catch { if (Directory.Exists(prev) && !Directory.Exists(AppDir)) Directory.Move(prev, AppDir); throw; }
            TryDelete(prev); TryDelete(fresh);
            try { File.Delete(zip); } catch { }
            if (build != "") File.WriteAllText(IdFile, build);
            progress(1, "Installed");
        } finally {
            Volatile.Write(ref installing, 0);
            Fire();
        }
    }

    public static void Uninstall() {
        if (Running().Count > 0) throw new Exception("Stop your MiscClient sessions first");
        TryDelete(AppDir);
        try { File.Delete(IdFile); } catch { }
        Fire();
    }

    static void Prepare(string exe) {
        if (OperatingSystem.IsWindows()) return;
        try {
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        } catch { }
    }

    /// rove's secrets folder — rove treats it as strictly private (owner-only). Writing our
    /// per-session credential file here piggy-backs on that ACL.
    static string RoveSecretsDir() {
        if (OperatingSystem.IsWindows()) {
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            return Path.Combine(local, "rove", "secrets");
        }
        if (OperatingSystem.IsMacOS()) {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "rove", "secrets");
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return Path.Combine(
            string.IsNullOrEmpty(xdg) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share") : xdg,
            "rove", "secrets");
    }

    /// Windows: set the file ACL so only the current user (and SYSTEM) can read it.
    /// rove refuses credential files that aren't private to the current Windows account.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void LockdownFileToCurrentUser(string path) {
        try {
            var psi = new ProcessStartInfo("icacls", $"\"{path}\" /inheritance:r /grant:r \"%USERNAME%:R\" \"SYSTEM:R\"") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
        } catch { }
    }

    static void TryDelete(string path) {
        try {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, true);
        } catch { }
    }

    /* ---------- sessions ---------- */

    public class Session {
        public int Id;
        public string Title = "";
        public string Account = "";
        public string PlaceId = "";
        public string JobId = "";
        public string LiveJobId = ""; // JobId reported by the bridge once actually in a server
        public Process? Proc;
        public string CredentialFile = "";
        public string ScriptFile = "";
        public string LogFile = "";
        public bool HasBridge;
        public double Fps;
        public long RamBytes;
        public double CpuPercent;
        public DateTime StatsAt;
        public DateTime Started;
        public string State = "starting"; // starting | running | ended
        public string EndReason = "";
        public readonly List<string> Log = new();
        public bool Running => State == "running" || State == "starting";
    }

    static int nextId = 1;
    static readonly List<Session> sessions = new();
    static readonly object gate = new();

    static MiscClient() {
        MiscBridge.LinePosted += (sid, line) => {
            var s = Get(sid);
            if (s != null) AddLine(s, line);
        };
    }

    public static event Action<Session>? SessionChanged;
    public static event Action<Session, string>? LineAdded;

    public static List<Session> All() { lock (gate) return sessions.ToList(); }
    public static List<Session> Running() { lock (gate) return sessions.Where(s => s.Running).ToList(); }
    public static Session? Get(int id) { lock (gate) return sessions.FirstOrDefault(s => s.Id == id); }

    public static Session Start(long accountId, string accountName, string placeId, string jobId, bool withEditor, bool withSpy, int sessionSeconds = 3600, string? scriptPath = null, int joinSessionId = 0) {
        // When joinSessionId is a live bridge session, copy its LiveJobId so the new
        // account lands in the same server as that one.
        if (joinSessionId > 0) {
            var peer = Get(joinSessionId);
            if (peer != null && !string.IsNullOrEmpty(peer.LiveJobId)) jobId = peer.LiveJobId;
        }
        var bin = ResolveBinary() ?? throw new InvalidOperationException("MiscClient isn't installed. Press Install, or set the binary path in the Misc tab.");
        placeId = (placeId ?? "").Trim();
        jobId = (jobId ?? "").Trim();
        if (placeId.Length == 0) throw new InvalidOperationException("Set a Place ID before launching.");
        if (!Regex.IsMatch(placeId, "^[0-9]+$")) throw new InvalidOperationException("Place ID must be all digits.");
        if (jobId.Length > 0 && !Regex.IsMatch(jobId, "^[0-9a-fA-F-]{8,64}$")) throw new InvalidOperationException("Job ID looks invalid (expected a UUID).");

        var title = (accountName.Length > 0 ? "@" + accountName : "MiscClient") + " · " + placeId;
        var s = new Session {
            Id = Interlocked.Increment(ref nextId),
            Title = title,
            Account = accountName,
            PlaceId = placeId,
            JobId = jobId,
            Started = DateTime.UtcNow,
        };

        // credential file: raw .ROBLOSECURITY, placed in rove's own secrets folder so it
        // inherits rove's strict "only your Windows account can open this folder" ACL.
        //   Windows: %LOCALAPPDATA%\rove\secrets\rhyolite-session-<id>.cred
        //   macOS:   ~/Library/Application Support/rove/secrets/...
        //   Linux:   ~/.local/share/rove/secrets/...
        string? cookie = null;
        if (accountId > 0) {
            var acc = AccountStore.All().FirstOrDefault(x => x.UserId == accountId);
            if (acc != null) cookie = AccountStore.Cookie(acc);
        }
        if (accountId > 0 && string.IsNullOrWhiteSpace(cookie))
            throw new InvalidOperationException("No stored cookie for that account. Sign in again in the Accounts tab.");
        if (cookie != null) {
            var roveSecrets = RoveSecretsDir();
            Directory.CreateDirectory(roveSecrets);
            var credPath = Path.Combine(roveSecrets, $"rhyolite-session-{s.Id}.cred");
            File.WriteAllText(credPath, cookie);
            try {
                if (OperatingSystem.IsWindows()) LockdownFileToCurrentUser(credPath);
                else File.SetUnixFileMode(credPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            } catch { }
            s.CredentialFile = credPath;
        }

        var args = new List<string> {
            "join",
            "--place-id", placeId,
            "--session-seconds", sessionSeconds.ToString(),
            "--physics",
        };
        if (jobId.Length > 0) { args.Add("--job-id"); args.Add(jobId); }
        if (s.CredentialFile.Length > 0) { args.Add("--credential-file"); args.Add(s.CredentialFile); }
        // Prefs: miscLightweight (default on) and miscAfk (default off).
        // Lightweight cuts asset-property memory/CPU; AFK further narrows streaming.
        if (Rhyolite.UI.Prefs.Data.Bool("miscLightweight", true)) args.Add("--lightweight");
        if (Rhyolite.UI.Prefs.Data.Bool("miscAfk", false)) args.Add("--afk");

        // If an explicit script path is given, pass it straight through (Launch tab).
        // If it's the literal marker "__bridge__", stage MiscBridge.luau instead with the
        // session id baked in — keeps the VM alive for live script submission from the Editor.
        if (scriptPath == "__bridge__") {
            try {
                var bridgePath = Path.Combine(DataDir, $"session-{s.Id}-bridge.luau");
                string miscBody, remoteBody;
                using (var rs = typeof(MiscClient).Assembly.GetManifestResourceStream("MiscBridge.luau"))
                using (var sr = new StreamReader(rs!)) miscBody = sr.ReadToEnd();
                using (var rs = typeof(MiscClient).Assembly.GetManifestResourceStream("RemoteBridge.lua"))
                using (var sr = new StreamReader(rs!)) remoteBody = sr.ReadToEnd();
                var url = $"ws://127.0.0.1:{Paths.Port}/misc?session={s.Id}";
                // Combined chunk:
                //  1. prelude sets the bridge URL
                //  2. MiscBridge.luau runs (Editor tab submissions, stats, clears)
                //  3. RemoteBridge.lua runs (the standard rhyolite executor bridge —
                //     gives us OffLoad UI mirroring for Obsidian / Linoria / Rayfield etc.)
                //     wrapped in pcall so one side's failure doesn't kill the other.
                var combined = new StringBuilder();
                combined.AppendLine($"getgenv().MiscClientBridgeURL = \"{url}\"");
                combined.AppendLine(miscBody);
                combined.AppendLine("-- === Rhyolite RemoteBridge (OffLoad UI mirroring) ===");
                combined.AppendLine("task.spawn(function()");
                combined.AppendLine("    local ok, err = pcall(function()");
                combined.AppendLine(remoteBody);
                combined.AppendLine("    end)");
                combined.AppendLine("    if not ok then warn(\"[misc] RemoteBridge failed: \" .. tostring(err)) end");
                combined.AppendLine("end)");
                File.WriteAllText(bridgePath, combined.ToString());
                args.Add("--script"); args.Add(bridgePath);
                s.ScriptFile = bridgePath;
                s.HasBridge = true;
            } catch (Exception e) {
                AddLine(s, "! Bridge setup failed: " + e.Message);
            }
        } else if (!string.IsNullOrWhiteSpace(scriptPath) && File.Exists(scriptPath)) {
            args.Add("--script"); args.Add(scriptPath);
            s.ScriptFile = scriptPath;
        }

        var psi = new ProcessStartInfo {
            FileName = bin,
            WorkingDirectory = Path.GetDirectoryName(bin) ?? AppDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.EnvironmentVariables["RHYOLITE_EMBED"] = "1";
        // Halve physics rate for lower CPU. 30Hz is plenty for scripting; character
        // physics still feels responsive. Override with Prefs "miscPhysicsHz".
        var hz = (int)Rhyolite.UI.Prefs.Data.Num("miscPhysicsHz", 30);
        if (hz >= 30 && hz <= 240) psi.EnvironmentVariables["ROVE_PHYSICS_HZ"] = hz.ToString();
        if (Rhyolite.UI.Prefs.Data.Bool("miscTolerateUnknown", true))
            psi.EnvironmentVariables["ROVE_TOLERATE_UNKNOWN_SETS"] = "1";

        // file tee: every line also goes to a session log on disk, so even if the
        // async pipe readers race with Exited we can still recover what rove said.
        s.LogFile = Path.Combine(DataDir, $"session-{s.Id}.log");
        StreamWriter? fileLog = null;
        try { fileLog = new StreamWriter(File.Open(s.LogFile, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true }; } catch { }
        void TeeLine(string line) {
            AddLine(s, line);
            try { fileLog?.WriteLine(line); } catch { }
        }

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) TeeLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) TeeLine("! " + e.Data); };
        p.Exited += (_, _) => {
            // force the async readers to flush: WaitForExit() with no args waits for the
            // output handlers to finish, fixing the "process exits before OutputDataReceived
            // drains" race documented in Process docs.
            try { p.WaitForExit(2000); } catch { }
            var code = 0; try { code = p.ExitCode; } catch { }
            s.State = "ended";
            s.EndReason = code == 0 ? "Exited cleanly" : $"Exited ({code}) · log: {s.LogFile}";
            TryDelete(s.CredentialFile);
            // ScriptFile lives in <addons>/misc/scripts when it's the user's saved script — keep it.
            // When it's a per-session staged bridge under misc/data/, nuke it.
            if (s.HasBridge) TryDelete(s.ScriptFile);
            MiscBridge.Disconnect(s.Id);
            try { fileLog?.Flush(); fileLog?.Dispose(); } catch { }
            SessionChanged?.Invoke(s); Fire();
        };

        TeeLine($"» rove binary: {bin}");
        var argShow = "rove join --place-id " + placeId
            + (jobId.Length > 0 ? " --job-id " + jobId : "")
            + $" --session-seconds {sessionSeconds} --physics"
            + (s.CredentialFile.Length > 0 ? " --credential-file <private>" : "")
            + (s.ScriptFile.Length > 0 ? " --script " + Path.GetFileName(s.ScriptFile) : "");
        TeeLine("» " + argShow);
        TeeLine($"» working dir: {psi.WorkingDirectory}");
        TeeLine($"» log file: {s.LogFile}");

        try {
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            s.Proc = p;
            s.State = "running";
        } catch (Exception e) {
            s.State = "ended";
            s.EndReason = e.Message;
            TryDelete(s.CredentialFile);
            try { fileLog?.Dispose(); } catch { }
        }
        lock (gate) sessions.Add(s);
        SessionChanged?.Invoke(s);
        Fire();
        return s;
    }

    public static bool Stop(Session s) {
        try {
            if (s.Proc != null && !s.Proc.HasExited) {
                s.Proc.Kill(entireProcessTree: true);
                return true;
            }
        } catch { }
        return false;
    }

    public static void Remove(int id) {
        lock (gate) {
            var s = sessions.FirstOrDefault(x => x.Id == id);
            if (s == null) return;
            if (s.Running) Stop(s);
            TryDelete(s.CredentialFile);
            sessions.Remove(s);
        }
        Fire();
    }

    public static (List<string> lines, long newSeen) LinesSince(Session s, long seen, int cap) {
        List<string> snap;
        lock (gate) snap = s.Log.ToList();
        var from = (int)Math.Max(0, seen);
        var to = snap.Count;
        if (to - from > cap) from = to - cap;
        var result = new List<string>(to - from);
        for (int i = from; i < to; i++) result.Add(snap[i]);
        return (result, to);
    }

    static void AddLine(Session s, string line) {
        lock (gate) {
            s.Log.Add(line);
            if (s.Log.Count > 4000) s.Log.RemoveRange(0, s.Log.Count - 4000);
        }
        LineAdded?.Invoke(s, line);
    }
}
