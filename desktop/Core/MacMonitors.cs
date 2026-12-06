using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// The Mac side of Monitors: the displays (CoreGraphics, in points, top-left origin like the window positions) and
/// moving a Roblox window onto one through the Accessibility API (the same permission "Unlock window size" uses:
/// System Settings > Privacy & Security > Accessibility).
static class MacMonitors {
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    [StructLayout(LayoutKind.Sequential)] struct CGPoint { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct CGSize { public double W, H; }
    [StructLayout(LayoutKind.Sequential)] struct CGRect { public double X, Y, W, H; }
    [DllImport(CG)] static extern int CGGetActiveDisplayList(uint max, [Out] uint[] ids, out uint count);
    [DllImport(CG)] static extern CGRect CGDisplayBounds(uint id);
    [DllImport(CG)] static extern bool CGDisplayIsMain(uint id);
    [DllImport(CG)] static extern uint CGDisplayVendorNumber(uint id);
    [DllImport(CG)] static extern uint CGDisplayModelNumber(uint id);
    [DllImport(CG)] static extern uint CGDisplaySerialNumber(uint id);
    [DllImport(CG)] static extern nuint CGDisplayPixelsWide(uint id);
    [DllImport(CG)] static extern nuint CGDisplayPixelsHigh(uint id);
    [DllImport(CF)] static extern nint CFArrayGetCount(IntPtr arr);
    [DllImport(CF)] static extern IntPtr CFArrayGetValueAtIndex(IntPtr arr, nint i);
    [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string s, uint encoding);
    [DllImport(CF)] static extern void CFRelease(IntPtr obj);
    [DllImport(CF)] static extern bool CFBooleanGetValue(IntPtr b);
    [DllImport(AS)] public static extern bool AXIsProcessTrusted();
    [DllImport(AS)] static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(AS)] static extern int AXUIElementCopyAttributeValue(IntPtr el, IntPtr attr, out IntPtr value);
    [DllImport(AS)] static extern int AXUIElementSetAttributeValue(IntPtr el, IntPtr attr, IntPtr value);
    [DllImport(AS)] static extern IntPtr AXValueCreate(int type, ref CGPoint p);
    [DllImport(AS, EntryPoint = "AXValueCreate")] static extern IntPtr AXValueCreateSize(int type, ref CGSize s);
    [DllImport(AS)] static extern bool AXValueGetValue(IntPtr v, int type, out CGPoint p);
    [DllImport(AS, EntryPoint = "AXValueGetValue")] static extern bool AXValueGetSize(IntPtr v, int type, out CGSize s);

