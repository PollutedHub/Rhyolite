using System.IO.Compression;
using System.Numerics;
using SkiaSharp;
namespace Rhyolite.UI;

/// Draws the Space theme: the far sky (painted once by SpaceBake, kept on disk) for where the camera looks, as meshes
/// of small triangles over the six cube faces and the close-ups (that's what makes the perspective; works with a
/// graphics card or without), its stars sharp; then what you're flying past: near stars sliding by and planets coming
/// out of the distance. Black until it's ready: never a grey wash.
static class SpacePano {
    public sealed class Sky {
        public SKImage[] Faces = [], Patches = [];
        /// each world's pictures (planet, rings behind, rings in front), painted one world at a time: null until then
        public SKImage?[]?[] Worlds = new SKImage?[]?[SpaceBake.Worlds.Length];
        /// where in each world picture there's anything (the rest is see-through: never drawn)
        public SKRectI[]?[] Boxes = new SKRectI[]?[SpaceBake.Worlds.Length];
        public List<SKBitmap> Keep = new();   // the pixels the pictures above are made from (kept alive with them)
    }
    public static volatile Sky? Ready;
    public static volatile SpaceBake.Star[]? Stars;
    public static string CacheDir = "";
    public const int FaceSize = 1536, WorldSize = 2048;
    public static bool WorldReady(int w) => Ready is { } s && w >= 0 && w < s.Worlds.Length && s.Worlds[w] != null;
    public const float Fov = .42f;   // half the view's height, as a tangent
    static Task? work;

    /// gets the sky ready in the background: from disk when it's been painted before, else painted now (a few seconds)
    public static void Start() {
        if (work != null) return;
        work = Task.Run(() => {
            try {
                Stars = SpaceBake.Stars();
                Directory.CreateDirectory(CacheDir);
                var sky = new Sky();
                sky.Faces = Enumerable.Range(0, 6).Select(f => Load(sky, $"face{f}-{FaceSize}", () => SpaceBake.Face(f, FaceSize, default))).ToArray();
                sky.Patches = SpaceBake.Patches.Select((p, k) => Load(sky, $"patch{k}-{p.Size}", () => SpaceBake.Patch(p, default))).ToArray();
                Ready = sky;
                // the planets after the sky (each one can fly by as soon as it's painted)
                for (int w = 0; w < SpaceBake.Worlds.Length; w++) {
                    int world = w;
                    var layers = new SKImage?[3];
                    layers[0] = Load(sky, $"world{w}-body-{WorldSize}", () => SpaceBake.PlanetSprite(world, WorldSize, 1, default));
                    if (SpaceBake.Worlds[w].RingOut > 0) {
                        layers[1] = Load(sky, $"world{w}-ringsback-{WorldSize}", () => SpaceBake.PlanetSprite(world, WorldSize, 2, default));
                        layers[2] = Load(sky, $"world{w}-ringsfront-{WorldSize}", () => SpaceBake.PlanetSprite(world, WorldSize, 3, default));
                    }
                    sky.Boxes[w] = layers.Select(Box).ToArray();
                    sky.Worlds[w] = layers;
                }
                // older paintings: not needed any more
                foreach (var f in Directory.GetFiles(CacheDir)) if (!Path.GetFileName(f).Contains($".look{SpaceBake.Look}.")) try { File.Delete(f); } catch { }
            } catch (Exception e) { try { Rhyolite.Program.LogCrash(3, "space sky", e); } catch { } }
        });
    }
    /// the smallest box holding everything in a picture that isn't fully see-through
    static SKRectI Box(SKImage? img) {
        if (img == null) return SKRectI.Empty;
        using var pm = img.PeekPixels();
        if (pm == null) return new SKRectI(0, 0, img.Width, img.Height);
        int w = img.Width, h = img.Height, x0 = w, y0 = h, x1 = -1, y1 = -1;
        var span = pm.GetPixelSpan(); int rb = pm.RowBytes;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (span[y * rb + x * 4 + 3] > 1) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        return x1 < 0 ? SKRectI.Empty : new SKRectI(x0, y0, x1 + 1, y1 + 1);
    }
    /// a painted picture from disk (raw pixels, compressed), or painted and saved
    static SKImage Load(Sky sky, string name, Func<SKBitmap> paint) {
        var file = Path.Combine(CacheDir, $"{name}.look{SpaceBake.Look}.bin");
        SKBitmap? bmp = null;
        try {
            if (File.Exists(file)) {
                using var fs = File.OpenRead(file); using var z = new DeflateStream(fs, CompressionMode.Decompress); using var br = new BinaryReader(z);
                int w = br.ReadInt32(), h = br.ReadInt32();
                if (w < 1 || h < 1 || w > 8192 || h > 8192) throw new InvalidDataException();
                bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
                var span = bmp.GetPixelSpan();
                unsafe { fixed (byte* p = span) { var dst = new Span<byte>(p, span.Length); int got = 0; while (got < dst.Length) { int n = z.Read(dst[got..]); if (n <= 0) throw new EndOfStreamException(); got += n; } } }
            }
        } catch { bmp?.Dispose(); bmp = null; try { File.Delete(file); } catch { } }
        if (bmp == null) {
            bmp = paint();
            try {
                using var fs = File.Create(file); using var z = new DeflateStream(fs, CompressionLevel.Fastest); using var bw = new BinaryWriter(z);
                bw.Write(bmp.Width); bw.Write(bmp.Height); bw.Write(bmp.GetPixelSpan());
            } catch { try { File.Delete(file); } catch { } }
        }
        bmp.SetImmutable();
        sky.Keep.Add(bmp);
        return SKImage.FromBitmap(bmp);
    }

