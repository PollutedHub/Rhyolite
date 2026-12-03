using System.Runtime.InteropServices;
using SkiaSharp;
namespace Rhyolite.Core;

/// A Roblox window's picture (as a JPEG, for the phone app) and putting the phone's taps / drags / typing
/// into it as real mouse and keyboard input. Windows: PrintWindow + SendInput. macOS: CoreGraphics
/// (needs Screen Recording for the picture and Accessibility for the input, both in System Settings >
/// Privacy & Security). Linux has no Roblox client of its own, so neither works there.
public static class ScreenMirror {
    public sealed record Frame(byte[] Jpeg, int W, int H);

    /// the window's picture, scaled to at most maxW wide; null when there's nothing to show
    public static Frame? Capture(uint pid, int maxW, int quality) {
        try {
            if (OperatingSystem.IsWindows()) return WinCapture(pid, maxW, quality);
            if (OperatingSystem.IsMacOS()) return MacCapture(pid, maxW, quality);
        } catch { }
        return null;
    }

    /// x, y are 0..1 across the window's picture. ev: down / move / up / wheel (dy) / text / key (Roblox-style key
    /// name: Return, Escape, Tab, Backspace, Space). Returns "" or why it couldn't.
    public static string Input(uint pid, string ev, double x, double y, double dy = 0, string text = "") {
        try {
            if (OperatingSystem.IsWindows()) return WinInput(pid, ev, x, y, dy, text);
            if (OperatingSystem.IsMacOS()) return MacInput(pid, ev, x, y, dy, text);
        } catch (Exception e) { return e.Message; }
        return "Controlling Roblox from the phone works on Windows and Mac";
    }

