using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Updates: finds a newer version (desktop/version.json on GitHub) and shows it in the app's notifications;
/// it installs when you press Update (downloads, checks the checksum, swaps the program and restarts).
public static class Update {
    const string ManifestUrl = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/desktop/version.json";
    /// testers' builds (release.sh with BETA=1): with "Beta updates" on, whichever of the two is newer is offered
    const string BetaUrl = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/desktop/version-beta.json";
    public static bool Beta { get => Data.Options.Bool("betaUpdates"); set { Data.Options["betaUpdates"] = value; Data.Save(); } }
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(3), DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader" } } };
    static readonly SemaphoreSlim busy = new(1, 1);
    static JsonObject? pending;
    /// the latest update message: {state: available | downloading | restarting | failed | current, version, notes, text, progress}
    public static JsonObject? Last { get; private set; }
    public static event Action<JsonObject>? Changed;
    /// asked to restart into the new version (the window closes the app)
    public static event Action? Restart;

    public static string Rid => (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" + (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64");

    static void Set(string state, JsonObject? m, string text = "", int? progress = null) {
        var o = new JsonObject { ["type"] = "update", ["state"] = state, ["current"] = Rhyolite.App.Version, ["text"] = text };
        if (m != null) { o["version"] = m.Str("version"); o["notes"] = m.Str("notes"); }
        if (progress != null) o["progress"] = progress;
        Last = o; Changed?.Invoke(o);
    }
    public static bool Newer(string a, string b) {
        var pa = a.Split('.'); var pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++) {
            int x = i < pa.Length && int.TryParse(pa[i], out var p) ? p : 0, y = i < pb.Length && int.TryParse(pb[i], out var q) ? q : 0;
            if (x != y) return x > y;
        }
        return false;
    }
    /// the newest commit, so files are read from it (GitHub caches refs/heads/main for a few minutes)
    static async Task<string> LatestCommit() {
        try {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/PollutedHub/Rhyolite/commits/main");
            req.Headers.Add("Accept", "application/vnd.github.sha");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var r = await http.SendAsync(req, cts.Token);
            var sha = (await r.Content.ReadAsStringAsync(cts.Token)).Trim();
            return r.IsSuccessStatusCode && sha.Length == 40 && sha.All(Uri.IsHexDigit) ? sha : "";
        } catch { return ""; }
    }
    static async Task<JsonObject> Fetch(string source = ManifestUrl) {
        bool local = false;
        if (Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_MANIFEST") is { } t && t.StartsWith("http://127.0.0.1:")) { source = t; local = true; }
        var sha = local ? "" : await LatestCommit();
        if (sha != "") source = source.Replace("refs/heads/main", sha);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var r = await http.GetAsync($"{source}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", cts.Token);
        if (!r.IsSuccessStatusCode) throw new Exception("manifest: " + (int)r.StatusCode);
        var m = J.Parse(await r.Content.ReadAsStringAsync(cts.Token)) ?? throw new Exception("manifest unreadable");
        if (m.Str("version") == "") throw new Exception("manifest incomplete");
        foreach (var (_, d) in m.Obj("downloads")) {
            var url = d.Str("url");
            if (!local && !url.StartsWith("https://raw.githubusercontent.com/PollutedHub/Rhyolite/")) throw new Exception("manifest points somewhere unexpected");
            if (sha != "" && d is JsonObject dob) dob["url"] = url.Replace("refs/heads/main", sha);
        }
        return m;
    }
    static JsonObject? Mine(JsonObject m) => m.Obj("downloads")[Rid] is JsonObject d && d.Str("url") != "" && d.Str("sha256").Length == 64 ? d : null;

    public static void Start() {
        FixMacBundle();
        if (Environment.GetEnvironmentVariable("RHYOLITELOADER_NO_UPDATE") is { Length: > 0 }) return;
        CleanupOld();
        _ = Task.Run(async () => { await Task.Delay(3000); while (true) { await Check(false); await Task.Delay(TimeSpan.FromMinutes(Every)); } });
    }
    /// App settings: how often to look for an update (minutes), and whether to install it straight away
    public static int Every { get { var n = (int)Data.Options.Num("updateEvery", 2); return n is 2 or 5 or 10 or 30 ? n : 2; } set { Data.Options["updateEvery"] = value; Data.Save(); } }
    public static bool Auto { get => Data.Options.Bool("autoUpdate"); set { Data.Options["autoUpdate"] = value; Data.Save(); if (value && pending != null) _ = Install(); } }
    /// manual: say so when there's nothing new (the footer's "check for updates")
    public static async Task Check(bool manual) {
        if (!await busy.WaitAsync(0)) return; // already checking / installing
        try {
            JsonObject m;
            try { m = await Fetch(); } catch (Exception e) { if (manual) Set("failed", null, "couldn't reach GitHub: " + e.Message); return; }
            if (Beta) try { var b = await Fetch(BetaUrl); if (Newer(b.Str("version"), m.Str("version"))) { b["beta"] = true; m = b; } } catch { } // no beta out: the normal one
            Discord.SetDefaultId(m.Str("discordAppId"));
            if (!Newer(m.Str("version"), Rhyolite.App.Version)) { if (manual) Set("current", m); return; }
            if (Mine(m) == null) return; // not built for this system yet
            pending = m; Set("available", m);
        } finally { busy.Release(); }
        // auto update: installed straight away (not while a Roblox is being started)
        if (Auto && pending != null && !Launching()) _ = Install();
    }
    static bool Launching() { try { return Rhyolite.UI.AccountsPage.Busy; } catch { return false; } }

    /// downloads the update (reporting 0-100%), then restarts into it. The files are swapped by the new
    /// version itself once this one has closed (a running single-file app reads its own file as it goes,
    /// so it can't be moved or replaced while this copy still runs).
    public static async Task Install() {
        if (!await busy.WaitAsync(0)) return;
        var m = pending;
        try {
            if (m == null || Mine(m) is not { } d) return;
            var exe = Environment.ProcessPath ?? throw new Exception("can't find this program");
            var fresh = exe + ".new";
            try { await Download(d, fresh, p => Set("downloading", m, "", p)); }
            catch (Exception e) { Discard(exe); Set("failed", m, e.Message); return; }
            try { Process.Start(new ProcessStartInfo(fresh) { UseShellExecute = false, ArgumentList = { "--apply-update", exe, Environment.ProcessId.ToString() } }); }
            catch (Exception e) { Discard(exe); Set("failed", m, e.Message); return; }
            Set("restarting", m);
            MultiRoblox.BeforeExit(); // (every Roblox stays open through the restart)
            Docking.HoldForUpdate();   // and the ones in Instances stay docked
            await Task.Delay(400);
            Restart?.Invoke();
        } finally { busy.Release(); }
    }
    /// the libraries that came with the update (only these are touched: the program's folder may be Downloads)
    static string ListFile(string exe) => exe + ".update-files";
    static List<string> Listed(string exe) { try { return File.ReadAllLines(ListFile(exe)).Where(l => l != "").ToList(); } catch { return new(); } }
    static void Discard(string exe) {
        foreach (var f in Listed(exe).Append(Path.GetFileName(exe))) try { File.Delete(Path.Combine(Path.GetDirectoryName(exe)!, f + ".new")); } catch { }
        try { File.Delete(ListFile(exe)); } catch { }
    }

    /// run as "<new program> --apply-update <program> <pid>": waits for the old copy to close, puts the new
    /// files in place and starts the new version
    [System.Runtime.InteropServices.DllImport("shell32")] static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);
    public static void Apply(string target, int pid) {
        // (the old copy was told to close: if it's stuck closing after 30 seconds it's ended, or the new one couldn't start)
        try { using var p = Process.GetProcessById(pid); if (!p.WaitForExit(30000)) { p.Kill(); p.WaitForExit(5000); } } catch { }
        Thread.Sleep(300);
        var self = Environment.ProcessPath!; var dir = Path.GetDirectoryName(target)!;
        bool copied = false;
        for (int i = 0; i < 40 && !copied; i++) {
            try { File.Copy(self, target, true); copied = true; }
            catch {
                // Windows: something still has the old program open (often RhyoliteMcp, which an AI app keeps running from
                // the same file): it can't be overwritten, but it can be renamed out of the way and the new one put in its place
                if (OperatingSystem.IsWindows() && i >= 2) try { var old = target + ".old"; try { File.Delete(old); } catch { old = target + "." + Environment.TickCount64 + ".old"; } File.Move(target, old); } catch { }
                Thread.Sleep(250);
            }
        }
        foreach (var name in Listed(target)) { var f = Path.Combine(dir, name); try { if (File.Exists(f + ".new")) File.Move(f + ".new", f, true); } catch { } }
        try { File.Delete(ListFile(target)); } catch { }
        if (!OperatingSystem.IsWindows()) try { File.SetUnixFileMode(target, File.GetUnixFileMode(self)); } catch { }
        else try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } // Windows shows the new icon (Explorer, Task Manager)
        Process.Start(new ProcessStartInfo(target, copied ? "--after-update" : "--after-update --update-failed") { UseShellExecute = false });
    }
    /// old copies renamed out of the way by an update (deleted once nothing has them open)
    public static void CleanOld() {
        try {
            var exe = Environment.ProcessPath; if (exe == null) return;
            var dir = Path.GetDirectoryName(exe)!; var name = Path.GetFileName(exe);
            foreach (var f in Directory.GetFiles(dir, name + ".*old")) try { File.Delete(f); } catch { }
        } catch { }
    }

    static async Task Download(JsonObject d, string to, Action<int> report) {
        var kind = d.Str("kind", "exe");
        var file = kind == "exe" ? to : to + ".download";
        try {
            using var r = await http.GetAsync($"{d.Str("url")}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", HttpCompletionOption.ResponseHeadersRead);
            if (!r.IsSuccessStatusCode) throw new Exception("download: " + (int)r.StatusCode);
            long total = r.Content.Headers.ContentLength ?? 0, done = 0; int lastPct = -1;
            using var sha = SHA256.Create();
            await using (var src = await r.Content.ReadAsStreamAsync())
            await using (var f = File.Create(file)) {
                var buf = new byte[1 << 16]; int n;
                while ((n = await src.ReadAsync(buf)) > 0) {
                    done += n; if (done > 300L << 20) throw new Exception("download too big");
                    await f.WriteAsync(buf.AsMemory(0, n)); sha.TransformBlock(buf, 0, n, null, 0);
                    if (total > 0 && (int)(done * 100 / total) is var p && p != lastPct) { lastPct = p; report(p); }
                }
            }
            sha.TransformFinalBlock([], 0, 0);
            if (!Convert.ToHexString(sha.Hash!).Equals(d.Str("sha256"), StringComparison.OrdinalIgnoreCase)) { File.Delete(file); throw new Exception("downloaded file didn't match (checksum)"); }
            if (kind is "zip" or "tar.gz") Extract(file, "RhyoliteLoader", to, zip: kind == "zip");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(to, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            report(100);
        } finally { if (kind != "exe" && File.Exists(file)) File.Delete(file); }
    }
    /// the program goes to `to`, the libraries that come with it next to it as <name>.new (all swapped in by Apply)
    static void Extract(string archive, string name, string to, bool zip) {
        var exe = Environment.ProcessPath!; var dir = Path.GetDirectoryName(exe)!; bool found = false; var names = new List<string>();
        void Put(Stream src, string file) {
            if (file == "RhyoliteLoader") { using (var o = File.Create(to)) src.CopyTo(o); found = true; return; }
            if (file.Contains('/') || file.Contains('\\') || file.StartsWith('.') || file == "") return;
            if (Path.GetFileName(file) != file || file.Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase)) return;
            using (var o = File.Create(Path.Combine(dir, file) + ".new")) src.CopyTo(o); // put in place when this copy has closed
            names.Add(file); File.WriteAllLines(ListFile(exe), names);
        }
        if (zip) {
            const string prefix = "RhyoliteLoader.app/Contents/MacOS/";
            using var z = ZipFile.OpenRead(archive);
            foreach (var e in z.Entries) if (e.FullName.StartsWith(prefix) && e.FullName.Length > prefix.Length) { using var s = e.Open(); Put(s, e.FullName[prefix.Length..]); }
        } else {
            using var fs = File.OpenRead(archive); using var gz = new GZipStream(fs, CompressionMode.Decompress); using var tar = new TarReader(gz);
            while (tar.GetNextEntry() is { } entry) if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && entry.DataStream != null) Put(entry.DataStream, entry.Name.TrimStart('.', '/'));
        }
        if (!found) throw new Exception("the download didn't have the app in it");
    }
    /// coming from the old (Go) app, the .app's Info.plist still says "no Dock icon": the new app has a
    /// normal window, so that line goes
    static void FixMacBundle() {
        if (!OperatingSystem.IsMacOS() || Environment.ProcessPath is not { } exe) return;
        try {
            var plist = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!, "..", "Info.plist"));
            if (!File.Exists(plist)) return;
            var t = File.ReadAllText(plist);
            var n = System.Text.RegularExpressions.Regex.Replace(t, @"\s*<key>LSUIElement</key>\s*<(true|false)\s*/>", "");
            if (n != t) File.WriteAllText(plist, n);
        } catch { }
    }
    /// removes what's left over from the last update
    static void CleanupOld() {
        if (Environment.ProcessPath is not { } exe) return;
        _ = Task.Run(async () => {
            for (int i = 0; i < 20; i++) {
                try { foreach (var f in new[] { exe + ".old", exe + ".new", ListFile(exe) }) if (File.Exists(f)) File.Delete(f); return; } catch { await Task.Delay(500); }
            }
        });
    }
}