    /* =================== what's near: stars and planets you pass (moved by SpaceView) =================== */
    /// in the camera's own space: x right, y up, z ahead (distance)
    public struct NearStar { public float X, Y, Z, Mag; public byte C; }
    public struct NearWorld { public int World, Id; public float X, Y, Z, R, Hover, LabelX, LabelY; public string? Label; }
    static readonly SKColor[] StarTints = { new(160, 190, 255), new(210, 225, 255), new(255, 250, 242), new(255, 225, 180), new(255, 180, 130) };

    /* =================== drawing =================== */
    /// the camera: where it looks (yaw, pitch, radians); K: pixels per unit at distance 1 (so FOV), (Cx, Cy) the middle
    /// of the view on the canvas; W x H the canvas (for skipping what's off it)
    readonly struct Cam {
        public readonly Vector3 Fw, Rt, Up; public readonly float W, H, K, Cx, Cy;
        public Cam(float w, float h, float k, float yaw, float pitch) {
            W = w; H = h; K = k; Cx = w / 2; Cy = h / 2;
            Fw = SpaceBake.DirOf(yaw, pitch);
            Rt = Vector3.Normalize(Vector3.Cross(new Vector3(0, 1, 0), Fw)); Up = Vector3.Cross(Fw, Rt);
        }
        /// a point (or direction) to the screen; false when it's behind or too far round to the side (projected, points
        /// nearly beside the camera land millions of pixels away: never drawn)
        public bool Project(Vector3 p, out SKPoint s) {
            float len = p.Length(), z = Vector3.Dot(p, Fw);
            if (len <= 0 || z < .3f * len) { s = default; return false; }
            return Screen(Vector3.Dot(p, Rt), Vector3.Dot(p, Up), z, out s);
        }
        /// camera space (x right, y up, z ahead) to the screen
        public bool Screen(float x, float y, float z, out SKPoint s) {
            if (z <= 1e-3f) { s = default; return false; }
            s = new SKPoint(Cx + x / z * K, Cy - y / z * K);
            return MathF.Abs(s.X) < 30000 && MathF.Abs(s.Y) < 30000;
        }
    }
    /// pixels per unit for a view h tall
    public static float KFor(float h) => h / (2 * Fov);

