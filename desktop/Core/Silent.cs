using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// Headless launching (Game settings > "Launch Roblox headless", Windows). Every Roblox game
/// window (title "Roblox") is hidden and sent a minimise (WM_SYSCOMMAND SC_MINIMIZE) the moment it shows: Roblox stops
/// drawing, the game itself keeps running (physics, networking, scripts). No bridge needed.
///   · each window gets the minimise once (sent again to a hidden window, it can pop back up and flicker); if it
///     shows again it's just hidden
///   · each one caught is marked headless, so the rest of Rhyolite still counts it as open (its window is hidden)
///   · View shows one again and leaves it alone; Hide puts it back
public static class Silent {
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    const uint WM_SYSCOMMAND = 0x0112; const int SC_MINIMIZE = 0xF020;

    public static bool On => OperatingSystem.IsWindows() && Launch.Cached().Headless;
    static readonly object mu = new();
    static readonly HashSet<IntPtr> minimised = new();      // already sent the minimise
    static readonly HashSet<uint> viewing = new();          // shown on purpose: left alone
    static readonly Dictionary<uint, (bool roblox, long at)> isRoblox = new();
    static readonly HashSet<uint> unmarked = new();         // caught, not marked headless yet (tried again until it is)
    static bool started;

    public static bool Viewing(uint pid) { lock (mu) return viewing.Contains(pid); }
    /// View: its window comes back and stays (until Hide or it closes)
    public static void View(uint pid) { lock (mu) viewing.Add(pid); Manager.SetHeadless(pid, false); }
    /// Hide: headless again (the minimise is sent again, to stop it drawing)
    public static void Hide(uint pid) {
        lock (mu) { viewing.Remove(pid); foreach (var h in Win32.GameWindowsOf(pid)) minimised.Remove(h); }
        Catch(pid);
    }
    // "Show the one you click" (Headless settings): the Roblox shown while it has the keyboard, headless again after
    static uint peek; static long peekAt; static bool peekHadFocus;
    public static bool PeekOn => HeadlessFx.Get("peek", false);
    /// shows a headless Roblox and puts it in front; once something else is clicked it goes back to headless
    public static void Peek(uint pid) {
        var was = peek;
        if (was != 0 && was != pid) try { Hide(was); } catch { }
        lock (mu) viewing.Add(pid);
        Manager.SetHeadless(pid, false);
        peek = pid; peekAt = Environment.TickCount64; peekHadFocus = false;
        new Thread(() => { for (int i = 0; i < 20; i++) { Thread.Sleep(100); var w = Win32.RobloxWindow(pid); if (w != IntPtr.Zero) { Win32.Front(w); break; } } }) { IsBackground = true }.Start();
    }
    static void CheckPeek() {
        uint pid = peek; if (pid == 0) return;
        if (!Roblox(pid)) { peek = 0; return; }
        var fg = Win32.ForegroundPid();
        if (fg == pid) { peekHadFocus = true; return; }
        // clicked off (after it had the keyboard, or 4 seconds without ever getting it): headless again
        if (peekHadFocus || Environment.TickCount64 - peekAt > 4000) { peek = 0; try { Hide(pid); } catch { } }
    }
    /// Manager.SetHeadless calls this: turning headless off while this is on = viewing it
    internal static void Shown(uint pid, bool shown) { lock (mu) { if (shown) viewing.Add(pid); else viewing.Remove(pid); } }

