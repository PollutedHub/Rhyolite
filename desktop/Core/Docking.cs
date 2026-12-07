using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace Rhyolite.Core;

/// Instances (Windows): Roblox's own windows placed inside the app's page. Each one loses its title
/// bar and taskbar button, sits exactly over its tile (following the app as it moves), is cut to
/// the part you can see, and gets holes where the app's pop-ups are. Undocked, everything is put
/// back as it was.
public static class Docking {
    [DllImport("user32")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool AttachThreadInput(uint attach, uint to, bool on);

    /// Making the app's window a Roblox window's owner joins their input queues (Windows does that for windows of
    /// different programs tied together): then a slow Roblox (15 FPS, busy) held up every click, key and repaint of
    /// the app too. They're un-joined straight after, so the app stays quick whatever the Robloxes are doing.
    static void Unjoin(IntPtr roblox) => UnjoinWindows(roblox, AppWindow);
    /// un-joins the input queues of two windows' threads (any of the app's windows and a Roblox window)
    public static void UnjoinWindows(IntPtr a, IntPtr b) {
        if (!OperatingSystem.IsWindows() || a == IntPtr.Zero || b == IntPtr.Zero) return;
        try {
            uint rt = GetWindowThreadProcessId(a, out _), at = GetWindowThreadProcessId(b, out _);
            if (rt == 0 || at == 0 || rt == at) return;
            AttachThreadInput(rt, at, false); AttachThreadInput(at, rt, false);
        } catch { }
    }
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    /// the window just above the app's (a Roblox placed after it sits directly above the app; zero: the app is on top)
    static IntPtr AboveApp() => GetWindow(AppWindow, 3 /* GW_HWNDPREV */);
    /// this Roblox window is somewhere above the app's window in the Z order (so it's visible over its tile)
    static bool IsAboveApp(IntPtr hw) {
        int n = 0;
        for (var x = AboveApp(); x != IntPtr.Zero && n < 400; x = GetWindow(x, 3), n++) if (x == hw) return true;
        return false;
    }
    /// a Roblox window that stopped answering (loading, frozen): only calls that can't wait on it are made (rechecked now and then)
    static readonly Dictionary<IntPtr, (bool hung, DateTime until)> answering = new();
    static bool Busy(IntPtr h) {
        lock (answering) if (answering.TryGetValue(h, out var a) && DateTime.UtcNow < a.until) return a.hung;
        bool hung = !Answers(h);
        lock (answering) answering[h] = (hung, DateTime.UtcNow.AddMilliseconds(hung ? 1500 : 1000));
        return hung;
    }
    /// pulls the docked Roblox back above the app's window (it can end up behind it, showing "Placing the Roblox window")
    public static bool Owned => Data.Options.Bool("dockOwned");
    /// the app came to the front: its docked Robloxes go straight back above it (without waiting on any of them)
    public static void AppActivated() {
        if (!OperatingSystem.IsWindows() || Owned) return;
        List<IntPtr> hs; lock (mu) hs = docked.Values.Select(d => (IntPtr)d.Hwnd).ToList();
        if (hs.Count == 0) return;
        ThreadPool.QueueUserWorkItem(_ => { foreach (var h in hs) try { Raise(h); } catch { } wake.Set(); });
    }
    /// the docked Roblox window lowest in the Z order (the app's window goes just under it when it comes to the front,
    /// so the Robloxes never drop behind it: that showed the black tiles for a moment on clicking off a Roblox)
    public static IntPtr LowestDocked() {
        if (!OperatingSystem.IsWindows() || Owned) return IntPtr.Zero;
        HashSet<IntPtr> hs; lock (mu) hs = docked.Values.Where(d => d.Offset != null).Select(d => (IntPtr)d.Hwnd).ToHashSet();
        if (hs.Count == 0) return IntPtr.Zero;
        IntPtr low = IntPtr.Zero; int n = 0, seen = 0;
        for (var x = GetTopWindow(IntPtr.Zero); x != IntPtr.Zero && n < 3000; x = GetWindow(x, 2 /* GW_HWNDNEXT */), n++)
            if (hs.Contains(x)) { low = x; if (++seen == hs.Count) break; }
        return low;
    }
    [DllImport("user32")] static extern IntPtr GetTopWindow(IntPtr h);
    static void Raise(IntPtr hw) => SetWindowPos(hw, AboveApp(), 0, 0, 0, 0, NoMove | NoSize | NoActivate | NoOwnerZ | Async);
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Pt p);
    [DllImport("user32")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32")] static extern int CombineRgn(IntPtr dst, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32")] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint crKey, byte alpha, uint flags);
    const uint LwaAlpha = 0x2;
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    /// a Roblox that's still loading can stop answering for a while; taking it then would freeze whoever waits on it
    static bool Answers(IntPtr h) => SendMessageTimeoutW(h, 0, IntPtr.Zero, IntPtr.Zero, 0x2 /* abort if hung */, 250, out _) != IntPtr.Zero;
    static readonly Dictionary<uint, DateTime> nextLook = new(); // when to look for a window that isn't there yet
    static readonly HashSet<uint> taking = new();

    const long WsCaption = 0x00C00000, WsThickFrame = 0x00040000, WsMaximize = 0x01000000, WsPopup = 0x80000000;
    const long WsExToolWindow = 0x80, WsExAppWindow = 0x40000, WsExLayered = 0x80000;
    const int GwlStyle = -16, GwlExStyle = -20;
    const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10, FrameChanged = 0x20, NoOwnerZ = 0x200, Async = 0x4000;
    const int GwlpOwner = -8;
    static readonly IntPtr Topmost = new(-1), NotTopmost = new(-2);

    public struct R { [JsonPropertyName("L")] public int L { get; set; } [JsonPropertyName("T")] public int T { get; set; } [JsonPropertyName("R")] public int Rt { get; set; } [JsonPropertyName("B")] public int B { get; set; } }
    sealed class Docked {
        [JsonPropertyName("hwnd")] public long Hwnd { get; set; }
        [JsonPropertyName("style")] public long Style { get; set; }
        [JsonPropertyName("ex")] public long Ex { get; set; }
        [JsonPropertyName("rect")] public R Rect { get; set; }
        [JsonPropertyName("wasMax")] public bool WasMax { get; set; }
        [JsonIgnore] public (int x, int y, int w, int h) Last = (int.MinValue, 0, 0, 0);
        [JsonIgnore] public string Region = "";
        [JsonIgnore] public (int x, int y)? Offset; // where it sits in the app (client pixels), while shown
        [JsonIgnore] public DateTime Placed;          // when it was last told where to go
        [JsonIgnore] public DateTime Unjoined;        // when its input queue was last un-joined from the app's
        [JsonIgnore] public int Tries;                // times it's been placed again for the same spot (a Roblox at its minimum size never fits: stop then)
        [JsonIgnore] public DateTime ZChecked;        // when it was last checked to be above the app
        [JsonIgnore] public bool Hidden;              // faded out (see Tick): so it isn't set again every round
    }

    /// what the Instances page wants: each tile in the app window's client pixels
    public sealed record Slot(uint Pid, int X, int Y, int W, int H, bool Hide = false, (int x, int y, int w, int h)? Clip = null);
    public sealed record Layout(bool On, bool Parked, bool Hold, List<Slot> Slots, List<(int x, int y, int w, int h)> Holes);

    static readonly object mu = new();
    static readonly Dictionary<uint, Docked> docked = new();
    static Layout layout = new(false, false, false, new(), new());
    static DateTime seen;
    static Thread? loop;
    static readonly AutoResetEvent wake = new(false);
    public static IntPtr AppWindow; // the app's own window (set by the window when it opens)
    static string SavePath => Paths.File("docked.json");

    public static List<uint> DockedPids { get { lock (mu) return docked.Keys.ToList(); } }
    public static bool IsDocked(uint pid) { lock (mu) return docked.ContainsKey(pid); }

    public static void Set(Layout l) {
        if (!OperatingSystem.IsWindows()) return;
        bool start;
        lock (mu) { layout = l; seen = DateTime.UtcNow; start = l.On && loop == null; }
        if (start) { loop = new Thread(Loop) { IsBackground = true, Name = "dock" }; loop.Start(); }
        // (off the window's thread: putting a frozen Roblox back can wait on it, and the app mustn't)
        if (!l.On) Task.Run(UndockAll); else wake.Set(); // placed right away (scrolling, resizing), not on the next round
    }
    /// at exit: every Roblox goes back (they'd close with the app's window otherwise), waiting at most a moment
    public static void UndockAllBounded(int ms = 1500) {
        if (!OperatingSystem.IsWindows()) return;
        var t = Task.Run(UndockAll);
        try { t.Wait(ms); } catch { }
    }

    static void Loop() {
        while (true) {
            wake.WaitOne(60);
            Layout l; bool stale;
            lock (mu) { l = layout; stale = DateTime.UtcNow - seen > TimeSpan.FromSeconds(20) && !l.Parked; }
            if (!l.On || stale) { lock (mu) { loop = null; layout = layout with { On = false }; } UndockAll(); return; }
            try { Tick(l); } catch { }
        }
    }

    static void Save() {
        try {
            if (docked.Count == 0) { File.Delete(SavePath); return; }
            File.WriteAllText(SavePath, JsonSerializer.Serialize(docked.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value)));
        } catch { }
    }

    /// after the app restarted: windows it had docked go back (or, after an update with Keep Docked, stay out of sight a while)
    public static void Restore(bool keep) {
        if (!OperatingSystem.IsWindows()) return;
        Dictionary<string, Docked>? saved;
        try { saved = JsonSerializer.Deserialize<Dictionary<string, Docked>>(File.ReadAllText(SavePath)); } catch { return; }
        if (saved == null) return;
        foreach (var (k, d) in saved.ToList()) if (!uint.TryParse(k, out var pid) || !IsWindow((IntPtr)d.Hwnd) || Win32.Pid((IntPtr)d.Hwnd) != pid) saved.Remove(k);
        if (keep && saved.Count > 0) {
            lock (mu) {
                foreach (var (k, d) in saved) {
                    docked[uint.Parse(k)] = d;
                    int w = d.Rect.Rt - d.Rect.L, h = d.Rect.B - d.Rect.T; if (w <= 0) (w, h) = (640, 360);
                    d.Last = (int.MinValue, 0, 0, 0); // placed again as soon as the Instances page reports (they stay where they are until then)
                }
                Save();
            }
            Task.Run(async () => { await Task.Delay(60000); bool running; lock (mu) running = loop != null; if (!running) UndockAll(); });
            return;
        }
        foreach (var d in saved.Values) PutBack(d);
        try { File.Delete(SavePath); } catch { }
    }

    static Docked Take(IntPtr h) {
        long style = (long)GetWindowLongPtrW(h, GwlStyle), ex = (long)GetWindowLongPtrW(h, GwlExStyle);
        var d = new Docked { Hwnd = (long)h, Style = style, Ex = ex, WasMax = (style & WsMaximize) != 0 };
        if (d.WasMax) ShowWindow(h, 9); // restored first, so the saved size is the normal one
        GetWindowRect(h, out var r); d.Rect = new R { L = r.L, T = r.T, Rt = r.R, B = r.B };
        ShowWindow(h, 0);
        SetWindowLongPtrW(h, GwlStyle, (IntPtr)((style & ~(WsCaption | WsThickFrame | WsMaximize)) | WsPopup));
        // layered (just for its opacity): a Roblox stuttering under a low CPU limit could take seconds to act on
        // being moved off-screen or clipped away when a different tab is opened, showing through on top of it in
        // the meantime; fading it out this way is handled by the system compositor, so it's instant regardless
        SetWindowLongPtrW(h, GwlExStyle, (IntPtr)((ex | WsExToolWindow | WsExLayered) & ~WsExAppWindow));
        SetLayeredWindowAttributes(h, 0, 255, LwaAlpha);
        // owned by the app's window: always just above it, and under any other app's window that's in front of it
        // not owned by the app's window any more: an owner waits for every window it owns when it's clicked, moved
        // or brought forward, so laggy Robloxes made the app slow to react. They're kept above it with calls that
        // never wait instead. ("dockOwned" in the options brings the old way back.)
        SetWindowLongPtrW(h, GwlpOwner, Owned ? AppWindow : IntPtr.Zero);
        Unjoin(h);
        ShowWindowAsync(h, 4); // SW_SHOWNOACTIVATE (asynchronous: never waits on a busy Roblox)
        SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, NoMove | NoSize | NoZOrder | NoActivate | FrameChanged | Async);
        Raise(h); // shown again where it was in the Z order: possibly behind the app, so it's brought above it
        Taskbar.Hide(h); // no button of its own on the taskbar (some taskbars kept showing one after the style change)
        RobloxTray.Hide(Win32.Pid(h)); // nor its icon by the clock (18 Robloxes = 18 icons when Windows shows them all)
        return d;
    }
    /// Roblox windows that couldn't be put back yet (they weren't answering): tried again for a while
    static readonly List<(Docked d, DateTime since)> later = new();
    static Thread? laterThread;
    static void PutBackLater(Docked d) {
        lock (later) { later.RemoveAll(x => x.d.Hwnd == d.Hwnd); later.Add((d, DateTime.UtcNow)); }
        if (laterThread != null) return;
        laterThread = new Thread(() => {
            while (true) {
                Thread.Sleep(700);
                List<(Docked d, DateTime since)> todo; lock (later) todo = later.ToList();
                foreach (var (d0, since) in todo) {
                    var h = (IntPtr)d0.Hwnd; bool done = !IsWindow(h) || DateTime.UtcNow - since > TimeSpan.FromMinutes(3);
                    if (!done && !Busy(h)) { try { PutBack(d0); } catch { } done = true; }
                    if (done) lock (later) later.RemoveAll(x => x.d.Hwnd == d0.Hwnd);
                }
            }
        }) { IsBackground = true, Name = "dock put back" };
        laterThread.Start();
    }
    static void PutBack(Docked d) {
        var h = (IntPtr)d.Hwnd;
        // a Roblox that isn't answering would hold up whoever puts it back: it's let go of the app's window now
        // (so it doesn't close with it) and its frame / size go back once it answers again
        if (Busy(h)) { SetWindowLongPtrW(h, GwlpOwner, IntPtr.Zero); PutBackLater(d); return; }
        SetLayeredWindowAttributes(h, 0, 255, LwaAlpha); // visible straight away, whatever happens to removing WS_EX_LAYERED below
        SetWindowRgn(h, IntPtr.Zero, true);
        SetWindowLongPtrW(h, GwlpOwner, IntPtr.Zero);
        SetWindowPos(h, NotTopmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate | Async);
        ShowWindowAsync(h, 0);
        SetWindowLongPtrW(h, GwlStyle, (IntPtr)(d.Style & ~WsMaximize));
        SetWindowLongPtrW(h, GwlExStyle, (IntPtr)d.Ex);
        var r = d.Rect;
        // (asynchronous, in order, on Roblox's own thread: if it freezes now, the app still doesn't wait on it)
        SetWindowPos(h, IntPtr.Zero, r.L, r.T, r.Rt - r.L, r.B - r.T, NoZOrder | NoActivate | FrameChanged | Async);
        ShowWindowAsync(h, 4);
        if (d.WasMax) ShowWindowAsync(h, 3);
        Taskbar.Show(h);
        RobloxTray.Show(Win32.Pid(h));
    }
    /// brings this Roblox to the front with the keyboard on it (the Instances shortcut: it can be played straight away)
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    public static void Focus(uint pid, int delayMs = 0) {
        if (!OperatingSystem.IsWindows()) return;
        Task.Run(async () => {
            if (delayMs > 0) await Task.Delay(delayMs);
            IntPtr h; lock (mu) h = docked.TryGetValue(pid, out var d) ? (IntPtr)d.Hwnd : IntPtr.Zero;
            if (h == IntPtr.Zero) h = Win32.RobloxWindow(pid);
            if (h == IntPtr.Zero) return;
            var top = GetAncestor(h, 2);
            if (IsIconic(top)) ShowWindowAsync(top, 9);
            SetForegroundWindow(top);
            // it also takes input as the active window straight away (Roblox otherwise wants a click first)
            PostMessageW(top, 0x0006, (IntPtr)1, IntPtr.Zero); PostMessageW(h, 0x0007, IntPtr.Zero, IntPtr.Zero);
        });
    }
    /// the app is closing to update: the Roblox windows stay as they are (no longer tied to the app's window, which
    /// is about to close) and the new version takes them back as it opens
    public static void HoldForUpdate() {
        if (!OperatingSystem.IsWindows()) return;
        lock (mu) {
            foreach (var d in docked.Values) try { SetWindowLongPtrW((IntPtr)d.Hwnd, GwlpOwner, IntPtr.Zero); } catch { }
            Save(); held = true;
        }
    }
    static bool held;
    public static void UndockAll() {
        if (held) return; // (closing for an update: see HoldForUpdate)
        if (!OperatingSystem.IsWindows()) return;
        Dictionary<uint, Docked> list;
        lock (mu) { list = new(docked); docked.Clear(); Save(); }
        foreach (var (pid, d) in list) if (IsWindow((IntPtr)d.Hwnd) && Win32.Pid((IntPtr)d.Hwnd) == pid) PutBack(d);
    }

    static DateTime taskbarChecked;
    static void Tick(Layout l) {
        using var _perf = Perf.Of("dock tick");
        var app = AppWindow;
        if (app == IntPtr.Zero || !IsWindow(app)) return;
        bool parked = l.Parked || IsIconic(app) || !IsWindowVisible(app);
        var o = new Pt(); ClientToScreen(app, ref o);
        // while the window is being dragged, its own messages place the Roblox windows; using the same
        // position here stops the two from fighting (the windows jumping back and forth)
        // (only while it's really being dragged: a drag whose end Windows never reported, e.g. snapped to full
        // screen, left every Roblox placed where the window used to be, until the app was un-maximised)
        lock (mu) if (moving && (DateTime.UtcNow - movingSeen).TotalMilliseconds < 400) o = movingAt;
        var want = l.Slots.ToDictionary(s => s.Pid);
        if (l.Hold) lock (mu) foreach (var pid in docked.Keys) want[pid] = new Slot(pid, 0, 0, 0, 0, Hide: true);
        var gone = new List<Docked>();
        lock (mu) foreach (var (pid, d) in docked.ToList()) {
            bool alive = IsWindow((IntPtr)d.Hwnd);
            if (!want.ContainsKey(pid) || !alive) { docked.Remove(pid); if (alive) gone.Add(d); }
        }
        foreach (var d in gone) PutBack(d);
        // every few seconds: docked ones stay off the taskbar (Roblox can put its button back when it redraws its window)
        if ((DateTime.UtcNow - taskbarChecked).TotalSeconds > 3) {
            taskbarChecked = DateTime.UtcNow;
            List<IntPtr> mine; lock (mu) mine = docked.Values.Select(x => (IntPtr)x.Hwnd).ToList();
            foreach (var hw in mine) {
                long ex = (long)GetWindowLongPtrW(hw, GwlExStyle);
                if ((ex & WsExAppWindow) != 0 || (ex & WsExToolWindow) == 0) SetWindowLongPtrW(hw, GwlExStyle, (IntPtr)((ex | WsExToolWindow) & ~WsExAppWindow));
                Taskbar.Hide(hw);
                RobloxTray.Hide(Win32.Pid(hw), again: true); // (Roblox puts its icon back now and then)
            }
        }
        var hwnds = new HashSet<IntPtr>();
        foreach (var (pid, s) in want) {
            Docked? d; lock (mu) docked.TryGetValue(pid, out d);
            if (d == null) {
                // found and taken on the side (a Roblox still loading can be slow to answer), so the
                // ones already in place keep following without waiting
                lock (mu) {
                    // (one at a time: taking every Roblox at once as the app starts was a CPU spike)
                    if (taking.Count > 0 || (nextLook.TryGetValue(pid, out var at) && DateTime.UtcNow < at)) continue;
                    nextLook[pid] = DateTime.UtcNow.AddMilliseconds(400); taking.Add(pid);
                }
                var p0 = pid;
                Task.Run(() => {
                    try {
                        if (Manager.IsHeadless(p0)) return;
                        var h = Win32.RobloxWindow(p0);
                        if (h == IntPtr.Zero || !Answers(h)) return;
                        bool still; lock (mu) still = layout.On && layout.Slots.Any(x => x.Pid == p0) || layout.Hold;
                        if (!still) return;
                        var nd = Take(h); bool off;
                        lock (mu) { off = !layout.On; if (!off) { docked[p0] = nd; Save(); } }
                        if (off) { PutBack(nd); return; } // the page closed meanwhile
                        wake.Set();
                    } catch { } finally { lock (mu) taking.Remove(p0); }
                });
                continue;
            }
            var hw = (IntPtr)d.Hwnd; hwnds.Add(hw);
            // faded out/in the instant it's meant to be hidden/shown (not waited on: see the note in Take above)
            bool hide = parked || s.Hide;
            if (hide != d.Hidden) { d.Hidden = hide; SetLayeredWindowAttributes(hw, 0, (byte)(hide ? 0 : 255), LwaAlpha); }
            // a docked Roblox that got minimised (Win+D, minimise all, its own button) can't be placed: back up, without focus
            // (asynchronous: the app's dock never waits on a busy Roblox)
            if (!parked && !s.Hide && IsIconic(hw)) { ShowWindowAsync(hw, 4); lock (mu) d.Last = (int.MinValue, 0, 0, 0); }
            if (Owned && GetWindowLongPtrW(hw, GwlpOwner) != app) { SetWindowLongPtrW(hw, GwlpOwner, app); Unjoin(hw); } // (kept docked over a restart)
            else if (!Owned && GetWindowLongPtrW(hw, GwlpOwner) == app && !Busy(hw)) SetWindowLongPtrW(hw, GwlpOwner, IntPtr.Zero);
            else if ((DateTime.UtcNow - d.Unjoined).TotalSeconds > 1) { d.Unjoined = DateTime.UtcNow; Unjoin(hw); } // (and kept un-joined: a laggy Roblox held up the app in between)
            (int x, int y, int w, int h) r;
            if (parked || s.Hide) { int w = d.Last.w > 0 ? d.Last.w : 640, h = d.Last.h > 0 ? d.Last.h : 360; r = (-32000, -32000, w, h); }
            else r = (o.X + s.X, o.Y + s.Y, s.W, s.H);
            lock (mu) {
                d.Offset = parked || s.Hide ? null : (s.X, s.Y);
                // (asynchronous: the app never waits on a busy Roblox)
                if (r != d.Last) { d.Last = r; d.Placed = DateTime.UtcNow; d.Tries = 0; SetWindowPos(hw, IntPtr.Zero, r.x, r.y, r.w, r.h, NoZOrder | NoActivate | NoOwnerZ | Async); }
                // a Roblox still starting can ignore (or undo) being placed: checked, and done again, until it's where it
                // belongs (this is what minimising and restoring the app used to fix). Only a few times for the same spot:
                // one that can't fit there (its minimum size) was being resized over and over, which flashed it black
                else if (d.Tries < 6 && (DateTime.UtcNow - d.Placed).TotalMilliseconds > 400 && GetWindowRect(hw, out var now)
                         && (Math.Abs(now.L - r.x) > 1 || Math.Abs(now.T - r.y) > 1 || Math.Abs(now.R - now.L - r.w) > 1 || Math.Abs(now.B - now.T - r.h) > 1)) {
                    d.Placed = DateTime.UtcNow; d.Tries++;
                    if (!IsWindowVisible(hw)) ShowWindowAsync(hw, 4);
                    SetWindowPos(hw, IntPtr.Zero, r.x, r.y, r.w, r.h, NoZOrder | NoActivate | NoOwnerZ | Async);
                }
                // in view but behind the app's window ("Placing the Roblox window" until the app was clicked or
                // maximised): brought back above it
                if (!parked && !s.Hide && (DateTime.UtcNow - d.ZChecked).TotalMilliseconds > (Owned ? 500 : 100)) {
                    d.ZChecked = DateTime.UtcNow;
                    if (!IsWindowVisible(hw)) ShowWindowAsync(hw, 4);
                    if (!IsAboveApp(hw)) Raise(hw);
                }
            }
            // the part that shows: clipped to the scroll area, with holes where the app's pop-ups are
            (int l, int t, int r, int b) keep = default; var holes = new List<(int l, int t, int r, int b)>();
            if (!parked && !s.Hide) {
                keep = s.Clip is { } c ? (c.x, c.y, c.x + c.w, c.y + c.h) : (0, 0, r.w, r.h);
                foreach (var hl in l.Holes) {
                    var hr = (l: hl.x - s.X, t: hl.y - s.Y, r: hl.x + hl.w - s.X, b: hl.y + hl.h - s.Y);
                    if (hr.r > keep.l && hr.l < keep.r && hr.b > keep.t && hr.t < keep.b) holes.Add(hr);
                }
            }
            var sig = s.Clip != null || holes.Count > 0 ? keep + string.Join(";", holes) : "";
            // (a new region makes Roblox redraw its whole picture, a black flash: only when it really changed, and
            // never while it isn't answering, which would hold up every other docked Roblox)
            if (sig != d.Region && !Busy(hw)) {
                d.Region = sig;
                if (sig == "") SetWindowRgn(hw, IntPtr.Zero, true);
                else {
                    var rgn = CreateRectRgn(keep.l, keep.t, keep.r, keep.b);
                    if (rgn != IntPtr.Zero) {
                        foreach (var hr in holes) { var cut = CreateRectRgn(hr.l, hr.t, hr.r, hr.b); if (cut != IntPtr.Zero) { CombineRgn(rgn, rgn, cut, 4); DeleteObject(cut); } }
                        SetWindowRgn(hw, rgn, true); // Windows owns the region from here
                    }
                }
            }
        }
    }

    /// the app's window is moving: its Roblox windows go with it in the same moment (called from the
    /// window's own messages, with where its client area is about to be)
    static bool moving; static Pt movingAt; static DateTime movingSeen;
    public static void Follow(int clientX, int clientY) {
        lock (mu) { movingAt = new Pt { X = clientX, Y = clientY }; movingSeen = DateTime.UtcNow; }
        lock (mu) foreach (var d in docked.Values) {
            if (d.Offset is not { } o) continue;
            int x = clientX + o.x, y = clientY + o.y;
            if (d.Last.x == x && d.Last.y == y) continue;
            d.Last = (x, y, d.Last.w, d.Last.h);
            SetWindowPos((IntPtr)d.Hwnd, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | NoActivate | NoOwnerZ | Async);
        }
    }
    /// WM_MOVING / WM_WINDOWPOSCHANGED of the app's window
    public static void OnAppMessage(IntPtr hwnd, uint msg, IntPtr lParam) {
        if (msg == 0x0216) { // moving: lParam is the window's new rectangle
            var nr = Marshal.PtrToStructure<Win32.Rect>(lParam);
            GetWindowRect(hwnd, out var wr); var o = new Pt(); ClientToScreen(hwnd, ref o);
            Follow(nr.L + (o.X - wr.L), nr.T + (o.Y - wr.T));
        } else if (msg == 0x0047) { var o = new Pt(); ClientToScreen(hwnd, ref o); Follow(o.X, o.Y); }
        else if (msg == 0x0231) { var o = new Pt(); ClientToScreen(hwnd, ref o); lock (mu) { moving = true; movingAt = o; movingSeen = DateTime.UtcNow; } } // started dragging / resizing
        else if (msg == 0x0232) { lock (mu) moving = false; wake.Set(); }
    }
}


