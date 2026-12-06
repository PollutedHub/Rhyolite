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
    public static List<IntPtr> VisibleOf(uint pid) => All(h => Pid(h) == pid && IsWindowVisible(h));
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
    public static List<IntPtr> HideAllOf(uint pid) { var l = VisibleOf(pid); foreach (var h in l) ShowWindow(h, 0); return l; }
    /// headless: each visible window is really minimised (without taking focus), then hidden. Minimised is what makes
    /// Roblox stop drawing frames (it's told SIZE_MINIMIZED, like the old rbxsilent), while the game keeps running.
    /// (Posting a fake minimise to an already hidden window, as rbxsilent did, can make it show again and flicker.)
    public static List<IntPtr> MinimiseHide(uint pid) {
        var l = VisibleOf(pid);
        foreach (var h in l) { if (!IsIconic(h)) ShowWindow(h, 7 /* SW_SHOWMINNOACTIVE */); ShowWindow(h, 0 /* SW_HIDE */); }
        return l;
    }
    /// shown again; a minimised one is restored to its size (SW_SHOW would leave it minimised)
    public static void Show(IEnumerable<IntPtr> list) { foreach (var h in list) ShowWindow(h, IsIconic(h) ? 9 : 5); }
    public static uint ForegroundPid() { if (!OperatingSystem.IsWindows()) return 0; var h = GetForegroundWindow(); return h == IntPtr.Zero ? 0 : Pid(h); }
}
