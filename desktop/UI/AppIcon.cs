using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
namespace Rhyolite.UI;

/// The icon an installed program has (read from its .exe on Windows, its .app on a Mac), like Explorer shows it.
public static class AppIcon {
    static readonly ConcurrentDictionary<string, Task<Bitmap?>> cache = new(StringComparer.OrdinalIgnoreCase);
    public static Task<Bitmap?> Of(string path) => string.IsNullOrEmpty(path) ? Task.FromResult<Bitmap?>(null) : cache.GetOrAdd(path, p => Task.Run(() => {
        try { return OperatingSystem.IsWindows() ? FromExe(p) : OperatingSystem.IsMacOS() ? FromApp(p) : null; } catch { return null; }
    }));

    /* ---------- Windows ---------- */
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIconsW(string file, int index, int cx, int cy, IntPtr[] icons, uint[]? ids, uint n, uint flags);
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32")] static extern bool GetIconInfo(IntPtr h, out IconInfo info);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32")] static extern int GetObjectW(IntPtr h, int size, out Bmp bmp);
    [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BitmapInfo info, uint usage);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr w);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr w, IntPtr dc);
    [StructLayout(LayoutKind.Sequential)] struct IconInfo { public bool fIcon; public int x, y; public IntPtr mask, color; }
    [StructLayout(LayoutKind.Sequential)] struct Bmp { public int type, width, height, widthBytes; public ushort planes, bits; public IntPtr data; }
    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo { public int size, width, height; public ushort planes, bits; public int compression, imageSize, xppm, yppm, used, important; public int colors; }

    static Bitmap? FromExe(string exe) {
        if (!File.Exists(exe)) return null;
        var icons = new IntPtr[1];
        if (PrivateExtractIconsW(exe, 0, 128, 128, icons, null, 1, 0) == 0 || icons[0] == IntPtr.Zero) return null;
        try {
            if (!GetIconInfo(icons[0], out var info)) return null;
            try {
                if (info.color == IntPtr.Zero || GetObjectW(info.color, Marshal.SizeOf<Bmp>(), out var bm) == 0) return null;
                int w = bm.width, h = bm.height;
                var bi = new BitmapInfo { size = 40, width = w, height = -h, planes = 1, bits = 32 };
                var px = new byte[w * h * 4];
                var dc = GetDC(IntPtr.Zero);
                try { if (GetDIBits(dc, info.color, 0, (uint)h, px, ref bi, 0) == 0) return null; } finally { ReleaseDC(IntPtr.Zero, dc); }
                if (!px.Where((_, i) => i % 4 == 3).Any(a => a != 0)) for (int i = 3; i < px.Length; i += 4) px[i] = 255; // no transparency in it
                var wb = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                using (var fb = wb.Lock()) for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
                return wb;
            } finally { if (info.color != IntPtr.Zero) DeleteObject(info.color); if (info.mask != IntPtr.Zero) DeleteObject(info.mask); }
        } finally { DestroyIcon(icons[0]); }
    }

    /* ---------- macOS: the app's .icns, turned into a picture by sips ---------- */
    static Bitmap? FromApp(string app) {
        var res = Path.Combine(app, "Contents", "Resources");
        string? icns = null;
        try {
            var plist = File.ReadAllText(Path.Combine(app, "Contents", "Info.plist"));
            var m = System.Text.RegularExpressions.Regex.Match(plist, @"<key>CFBundleIconFile</key>\s*<string>([^<]+)</string>");
            if (m.Success) { icns = Path.Combine(res, m.Groups[1].Value); if (!icns.EndsWith(".icns")) icns += ".icns"; }
        } catch { }
        if (icns == null || !File.Exists(icns)) icns = Directory.Exists(res) ? Directory.GetFiles(res, "*.icns").FirstOrDefault() : null;
        if (icns == null) return null;
        var png = Path.Combine(Path.GetTempPath(), "rhyolite-icon-" + Math.Abs(app.GetHashCode()) + ".png");
        using (var p = Process.Start(new ProcessStartInfo("sips", ["-s", "format", "png", "-Z", "128", icns, "--out", png]) { RedirectStandardOutput = true, RedirectStandardError = true })) p?.WaitForExit(5000);
        if (!File.Exists(png)) return null;
        try { using var f = File.OpenRead(png); return new Bitmap(f); } finally { try { File.Delete(png); } catch { } }
    }
}
