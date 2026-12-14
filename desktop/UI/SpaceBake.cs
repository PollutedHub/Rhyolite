using System.Numerics;
using SkiaSharp;
namespace Rhyolite.UI;

/// The Space theme's sky, worked out once on the CPU (a few seconds, then kept on disk) so it shows on every PC, with a
/// graphics card or without. Everything is a function of direction: the camera only turns, so the sky can be painted
/// in advance onto the six faces of a cube (the Milky Way with its dust lanes, nebulae, galaxies), plus sharper
/// close-ups (patches) of TON 618 (a quasar's black hole, its accretion disk bent over and under it by gravity and the
/// stars behind it lensed, worked out by following each ray of light past it) and a big spiral galaxy. The stars
/// aren't painted: they're a list (Stars) drawn sharp each frame. The planets you fly past are pictures of their own
/// (PlanetSprite).
/// Realistic on purpose: empty space is black, nothing glows over the window, the hole's shadow is black.
static class SpaceBake {
    /// bump when the picture changes (the cache on disk is kept by this)
    public const int Look = 5;
    const float PI = MathF.PI;

    /* =================== noise (small hashes, no tables) =================== */
    static float Fr(float x) => x - MathF.Floor(x);
    static Vector3 Fr(Vector3 v) => v - new Vector3(MathF.Floor(v.X), MathF.Floor(v.Y), MathF.Floor(v.Z));
    static float H13(Vector3 p) {
        p = Fr(p * 0.1031f); p += new Vector3(Vector3.Dot(p, new Vector3(p.Z + 31.32f, p.Y + 31.32f, p.X + 31.32f)));
        return Fr((p.X + p.Y) * p.Z);
    }
    static Vector3 H33(Vector3 p) {
        p = Fr(p * new Vector3(0.1031f, 0.1030f, 0.0973f)); p += new Vector3(Vector3.Dot(p, new Vector3(p.Y + 33.33f, p.X + 33.33f, p.Z + 33.33f)));
        return Fr(new Vector3((p.X + p.Y) * p.Z, (p.X + p.X) * p.Y, (p.Y + p.X) * p.X));
    }
    static float H12(float x, float y) {
        var p = Fr(new Vector3(x, y, x) * 0.1031f); p += new Vector3(Vector3.Dot(p, new Vector3(p.Y + 33.33f, p.Z + 33.33f, p.X + 33.33f)));
        return Fr((p.X + p.Y) * p.Z);
    }
    static float Mix(float a, float b, float t) => a + (b - a) * t;
    static float Noise3(Vector3 x) {
        float ix = MathF.Floor(x.X), iy = MathF.Floor(x.Y), iz = MathF.Floor(x.Z);
        float fx = x.X - ix, fy = x.Y - iy, fz = x.Z - iz;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
        var i = new Vector3(ix, iy, iz);
        return Mix(Mix(Mix(H13(i), H13(i + new Vector3(1, 0, 0)), fx), Mix(H13(i + new Vector3(0, 1, 0)), H13(i + new Vector3(1, 1, 0)), fx), fy),
                   Mix(Mix(H13(i + new Vector3(0, 0, 1)), H13(i + new Vector3(1, 0, 1)), fx), Mix(H13(i + new Vector3(0, 1, 1)), H13(i + new Vector3(1, 1, 1)), fx), fy), fz);
    }
    static float Noise2(float x, float y) {
        float ix = MathF.Floor(x), iy = MathF.Floor(y), fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        return Mix(Mix(H12(ix, iy), H12(ix + 1, iy), fx), Mix(H12(ix, iy + 1), H12(ix + 1, iy + 1), fx), fy);
    }
    static float Fbm3(Vector3 p, int oct = 5) {
        float s = 0, a = .5f;
        for (int i = 0; i < oct; i++) { s += a * Noise3(p); p = p * 2.03f + new Vector3(1.7f, 9.2f, 3.1f); a *= .5f; }
        return s;
    }
    static float Fbm2(float x, float y, int oct = 6) {
        float s = 0, a = .5f;
        for (int i = 0; i < oct; i++) { s += a * Noise2(x, y); float nx = x * 1.6f - y * 1.2f + 3.1f, ny = x * 1.2f + y * 1.6f + 1.7f; x = nx; y = ny; a *= .5f; }
        return s;
    }
    static float Ss(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
    static float At2(float y, float x) => MathF.Atan2(y, x);
    static Vector3 N(Vector3 v) => Vector3.Normalize(v);
    static Vector3 V(float x, float y, float z) => new(x, y, z);

    /* =================== where things are =================== */
    public static Vector3 DirOf(float yaw, float pitch) => V(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
    static Vector3 TangentOf(Vector3 c) => N(Vector3.Cross(MathF.Abs(c.Y) > .95f ? V(1, 0, 0) : V(0, 1, 0), c));

    /* =================== stars =================== */
    static Vector3 StarColour(float h) =>
        h < .12f ? V(.62f, .74f, 1f) : h < .35f ? V(.82f, .88f, 1f) : h < .65f ? V(1f, .98f, .95f) : h < .85f ? V(1f, .88f, .7f) : V(1f, .7f, .5f);
    /// the sky as a cube: a direction's face (0-5) and where on it (-1..1)
    static (float u, float v, int f) FaceUV(Vector3 d) {
        float ax = MathF.Abs(d.X), ay = MathF.Abs(d.Y), az = MathF.Abs(d.Z);
        if (ax >= ay && ax >= az) return (d.Y / ax, d.Z / ax, d.X > 0 ? 0 : 1);
        if (ay >= az) return (d.X / ay, d.Z / ay, d.Y > 0 ? 2 : 3);
        return (d.X / az, d.Y / az, d.Z > 0 ? 4 : 5);
    }
    public static Vector3 FaceDir(float u, float v, int f) {
        float s = f % 2 == 0 ? 1 : -1;
        return N(f < 2 ? V(s, u, v) : f < 4 ? V(u, s, v) : V(u, v, s));
    }
    // the star layers: cells across a face, chance of a star in a cell (more in the Milky Way), brightness. All of them
    // are drawn live, each star sharp (painted into the cube faces, faint stars blur into a grey fog)
    static readonly (float cells, float chance, float crowd, float bright, float seed, bool big)[] Layers = {
        (7, .16f, 0, .8f, 1, true), (34, .3f, .3f, .9f, 2, false), (70, .28f, .5f, .6f, 3, false), (130, .12f, .7f, .4f, 4, false),
    };
    const int LiveLayers = 4;
    /// one star of a layer, if this cell has one: its direction, brightness (m), colour, and whether it gets spikes
    static bool StarOf(int layer, int f, float cx, float cy, out Vector3 dir, out float m, out Vector3 col, out bool spikes) {
        var L = Layers[layer];
        var key = V(cx, cy, f * 37f + L.seed);
        var h = H33(key);
        float jit = L.big ? .36f : .7f;
        var j = H33(key + V(17, 17, 17));
        float su = (cx + .5f - jit * .5f + jit * j.X) / L.cells * 2 - 1, sv = (cy + .5f - jit * .5f + jit * j.Y) / L.cells * 2 - 1;
        dir = FaceDir(su, sv, f);
        float chance = L.chance;
        if (L.crowd > 0) { MilkyWay(dir, out _, out float crowd); chance += L.crowd * Math.Clamp(crowd, 0, 1); }
        m = L.big ? 1 + h.Y * h.Y * 3 : MathF.Pow(h.Y, 6) * 1.6f + h.Y * .18f + .03f;
        col = StarColour(H13(key + V(5, 5, 5)));
        spikes = L.big && h.Z > .66f;   // only some of the bright ones, so it doesn't look like a cartoon
        return h.X <= chance;
    }
    /// a painted star layer at direction d (pa: one pixel, as an angle)
    static Vector3 StarLayer(Vector3 d, int layer, float pa, Vector3 rt, Vector3 up) {
        var L = Layers[layer];
        var (u, v, f) = FaceUV(d);
        float cx = MathF.Floor((u * .5f + .5f) * L.cells), cy = MathF.Floor((v * .5f + .5f) * L.cells);
        if (!StarOf(layer, f, cx, cy, out var sd, out float m, out var sc, out bool spikes)) return Vector3.Zero;
        var o = d - sd; float r = o.Length() / pa;
        if (r > 60) return Vector3.Zero;
        var col = sc * MathF.Exp(-r * r / (.5f + m * .35f)) * m * L.bright;
        if (L.big) {
            col += sc * MathF.Exp(-r / (1.5f + m * .9f)) * .12f * m * L.bright * Ss(40, 20, r);
            if (spikes) {
                float ox = MathF.Abs(Vector3.Dot(o, rt)) / pa, oy = MathF.Abs(Vector3.Dot(o, up)) / pa;
                float sp = MathF.Exp(-ox / (3 + m * 3)) * MathF.Exp(-oy * oy * 1.5f) + MathF.Exp(-oy / (3 + m * 3)) * MathF.Exp(-ox * ox * 1.5f);
                col += sc * sp * .1f * m * L.bright * Ss(40, 20, r);
            }
        }
        return col;
    }

    /* =================== the Milky Way =================== */
    static readonly Vector3 GalN = N(V(.32f, .88f, -.35f));
    static readonly Vector3 GalC = N(Vector3.Cross(GalN, V(0, 0, 1)));
    /// its light here (col), and how crowded with stars it is (crowd)
    static void MilkyWay(Vector3 d, out Vector3 col, out float crowd) {
        float b = Vector3.Dot(d, GalN);
        var d2 = N(d - GalN * b);
        float l = MathF.Acos(Math.Clamp(Vector3.Dot(d2, GalC), -1, 1));
        float band = MathF.Exp(-b * b / .018f), bulge = MathF.Exp(-b * b / .03f - l * l / .35f);
        col = Vector3.Zero; crowd = 0;
        if (band + bulge < .01f) return;
        float cl = Fbm3(d * 5);
        float fine = Fbm3(d * 22 + V(4, 4, 4));
        float lanes = Ss(.42f, .72f, Fbm3(d * 9 + V(7, 1, 3)) + .25f * fine) * MathF.Exp(-b * b / .004f);
        float glow = band * (.08f + 1.1f * cl * cl * cl) + bulge * (.5f + 1.4f * cl * cl);
        glow *= .55f + .9f * fine * fine;
        var c = Vector3.Lerp(V(.42f, .5f, .8f), V(1f, .76f, .5f), Math.Clamp(bulge * 1.6f, 0, 1));
        col = c * glow * (1 - .97f * lanes) * .07f;
        col += V(.85f, .15f, .25f) * Ss(.62f, .8f, Fbm3(d * 14 + V(11, 11, 11))) * band * .05f * (1 - lanes);
        crowd = Math.Clamp(band * (.5f + cl) + bulge, 0, 2) * (1 - .8f * lanes);
    }

    /* =================== nebulae: glowing gas lit by young stars, with dark dust =================== */
    static Vector3 Nebula(Vector3 d, Vector3 c, float rad, Vector3 cA, Vector3 cB, float seed) {
        float k = Vector3.Dot(d, c);
        if (k < MathF.Cos(rad)) return Vector3.Zero;
        var t1 = TangentOf(c); var t2 = Vector3.Cross(c, t1);
        float sr = MathF.Sin(rad);
        float qx = Vector3.Dot(d, t1) / sr, qy = Vector3.Dot(d, t2) / sr;
        float fall = Ss(1, .15f, MathF.Sqrt(qx * qx + qy * qy * 1.35f * 1.35f));
        if (fall <= 0) return Vector3.Zero;
        float wx = Fbm2(qx * 2.2f + seed, qy * 2.2f + seed), wy = Fbm2(qx * 2.2f + seed + 5.2f, qy * 2.2f + seed + 5.2f);
        float n1 = Fbm2(qx * 3 + wx * 2.4f + .08f + seed, qy * 3 + wy * 2.4f + seed);
        float n2 = Fbm2(qx * 4.5f - wx * 1.8f + seed + 9, qy * 4.5f - wy * 1.8f + seed + 9);
        float dust = Ss(.48f, .72f, Fbm2(qx * 6 + wx * 3 + seed + 2, qy * 6 + wy * 3 + seed + 2));
        float a = MathF.Pow(Math.Clamp(n1, 0, 1), 3.4f) * 2.6f;
        float b = MathF.Pow(Math.Clamp(n2, 0, 1), 3.8f) * 2.2f;
        float rims = Ss(.4f, .75f, n1) * (1 - Ss(.75f, .9f, n1)); rims *= rims;
        float ql = MathF.Sqrt(qx * qx + qy * qy);
        var col = cA * a + cB * b * (.4f + .6f * Ss(.2f, .9f, 1 - ql)) + V(1f, .85f, .7f) * rims * .2f;
        return col * fall * fall * (1 - .88f * dust) * .5f;
    }

    /* =================== a spiral galaxy, seen at a slant =================== */
    static Vector3 Spiral(Vector3 d, Vector3 c, float rad, float tilt, float turn, float seed) {
        float k = Vector3.Dot(d, c);
        if (k < MathF.Cos(rad * 1.2f)) return Vector3.Zero;
        var t1 = TangentOf(c); var t2 = Vector3.Cross(c, t1);
        float sr = MathF.Sin(rad);
        float qx0 = Vector3.Dot(d, t1) / sr, qy0 = Vector3.Dot(d, t2) / sr;
        float ct = MathF.Cos(turn), st = MathF.Sin(turn);
        float qx = qx0 * ct - qy0 * st, qy = (qx0 * st + qy0 * ct) / tilt;
        float r = MathF.Sqrt(qx * qx + qy * qy); float th = At2(qy, qx);
        if (r > 1.25f) return Vector3.Zero;
        float ph = 2 * th - MathF.Log(r + .02f) * 4.2f + Fbm2(qx * 6 + seed, qy * 6 + seed) * 1.5f;
        float arm = MathF.Pow(.5f + .5f * MathF.Cos(ph), 3);
        float disk = MathF.Exp(-r * 3.6f), bulge = MathF.Exp(-r * r * 55);
        float lane = MathF.Pow(.5f + .5f * MathF.Cos(ph + .9f), 8) * Ss(.05f, .25f, r) * MathF.Exp(-r * 2);
        float knots = Ss(.62f, .85f, Fbm2(qx * 22 + seed, qy * 22 + seed)) * arm * disk;
        float grain = .7f + .6f * Fbm2(qx * 30 + seed + 3, qy * 30 + seed + 3);
        var col = V(.55f, .68f, 1f) * (disk + MathF.Exp(-r * 1.6f) * .2f) * (.18f + arm * 1.6f) * grain
                + V(1f, .82f, .58f) * (bulge * 3 + MathF.Exp(-r * 9) * .6f)
                + V(1f, .35f, .55f) * knots * 1.4f;
        col *= 1 - .8f * lane;
        return col * Ss(1.25f, .6f, r) * .5f;
    }

    /* =================== far-away galaxies: tiny smudges (like the Hubble Deep Field) =================== */
    static Vector3 FarGalaxies(Vector3 d, float pa) {
        const float cells = 36;
        var (u, v, f) = FaceUV(d);
        float cx = MathF.Floor((u * .5f + .5f) * cells), cy = MathF.Floor((v * .5f + .5f) * cells);
        var key = V(cx, cy, f * 37f + 91);
        var h = H33(key);
        if (h.X > .3f) return Vector3.Zero;
        var j = H33(key + V(13, 13, 13));
        var gp = FaceDir((cx + .4f + .2f * j.X) / cells * 2 - 1, (cy + .4f + .2f * j.Y) / cells * 2 - 1, f);
        var t1 = TangentOf(gp); var t2 = Vector3.Cross(gp, t1);
        var o = d - gp;
        // its size is in arc, not pixels: the same on every screen (about 1.5 to 6 px on a 1080p screen)
        const float px = .00078f;
        float qx0 = Vector3.Dot(o, t1) / px, qy0 = Vector3.Dot(o, t2) / px;
        float a = h.Y * 6.283f, ca = MathF.Cos(a), sa = MathF.Sin(a);
        float qx = qx0 * ca - qy0 * sa, qy = qx0 * sa + qy0 * ca;
        float size = 1.2f + h.Z * h.Z * h.Z * 4.5f;
        float e = .25f + .75f * H13(key + V(4, 4, 4));
        float r = MathF.Sqrt(qx * qx + qy * qy / (e * e)) / size;
        if (r > 3) return Vector3.Zero;
        float th = At2(qy / e, qx);
        float arms = h.Z > .55f ? .55f + .45f * MathF.Cos(2 * th - MathF.Log(r + .05f) * 3.5f) : 1;
        var col = Vector3.Lerp(V(1f, .82f, .62f), V(.62f, .72f, 1f), H13(key + V(8, 8, 8)));
        return col * (MathF.Exp(-r * r * 5) * .42f + MathF.Exp(-r * 1.8f) * .1f * arms) * (.3f + .7f * h.Z) * .45f * Ss(3, 2, r);
    }

    /* =================== everything far away, in one direction =================== */
    static readonly Vector3 NebHole = N(DirOf(.18f, .1f)), NebA = N(DirOf(2.35f, .18f)), NebB = N(DirOf(4.55f, -.22f)), NebC = N(DirOf(5.6f, .34f)),
        NebD = N(DirOf(1.3f, .05f)), NebE = N(DirOf(.85f, -.38f)), NebF = N(DirOf(3.9f, .42f));
    static readonly Vector3 GalBig = N(DirOf(3.3f, -.06f)), GalSmall = N(DirOf(5.05f, .22f));
    static Vector3 Sky(Vector3 d, float pa, Vector3 rt, Vector3 up, bool liveStars) {
        MilkyWay(d, out var col, out _);
        col += Nebula(d, NebHole, .5f, V(.3f, .15f, .75f), V(.1f, .45f, .8f), 41) * .32f;
        // big, bright-coloured nebulae all round (magenta, teal, violet, gold), with dark dust through them
        col += Nebula(d, NebA, .58f, V(.95f, .16f, .32f), V(.12f, .62f, .72f), 3) * 1.3f;
        col += Nebula(d, NebB, .62f, V(.35f, .22f, .95f), V(.95f, .45f, .25f), 17) * 1.3f;
        col += Nebula(d, NebC, .45f, V(.2f, .75f, .55f), V(.9f, .2f, .55f), 29) * 1.2f;
        col += Nebula(d, NebD, .72f, V(.85f, .12f, .6f), V(.1f, .55f, .9f), 53) * 1.25f;
        col += Nebula(d, NebE, .42f, V(1f, .45f, .12f), V(.85f, .15f, .2f), 67) * 1.1f;
        col += Nebula(d, NebF, .5f, V(.15f, .8f, .75f), V(.45f, .25f, 1f), 79) * 1.2f;
        col += Spiral(d, GalBig, .33f, .34f, .5f, 5) * 1.3f;
        col += Spiral(d, GalSmall, .06f, .8f, 2.1f, 11) * .8f;
        col += FarGalaxies(d, pa);
        if (liveStars) for (int l = 0; l < Layers.Length; l++) col += StarLayer(d, l, pa, rt, up);   // (only round the hole, bent by it)
        return col;
    }

    /* =================== planets =================== */
    sealed record Body(Vector3 P, float R, Vector3 Ax, Vector3 L, int Kind, Vector3 A, Vector3 B, float RingIn, float RingOut);
    // kinds: 0 banded gas giant, 1 ice giant, 2 rock, 3 Earth-like (seas, land, clouds, city lights), 4 lava, 5 desert
    /// the planets you fly past, each a picture of its own: (kind, colours, rings, how it's lit, its size in the world)
    public static readonly (string Name, int Kind, Vector3 A, Vector3 B, float RingIn, float RingOut, Vector3 Light, float Radius)[] Worlds = {
        ("ringed giant", 0, V(.72f, .55f, .38f), V(.96f, .88f, .72f), 1.3f, 2.45f, V(-.8f, .3f, -.2f), 13),
        ("blue world", 3, V(.02f, .09f, .25f), V(.3f, .45f, .2f), 0, 0, V(-.8f, .25f, .25f), 7),
        ("ice giant", 1, V(.18f, .5f, .8f), V(.5f, .82f, .95f), 0, 0, V(.85f, .2f, .3f), 10),
        ("lava world", 4, V(.07f, .055f, .05f), V(.16f, .1f, .08f), 0, 0, V(-.6f, -.2f, .55f), 6),
        ("desert world", 5, V(.55f, .24f, .12f), V(.85f, .55f, .32f), 0, 0, V(.7f, .35f, .2f), 6.5f),
        ("violet giant", 0, V(.32f, .16f, .55f), V(.45f, .85f, .85f), 1.35f, 2.3f, V(.8f, .1f, -.15f), 12),
        ("moon", 2, V(.42f, .4f, .39f), V(.78f, .75f, .7f), 0, 0, V(-.75f, .3f, .35f), 2),
    };
    static SpaceBake() {
        Holes = new[] {
            // TON 618: huge, its golden disk seen nearly edge on (bent over and under the shadow)
            MakeHole(DirOf(0, .06f), 46, V(.2f, 1, -.13f), 17, 0),
            // a blue-white one, tipped towards you: its whole disk shows, wrapped round the shadow
            MakeHole(DirOf(4.4f, .24f), 64, -DirOf(4.4f, .24f) * .64f + V(.12f, .77f, 0), 14, 1),
            // two circling each other, red-hot
            MakeHole(DirOf(2f, -.12f), 95, V(.4f, 1, .1f), 9, 2),
            MakeHole(DirOf(2.085f, -.07f), 110, V(-.3f, 1, -.25f), 8, 2),
        };
        var twin = N(DirOf(2f, -.12f) + DirOf(2.085f, -.07f));
        Patches = new[] {
            Around("hole", N(Holes[0].C), MathF.Tan(.62f), 2048, true),
            Around("blue hole", N(Holes[1].C), MathF.Tan(.46f), 1536, true),
            Around("twin holes", twin, MathF.Tan(.3f), 1536, true),
            Around("galaxy", GalBig, MathF.Tan(.42f), 1024, false),
        };
    }
    static PatchDef Around(string name, Vector3 c, float ext, int size, bool live) => new(name, c, TangentOf(c), Vector3.Cross(c, TangentOf(c)), ext, size, live);

    static Vector3 Atmos(Body p) => p.Kind switch { 3 => V(.35f, .6f, 1f), 4 => V(1f, .35f, .1f), 5 => V(1f, .65f, .45f), _ => Vector3.Lerp(p.B, V(.55f, .75f, 1f), .4f) };
    /// craters: how much a spot is darkened (in a bowl) or lit (on a rim)
    static float Craters(Vector3 n, float scale, float seed) {
        var p = n * scale; var c = new Vector3(MathF.Floor(p.X), MathF.Floor(p.Y), MathF.Floor(p.Z));
        float s = 0;
        for (int z = -1; z <= 1; z++) for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
            var cell = c + V(x, y, z); var h = H33(cell + V(seed, seed, seed));
            if (h.X > .45f) continue;
            float r = .15f + .3f * h.Y * h.Y;
            float dd = (p - (cell + h)).Length() / r;
            if (dd < 1) s -= .5f * (1 - dd * dd);
            else if (dd < 1.25f) s += .35f * (1 - MathF.Abs(dd - 1.1f) / .15f);
        }
        return s;
    }
    static float Clouds(Vector3 n, float lat, float lon) =>
        Fbm3(V(MathF.Cos(lon) * 2.5f, lat * 5, MathF.Sin(lon) * 2.5f) + V(Fbm3(n * 3) * 1.5f, 0, 0), 6) + .15f * Fbm3(n * 14, 4);

    /// a planet along this ray. part: 0 all, 1 the planet only (no rings; their shadow on it is), 2 the rings behind
    /// the planet's middle, 3 the rings in front of it
    static Vector4 Planet(Vector3 rd, Body p, float spin, int part = 0) {
        var P = p.P; float R = p.R; var ax = p.Ax; var L = p.L;
        float bq = Vector3.Dot(rd, P), cq = Vector3.Dot(P, P) - R * R, hq = bq * bq - cq;
        float tS = hq > 0 ? bq - MathF.Sqrt(hq) : -1;
        Vector3 rgb = Vector3.Zero; float a = 0;
        bool body = part == 0 || part == 1, rings = part != 1;
        float closest = (P - rd * bq).Length() / R;
        if (body && p.Kind != 2 && closest > 1 && closest < 1.3f) {  // the atmosphere's thin lit edge
            var nE = N(rd * bq - P);
            float ln = Vector3.Dot(nE, L);
            rgb += Atmos(p) * MathF.Exp(-(closest - 1) * (p.Kind == 3 ? 30 : 45)) * Ss(-.25f, .5f, ln) * (p.Kind == 3 ? .7f : .45f);
            if (p.Kind == 3) rgb += V(1f, .45f, .18f) * MathF.Exp(-(closest - 1) * 40) * MathF.Exp(-ln * ln * 30) * .35f;   // sunset at the edge of night
        }
        if (body && tS > 0) {
            var X = rd * tS; var n = (X - P) / R;
            float lat = Vector3.Dot(n, ax);
            var e1 = N(Vector3.Cross(ax, V(.31f, .2f, .93f))); var e2 = Vector3.Cross(ax, e1);
            float lon = At2(Vector3.Dot(n, e2), Vector3.Dot(n, e1)) + spin;
            float nl = Vector3.Dot(n, L);
            Vector3 surf; float cloud = 0, sea = 0;
            if (p.Kind == 0) {          // gas giant: bands, fine streaks, storms and small oval vortices
                var q = V(MathF.Cos(lon) * 2, lat * 12, MathF.Sin(lon) * 2);
                float warp = Fbm3(q * 1.7f, 6);
                float turb = Fbm3(q * V(1, .35f, 1) + V(0, warp * 2, 0), 6);
                float fine = Fbm3(q * V(4, 1.3f, 4) + V(0, turb * 3, 0), 5);
                float bands = .5f + .5f * MathF.Sin(lat * 26 + turb * 4 + fine * 1.4f);
                float thin = .5f + .5f * MathF.Sin(lat * 63 + turb * 7);
                surf = Vector3.Lerp(p.A, p.B, bands) * (.7f + .45f * turb) * (.86f + .28f * thin * fine);
                for (int k = 0; k < 7; k++) {
                    var h = H33(V(k, 3, 7));
                    float vl = (h.X * 2 - 1) * .7f, vo = h.Y * 6.283f;
                    float dlon = MathF.Sin((lon - vo) * .5f) * 2;
                    float ov = MathF.Exp(-MathF.Pow((lat - vl) * 30, 2) - MathF.Pow(dlon * 11, 2));
                    surf = Vector3.Lerp(surf, h.Z > .5f ? V(.97f, .95f, .92f) : p.A * .7f, ov * .75f);
                }
                float sx = (lat + .32f) * 9, sy = MathF.Sin((lon - 1.2f) * .5f) * 7;   // a great storm
                surf = Vector3.Lerp(surf, p.A.X > .6f ? V(.85f, .42f, .25f) : V(.95f, .9f, 1f), MathF.Exp(-sx * sx - sy * sy) * .8f);
                surf *= .72f + .28f * (1 - MathF.Pow(MathF.Abs(lat), 6));               // darker poles
            } else if (p.Kind == 3) {   // Earth-like: deep blue seas, green and brown land, ice at the poles, clouds
                float h = Fbm3(n * 2.3f + V(5, 1, 2), 7) + .25f * Fbm3(n * 9, 5);
                float land = Ss(.5f, .515f, h);
                float dry = Ss(.3f, .7f, Fbm3(n * 4 + V(9, 9, 9))) * (1 - MathF.Abs(lat));
                float hills = Fbm3(n * 18, 5);
                var ground = Vector3.Lerp(V(.12f, .24f, .09f), V(.55f, .42f, .25f), dry) * (.8f + .4f * hills);
                var water = Vector3.Lerp(p.A, V(.03f, .25f, .42f), Ss(.42f, .5f, h));         // shallower near the coasts
                surf = Vector3.Lerp(water, ground, land);
                surf = Vector3.Lerp(surf, V(.92f, .95f, 1f), Ss(.78f, .86f, MathF.Abs(lat) + .08f * Fbm3(n * 6)));
                sea = 1 - land;
                cloud = Ss(.5f, .74f, Clouds(n, lat, lon));
                // the clouds' shadows on the ground, a little away from the sun
                var ns = N(n - L * .02f);
                float cs = Ss(.5f, .74f, Clouds(ns, Vector3.Dot(ns, ax), lon));
                surf *= 1 - .5f * cs * (1 - cloud);
                surf = Vector3.Lerp(surf, V(.96f, .97f, 1f), cloud * .92f);
            } else if (p.Kind == 4) {   // lava: dark crust split by glowing cracks
                float t = Fbm3(n * 3, 6);
                surf = Vector3.Lerp(p.A, p.B, t) * (1 + .3f * Craters(n, 5, 2));
            } else if (p.Kind == 5) {   // desert: rust and sand, dark plains, canyons, craters
                float t = Fbm3(n * 2.5f, 6), dk = Ss(.5f, .62f, Fbm3(n * 4.5f + V(2, 7, 1)));
                float canyon = Ss(.03f, 0, MathF.Abs(Fbm3(n * 6 + V(4, 4, 4), 6) - .5f)) * .5f;
                surf = Vector3.Lerp(p.A, p.B, t) * (1 - .4f * dk) * (1 - canyon) * (1 + .35f * Craters(n, 7, 5));
                surf = Vector3.Lerp(surf, V(.95f, .9f, .88f), Ss(.92f, .96f, MathF.Abs(lat)));
            } else if (p.Kind == 1) {   // ice giant: smooth, faint bands, a dark storm
                float t = Fbm3(V(MathF.Cos(lon), lat * 7, MathF.Sin(lon)) * 1.5f, 6);
                float fine = Fbm3(V(MathF.Cos(lon) * 3, lat * 20, MathF.Sin(lon) * 3), 4);
                surf = Vector3.Lerp(p.A, p.B, .5f + .5f * MathF.Sin(lat * 14 + t * 2 + fine)) * (.9f + .2f * t);
                float sx = (lat - .25f) * 10, sy = MathF.Sin((lon - 2.4f) * .5f) * 9;
                surf *= 1 - .45f * MathF.Exp(-sx * sx - sy * sy);
            } else {                    // rock: grey, cratered
                float t = Fbm3(n * 5, 6);
                surf = Vector3.Lerp(p.A, p.B, t) * (1 + .5f * Craters(n, 6, 1) + .3f * Craters(n, 14, 9));
            }
            float diff = MathF.Max(nl, 0), term = Ss(-.06f, .35f, nl);
            float fres = MathF.Pow(1 - MathF.Max(Vector3.Dot(n, -rd), 0), 3);
            var col = surf * (diff * 2.1f * term + .004f);
            if (sea > 0) {              // the sun's glint off the sea
                var hv = N(L - rd);
                col += V(1f, .9f, .75f) * MathF.Pow(MathF.Max(Vector3.Dot(n, hv), 0), 140) * sea * (1 - cloud) * 2.2f * term;
            }
            if (p.Kind != 2) col += Atmos(p) * fres * Ss(-.2f, .4f, nl) * (p.Kind == 3 ? 1.1f : .7f);
            float night = 1 - Ss(-.15f, .05f, nl);
            if (p.Kind == 3) {          // cities: in clusters, mostly near the coasts, not in the ice
                float h = Fbm3(n * 2.3f + V(5, 1, 2), 7) + .25f * Fbm3(n * 9, 5);
                float towns = Ss(.52f, .55f, h) * (1 - Ss(.62f, .72f, h)) * Ss(.5f, .65f, Fbm3(n * 7 + V(3, 8, 1)));
                float lights = towns * Ss(.6f, .8f, Fbm3(n * 40, 4)) * (1 - Ss(.55f, .7f, MathF.Abs(lat))) * (1 - cloud * .8f);
                col += V(1f, .72f, .38f) * lights * night * .7f;
            }
            if (p.Kind == 4) {          // the cracks glow, brightest on the night side
                float r = 1 - MathF.Abs(Fbm3(n * 4 + V(1, 2, 3), 6) * 2 - 1);
                float glow = Ss(.93f, .99f, r) + .15f * Ss(.82f, .93f, r);
                col += V(1f, .3f, .04f) * glow * (.25f + 1.1f * night);
            }
            if (p.RingOut > 0) {        // the rings' shadow across it
                float tr = Vector3.Dot(P - X, ax) / Vector3.Dot(L, ax);
                float rr = (X + L * tr - P).Length() / R;
                if (tr > 0 && rr > p.RingIn && rr < p.RingOut) col *= 1 - .75f * RingDensity((rr - p.RingIn) / (p.RingOut - p.RingIn), rr);
            }
            rgb = col; a = 1;
        }
        if (rings && p.RingOut > 0) {   // rings: countless bits of ice and rock, in bands with gaps
            float tR = Vector3.Dot(P, ax) / Vector3.Dot(rd, ax);
            if (tR > 0) {
                var X = rd * tR; var o = X - P; float rr = o.Length() / R;
                bool behind = Vector3.Dot(o, rd) > 0;   // further than the planet's middle
                if (rr > p.RingIn && rr < p.RingOut && (part == 0 || (part == 2) == behind)) {
                    float u = (rr - p.RingIn) / (p.RingOut - p.RingIn);
                    float dens = RingDensity(u, rr);
                    // grain: each speck of the ring a little brighter or darker
                    var e1 = N(Vector3.Cross(ax, V(0, 0, 1))); var e2 = Vector3.Cross(ax, e1);
                    float gx = Vector3.Dot(o, e1) / R * 420, gy = Vector3.Dot(o, e2) / R * 420;
                    float speck = H12(MathF.Floor(gx), MathF.Floor(gy));
                    dens *= .82f + .25f * speck;
                    var rc = Vector3.Lerp(V(.86f, .78f, .64f), V(1f, .96f, .88f), Noise2(rr * 13, 2)) * (.88f + .24f * Noise2(rr * 170, 4));
                    if (speck > .985f) rc *= 2.6f;   // now and then a speck of ice catching the sun
                    float bs = Vector3.Dot(o, L); var cl = o - L * bs;
                    float shadow = bs < 0 && cl.Length() < R ? .04f : 1;
                    float lit = .25f + .75f * MathF.Abs(Vector3.Dot(ax, L));
                    float ra = Math.Clamp(dens * .92f, 0, .94f);
                    var col = rc * lit * shadow * 2.4f;
                    if (part != 0) { rgb = col * ra; a = ra; return new Vector4(rgb / MathF.Max(a, 1e-4f), a); }
                    if (tS < 0 || tR < tS) { rgb = Vector3.Lerp(rgb, col, ra); a = MathF.Max(a, ra); }
                    else if (a < 1) { rgb = Vector3.Lerp(col, rgb, a); a = MathF.Max(a, ra); }
                }
            }
        }
        return new Vector4(rgb, a);
    }
    /// how thick the rings are at u (0 inner edge, 1 outer edge), with the main gap and a thin one near the outside
    public static float RingDensity(float u, float rr) {
        float d = (.5f + .35f * Noise2(rr * 55, .5f) + .15f * Noise2(rr * 190, 1.5f)) * Ss(0, .05f, u) * Ss(1, .94f, u);
        d *= .45f + .55f * Ss(0, .25f, u);                                   // the faint inner ring
        d *= 1 - .92f * Ss(.6f, .62f, u) * Ss(.69f, .67f, u);                // the main gap
        d *= 1 - .8f * Ss(.885f, .895f, u) * Ss(.915f, .905f, u);            // a thin one
        return d;
    }
    /// the rings' plane for a world's picture (seen the way the picture sees it): its axis and two directions in it
    public static (Vector3 Ax, Vector3 E1, Vector3 E2, Vector3 Light) RingFrame(int world) {
        var ax = Worlds[world].RingOut > 0 ? N(V(.22f, 1, -.32f)) : N(V(.18f, 1, -.1f));   // rings tipped towards you a little
        var e1 = N(Vector3.Cross(ax, V(0, 0, 1)));
        return (ax, e1, Vector3.Cross(ax, e1), N(Worlds[world].Light));
    }

    /* =================== black holes =================== */
    sealed record Hole(Vector3 C, Vector3 N, Vector3 B1, Vector3 B2, float RIn, float ROut, int Palette, float Dist);
    static readonly Hole[] Holes;
    static Hole MakeHole(Vector3 dir, float dist, Vector3 n, float rOut, int palette) {
        var nn = N(n); var b1 = N(Vector3.Cross(nn, MathF.Abs(nn.Z) > .9f ? V(1, 0, 0) : V(0, 0, 1)));
        return new Hole(N(dir) * dist, nn, b1, Vector3.Cross(nn, b1), 2.6f, rOut, palette, dist);
    }
    const float Time = 20;
    // how far round from a hole its light is followed ray by ray (further out it's only bent a little: worked out)
    static float Cone(Hole h) => MathF.Max(.75f, 34.5f / h.Dist);
    static Vector3 HoleGlow(int palette) => palette switch { 1 => V(.4f, .65f, 1f), 2 => V(1f, .35f, .3f), _ => V(1f, .6f, .3f) };

    /// the accretion disk's light where a ray crosses it (rgb, cover)
    static Vector4 Disk(Vector3 hp, Vector3 v, Hole h) {
        float rr = hp.Length();
        if (rr < h.RIn || rr > h.ROut) return Vector4.Zero;
        float phi = At2(Vector3.Dot(hp, h.B2), Vector3.Dot(hp, h.B1));
        float ph = phi + Time * 2.2f * MathF.Pow(rr, -1.5f) + h.Palette * 1.7f;   // the inside goes round faster: streaks curl
        var nq = V(rr * 1.6f, MathF.Cos(ph) * 4, MathF.Sin(ph) * 4 + rr * .3f);
        float st = Fbm3(nq);
        st = .35f + 1.1f * st * st + .4f * Fbm3(nq * V(3, 1, 1) + V(7, 7, 7));
        float tn = MathF.Pow(3 / rr, .75f) * MathF.Pow(MathF.Max(1 - MathF.Sqrt(2.9f / rr), 0), .25f) * 1.9f;   // how hot
        var vel = N(Vector3.Cross(h.N, hp)) * Math.Clamp(MathF.Sqrt(.5f / MathF.Max(rr - 1, .5f)), 0, .62f);
        float beta = vel.Length();
        float g = MathF.Sqrt(1 - beta * beta) / (1 - Vector3.Dot(vel, -N(v)));     // Doppler: brighter and bluer coming at you
        g *= MathF.Sqrt(MathF.Max(1 - 1 / rr, .04f));                               // redder climbing out of the hole
        float x = tn * g;
        Vector3 c0, c1, c2, c3, c4;
        if (h.Palette == 1) { c0 = V(.04f, .05f, .3f); c1 = V(.12f, .3f, 1f); c2 = V(.4f, .72f, 1f); c3 = V(.8f, .93f, 1f); c4 = V(1f, 1f, 1f); }
        else if (h.Palette == 2) { c0 = V(.35f, .02f, .05f); c1 = V(.95f, .12f, .15f); c2 = V(1f, .42f, .3f); c3 = V(1f, .75f, .6f); c4 = V(1f, .95f, .9f); }
        else { c0 = V(.45f, .06f, .01f); c1 = V(1f, .32f, .04f); c2 = V(1f, .62f, .16f); c3 = V(1f, .86f, .55f); c4 = V(.88f, .93f, 1f); }
        Vector3 hot = x < .45f ? Vector3.Lerp(c0, c1, x / .45f) : x < .8f ? Vector3.Lerp(c1, c2, (x - .45f) / .35f)
                    : x < 1.15f ? Vector3.Lerp(c2, c3, (x - .8f) / .35f) : Vector3.Lerp(c3, c4, Math.Clamp((x - 1.15f) / .5f, 0, 1));
        float inten = tn * tn * g * g * g * st;
        float edge = Ss(h.RIn, h.RIn + .7f, rr) * Ss(h.ROut, h.ROut * .53f, rr);
        float a = Math.Clamp(edge * (.55f + .4f * st) * Ss(h.ROut, h.ROut * .35f, rr) + edge * .3f, 0, .97f);
        return new Vector4(hot * inten * edge * 2.4f, a);
    }

    /// a direction only bent a little by the holes it passes far from (worked out, not followed)
    static Vector3 Bend(Vector3 rd, Hole? except) {
        foreach (var h in Holes) {
            if (h == except) continue;
            var cd = N(h.C); float cosA = Vector3.Dot(rd, cd);
            float ang = MathF.Acos(Math.Clamp(cosA, -1, 1));
            if (ang < 1e-4f || ang > 2.5f) continue;
            float alpha = (1 + cosA) / MathF.Max(h.Dist * MathF.Sin(ang), 1);
            var perp = N(cd - rd * cosA);
            rd = N(rd * MathF.Cos(alpha) + perp * MathF.Sin(alpha));
        }
        return rd;
    }

    /// follows a ray past the holes near it (bent by all their gravity at once, so two holes close together bend each
    /// other's light), then looks at the sky where it ends up. fell: it went into one
    static Vector3 BlackHole(Vector3 rd, float pa, Vector3 rt, Vector3 up, bool liveStars, out bool fell, out Vector3 glow) {
        fell = false; glow = Vector3.Zero;
        Span<int> near = stackalloc int[Holes.Length]; int count = 0; float best = 1;
        for (int i = 0; i < Holes.Length; i++) {
            float ang = MathF.Acos(Math.Clamp(Vector3.Dot(rd, N(Holes[i].C)), -1, 1)) / Cone(Holes[i]);
            if (ang < 1) { near[count++] = i; best = MathF.Min(best, ang); }
        }
        if (count == 0) return Sky(Bend(rd, null), pa, rt, up, liveStars);
        var pos = Vector3.Zero; var v = rd;
        var col = Vector3.Zero; float trans = 1; float closest = 1e9f; int closestHole = near[0];
        for (int step = 0; step < 700; step++) {
            float rmin = 1e9f; var acc = Vector3.Zero; bool past = true;
            for (int k = 0; k < count; k++) {
                var h = Holes[near[k]]; var rel = pos - h.C; float r = rel.Length();
                if (r < 1) { fell = true; break; }
                float h2 = Vector3.Cross(rel, v).LengthSquared(); float r2 = r * r;
                acc += -1.5f * h2 * rel / (r2 * r2 * r);
                if (r < rmin) rmin = r;
                if (r < closest) { closest = r; closestHole = near[k]; }
                if (!(r > h.Dist * 1.05f && Vector3.Dot(rel, v) > 0)) past = false;
            }
            if (fell || past) break;
            float dt = Math.Clamp(.035f * rmin, .015f, 2.5f);
            var prev = pos;
            v += acc * dt; pos += v * dt;
            for (int k = 0; k < count; k++) {
                var h = Holes[near[k]];
                float s0 = Vector3.Dot(prev - h.C, h.N), s1 = Vector3.Dot(pos - h.C, h.N);
                if (s0 * s1 < 0) {
                    var dl = Disk(Vector3.Lerp(prev, pos, s0 / (s0 - s1)) - h.C, v, h);
                    if (dl.W > 0) { col += trans * new Vector3(dl.X, dl.Y, dl.Z) * dl.W; trans *= 1 - dl.W; }
                }
            }
            if (trans < .02f) break;
        }
        glow = HoleGlow(Holes[closestHole].Palette) * (MathF.Exp(-closest / 4) * .3f + MathF.Exp(-closest / 12) * .04f) * Ss(1, .8f, best);
        if (fell) return col;
        // the holes not followed bend it a little more
        var outDir = N(v);
        foreach (var h in Holes) if (near[..count].IndexOf(Array.IndexOf(Holes, h)) < 0) outDir = Bend1(outDir, h);
        return col + trans * Sky(outDir, pa, rt, up, liveStars);
    }
    static Vector3 Bend1(Vector3 rd, Hole h) {
        var cd = N(h.C); float cosA = Vector3.Dot(rd, cd);
        float ang = MathF.Acos(Math.Clamp(cosA, -1, 1));
        if (ang < 1e-4f || ang > 2.5f) return rd;
        float alpha = (1 + cosA) / MathF.Max(h.Dist * MathF.Sin(ang), 1);
        return N(rd * MathF.Cos(alpha) + N(cd - rd * cosA) * MathF.Sin(alpha));
    }

    /// everything along a ray: the holes and the sky past them
    static Vector3 Everything(Vector3 rd, float pa, Vector3 rt, Vector3 up, bool liveStars) {
        var col = BlackHole(rd, pa, rt, up, liveStars, out bool fell, out var glow);
        if (!fell) col += glow * .3f;     // a little light scattered round each disk, never inside the shadow
        return col;
    }

    /// light to screen: a soft curve on brightness (keeps colours; only the very brightest go towards white), black stays black
    static Vector3 ToneMap(Vector3 c) {
        c = Vector3.Max(c * 1.2f, Vector3.Zero);
        float lum = c.X * .2126f + c.Y * .7152f + c.Z * .0722f;
        if (lum < 1e-6f) return Vector3.Zero;
        float lt = lum / (1 + lum * .6f);
        c *= lt / lum;
        c = Vector3.Lerp(c, new Vector3(lt), Ss(.9f, 1.6f, lt) * .6f);
        return new Vector3(MathF.Pow(c.X, .9f), MathF.Pow(c.Y, .9f), MathF.Pow(c.Z, .9f));
    }
    static uint Pack(Vector3 c, float a) {
        c = ToneMap(c);
        byte A = (byte)Math.Clamp(a * 255 + .5f, 0, 255);
        uint R = (uint)Math.Clamp(c.X * a * 255 + .5f, 0, A), G = (uint)Math.Clamp(c.Y * a * 255 + .5f, 0, A), B = (uint)Math.Clamp(c.Z * a * 255 + .5f, 0, A);
        return R | G << 8 | B << 16 | (uint)A << 24;   // Rgba8888, premultiplied
    }

    /* =================== baking =================== */
    /// all the cores but one: the window stays smooth while it paints (only the first time)
    static ParallelOptions Busy(CancellationToken ct) => new() { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
    /// a face of the cube: everything except the live stars. Rgba8888, premultiplied, opaque
    public static SKBitmap Face(int face, int size, CancellationToken ct) {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        float pa = PI / 2 / size;
        var px = bmp.GetPixels();
        Parallel.For(0, size, Busy(ct), j => {
            unsafe {
                uint* row = (uint*)px + (long)j * size;
                for (int i = 0; i < size; i++) {
                    var d = FaceDir((i + .5f) / size * 2 - 1, (j + .5f) / size * 2 - 1, face);
                    var t1 = TangentOf(d);
                    row[i] = Pack(Everything(d, pa, t1, Vector3.Cross(d, t1), false), 1);
                }
            }
        });
        return bmp;
    }

    /// a close-up: a square on the plane facing Centre. Pixel (i, j) looks along normalize(Centre + T1*x + T2*y),
    /// x = ((i + .5) / Size * 2 - 1) * Extent (and y the same with j). Its edge fades out (the outer 12%) so it sits
    /// into the faces without a seam
    public sealed record PatchDef(string Name, Vector3 Centre, Vector3 T1, Vector3 T2, float Extent, int Size, bool LiveStars);
    public static readonly PatchDef[] Patches;
    public static SKBitmap Patch(PatchDef p, CancellationToken ct) {
        int size = p.Size;
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        float pa = 2 * p.Extent / size;
        var px = bmp.GetPixels();
        Parallel.For(0, size, Busy(ct), j => {
            unsafe {
                uint* row = (uint*)px + (long)j * size;
                float y = ((j + .5f) / size * 2 - 1);
                for (int i = 0; i < size; i++) {
                    float x = ((i + .5f) / size * 2 - 1);
                    float edge = MathF.Max(MathF.Abs(x), MathF.Abs(y));
                    float a = Ss(1, .88f, edge);
                    if (a <= 0) { row[i] = 0; continue; }
                    var d = N(p.Centre + p.T1 * (x * p.Extent) + p.T2 * (y * p.Extent));
                    row[i] = Pack(Everything(d, pa, p.T1, -p.T2, p.LiveStars), a);
                }
            }
        });
        return bmp;
    }

    /// a world's picture, seen straight on. part: 1 the planet (and its edge glow, see-through), 2 its rings behind it,
    /// 3 its rings in front. Extent: how far the picture reaches, in planet radii
    public static float SpriteExtent(int world, int part = 1) => part == 1 ? 1.32f : Worlds[world].RingOut * 1.03f;
    public const float SpriteDist = 100;   // how far away the picture's camera is, in planet radii
    public static SKBitmap PlanetSprite(int world, int size, int part, CancellationToken ct) {
        var w = Worlds[world];
        var (ax, _, _, light) = RingFrame(world);
        var body = new Body(V(0, 0, SpriteDist), 1, ax, light, w.Kind, w.A, w.B, w.RingIn, w.RingOut);
        float ext = SpriteExtent(world, part) / SpriteDist;
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var px = bmp.GetPixels();
        Parallel.For(0, size, Busy(ct), j => {
            unsafe {
                uint* row = (uint*)px + (long)j * size;
                float y = -((j + .5f) / size * 2 - 1) * ext;
                for (int i = 0; i < size; i++) {
                    float x = ((i + .5f) / size * 2 - 1) * ext;
                    var p = Planet(N(V(x, y, 1)), body, world * 1.7f, part);
                    var c = ToneMap(new Vector3(p.X, p.Y, p.Z));
                    uint R, G, B; byte A;
                    if (part == 1) {
                        // over black already: the colour is the light it adds; cover is the planet, or the glow's brightness
                        float a = MathF.Max(p.W, MathF.Max(c.X, MathF.Max(c.Y, c.Z)));
                        A = (byte)Math.Clamp(a * 255 + .5f, 0, 255);
                        R = (uint)Math.Clamp(c.X * 255 + .5f, 0, A); G = (uint)Math.Clamp(c.Y * 255 + .5f, 0, A); B = (uint)Math.Clamp(c.Z * 255 + .5f, 0, A);
                    } else {
                        // the rings: see-through by how thick they are
                        A = (byte)Math.Clamp(p.W * 255 + .5f, 0, 255);
                        R = (uint)Math.Clamp(c.X * p.W * 255 + .5f, 0, A); G = (uint)Math.Clamp(c.Y * p.W * 255 + .5f, 0, A); B = (uint)Math.Clamp(c.Z * p.W * 255 + .5f, 0, A);
                    }
                    row[i] = R | G << 8 | B << 16 | (uint)A << 24;
                }
            }
        });
        return bmp;
    }

    /// a live star: drawn sharp each frame. Peak: how bright its middle is (0-1, on screen); Sigma: its size (screen
    /// pixels); Glow/GlowPeak: a soft halo (0: none); Spike: the length of its four spikes (0: none)
    public readonly record struct Star(Vector3 Dir, float Peak, float Sigma, float Glow, float GlowPeak, float Spike, SKColor Colour);
    /// every star of the live layers, except ones inside the holes' close-ups (painted there, bent by their gravity)
    public static Star[] Stars() {
        var list = new List<Star>();
        var holes = Patches.Where(p => p.LiveStars).ToArray();
        for (int l = 0; l < LiveLayers; l++) {
            var L = Layers[l];
            for (int f = 0; f < 6; f++)
                for (int cy = 0; cy < L.cells; cy++)
                    for (int cx = 0; cx < L.cells; cx++) {
                        if (!StarOf(l, f, cx, cy, out var d, out float m, out var sc, out bool spikes)) continue;
                        if (holes.Any(h => MathF.Acos(Math.Clamp(Vector3.Dot(d, h.Centre), -1, 1)) < MathF.Atan(h.Extent) * .88f)) continue;
                        var peak = ToneMap(sc * m * L.bright);
                        float pk = MathF.Max(peak.X, MathF.Max(peak.Y, peak.Z));
                        if (pk < .02f) continue;
                        var colour = new SKColor((byte)(peak.X / pk * 255), (byte)(peak.Y / pk * 255), (byte)(peak.Z / pk * 255));
                        float sigma = MathF.Sqrt((.5f + m * .35f) / 2);
                        float glow = L.big ? 1.5f + m * .9f : 0, glowPeak = L.big ? ToneMap(V(.12f, .12f, .12f) * m * L.bright).X : 0;
                        float spike = L.big && spikes ? 2.5f + m * 2.5f : 0;   // short: long ones look like crosshairs
                        list.Add(new Star(d, pk, sigma, glow, glowPeak, spike, colour));
                    }
        }
        return list.ToArray();
    }
}
