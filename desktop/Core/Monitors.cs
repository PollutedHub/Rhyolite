using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// The monitors on this computer (Windows and Mac), and putting windows on the one picked in settings:
///   Game settings > "Open Roblox on": each new Roblox window is moved there as soon as it shows up
///   App settings > "Open Rhyolite on": the app's window opens there
/// A monitor is remembered by Windows' name for it (\\.\DISPLAY2), or on a Mac by the display itself (maker, model,
/// serial), so rearranging monitors doesn't lose it; if it's unplugged, windows open where the system puts them.
/// Mac: positions are in points; moving Roblox needs Rhyolite allowed in Accessibility (MacMonitors).
public static class Monitors {
    public sealed record Mon(string Id, string Label, Win32.Rect Bounds, Win32.Rect Work, bool Primary);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx { public int Size; public Win32.Rect Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    delegate bool MonEnum(IntPtr mon, IntPtr hdc, ref Win32.Rect r, IntPtr data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonEnum fn, IntPtr data);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr mon, ref MonitorInfoEx info);
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
    const uint NoSize = 0x1, NoZOrder = 0x4, NoActivate = 0x10, Async = 0x4000;

    public const string RobloxKey = "robloxMonitor", AppKey = "appMonitor";
    public static string Roblox { get => Data.Options.Str(RobloxKey); set { Data.Options[RobloxKey] = value; Data.Save(); } }
    public static string App { get => Data.Options.Str(AppKey); set { Data.Options[AppKey] = value; Data.Save(); } }

    public static List<Mon> All() {
        if (OperatingSystem.IsMacOS()) return MacMonitors.All();
        var l = new List<Mon>();
        if (!OperatingSystem.IsWindows()) return l;
        try {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref Win32.Rect _, IntPtr _) => {
                var i = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
                if (GetMonitorInfoW(m, ref i)) l.Add(Make(i));
                return true;
            }, IntPtr.Zero);
        } catch { }
        // left to right, like Windows' display settings picture
        return l.OrderBy(x => x.Bounds.L).ThenBy(x => x.Bounds.T).ToList();
    }
    static Mon Make(MonitorInfoEx i) {
        bool primary = (i.Flags & 1) != 0;
        var num = new string((i.Device ?? "").Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        var label = $"Display {(num != "" ? num : "?")} · {i.Monitor.R - i.Monitor.L}×{i.Monitor.B - i.Monitor.T}" + (primary ? " (main)" : "");
        return new Mon(i.Device ?? "", label, i.Monitor, i.Work, primary);
    }
    public static Mon? Find(string id) => id == "" ? null : All().FirstOrDefault(m => m.Id == id);
    static Mon? Of(IntPtr hwnd) {
        var h = MonitorFromWindow(hwnd, 2); // nearest
        var i = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        return h != IntPtr.Zero && GetMonitorInfoW(h, ref i) ? Make(i) : null;
    }

    /// Moves a window onto a monitor: fullscreen stays fullscreen (covering the new monitor), maximised stays
    /// maximised, anything else keeps its size and is centred in the monitor's usable area.
    public static bool MoveTo(IntPtr hwnd, Mon to) {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero) return false;
        if (!Win32.GetWindowRect(hwnd, out var r)) return false;
        var from = Of(hwnd);
        if (from != null && from.Id == to.Id) return true; // already there
        int w = r.R - r.L, h = r.B - r.T;
        bool full = from != null && r.L == from.Bounds.L && r.T == from.Bounds.T && r.R == from.Bounds.R && r.B == from.Bounds.B;
        if (full) return SetWindowPos(hwnd, IntPtr.Zero, to.Bounds.L, to.Bounds.T, to.Bounds.R - to.Bounds.L, to.Bounds.B - to.Bounds.T, NoZOrder | NoActivate | Async);
        if (IsZoomed(hwnd)) {
            Win32.ShowWindow(hwnd, 9); // restore, move, maximise again (on the new monitor)
            Win32.GetWindowRect(hwnd, out r); w = r.R - r.L; h = r.B - r.T;
            Centre(hwnd, to, w, h);
            Win32.ShowWindow(hwnd, 3);
            return true;
        }
        return Centre(hwnd, to, w, h);
    }
    static bool Centre(IntPtr hwnd, Mon to, int w, int h) {
        var a = to.Work; int aw = a.R - a.L, ah = a.B - a.T;
        w = Math.Min(w, aw); h = Math.Min(h, ah);
        return SetWindowPos(hwnd, IntPtr.Zero, a.L + (aw - w) / 2, a.T + (ah - h) / 2, w, h, NoZOrder | NoActivate | Async);
    }

    /* ---------- new Roblox windows onto the picked monitor ---------- */
    static readonly HashSet<uint> done = new();           // already placed (or left where it was)
    static readonly Dictionary<uint, long> seenAt = new(); // when its game window first showed
    static bool started;
    public static bool Supported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    /// Mac: moving another app's window needs Rhyolite allowed in Accessibility
    public static bool MacNeedsAccess => OperatingSystem.IsMacOS() && !MacMonitors.AXIsProcessTrusted();
    public static void Start() {
        if (!Supported || started) return;
        started = true;
        new Thread(() => {
            // Robloxes already open when Rhyolite starts stay where they are
            try { foreach (var r in Procs.Os.List()) done.Add(r.Pid); } catch { }
            while (true) {
                Thread.Sleep(600);
                try { Step(); } catch { }
            }
        }) { IsBackground = true, Name = "roblox monitor", Priority = ThreadPriority.BelowNormal }.Start();
    }
    static void Step() {
        var list = Procs.Os.List();
        var alive = list.Select(r => r.Pid).ToHashSet();
        done.RemoveWhere(p => !alive.Contains(p));
        foreach (var p in seenAt.Keys.Where(p => !alive.Contains(p)).ToList()) seenAt.Remove(p);
        var to = Find(Roblox);
        foreach (var r in list) {
            if (done.Contains(r.Pid)) continue;
            if (to == null || Docking.IsDocked(r.Pid) || Manager.IsHeadless(r.Pid)) { done.Add(r.Pid); continue; }
            if (OperatingSystem.IsMacOS()) {
                if (!MacMonitors.HasWindow((int)r.Pid)) continue; // no window yet (or no Accessibility: tried again later)
                long t = Environment.TickCount64;
                if (!seenAt.TryGetValue(r.Pid, out var t0)) { seenAt[r.Pid] = t; continue; }
                if (t - t0 < 1200) continue;
                MacMonitors.MoveTo((int)r.Pid, to);
                done.Add(r.Pid); seenAt.Remove(r.Pid);
                continue;
            }
            var hwnd = Win32.GameWindowsOf(r.Pid).FirstOrDefault(Win32.IsWindowVisible);
            if (hwnd == IntPtr.Zero) continue;
            long now = Environment.TickCount64;
            if (!seenAt.TryGetValue(r.Pid, out var at)) { seenAt[r.Pid] = now; continue; }
            if (now - at < 1200) continue; // let Roblox size its window (and Docking take it) first
            if (!Docking.IsDocked(r.Pid)) MoveTo(hwnd, to);
            done.Add(r.Pid); seenAt.Remove(r.Pid);
        }
    }
}
