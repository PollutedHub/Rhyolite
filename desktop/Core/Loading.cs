using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// RhyoliteLoader's loading screen over Roblox's (Windows): it follows Roblox from starting, to
/// joining the server, to the game loading, reading Roblox's log as it's written. It's finished
/// when the bridge says so, when Roblox's own loading screen has gone (a quick look at its window),
/// or after a while at the latest.
public static class Loading {
    public sealed class State {
        public uint Pid; public int Step; public string Stage = "Starting Roblox"; public long Place;
        public long Since, StepAt, Loaded;
        public DateTime Begun, DoneAt, LeftAt;
        public void To(int step, string stage) { Step = step; Stage = stage; StepAt = Now; }
        public void Finish(string stage) { if (Loaded == 0) { Note($"done: {stage} (Roblox {Pid}, after {(DateTime.UtcNow - Begun).TotalSeconds:0}s)"); Step = 3; Stage = stage; DoneAt = DateTime.UtcNow; Loaded = Now; } }
        public bool WaitingFor(uint pid) => Loaded == 0 && (Pid == pid || Pid == 0);
        public State Copy() => (State)MemberwiseClone();
    }
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static readonly object mu = new();
    static State? active; static bool skipped, ticked;
    static readonly Dictionary<uint, (string path, long offset, string rest)> tails = new();
    static readonly HashSet<uint> seen = new(), noLog = new();
    static readonly Dictionary<long, DateTime> bridgeLoaded = new();

    /// the cover window (the window side sets these): show over a Roblox (0 = no window yet), hide
    public static Action<uint>? Show; public static Action? Hide;

    static readonly Regex JoinLine = new(@"! Joining game '[^']*' place (\d+)");
    static readonly string[] Joined = ["serverId:", "Connection accepted", "UDMUX Address"];
    static readonly string[] Left = ["Time to disconnect replication data", "leaveUGCGame"];

    static string lastNote = "";
    public static void Note(string line) {
        lock (mu) { if (line == lastNote) return; lastNote = line; }
        try {
            var path = Paths.File("cover.log");
            if (File.Exists(path) && new FileInfo(path).Length > 256 << 10) File.Move(path, path + ".old", true);
            File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\n");
        } catch { }
    }

    /// A WebClient Rhyolite just started (not headless): the loading screen covers its window until the game is
    /// playable. The WebClient says how far it's got (its status file), so no log reading or picture checks.
    public static void WebClientStarted(uint pid, long place) {
        if (!OperatingSystem.IsWindows() || !Launch.Cached().Cover) return;
        lock (mu) { active = new State { Pid = pid, Place = place, Since = Now, StepAt = Now, Begun = DateTime.UtcNow, Stage = "Starting the WebClient" }; skipped = false; seen.Add(pid); webInGame = default; }
        Note($"WebClient {pid} (place {place}): loading screen up");
    }
    static DateTime webInGame;
    static void TickWebClient(State a) {
        var run = WebClient.Of(a.Pid);
        if (run == null) return; // closed: the alive check below finishes it
        switch (run.State) {
            case "loading": if (a.Step < 1) a.To(1, "Joining the server"); break;
            case "joined": if (a.Step < 2) a.To(2, "Loading the game"); break;
            case "in-game":
                if (a.Step < 2) a.To(2, "Loading the game");
                if (webInGame == default) webInGame = DateTime.UtcNow;
                // the page's loading screen has gone; the world can still take a few seconds of very slow frames
                if (run.Fps >= 8 || DateTime.UtcNow - webInGame > TimeSpan.FromSeconds(45)) { a.Finish("Ready"); webInGame = default; }
                break;
            case "join-failed": a.Finish("Couldn't join"); break;
            case "left": a.Finish("Left the game"); break;
        }
    }

    public static (State? st, bool skipped) Current { get { lock (mu) return (active?.Copy(), skipped); } }
    public static void Skip() { lock (mu) skipped = true; }

