using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// Windows' windows: finding Roblox's game window, hiding / showing it, which one is in front.
public static class Win32 {
    [System.Runtime.InteropServices.DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    /// a Shift key is held right now (Windows; for clicks where the app didn't see the key go down)
    public static bool ShiftDown() { if (!OperatingSystem.IsWindows()) return false; try { return (GetAsyncKeyState(0x10) & 0x8000) != 0; } catch { return false; } }
    public delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32")] public static extern bool EnumWindows(EnumProc fn, IntPtr p);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }

    public static uint Pid(IntPtr h) { GetWindowThreadProcessId(h, out var p); return p; }
    public static string ClassOf(IntPtr h) { var s = new StringBuilder(256); GetClassNameW(h, s, 256); return s.ToString(); }
    public static string TextOf(IntPtr h) { var s = new StringBuilder(512); GetWindowTextW(h, s, 512); return s.ToString(); }
    public static List<IntPtr> All(Func<IntPtr, bool> keep) {
        var l = new List<IntPtr>();
        if (!OperatingSystem.IsWindows()) return l;
        EnumWindows((h, _) => { if (keep(h)) l.Add(h); return true; }, IntPtr.Zero);
        return l;
    }
    public static List<IntPtr> VisibleOf(uint pid) { var m = VisibleByPid(); return m.TryGetValue(pid, out var l) ? new List<IntPtr>(l) : new(); }
    // every visible window by its program, from one pass over the windows, shared for 250 ms (this was a full pass over
    // every window on the PC for each Roblox, several times a second)
    static Dictionary<uint, List<IntPtr>>? visCache; static long visAt; static readonly object visMu = new();
    public static Dictionary<uint, List<IntPtr>> VisibleByPid() {
        lock (visMu) {
            if (visCache != null && Environment.TickCount64 - visAt < 250) return visCache;
            var m = new Dictionary<uint, List<IntPtr>>();
            EnumWindows((h, _) => { if (IsWindowVisible(h)) { var p = Pid(h); if (!m.TryGetValue(p, out var l)) m[p] = l = new(); l.Add(h); } return true; }, IntPtr.Zero);
            visCache = m; visAt = Environment.TickCount64; return m;
        }
    }
    /// after hiding or showing windows: the next look is fresh
    public static void ForgetWindows() { lock (visMu) visCache = null; }
    /// Roblox's game window (class WINDOWSCLIENT), else its biggest visible window
    public static IntPtr RobloxWindow(uint pid) {
        IntPtr best = IntPtr.Zero; long area = 0;
        foreach (var h in VisibleOf(pid)) {
            if (ClassOf(h) == "WINDOWSCLIENT") return h;
            GetWindowRect(h, out var r); long a = (long)(r.R - r.L) * (r.B - r.T);
            if (a > area) { best = h; area = a; }
        }
        return best;
    }
    /// the game window(s), shown or hidden (to bring back one hidden before the app restarted)
    public static List<IntPtr> GameWindowsOf(uint pid) => All(h => Pid(h) == pid && ClassOf(h) == "WINDOWSCLIENT");
    public static List<IntPtr> HideAllOf(uint pid) { var l = VisibleOf(pid); foreach (var h in l) ShowWindow(h, 0); ForgetWindows(); return l; }
    /// headless: each visible window is really minimised (without taking focus), then hidden. Minimised is what makes
    /// Roblox stop drawing frames (it's told SIZE_MINIMIZED), while the game keeps running.
    /// (Posting a minimise to an already hidden window over and over can make it show again and flicker.)
    public static List<IntPtr> MinimiseHide(uint pid) {
        var l = VisibleOf(pid);
        if (l.Count > 0) ForgetWindows();
        foreach (var h in l) { Conceal(h); if (!IsIconic(h)) ShowWindow(h, 7 /* SW_SHOWMINNOACTIVE */); ShowWindow(h, 0 /* SW_HIDE */); }
        return l;
    }
    /// shown again; a minimised one is restored to its size (SW_SHOW would leave it minimised)
    public static void Show(IEnumerable<IntPtr> list) { foreach (var h in list) { Reveal(h); ShowWindow(h, IsIconic(h) ? 9 : 5); } ForgetWindows(); }

    // headless windows are made invisible as well as hidden: fully see-through, no taskbar button and no minimise
    // animation. Roblox shows its window again by itself now and then; it used to flicker on screen (and play the
    // minimise animation) each time before it was hidden again. Now there's nothing to see when it does
    static readonly Dictionary<IntPtr, long> concealed = new(); // window -> its extended style before
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern long GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern long SetWindowLongPtr(IntPtr h, int i, long v);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    public static void Conceal(IntPtr h) {
        if (!OperatingSystem.IsWindows() || h == IntPtr.Zero) return;
        try {
            long ex = GetWindowLongPtr(h, -20);
            lock (concealed) { if (concealed.ContainsKey(h)) return; concealed[h] = ex; if (concealed.Count > 500) concealed.Clear(); }
            int on = 1; DwmSetWindowAttribute(h, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, ref on, 4);
            SetWindowLongPtr(h, -20, (ex | 0x80000 /* LAYERED */ | 0x80 /* TOOLWINDOW */) & ~0x40000L /* APPWINDOW */);
            SetLayeredWindowAttributes(h, 0, 0, 2 /* LWA_ALPHA */);
        } catch { }
    }
    public static void Reveal(IntPtr h) {
        if (!OperatingSystem.IsWindows() || h == IntPtr.Zero) return;
        long ex; lock (concealed) { if (!concealed.Remove(h, out ex)) return; }
        try {
            SetLayeredWindowAttributes(h, 0, 255, 2);
            SetWindowLongPtr(h, -20, ex);
            int off = 0; DwmSetWindowAttribute(h, 3, ref off, 4);
        } catch { }
    }
    public static void RevealAllOf(uint pid) { List<IntPtr> hs; lock (concealed) hs = concealed.Keys.ToList(); foreach (var h in hs) if (Pid(h) == pid || !IsWindow(h)) Reveal(h); }
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    /// puts a window in front with the keyboard (an Alt tap lets Windows allow it)
    public static void Front(IntPtr h) { if (!OperatingSystem.IsWindows() || h == IntPtr.Zero) return; keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(h); }
    public static uint ForegroundPid() { if (!OperatingSystem.IsWindows()) return 0; var h = GetForegroundWindow(); return h == IntPtr.Zero ? 0 : Pid(h); }
}
