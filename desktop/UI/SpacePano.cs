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
        public SKImage[] Faces = [], Patches = [], Worlds = [];
        public List<SKBitmap> Keep = new();   // the pixels the pictures above are made from (kept alive with them)
    }
    public static volatile Sky? Ready;
    public static volatile SpaceBake.Star[]? Stars;
    public static string CacheDir = "";
    public const int FaceSize = 1536, WorldSize = 1280;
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
                sky.Worlds = Enumerable.Range(0, SpaceBake.Worlds.Length).Select(w => Load(sky, $"world{w}-{WorldSize}", () => SpaceBake.PlanetSprite(w, WorldSize, default))).ToArray();
                Ready = sky;
                // older paintings: not needed any more
                foreach (var f in Directory.GetFiles(CacheDir)) if (!Path.GetFileName(f).Contains($".look{SpaceBake.Look}.")) try { File.Delete(f); } catch { }
            } catch (Exception e) { try { Rhyolite.Program.LogCrash(3, "space sky", e); } catch { } }
        });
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
    public struct NearWorld { public int World; public float X, Y, Z, R; }
    static readonly SKColor[] StarTints = { new(160, 190, 255), new(210, 225, 255), new(255, 250, 242), new(255, 225, 180), new(255, 180, 130) };

    /* =================== drawing =================== */
    /// the camera: where it looks (yaw, pitch) and its tilt (roll), all in radians
    readonly struct Cam {
        public readonly Vector3 Fw, Rt, Up; public readonly float W, H, Cr, Sr, K;
        public Cam(float w, float h, float yaw, float pitch, float roll) {
            W = w; H = h;
            Fw = SpaceBake.DirOf(yaw, pitch);
            Rt = Vector3.Normalize(Vector3.Cross(new Vector3(0, 1, 0), Fw)); Up = Vector3.Cross(Fw, Rt);
            Cr = MathF.Cos(roll); Sr = MathF.Sin(roll); K = H / (2 * Fov);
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
            float u1 = x / z / (2 * Fov), v1 = y / z / (2 * Fov);
            float u = u1 * Cr + v1 * Sr, v = -u1 * Sr + v1 * Cr;     // the view is turned by the roll: undo it
            s = new SKPoint(W / 2 + u * H, H / 2 - v * H);
            return MathF.Abs(s.X) < 30000 && MathF.Abs(s.Y) < 30000;
        }
    }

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

    sealed record Spr(SKImage Dot, SKImage Halo, SKImage SpikeH, SKImage SpikeV, List<SKBitmap> Keep);
    static readonly Lazy<Spr> Sprites = new(() => {
        var keep = new List<SKBitmap>();
        SKImage Alpha(int w, int h, Func<float, float, float> f) {
            var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul));
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor(0, 0, 0, (byte)Math.Clamp(f(x + .5f - w / 2f, y + .5f - h / 2f) * 255 + .5f, 0, 255)));
            bmp.SetImmutable(); keep.Add(bmp);
            return SKImage.FromBitmap(bmp);
        }
        return new Spr(Alpha(32, 32, (x, y) => MathF.Exp(-(x * x + y * y) / (2 * 16))),                       // sigma 4
                       Alpha(64, 64, (x, y) => MathF.Exp(-MathF.Sqrt(x * x + y * y) / 4) * Math.Clamp((32 - MathF.Sqrt(x * x + y * y)) / 8, 0, 1)),
                       Alpha(128, 8, (x, y) => MathF.Exp(-MathF.Abs(x) / 16) * MathF.Exp(-y * y * .6f) * Math.Clamp((64 - MathF.Abs(x)) / 16, 0, 1)),
                       Alpha(8, 128, (x, y) => MathF.Exp(-MathF.Abs(y) / 16) * MathF.Exp(-x * x * .6f) * Math.Clamp((64 - MathF.Abs(y)) / 16, 0, 1)),
                       keep);
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// draws it all over (0, 0, w, h). fade: 0-1 (the painted sky coming in once it's ready). shift: the near things
    /// moved with the camera's lean (pixels)
    public static void Draw(SKCanvas c, float w, float h, float yaw, float pitch, float roll, float fade, NearStar[] near, NearWorld[] worlds, SKPoint shift) {
        using (var black = new SKPaint { Color = SKColors.Black }) c.DrawRect(0, 0, w, h, black);
        var cam = new Cam(w, h, yaw, pitch, roll);
        var sky = Ready;
        if (sky != null && fade > 0) {
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = false, Color = new SKColor(255, 255, 255, (byte)(fade * 255)) };
            for (int f = 0; f < 6; f++) {
                int face = f;
                Mesh(c, cam, sky.Faces[f], (a, b) => FaceCorner(face, a, b), paint);
            }
            for (int k = 0; k < sky.Patches.Length && k < SpaceBake.Patches.Length; k++) {
                var p = SpaceBake.Patches[k];
                if (Vector3.Dot(p.Centre, cam.Fw) < .2f) continue;
                Mesh(c, cam, sky.Patches[k], (a, b) => p.Centre + p.T1 * (a * p.Extent) + p.T2 * (b * p.Extent), paint);
            }
        }
        var sp = Sprites.Value;
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        FarStars(c, cam, Stars, fade, sp, add);
        // near: stars behind the nearest planet, the planets (furthest first), then the stars in front of them
        float front = worlds.Length > 0 ? worlds.Min(x => x.Z) : 0;
        NearStars(c, cam, near, shift, sp.Dot, add, z => z > front);
        if (sky != null && fade > 0) {
            using var over = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true, Color = new SKColor(255, 255, 255, (byte)(fade * 255)) };
            foreach (var wd in worlds.OrderByDescending(x => x.Z)) {
                if (wd.World < 0 || wd.World >= sky.Worlds.Length || !cam.Screen(wd.X, wd.Y, wd.Z, out var q)) continue;
                float half = wd.R * SpaceBake.SpriteExtent(wd.World) / wd.Z * cam.K;
                q.Offset(shift);
                if (half < .6f || half > 20000 || q.X + half < 0 || q.Y + half < 0 || q.X - half > w || q.Y - half > h) continue;
                c.DrawImage(sky.Worlds[wd.World], SKRect.Create(q.X - half, q.Y - half, half * 2, half * 2), over);
            }
        }
        if (worlds.Length > 0) NearStars(c, cam, near, shift, sp.Dot, add, z => z <= front);
        // the corners a touch darker, like a lens (darker only, never lighter: from transparent BLACK; Skia's
        // Transparent is transparent white, and fading from it to black paints a grey ring round the window)
        float cx = w / 2, cy = h / 2;
        using var vg = SKShader.CreateRadialGradient(new SKPoint(cx, cy), MathF.Sqrt(cx * cx + cy * cy), new[] { new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 110) }, new[] { 0f, .6f, 1f }, SKShaderTileMode.Clamp);
        using var vp = new SKPaint { Shader = vg };
        c.DrawRect(0, 0, w, h, vp);
    }
    static Vector3 FaceCorner(int f, float a, float b) {
        float s = f % 2 == 0 ? 1 : -1;
        return f < 2 ? new(s, a, b) : f < 4 ? new(a, s, b) : new(a, b, s);
    }

    static void NearStars(SKCanvas c, in Cam cam, NearStar[] near, SKPoint shift, SKImage dot, SKPaint p, Func<float, bool> which) {
        foreach (var s in near) {
            if (!which(s.Z) || !cam.Screen(s.X, s.Y, s.Z, out var q)) continue;
            q.Offset(shift);
            if (q.X < -10 || q.Y < -10 || q.X > cam.W + 10 || q.Y > cam.H + 10) continue;
            // nearer: brighter and a little bigger; far: coming in out of nothing
            float z = s.Z;
            float k = s.Mag * Math.Clamp(30 / z, 0, 1) * Math.Clamp((150 - z) / 40, 0, 1);
            if (k < .015f) continue;
            float sigma = Math.Min(1.5f, .55f + 6 / (z + 6));
            p.Color = Scale(StarTints[s.C % StarTints.Length], k);
            float r = 16 * sigma / 4;
            c.DrawImage(dot, SKRect.Create(q.X - r, q.Y - r, r * 2, r * 2), p);
        }
    }

    static void FarStars(SKCanvas c, in Cam cam, SpaceBake.Star[]? stars, float fade, Spr sp, SKPaint p) {
        if (stars == null) return;
        // the stars come in before the painting does, a little dimmer, so there's always something there
        float bright = .65f + .35f * fade;
        // anything further out than this from where it looks can't be on screen
        float reach = MathF.Cos(MathF.Min(1.5f, MathF.Atan(Fov * 2 * MathF.Sqrt(1 + cam.W * cam.W / (cam.H * cam.H) * .25f) * 1.05f) + .05f));
        foreach (var s in stars) {
            if (Vector3.Dot(s.Dir, cam.Fw) < reach) continue;
            if (!cam.Project(s.Dir, out var q)) continue;
            if (q.X < -40 || q.Y < -40 || q.X > cam.W + 40 || q.Y > cam.H + 40) continue;
            p.Color = Scale(s.Colour, s.Peak * bright);
            float r = 16 * s.Sigma / 4;
            c.DrawImage(sp.Dot, SKRect.Create(q.X - r, q.Y - r, r * 2, r * 2), p);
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