/// the taskbar's own list of buttons (ITaskbarList): docked Robloxes are taken off it, and put back when undocked
static class Taskbar {
    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList { void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h); }
    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class TaskbarListClass { }
    static readonly System.Collections.Concurrent.BlockingCollection<(IntPtr h, bool show)> work = new();
    static Thread? thread;
    static readonly HashSet<IntPtr> hidden = new();
    public static void Hide(IntPtr h) => Queue(h, false);
    public static void Show(IntPtr h) { lock (hidden) if (!hidden.Remove(h)) return; Queue(h, true); }
    static void Queue(IntPtr h, bool show) {
        if (!OperatingSystem.IsWindows()) return;
        if (!show) lock (hidden) hidden.Add(h);
        if (thread == null) {
            thread = new Thread(() => {
                ITaskbarList? list = null;
                try { list = (ITaskbarList)new TaskbarListClass(); list.HrInit(); } catch { list = null; }
                foreach (var (hw, sh) in work.GetConsumingEnumerable()) {
                    if (list == null) continue;
                    try { if (sh) list.AddTab(hw); else list.DeleteTab(hw); } catch { }
                }
            }) { IsBackground = true, Name = "taskbar" };
            thread.SetApartmentState(ApartmentState.STA); // (the taskbar list is a single-threaded COM object)
            thread.Start();
        }
        work.Add((h, show));
    }
}