    public static void Start() {
        if (!OperatingSystem.IsWindows() && !Procs.Fake) return;
        Launch.Launching += place => {
            if (!Launch.Cached().Cover) { Note($"launch (place {place}): loading screen is switched off"); return; }
            Note($"launch (place {place}): loading screen up");
            lock (mu) { active = new State { Place = place, Since = Now, StepAt = Now, Begun = DateTime.UtcNow }; skipped = false; }
        };
        Hub.Instance.FromBridge += (d, m) => {
            if (m.Str("type") == "loaded" && !d.Remote) lock (mu) bridgeLoaded[m.Long("place") is var p && p != 0 ? p : d.Place] = DateTime.UtcNow;
        };
        new Thread(() => { while (true) { Thread.Sleep(200); try { Loop(); } catch { } } }) { IsBackground = true, Name = "loading" }.Start();
    }

    static void Loop() {
        var s = Launch.Cached();
        if (!s.Cover && !s.NoTray) { Hide?.Invoke(); return; }
        var starts = Procs.Starts();
        if (s.NoTray && OperatingSystem.IsWindows()) TrayCheck(starts);
        if (!s.Cover) { Hide?.Invoke(); return; }
        Tick(starts);
        CheckLoaded();
        uint pid; bool on;
        lock (mu) {
            on = active != null && !skipped && !(active.Loaded != 0 && DateTime.UtcNow - active.DoneAt > TimeSpan.FromMilliseconds(900));
            pid = active?.Pid ?? 0;
        }
        if (on) Show?.Invoke(pid); else Hide?.Invoke();
    }