    const int Grid = 24;
    /// one picture laid over the sky: corner(a, b) gives the 3D point for a, b in -1..1 (on a flat square, so straight
    /// lines stay straight). Its own buffers each time (two draws at once must never share them)
    static void Mesh(SKCanvas c, in Cam cam, SKImage img, Func<float, float, Vector3> corner, SKPaint paint) {
        int n = Grid + 1;
        var pos = new SKPoint[n * n]; var tex = new SKPoint[n * n]; var ok = new bool[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) {
                float a = i / (float)Grid * 2 - 1, b = j / (float)Grid * 2 - 1;
                int k = j * n + i;
                ok[k] = cam.Project(corner(a, b), out pos[k]);
                tex[k] = new SKPoint((a + 1) / 2 * img.Width, (b + 1) / 2 * img.Height);
            }
        var triP = new List<SKPoint>(); var triT = new List<SKPoint>();
        float W = cam.W, H = cam.H;
        for (int j = 0; j < Grid; j++)
            for (int i = 0; i < Grid; i++) {
                int k0 = j * n + i, k1 = k0 + 1, k2 = k0 + n, k3 = k2 + 1;
                if (!(ok[k0] && ok[k1] && ok[k2] && ok[k3])) continue;
                var p0 = pos[k0]; var p1 = pos[k1]; var p2 = pos[k2]; var p3 = pos[k3];
                if (Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X)) < 0 || Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X)) > W ||
                    Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y)) < 0 || Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y)) > H) continue;
                triP.Add(p0); triP.Add(p1); triP.Add(p3); triT.Add(tex[k0]); triT.Add(tex[k1]); triT.Add(tex[k3]);
                triP.Add(p0); triP.Add(p3); triP.Add(p2); triT.Add(tex[k0]); triT.Add(tex[k3]); triT.Add(tex[k2]);
            }
        if (triP.Count == 0) return;
        using var sh = img.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        paint.Shader = sh;
        c.DrawVertices(SKVertexMode.Triangles, triP.ToArray(), triT.ToArray(), null, paint);
        paint.Shader = null;
    }

    sealed record Spr(SKImage Dot, SKImage Halo, SKImage SpikeH, SKImage SpikeV, SKImage[] Dots, List<SKBitmap> Keep);
    // dots ready at their own sizes (drawn 1:1, nothing to scale): sigma .5, .6, ... 1.6 pixels
    const float DotStep = .1f, DotMin = .5f; const int DotCount = 12;
    static readonly Lazy<Spr> Sprites = new(() => {
        var keep = new List<SKBitmap>();
        SKImage Alpha(int w, int h, Func<float, float, float> f) {
            var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul));
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor(0, 0, 0, (byte)Math.Clamp(f(x + .5f - w / 2f, y + .5f - h / 2f) * 255 + .5f, 0, 255)));
            bmp.SetImmutable(); keep.Add(bmp);
            return SKImage.FromBitmap(bmp);
        }
        var dots = Enumerable.Range(0, DotCount).Select(i => { float sg = DotMin + i * DotStep; int n = 2 * (int)MathF.Ceiling(sg * 3) + 2; return Alpha(n, n, (x, y) => MathF.Exp(-(x * x + y * y) / (2 * sg * sg))); }).ToArray();
        return new Spr(Alpha(32, 32, (x, y) => MathF.Exp(-(x * x + y * y) / (2 * 16))),                       // sigma 4
                       Alpha(64, 64, (x, y) => MathF.Exp(-MathF.Sqrt(x * x + y * y) / 4) * Math.Clamp((32 - MathF.Sqrt(x * x + y * y)) / 8, 0, 1)),
                       Alpha(128, 8, (x, y) => MathF.Exp(-MathF.Abs(x) / 16) * MathF.Exp(-y * y * .6f) * Math.Clamp((64 - MathF.Abs(x)) / 16, 0, 1)),
                       Alpha(8, 128, (x, y) => MathF.Exp(-MathF.Abs(y) / 16) * MathF.Exp(-x * x * .6f) * Math.Clamp((64 - MathF.Abs(y)) / 16, 0, 1)),
                       dots, keep);
    }, LazyThreadSafetyMode.ExecutionAndPublication);
    /// a dot of about this sigma (pixels), centred on q: the nearest ready-made size, drawn 1:1 (fast and sharp)
    static void Dot(SKCanvas c, Spr sp, SKPoint q, float sigma, SKPaint p) {
        int i = Math.Clamp((int)MathF.Round((sigma - DotMin) / DotStep), 0, DotCount - 1);
        var img = sp.Dots[i];
        c.DrawImage(img, q.X - img.Width / 2f, q.Y - img.Height / 2f, p);
    }

    /// the far sky over (0, 0, w, h), looking at yaw, pitch: black, the cube faces and close-ups, its stars. Slow-ish
    /// (SpaceView paints it every few seconds, bigger than the window, and slides it into place each frame)
    public static void DrawFar(SKCanvas c, float w, float h, float k, float yaw, float pitch) {
        using (var black = new SKPaint { Color = SKColors.Black }) c.DrawRect(0, 0, w, h, black);
        var cam = new Cam(w, h, k, yaw, pitch);
        var sky = Ready;
        if (sky != null) {
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = false };
            for (int f = 0; f < 6; f++) {
                int face = f;
                Mesh(c, cam, sky.Faces[f], (a, b) => FaceCorner(face, a, b), paint);
            }
            for (int i = 0; i < sky.Patches.Length && i < SpaceBake.Patches.Length; i++) {
                var p = SpaceBake.Patches[i];
                if (Vector3.Dot(p.Centre, cam.Fw) < .2f) continue;
                Mesh(c, cam, sky.Patches[i], (a, b) => p.Centre + p.T1 * (a * p.Extent) + p.T2 * (b * p.Extent), paint);
            }
        }
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        FarStars(c, cam, Stars, sky != null ? 1 : .65f, Sprites.Value, add);
    }

    /// what's near, over (0, 0, w, h): the stars sliding past and the planets (in front of the stars behind them)
    public static void DrawNear(SKCanvas c, float w, float h, float k, NearStar[] near, NearWorld[] worlds, float fade, float time, float scale = 1) {
        var cam = new Cam(w, h, k, 0, 0);
        var sp = Sprites.Value;
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.None, IsAntialias = false };
        float front = worlds.Length > 0 ? worlds.Min(x => x.Z) : 0;
        NearStars(c, cam, near, sp, add, z => z > front);
        var sky = Ready;
        if (sky != null && fade > 0)
            foreach (var wd in worlds.OrderByDescending(x => x.Z)) DrawWorld(c, cam, sky, wd, fade, time, sp);
        // the name of the planet under the mouse, just beside the mouse (where you're looking; above the planet it can be
        // under a panel)
        foreach (var wd in worlds) {
            if (wd.Hover <= 0 || wd.Label == null) continue;
            using var tp = new SKPaint { IsAntialias = true, TextSize = 13 * scale, Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default, TextAlign = SKTextAlign.Left };
            float tw = tp.MeasureText(wd.Label);
            float tx = Math.Clamp(wd.LabelX * scale + 16 * scale, 8 * scale, w - tw - 8 * scale), ty = Math.Clamp(wd.LabelY * scale - 12 * scale, 20 * scale, h - 8 * scale);
            tp.Color = new SKColor(0, 0, 0, (byte)(170 * wd.Hover)); c.DrawText(wd.Label, tx + 1, ty + 1, tp);
            tp.Color = new SKColor(235, 240, 255, (byte)(230 * wd.Hover)); c.DrawText(wd.Label, tx, ty, tp);
        }
        if (worlds.Length > 0) NearStars(c, cam, near, sp, add, z => z <= front);
    }

    /// a planet: its rings behind it, the rocks in them behind it, the planet, then the rocks and rings in front. It
    /// starts as a speck far off and fades in, so it never just appears
    static void DrawWorld(SKCanvas c, in Cam cam, Sky sky, NearWorld wd, float fade, float time, Spr sp) {
        if (wd.World < 0 || wd.World >= sky.Worlds.Length || sky.Worlds[wd.World] is not { } layers || layers[0] == null) return;
        if (!cam.Screen(wd.X, wd.Y, wd.Z, out var q)) return;
        float S = wd.R / wd.Z * cam.K;                         // pixels per planet radius
        var info = SpaceBake.Worlds[wd.World];
        float reach = S * MathF.Max(SpaceBake.SpriteExtent(wd.World, 1), info.RingOut * 1.05f);
        if (S < .25f || reach > 40000 || q.X + reach < 0 || q.Y + reach < 0 || q.X - reach > cam.W || q.Y - reach > cam.H) return;
        float a = fade * Math.Clamp((S - .3f) / 1.6f, 0, 1);   // a speck coming in out of nothing
        using var p = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true, Color = new SKColor(255, 255, 255, (byte)(a * 255)) };
        var boxes = sky.Boxes[wd.World];
        void Layer(int i, int part) {
            var img = layers[i]; if (img == null) return;
            float half = S * SpaceBake.SpriteExtent(wd.World, part);
            // only the part of the picture with something in it
            var b = boxes != null && i < boxes.Length ? boxes[i] : new SKRectI(0, 0, img.Width, img.Height);
            if (b.IsEmpty) return;
            float k = half * 2 / img.Width;
            c.DrawImage(img, new SKRect(b.Left, b.Top, b.Right, b.Bottom), new SKRect(q.X - half + b.Left * k, q.Y - half + b.Top * k, q.X - half + b.Right * k, q.Y - half + b.Bottom * k), p);
        }
        bool ringed = info.RingOut > 0;
        // the rocks: only once the rings are big enough to see them
        float rockA = ringed ? a * Math.Clamp((S * info.RingOut - 320) / 380, 0, 1) : 0;
        Layer(1, 2);
        if (rockA > 0) Rocks(c, cam, wd.World, q, S, time, rockA, back: true, sp);
        Layer(0, 1);
        Layer(2, 3);
        if (rockA > 0) Rocks(c, cam, wd.World, q, S, time, rockA, back: false, sp);
    }

    /* ---------- ring rocks: thousands of bits of ice and rock going round, the inner ones faster ---------- */
    struct Rock { public float R, A0, H, Size, Spin; public byte Look; public bool Glint; }
    sealed record RockSet(Rock[] Rocks, SKImage[] Lit, SKImage[] Dark, List<SKBitmap> Keep);
    static readonly Dictionary<int, RockSet> rockSets = new();
    static RockSet RocksOf(int world) {
        lock (rockSets) {
            if (rockSets.TryGetValue(world, out var rs)) return rs;
            var info = SpaceBake.Worlds[world];
            var rnd = new Random(world * 7919 + 13);
            var rocks = new List<Rock>();
            while (rocks.Count < 6000) {
                float r = info.RingIn + (float)rnd.NextDouble() * (info.RingOut - info.RingIn);
                float u = (r - info.RingIn) / (info.RingOut - info.RingIn);
                if (rnd.NextDouble() > SpaceBake.RingDensity(u, r) * 1.1f) continue;      // more where the rings are thick
                // mostly specks of ice; now and then a chunk of rock
                float sz = (float)(.0025 + .045 * Math.Pow(rnd.NextDouble(), 11));
                rocks.Add(new Rock {
                    R = r, A0 = (float)(rnd.NextDouble() * Math.PI * 2), H = (float)(rnd.NextDouble() - .5) * .012f, Size = sz,
                    Spin = .05f * MathF.Pow(r / info.RingIn, -1.5f), Look = (byte)rnd.Next(8), Glint = sz < .008f && rnd.NextDouble() < .22,
                });
            }
            // the rocks' pictures: lumpy, lit from the world's sun (and darker ones, for in the planet's shadow)
            var (_, _, _, light) = SpaceBake.RingFrame(world);
            var keep = new List<SKBitmap>();
            SKImage Paint(int look, float dim) {
                const int n = 48;
                var bmp = new SKBitmap(new SKImageInfo(n, n, SKColorType.Rgba8888, SKAlphaType.Premul));
                var rr = new Random(look * 31 + 7);
                var bumps = Enumerable.Range(0, 6).Select(i => (f: i < 3 ? rr.Next(2, 4) : rr.Next(5, 9), ph: (float)(rr.NextDouble() * 6.28), amp: (float)(rr.NextDouble() * (i < 3 ? .11 : .03)))).ToArray();
                float g0 = .26f + .1f * (float)rr.NextDouble();
                var tint = new Vector3(g0, g0 * .93f, g0 * .84f);   // dark grey-brown rock
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++) {
                        float px = (x + .5f) / n * 2 - 1, py = -((y + .5f) / n * 2 - 1);
                        float ang = MathF.Atan2(py, px), rad = .72f; foreach (var bp in bumps) rad += bp.amp * MathF.Sin(ang * bp.f + bp.ph);
                        float d = MathF.Sqrt(px * px + py * py) / rad;
                        if (d >= 1) { bmp.SetPixel(x, y, SKColors.Transparent); continue; }
                        // a lumpy ball: its surface tilted by a little noise so the light catches facets
                        float fx = MathF.Sin(px * 9 + look) * MathF.Cos(py * 7 - look) * .25f, fy = MathF.Cos(px * 8 - look * 2) * MathF.Sin(py * 10 + look) * .25f;
                        var nrm = Vector3.Normalize(new Vector3(px / rad + fx, py / rad + fy, -MathF.Sqrt(MathF.Max(0, 1 - d * d)) - .1f));
                        uint hsh = (uint)(x * 73856093 ^ y * 19349663 ^ look * 83492791); hsh ^= hsh >> 13; hsh *= 0x5bd1e995; hsh ^= hsh >> 15;
                        float grain = .78f + .44f * (hsh & 1023) / 1023f;
                        float ln = Vector3.Dot(nrm, light);
                        float rim = MathF.Pow(1 - MathF.Max(0, -nrm.Z), 3) * MathF.Max(0, ln);                         // light catching the edge
                        float lit = (MathF.Pow(MathF.Max(0, ln), 1.3f) * 1.7f + rim * 1.6f + MathF.Pow(MathF.Max(0, ln), 12) * 1.2f) * dim + .025f;
                        float edge = Math.Clamp((1 - d) * 6, 0, 1);
                        var col = tint * lit * grain;
                        bmp.SetPixel(x, y, new SKColor((byte)Math.Clamp(col.X * 255 * edge, 0, 255), (byte)Math.Clamp(col.Y * 255 * edge, 0, 255), (byte)Math.Clamp(col.Z * 255 * edge, 0, 255), (byte)(edge * 255)));
                    }
                bmp.SetImmutable(); keep.Add(bmp);
                return SKImage.FromBitmap(bmp);
            }
            rs = new RockSet(rocks.ToArray(), Enumerable.Range(0, 8).Select(l => Paint(l, 1)).ToArray(), Enumerable.Range(0, 8).Select(l => Paint(l, .06f)).ToArray(), keep);
            rockSets[world] = rs;
            return rs;
        }
    }
    static void Rocks(SKCanvas c, in Cam cam, int world, SKPoint q, float S, float time, float alpha, bool back, Spr sp) {
        var rs = RocksOf(world);
        var (ax, e1, e2, light) = SpaceBake.RingFrame(world);
        float d0 = SpaceBake.SpriteDist;
        // only what lands on this canvas (with the clip, often just a strip of the frame)
        var clip = c.LocalClipBounds; float cx0 = clip.Left - 40, cy0 = clip.Top - 40, cx1 = clip.Right + 40, cy1 = clip.Bottom + 40;
        using var p = new SKPaint { FilterQuality = SKFilterQuality.Low, IsAntialias = true, Color = new SKColor(255, 255, 255, (byte)(alpha * 255)) };
        using var glint = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Low, IsAntialias = true };
        var tint = new SKColor(255, 240, 210); var gold = new SKColor(255, 214, 140);
        // the specks, gathered by how bright they are and drawn a handful of calls at a time
        const int Levels = 5;
        var specks = new List<SKPoint>[Levels]; for (int i = 0; i < Levels; i++) specks[i] = new List<SKPoint>(256);
        foreach (var r in rs.Rocks) {
            float ang = r.A0 + r.Spin * time;
            float ca = MathF.Cos(ang), sa = MathF.Sin(ang);
            float oz = (ca * e1.Z + sa * e2.Z) * r.R + ax.Z * r.H;   // in planet radii, the picture's camera space
            if ((oz > 0) != back) continue;
            float persp = d0 / (d0 + oz);
            float ox = (ca * e1.X + sa * e2.X) * r.R + ax.X * r.H, oy = (ca * e1.Y + sa * e2.Y) * r.R + ax.Y * r.H;
            float sx = q.X + ox * persp * S, sy = q.Y - oy * persp * S;
            if (sx < cx0 || sy < cy0 || sx > cx1 || sy > cy1) continue;
            float size = r.Size * S * persp * 2;                    // across, in pixels
            // in the planet's shadow?
            var o = new Vector3(ox, oy, oz);
            float bs = Vector3.Dot(o, light);
            bool shade = bs < 0 && (o - light * bs).LengthSquared() < 1;
            if (size < 1.6f) {
                // too small to see its shape: a speck of light (some catch the sun and glint)
                float k = alpha * (shade ? .03f : .5f) * Math.Clamp(size * .9f, .35f, 1.4f);
                if (k >= .02f) specks[Math.Min(Levels - 1, (int)(k * Levels / .65f))].Add(new SKPoint(sx, sy));
                if (r.Glint && !shade) {
                    // catching the sun: a little golden star that comes and goes
                    float g = alpha * MathF.Pow(MathF.Max(0, MathF.Sin(time * 1.7f + r.A0 * 13 + r.R * 40)), 10);
                    if (g > .03f) {
                        glint.Color = Scale(gold, g);
                        Dot(c, sp, new SKPoint(sx, sy), 1f, glint);
                        float l = 3 + 7 * g, w = 1.2f;
                        c.DrawImage(sp.SpikeH, SKRect.Create(sx - l, sy - w, l * 2, w * 2), glint);
                        c.DrawImage(sp.SpikeV, SKRect.Create(sx - w, sy - l, w * 2, l * 2), glint);
                    }
                }
                continue;
            }
            var img = (shade ? rs.Dark : rs.Lit)[r.Look];
            c.DrawImage(img, SKRect.Create(sx - size / 2, sy - size / 2, size, size), p);
        }
        using var dots = new SKPaint { BlendMode = SKBlendMode.Plus, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
        for (int i = 0; i < Levels; i++) {
            if (specks[i].Count == 0) continue;
            dots.Color = Scale(tint, (i + .5f) / Levels * .65f);
            c.DrawPoints(SKPointMode.Points, specks[i].ToArray(), dots);
        }
    }

    /// the corners a touch darker, like a lens: a ready-made picture for this size (darker only, never lighter)
    static SKImage? vignette; static int vigW, vigH; static readonly object vigLock = new();
    public static void DrawVignette(SKCanvas c, int w, int h) {
        SKImage img;
        lock (vigLock) {
            if (vignette == null || vigW != w || vigH != h) {
                var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul));
                using (var bc = new SKCanvas(bmp)) {
                    float cx = w / 2f, cy = h / 2f;
                    // from transparent BLACK: Skia's Transparent is transparent white, and fading from it to black
                    // paints a grey ring round the window
                    using var vg = SKShader.CreateRadialGradient(new SKPoint(cx, cy), MathF.Sqrt(cx * cx + cy * cy), new[] { new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 110) }, new[] { 0f, .6f, 1f }, SKShaderTileMode.Clamp);
                    using var vp = new SKPaint { Shader = vg };
                    bc.DrawRect(0, 0, w, h, vp);
                }
                bmp.SetImmutable();
                vignette = SKImage.FromBitmap(bmp); vigW = w; vigH = h;
            }
            img = vignette;
        }
        using var p = new SKPaint { Color = SKColors.Black };
        c.DrawImage(img, 0, 0, p);
    }
    static Vector3 FaceCorner(int f, float a, float b) {
        float s = f % 2 == 0 ? 1 : -1;
        return f < 2 ? new(s, a, b) : f < 4 ? new(a, s, b) : new(a, b, s);
    }

    static void NearStars(SKCanvas c, in Cam cam, NearStar[] near, Spr sp, SKPaint p, Func<float, bool> which) {
        foreach (var s in near) {
            if (!which(s.Z) || !cam.Screen(s.X, s.Y, s.Z, out var q)) continue;
            if (q.X < -10 || q.Y < -10 || q.X > cam.W + 10 || q.Y > cam.H + 10) continue;
            // nearer: brighter and a little bigger; far: coming in out of nothing
            float z = s.Z;
            float k = s.Mag * Math.Clamp(30 / z, 0, 1) * Math.Clamp((150 - z) / 40, 0, 1);
            if (k < .015f) continue;
            p.Color = Scale(StarTints[s.C % StarTints.Length], k);
            Dot(c, sp, q, Math.Min(1.5f, .55f + 6 / (z + 6)), p);
        }
    }

    static void FarStars(SKCanvas c, in Cam cam, SpaceBake.Star[]? stars, float bright, Spr sp, SKPaint p) {
        if (stars == null) return;
        // anything further out than this from where it looks can't be on screen
        float reach = MathF.Cos(MathF.Min(1.5f, MathF.Atan(MathF.Sqrt(cam.W * cam.W + cam.H * cam.H) / 2 / cam.K) + .05f));
        foreach (var s in stars) {
            if (Vector3.Dot(s.Dir, cam.Fw) < reach) continue;
            if (!cam.Project(s.Dir, out var q)) continue;
            if (q.X < -40 || q.Y < -40 || q.X > cam.W + 40 || q.Y > cam.H + 40) continue;
            p.Color = Scale(s.Colour, s.Peak * bright);
            Dot(c, sp, q, s.Sigma, p);
            if (s.Glow > 0 && s.GlowPeak > .003f) {
                p.Color = Scale(s.Colour, s.GlowPeak * bright);
                float g = 32 * s.Glow / 4;
                c.DrawImage(sp.Halo, SKRect.Create(q.X - g, q.Y - g, g * 2, g * 2), p);
            }
            if (s.Spike > 0) {
                p.Color = Scale(s.Colour, s.Peak * .22f * bright);
                float l = 64 * s.Spike / 16, t = 4 * MathF.Max(.8f, s.Sigma * 1.2f) / 2;
                c.DrawImage(sp.SpikeH, SKRect.Create(q.X - l, q.Y - t, l * 2, t * 2), p);
                c.DrawImage(sp.SpikeV, SKRect.Create(q.X - t, q.Y - l, t * 2, l * 2), p);
            }
        }
    }
    static SKColor Scale(SKColor c, float k) { k = Math.Clamp(k, 0, 1); return new SKColor((byte)(c.Red * k), (byte)(c.Green * k), (byte)(c.Blue * k), 255); }
}
