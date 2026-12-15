using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Add-ons: extra programs the app installs and runs for you (Add-ons tab). They live in their own folder,
/// which you can move to another drive (data.json options "addonsDir").
public static class Addons {
    public static string DefaultRoot => Paths.File("addons");
    public static string Root {
        get { var d = Data.Options.Str("addonsDir"); return d != "" ? d : DefaultRoot; }
        set { Data.Options["addonsDir"] = value == DefaultRoot ? "" : value; Data.Save(); }
    }
}

/// MCR Client (MineCraft Reborn): a Minecraft Java client with no game window, built on Minecraft Console Client.
/// Its source is mcr/ in this repo; .github/workflows/mcr.yml publishes the builds to the "mcr-latest" release.
/// The app runs it hidden and talks to it through its input and output, so the MCR tab is its whole window.
///
/// Folder (<addons>/mcr):
///   app/              the unpacked build (McrClient or McrClient.exe)
///   build-id.txt      the installed build
///   cache/            what the program unpacks on its first start
///   configurations/   MCR's own settings, saved servers, accounts and sign-in cache (kept on uninstall)
public static class Mcr {
    const string Repo = "PollutedHub/Rhyolite";
    const string Tag = "mcr-latest";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader" } } };

    /// the build for this PC, or "" when there isn't one (Linux on ARM)
    public static string Rid => OperatingSystem.IsWindows() ? "win-x64"
        : OperatingSystem.IsMacOS() ? (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64")
        : OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.X64 ? "linux-x64" : "";
    public static bool Supported => Rid != "";
    static string ZipUrl => $"https://github.com/{Repo}/releases/download/{Tag}/mcr-{Rid}.zip";
    static string IdUrl => $"https://github.com/{Repo}/releases/download/{Tag}/build-id.txt";

    public static string Dir => Path.Combine(Addons.Root, "mcr");
    public static string AppDir => Path.Combine(Dir, "app");
    public static string Exe => Path.Combine(AppDir, OperatingSystem.IsWindows() ? "McrClient.exe" : "McrClient");
    public static string ConfigDir => Path.Combine(Dir, "configurations");
    static string IdFile => Path.Combine(Dir, "build-id.txt");
    public static bool Installed => File.Exists(Exe);
    public static string InstalledBuild { get { try { return File.ReadAllText(IdFile).Trim(); } catch { return ""; } } }
    public static string Short(string build) => build.Length > 7 ? build[..7] : build;

    public static event Action? Changed;
    static void Fire() { try { Changed?.Invoke(); } catch { } }

    /* ---------- install / update / uninstall ---------- */
    public static async Task<string> LatestBuild(CancellationToken ct = default) {
        var s = (await http.GetStringAsync(IdUrl, ct)).Trim();
        return Regex.IsMatch(s, "^[0-9A-Za-z._-]{4,64}$") ? s : throw new Exception("The MCR release didn't say which build it is");
    }
    static int installing;
    public static bool Busy => Volatile.Read(ref installing) != 0;

    /// Downloads and unpacks the latest build. The old one stays until the new one is in place.
    public static async Task Install(Action<double, string> progress, CancellationToken ct) {
        if (!Supported) throw new Exception("MCR has no build for this system yet");
        if (Interlocked.Exchange(ref installing, 1) != 0) throw new Exception("Already installing");
        Fire();
        try {
            if (Running().Count > 0) throw new Exception("Disconnect your MCR sessions first (they run from this install)");
            Directory.CreateDirectory(Dir);
            progress(0, "Checking the latest build...");
            string build = "";
            try { build = await LatestBuild(ct); } catch (Exception e) when (e is not OperationCanceledException) { }
            var zip = Path.Combine(Dir, "download.zip"); var part = zip + ".part";
            using (var res = await http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct)) {
                if (res.StatusCode == System.Net.HttpStatusCode.NotFound) throw new Exception("MCR isn't published yet, try again in a few minutes");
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
            var name = Path.GetFileName(Exe);
            var inner = Directory.GetFiles(fresh, name, SearchOption.AllDirectories).FirstOrDefault()
                        ?? throw new Exception($"The download has no {name} in it");
            Prepare(inner);
            var root = Path.GetDirectoryName(inner)!;
            progress(.95, "Putting it in place...");
            TryDelete(prev);
            if (Directory.Exists(AppDir)) Directory.Move(AppDir, prev);
            try { Directory.Move(root, AppDir); }
            catch { if (Directory.Exists(prev) && !Directory.Exists(AppDir)) Directory.Move(prev, AppDir); throw; }
            TryDelete(prev); TryDelete(fresh); try { File.Delete(zip); } catch { }
            TryDelete(Path.Combine(Dir, "cache")); // (the old build's unpacked files)
            if (build != "") File.WriteAllText(IdFile, build);
            progress(1, "Installed");
        } finally {
            Volatile.Write(ref installing, 0);
            Fire();
        }
    }
    /// macOS and Linux: make it runnable (the zip may lose the flag) and, on a Mac, give it the local
    /// signature Apple Silicon needs before it will start a program
    static void Prepare(string exe) {
        if (OperatingSystem.IsWindows()) return;
        try {
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        } catch { }
        if (!OperatingSystem.IsMacOS()) return;
        foreach (var (tool, args) in new[] { ("/usr/bin/xattr", new[] { "-c", exe }), ("/usr/bin/codesign", new[] { "--force", "-s", "-", exe }) }) {
            try {
                var psi = new ProcessStartInfo(tool) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi); p?.WaitForExit(30000);
            } catch { }
        }
    }
    /// removes the program; its settings, saved servers and sign-ins (configurations/) stay
    public static void Uninstall() {
        if (Running().Count > 0) throw new Exception("Disconnect your MCR sessions first");
        TryDelete(AppDir); TryDelete(Path.Combine(Dir, "app-prev")); TryDelete(Path.Combine(Dir, "app-new")); TryDelete(Path.Combine(Dir, "cache"));
        try { File.Delete(IdFile); } catch { }
        Fire();
    }
    /// moves everything (program and settings) to another add-ons folder
    public static async Task Move(string newRoot) {
        if (Running().Count > 0) throw new Exception("Disconnect your MCR sessions first");
        if (Busy) throw new Exception("Wait for the install to finish");
        var from = Dir; var to = Path.Combine(newRoot, "mcr");
        if (string.Equals(Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(to).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return;
        if (Directory.Exists(from)) {
            if (Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any()) throw new Exception("That folder already has an mcr folder in it");
            await Task.Run(() => {
                try { Directory.CreateDirectory(newRoot); Directory.Move(from, to); } // same drive: instant
                catch (IOException) { CopyDir(from, to); Directory.Delete(from, true); } // another drive
            });
        }
        Addons.Root = newRoot;
        Fire();
    }
    static void CopyDir(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }
    static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

    /* ---------- sessions ---------- */
    /// one MCR client: one account on one server, from start until it closes
    public sealed class Session {
        public int Id; public string Kind = "offline"; public string Name = ""; public string Server = "";
        /// starting | signin (waiting for the Microsoft code) | joined | ended
        public string State = "starting";
        public string SignInUrl = "", SignInCode = "";
        public int ExitCode = int.MinValue; public string EndReason = "";
        public DateTime Started = DateTime.Now;
        public readonly List<string> Lines = new();
        /// every line it has had, counting the ones the log let go of
        public long Total;
        internal Process? Proc; internal bool Stopping;
        public string Title => (Name != "" ? Name : "MCR") + (Server != "" ? " @ " + Server : "");
        public bool Running => State != "ended";

        /// types a line into MCR (chat, or a /command)
        public bool Send(string line) {
            try { if (Proc is { HasExited: false } p) { p.StandardInput.WriteLine(line); return true; } } catch { }
            return false;
        }
        /* ---------- custom buttons (macros) ---------- */
        /// the custom button running now ("" = none)
        public string Macro = "";
        CancellationTokenSource? macroCancel;
        /// runs lines one after another: each is typed into MCR, `wait <seconds>` pauses, blank lines and
        /// lines starting with # are skipped. With loop it starts over until stopped (or the connection ends).
        public void RunMacro(string name, IList<string> lines, int delayMs, bool loop) {
            StopMacro();
            var steps = lines.Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith('#')).ToList();
            if (steps.Count == 0 || !Running) return;
            var cts = macroCancel = new CancellationTokenSource(); var ct = cts.Token;
            Macro = name; Mcr.Notify(this);
            Task.Run(async () => {
                try {
                    do {
                        foreach (var l in steps) {
                            ct.ThrowIfCancellationRequested();
                            var w = Regex.Match(l, @"^wait\s+(\d+(?:\.\d+)?)\s*(ms|s)?$", RegexOptions.IgnoreCase);
                            if (w.Success) {
                                var n = double.Parse(w.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                                await Task.Delay(TimeSpan.FromMilliseconds(w.Groups[2].Value.Equals("ms", StringComparison.OrdinalIgnoreCase) ? n : n * 1000), ct);
                                continue;
                            }
                            if (!Send(l)) return;
                            await Task.Delay(Math.Clamp(delayMs, 50, 600000), ct);
                        }
                    } while (loop && Running && !ct.IsCancellationRequested);
                } catch (OperationCanceledException) { }
                finally {
                    if (macroCancel == cts) { macroCancel = null; Macro = ""; Mcr.Notify(this); }
                }
            });
        }
        public void StopMacro() {
            var c = macroCancel; macroCancel = null;
            if (c == null) return;
            try { c.Cancel(); } catch { }
            Macro = ""; Mcr.Notify(this);
        }
        public void Stop() {
            StopMacro();
            if (!Running || Proc == null) return;
            Stopping = true;
            Send("/exit");
            var p = Proc;
            Task.Run(async () => { await Task.Delay(4000); try { if (!p.HasExited) p.Kill(true); } catch { } });
        }
    }

    public const int MaxLines = 3000;
    static readonly object mu = new();
    static readonly List<Session> sessions = new();
    static int nextId;
    /// a session changed (state, sign-in code, ended); LineAdded fires for each new line
    public static event Action<Session>? SessionChanged;
    public static event Action<Session, string>? LineAdded;
    public static List<Session> All() { lock (mu) return sessions.ToList(); }
    public static List<Session> Running() { lock (mu) return sessions.Where(s => s.Running).ToList(); }
    public static Session? Get(int id) { lock (mu) return sessions.FirstOrDefault(s => s.Id == id); }
    /// the newest `n` lines of a session's log
    public static List<string> LinesOf(Session s, int n) { lock (mu) return s.Lines.TakeLast(n).ToList(); }
    /// the lines after the first `seen` (at most `max`), and moves `seen` to the end
    public static List<string> LinesSince(Session s, ref long seen, int max) {
        lock (mu) {
            long fresh = s.Total - seen; seen = s.Total;
            return fresh <= 0 ? new List<string>() : s.Lines.TakeLast((int)Math.Min(Math.Min(fresh, max), s.Lines.Count)).ToList();
        }
    }
    public static void Remove(int id) {
        lock (mu) { var s = sessions.FirstOrDefault(x => x.Id == id); if (s == null || s.Running) return; sessions.Remove(s); }
        Fire();
    }

    static bool hooked;
    /// starts MCR as `kind` ("offline" or "microsoft") with this name on this server
    public static Session Start(string kind, string name, string server) {
        if (!Installed) throw new Exception("Install MCR first (Add-ons tab)");
        if (Busy) throw new Exception("MCR is being installed, wait a moment");
        name = name.Trim(); server = server.Trim();
        if (kind == "offline" && !Regex.IsMatch(name, "^[A-Za-z0-9_]{1,16}$")) throw new Exception("An offline name is 1 to 16 letters, numbers or _");
        if (kind == "microsoft" && name == "") throw new Exception("Type your Minecraft name or Microsoft email");
        if (server == "" || server.Any(char.IsWhiteSpace)) throw new Exception("Type the server address, like play.example.net");
        Directory.CreateDirectory(ConfigDir);
        var psi = new ProcessStartInfo(Exe) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add("--configurations"); psi.ArgumentList.Add(ConfigDir);
        psi.ArgumentList.Add(name); psi.ArgumentList.Add("-"); psi.ArgumentList.Add(server);
        if (kind == "microsoft") { psi.ArgumentList.Add("--auth"); psi.ArgumentList.Add("microsoft"); }
        psi.Environment["NO_COLOR"] = "1";
        // the program unpacks its own files on first start: keep them next to it (not in the system's temp folder on C:)
        psi.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(Dir, "cache");
        var s = new Session { Kind = kind, Name = name, Server = server };
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Got(s, e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Got(s, e.Data); };
        p.Exited += (_, _) => Ended(s);
        lock (mu) {
            s.Id = ++nextId; s.Proc = p;
            sessions.Add(s);
            // the newest 8 closed ones are kept, so you can still read why they closed
            var old = sessions.Where(x => !x.Running).OrderBy(x => x.Started).ToList();
            for (int i = 0; i < old.Count - 8; i++) sessions.Remove(old[i]);
        }
        if (!hooked) { hooked = true; AppDomain.CurrentDomain.ProcessExit += (_, _) => KillAll(); }
        try { p.Start(); }
        catch (Exception e) { lock (mu) sessions.Remove(s); throw new Exception("MCR wouldn't start: " + e.Message); }
        p.StandardInput.AutoFlush = true;
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        Add(s, $"Starting MCR as {name} ({(kind == "microsoft" ? "Microsoft" : "offline")}) on {server}...");
        Fire(); Changed2(s);
        return s;
    }
    public static void StopAll() { foreach (var s in Running()) s.Stop(); }
    static void KillAll() { foreach (var s in Running()) { try { s.Proc?.Kill(true); } catch { } } }

    static readonly Regex Ansi = new(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07]*(\x07|\x1B\\)|[@-Z\\-_])", RegexOptions.Compiled);
    static readonly Regex Code = new(@"open\s+(https?://\S+)\s+in\s+(?:your\s+|a\s+|the\s+)?browser\s+and\s+enter\s+the\s+code:?\s*([A-Za-z0-9-]{4,})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex AnyUrl = new(@"https?://\S*(microsoft\.com/(link|devicelogin))\S*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// tidies a line of MCR's output: no colour codes, no box drawing around its notices
    public static string? Tidy(string raw) {
        var l = Ansi.Replace(raw, "").Replace("\r", "").TrimEnd();
        if (Regex.IsMatch(l, @"^\s*\+-+.*\+\s*$")) return null; // a box's top / bottom edge
        var box = Regex.Match(l, @"^\|\s?(.*?)\s*\|$");
        if (box.Success) l = box.Groups[1].Value.TrimEnd();
        if (l.StartsWith("[MCR] ")) l = l[6..];
        return l;
    }
    static void Got(Session s, string raw) {
        var l = Tidy(raw);
        if (l == null) return;
        bool changed = false;
        var m = Code.Match(l);
        if (m.Success) { s.SignInUrl = m.Groups[1].Value.TrimEnd('.', ','); s.SignInCode = m.Groups[2].Value; if (s.State == "starting") s.State = "signin"; changed = true; }
        else if (s.SignInUrl == "" && AnyUrl.Match(l) is { Success: true } u) { s.SignInUrl = u.Value.TrimEnd('.', ','); changed = true; }
        if (s.State != "joined" && l.Contains("successfully joined", StringComparison.OrdinalIgnoreCase)) { s.State = "joined"; s.SignInCode = ""; s.SignInUrl = ""; changed = true; }
        Add(s, l);
        if (changed) Changed2(s);
    }
    static void Add(Session s, string l) {
        lock (mu) { s.Lines.Add(l); s.Total++; if (s.Lines.Count > MaxLines) s.Lines.RemoveRange(0, s.Lines.Count - MaxLines); }
        try { LineAdded?.Invoke(s, l); } catch { }
    }
    static void Ended(Session s) {
        int code = int.MinValue;
        try { s.Proc?.WaitForExit(2000); code = s.Proc?.ExitCode ?? int.MinValue; } catch { }
        try { s.StopMacro(); } catch { }
        s.ExitCode = code; s.State = "ended"; s.SignInCode = ""; s.SignInUrl = "";
        s.EndReason = s.Stopping ? "Disconnected" : Explain(code);
        Add(s, "» " + s.EndReason);
        Changed2(s); Fire();
    }
    /// MCR's exit codes, in words
    public static string Explain(int code) => code switch {
        0 => "Closed",
        1 => "MCR didn't understand how it was started (check the name and server)",
        2 => "Couldn't reach the server (check the address, or it's offline)",
        3 => "The connection to the server was lost",
        4 => "The server or Microsoft refused the login",
        int.MinValue => "Closed",
        _ => $"Closed (code {code})",
    };
    static void Changed2(Session s) { try { SessionChanged?.Invoke(s); } catch { } }
    internal static void Notify(Session s) => Changed2(s);
}