    public static void Start() {
        if (started || !OperatingSystem.IsWindows()) return;
        started = true;
        Launch.LaunchingHeadless += () => newAt = Environment.TickCount64;
        // Windows tells this thread the moment any window is shown (or restored from minimised): a headless Roblox
        // showing itself again is hidden there and then, instead of up to a check later (it flickered on screen)
        new Thread(() => {
            try {
                onShow = OnShow;
                SetWinEventHook(0x8002 /* EVENT_OBJECT_SHOW */, 0x8002, IntPtr.Zero, onShow, 0, 0, 0x0002 /* OUTOFCONTEXT | SKIPOWNPROCESS */);
                SetWinEventHook(0x0017 /* EVENT_SYSTEM_MINIMIZEEND */, 0x0017, IntPtr.Zero, onShow, 0, 0, 0x0002);
                while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessageW(ref msg); }
            } catch { }
        }) { IsBackground = true, Name = "headless hook" }.Start();
        new Thread(() => {
            while (true) {
                // fast, so a new Roblox is caught before it draws much (every 15 ms costs next to nothing and is
                // still under a frame)
                // (every 15 ms for a minute after a new Roblox appears, so it's caught before it draws much; otherwise
                // 5 times a second, which still catches a window that shows again)
                // (the window hook catches a window the instant it shows; this only backs it up, so it needn't run often)
                Thread.Sleep(On ? (Environment.TickCount64 - newAt < 60_000 ? 150 : 1000) : 1000); // (the window hook above does the instant part)
                try { CheckPeek(); } catch { }
                try { if (On) { var now = Procs.Starts().Keys.ToHashSet(); if (now.Any(p => !seen.Contains(p))) newAt = Environment.TickCount64; seen = now; } } catch { }
                try { if (On) Step(); else lock (mu) { minimised.Clear(); viewing.Clear(); } } catch { }
            }
        }) { IsBackground = true, Name = "headless" }.Start();
    }

    static void Step() {
        using var _perf = Perf.Of("headless watcher");
        var title = new StringBuilder(16);
        var found = new List<(IntPtr h, uint pid)>();
        Win32.EnumWindows((h, _) => {
            if (!Win32.IsWindowVisible(h)) return true;
            title.Clear(); Win32.GetWindowTextW(h, title, 16);
            if (title.ToString() == "Roblox") found.Add((h, Win32.Pid(h)));
            return true;
        }, IntPtr.Zero);
        foreach (var (h, pid) in found) {
            if (!Roblox(pid)) continue; // (the launcher / installer windows are other programs)
            bool first;
            lock (mu) { if (viewing.Contains(pid)) continue; first = minimised.Add(h); }
            Win32.Conceal(h);
            ShowWindow(h, 0 /* SW_HIDE */);
            if (first) PostMessageW(h, WM_SYSCOMMAND, (IntPtr)SC_MINIMIZE, IntPtr.Zero); // ensures rendering is off
            lock (mu) unmarked.Add(pid);
        }
        // marked headless, so the rest of the app counts it as open (a brand-new process can take a moment to be listed)
        List<uint> todo; lock (mu) todo = unmarked.ToList();
        foreach (var pid in todo) {
            // (tried at most once a second each: this loop runs every 15 ms)
            lock (mu) { if (tried.TryGetValue(pid, out var at) && Environment.TickCount64 - at < 1000) continue; tried[pid] = Environment.TickCount64; if (tried.Count > 300) tried.Clear(); }
            bool done;
            try { if (!Manager.IsHeadless(pid) && !Viewing(pid)) Manager.SetHeadless(pid, true); done = true; } catch { done = !Roblox(pid); }
            if (done) lock (mu) unmarked.Remove(pid);
        }
        lock (mu) if (minimised.Count > 500) minimised.Clear();
        // every 2 seconds: a Roblox whose game window is already hidden (hidden before Rhyolite started, e.g. after a
        // restart) but that isn't counted as headless yet. Without this it showed in Accounts but not in Instances
        if (Environment.TickCount64 - lastSweep > 2000) {
            lastSweep = Environment.TickCount64;
            foreach (var pid in Procs.Starts().Keys) {
                if (Manager.IsHeadless(pid) || Viewing(pid) || !Roblox(pid)) continue;
                if (Win32.GameWindowsOf(pid).Count > 0 && Win32.VisibleOf(pid).Count == 0) lock (mu) unmarked.Add(pid);
            }
        }
    }
    static long lastSweep;
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    static WinEventProc? onShow; // (kept: Windows calls it)
    static void OnShow(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time) {
        if (obj != 0 || child != 0 || h == IntPtr.Zero) return;
        try {
            var title = new StringBuilder(16); Win32.GetWindowTextW(h, title, 16);
            if (title.ToString() != "Roblox") return;
            uint pid = Win32.Pid(h);
            if (Viewing(pid) || !Roblox(pid) || !(On || Manager.IsHeadless(pid))) return;
            bool first; lock (mu) first = minimised.Add(h);
            Win32.Conceal(h);
            ShowWindow(h, 0);
            if (first) PostMessageW(h, WM_SYSCOMMAND, (IntPtr)SC_MINIMIZE, IntPtr.Zero);
            if (On) lock (mu) unmarked.Add(pid);
        } catch { }
    }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public int x, y; }
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32")] static extern int GetMessageW(out Msg m, IntPtr h, uint min, uint max);
    [DllImport("user32")] static extern bool TranslateMessage(ref Msg m);
    [DllImport("user32")] static extern IntPtr DispatchMessageW(ref Msg m);
    static long newAt; static HashSet<uint> seen = new();
    static readonly Dictionary<uint, long> tried = new();
    static void Catch(uint pid) {
        foreach (var h in Win32.VisibleOf(pid)) {
            Win32.Conceal(h);
            ShowWindow(h, 0);
            bool first; lock (mu) first = minimised.Add(h);
            if (first) PostMessageW(h, WM_SYSCOMMAND, (IntPtr)SC_MINIMIZE, IntPtr.Zero);
        }
        if (!Manager.IsHeadless(pid)) try { Manager.SetHeadless(pid, true); } catch { }
    }
    /// a Roblox player process (asked once a minute per process)
    static bool Roblox(uint pid) {
        long now = Environment.TickCount64;
        lock (mu) if (isRoblox.TryGetValue(pid, out var c) && now - c.at < 60_000) return c.roblox;
        bool yes;
        try { using var p = Process.GetProcessById((int)pid); yes = p.ProcessName is "RobloxPlayerBeta" or "RobloxPlayer" or "Windows10Universal"; } catch { yes = false; }
        lock (mu) { isRoblox[pid] = (yes, now); if (isRoblox.Count > 300) isRoblox.Clear(); }
        return yes;
    }
}