    static readonly Dictionary<string, IntPtr> keys = new();
    static IntPtr K(string s) { lock (keys) { if (!keys.TryGetValue(s, out var k)) keys[s] = k = CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100); return k; } }
    static Win32.Rect R(double x, double y, double w, double h) => new() { L = (int)Math.Round(x), T = (int)Math.Round(y), R = (int)Math.Round(x + w), B = (int)Math.Round(y + h) };

    public static List<Monitors.Mon> All() {
        var l = new List<Monitors.Mon>();
        try {
            var ids = new uint[16];
            if (CGGetActiveDisplayList(16, ids, out var n) != 0) return l;
            for (int i = 0; i < n; i++) {
                var id = ids[i]; var b = CGDisplayBounds(id); bool main = CGDisplayIsMain(id);
                // remembered by the display itself (maker, model, serial), not its number, which can change
                var key = $"mac:{CGDisplayVendorNumber(id):x}-{CGDisplayModelNumber(id):x}-{CGDisplaySerialNumber(id):x}";
                // usable area: below the menu bar (macOS shows it on every display); the Dock is left to macOS
                var work = R(b.X, b.Y + 25, b.W, b.H - 25);
                l.Add(new Monitors.Mon(key, $"Display {i + 1} · {CGDisplayPixelsWide(id)}×{CGDisplayPixelsHigh(id)}" + (main ? " (main)" : ""), R(b.X, b.Y, b.W, b.H), work, main));
            }
        } catch { }
        // two of the same model without serial numbers: keep them apart by where they are
        var dup = l.GroupBy(m => m.Id).Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
        return l.Select(m => dup.Contains(m) ? m with { Id = m.Id + $"@{m.Bounds.L},{m.Bounds.T}" } : m)
                .OrderBy(m => m.Bounds.L).ThenBy(m => m.Bounds.T)
                .Select((m, i) => m with { Label = $"Display {i + 1}" + m.Label[m.Label.IndexOf(" · ")..] }).ToList();
    }

    /// the app's main window (null: none yet, or Rhyolite isn't allowed in Accessibility). Released by the caller.
    static IntPtr Window(int pid) {
        if (!AXIsProcessTrusted()) return IntPtr.Zero;
        var app = AXUIElementCreateApplication(pid);
        if (app == IntPtr.Zero) return IntPtr.Zero;
        try {
            if (AXUIElementCopyAttributeValue(app, K("AXWindows"), out var wins) != 0 || wins == IntPtr.Zero) return IntPtr.Zero;
            try {
                IntPtr best = IntPtr.Zero; double area = 0;
                for (nint i = 0; i < CFArrayGetCount(wins); i++) {
                    var w = CFArrayGetValueAtIndex(wins, i);
                    var (_, sz) = Frame(w); double ar = sz.W * sz.H;
                    if (ar > area && sz.W > 200 && sz.H > 150) { best = w; area = ar; }
                }
                return best == IntPtr.Zero ? IntPtr.Zero : CFRetainSafe(best); // kept past the list's release
            } finally { CFRelease(wins); }
        } finally { CFRelease(app); }
    }
    [DllImport(CF, EntryPoint = "CFRetain")] static extern IntPtr CFRetainSafe(IntPtr obj);

    static (CGPoint p, CGSize s) Frame(IntPtr w) {
        CGPoint p = default; CGSize s = default;
        if (AXUIElementCopyAttributeValue(w, K("AXPosition"), out var pv) == 0 && pv != IntPtr.Zero) { AXValueGetValue(pv, 1, out p); CFRelease(pv); }
        if (AXUIElementCopyAttributeValue(w, K("AXSize"), out var sv) == 0 && sv != IntPtr.Zero) { AXValueGetSize(sv, 2, out s); CFRelease(sv); }
        return (p, s);
    }

    public static bool HasWindow(int pid) { var w = Window(pid); if (w == IntPtr.Zero) return false; CFRelease(w); return true; }

    /// moves that app's main window onto the display, centred in its usable area, size kept (smaller if it doesn't
    /// fit). A window in macOS full screen (its own Space) is left alone: macOS doesn't let apps move those.
    public static bool MoveTo(int pid, Monitors.Mon to) {
        var w = Window(pid);
        if (w == IntPtr.Zero) return false;
        try {
            if (AXUIElementCopyAttributeValue(w, K("AXFullScreen"), out var fs) == 0 && fs != IntPtr.Zero) { bool full = CFBooleanGetValue(fs); CFRelease(fs); if (full) return false; }
            var (p, s) = Frame(w);
            double cx = p.X + s.W / 2, cy = p.Y + s.H / 2;
            if (cx >= to.Bounds.L && cx < to.Bounds.R && cy >= to.Bounds.T && cy < to.Bounds.B) return true; // already there
            var a = to.Work; double aw = a.R - a.L, ah = a.B - a.T;
            var size = new CGSize { W = Math.Min(s.W, aw), H = Math.Min(s.H, ah) };
            var pos = new CGPoint { X = a.L + (aw - size.W) / 2, Y = a.T + (ah - size.H) / 2 };
            var pv = AXValueCreate(1, ref pos); AXUIElementSetAttributeValue(w, K("AXPosition"), pv); CFRelease(pv);
            if (size.W < s.W || size.H < s.H) { var sv = AXValueCreateSize(2, ref size); AXUIElementSetAttributeValue(w, K("AXSize"), sv); CFRelease(sv); }
            return true;
        } finally { CFRelease(w); }
    }
}