    static IEnumerable<string> ReadNew(uint pid) {
        var (path, offset, rest) = tails[pid];
        try {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length < offset) { offset = 0; rest = ""; } // started over
            if (f.Length - offset > 8 << 20) { offset = f.Length - (8 << 20); rest = ""; }
            f.Seek(offset, SeekOrigin.Begin);
            var buf = new byte[f.Length - offset]; int n = f.Read(buf);
            offset += n;
            var lines = (rest + Encoding.UTF8.GetString(buf, 0, n)).Split('\n');
            tails[pid] = (path, offset, lines[^1]);
            return lines[..^1];
        } catch { return []; }
    }

    static void Tick(Dictionary<uint, long> starts) {
        lock (mu) {
            var now = DateTime.UtcNow;
            foreach (var (pid, started) in starts) {
                if (Procs.IsWebClient(pid)) { seen.Add(pid); continue; } // WebClients: WebClientStarted, not their process appearing
                if (!seen.Add(pid)) continue;
                if (!ticked || now - DateTimeOffset.FromUnixTimeMilliseconds(started).UtcDateTime > TimeSpan.FromSeconds(20)) continue;
                Note($"new Roblox process {pid}");
                if (active is { Loaded: 0, Pid: 0 }) active.Pid = pid; // the app's launch: this is its Roblox
                else if (active == null || active.Loaded != 0) { active = new State { Pid = pid, Since = Now, StepAt = Now, Begun = now }; skipped = false; }
            }
            seen.RemoveWhere(p => !starts.ContainsKey(p));
            ticked = true;
            foreach (var (pid, started) in starts) {
                if (Procs.IsWebClient(pid)) continue; // no Roblox log: its status file says how it's doing
                if (!tails.ContainsKey(pid)) {
                    var path = Accounts.LogFor(pid, started);
                    if (path == "") { if (noLog.Add(pid)) Note($"no log found yet for Roblox {pid}"); continue; }
                    Note($"reading {Path.GetFileName(path)} for Roblox {pid}");
                    long off = 0;
                    if (now - DateTimeOffset.FromUnixTimeMilliseconds(started).UtcDateTime > TimeSpan.FromSeconds(30)) try { off = new FileInfo(path).Length; } catch { }
                    tails[pid] = (path, off, "");
                }
                foreach (var line in ReadNew(pid)) {
                    var m = JoinLine.Match(line);
                    if (m.Success) {
                        long place = long.Parse(m.Groups[1].Value);
                        Note($"Roblox {pid} joining place {place}");
                        if (active != null && active.WaitingFor(pid)) { active.Pid = pid; active.Place = place; active.LeftAt = default; active.To(1, "Joining the server"); }
                        else { active = new State { Pid = pid, Step = 1, Stage = "Joining the server", Place = place, Since = Now, StepAt = Now, Begun = now }; skipped = false; }
                        continue;
                    }
                    var st = active;
                    if (st == null || st.Pid != pid || st.Loaded != 0) continue;
                    if (Left.Any(line.Contains) && st.Step >= 1 && Now - st.StepAt > 4000) { if (st.LeftAt == default) { st.LeftAt = now; Note($"Roblox {pid} left a server; waiting to see if it joins another"); } }
                    else if (st.Step == 1 && Joined.Any(line.Contains)) st.To(2, "Loading the game");
                }
            }
            foreach (var pid in tails.Keys.Where(k => !starts.ContainsKey(k)).ToList()) tails.Remove(pid);
            if (active is { Loaded: 0 } wa && wa.Pid != 0 && Procs.IsWebClient(wa.Pid)) TickWebClient(wa);
            if (active is { Loaded: 0 } a) {
                bool alive = starts.ContainsKey(a.Pid);
                if (a.Pid == 0 && now - a.Begun > TimeSpan.FromSeconds(45)) a.Finish("Roblox didn't start");
                else if (a.Pid != 0 && !alive) a.Finish("Closed");
                else if (a.LeftAt != default && now - a.LeftAt > TimeSpan.FromSeconds(12)) a.Finish("Left the game");
                else if (a.Step == 0 && now - a.Begun > TimeSpan.FromSeconds(90)) a.Finish("Ready"); // opened, but not joining a game
                else if (a.Step >= 1 && Now - a.Since > 180_000) a.Finish("Ready");                    // never saw it finish: don't cover Roblox forever
            }
        }
    }

    static DateTime checkAt; static int inGame, noImage;
    static void CheckLoaded() {
        uint pid; long place, stepAt, since;
        lock (mu) {
            if (active is not { Loaded: 0 } st || st.Step < 1 || Procs.IsWebClient(st.Pid)) { inGame = 0; return; }
            (pid, place, stepAt, since) = (st.Pid, st.Place, st.StepAt, st.Since);
            if (bridgeLoaded.TryGetValue(place, out var said) && said > DateTimeOffset.FromUnixTimeMilliseconds(since).UtcDateTime) { Note("finished: the bridge says the game has loaded"); st.Finish("Ready"); inGame = 0; return; }
        }
        // a bridge that's in this game and still loading says when it's done
        if (Hub.Instance.Devices.Any(d => (d.Place == place || d.Place == 0) && !d.Remote && !d.Loaded && AtLeast(d.Bridge, 1, 16))) { inGame = 0; return; }
        if (Now - stepAt < 3000 || DateTime.UtcNow - checkAt < TimeSpan.FromMilliseconds(450)) return;
        checkAt = DateTime.UtcNow;
        var (loaded, known) = LooksLoaded(pid);
        if (!known) { if (++noImage == 6) Note("can't see Roblox's window (it may be minimised or capturing isn't allowed); waiting for the bridge or 3 minutes"); return; }
        noImage = 0;
        if (!loaded) { inGame = 0; return; }
        if (++inGame >= 2) lock (mu) if (active is { Loaded: 0 } st && st.Pid == pid) { Note("finished: Roblox's loading screen has gone"); st.Finish("Ready"); inGame = 0; }
    }
    static bool AtLeast(string v, int major, int minor) { var p = (v ?? "").Split('.'); int a = p.Length > 0 && int.TryParse(p[0], out var x) ? x : 0, b = p.Length > 1 && int.TryParse(p[1], out var y) ? y : 0; return a > major || (a == major && b >= minor); }

    /* ---------- looking at Roblox's window: in game, its picture has detail along the top and bottom ---------- */
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BitmapInfo bi, uint usage);
    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPels, YPels; public uint ClrUsed, ClrImportant; public uint Colors; }

    static (bool loaded, bool known) LooksLoaded(uint pid) {
        if (!OperatingSystem.IsWindows()) return (false, false);
        var h = Win32.RobloxWindow(pid);
        if (h == IntPtr.Zero || Win32.IsIconic(h)) return (false, false);
        GetClientRect(h, out var r); int w = r.R - r.L, hh = r.B - r.T;
        if (w < 100 || hh < 100) return (false, false);
        var dc = GetDC(h); if (dc == IntPtr.Zero) return (false, false);
        try {
            var mem = CreateCompatibleDC(dc); var bmp = CreateCompatibleBitmap(dc, w, hh);
            try {
                var old = SelectObject(mem, bmp);
                bool done = PrintWindow(h, mem, 1 | 2); // client only, full content
                SelectObject(mem, old);
                if (!done) return (false, false);
                var bi = new BitmapInfo { Size = 40, Width = w, Height = -hh, Planes = 1, BitCount = 32 };
                var pix = new byte[w * hh * 4];
                if (GetDIBits(mem, bmp, 0, (uint)hh, pix, ref bi, 0) == 0) return (false, false);
                return Look(pix, w, hh);
            } finally { DeleteObject(bmp); DeleteDC(mem); }
        } finally { ReleaseDC(h, dc); }
    }
    static (bool, bool) Look(byte[] pix, int w, int h) {
        int Lum(int x, int y) { int i = (y * w + x) * 4; return (pix[i] + pix[i + 1] * 5 + pix[i + 2] * 2) / 8; }
        int lo = 255, hi = 0;
        for (int y = 0; y < h; y += 16) for (int x = 0; x < w; x += 16) { int l = Lum(x, y); lo = Math.Min(lo, l); hi = Math.Max(hi, l); }
        if (hi - lo < 10) return (false, false); // blank: capturing doesn't work for this window
        int edges = 0, left = w * 15 / 1000 + 1, right = w - w * 15 / 1000 - 2;
        for (int y = 1; y < h - 1; y += 2) {
            if (y > h * 14 / 100 && y < h * 86 / 100) continue;
            for (int x = left; x < right; x += 2) {
                int c = Lum(x, y);
                if (Math.Abs(c - Lum(x + 1, y)) > 45 || Math.Abs(c - Lum(x, y + 1)) > 45) edges++;
            }
        }
        return (edges >= 40, true);
    }

    /* ---------- close Roblox fully when its window is closed (no tray) ---------- */
    static readonly Dictionary<uint, (bool had, DateTime goneAt)> tray = new();
    static void TrayCheck(Dictionary<uint, long> starts) {
        foreach (var pid in starts.Keys) {
            if (Manager.IsHeadless(pid)) continue; // hidden on purpose
            tray.TryGetValue(pid, out var st);
            bool open = Win32.All(h => Win32.Pid(h) == pid && Win32.IsWindowVisible(h)).Any(h => { Win32.GetWindowRect(h, out var r); return Win32.IsIconic(h) || (r.R - r.L > 200 && r.B - r.T > 150); });
            if (open) tray[pid] = (true, default);
            else if (st.had && st.goneAt == default) tray[pid] = (true, DateTime.UtcNow);
            else if (st.had && DateTime.UtcNow - st.goneAt > TimeSpan.FromSeconds(3)) { try { Manager.Kill(pid); } catch { } tray.Remove(pid); }
        }
        foreach (var pid in tray.Keys.Where(k => !starts.ContainsKey(k)).ToList()) tray.Remove(pid);
    }

    /* ---------- the game's picture behind the loading screen ---------- */
    static readonly Dictionary<long, string> thumbs = new(); static readonly HashSet<long> asked = new();
    public static string Thumb(long place) {
        lock (thumbs) {
            if (thumbs.TryGetValue(place, out var u)) return u;
            if (place == 0 || !asked.Add(place)) return "";
        }
        Task.Run(async () => {
            try {
                var uni = await RobloxWeb.PlaceToUniverse(place); if (uni == 0) return;
                var b = await RobloxWeb.Get($"https://thumbnails.roblox.com/v1/games/multiget/thumbnails?universeIds={uni}&countPerUniverse=1&size=768x432&format=Png&isCircular=false");
                foreach (var d in b.Arr("data").OfType<System.Text.Json.Nodes.JsonObject>())
                    foreach (var t in d.Arr("thumbnails").OfType<System.Text.Json.Nodes.JsonObject>())
                        if (t.Str("state") == "Completed" && t.Str("imageUrl") != "") { lock (thumbs) thumbs[place] = t.Str("imageUrl"); return; }
            } catch { }
        });
        return "";
    }
}
