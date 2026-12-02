using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
namespace Rhyolite.Core;

/// What runs in the background for the Accounts tab: crash recovery, window sizes, cookie refresh,
/// backups, and watching for Roblox's "Authentication Failed" box (the login ended).
public static class AccountServices {
    [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern bool IsZoomed(IntPtr h);

    sealed class Track { public long UserId; public long Place; public string Job = ""; public bool Seen; public DateTime? HungSince; public DateTime Last = DateTime.UtcNow; public List<DateTime> Restarts = new(); }
    static readonly object mu = new();
    static readonly Dictionary<long, Track> tracked = new();
    static readonly HashSet<uint> sized = new();
    static readonly Dictionary<long, DateTime> refreshTried = new();
    static DateTime crashSeen;
    static bool started;

    public static void Notify(string title, string text) => Dispatcher.UIThread.Post(() => UI.Notifications.Notify(title, text));

    public static void Start() {
        if (started) return; started = true;
        AccountStore.Saved += () => { if (AccountSettings.Get() is { AutoBackup: true, BackupMode: "change" }) ChangedSoon(); };
        _ = Task.Run(async () => { while (true) { try { await Watch(); } catch { } await Task.Delay(4000); } });
        _ = Task.Run(async () => { await Task.Delay(20000); while (true) { try { await RefreshLoop(); } catch { } await Task.Delay(TimeSpan.FromMinutes(5)); } });
        _ = Task.Run(async () => { await Task.Delay(60000); while (true) { try { if (AccountSettings.Get() is { AutoBackup: true, BackupMode: "timer" }) Backup(); } catch { } await Task.Delay(TimeSpan.FromMinutes(10)); } });
    }

    /* ---------- recover / sizes / the login box ---------- */
    /// called by the launcher once Roblox was started as this account
    public static void Launched(SavedAccount a, long place, string job) {
        lock (mu) tracked[a.UserId] = new Track { UserId = a.UserId, Place = place, Job = job, Restarts = tracked.TryGetValue(a.UserId, out var o) ? o.Restarts : new() };
        if (OperatingSystem.IsWindows()) _ = Task.Run(() => WatchLoginBox(a));
    }

    /// Roblox's own "Authentication Failed" box (Error Code 403) means the login ended: mark the account so it can be signed in again
    static async Task WatchLoginBox(SavedAccount a) {
        for (int i = 0; i < 30; i++) {
            await Task.Delay(1000);
            var box = Win32.All(h => Win32.IsWindowVisible(h) && Win32.TextOf(h) == "Authentication Failed").FirstOrDefault();
            if (box == IntPtr.Zero) continue;
            PostMessageW(box, 0x0010, IntPtr.Zero, IntPtr.Zero); // close the box
            AccountStore.SetExpired(a.UserId, true);
            lock (mu) tracked.Remove(a.UserId);
            var name = a.Display != "" ? a.Display : a.Name;
            Notify("Login expired (E403)", $"Roblox refused {name}'s login. Open Accounts and press Sign in again.");
            Dispatcher.UIThread.Post(() => UI.MainWindow.I?.Toast($"{name}: login expired (E403). Sign in again"));
            return;
        }
    }

    static async Task Watch() {
        var s = AccountSettings.Get();
        List<Track> list; lock (mu) list = tracked.Values.ToList();
        bool sizing = s.UnlockSize && OperatingSystem.IsWindows() && s.WinW >= 100 && s.WinH >= 100;
        if (!s.Recover && !sizing) return;
        if (OperatingSystem.IsWindows() && Process.GetProcessesByName("RobloxCrashHandler").Length > 0) crashSeen = DateTime.UtcNow;
        var procs = Manager.List();
        if (sizing) foreach (var p in procs) {
            if (sized.Contains(p.Pid) || !p.HasWindow) continue;
            var h = Win32.RobloxWindow(p.Pid); if (h == IntPtr.Zero || IsZoomed(h)) continue;
            if (DateTime.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(p.Started).UtcDateTime < TimeSpan.FromSeconds(8)) continue; // let it open first
            sized.Add(p.Pid);
            SetWindowPos(h, IntPtr.Zero, 0, 0, s.WinW, s.WinH, 0x0002 | 0x0004 | 0x0010); // no move, no z-order, no activate
        }
        if (!s.Recover) return;
        foreach (var t in list) {
            var p = procs.FirstOrDefault(x => x.UserId == t.UserId);
            if (p != null) {
                t.Seen = true; t.Last = DateTime.UtcNow;
                if (p.PlaceId != 0) t.Place = p.PlaceId; // the game it is in now (teleports count)
                var h = OperatingSystem.IsWindows() ? Win32.RobloxWindow(p.Pid) : IntPtr.Zero;
                if (h != IntPtr.Zero && IsHungAppWindow(h)) {
                    t.HungSince ??= DateTime.UtcNow;
                    if ((DateTime.UtcNow - t.HungSince.Value).TotalSeconds >= Math.Max(10, s.RecoverAfter)) { Manager.Kill(p.Pid); await Relaunch(t, "stopped responding"); }
                } else t.HungSince = null;
            } else if (t.Seen) {
                if ((DateTime.UtcNow - crashSeen).TotalSeconds < 40) await Relaunch(t, "crashed");
                else lock (mu) tracked.Remove(t.UserId); // closed on purpose: not ours to bring back
            } else if ((DateTime.UtcNow - t.Last).TotalMinutes > 3) lock (mu) tracked.Remove(t.UserId); // never showed up
        }
    }

    static async Task Relaunch(Track t, string why) {
        t.Seen = false; t.HungSince = null; t.Last = DateTime.UtcNow;
        t.Restarts.RemoveAll(x => (DateTime.UtcNow - x).TotalMinutes > 10);
        var a = AccountStore.All().FirstOrDefault(x => x.UserId == t.UserId); if (a == null) { lock (mu) tracked.Remove(t.UserId); return; }
        var name = a.Display != "" ? a.Display : a.Name;
        if (t.Restarts.Count >= 3) { lock (mu) tracked.Remove(t.UserId); Notify("Recover stopped", $"{name}'s Roblox kept failing, not relaunching it again."); return; }
        t.Restarts.Add(DateTime.UtcNow);
        await Task.Delay(3000);
        try { await AccountLauncher.Start(a, t.Place, t.Job); Notify("Roblox recovered", $"{name}'s Roblox {why} and was started again."); }
        catch (Exception e) { Notify("Couldn't recover Roblox", $"{name}: {e.Message}"); lock (mu) tracked.Remove(t.UserId); }
    }

    /* ---------- cookie refresh ---------- */
    static async Task RefreshLoop() {
        var s = AccountSettings.Get(); if (!s.AutoRefresh) return;
        foreach (var a in AccountStore.All()) {
            if (a.Expired || (DateTime.UtcNow - a.Refreshed).TotalHours < Math.Max(1, s.RefreshHours)) continue;
            if (refreshTried.TryGetValue(a.UserId, out var at) && (DateTime.UtcNow - at).TotalHours < 1) continue;
            refreshTried[a.UserId] = DateTime.UtcNow;
            await AccountLauncher.Refresh(a);
            await Task.Delay(2000);
        }
    }

    /* ---------- backups ---------- */
    public static string BackupDir { get { var d = Path.Combine(Paths.AppData, "AccountBackups"); Directory.CreateDirectory(d); return d; } }
    static DateTime changeAt; static bool pending;
    static void ChangedSoon() {
        changeAt = DateTime.UtcNow; if (pending) return; pending = true;
        _ = Task.Run(async () => { while ((DateTime.UtcNow - changeAt).TotalSeconds < 3) await Task.Delay(1000); pending = false; Backup(); });
    }
    public static List<FileInfo> Backups() {
        try { return new DirectoryInfo(BackupDir).GetFiles("accounts-*.json").OrderByDescending(f => f.Name).ToList(); } catch { return new(); }
    }
    /// copies the saved accounts into the backup folder and keeps only the newest 3. False when there was nothing new to keep.
    public static bool Backup() {
        try {
            var src = AccountStore.File_; if (!File.Exists(src)) return false;
            var data = File.ReadAllBytes(src);
            if (Backups().FirstOrDefault() is { } last && File.ReadAllBytes(last.FullName).AsSpan().SequenceEqual(data)) return false;
            File.WriteAllBytes(Path.Combine(BackupDir, "accounts-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), data);
            var key = Paths.File("launcher.key"); if (File.Exists(key)) File.Copy(key, Path.Combine(BackupDir, "launcher.key"), true); // needed to read them off Windows
            foreach (var old in Backups().Skip(3)) try { old.Delete(); } catch { }
            return true;
        } catch { return false; }
    }
    public static bool Restore(FileInfo f) {
        try { Backup(); File.Copy(f.FullName, AccountStore.File_, true); AccountStore.Reload(); return true; } catch { return false; }
    }

    /* ---------- export / import ---------- */
    public static string Export() {
        var arr = new JsonArray();
        foreach (var a in AccountStore.All())
            arr.Add(new JsonObject { ["username"] = a.Name, ["displayName"] = a.Display, ["userId"] = a.UserId, ["group"] = a.Group, ["password"] = "", ["cookie"] = AccountStore.Cookie(a) ?? "" });
        return arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public sealed record Entry(string Username, string Password, string Cookie, string Group);
    /// JSON (username, password, cookie, group) or lines of username:password:cookie
    public static List<Entry> Parse(string text) {
        var l = new List<Entry>(); text = text.Trim();
        if (text.StartsWith('[') || text.StartsWith('{')) {
            var node = JsonNode.Parse(text); var items = node is JsonArray arr ? arr.OfType<JsonObject>() : node is JsonObject one ? [one] : [];
            foreach (var o in items) {
                string G(params string[] keys) { foreach (var k in keys) foreach (var (key, v) in o) if (key.Equals(k, StringComparison.OrdinalIgnoreCase) && v != null) return v.ToString(); return ""; }
                l.Add(new Entry(G("username", "name", "user"), G("password", "pass"), G("cookie", "token", "roblosecurity"), G("group")));
            }
            return l;
        }
        foreach (var raw in text.Split('\n')) {
            var line = raw.Trim(); if (line == "" || line.StartsWith('#')) continue;
            var parts = line.Split(':', 3);   // the cookie has colons in it, so it is everything after the second one
            l.Add(new Entry(parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : "", parts.Length > 2 ? parts[2].Trim() : "", ""));
        }
        return l;
    }
}