/// Mac: which Roblox players really have a window, whether one has frozen (the beachball), and whether one that went
/// away crashed (macOS writes a crash report). The Windows versions are Win32.RobloxWindow, IsHungAppWindow and the
/// process exit code.
public static class MacWindows {
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    [StructLayout(LayoutKind.Sequential)] struct CGRect { public double X, Y, W, H; }
    [DllImport(CG)] static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeTo);
    [DllImport(CG)] static extern bool CGRectMakeWithDictionaryRepresentation(IntPtr dict, out CGRect rect);
    [DllImport(CF)] static extern nint CFArrayGetCount(IntPtr arr);
    [DllImport(CF)] static extern IntPtr CFArrayGetValueAtIndex(IntPtr arr, nint i);
    [DllImport(CF)] static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(CF)] static extern bool CFNumberGetValue(IntPtr num, int type, out long value);
    [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string s, uint encoding);
    [DllImport(CF)] static extern void CFRelease(IntPtr obj);
    [DllImport(AS)] static extern bool AXIsProcessTrusted();
    [DllImport(AS)] static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(AS)] static extern int AXUIElementSetMessagingTimeout(IntPtr el, float seconds);
    [DllImport(AS)] static extern int AXUIElementCopyAttributeValue(IntPtr el, IntPtr attr, out IntPtr value);

    static readonly Dictionary<string, IntPtr> keys = new();
    static IntPtr K(string s) { lock (keys) { if (!keys.TryGetValue(s, out var k)) keys[s] = k = CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100); return k; } }
    static long Num(IntPtr d, string key) { var v = CFDictionaryGetValue(d, K(key)); return v != IntPtr.Zero && CFNumberGetValue(v, 4, out var n) ? n : 0; }

    static HashSet<uint> withWindow = new(); static long at;
    /// apps that have a normal window (minimised, hidden, on another desktop or in full screen all count; reading
    /// this needs no permission). A Roblox player with none isn't really open: macOS reopening apps after a
    /// restart, or one left behind, can leave a windowless RobloxPlayer that used to show as still running.
    public static bool Has(uint pid) {
        if (Environment.TickCount64 - at > 700) {
            var set = new HashSet<uint>();
            try {
                var list = CGWindowListCopyWindowInfo(0 /* every window, on screen or not */, 0);
                if (list != IntPtr.Zero) try {
                    for (nint i = 0; i < CFArrayGetCount(list); i++) {
                        var d = CFArrayGetValueAtIndex(list, i);
                        if (Num(d, "kCGWindowLayer") != 0) continue;
                        var b = CFDictionaryGetValue(d, K("kCGWindowBounds"));
                        if (b == IntPtr.Zero || !CGRectMakeWithDictionaryRepresentation(b, out var r) || r.W < 100 || r.H < 100) continue;
                        set.Add((uint)Num(d, "kCGWindowOwnerPID"));
                    }
                } finally { CFRelease(list); }
                withWindow = set; at = Environment.TickCount64;
            } catch { return true; } // couldn't ask: don't hide anything
        }
        return withWindow.Contains(pid);
    }

    /// frozen: it doesn't answer a simple question within 2 seconds (what macOS shows the beachball for).
    /// Needs Rhyolite allowed in Accessibility; false (fine) when it isn't.
    public static bool Hung(uint pid) {
        if (!AXIsProcessTrusted()) return false;
        var app = AXUIElementCreateApplication((int)pid);
        if (app == IntPtr.Zero) return false;
        try {
            AXUIElementSetMessagingTimeout(app, 2f);
            int err = AXUIElementCopyAttributeValue(app, K("AXRole"), out var v);
            if (v != IntPtr.Zero) CFRelease(v);
            return err == -25204; // kAXErrorCannotComplete: it didn't answer in time
        } catch { return false; } finally { CFRelease(app); }
    }

    /// a crash report for RobloxPlayer written since it started (macOS writes one in DiagnosticReports when an app crashes)
    public static bool CrashReport(long startedMs) {
        var since = startedMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(startedMs).UtcDateTime : DateTime.UtcNow.AddMinutes(-10);
        foreach (var dir in new[] { Path.Combine(Paths.Home, "Library", "Logs", "DiagnosticReports"), Path.Combine(Paths.Home, "Library", "Logs", "DiagnosticReports", "Retired") }) {
            try {
                foreach (var f in Directory.EnumerateFiles(dir, "RobloxPlayer*"))
                    if (File.GetLastWriteTimeUtc(f) >= since && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromMinutes(5)) return true;
            } catch { }
        }
        return false;
    }
}