/// Roblox's own icon in the notification area (by the clock): taken away while a Roblox is docked, and Roblox is
/// asked to put it back when it's undocked
static class RobloxTray {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIconData {
        public uint cbSize; public IntPtr hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint msg, ref NotifyIconData d);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    static readonly HashSet<uint> hidden = new();

    /// every window of that Roblox (its tray icon belongs to a hidden one) and the icon ids apps use
    static void Each(uint pid, Action<IntPtr> f) { foreach (var h in Win32.All(h => Win32.Pid(h) == pid)) f(h); }
    static readonly Dictionary<uint, long> lastHide = new();
    /// again: at most every 15 seconds per Roblox (each try is a message to the taskbar per window)
    public static void Hide(uint pid, bool again = false) {
        if (!OperatingSystem.IsWindows() || pid == 0) return;
        lock (hidden) {
            if (again && lastHide.TryGetValue(pid, out var at) && Environment.TickCount64 - at < 15000) return;
            hidden.Add(pid); lastHide[pid] = Environment.TickCount64;
        }
        ThreadPool.QueueUserWorkItem(_ => {
            try {
                Each(pid, h => {
                    for (uint id = 0; id <= 12; id++) {
                        var d = new NotifyIconData { cbSize = (uint)Marshal.SizeOf<NotifyIconData>(), hWnd = h, uID = id, szTip = "", szInfo = "", szInfoTitle = "" };
                        Shell_NotifyIconW(2 /* NIM_DELETE */, ref d);
                    }
                });
            } catch { }
        });
    }
    public static void Show(uint pid) {
        if (!OperatingSystem.IsWindows()) return;
        lock (hidden) { lastHide.Remove(pid); if (!hidden.Remove(pid)) return; }
        // the message the taskbar sends when it restarts: apps answer by adding their tray icons again
        ThreadPool.QueueUserWorkItem(_ => { try { var m = RegisterWindowMessageW("TaskbarCreated"); Each(pid, h => PostMessageW(h, m, IntPtr.Zero, IntPtr.Zero)); } catch { } });
    }
}
