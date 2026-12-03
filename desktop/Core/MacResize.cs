using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// "Unlock window size" on the Mac: Roblox stops its window at its own minimum size while you drag an edge.
/// While the left button is held on a Roblox window's edge, this follows the mouse and sets the window's size
/// itself (through the Accessibility API, which isn't held to that minimum), so it can go as small as wanted.
/// Needs Rhyolite allowed in System Settings > Privacy & Security > Accessibility.
public static class MacResize {
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    [StructLayout(LayoutKind.Sequential)] struct CGPoint { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct CGSize { public double W, H; }
    [StructLayout(LayoutKind.Sequential)] struct CGRect { public double X, Y, W, H; }

    [DllImport(CG)] static extern bool CGEventSourceButtonState(int state, uint button);
    [DllImport(CG)] static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CG)] static extern CGPoint CGEventGetLocation(IntPtr ev);
    [DllImport(CG)] static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeTo);
    [DllImport(CG)] static extern bool CGRectMakeWithDictionaryRepresentation(IntPtr dict, out CGRect rect);
    [DllImport(CF)] static extern nint CFArrayGetCount(IntPtr arr);
    [DllImport(CF)] static extern IntPtr CFArrayGetValueAtIndex(IntPtr arr, nint i);
    [DllImport(CF)] static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(CF)] static extern bool CFNumberGetValue(IntPtr num, int type, out long value);
    [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string s, uint encoding);
    [DllImport(CF)] static extern void CFRelease(IntPtr obj);
    [DllImport(CF)] static extern IntPtr CFRetain(IntPtr obj);
    [DllImport(AS)] static extern bool AXIsProcessTrusted();
    [DllImport(AS)] static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(AS)] static extern int AXUIElementCopyAttributeValue(IntPtr el, IntPtr attr, out IntPtr value);
    [DllImport(AS)] static extern int AXUIElementSetAttributeValue(IntPtr el, IntPtr attr, IntPtr value);
    [DllImport(AS)] static extern IntPtr AXValueCreate(int type, ref CGPoint p);
    [DllImport(AS, EntryPoint = "AXValueCreate")] static extern IntPtr AXValueCreateSize(int type, ref CGSize s);
    [DllImport(AS)] static extern bool AXValueGetValue(IntPtr v, int type, out CGPoint p);
    [DllImport(AS, EntryPoint = "AXValueGetValue")] static extern bool AXValueGetSize(IntPtr v, int type, out CGSize s);

    static readonly Dictionary<string, IntPtr> keys = new();
    static IntPtr K(string s) { lock (keys) { if (!keys.TryGetValue(s, out var k)) keys[s] = k = CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100); return k; } }
    static long Num(IntPtr d, string key) { var v = CFDictionaryGetValue(d, K(key)); return v != IntPtr.Zero && CFNumberGetValue(v, 4, out var n) ? n : 0; }

    static CGPoint Mouse() { var e = CGEventCreate(IntPtr.Zero); var p = CGEventGetLocation(e); CFRelease(e); return p; }

    /// the front-most window under the mouse (global points, top-left origin), and whose it is
    static (int pid, CGRect r)? WindowAt(CGPoint m, double slop) {
        var list = CGWindowListCopyWindowInfo(1 | 16, 0);
        if (list == IntPtr.Zero) return null;
        try {
            for (nint i = 0; i < CFArrayGetCount(list); i++) {
                var d = CFArrayGetValueAtIndex(list, i);
                if (Num(d, "kCGWindowLayer") != 0) continue;
                var b = CFDictionaryGetValue(d, K("kCGWindowBounds"));
                if (b == IntPtr.Zero || !CGRectMakeWithDictionaryRepresentation(b, out var r)) continue;
                if (m.X < r.X - slop || m.Y < r.Y - slop || m.X > r.X + r.W + slop || m.Y > r.Y + r.H + slop) continue;
                return ((int)Num(d, "kCGWindowOwnerPID"), r); // front to back: the first one here is the one on top
            }
        } finally { CFRelease(list); }
        return null;
    }

    /// that app's window at about that place, as an Accessibility element (retained: release it)
    static IntPtr AxWindow(int pid, CGRect r) {
        var app = AXUIElementCreateApplication(pid);
        if (app == IntPtr.Zero) return IntPtr.Zero;
        try {
            if (AXUIElementCopyAttributeValue(app, K("AXWindows"), out var wins) != 0 || wins == IntPtr.Zero) return IntPtr.Zero;
            try {
                for (nint i = 0; i < CFArrayGetCount(wins); i++) {
                    var w = CFArrayGetValueAtIndex(wins, i);
                    var (p, s) = Frame(w);
                    if (Math.Abs(p.X - r.X) < 4 && Math.Abs(p.Y - r.Y) < 4 && Math.Abs(s.W - r.W) < 4 && Math.Abs(s.H - r.H) < 4) return CFRetain(w);
                }
            } finally { CFRelease(wins); }
        } finally { CFRelease(app); }
        return IntPtr.Zero;
    }

    static (CGPoint p, CGSize s) Frame(IntPtr w) {
        CGPoint p = default; CGSize s = default;
        if (AXUIElementCopyAttributeValue(w, K("AXPosition"), out var pv) == 0 && pv != IntPtr.Zero) { AXValueGetValue(pv, 1, out p); CFRelease(pv); }
        if (AXUIElementCopyAttributeValue(w, K("AXSize"), out var sv) == 0 && sv != IntPtr.Zero) { AXValueGetSize(sv, 2, out s); CFRelease(sv); }
        return (p, s);
    }
    static void Set(IntPtr w, CGPoint p, CGSize s, bool move) {
        if (move) { var pv = AXValueCreate(1, ref p); AXUIElementSetAttributeValue(w, K("AXPosition"), pv); CFRelease(pv); }
        var sv = AXValueCreateSize(2, ref s); AXUIElementSetAttributeValue(w, K("AXSize"), sv); CFRelease(sv);
    }

    static HashSet<int> robloxPids = new(); static DateTime pidsAt;
    static bool IsRoblox(int pid) {
        if ((DateTime.UtcNow - pidsAt).TotalSeconds > 2) { try { robloxPids = Procs.Os.List().Select(r => (int)r.Pid).ToHashSet(); } catch { } pidsAt = DateTime.UtcNow; }
        return robloxPids.Contains(pid);
    }

    public static void Loop() {
        bool down = false; IntPtr win = IntPtr.Zero; CGRect start = default; CGPoint m0 = default;
        bool left = false, right = false, top = false, bottom = false;
        const double edge = 7, minW = 80, minH = 30;
        while (true) {
            try {
                if (!AccountSettings.Get().UnlockSize || !AXIsProcessTrusted()) { if (win != IntPtr.Zero) { CFRelease(win); win = IntPtr.Zero; } down = false; Thread.Sleep(600); continue; }
                bool pressed = CGEventSourceButtonState(0, 0);
                if (pressed && !down) {
                    down = true;
                    var m = Mouse();
                    if (WindowAt(m, edge) is { } hit && IsRoblox(hit.pid)) {
                        var r = hit.r;
                        left = Math.Abs(m.X - r.X) <= edge; right = Math.Abs(m.X - (r.X + r.W)) <= edge;
                        top = Math.Abs(m.Y - r.Y) <= 4; bottom = Math.Abs(m.Y - (r.Y + r.H)) <= edge;
                        if (left || right || top || bottom) { win = AxWindow(hit.pid, r); start = r; m0 = m; }
                    }
                } else if (!pressed && down) {
                    down = false; if (win != IntPtr.Zero) { CFRelease(win); win = IntPtr.Zero; }
                }
                if (down && win != IntPtr.Zero) {
                    var m = Mouse(); double dx = m.X - m0.X, dy = m.Y - m0.Y;
                    double L = start.X, T = start.Y, R = start.X + start.W, B = start.Y + start.H;
                    if (left) L = Math.Min(start.X + dx, R - minW);
                    if (right) R = Math.Max(R + dx, L + minW);
                    if (top) T = Math.Min(start.Y + dy, B - minH);
                    if (bottom) B = Math.Max(B + dy, T + minH);
                    var (_, now) = Frame(win);
                    // only when Roblox is holding it bigger than the mouse says: in normal sizes macOS does it itself
                    if (now.W > R - L + 1 || now.H > B - T + 1) Set(win, new CGPoint { X = L, Y = T }, new CGSize { W = R - L, H = B - T }, left || top);
                    Thread.Sleep(8);
                } else Thread.Sleep(25);
            } catch { Thread.Sleep(300); }
        }
    }
}
