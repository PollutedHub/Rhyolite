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

    sealed class Track { public long UserId; public long Place; public string Job = ""; public bool Seen, Told; public DateTime? HungSince; public DateTime Last = DateTime.UtcNow; public List<DateTime> Restarts = new(); public DateTime? SilentSince; public uint Pid; }
    static string NameOf(long id) { var a = AccountStore.All().FirstOrDefault(x => x.UserId == id); return a == null ? "Roblox" : a.Display != "" ? a.Display : a.Name; }
    static readonly object mu = new();
    static readonly Dictionary<long, Track> tracked = new();
    static readonly Dictionary<long, DateTime> refreshTried = new();
    static bool started;
    // a handle on each tracked Roblox, held while it runs, so how it ended can be read afterwards (its exit code);
    // and the ones Rhyolite itself closed (power button, Telegram /close, Recover...)
    static readonly Dictionary<uint, Process> handles = new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, long> startedAt = new(); // Mac: when each one started (for its crash report)
    static readonly Dictionary<uint, DateTime> closedByUs = new();
    /// it really crashed: ended with a Windows error code (0xC0000005 and friends). Closing it, the power button,
    /// Close all or Task Manager end it with 0 / 1, which isn't a crash (RobloxCrashHandler, which this used to go by,
    /// runs next to every Roblox all the time, so every close looked like a crash and got relaunched)
    static bool Crashed(uint pid, out string how) {
        how = "";
        bool ours; lock (closedByUs) ours = closedByUs.Remove(pid);
        if (OperatingSystem.IsMacOS()) {
            // no exit code to read for another app on a Mac: macOS's crash report says it crashed (quitting it yourself writes none)
            startedAt.TryRemove(pid, out var st);
            if (ours || !MacWindows.CrashReport(st)) return false;
            how = "crashed"; return true;
        }
        if (!handles.Remove(pid, out var pr)) return false;
        if (ours) { pr.Dispose(); return false; }
        try { if (!pr.HasExited) return false; var code = unchecked((uint)pr.ExitCode); how = $"crashed (code 0x{code:X8})"; return code >= 0xC0000000; }
        catch { return false; } finally { pr.Dispose(); }
    }

    /* ---------- sign in again by itself ---------- */
    static readonly Dictionary<long, DateTime> resigned = new();
    static readonly SemaphoreSlim oneAtATime = new(1);
    /// an expired login with a saved password: the sign-in window opens and fills it in (once an hour at most per
    /// account; a captcha or 2-step code still has to be done in that window)
    static async Task Resign(long id) {
        if (!AccountSettings.Get().AutoResign) return;
        lock (resigned) { if (resigned.TryGetValue(id, out var at) && DateTime.UtcNow - at < TimeSpan.FromHours(1)) return; resigned[id] = DateTime.UtcNow; }
        var a = AccountStore.All().FirstOrDefault(x => x.UserId == id); var pw = Keychain.Get(id);
        if (a == null || pw == null) return;
        await oneAtATime.WaitAsync();
        try {
            if (!AccountStore.All().Any(x => x.UserId == id && x.Expired)) return; // fixed meanwhile
            Notify("Signing in again", $"{a.Name}'s login expired: signing in again with the saved password. If Roblox shows a check, finish it in the window that opened.");
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await AccountLauncher.SignIn(_ => { }, cts.Token, a.Name, pw);
            Notify("Signed in again", $"{a.Name} is signed in again.");
        } catch (Exception e) { Notify("Couldn't sign in again", $"{a.Name}: {(e is OperationCanceledException ? "nobody finished the check in time" : e.Message)}. Sign in yourself in Accounts."); }
        finally { oneAtATime.Release(); }
    }

    public static void Notify(string title, string text) => Dispatcher.UIThread.Post(() => UI.Notifications.Notify(title, text));

    public static void Start() {
        if (started) return; started = true;
        Manager.Killed += pid => { lock (closedByUs) { closedByUs[pid] = DateTime.UtcNow; foreach (var k in closedByUs.Where(kv => (DateTime.UtcNow - kv.Value).TotalMinutes > 5).Select(kv => kv.Key).ToList()) closedByUs.Remove(k); } };
        AccountStore.Saved += () => { if (AccountSettings.Get() is { AutoBackup: true, BackupMode: "change" }) ChangedSoon(); };
        _ = Task.Run(async () => { while (true) { try { await Watch(); } catch { } await Task.Delay(4000); } });
        AccountStore.ExpiredNow += id => _ = Resign(id);
        AccountApi.StartLoop();
        if (OperatingSystem.IsWindows()) new Thread(ResizeLoop) { IsBackground = true, Name = "RobloxResize" }.Start();
        if (OperatingSystem.IsMacOS()) new Thread(MacResize.Loop) { IsBackground = true, Name = "RobloxResize" }.Start();
        _ = Task.Run(async () => { await Task.Delay(20000); while (true) { try { await RefreshLoop(); } catch { } await Task.Delay(TimeSpan.FromMinutes(5)); } });
        _ = Task.Run(async () => { await Task.Delay(60000); while (true) { try { if (AccountSettings.Get() is { AutoBackup: true, BackupMode: "timer" }) Backup(); } catch { } await Task.Delay(TimeSpan.FromMinutes(10)); } });
    }

    /* ---------- recover / sizes / the login box ---------- */
    /// called by the launcher once Roblox was started as this account
    public static void Launched(SavedAccount a, long place, string job) {
        lock (mu) tracked[a.UserId] = new Track { UserId = a.UserId, Place = place, Job = job, Restarts = tracked.TryGetValue(a.UserId, out var o) ? o.Restarts : new() };
        if (OperatingSystem.IsWindows()) _ = Task.Run(() => WatchLoginBox(a));
    }

    /// Roblox's own "Authentication Failed" box (Error Code 403). It means the Roblox app couldn't use the sign-in
    /// ticket, which is not always the account's login ending: the login is checked again before calling it expired.
    /// When the login is still fine, the Roblox app on this PC is what refused (usually its own saved login, often an
    /// old or moderated account): that saved login is moved aside so the next launch signs in cleanly.
    static async Task WatchLoginBox(SavedAccount a) {
        for (int i = 0; i < 30; i++) {
            await Task.Delay(1000);
            var box = Win32.All(h => Win32.IsWindowVisible(h) && Win32.TextOf(h) == "Authentication Failed").FirstOrDefault();
            if (box == IntPtr.Zero) continue;
            PostMessageW(box, 0x0010, IntPtr.Zero, IntPtr.Zero); // close the box
            lock (mu) tracked.Remove(a.UserId);
            var name = a.Display != "" ? a.Display : a.Name;
            int st = 0;
            try { var cookie = AccountStore.Cookie(a); if (cookie != null) (st, _) = await AccountLauncher.Check(cookie); } catch { }
            if (st == 401) {
                AccountStore.SetExpired(a.UserId, true);
                Notify("Login expired (E401)", $"{name}'s Roblox login ended. Open Accounts and press Sign in again.");
                Dispatcher.UIThread.Post(() => UI.MainWindow.I?.Toast($"{name}: login expired (E401). Sign in again"));
                return;
            }
            await Task.Delay(2500); // the refused Roblox closes once its box is gone
            var moved = ClearRobloxSavedLogin();
            Notify("Roblox couldn't sign in (E403)", moved
                ? $"{name}'s login is fine: the Roblox app on this PC refused the sign-in. Rhyolite cleared Roblox's own saved login, so launch {name} again."
                : $"{name}'s login is fine: the Roblox app on this PC refused the sign-in. Close every Roblox, then launch {name} again. If it keeps happening, turn off any VPN and check the PC's clock.");
            Dispatcher.UIThread.Post(() => UI.MainWindow.I?.Toast($"{name}: Roblox couldn't sign in (E403). Launch again"));
            return;
        }
    }

    /// Moves the Roblox app's own saved login (%LOCALAPPDATA%\Roblox\LocalStorage\RobloxCookies.dat) aside, keeping
    /// it as RobloxCookies.dat.bak. A stale one there (another or a moderated account) makes Roblox refuse launch
    /// tickets with 403. Only while no Roblox is running. Returns whether it moved it.
    static bool ClearRobloxSavedLogin() {
        if (!OperatingSystem.IsWindows()) return false;
        try {
            if (Process.GetProcessesByName("RobloxPlayerBeta").Length > 0) return false;
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "LocalStorage");
            var f = Path.Combine(dir, "RobloxCookies.dat");
            if (!File.Exists(f)) return false;
            File.Move(f, f + ".bak", overwrite: true);
            return true;
        } catch { return false; }
    }

    static async Task Watch() {
        var s = AccountSettings.Get();
        var procs = Manager.List();
        History.Seen(procs);
        if (!s.Recover) return;
        // a saved account's Roblox opened some other way (Roblox's website, its own app) is looked after too
        var saved = AccountStore.All().Select(a => a.UserId).ToHashSet();
        lock (mu) foreach (var p in procs)
            if (p.UserId != 0 && saved.Contains(p.UserId) && !tracked.ContainsKey(p.UserId))
                tracked[p.UserId] = new Track { UserId = p.UserId, Place = p.PlaceId, Seen = true };
        List<Track> list; lock (mu) list = tracked.Values.ToList();
        foreach (var t in list) {
            var p = procs.FirstOrDefault(x => x.UserId == t.UserId);
            if (p != null) {
                t.Seen = true; t.Last = DateTime.UtcNow; t.Pid = p.Pid;
                if (OperatingSystem.IsWindows() && !handles.ContainsKey(p.Pid)) try { var pr = Process.GetProcessById((int)p.Pid); _ = pr.HasExited; handles[p.Pid] = pr; } catch { }
                if (OperatingSystem.IsMacOS()) startedAt[p.Pid] = p.Started;
                if (p.PlaceId != 0) t.Place = p.PlaceId; // the game it is in now (teleports count)
                // asked the bridge still in it to teleport back by itself (no closing it at all): waiting to see
                // whether that actually landed (its own connection drops at almost the same moment as a kick, so
                // this often silently can't; falls back to closing and starting it again when it doesn't pan out)
                var d = Disconnect.Check(p.Pid);
                if (t.SilentSince is { } since) {
                    var waited = (DateTime.UtcNow - since).TotalSeconds;
                    if (waited >= 3 && p.PlaceId != 0) { t.SilentSince = null; History.Add(t.UserId, "rejoin", "teleported back through the bridge", t.Place); } // back in a game by itself
                    else if (waited > (Disconnect.Hopping(p.Pid, 0) ? 60 : 12)) { // (still on its way there: given longer)
                        t.SilentSince = null; Manager.Kill(p.Pid); await Relaunch(t, "didn't rejoin by itself in time"); }
                    continue;
                }
                // disconnected / kicked / lost connection (Roblox's own log says so; no bridge needed to notice it)
                // moved to another server since it was launched: the one it was launched into isn't where to put it back
                if (t.Job != "" && Disconnect.Job(p.Pid) is { Length: > 0 } nowIn && !nowIn.Equals(t.Job, StringComparison.OrdinalIgnoreCase)) t.Job = "";
                if (d is { } dc && t.Place != 0) {
                    var name = NameOf(t.UserId);
                    if (dc.final) {
                        if (!t.Told) { t.Told = true; History.Add(t.UserId, "kick", dc.why + " (not rejoined)", t.Place, p.Pid); Notify("Kicked", $"{name}\nReason: {dc.why}\nNot rejoining this one: rejoin yourself when you want."); }
                    } else {
                        Notify("Kicked", $"{name}\nReason: {dc.why}\nRejoining now.");
                        History.Add(t.UserId, "kick", dc.why, t.Place, p.Pid);
                        Disconnect.Forget(p.Pid);
                        if (Rejoin.TrySilent(p.Pid, t.Place, t.Job)) { t.SilentSince = DateTime.UtcNow; continue; }
                        Manager.Kill(p.Pid);
                        await Relaunch(t, dc.why);
                        continue;
                    }
                }
                var h = OperatingSystem.IsWindows() ? Win32.RobloxWindow(p.Pid) : IntPtr.Zero;
                bool hung = OperatingSystem.IsMacOS() ? p.HasWindow && MacWindows.Hung(p.Pid) : h != IntPtr.Zero && IsHungAppWindow(h);
                if (hung && !Disconnect.Hopping(p.Pid)) { // (a window that freezes while the next server loads isn't stuck)
                    t.HungSince ??= DateTime.UtcNow;
                    if ((DateTime.UtcNow - t.HungSince.Value).TotalSeconds >= Math.Max(10, s.RecoverAfter)) { History.Add(t.UserId, "frozen", "stopped responding", t.Place, p.Pid); Manager.Kill(p.Pid); await Relaunch(t, "stopped responding"); }
                } else t.HungSince = null;
            } else if (t.Seen) {
                if (Crashed(t.Pid, out var how)) { History.Add(t.UserId, "crash", how, t.Place, t.Pid); await Relaunch(t, how); }
                else lock (mu) tracked.Remove(t.UserId); // closed on purpose: not ours to bring back
            } else if ((DateTime.UtcNow - t.Last).TotalMinutes > 3) lock (mu) tracked.Remove(t.UserId); // never showed up
        }
    }

    static async Task Relaunch(Track t, string why) {
        t.Seen = false; t.Told = false; t.HungSince = null; t.Last = DateTime.UtcNow;
        t.Restarts.RemoveAll(x => (DateTime.UtcNow - x).TotalMinutes > 10);
        var a = AccountStore.All().FirstOrDefault(x => x.UserId == t.UserId); if (a == null) { lock (mu) tracked.Remove(t.UserId); return; }
        var name = a.Display != "" ? a.Display : a.Name;
        if (t.Restarts.Count >= 3) { lock (mu) tracked.Remove(t.UserId); Notify("Recover stopped", $"{name}'s Roblox kept failing, not relaunching it again."); return; }
        t.Restarts.Add(DateTime.UtcNow);
        await Task.Delay(3000);
        try { await AccountLauncher.Start(a, t.Place, t.Job); History.Add(t.UserId, "rejoin", why, t.Place); Notify("Roblox recovered", $"{name} was started again in the same game.\nWhy: {char.ToUpper(why[0]) + why[1..]}"); }
        catch (Exception e) { Notify("Couldn't recover Roblox", $"{name}: {e.Message}"); lock (mu) tracked.Remove(t.UserId); }
    }

    /* ---------- drag Roblox's window as small as you like ---------- */
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    static HashSet<uint> robloxPids = new(); static DateTime pidsAt;
    static bool IsRoblox(IntPtr h) {
        if (Win32.ClassOf(h) != "WINDOWSCLIENT") return false;
        if ((DateTime.UtcNow - pidsAt).TotalSeconds > 2) { try { robloxPids = Procs.Os.List().Select(r => r.Pid).ToHashSet(); } catch { } pidsAt = DateTime.UtcNow; }
        return robloxPids.Contains(Win32.Pid(h));
    }
    /// Roblox stops the window at its own minimum size while it is dragged. While the left button is held on its edge,
    /// this follows the mouse itself, so the window can go as small as wanted. (Only active with "Unlock window size" on.)
    static void ResizeLoop() {
        bool down = false; IntPtr hw = IntPtr.Zero; Win32.Rect start = default; Pt c0 = default; int hit = 0;
        while (true) {
            try {
                if (!AccountSettings.Get().UnlockSize) { down = false; hw = IntPtr.Zero; Thread.Sleep(500); continue; }
                bool left = (GetAsyncKeyState(0x01) & 0x8000) != 0;
                if (left && !down) {
                    down = true; hw = IntPtr.Zero;
                    var fg = GetForegroundWindow();
                    if (fg != IntPtr.Zero && IsRoblox(fg)) {
                        GetCursorPos(out c0);
                        hit = (int)SendMessageW(fg, 0x0084, IntPtr.Zero, (IntPtr)(((c0.Y & 0xFFFF) << 16) | (c0.X & 0xFFFF))); // what is under the mouse: 10..17 are the window's edges
                        if (hit is >= 10 and <= 17) { hw = fg; Win32.GetWindowRect(hw, out start); }
                    }
                } else if (!left) { down = false; hw = IntPtr.Zero; }
                if (down && hw != IntPtr.Zero) {
                    GetCursorPos(out var c); int dx = c.X - c0.X, dy = c.Y - c0.Y;
                    int L = start.L, T = start.T, R = start.R, B = start.B; const int minW = 80, minH = 30;
                    if (hit is 10 or 13 or 16) L = Math.Min(start.L + dx, R - minW);
                    if (hit is 11 or 14 or 17) R = Math.Max(start.R + dx, L + minW);
                    if (hit is 12 or 13 or 14) T = Math.Min(start.T + dy, B - minH);
                    if (hit is 15 or 16 or 17) B = Math.Max(start.B + dy, T + minH);
                    Win32.GetWindowRect(hw, out var now);
                    // only when Roblox is holding it bigger than the mouse says: in normal sizes Windows does it itself
                    if (now.R - now.L > R - L + 1 || now.B - now.T > B - T + 1) SetWindowPos(hw, IntPtr.Zero, L, T, R - L, B - T, 0x0004 | 0x0010);
                    Thread.Sleep(6);
                } else Thread.Sleep(25);
            } catch { Thread.Sleep(200); }
        }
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
