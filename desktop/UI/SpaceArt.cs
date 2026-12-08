using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using SkiaSharp;
namespace Rhyolite.UI;

/// The Space theme's pictures, painted by Rhyolite itself (no image files shipped): a Milky Way band full of stars,
/// nebulae, galaxies and ray-traced planets. Painted once on a background thread, then kept on disk so the next start
/// only loads them. Every picture is premultiplied RGBA, stored raw (deflated): PNG would lose the extra-bright glows.
static class SpaceArt {
    public sealed class Set {
        public SKImage Band = null!;
        public List<SKImage> Nebulae = new(), Galaxies = new(), Planets = new(), Moons = new();
        public SKImage[] StarGlow = null!; public SKImage Spikes = null!;
        public SKImage Cracks = null!, Fireball = null!, Shock = null!, Smoke = null!;
    }
    public static Set? Ready { get; private set; }
    static int started;
    const int CacheVersion = 6;
    static string Dir => Core.Paths.File("space-art");

    // the colours stars come in (blue giants to red dwarfs): the starfield uses the same ones
    public static readonly Vector3[] StarColors = {
        new(.62f, .74f, 1f), new(.80f, .87f, 1f), new(1f, 1f, 1f), new(1f, .95f, .82f), new(1f, .84f, .62f), new(1f, .68f, .48f),
    };

    public static void Start() {
        if (Interlocked.Exchange(ref started, 1) == 1) return;
        var t = new Thread(() => {
            try {
                using var _perf = Core.Perf.Of("space art");
                Ready = Build();
            } catch (Exception e) { try { Rhyolite.Program.LogCrash(2, "space art", e); } catch { } }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "space art" };
        t.Start();
    }

    static Set Build() {
        Directory.CreateDirectory(Dir);
        var s = new Set();
        s.StarGlow = StarColors.Select(c => Img(Glow(64, c))).ToArray();
        s.Spikes = Img(SpikeSprite(256));
        s.Band = Img(Cached("band", () => MilkyWay(2048, 1024)));
        for (int i = 0; i < NebulaStyles.Length; i++) { int k = i; s.Nebulae.Add(Img(Cached("neb" + k, () => Nebula(1280, 960, NebulaStyles[k], 101 + k * 37)))); }
        for (int i = 0; i < 5; i++) { int k = i; s.Galaxies.Add(Img(Cached("gal" + k, () => Galaxy(512, k, 300 + k * 13)))); }
        var kinds = new[] { PlanetKind.Gas, PlanetKind.Earth, PlanetKind.Lava, PlanetKind.Ice, PlanetKind.Desert, PlanetKind.GasRinged, PlanetKind.IceRinged };
        for (int i = 0; i < kinds.Length; i++) { int k = i; s.Planets.Add(Img(Cached("pl" + k, () => Planet(kinds[k] is PlanetKind.GasRinged or PlanetKind.IceRinged ? 1600 : 1024, kinds[k], 500 + k * 29)))); }
        s.Cracks = Img(Cached("cracks", () => Cracks(768))); s.Fireball = Img(Cached("fireball", () => Fireball(1024))); s.Shock = Img(Cached("shock", () => Shock(1024))); s.Smoke = Img(Cached("smoke", () => Smoke(1024)));
        for (int i = 0; i < 2; i++) { int k = i; s.Moons.Add(Img(Cached("moon" + k, () => Planet(384, PlanetKind.Moon, 800 + k * 7)))); }
        return s;
    }

    /* ---------- storage ---------- */
    sealed record Pic(int W, int H, byte[] Px);
    static SKImage Img(Pic p) => SKImage.FromPixelCopy(new SKImageInfo(p.W, p.H, SKColorType.Rgba8888, SKAlphaType.Premul), p.Px);
    static Pic Cached(string name, Func<Pic> make) {
        var f = Path.Combine(Dir, $"{name}.v{CacheVersion}.bin");
        try {
            if (File.Exists(f)) {
                using var fs = File.OpenRead(f); using var z = new DeflateStream(fs, CompressionMode.Decompress); using var br = new BinaryReader(z);
                int w = br.ReadInt32(), h = br.ReadInt32(); var px = br.ReadBytes(w * h * 4);
                if (px.Length == w * h * 4) return new Pic(w, h, px);
            }
        } catch { }
        var p = make();
        try {
            using var fs = File.Create(f); using var z = new DeflateStream(fs, CompressionLevel.Fastest); using var bw = new BinaryWriter(z);
            bw.Write(p.W); bw.Write(p.H); bw.Write(p.Px);
        } catch { }
        return p;
    }
    /// float RGB (light) + alpha (coverage) to premultiplied bytes; light is tone-mapped so the brightest parts roll off softly
    static Pic ToPic(int w, int h, Vector3[] rgb, float[]? alpha, bool tonemap = true) {
        var px = new byte[w * h * 4];
        Parallel.For(0, h, Par, y => {
            for (int x = 0; x < w; x++) {
                int i = y * w + x; var c = rgb[i];
                if (tonemap) c = new Vector3(1 - MathF.Exp(-c.X), 1 - MathF.Exp(-c.Y), 1 - MathF.Exp(-c.Z));
                c = Vector3.Clamp(c, Vector3.Zero, Vector3.One);
                float a = alpha == null ? MathF.Max(c.X, MathF.Max(c.Y, c.Z)) : Math.Clamp(alpha[i], 0, 1);
                // a little dithering: no banding in the soft gradients
                float d = (Hash(x, y) - .5f) / 255f;
                px[i * 4] = B(c.X + d); px[i * 4 + 1] = B(c.Y + d); px[i * 4 + 2] = B(c.Z + d); px[i * 4 + 3] = B(MathF.Max(a, 0) + (a > 0 ? d : 0));
            }
        });
        return new Pic(w, h, px);
    }
    static byte B(float v) => (byte)Math.Clamp((int)(v * 255 + .5f), 0, 255);
    static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };

