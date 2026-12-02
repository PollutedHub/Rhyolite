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

    /* ---------- Roblox's / Studio's own icon, even when they aren't installed ---------- */
    // read from Roblox's installer: just its resources part (about 300 KB), then kept in the app's folder
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60), DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader" } } };
    static readonly ConcurrentDictionary<string, Task<Bitmap?>> official = new();
    public static Task<Bitmap?> Official(string kind) => official.GetOrAdd(kind, k => Task.Run(async () => {
        var file = Rhyolite.Core.Paths.File($"icon-{k.ToLowerInvariant()}.png");
        try { if (File.Exists(file)) return new Bitmap(file); } catch { }
        try {
            var png = await FromInstaller(k == "Studio" ? "WindowsStudio64" : "WindowsPlayer", k == "Studio" ? "RobloxStudioInstaller.exe" : "RobloxPlayerInstaller.exe");
            if (png == null) { official.TryRemove(k, out _); return null; }
            File.WriteAllBytes(file, png);
            return new Bitmap(new MemoryStream(png));
        } catch { official.TryRemove(k, out _); return null; }
    }));
    static async Task<byte[]> Range(string url, long from, long to) {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
        using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        r.EnsureSuccessStatusCode();
        if (r.StatusCode == System.Net.HttpStatusCode.PartialContent) return await r.Content.ReadAsByteArrayAsync();
        // the server sent the whole file: read up to the part wanted
        await using var s = await r.Content.ReadAsStreamAsync();
        var buf = new byte[to + 1]; int got = 0, n;
        while (got < buf.Length && (n = await s.ReadAsync(buf.AsMemory(got))) > 0) got += n;
        return buf[(int)from..got];
    }
    static async Task<byte[]?> FromInstaller(string channel, string file) {
        var ver = System.Text.Json.Nodes.JsonNode.Parse(await http.GetStringAsync($"https://clientsettings.roblox.com/v2/client-version/{channel}"))?["clientVersionUpload"]?.GetValue<string>();
        if (ver == null) return null;
        var url = $"{Rhyolite.Core.Installer.Cdn}/{ver}-{file}";
        var h = await Range(url, 0, 4095);
        int pe = BitConverter.ToInt32(h, 0x3c), n = BitConverter.ToUInt16(h, pe + 6), opt = BitConverter.ToUInt16(h, pe + 20), sh = pe + 24 + opt;
        for (int i = 0; i < n; i++) {
            int o = sh + i * 40;
            if (System.Text.Encoding.ASCII.GetString(h, o, 5) != ".rsrc") continue;
            uint va = BitConverter.ToUInt32(h, o + 12), size = BitConverter.ToUInt32(h, o + 16), raw = BitConverter.ToUInt32(h, o + 20);
            if (size > 4 << 20) return null;
            var d = await Range(url, raw, raw + size - 1);
            (uint id, uint off)[] Entries(uint at) { int nn = BitConverter.ToUInt16(d, (int)at + 12) + BitConverter.ToUInt16(d, (int)at + 14); return Enumerable.Range(0, nn).Select(k => (BitConverter.ToUInt32(d, (int)at + 16 + k * 8), BitConverter.ToUInt32(d, (int)at + 20 + k * 8))).ToArray(); }
            byte[] Leaf(uint at) {
                while (true) {
                    var e = Entries(at)[0];
                    if ((e.off & 0x80000000) != 0) { at = e.off & 0x7fffffff; continue; }
                    uint rva = BitConverter.ToUInt32(d, (int)e.off), sz = BitConverter.ToUInt32(d, (int)e.off + 4);
                    return d[(int)(rva - va)..(int)(rva - va + sz)];
                }
            }
            var types = Entries(0).ToDictionary(e => e.id, e => e.off & 0x7fffffff);
            if (!types.TryGetValue(3, out var iconDir) || !types.TryGetValue(14, out var groupDir)) return null;
            var icons = Entries(iconDir).ToDictionary(e => e.id, e => e.off & 0x7fffffff);
            var grp = Leaf(groupDir);
            int count = BitConverter.ToUInt16(grp, 4); int bestW = -1; uint bestId = 0;
            for (int k = 0; k < count; k++) { int w = grp[6 + k * 14]; if (w == 0) w = 256; uint id = BitConverter.ToUInt16(grp, 6 + k * 14 + 12); if (w > bestW) { bestW = w; bestId = id; } }
            var img = Leaf(icons[bestId]);
            return img.Length > 8 && img[0] == 0x89 && img[1] == (byte)'P' ? img : null; // the big one is a PNG
        }
        return null;
    }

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
