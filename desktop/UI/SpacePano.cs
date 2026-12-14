using System.IO.Compression;
using System.Numerics;
using SkiaSharp;
namespace Rhyolite.UI;

/// Draws the Space theme's sky (painted once by SpaceBake, kept on disk) for where the camera looks: the six cube faces
/// and the close-ups as meshes of small triangles (that's what makes the perspective; works with a graphics card or
/// without), then the brighter stars, each one sharp. Black until it's ready: never a grey wash.
static class SpacePano {
    public sealed class Sky { public SKImage[] Faces = []; public SKImage[] Patches = []; }
    public static volatile Sky? Ready;
    public static volatile SpaceBake.Star[]? Stars;
    public static string CacheDir = "";
    public const int FaceSize = 1536;
    public const float Fov = .42f;   // half the view's height, as a tangent
    static Task? work;

    /// gets the sky ready in the background: from disk when it's been painted before, else painted now (a few seconds)
    public static void Start() {
        if (work != null) return;
        work = Task.Run(() => {
            try {
                Stars = SpaceBake.Stars();
                Directory.CreateDirectory(CacheDir);
                var faces = new SKImage[6];
                for (int f = 0; f < 6; f++) faces[f] = Load($"face{f}-{FaceSize}", () => SpaceBake.Face(f, FaceSize, default));
                var patches = SpaceBake.Patches.Select((p, k) => Load($"patch{k}-{p.Size}", () => SpaceBake.Patch(p, default))).ToArray();
                Ready = new Sky { Faces = faces, Patches = patches };
                // older paintings: not needed any more
                foreach (var f in Directory.GetFiles(CacheDir)) if (!Path.GetFileName(f).Contains($".look{SpaceBake.Look}.")) try { File.Delete(f); } catch { }
            } catch (Exception e) { try { Rhyolite.Program.LogCrash(3, "space sky", e); } catch { } }
        });
    }
    /// a painted picture from disk (raw pixels, compressed), or painted and saved
    static SKImage Load(string name, Func<SKBitmap> paint) {
        var file = Path.Combine(CacheDir, $"{name}.look{SpaceBake.Look}.bin");
        try {
            if (File.Exists(file)) {
                using var fs = File.OpenRead(file); using var z = new DeflateStream(fs, CompressionMode.Decompress); using var br = new BinaryReader(z);
                int w = br.ReadInt32(), h = br.ReadInt32();
                var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
                var span = bmp.GetPixelSpan();
                unsafe { fixed (byte* p = span) { var dst = new Span<byte>(p, span.Length); int got = 0; while (got < dst.Length) { int n = z.Read(dst[got..]); if (n <= 0) throw new EndOfStreamException(); got += n; } } }
                bmp.SetImmutable();
                return SKImage.FromBitmap(bmp);
            }
        } catch { try { File.Delete(file); } catch { } }
        var made = paint();
        try {
            using var fs = File.Create(file); using var z = new DeflateStream(fs, CompressionLevel.Fastest); using var bw = new BinaryWriter(z);
            bw.Write(made.Width); bw.Write(made.Height); bw.Write(made.GetPixelSpan());
        } catch { try { File.Delete(file); } catch { } }
        made.SetImmutable();
        return SKImage.FromBitmap(made);
    }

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
        /// a point (or direction) to the screen; false when it's behind
        public bool Project(Vector3 p, out SKPoint s) {
            float z = Vector3.Dot(p, Fw);
            if (z <= 1e-3f) { s = default; return false; }
            float u1 = Vector3.Dot(p, Rt) / z / (2 * Fov), v1 = Vector3.Dot(p, Up) / z / (2 * Fov);
            // the view is turned by the roll: undo it
            float u = u1 * Cr + v1 * Sr, v = -u1 * Sr + v1 * Cr;
            s = new SKPoint(W / 2 + u * H, H / 2 - v * H);
            return true;
        }
    }

    const int Grid = 24;
    static readonly SKPoint[] pos = new SKPoint[(Grid + 1) * (Grid + 1)], tex = new SKPoint[(Grid + 1) * (Grid + 1)];
    static readonly bool[] ok = new bool[(Grid + 1) * (Grid + 1)];
    static readonly List<SKPoint> triP = new(), triT = new();

    /// one picture laid over the sky: corner(a, b) gives the 3D point for a, b in -1..1 (on a flat square, so straight
    /// lines stay straight)
    static void Mesh(SKCanvas c, in Cam cam, SKImage img, Func<float, float, Vector3> corner, SKPaint paint) {
        int n = Grid + 1;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) {
                float a = i / (float)Grid * 2 - 1, b = j / (float)Grid * 2 - 1;
                int k = j * n + i;
                ok[k] = cam.Project(corner(a, b), out pos[k]);
                tex[k] = new SKPoint((a + 1) / 2 * img.Width, (b + 1) / 2 * img.Height);
            }
        triP.Clear(); triT.Clear();
        float W = cam.W, H = cam.H;
        for (int j = 0; j < Grid; j++)
            for (int i = 0; i < Grid; i++) {
                int k0 = j * n + i, k1 = k0 + 1, k2 = k0 + n, k3 = k2 + 1;
                if (!(ok[k0] && ok[k1] && ok[k2] && ok[k3])) continue;
                var p0 = pos[k0]; var p1 = pos[k1]; var p2 = pos[k2]; var p3 = pos[k3];
                // off screen: skip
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

    static SKImage? dot, halo, spikeH, spikeV;
    static SKImage Alpha(int w, int h, Func<float, float, float> f) {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul));
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor(0, 0, 0, (byte)Math.Clamp(f(x + .5f - w / 2f, y + .5f - h / 2f) * 255 + .5f, 0, 255)));
        bmp.SetImmutable();
        return SKImage.FromBitmap(bmp);
    }

    /// draws the sky over (0, 0, w, h). fade: 0-1 (the painted sky coming in once it's ready)
    public static void Draw(SKCanvas c, float w, float h, float yaw, float pitch, float roll, float fade) {
        using (var black = new SKPaint { Color = SKColors.Black }) c.DrawRect(0, 0, w, h, black);
        var cam = new Cam(w, h, yaw, pitch, roll);
        var sky = Ready;
        if (sky != null && fade > 0) {
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = false, Color = new SKColor(255, 255, 255, (byte)(fade * 255)) };
            for (int f = 0; f < 6; f++) {
                int face = f;
                Mesh(c, cam, sky.Faces[f], (a, b) => FaceCorner(face, a, b), paint);
            }
            for (int k = 0; k < sky.Patches.Length; k++) {
                var p = SpaceBake.Patches[k];
                if (Vector3.Dot(p.Centre, cam.Fw) < .2f) continue;
                Mesh(c, cam, sky.Patches[k], (a, b) => p.Centre + p.T1 * (a * p.Extent) + p.T2 * (b * p.Extent), paint);
            }
        }
        DrawStars(c, cam, Stars, fade);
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

    static void DrawStars(SKCanvas c, in Cam cam, SpaceBake.Star[]? stars, float fade) {
        if (stars == null) return;
        // the stars come in before the painting does, a little dimmer, so there's always something there
        float bright = .65f + .35f * fade;
        dot ??= Alpha(32, 32, (x, y) => MathF.Exp(-(x * x + y * y) / (2 * 16)));          // sigma 4
        halo ??= Alpha(64, 64, (x, y) => MathF.Exp(-MathF.Sqrt(x * x + y * y) / 4) * Math.Clamp((32 - MathF.Sqrt(x * x + y * y)) / 8, 0, 1));
        spikeH ??= Alpha(128, 8, (x, y) => MathF.Exp(-MathF.Abs(x) / 16) * MathF.Exp(-y * y * .6f) * Math.Clamp((64 - MathF.Abs(x)) / 16, 0, 1));
        spikeV ??= Alpha(8, 128, (x, y) => MathF.Exp(-MathF.Abs(y) / 16) * MathF.Exp(-x * x * .6f) * Math.Clamp((64 - MathF.Abs(y)) / 16, 0, 1));
        using var p = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        // anything further out than this from where it looks can't be on screen
        float reach = MathF.Cos(MathF.Min(1.5f, MathF.Atan(Fov * 2 * MathF.Sqrt(1 + cam.W * cam.W / (cam.H * cam.H) * .25f) * 1.05f) + .05f));
        foreach (var s in stars) {
            if (Vector3.Dot(s.Dir, cam.Fw) < reach) continue;
            if (!cam.Project(s.Dir, out var q)) continue;
            if (q.X < -40 || q.Y < -40 || q.X > cam.W + 40 || q.Y > cam.H + 40) continue;
            p.Color = Scale(s.Colour, s.Peak * bright);
            float r = 16 * s.Sigma / 4;
            c.DrawImage(dot, SKRect.Create(q.X - r, q.Y - r, r * 2, r * 2), p);
            if (s.Glow > 0 && s.GlowPeak > .003f) {
                p.Color = Scale(s.Colour, s.GlowPeak * bright);
                float g = 32 * s.Glow / 4;
                c.DrawImage(halo, SKRect.Create(q.X - g, q.Y - g, g * 2, g * 2), p);
            }
            if (s.Spike > 0) {
                p.Color = Scale(s.Colour, s.Peak * .22f * bright);
                float l = 64 * s.Spike / 16, t = 4 * MathF.Max(.8f, s.Sigma * 1.2f) / 2;
                c.DrawImage(spikeH, SKRect.Create(q.X - l, q.Y - t, l * 2, t * 2), p);
                c.DrawImage(spikeV, SKRect.Create(q.X - t, q.Y - l, t * 2, l * 2), p);
            }
        }
    }
    static SKColor Scale(SKColor c, float k) { k = Math.Clamp(k, 0, 1); return new SKColor((byte)(c.Red * k), (byte)(c.Green * k), (byte)(c.Blue * k), 255); }
}