    /* ---------- noise ---------- */
    static readonly int[] P = MakePerm();
    static int[] MakePerm() { var r = new Random(1337); var p = Enumerable.Range(0, 256).ToArray(); for (int i = 255; i > 0; i--) { int j = r.Next(i + 1); (p[i], p[j]) = (p[j], p[i]); } var o = new int[512]; for (int i = 0; i < 512; i++) o[i] = p[i & 255]; return o; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)] static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
    [MethodImpl(MethodImplOptions.AggressiveInlining)] static float L(float a, float b, float t) => a + (b - a) * t;
    [MethodImpl(MethodImplOptions.AggressiveInlining)] static float G2(int h, float x, float y) => (h & 7) switch { 0 => x + y, 1 => -x + y, 2 => x - y, 3 => -x - y, 4 => x, 5 => -x, 6 => y, _ => -y };
    static float N2(float x, float y) {
        int X = (int)MathF.Floor(x), Y = (int)MathF.Floor(y); x -= X; y -= Y; X &= 255; Y &= 255;
        float u = Fade(x), v = Fade(y); int a = P[X] + Y, b = P[X + 1] + Y;
        return L(L(G2(P[a], x, y), G2(P[b], x - 1, y), u), L(G2(P[a + 1], x, y - 1), G2(P[b + 1], x - 1, y - 1), u), v) * .7f;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)] static float G3(int h, float x, float y, float z) { h &= 15; float u = h < 8 ? x : y, v = h < 4 ? y : h is 12 or 14 ? x : z; return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v); }
    static float N3(float x, float y, float z) {
        int X = (int)MathF.Floor(x), Y = (int)MathF.Floor(y), Z = (int)MathF.Floor(z); x -= X; y -= Y; z -= Z; X &= 255; Y &= 255; Z &= 255;
        float u = Fade(x), v = Fade(y), w = Fade(z);
        int A = P[X] + Y, AA = P[A] + Z, AB = P[A + 1] + Z, Bb = P[X + 1] + Y, BA = P[Bb] + Z, BB = P[Bb + 1] + Z;
        return L(L(L(G3(P[AA], x, y, z), G3(P[BA], x - 1, y, z), u), L(G3(P[AB], x, y - 1, z), G3(P[BB], x - 1, y - 1, z), u), v),
                 L(L(G3(P[AA + 1], x, y, z - 1), G3(P[BA + 1], x - 1, y, z - 1), u), L(G3(P[AB + 1], x, y - 1, z - 1), G3(P[BB + 1], x - 1, y - 1, z - 1), u), v), w);
    }
    /// fractal noise, each octave turned so the grid never shows (about -1..1)
    static float Fbm(float x, float y, int oct, float gain = .5f) {
        float s = 0, a = .5f, n = 0;
        for (int i = 0; i < oct; i++) { s += a * N2(x, y); n += a; float nx = x * 1.6f - y * 1.2f, ny = x * 1.2f + y * 1.6f; x = nx + 3.1f; y = ny + 1.7f; a *= gain; }
        return s / n * 1.4f;
    }
    /// sharp ridges: thin bright filaments (0..1)
    static float Ridged(float x, float y, int oct) {
        float s = 0, a = .5f, n = 0, prev = 1;
        for (int i = 0; i < oct; i++) { float r = 1 - MathF.Abs(N2(x, y) * 1.4f); r *= r; s += r * a * prev; prev = r; n += a; float nx = x * 1.6f - y * 1.2f, ny = x * 1.2f + y * 1.6f; x = nx + 5.3f; y = ny + 2.9f; a *= .5f; }
        return Math.Clamp(s / n * 1.15f, 0, 1);
    }
    static float Fbm3(Vector3 p, int oct, float gain = .5f) {
        float s = 0, a = .5f, n = 0;
        for (int i = 0; i < oct; i++) { s += a * N3(p.X, p.Y, p.Z); n += a; p = new Vector3(p.X * 1.6f - p.Z * 1.2f, p.Y * 2f, p.X * 1.2f + p.Z * 1.6f) + new Vector3(3.1f, 1.7f, 4.3f); a *= gain; }
        return s / n * 1.5f;
    }
    static float Ridged3(Vector3 p, int oct) {
        float s = 0, a = .5f, n = 0, prev = 1;
        for (int i = 0; i < oct; i++) { float r = 1 - MathF.Abs(N3(p.X, p.Y, p.Z) * 1.5f); r = Math.Max(r, 0); r *= r; s += r * a * prev; prev = r; n += a; p = p * 2.03f + new Vector3(5.3f, 2.9f, 1.1f); a *= .5f; }
        return Math.Clamp(s / n * 1.2f, 0, 1);
    }
    static float Hash(int x, int y) { uint h = (uint)(x * 374761393 + y * 668265263); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffffff) / 16777216f; }
    static float SS(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
    static Vector3 Ramp((float t, Vector3 c)[] stops, float t) {
        if (t <= stops[0].t) return stops[0].c;
        for (int i = 1; i < stops.Length; i++) if (t <= stops[i].t) return Vector3.Lerp(stops[i - 1].c, stops[i].c, (t - stops[i - 1].t) / (stops[i].t - stops[i - 1].t));
        return stops[^1].c;
    }
    static Vector3 C(string hex) { var v = Convert.ToInt32(hex.TrimStart('#'), 16); return new Vector3(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f); }

    /// adds a soft round star (gaussian core + a faint wide halo) into a light buffer
    static void Splat(Vector3[] buf, int w, int h, float cx, float cy, float r, Vector3 col) {
        int rr = (int)MathF.Ceiling(r * 5);
        int x0 = Math.Max(0, (int)cx - rr), x1 = Math.Min(w - 1, (int)cx + rr), y0 = Math.Max(0, (int)cy - rr), y1 = Math.Min(h - 1, (int)cy + rr);
        float k = 1 / (r * r);
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) {
            float dx = x + .5f - cx, dy = y + .5f - cy, d2 = (dx * dx + dy * dy) * k;
            float v = MathF.Exp(-d2 * 1.6f) + .06f * MathF.Exp(-d2 * .12f);
            if (v > .002f) buf[y * w + x] += col * v;
        }
    }

    /* ---------- star sprites ---------- */
    static Pic Glow(int s, Vector3 c) {
        var buf = new Vector3[s * s]; float h = s / 2f;
        for (int y = 0; y < s; y++) for (int x = 0; x < s; x++) {
            float dx = (x + .5f - h) / h, dy = (y + .5f - h) / h, d = MathF.Sqrt(dx * dx + dy * dy);
            float core = MathF.Exp(-d * d * 60), halo = MathF.Exp(-d * d * 7) * .35f, wide = MathF.Max(0, 1 - d) * MathF.Max(0, 1 - d) * .12f;
            buf[y * s + x] = (Vector3.One * core * 1.6f + c * (halo + wide)) * SS(1, .85f, d);
        }
        return ToPic(s, s, buf, null);
    }
    /// the cross a bright star makes in a telescope (four long spikes, four faint ones)
    static Pic SpikeSprite(int s) {
        var buf = new Vector3[s * s]; float h = s / 2f;
        for (int y = 0; y < s; y++) for (int x = 0; x < s; x++) {
            float dx = (x + .5f - h) / h, dy = (y + .5f - h) / h, d = MathF.Sqrt(dx * dx + dy * dy);
            float main = MathF.Exp(-MathF.Abs(dy) * 260) * MathF.Pow(MathF.Max(0, 1 - MathF.Abs(dx)), 3) + MathF.Exp(-MathF.Abs(dx) * 260) * MathF.Pow(MathF.Max(0, 1 - MathF.Abs(dy)), 3);
            float u = (dx + dy) * .7071f, v = (dx - dy) * .7071f;
            float diag = (MathF.Exp(-MathF.Abs(v) * 400) * MathF.Pow(MathF.Max(0, 1 - MathF.Abs(u) * 1.6f), 4) + MathF.Exp(-MathF.Abs(u) * 400) * MathF.Pow(MathF.Max(0, 1 - MathF.Abs(v) * 1.6f), 4)) * .25f;
            buf[y * s + x] = Vector3.One * (main + diag) * .9f * SS(1, .9f, d);
        }
        return ToPic(s, s, buf, null);
    }

    /* ---------- Milky Way band ---------- */
    static Pic MilkyWay(int w, int h) {
        var buf = new Vector3[w * h];
        var warm = C("#ffb070"); var cool = C("#8fa6d8"); var core = C("#ffe2b8");
        Parallel.For(0, h, Par, y => {
            for (int x = 0; x < w; x++) {
                float u = x / (float)w * 2 - 1, v = y / (float)h * 2 - 1;
                // a band across, bending gently, wider and warmer in the middle
                float centre = .12f * MathF.Sin(u * 2.1f + .4f) + .06f * Fbm(u * 1.3f, 4.2f, 3);
                float width = .2f + .16f * MathF.Exp(-u * u * 3);
                float dv = (v - centre) / width;
                float band = MathF.Exp(-dv * dv * 1.4f);
                float px = u * 3.2f, py = v * 6.4f;
                float clouds = Fbm(px + Fbm(px * .5f, py * .5f, 3) * 1.4f, py, 7) * .5f + .5f;
                float fine = Fbm(px * 4, py * 4, 4) * .5f + .5f;
                float light = band * MathF.Pow(clouds, 2.2f) * (.55f + .6f * fine);
                // dark dust lanes along the middle
                float dust = SS(.42f, .72f, Fbm(px * 1.7f + 9, py * 1.7f + 2, 6) * .5f + .5f) * MathF.Exp(-dv * dv * 3.5f);
                light *= 1 - dust * .92f;
                float warmth = MathF.Exp(-u * u * 5) * MathF.Exp(-dv * dv * 2.5f);
                var col = Vector3.Lerp(cool, warm, SS(.1f, .8f, warmth)) * light * .95f + core * MathF.Pow(warmth * clouds, 3) * .5f;
                // a faint glow over the whole sky
                col += cool * .012f * (Fbm(u * 2, v * 2, 3) * .5f + .5f);
                buf[y * w + x] = col;
            }
        });
        // stars: lots, crowding into the band, a few bright
        var rnd = new Random(7);
        for (int i = 0; i < 70000; i++) {
            float x = (float)rnd.NextDouble() * w, y = (float)rnd.NextDouble() * h;
            float u = x / w * 2 - 1, v = y / h * 2 - 1;
            float centre = .12f * MathF.Sin(u * 2.1f + .4f); float dv = (v - centre) / (.2f + .16f * MathF.Exp(-u * u * 3));
            float inBand = MathF.Exp(-dv * dv * 1.2f);
            if (rnd.NextDouble() > .18 + .82 * inBand) continue;
            double m = rnd.NextDouble(); float b = (float)(Math.Pow(m, 9) * 2.2 + .05 + .15 * m);
            var c = StarColors[rnd.Next(StarColors.Length)];
            int ix = (int)x, iy = (int)y;
            if (b < .35f) buf[iy * w + ix] += c * b * 1.1f;
            else Splat(buf, w, h, x, y, .55f + b * .5f, c * b);
        }
        return ToPic(w, h, buf, null);
    }

    /* ---------- nebulae ---------- */
    sealed record NebulaStyle((float t, Vector3 c)[] A, (float t, Vector3 c)[] Bp, float Mix, float Warp, float Filaments, float FilPow, float Diffuse, float Dust, float Scale, float Core, float Stars, float Exposure, float Stretch);
    static readonly NebulaStyle[] NebulaStyles = {
        // teal and white with brown dust (the first reference)
        new(new[] { (0f, C("#000000")), (.2f, C("#04262c")), (.45f, C("#0f7f86")), (.7f, C("#56e0d6")), (1f, C("#f4fffb")) },
            new[] { (0f, C("#000000")), (.25f, C("#2a120a")), (.55f, C("#7a4128")), (.8f, C("#d49a78")), (1f, C("#fff1e6")) },
            .55f, 1.6f, .7f, 5f, 1.25f, .55f, 1.5f, .9f, 1f, 3.2f, 1.25f),
        // electric blue veil, thin filaments (the third reference)
        new(new[] { (0f, C("#000000")), (.25f, C("#03153f")), (.5f, C("#0b4fd6")), (.78f, C("#3fb0ff")), (1f, C("#e6f7ff")) },
            new[] { (0f, C("#000000")), (.3f, C("#0a0a38")), (.6f, C("#2c3fd0")), (1f, C("#c8d8ff")) },
            .3f, 2.4f, 1.6f, 7f, .35f, .25f, 1.8f, .4f, .8f, 3.6f, 1f),
        // red, orange and purple fire (the fourth reference)
        new(new[] { (0f, C("#000000")), (.22f, C("#3a0408")), (.45f, C("#b0140e")), (.7f, C("#ff6a1a")), (.9f, C("#ffd27a")), (1f, C("#fff6e0")) },
            new[] { (0f, C("#000000")), (.3f, C("#26073f")), (.6f, C("#7b23b8")), (.85f, C("#d06cff")), (1f, C("#ffe0ff")) },
            .5f, 2f, 1f, 6f, 1f, .45f, 1.6f, .8f, .9f, 3.4f, 1.1f),
        // soft blue-green cloud full of young stars (the second reference)
        new(new[] { (0f, C("#000000")), (.3f, C("#031a2e")), (.6f, C("#0f5a78")), (.85f, C("#3fc6b0")), (1f, C("#dafff6")) },
            new[] { (0f, C("#000000")), (.3f, C("#0a1240")), (.65f, C("#2a52b8")), (1f, C("#cfe0ff")) },
            .6f, 1.3f, .35f, 4f, 1.1f, .3f, 1.3f, .5f, 2.2f, 2.6f, 1.4f),
        // amber glow with grey-blue haze (the fifth reference)
        new(new[] { (0f, C("#000000")), (.25f, C("#2a0f02")), (.5f, C("#a3460a")), (.75f, C("#ff9a3a")), (1f, C("#fff0d8")) },
            new[] { (0f, C("#000000")), (.3f, C("#10141c")), (.6f, C("#5a6680")), (1f, C("#e8eef8")) },
            .6f, 1.8f, .55f, 5f, 1f, .6f, 1.4f, .7f, .9f, 3f, 1.6f),
        // magenta and violet with a white-hot heart
        new(new[] { (0f, C("#000000")), (.25f, C("#2a0630")), (.5f, C("#a0157a")), (.75f, C("#ff4fa8")), (1f, C("#fff0fa")) },
            new[] { (0f, C("#000000")), (.3f, C("#100840")), (.6f, C("#4b2fd0")), (1f, C("#d8d0ff")) },
            .5f, 2.1f, .9f, 6f, .9f, .5f, 1.6f, 1.1f, 1f, 3.2f, 1.2f),
    };
    static Pic Nebula(int w, int h, NebulaStyle st, int seed) {
        var buf = new Vector3[w * h];
        var rnd = new Random(seed);
        float ox = (float)rnd.NextDouble() * 100, oy = (float)rnd.NextDouble() * 100, aspect = w / (float)h;
        float lobeA = (float)rnd.NextDouble() * MathF.PI * 2;
        // the star cluster lighting it from inside, and the way its light falls across the gas
        float sx = (float)(rnd.NextDouble() - .5) * .5f * aspect, sy = (float)(rnd.NextDouble() - .5) * .4f;
        var dens = new float[w * h];
        // how thick the gas is at a point (0..~1.5), the outline included
        float Gas(float u, float v, out float dust, out float mixT) {
            float px = u * st.Scale + ox, py = v * st.Scale + oy;
            float w1 = Fbm(px * .6f + 5.2f, py * .6f + 1.3f, 4), w2 = Fbm(px * .6f + 1.7f, py * .6f + 9.2f, 4);
            float k = st.Warp * .45f;
            float qx = px + k * w1, qy = py + k * w2;
            float big = Fbm(qx * .7f, qy * .7f, 5) * .5f + .5f;
            float mid = Fbm(qx * 1.6f + 11, qy * 1.6f + 3, 7) * .5f + .5f;
            // billows: soft, puffy cloud tops
            float billow = 1 - MathF.Abs(Fbm(qx * 2.8f + 4, qy * 2.8f + 8, 6));
            float body = MathF.Pow(Math.Clamp(big * .55f + mid * .45f - .3f, 0, 1) / .7f, 1.45f) * (.55f + .6f * billow * billow);
            float ridge = Ridged(qx * 1.9f + w2 * .5f, qy * 1.9f + w1 * .5f, 6);
            float fil = MathF.Pow(ridge, st.FilPow) * st.Filaments * .55f * (.3f + mid);
            float ru = u / (aspect * st.Stretch * .8f), rv = v / .8f;
            float lobe = .2f * MathF.Cos(MathF.Atan2(rv, ru) * 2 + lobeA) + .1f * MathF.Cos(MathF.Atan2(rv, ru) * 3 - lobeA);
            float r = MathF.Sqrt(ru * ru + rv * rv) + .55f * Fbm(px * .45f + 3, py * .45f + 3, 4) + lobe;
            float m = SS(1.08f, .05f, r);
            dust = SS(.52f, .8f, Fbm(qx * 2.6f + 9, qy * 2.6f + 4, 7) * .5f + .5f) * st.Dust;
            mixT = SS(.3f, .72f, Fbm(px * .4f + 7, py * .4f + 2, 4) * .5f + .5f) * st.Mix;
            return (body * st.Diffuse + fil) * m;
        }
        Parallel.For(0, h, Par, y => {
            for (int x = 0; x < w; x++) {
                float u = (x / (float)w * 2 - 1) * aspect, v = y / (float)h * 2 - 1;
                float edge = MathF.Min(MathF.Min(x, w - 1 - x) / (float)w, MathF.Min(y, h - 1 - y) / (float)h);
                float fade = SS(0, .1f, edge);
                if (fade <= 0) continue;
                float e = Gas(u, v, out var dust, out var mixT) * fade;
                if (e < .002f) { dens[y * w + x] = 0; continue; }
                // lit from the cluster: gas facing it glows, the far side of each billow falls into shadow
                float lx = sx - u, ly = sy - v, ll = MathF.Sqrt(lx * lx + ly * ly) + 1e-3f;
                float e2 = Gas(u + lx / ll * .035f, v + ly / ll * .035f, out _, out _) * fade;
                float facing = Math.Clamp((e - e2) * 9 + .55f, 0, 1.6f);
                float near = MathF.Exp(-ll * ll * 2.2f);
                float t = Math.Clamp(e * .95f + near * .25f, 0, 1);
                var col = Vector3.Lerp(Ramp(st.A, t), Ramp(st.Bp, t), mixT);
                col *= e * st.Exposure * (.35f + facing * (.6f + near * 1.2f)) * (1 - dust * .88f);
                col += Ramp(st.A, 1) * MathF.Pow(Math.Clamp(e, 0, 1.5f), 3.2f) * st.Core * (.4f + near);
                // the cluster's own glow
                col += Ramp(st.A, .85f) * near * near * .9f * st.Core * MathF.Min(1, e * 3 + .15f);
                buf[y * w + x] = col;
                dens[y * w + x] = e * (1 - dust * .6f);
            }
        });
        // young stars, crowded where the gas is thickest and around the cluster, a few big bright ones
        int n = (int)(w * h / 1700f * st.Stars);
        for (int i = 0, tries = 0; i < n && tries < n * 40; tries++) {
            float x = (float)rnd.NextDouble() * w, y = (float)rnd.NextDouble() * h;
            float u = (x / w * 2 - 1) * aspect, v = y / h * 2 - 1;
            float dd = dens[(int)y * w + (int)x] + 2.5f * MathF.Exp(-((u - sx) * (u - sx) + (v - sy) * (v - sy)) * 14);
            if (rnd.NextDouble() > .03 + dd * 1.2) continue;
            i++;
            double m = rnd.NextDouble(); float b = (float)(Math.Pow(m, 14) * 3.5 + .06 + .18 * m) * (.5f + Math.Min(dd, 1.2f));
            var c = StarColors[rnd.Next(4)];
            Splat(buf, w, h, x, y, .45f + b * .5f, c * b);
        }
        return ToPic(w, h, buf, null);
    }

    /* ---------- galaxies ---------- */
    static Pic Galaxy(int s, int kind, int seed) {
        var rnd = new Random(seed);
        var buf = new Vector3[s * s];
        bool elliptical = kind == 4;
        int arms = kind switch { 0 => 2, 1 => 2, 2 => 3, _ => 4 };
        float pitch = kind switch { 0 => .32f, 1 => .22f, 2 => .38f, _ => .28f };
        float inc = kind switch { 0 => .55f, 1 => 1.32f, 2 => .25f, 3 => .9f, _ => .5f };
        float rot = (float)rnd.NextDouble() * MathF.PI;
        float cosI = MathF.Cos(inc), sr = MathF.Sin(rot), cr = MathF.Cos(rot);
        var armCol = kind == 2 ? C("#9cc0ff") : C("#b8ccff"); var bulgeCol = C("#ffd9a0"); var hii = C("#ff5aa0"); var young = C("#7fb2ff");
        float ox = (float)rnd.NextDouble() * 50;
        Parallel.For(0, s, Par, y => {
            for (int x = 0; x < s; x++) {
                float u = (x + .5f) / s * 2 - 1, v = (y + .5f) / s * 2 - 1;
                float a = u * cr + v * sr, b = -u * sr + v * cr;
                float gx = a, gy = b / MathF.Max(cosI, .08f);
                float r = MathF.Sqrt(gx * gx + gy * gy) * 1.15f, th = MathF.Atan2(gy, gx);
                Vector3 col;
                if (elliptical) {
                    float re = MathF.Sqrt(a * a + b * b * 2.2f) * 1.3f;
                    float sersic = MathF.Exp(-7.67f * (MathF.Pow(re / .45f + 1e-4f, .25f) - 1)) * .25f;
                    col = bulgeCol * sersic * (1 + .15f * Fbm(u * 8 + ox, v * 8, 3));
                } else {
                    float logR = MathF.Log(r + .02f);
                    float phase = arms * (th - logR / MathF.Tan(pitch));
                    float wob = Fbm(gx * 3 + ox, gy * 3, 4) * 1.2f;
                    float arm = MathF.Pow(.5f + .5f * MathF.Cos(phase + wob), 3.2f);
                    float dustArm = MathF.Pow(.5f + .5f * MathF.Cos(phase + wob + .55f), 10);
                    float clump = Fbm(gx * 9 + ox, gy * 9, 5) * .5f + .5f;
                    float disk = MathF.Exp(-r / .26f) * SS(1, .7f, r);
                    float bulge = MathF.Exp(-(r * r) / (.012f)) * 1.6f + MathF.Exp(-r / .09f) * .55f;
                    float e = disk * (.18f + arm * 1.3f) * (.55f + .8f * clump);
                    float stars = MathF.Pow(Math.Max(clump - .55f, 0) * 2.3f, 3) * arm * disk * 2.5f;
                    float knots = MathF.Pow(Math.Max(Fbm(gx * 22 + ox, gy * 22, 3) - .2f, 0) * 1.6f, 4) * arm * disk * 3;
                    col = armCol * e * .9f + young * stars * 1.4f + hii * knots * 1.8f + bulgeCol * bulge;
                    col *= 1 - dustArm * disk * 2.2f * SS(.05f, .25f, r);
                    // seen from the side: the dust lane straight across the middle
                    if (inc > 1) col *= 1 - .85f * MathF.Exp(-(b * b) / .0009f) * SS(.75f, .1f, MathF.Abs(a)) * (b < 0 ? 1 : .5f);
                }
                buf[y * s + x] = col * 1.6f * SS(1, .8f, MathF.Sqrt(u * u + v * v));
            }
        });
        // foreground stars in front of it are left to the starfield; a few globular clusters around it
        for (int i = 0; i < 40; i++) { double ang = rnd.NextDouble() * Math.PI * 2, rr = .15 + rnd.NextDouble() * .6; Splat(buf, s, s, (float)(s / 2 + Math.Cos(ang) * rr * s / 2), (float)(s / 2 + Math.Sin(ang) * rr * s / 2 * .6), .6f, bulgeCol * .4f); }
        return ToPic(s, s, buf, null);
    }

    /* ---------- planets ---------- */
    public enum PlanetKind { Gas, Earth, Lava, Ice, Desert, GasRinged, IceRinged, Moon }
    /// the direction the sunlight comes from, the same for every planet so they all agree
    public static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-.62f, .42f, .66f));
    static Pic Planet(int s, PlanetKind kind, int seed) {
        var rnd = new Random(seed);
        bool rings = kind is PlanetKind.GasRinged or PlanetKind.IceRinged;
        float R = rings ? s / 5.0f : s / 2.35f; // planet radius in pixels (rings and the glowing air need room)
        float c0 = s / 2f;
        var rgb = new Vector3[s * s]; var alpha = new float[s * s];
        float tilt = (float)(rnd.NextDouble() - .5) * .8f, spin = (float)rnd.NextDouble() * 6;
        var ringN = Vector3.Normalize(new Vector3(.08f, 1f, .3f));
        float ct = MathF.Cos(tilt), st = MathF.Sin(tilt), cs = MathF.Cos(spin), sn = MathF.Sin(spin);
        var off = new Vector3((float)rnd.NextDouble() * 50, (float)rnd.NextDouble() * 50, (float)rnd.NextDouble() * 50);
        Vector3 Spin(Vector3 n) { // view space -> the planet's own (tilted, turned)
            var a = new Vector3(n.X * ct - n.Y * st, n.X * st + n.Y * ct, n.Z);
            return new Vector3(a.X * cs + a.Z * sn, a.Y, -a.X * sn + a.Z * cs);
        }
        var L = Sun; var Lt = Spin(L); var Vt = Spin(Vector3.UnitZ);
        (Vector3 air, float airK) = kind switch {
            PlanetKind.Earth => (C("#4f9dff"), 1.25f), PlanetKind.Lava => (C("#ff5a2a"), .85f), PlanetKind.Ice or PlanetKind.IceRinged => (C("#6fe0ff"), 1f),
            PlanetKind.Desert => (C("#ffb27a"), .5f), PlanetKind.Moon => (C("#000000"), 0f), _ => (C("#ffd8a8"), .55f) };
        var gasA = kind == PlanetKind.GasRinged
            ? new[] { (0f, C("#efe0bc")), (.18f, C("#cfa86c")), (.36f, C("#f6ead0")), (.52f, C("#b88a52")), (.7f, C("#e8d2a4")), (.85f, C("#9a7044")), (1f, C("#f2e6cc")) }
            : new[] { (0f, C("#f6e7cc")), (.14f, C("#c97f48")), (.3f, C("#ecd2a6")), (.45f, C("#8e4c2a")), (.6f, C("#f2dcb4")), (.75f, C("#b4683c")), (.88f, C("#e2bc8e")), (1f, C("#6e3a20")) };
        var iceA = new[] { (0f, C("#a8eef4")), (.35f, C("#5fbfe0")), (.6f, C("#8ddcec")), (1f, C("#c8f6fa")) };
        // craters: a bowl, a raised rim and a little scattered ground around, for the rocky ones
        var craters = new List<(Vector3 c, float r)>();
        if (kind is PlanetKind.Desert or PlanetKind.Moon or PlanetKind.Lava) {
            int nc = kind == PlanetKind.Moon ? 140 : kind == PlanetKind.Desert ? 70 : 20;
            for (int i = 0; i < nc; i++) {
                var cv = Vector3.Normalize(new Vector3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1));
                craters.Add((cv, (float)(.015 + Math.Pow(rnd.NextDouble(), 3.5) * .2)));
            }
        }
        // storms on the gas giants
        var storms = new List<(Vector3 c, float a, float b, bool red)>();
        if (kind is PlanetKind.Gas or PlanetKind.GasRinged) {
            storms.Add((Vector3.Normalize(new Vector3(.3f, -.36f, .88f)), .26f, .13f, kind == PlanetKind.Gas));
            for (int i = 0; i < 9; i++) { float la = (float)(rnd.NextDouble() - .5) * 1.4f, lo = (float)(rnd.NextDouble() * Math.PI * 2); storms.Add((new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo)), .04f + (float)rnd.NextDouble() * .05f, .025f + (float)rnd.NextDouble() * .02f, false)); }
        }
        // cyclones in Earth's clouds
        var cyclones = new List<(Vector3 c, float r, float dir)>();
        if (kind == PlanetKind.Earth) for (int i = 0; i < 5; i++) { float la = (float)(rnd.NextDouble() - .5) * 1.6f, lo = (float)(rnd.NextDouble() * Math.PI * 2); cyclones.Add((new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo)), .15f + (float)rnd.NextDouble() * .15f, la > 0 ? 1 : -1)); }

        float Craters(Vector3 nt) {
            float hgt = 0;
            foreach (var (cc, cr) in craters) {
                float dp = Vector3.Dot(nt, cc); if (dp < .93f && cr < .2f && dp < 1 - cr * cr * 2.5f) continue;
                float d = MathF.Acos(Math.Clamp(dp, -1, 1)) / cr;
                if (d < 1) hgt += (d * d - 1) * .55f * cr;
                hgt += MathF.Exp(-MathF.Pow((d - 1) / .16f, 2)) * .32f * cr;
                if (d > 1 && d < 2.2f) hgt += .04f * cr * (N3(nt.X * 90, nt.Y * 90, nt.Z * 90)) * (2.2f - d);
            }
            return hgt;
        }
        // the ground's height (for lighting its relief) at a point of the planet's own sphere
        float Height(Vector3 nt) => kind switch {
            PlanetKind.Earth => Math.Max(Fbm3(nt * 1.6f + off, 9) + .06f, 0) * (.6f + .9f * Ridged3(nt * 3.5f + off, 6)) * .5f,
            PlanetKind.Desert => (Fbm3(nt * 2.2f + off, 8) * .5f + .5f) * .06f + Ridged3(nt * 4 + off, 5) * .03f + Craters(nt),
            PlanetKind.Moon => (Fbm3(nt * 2.5f + off, 7) * .5f + .5f) * .04f + Craters(nt),
            PlanetKind.Lava => (Fbm3(nt * 3 + off, 7) * .5f + .5f) * .05f - MathF.Pow(Ridged3(nt * 2.4f + off, 6), 5) * .05f + Craters(nt) * .5f,
            _ => 0,
        };
        float bumpK = kind switch { PlanetKind.Earth => 4f, PlanetKind.Moon => 9f, PlanetKind.Desert => 8f, PlanetKind.Lava => 7f, _ => 0 };
        float RingDensity(float r) {
            if (r < 1.32f || r > 2.38f) return 0;
            float t = (r - 1.32f) / 1.06f;
            float fine = .72f + .28f * (N2(r * 55, 1.3f) * .6f + N2(r * 170, 4.1f) * .4f + .5f);
            float lanes = .86f + .14f * MathF.Sin(r * 140 + N2(r * 20, 7) * 4);
            float gap = 1 - .95f * MathF.Exp(-MathF.Pow((r - 1.95f) / .028f, 2)) - .7f * MathF.Exp(-MathF.Pow((r - 2.25f) / .008f, 2)) - .4f * MathF.Exp(-MathF.Pow((r - 1.62f) / .006f, 2));
            float env = SS(0, .06f, t) * SS(1, .9f, t) * (t < .28f ? .35f + t * 1.5f : 1);
            return Math.Clamp(fine * lanes * gap * env, 0, 1);
        }
        Vector3 RingColour(float r) {
            float k = N2(r * 12, 2.2f) * .5f + .5f;
            return kind == PlanetKind.IceRinged ? Vector3.Lerp(C("#9ab8c8"), C("#eef6ff"), k) : Vector3.Lerp(C("#a88e68"), C("#f4e6c6"), k) * (r < 1.6f ? .7f : 1);
        }

        Parallel.For(0, s, Par, py => {
            for (int px = 0; px < s; px++) {
                float x = (px + .5f - c0) / R, y = -(py + .5f - c0) / R; float r2 = x * x + y * y;
                Vector3 col = Vector3.Zero; float a = 0; float zs = float.NegativeInfinity;
                if (r2 <= 1) {
                    float z = MathF.Sqrt(1 - r2); zs = z;
                    var n = new Vector3(x, y, z); var nt = Spin(n);
                    float lat = nt.Y;
                    // relief: the normal tilted by how the ground rises and falls (all in the planet's own space)
                    var nb = nt;
                    if (bumpK > 0) {
                        const float e = .0025f;
                        var t1 = Vector3.Normalize(Vector3.Cross(MathF.Abs(nt.Y) < .99f ? Vector3.UnitY : Vector3.UnitX, nt)); var t2 = Vector3.Cross(nt, t1);
                        float h0 = Height(nt), h1 = Height(Vector3.Normalize(nt + t1 * e)), h2 = Height(Vector3.Normalize(nt + t2 * e));
                        nb = Vector3.Normalize(nt - (t1 * (h1 - h0) / e + t2 * (h2 - h0) / e) * bumpK * .05f);
                    }
                    float ndlS = Vector3.Dot(nt, Lt), ndl = Vector3.Dot(nb, Lt);
                    // the terminator: soft, as the sun sets across the ground
                    float lit = SS(-.1f, .4f, ndlS) * Math.Clamp(ndl * 1.05f + .05f, 0, 1.2f);
                    Vector3 albedo; Vector3 emit = Vector3.Zero; float spec = 0, cloud = 0;
                    switch (kind) {
                        case PlanetKind.Gas: case PlanetKind.GasRinged: {
                            // bands flowing round, torn into eddies where they meet
                            var w = nt + new Vector3(Fbm3(nt * 5 + off, 4), Fbm3(nt * 5 + off + Vector3.One * 7, 4) * .3f, Fbm3(nt * 5 + off + Vector3.One * 3, 4)) * .07f;
                            float shear = Fbm3(new Vector3(w.X * 3, w.Y * 26, w.Z * 3) + off, 5);
                            float t = w.Y * 3.4f + shear * .05f + Fbm3(w * 2 + off, 3) * .06f;
                            float band = (MathF.Sin(t * 6.2f) * .5f + .5f) * .7f + (MathF.Sin(t * 17 + shear * 2) * .5f + .5f) * .3f;
                            float streak = Fbm3(new Vector3(w.X * 10, w.Y * 70, w.Z * 10) + off, 4) * .5f + .5f;
                            albedo = Ramp(gasA, Math.Clamp(band * .85f + streak * .15f, 0, 1));
                            albedo *= .9f + .2f * streak;
                            foreach (var (sc, sa, sb, red) in storms) {
                                var d = nt - sc; float lx = d.X * MathF.Cos(.0f) , ly = d.Y;
                                float q = (lx * lx + d.Z * d.Z) / (sa * sa) + (ly * ly) / (sb * sb);
                                if (q < 2.2f) {
                                    float ang = MathF.Atan2(ly / sb, MathF.Sqrt(lx * lx + d.Z * d.Z) / sa * MathF.Sign(lx + 1e-6f));
                                    float swirl = MathF.Sin(ang * 2 + MathF.Sqrt(q) * 12 + Fbm3(nt * 30 + off, 3) * 2) * .5f + .5f;
                                    float k = MathF.Exp(-q * 1.3f);
                                    var sCol = red ? Vector3.Lerp(C("#b8402a"), C("#f0a27a"), swirl) : Vector3.Lerp(C("#f8f0e0"), C("#d8c8b0"), swirl);
                                    albedo = Vector3.Lerp(albedo, sCol, k * .9f);
                                }
                            }
                            albedo *= .58f + .42f * MathF.Pow(z, .6f); // the edge darkens
                            break;
                        }
                        case PlanetKind.Ice: case PlanetKind.IceRinged: {
                            float shear = Fbm3(new Vector3(nt.X * 3, nt.Y * 18, nt.Z * 3) + off, 5);
                            float t = nt.Y * 2.3f + shear * .06f;
                            albedo = Ramp(iceA, MathF.Sin(t * 5) * .5f + .5f);
                            albedo = Vector3.Lerp(albedo, C("#e8fcff"), SS(.75f, .95f, MathF.Abs(nt.Y)) * .6f);
                            albedo *= (.66f + .34f * MathF.Pow(z, .5f)) * (.95f + .1f * Fbm3(nt * 20 + off, 3));
                            break;
                        }
                        case PlanetKind.Earth: {
                            float hgt = Fbm3(nt * 1.6f + off, 9) + .06f;
                            float moist = Fbm3(nt * 2.4f + off + Vector3.One * 13, 6) * .5f + .5f;
                            float ice = SS(.7f, .78f, MathF.Abs(lat) + Fbm3(nt * 6 + off, 4) * .07f + Math.Max(hgt, 0) * .25f);
                            if (hgt < 0) {
                                float shelf = SS(-.08f, 0, hgt);
                                albedo = Vector3.Lerp(Vector3.Lerp(C("#020f2c"), C("#073a72"), SS(-.6f, -.05f, hgt)), C("#1e8aa0"), shelf * .7f);
                                spec = 1;
                            } else {
                                float m = Math.Clamp(Ridged3(nt * 3.5f + off, 6), 0, 1);
                                float dry = SS(.45f, .3f, moist) * SS(.55f, .15f, MathF.Abs(lat));
                                var green = Vector3.Lerp(C("#2f6a24"), C("#1d4a1a"), SS(.5f, .8f, moist));
                                var low = Vector3.Lerp(green, C("#c9a66a"), dry);
                                low = Vector3.Lerp(low, C("#7a8a5a"), SS(.45f, .65f, MathF.Abs(lat)) * .6f); // tundra
                                albedo = Vector3.Lerp(low, C("#6e5e48"), SS(.25f, .6f, hgt * (.6f + m)));
                                albedo = Vector3.Lerp(albedo, C("#f0f0ee"), SS(.55f, .75f, hgt * (.6f + m)));
                                float city = MathF.Pow(Math.Max(Fbm3(nt * 46 + off, 3), 0) * 2.3f, 5) * SS(.0f, .12f, hgt) * (1 - dry * .7f) * (1 - ice);
                                emit = C("#ffb35a") * city * 2.2f;
                            }
                            albedo = Vector3.Lerp(albedo, C("#f6f9ff"), ice);
                            // clouds: swirled, with cyclones, and their shadows on the ground
                            float Cloud(Vector3 q) {
                                foreach (var (cc, cr, dir) in cyclones) {
                                    float d = Vector3.Distance(q, cc) / cr; if (d > 2.2f) continue;
                                    float tw = 2.4f * dir * MathF.Exp(-d * d * 1.6f) * SS(2.2f, 1.3f, d); // (eases to nothing at its edge: no seam)
                                    var ax = cc; float c2 = MathF.Cos(tw), s2 = MathF.Sin(tw);
                                    q = q * c2 + Vector3.Cross(ax, q) * s2 + ax * Vector3.Dot(ax, q) * (1 - c2);
                                }
                                var cp = q * 2.2f + off + new Vector3(Fbm3(q * 3 + off, 3), Fbm3(q * 3 + off + Vector3.One * 5, 3) * .3f, Fbm3(q * 3 + off + Vector3.One * 9, 3)) * .5f;
                                float c = Fbm3(cp, 8) + .1f * Fbm3(new Vector3(q.X * 4, q.Y * 22, q.Z * 4) + off, 4);
                                return SS(.02f, .42f, c);
                            }
                            cloud = Cloud(nt);
                            float shadow = Cloud(Vector3.Normalize(nt + Lt * .012f));
                            albedo *= 1 - shadow * .45f * (1 - cloud);
                            spec *= (1 - cloud) * (1 - ice);
                            emit *= 1 - cloud * .85f;
                            break;
                        }
                        case PlanetKind.Lava: {
                            float rock = Fbm3(nt * 3 + off, 7) * .5f + .5f;
                            albedo = Vector3.Lerp(C("#100a08"), C("#3e2e26"), rock) * (.8f + .4f * Fbm3(nt * 25 + off, 3));
                            float crack = MathF.Pow(Ridged3(nt * 2.4f + off, 6), 5);
                            float pool = SS(.32f, .58f, Fbm3(nt * 1.3f + off + Vector3.One * 4, 5));
                            float heat = Math.Clamp(crack * 1.7f + pool * (.7f + .4f * Fbm3(nt * 9 + off, 3)), 0, 1.4f);
                            emit = Ramp(new[] { (0f, C("#000000")), (.3f, C("#6a0802")), (.6f, C("#ff3a08")), (.85f, C("#ff9a2a")), (1f, C("#fff0a0")) }, Math.Min(heat, 1)) * (heat * 1.5f);
                            albedo = Vector3.Lerp(albedo, C("#1a0805"), Math.Min(heat, 1));
                            break;
                        }
                        default: { // desert / moon
                            float hgt = Fbm3(nt * 2.2f + off, 8) * .5f + .5f;
                            float maria = SS(.48f, .62f, Fbm3(nt * 1.1f + off + Vector3.One * 3, 5) * .5f + .5f);
                            albedo = kind == PlanetKind.Moon
                                ? Vector3.Lerp(Vector3.Lerp(C("#8c8882"), C("#c4beb6"), hgt), C("#4c4a48"), maria * .8f)
                                : Ramp(new[] { (0f, C("#4a2210")), (.3f, C("#9a4a24")), (.55f, C("#d4874e")), (.8f, C("#f0ba84")), (1f, C("#fbe4c6")) }, hgt + Fbm3(nt * 11 + off, 4) * .1f);
                            if (kind == PlanetKind.Desert) albedo = Vector3.Lerp(albedo, C("#f6e8dc"), SS(.86f, .94f, MathF.Abs(lat)) * .8f); // frost caps
                            albedo *= .9f + .2f * Fbm3(nt * 40 + off, 3);
                            break;
                        }
                    }
                    // the rings' shadow on the planet
                    if (rings) {
                        float denom = Vector3.Dot(ringN, L);
                        if (MathF.Abs(denom) > 1e-3f) { float tt = -Vector3.Dot(ringN, n) / denom; if (tt > 0) { var hit = n + L * tt; lit *= 1 - RingDensity(hit.Length()) * .85f; } }
                    }
                    var hv = Vector3.Normalize(Lt + Vt);
                    float sp = MathF.Pow(Math.Max(Vector3.Dot(nb, hv), 0), 90) * spec * lit + MathF.Pow(Math.Max(Vector3.Dot(nb, hv), 0), 12) * spec * lit * .08f;
                    float fres = MathF.Pow(1 - z, 2.4f);
                    float night = 1 - SS(-.22f, .06f, ndlS);
                    var surf = albedo * lit;
                    if (kind == PlanetKind.Earth) {
                        surf = Vector3.Lerp(surf, Vector3.One * (.06f + 1.05f * Math.Clamp(Vector3.Dot(nt, Lt) + .08f, 0, 1)), cloud * .95f); // clouds lit on their own
                        // sunset along the terminator
                        surf += C("#ff7a3a") * MathF.Exp(-MathF.Pow(ndlS / .07f, 2)) * .22f * (.3f + fres);
                    }
                    col = surf + Vector3.One * sp * .9f
                        + air * fres * airK * (.06f + .95f * Math.Clamp(ndlS + .3f, 0, 1))
                        + emit * (kind == PlanetKind.Lava ? (.55f + .45f * night) : night);
                    a = SS(1, .994f, MathF.Sqrt(r2)); col *= a; // (premultiplied: the very edge is part-covered)
                }
                // the glowing air just outside the edge, brightest towards the sun
                if (airK > 0 && r2 > .96f) {
                    float d = MathF.Sqrt(r2) - 1;
                    if (d > -.04f && d < .22f) {
                        var dir = Vector3.Normalize(new Vector3(x, y, 0));
                        float side = Math.Clamp(Vector3.Dot(dir, L) * .8f + .45f, 0, 1);
                        float g = (MathF.Exp(-Math.Max(d, 0) / .022f) * .9f + MathF.Exp(-Math.Max(d, 0) / .07f) * .25f) * side * airK;
                        col += air * g * (r2 > 1 ? 1 : .6f); if (r2 > 1) a = Math.Max(a, Math.Min(1, g * .25f)); // (overlaps the edge: no dark seam)
                    }
                }
                // rings: in front of the planet, or seen beside it; the planet's shadow falls on them
                if (rings && MathF.Abs(ringN.Z) > 1e-3f) {
                    float zr = -(ringN.X * x + ringN.Y * y) / ringN.Z;
                    var p = new Vector3(x, y, zr); float rr = p.Length();
                    float dn = RingDensity(rr);
                    if (dn > 0 && zr > zs) {
                        float pl = Vector3.Dot(p, L);
                        bool shadow = pl < 0 && (p - L * pl).Length() < 1;
                        float lightR = (shadow ? .04f : 1f) * (.6f + .4f * MathF.Abs(Vector3.Dot(ringN, L)));
                        var rc = RingColour(rr) * lightR * 1.05f;
                        float ra = dn * .93f;
                        col = rc * ra + col * (1 - ra); a = ra + a * (1 - ra);
                    }
                }
                rgb[py * s + px] = col; alpha[py * s + px] = a;
            }
        });
        var px2 = new byte[s * s * 4];
        Parallel.For(0, s, Par, y => {
            for (int x = 0; x < s; x++) {
                int i = y * s + x; var c = rgb[i]; float a = alpha[i];
                c = new Vector3(c.X / (1 + c.X * .25f), c.Y / (1 + c.Y * .25f), c.Z / (1 + c.Z * .25f)) * 1.1f;
                float d = (Hash(x, y) - .5f) / 255f;
                px2[i * 4] = B(c.X + d); px2[i * 4 + 1] = B(c.Y + d); px2[i * 4 + 2] = B(c.Z + d); px2[i * 4 + 3] = B(a);
            }
        });
        return new Pic(s, s, px2);
    }

    /* ---------- a planet blowing up ---------- */
    /// glowing cracks across a sphere (laid over a planet as it starts to break up)
    static Pic Cracks(int s) {
        float R = s / 2.35f, c0 = s / 2f; var buf = new Vector3[s * s];
        Parallel.For(0, s, Par, py => {
            for (int px = 0; px < s; px++) {
                float x = (px + .5f - c0) / R, y = -(py + .5f - c0) / R, r2 = x * x + y * y;
                if (r2 > 1) continue;
                var n = new Vector3(x, y, MathF.Sqrt(1 - r2));
                float cr = MathF.Pow(Ridged3(n * 2.2f + new Vector3(7, 3, 1), 6), 7) * 2.2f + MathF.Pow(Ridged3(n * 6 + new Vector3(2, 9, 4), 4), 9);
                var col = Ramp(new[] { (0f, C("#000000")), (.25f, C("#8a1004")), (.55f, C("#ff4a0a")), (.8f, C("#ffb03a")), (1f, C("#fff6c8")) }, Math.Min(cr, 1)) * cr * 1.6f;
                buf[py * s + px] = col * SS(1, .97f, MathF.Sqrt(r2));
            }
        });
        return ToPic(s, s, buf, null);
    }
    /// the fireball: a hot core, boiling orange and deep red, ragged and full of fine turbulence (not a flat white disc)
    static Pic Fireball(int s) {
        var buf = new Vector3[s * s]; float c0 = s / 2f;
        Parallel.For(0, s, Par, py => {
            for (int px = 0; px < s; px++) {
                float u = (px + .5f - c0) / c0, v = (py + .5f - c0) / c0, r = MathF.Sqrt(u * u + v * v);
                if (r > 1) continue;
                float ang = MathF.Atan2(v, u);
                float w1 = Fbm(u * 2.2f + 3, v * 2.2f, 4), w2 = Fbm(u * 2.2f, v * 2.2f + 7, 4);
                float turb = Fbm(u * 4.5f + w1 * 1.2f, v * 4.5f + w2 * 1.2f, 8) * .5f + .5f;
                float billow = 1 - MathF.Abs(Fbm(u * 9 + w2, v * 9 + w1, 6));
                float rays = MathF.Pow(Fbm(MathF.Cos(ang) * 5 + 3, MathF.Sin(ang) * 5 + 3, 5) * .5f + .5f, 1.5f);
                float edge = .45f + .32f * turb + .28f * rays;
                float d = r / edge;
                float heat = Math.Clamp(1.1f - d, 0, 1) * (.45f + .75f * turb) * (.7f + .45f * billow);
                var col = Ramp(new[] { (0f, C("#000000")), (.18f, C("#1e0603")), (.38f, C("#6e1405")), (.58f, C("#c8420c")), (.78f, C("#ff8a2a")), (.93f, C("#ffd08a")), (1f, C("#fff2d8")) }, Math.Min(heat * 1.1f, 1)) * heat * 1.5f;
                buf[py * s + px] = col * SS(1, .85f, r);
            }
        });
        return ToPic(s, s, buf, null);
    }
    /// the shock wave, seen nearly edge-on: a thin, faint ring with fine streaks of debris inside it
    static Pic Shock(int s) {
        var buf = new Vector3[s * s]; float c0 = s / 2f;
        Parallel.For(0, s, Par, py => {
            for (int px = 0; px < s; px++) {
                float u = (px + .5f - c0) / c0, v = (py + .5f - c0) / c0, r = MathF.Sqrt(u * u + v * v);
                if (r > 1) continue;
                float ang = MathF.Atan2(v, u);
                float wob = Fbm(MathF.Cos(ang) * 4 + 5, MathF.Sin(ang) * 4 + 5, 5) * .015f;
                float d = (r - .93f - wob) / .008f;
                float ring = MathF.Exp(-d * d) + .25f * MathF.Exp(-MathF.Pow((r - .9f - wob) / .03f, 2));
                float streak = MathF.Pow(Fbm(MathF.Cos(ang) * 60, MathF.Sin(ang) * 60, 3) * .5f + .5f, 6) * SS(.45f, .9f, r) * SS(.96f, .9f, r) * 1.6f;
                float tear = .45f + .55f * MathF.Pow(Fbm(MathF.Cos(ang) * 7, MathF.Sin(ang) * 7, 5) * .5f + .5f, 1.4f);
                buf[py * s + px] = (C("#cfe4ff") * ring + C("#ffc89a") * streak * .5f) * tear;
            }
        });
        return ToPic(s, s, buf, null);
    }
    /// the dust and rock left behind: a dark cloud that blots out the stars, its sunward side faintly lit
    static Pic Smoke(int s) {
        var rgb = new Vector3[s * s]; var alpha = new float[s * s]; float c0 = s / 2f;
        var sun = new Vector2(Sun.X, -Sun.Y);
        Parallel.For(0, s, Par, py => {
            for (int px = 0; px < s; px++) {
                float u = (px + .5f - c0) / c0, v = (py + .5f - c0) / c0, r = MathF.Sqrt(u * u + v * v);
                if (r > 1) continue;
                float w1 = Fbm(u * 1.8f + 9, v * 1.8f, 4), w2 = Fbm(u * 1.8f, v * 1.8f + 4, 4);
                float dens = Fbm(u * 3.5f + w1, v * 3.5f + w2, 8) * .5f + .5f;
                float shell = SS(1, .55f, r + (dens - .5f) * .4f) * (.35f + .65f * SS(.1f, .6f, r)); // thinner in the middle, like a blown-out shell
                float a = Math.Clamp((dens - .3f) * 1.8f, 0, 1) * shell;
                float lit = Math.Clamp(.25f + Vector2.Dot(Vector2.Normalize(new Vector2(u, v) + new Vector2(1e-4f)), sun) * .5f * r + (dens - .5f) * .6f, 0, 1);
                var col = Vector3.Lerp(C("#0c0a09"), C("#5a4a3c"), lit * lit);
                rgb[py * s + px] = col * Math.Min(1, a * 1.3f); alpha[py * s + px] = Math.Min(1, a * 1.3f);
            }
        });
        return ToPic(s, s, rgb, alpha, tonemap: false);
    }
}