    static Frame Encode(SKBitmap full, int maxW, int quality) {
        double k = Math.Min(1, maxW / (double)full.Width);
        int w = Math.Max(1, (int)(full.Width * k)), h = Math.Max(1, (int)(full.Height * k));
        using var small = k < 1 ? new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque)) : null;
        if (small != null) full.ScalePixels(small, SKFilterQuality.Low);
        using var img = SKImage.FromBitmap(small ?? full);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, quality);
        return new Frame(data.ToArray(), w, h);
    }

    /* ======================= Windows ======================= */
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPels, YPels; public uint ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct INPUT { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public MOUSEINPUT Mi; [FieldOffset(8)] public KEYBDINPUT Ki; }

    [DllImport("gdi32")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr prev);

    /// a picture in memory GDI can draw into, kept between frames (making one each frame costs time)
    sealed class Dib {
        public readonly IntPtr Dc, Bmp, Old, Bits; public readonly int W, H;
        public Dib(int w, int h) {
            W = w; H = h;
            var screen = GetDC(IntPtr.Zero);
            Dc = CreateCompatibleDC(screen); ReleaseDC(IntPtr.Zero, screen);
            var bi = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            Bmp = CreateDIBSection(Dc, ref bi, 0, out Bits, IntPtr.Zero, 0);
            Old = SelectObject(Dc, Bmp);
            SetStretchBltMode(Dc, 4); SetBrushOrgEx(Dc, 0, 0, IntPtr.Zero); // HALFTONE: smooth when shrinking
        }
        public void Free() { SelectObject(Dc, Old); DeleteObject(Bmp); DeleteDC(Dc); }
    }
    static readonly Dictionary<(int, int), Dib> dibs = new();
    static readonly object capLock = new();
    static readonly Dictionary<(int, int), DateTime> dibUsed = new();
    /// a buffer of this size (kept for next time). Old sizes are freed only before a picture starts (Trim), never
    /// while one is being made: freeing a buffer still being drawn into crashed the app.
    static Dib DibOf(int w, int h) {
        dibUsed[(w, h)] = DateTime.UtcNow;
        if (dibs.TryGetValue((w, h), out var d)) return d;
        return dibs[(w, h)] = new Dib(w, h);
    }
    static void TrimDibs() {
        if (dibs.Count <= 6) return;
        foreach (var k in dibUsed.OrderBy(kv => kv.Value).Take(dibs.Count - 4).Select(kv => kv.Key).ToList()) {
            if (dibs.Remove(k, out var x)) x.Free();
            dibUsed.Remove(k);
        }
    }
    /// Roblox windows whose on-screen copy came out black (some graphics setups): PrintWindow for them for a while
    static readonly Dictionary<uint, DateTime> blackUntil = new();

    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmBounds(IntPtr h, int attr, out Win32.Rect r, int size);

    /// nothing else is over the window's picture (another window, the taskbar): then it can be copied straight off
    /// the screen, the quickest way. Goes up through every window above it.
    static bool Uncovered(IntPtr h, uint pid, int w, int ht) {
        var o = new POINT(); ClientToScreen(h, ref o);
        int L = o.X, T = o.Y, R = o.X + w, B = o.Y + ht;
        var top = GetAncestor(h, 2);
        for (var x = GetWindow(top, 3); x != IntPtr.Zero; x = GetWindow(x, 3)) {
            if (!IsWindowVisible(x) || Win32.IsIconic(x)) continue;
            // click-through overlays (game / GPU overlays) draw nothing solid
            if (((long)GetWindowLongPtr(x, -20) & 0x20) != 0) continue;
            if (DwmGetWindowAttribute(x, 14, out int cloaked, 4) == 0 && cloaked != 0) continue;
            // its visible bounds (without the invisible resize border around it)
            if (DwmBounds(x, 9, out var r, 16) != 0 && !GetWindowRect(x, out r)) continue;
            if (r.R <= r.L || r.B <= r.T) continue;
            if (r.L < R && r.R > L && r.T < B && r.B > T) return false;
        }
        return true;
    }

    static unsafe bool Black(Dib d) {
        var px = (uint*)d.Bits; long n = (long)d.W * d.H;
        for (int i = 1; i <= 24; i++) if ((px[n * i / 25] & 0xFFFFFF) != 0) return false;
        return true;
    }

    static Frame? WinCapture(uint pid, int maxW, int quality) {
        var h = Win32.RobloxWindow(pid);
        if (h == IntPtr.Zero || Win32.IsIconic(h) || !GetClientRect(h, out var r)) return null;
        int w = r.R - r.L, ht = r.B - r.T;
        if (w < 8 || ht < 8) return null;
        double k = Math.Min(1, maxW / (double)w);
        int tw = Math.Max(1, (int)(w * k)), th = Math.Max(1, (int)(ht * k));
        lock (capLock) {
            TrimDibs();
            var small = DibOf(tw, th);
            bool ok = false;
            if (!(blackUntil.TryGetValue(pid, out var until) && until > DateTime.UtcNow) && Uncovered(h, pid, w, ht)) {
                var o = new POINT(); ClientToScreen(h, ref o);
                var screen = GetDC(IntPtr.Zero);
                try { ok = StretchBlt(small.Dc, 0, 0, tw, th, screen, o.X, o.Y, w, ht, 0x00CC0020); } finally { ReleaseDC(IntPtr.Zero, screen); }
                if (ok && Black(small)) { ok = false; blackUntil[pid] = DateTime.UtcNow.AddSeconds(15); }
            }
            if (!ok) {
                // covered, or behind something: the window's own picture through Windows.Graphics.Capture
                if (Core.WinCapture.Capture(GetAncestor(h, 2), h, maxW, quality) is { } wgc) return wgc;
                // (older Windows) PW_CLIENTONLY | PW_RENDERFULLCONTENT
                var full = tw == w && th == ht ? small : DibOf(w, ht);
                if (!PrintWindow(h, full.Dc, 1 | 2)) return null;
                if (full != small) StretchBlt(small.Dc, 0, 0, tw, th, full.Dc, 0, 0, w, ht, 0x00CC0020);
            }
            using var pic = new SKBitmap();
            pic.InstallPixels(new SKImageInfo(tw, th, SKColorType.Bgra8888, SKAlphaType.Opaque), small.Bits, tw * 4);
            using var img = SKImage.FromBitmap(pic);
            using var data = img.Encode(SKEncodedImageFormat.Jpeg, quality);
            return new Frame(data.ToArray(), tw, th);
        }
    }

    static void Mouse(uint flags, uint data = 0) {
        var i = new INPUT { Type = 0, Mi = new MOUSEINPUT { Flags = flags, Data = data } };
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }
    static void Key(ushort vk, bool up) {
        var i = new INPUT { Type = 1, Ki = new KEYBDINPUT { Vk = vk, Flags = up ? 2u : 0u } };
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }
    static void Unicode(char c) {
        var d = new INPUT { Type = 1, Ki = new KEYBDINPUT { Scan = c, Flags = 4 } };
        var u = new INPUT { Type = 1, Ki = new KEYBDINPUT { Scan = c, Flags = 4 | 2 } };
        SendInput(2, new[] { d, u }, Marshal.SizeOf<INPUT>());
    }
    /// keys by name: (virtual key, scan code, extended). Held keys (walking, jumping, turning the camera) and taps.
    static (ushort vk, ushort sc, bool ext) WinKey(string key) => key switch {
        "W" => (0x57, 0x11, false), "A" => (0x41, 0x1E, false), "S" => (0x53, 0x1F, false), "D" => (0x44, 0x20, false),
        "I" => (0x49, 0x17, false), "O" => (0x4F, 0x18, false), "E" => (0x45, 0x12, false), "Shift" => (0x10, 0x2A, false),
        "Space" => (0x20, 0x39, false), "Return" => (0x0D, 0x1C, false), "Escape" => (0x1B, 0x01, false), "Tab" => (0x09, 0x0F, false),
        "Backspace" => (0x08, 0x0E, false), "Slash" => (0xBF, 0x35, false),
        "Up" => (0x26, 0x48, true), "Down" => (0x28, 0x50, true), "Left" => (0x25, 0x4B, true), "Right" => (0x27, 0x4D, true),
        _ => (0, 0, false),
    };
    static void Scan(ushort sc, bool ext, bool up) {
        var i = new INPUT { Type = 1, Ki = new KEYBDINPUT { Scan = sc, Flags = 8u | (ext ? 1u : 0u) | (up ? 2u : 0u) } };
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    static IntPtr Lp(int x, int y) => (IntPtr)((y << 16) | (x & 0xFFFF));
    static IntPtr KeyLp(ushort sc, bool ext, bool up) => (IntPtr)(long)(1u | ((uint)sc << 16) | (ext ? 1u << 24 : 0) | (up ? 3u << 30 : 0));
    /// which buttons the phone is holding, for the moves in between (games check them)
    static uint held;

    /// Roblox in front: real input (SendInput), what the game reads best (the camera too). Roblox behind other
    /// windows or not focused: its own window messages, so it's controlled where it is, the PC's own mouse and
    /// keyboard stay with whatever's being used there, and nothing's brought to the front.
    static string WinInput(uint pid, string ev, double x, double y, double dy, string text) {
        var h = Win32.RobloxWindow(pid);
        if (h == IntPtr.Zero) return "That Roblox's window isn't open";
        var top = GetAncestor(h, 2);
        bool front = Win32.GetForegroundWindow() == top;
        return front ? WinReal(h, ev, x, y, dy, text) : WinPosted(h, top, ev, x, y, dy, text);
    }

    static string WinPosted(IntPtr h, IntPtr top, string ev, double x, double y, double dy, string text) {
        // it takes input as if it were the active window (games ignore input while they think they're in the background)
        if (ev is "down" or "rdown" or "keydown" or "key" or "text") { PostMessage(top, 0x0006, (IntPtr)1, IntPtr.Zero); PostMessage(h, 0x0007, IntPtr.Zero, IntPtr.Zero); }
        if (ev is "keydown" or "keyup" or "key") {
            var (vk, sc, ext) = WinKey(text); if (vk == 0) return "";
            if (ev != "keyup") PostMessage(h, 0x0100, (IntPtr)vk, KeyLp(sc, ext, false));
            if (ev != "keydown") PostMessage(h, 0x0101, (IntPtr)vk, KeyLp(sc, ext, true));
            return "";
        }
        if (ev == "text") { foreach (var c in text) PostMessage(h, 0x0102, (IntPtr)c, (IntPtr)1); return ""; }
        if (!GetClientRect(h, out var r)) return "That Roblox's window isn't open";
        int cx = (int)Math.Round(Math.Clamp(x, 0, 1) * (r.R - r.L - 1)), cy = (int)Math.Round(Math.Clamp(y, 0, 1) * (r.B - r.T - 1));
        var lp = Lp(cx, cy);
        switch (ev) {
            case "move": PostMessage(h, 0x0200, (IntPtr)held, lp); break;
            case "down":
                // the pointer goes there first, and the game gets a moment to see what's under it, then the press
                PostMessage(h, 0x0200, (IntPtr)held, lp); Thread.Sleep(35);
                held |= 1; PostMessage(h, 0x0201, (IntPtr)held, lp); break;
            case "up": held &= ~1u; PostMessage(h, 0x0202, (IntPtr)held, lp); break;
            case "rdown": PostMessage(h, 0x0200, (IntPtr)held, lp); Thread.Sleep(35); held |= 2; PostMessage(h, 0x0204, (IntPtr)held, lp); break;
            case "rup": held &= ~2u; PostMessage(h, 0x0205, (IntPtr)held, lp); break;
            case "wheel": {
                var p = new POINT { X = cx, Y = cy }; ClientToScreen(h, ref p);
                PostMessage(h, 0x0200, (IntPtr)held, lp);
                PostMessage(h, 0x020A, (IntPtr)(((int)Math.Round(-dy) << 16) | (int)held), Lp(p.X, p.Y)); break;
            }
        }
        return "";
    }

    static string WinReal(IntPtr h, string ev, double x, double y, double dy, string text) {
        if (ev is "keydown" or "keyup") {
            var (_, sc, ext) = WinKey(text); if (sc == 0) return "";
            Scan(sc, ext, ev == "keyup");
            return "";
        }
        if (ev is "text" or "key") {
            if (ev == "key") { var (_, sc, ext) = WinKey(text); if (sc == 0) return ""; Scan(sc, ext, false); Scan(sc, ext, true); }
            else foreach (var c in text) Unicode(c);
            return "";
        }
        if (!GetClientRect(h, out var r)) return "That Roblox's window isn't open";
        var p = new POINT { X = (int)Math.Round(Math.Clamp(x, 0, 1) * (r.R - r.L - 1)), Y = (int)Math.Round(Math.Clamp(y, 0, 1) * (r.B - r.T - 1)) };
        ClientToScreen(h, ref p);
        // a real mouse move (games read moves as input, not just where the cursor is), then the button
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = Math.Max(2, GetSystemMetrics(78)), vh = Math.Max(2, GetSystemMetrics(79));
        int ax = (int)Math.Round((p.X - vx) * 65535.0 / (vw - 1)), ay = (int)Math.Round((p.Y - vy) * 65535.0 / (vh - 1));
        uint button = ev switch { "down" => 0x0002, "up" => 0x0004, "rdown" => 0x0008, "rup" => 0x0010, "wheel" => 0x0800, _ => 0 };
        var move = new INPUT { Type = 0, Mi = new MOUSEINPUT { Dx = ax, Dy = ay, Flags = 0x0001 | 0x8000 | 0x4000 } };
        SendInput(1, new[] { move }, Marshal.SizeOf<INPUT>());
        if (button == 0) return "";
        // the game sees the pointer arrive (and what's under it) before the press, so it presses the right thing
        if (ev is "down" or "rdown") Thread.Sleep(35);
        var b = new INPUT { Type = 0, Mi = new MOUSEINPUT { Flags = button, Data = button == 0x0800 ? unchecked((uint)(int)Math.Round(-dy)) : 0 } };
        SendInput(1, new[] { b }, Marshal.SizeOf<INPUT>());
        return "";
    }
    [DllImport("user32")] static extern int GetSystemMetrics(int i);

    /* ======================= macOS ======================= */
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string OBJC = "/usr/lib/libobjc.dylib";
    [StructLayout(LayoutKind.Sequential)] struct CGPoint { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct CGRect { public double X, Y, W, H; }
    [DllImport(CG)] static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeTo);
    [DllImport(CG)] static extern IntPtr CGWindowListCreateImage(CGRect bounds, uint option, uint window, uint imageOption);
    [DllImport(CG)] static extern nint CGImageGetWidth(IntPtr img);
    [DllImport(CG)] static extern nint CGImageGetHeight(IntPtr img);
    [DllImport(CG)] static extern nint CGImageGetBytesPerRow(IntPtr img);
    [DllImport(CG)] static extern nint CGImageGetBitsPerPixel(IntPtr img);
    [DllImport(CG)] static extern IntPtr CGImageGetDataProvider(IntPtr img);
    [DllImport(CG)] static extern IntPtr CGDataProviderCopyData(IntPtr provider);
    [DllImport(CG)] static extern bool CGRectMakeWithDictionaryRepresentation(IntPtr dict, out CGRect rect);
    [DllImport(CG)] static extern IntPtr CGEventCreateMouseEvent(IntPtr source, uint type, CGPoint at, uint button);
    [DllImport(CG)] static extern IntPtr CGEventCreateScrollWheelEvent(IntPtr source, uint units, uint count, int wheel1);
    [DllImport(CG)] static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort key, bool down);
    [DllImport(CG)] static extern void CGEventKeyboardSetUnicodeString(IntPtr ev, nuint length, [MarshalAs(UnmanagedType.LPWStr)] string text);
    [DllImport(CG)] static extern void CGEventPost(uint tap, IntPtr ev);
    [DllImport(CG)] static extern bool CGPreflightScreenCaptureAccess();
    [DllImport(CG)] static extern bool CGRequestScreenCaptureAccess();
    [DllImport(AS)] static extern bool AXIsProcessTrusted();
    [DllImport(CF)] static extern nint CFArrayGetCount(IntPtr arr);
    [DllImport(CF)] static extern IntPtr CFArrayGetValueAtIndex(IntPtr arr, nint i);
    [DllImport(CF)] static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(CF)] static extern bool CFNumberGetValue(IntPtr num, int type, out long value);
    [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string s, uint encoding);
    [DllImport(CF)] static extern IntPtr CFDataGetBytePtr(IntPtr data);
    [DllImport(CF)] static extern nint CFDataGetLength(IntPtr data);
    [DllImport(CF)] static extern void CFRelease(IntPtr obj);
    [DllImport(OBJC)] static extern IntPtr objc_getClass(string name);
    [DllImport(OBJC)] static extern IntPtr sel_registerName(string name);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] static extern IntPtr MsgPid(IntPtr cls, IntPtr sel, int pid);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] static extern bool MsgActivate(IntPtr obj, IntPtr sel, nuint options);

    static readonly Dictionary<string, IntPtr> keys = new();
    static IntPtr Key(string s) { lock (keys) { if (!keys.TryGetValue(s, out var k)) keys[s] = k = CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100); return k; } }
    static long Num(IntPtr dict, string key) { var v = CFDictionaryGetValue(dict, Key(key)); return v != IntPtr.Zero && CFNumberGetValue(v, 4, out var n) ? n : 0; }

    /// Roblox's main window: its id and where it is on screen (points, top-left origin)
    static (uint id, CGRect rect)? MacWindow(uint pid) {
        var list = CGWindowListCopyWindowInfo(1 | 16, 0); // on screen only, no desktop items
        if (list == IntPtr.Zero) return null;
        try {
            (uint, CGRect)? best = null; double area = 0;
            for (nint i = 0; i < CFArrayGetCount(list); i++) {
                var d = CFArrayGetValueAtIndex(list, i);
                if (Num(d, "kCGWindowOwnerPID") != pid || Num(d, "kCGWindowLayer") != 0) continue;
                var b = CFDictionaryGetValue(d, Key("kCGWindowBounds"));
                if (b == IntPtr.Zero || !CGRectMakeWithDictionaryRepresentation(b, out var r)) continue;
                if (r.W * r.H > area) { area = r.W * r.H; best = ((uint)Num(d, "kCGWindowNumber"), r); }
            }
            return best;
        } finally { CFRelease(list); }
    }

    static bool askedCapture;
    static Frame? MacCapture(uint pid, int maxW, int quality) {
        if (!CGPreflightScreenCaptureAccess()) { if (!askedCapture) { askedCapture = true; CGRequestScreenCaptureAccess(); } return null; }
        if (MacWindow(pid) is not { } win) return null;
        var nil = new CGRect { X = double.PositiveInfinity, Y = double.PositiveInfinity };
        var img = CGWindowListCreateImage(nil, 8, win.id, 1 | 16); // just this window, without its shadow, at 1x
        if (img == IntPtr.Zero) return null;
        try {
            int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img), row = (int)CGImageGetBytesPerRow(img);
            if (w < 8 || h < 8 || CGImageGetBitsPerPixel(img) != 32) return null;
            var data = CGDataProviderCopyData(CGImageGetDataProvider(img));
            if (data == IntPtr.Zero) return null;
            try {
                using var full = new SKBitmap();
                full.InstallPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), CFDataGetBytePtr(data), row);
                return Encode(full, maxW, quality);
            } finally { CFRelease(data); }
        } finally { CFRelease(img); }
    }

    public static string MacPermissionNote() => !OperatingSystem.IsMacOS() ? "" :
        !CGPreflightScreenCaptureAccess() ? "On the Mac: allow Rhyolite in System Settings > Privacy & Security > Screen Recording" :
        !AXIsProcessTrusted() ? "On the Mac: allow Rhyolite in System Settings > Privacy & Security > Accessibility to control Roblox" : "";

    static void Post(IntPtr ev) { if (ev == IntPtr.Zero) return; CGEventPost(0, ev); CFRelease(ev); }
    static void MacFront(uint pid) {
        var app = MsgPid(objc_getClass("NSRunningApplication"), sel_registerName("runningApplicationWithProcessIdentifier:"), (int)pid);
        if (app != IntPtr.Zero) MsgActivate(app, sel_registerName("activateWithOptions:"), 2); // ignoring other apps
    }
    static ushort MacKey(string key) => key switch { "Return" => 36, "Escape" => 53, "Tab" => 48, "Backspace" => 51, "Space" => 49, "Up" => 126, "Down" => 125, "Left" => 123, "Right" => 124, "Slash" => 44, _ => 0xffff };
    static bool dragging;

    static string MacInput(uint pid, string ev, double x, double y, double dy, string text) {
        if (!AXIsProcessTrusted()) return "On the Mac: allow Rhyolite in System Settings > Privacy & Security > Accessibility";
        if (MacWindow(pid) is not { } win) return "That Roblox's window isn't on screen on the Mac";
        if (ev is "keydown" or "keyup") {
            ushort k = text switch { "W" => 13, "A" => 0, "S" => 1, "D" => 2, "I" => 34, "O" => 31, "E" => 14, "Space" => 49, "Shift" => 56,
                "Left" => 123, "Right" => 124, "Down" => 125, "Up" => 126, _ => 0xffff };
            if (k == 0xffff) return "";
            if (ev == "keydown") MacFront(pid);
            Post(CGEventCreateKeyboardEvent(IntPtr.Zero, k, ev == "keydown"));
            return "";
        }
        if (ev is "text" or "key") {
            MacFront(pid);
            if (ev == "key") { var k = MacKey(text); if (k == 0xffff) return ""; Post(CGEventCreateKeyboardEvent(IntPtr.Zero, k, true)); Post(CGEventCreateKeyboardEvent(IntPtr.Zero, k, false)); }
            else foreach (var c in text) {
                foreach (var down in new[] { true, false }) {
                    var e = CGEventCreateKeyboardEvent(IntPtr.Zero, 0, down);
                    if (e == IntPtr.Zero) continue;
                    CGEventKeyboardSetUnicodeString(e, 1, c.ToString()); Post(e);
                }
            }
            return "";
        }
        var at = new CGPoint { X = win.rect.X + Math.Clamp(x, 0, 1) * win.rect.W, Y = win.rect.Y + Math.Clamp(y, 0, 1) * win.rect.H };
        switch (ev) {
            case "down": MacFront(pid); dragging = true; Post(CGEventCreateMouseEvent(IntPtr.Zero, 1, at, 0)); break;
            case "move": Post(CGEventCreateMouseEvent(IntPtr.Zero, dragging ? 6u : 5u, at, 0)); break;
            case "up": dragging = false; Post(CGEventCreateMouseEvent(IntPtr.Zero, 2, at, 0)); break;
            case "rdown": MacFront(pid); Post(CGEventCreateMouseEvent(IntPtr.Zero, 3, at, 1)); break;
            case "rup": Post(CGEventCreateMouseEvent(IntPtr.Zero, 4, at, 1)); break;
            case "wheel": Post(CGEventCreateMouseEvent(IntPtr.Zero, 5, at, 0)); Post(CGEventCreateScrollWheelEvent(IntPtr.Zero, 0, 1, (int)Math.Round(-dy / 40))); break;
        }
        return "";
    }
}
