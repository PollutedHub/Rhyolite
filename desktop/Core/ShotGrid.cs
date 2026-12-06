using SkiaSharp;
namespace Rhyolite.Core;

/// One picture of every running Roblox side by side, each with its account's name (Telegram /grid and the
/// scheduled screenshots). Windows: works while they're behind other windows; Mac: needs Screen Recording.
public static class ShotGrid {
    public static async Task<(byte[]? jpeg, int count, int missing)> Make(List<Proc> procs) {
        procs = procs.Where(p => p.HasWindow || p.Headless).ToList();
        if (procs.Count == 0) return (null, 0, 0);
        int per = procs.Count <= 4 ? 640 : procs.Count <= 9 ? 480 : 360;
        // each picture, a few at a time (each one asks a Roblox to draw)
        var frames = new ScreenMirror.Frame?[procs.Count];
        using (var gate = new SemaphoreSlim(3))
            await Task.WhenAll(procs.Select(async (p, i) => {
                await gate.WaitAsync();
                try { frames[i] = await Task.Run(() => ScreenMirror.Capture(p.Pid, per, 75)).WaitAsync(TimeSpan.FromSeconds(8)); } catch { } finally { gate.Release(); }
            }));
        var ok = Enumerable.Range(0, procs.Count).Where(i => frames[i] != null).ToList();
        if (ok.Count == 0) return (null, procs.Count, procs.Count);
        int cols = (int)Math.Ceiling(Math.Sqrt(ok.Count)), rows = (int)Math.Ceiling(ok.Count / (double)cols);
        int cellW = per, cellH = per * 9 / 16, label = 28, gap = 6;
        int W = cols * cellW + (cols + 1) * gap, H = rows * (cellH + label) + (rows + 1) * gap;
        using var surface = SKSurface.Create(new SKImageInfo(W, H));
        var c = surface.Canvas;
        c.Clear(new SKColor(18, 20, 24));
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true, TextSize = 16, Typeface = SKTypeface.FromFamilyName(null, SKFontStyle.Bold) };
        using var dim = new SKPaint { Color = new SKColor(255, 255, 255, 150), IsAntialias = true, TextSize = 13 };
        for (int k = 0; k < ok.Count; k++) {
            int i = ok[k]; var p = procs[i]; var f = frames[i]!;
            int x = gap + (k % cols) * (cellW + gap), y = gap + (k / cols) * (cellH + label + gap);
            using var bmp = SKBitmap.Decode(f.Jpeg);
            if (bmp != null) {
                // fitted into the cell, keeping its shape
                double s = Math.Min(cellW / (double)bmp.Width, cellH / (double)bmp.Height);
                int w = (int)(bmp.Width * s), h = (int)(bmp.Height * s);
                c.DrawBitmap(bmp, new SKRect(x + (cellW - w) / 2, y + (cellH - h) / 2, x + (cellW - w) / 2 + w, y + (cellH - h) / 2 + h));
            }
            var name = p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox " + p.Pid;
            c.DrawText(name, x + 4, y + cellH + 19, text);
            var game = p.Game != "" ? p.Game : p.PlaceId != 0 ? "Place " + p.PlaceId : "Main menu";
            float nameW = text.MeasureText(name);
            c.DrawText(" · " + (game.Length > 34 ? game[..34] + "…" : game), x + 4 + nameW, y + cellH + 19, dim);
        }
        using var img = surface.Snapshot(); using var data = img.Encode(SKEncodedImageFormat.Jpeg, 80);
        return (data.ToArray(), procs.Count, procs.Count - ok.Count);
    }
}
