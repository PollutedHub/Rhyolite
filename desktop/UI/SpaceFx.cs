using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;
namespace Rhyolite.UI;

/// Space. On the graphics card: SpaceSky, a slow turn round the whole sky (TON 618, far planets, galaxies, nebulae), with
/// shooting stars over it. Without one (software drawing), the older picture below:
/// flying through deep space. A 3D starfield streams past (stars of every colour, the near ones streaking, the
/// brightest with telescope spikes), over the Milky Way. Nebulae and galaxies drift closer and slide by, a planet
/// (gas giants with storms or rings, an Earth with clouds and city lights, lava worlds, ice giants, deserts, some with a
/// moon) comes out of the distance and passes, and now and then a shooting star. The camera sways and rolls gently and
/// leans a little towards the mouse. Pictures come from SpaceArt; this places and moves them, drawn straight with Skia
/// (glows added as light, so they brighten what's behind like real light does).
sealed class SpaceView : Control {
    readonly Window win;
    readonly DispatcherTimer timer;
    readonly Random rnd = new();
    double t; DateTime last = DateTime.UtcNow;
    float mouseX, mouseY, camX, camY;

    struct Star { public float X, Y, Z, Mag, Tw; public byte C; }
    Star[] stars = Array.Empty<Star>();
    sealed class Obj { public int Img; public float X, Y, Z, Rot, Spin, Speed, K; public int Moon = -1; public float MoonAng, MoonDist; public float BoomAt; public double Boom = -1; public Shard[]? Shards; public Spark[]? Sparks; public Dust[]? Dust; }
    /// a piece of a planet blowing apart: its outline in the picture's pixels (around the middle), where it flies and how it tumbles
    internal sealed record Shard(SKPath Path, float Cx, float Cy, float Vx, float Vy, float Vz, float Spin, float Size, bool Burn);
    /// a grain of the rock and dust cloud: a direction (3D), how fast, how big, how lit by the sun
    internal struct Dust { public float Dx, Dy, Speed, Size, Lit; }
    internal struct Spark { public float Vx, Vy, Life, Size; public byte C; }
    readonly List<Obj> nebs = new(), gals = new();
    Obj? planet; double nextPlanet = 4;
    readonly List<int> planetOrder = new(); int planetNext;
    internal struct Comet { public float X, Y, Dx, Dy, Len, Life, Age; }
    readonly List<Comet> comets = new(); double nextComet = 5;
    bool seeded;

    public SpaceView(Window w) {
        win = w; IsHitTestVisible = false; ClipToBounds = true;
        // (the older pictures are only painted if the sky can't be drawn on the graphics card)
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        AttachedToVisualTree += (_, _) => { timer.Start(); win.PointerMoved += Moved; };
        DetachedFromVisualTree += (_, _) => { timer.Stop(); win.PointerMoved -= Moved; };
    }
    void Moved(object? s, Avalonia.Input.PointerEventArgs e) {
        var p = e.GetPosition(win); double w = Math.Max(1, win.Bounds.Width), h = Math.Max(1, win.Bounds.Height);
        mouseX = (float)(p.X / w * 2 - 1); mouseY = (float)(p.Y / h * 2 - 1);
    }

    float F => (float)(Math.Max(Bounds.Width, Bounds.Height) * .5);
    Star NewStar(bool anywhere) {
        double m = rnd.NextDouble();
        return new Star {
            X = (float)(rnd.NextDouble() * 2.8 - 1.4), Y = (float)(rnd.NextDouble() * 2.8 - 1.4),
            Z = anywhere ? (float)(.04 + rnd.NextDouble() * .96) : 1f,
            Mag = (float)(Math.Pow(m, 7) * 1.4 + .12 + m * .25), Tw = (float)(rnd.NextDouble() * 6.28),
            C = (byte)Pick(new[] { 1, 2, 3, 4, 3, 2, 2, 5, 0, 3, 2, 4 }),
        };
    }
    int Pick(int[] from) => from[rnd.Next(from.Length)];

    /// a nebula or galaxy far ahead, somewhere around the middle of the view (it slides outwards as it gets closer)
    Obj NewFar(bool nebula, float z, IEnumerable<int> avoid) {
        var art = SpaceArt.Ready;
        int count = art == null ? 1 : nebula ? art.Nebulae.Count : art.Galaxies.Count;
        var taken = avoid.ToHashSet(); int img; int guard = 0;
        do img = rnd.Next(count); while (taken.Contains(img) && ++guard < 20);
        float w = (float)Bounds.Width, h = (float)Bounds.Height;
        float ox = (float)(rnd.NextDouble() - .5) * (nebula ? .7f : 1.1f), oy = (float)(rnd.NextDouble() - .5) * (nebula ? .5f : .8f);
        return new Obj {
            Img = img, Z = z, X = ox * w * z / F, Y = oy * h * z / F,
            Rot = (float)(rnd.NextDouble() * Math.PI * 2), Spin = (float)(rnd.NextDouble() - .5) * (nebula ? .004f : .01f),
            Speed = nebula ? .2f : .55f, K = nebula ? 10f : 2.1f,
        };
    }
    void NewPlanet() {
        var art = SpaceArt.Ready; if (art == null || art.Planets.Count == 0) return;
        if (planetNext >= planetOrder.Count) { planetOrder.Clear(); planetOrder.AddRange(Enumerable.Range(0, art.Planets.Count).OrderBy(_ => rnd.Next())); planetNext = 0; }
        int img = planetOrder[planetNext++];
        float w = (float)Bounds.Width, h = (float)Bounds.Height, z = 16;
        float side = rnd.Next(2) == 0 ? -1 : 1;
        float ox = side * (float)(.035 + rnd.NextDouble() * .035), oy = (float)(rnd.NextDouble() - .5) * .07f;
        planet = new Obj {
            Img = img, Z = z, X = ox * w * z / F, Y = oy * h * z / F, Rot = (float)(rnd.NextDouble() - .5) * .5f, Speed = .6f, K = 0,
            Moon = rnd.NextDouble() < .55 ? rnd.Next(art.Moons.Count) : -1, MoonAng = (float)(rnd.NextDouble() * Math.PI * 2), MoonDist = (float)(1.7 + rnd.NextDouble() * .9),
            // about one in three blows up on the way past
            BoomAt = rnd.NextDouble() < .35 ? (float)(3.2 + rnd.NextDouble() * 3) : 0,
        };
    }

    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        using var _perf = Rhyolite.Core.Perf.Of("ui: space effect");
        timer.Interval = Fx.Frame(win, 16);
        if (win.WindowState == WindowState.Minimized || !win.IsVisible) return;
        var now = DateTime.UtcNow; float dt = (float)Math.Min(.06, (now - last).TotalSeconds); last = now; t += dt;
        double W = Bounds.Width, H = Bounds.Height; if (W < 10 || H < 10) return;
        // the sky's camera: turning slowly round (all the way in about 9 minutes), bobbing a little, leaning towards the mouse
        skyYaw += dt * .0115f;
        if (skyYaw > MathF.PI * 2) { skyYaw -= MathF.PI * 2; lookYaw -= MathF.PI * 2; } // (all the way round: same view, numbers kept small)
        float wantYaw = skyYaw + mouseX * .07f, wantPitch = .035f * (float)Math.Sin(t * .021) - mouseY * .045f;
        lookYaw += (wantYaw - lookYaw) * Math.Min(1, dt * 1.4f); lookPitch += (wantPitch - lookPitch) * Math.Min(1, dt * 1.4f);
        if (SpaceSky.Failed) SpaceArt.Start();
        if (SpaceSky.Works) { Comets(W, H, dt); InvalidateVisual(); return; } // (the stars and planets below are the older picture's)
        // stars: more on a bigger window
        int want = (int)Math.Clamp(W * H / 420, 1000, 2800);
        if (stars.Length != want) { var old = stars; stars = new Star[want]; for (int i = 0; i < want; i++) stars[i] = i < old.Length ? old[i] : NewStar(true); }
        const float vs = .09f;
        for (int i = 0; i < stars.Length; i++) {
            ref var s = ref stars[i];
            s.Z -= vs * dt; s.Tw += dt * (1.5f + s.Mag);
            if (s.Z < .025f) s = NewStar(false);
        }
        // the camera: a slow sway, leaning a little towards the mouse
        float tx = .05f * (float)Math.Sin(t * .045) + mouseX * .035f, ty = .035f * (float)Math.Sin(t * .033 + 1.3) + mouseY * .025f;
        camX += (tx - camX) * Math.Min(1, dt * 1.6f); camY += (ty - camY) * Math.Min(1, dt * 1.6f);
        var art = SpaceArt.Ready;
        if (art != null) {
            if (!seeded) { seeded = true; nebs.Add(NewFar(true, 14, nebs.Select(o => o.Img))); nebs.Add(NewFar(true, 7.5f, nebs.Select(o => o.Img))); for (int i = 0; i < 3; i++) gals.Add(NewFar(false, 9 + i * 8, gals.Select(o => o.Img))); }
            foreach (var o in nebs) { o.Z -= o.Speed * dt; o.Rot += o.Spin * dt; }
            foreach (var o in gals) { o.Z -= o.Speed * dt; o.Rot += o.Spin * dt; }
            for (int i = 0; i < nebs.Count; i++) if (nebs[i].Z < 2.4f) nebs[i] = NewFar(true, 20, nebs.Select(o => o.Img));
            for (int i = 0; i < gals.Count; i++) if (gals[i].Z < 3 || Off(gals[i], 1.6f)) gals[i] = NewFar(false, 30, gals.Select(o => o.Img));
            if (planet != null) {
                var p = planet;
                p.Z -= p.Speed * (p.Boom >= 0 ? .25f : 1) * dt; p.MoonAng += dt * .05f;
                if (p.Boom < 0 && p.BoomAt > 0 && p.Z <= p.BoomAt) { p.Boom = t; MakeShards(p, art); }
                bool over = p.Boom >= 0 ? t - p.Boom > 14 : p.Z < .9f || Off(p, 2.2f);
                if (over) { planet = null; nextPlanet = t + 4 + rnd.NextDouble() * 7; }
            }
            else if (t >= nextPlanet) {
                NewPlanet();
                // (test mode: a chosen planet, distance and blast, to look at)
                if (planet != null && Rhyolite.Program.Testing && Environment.GetEnvironmentVariable("RHYOLITE_SPACE") is { Length: > 0 } dbg) {
                    var v = dbg.Split(','); planet.Img = int.Parse(v[0]) % art.Planets.Count; planet.Z = float.Parse(v[1], System.Globalization.CultureInfo.InvariantCulture);
                    planet.BoomAt = v.Length > 2 ? float.Parse(v[2], System.Globalization.CultureInfo.InvariantCulture) : 0; planet.X = planet.Y = 0; if (v.Length > 3) planet.Speed = 0;
                }
            }
        }
        Comets(W, H, dt);
        InvalidateVisual();
    }
    // the sky's camera (radians); it starts just short of TON 618, so it turns into view
    float skyYaw = -.32f, lookYaw = -.32f, lookPitch;
    void Comets(double W, double H, float dt) {
        // shooting stars
        if (t >= nextComet) {
            nextComet = t + 6 + rnd.NextDouble() * 12;
            double ang = Math.PI * (.15 + rnd.NextDouble() * .25) * (rnd.Next(2) == 0 ? 1 : -1) + (rnd.Next(2) == 0 ? 0 : Math.PI);
            float sp = (float)(W * (.55 + rnd.NextDouble() * .5));
            comets.Add(new Comet { X = (float)(rnd.NextDouble() * W), Y = (float)(rnd.NextDouble() * H * .6), Dx = (float)Math.Cos(ang) * sp, Dy = (float)Math.Abs(Math.Sin(ang)) * sp, Len = (float)(90 + rnd.NextDouble() * 180), Life = (float)(.7 + rnd.NextDouble() * .6) });
        }
        for (int i = comets.Count - 1; i >= 0; i--) { var c = comets[i]; c.Age += dt; c.X += c.Dx * dt; c.Y += c.Dy * dt; if (c.Age > c.Life) comets.RemoveAt(i); else comets[i] = c; }
    }
    /// the planet's picture broken into pieces the way rock breaks (Voronoi cells: irregular, all sizes), each flying out from
    /// the middle, some towards you and some away, tumbling. Plus a cloud of dust and grit, and a few sparks
    void MakeShards(Obj p, SpaceArt.Set art) {
        var img = art.Planets[p.Img]; float R = img.Width > 1300 ? img.Width / 5f : img.Width / 2.35f;
        int n = 115 + rnd.Next(30);
        var seeds = new List<SKPoint>();
        // a few big chunks among many small ones: seeds closer together near the blast's centre
        while (seeds.Count < n) { double a = rnd.NextDouble() * Math.PI * 2, rr = Math.Pow(rnd.NextDouble(), .75) * R * .98; seeds.Add(new SKPoint((float)(Math.Cos(a) * rr), (float)(Math.Sin(a) * rr))); }
        var circle = Enumerable.Range(0, 48).Select(i => new SKPoint(MathF.Cos(i * MathF.PI / 24) * R * 1.01f, MathF.Sin(i * MathF.PI / 24) * R * 1.01f)).ToList();
        static List<SKPoint> Clip(List<SKPoint> poly, SKPoint m, SKPoint nrm) { // keep the side where (x - m)·nrm <= 0
            var o = new List<SKPoint>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++) {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                float da = (a.X - m.X) * nrm.X + (a.Y - m.Y) * nrm.Y, db = (b.X - m.X) * nrm.X + (b.Y - m.Y) * nrm.Y;
                if (da <= 0) o.Add(a);
                if ((da <= 0) != (db <= 0)) { float t = da / (da - db); o.Add(new SKPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t)); }
            }
            return o;
        }
        var list = new List<Shard>();
        for (int i = 0; i < seeds.Count; i++) {
            var poly = new List<SKPoint>(circle);
            for (int j = 0; j < seeds.Count && poly.Count > 2; j++) {
                if (i == j) continue;
                var m = new SKPoint((seeds[i].X + seeds[j].X) / 2, (seeds[i].Y + seeds[j].Y) / 2);
                poly = Clip(poly, m, new SKPoint(seeds[j].X - seeds[i].X, seeds[j].Y - seeds[i].Y));
            }
            if (poly.Count < 3) continue;
            float cx = poly.Average(q => q.X), cy = poly.Average(q => q.Y);
            float size = MathF.Sqrt(poly.Max(q => (q.X - cx) * (q.X - cx) + (q.Y - cy) * (q.Y - cy)));
            // rough, broken edges: each side split with small kinks
            var path = new SKPath(); path.MoveTo(poly[0]);
            for (int k = 0; k < poly.Count; k++) {
                var a = poly[k]; var b = poly[(k + 1) % poly.Count];
                float len = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                int steps = Math.Clamp((int)(len / (R * .04f)), 1, 6);
                for (int q = 1; q < steps; q++) { float f = q / (float)steps; float j = (float)(rnd.NextDouble() - .5) * len * .12f; path.LineTo(a.X + (b.X - a.X) * f - (b.Y - a.Y) / len * j, a.Y + (b.Y - a.Y) * f + (b.X - a.X) / len * j); }
                path.LineTo(b);
            }
            path.Close();
            float dl = MathF.Sqrt(cx * cx + cy * cy) + 1e-3f;
            // the outside of the planet flies fastest; small pieces faster than big ones
            float sp = (float)(.55 + rnd.NextDouble() * .6) * (.5f + dl / R) * (1.3f - Math.Min(size / R, .6f));
            float jx = (float)(rnd.NextDouble() - .5) * .35f, jy = (float)(rnd.NextDouble() - .5) * .35f;
            // most of the middle is vaporised in the blast; the rest breaks off as rock
            bool burn = rnd.NextDouble() < .75 - dl / R * .65;
            list.Add(new Shard(path, cx, cy, (cx / dl + jx) * sp, (cy / dl + jy) * sp, (float)(rnd.NextDouble() - .5) * 1.4f, (float)(rnd.NextDouble() - .5) * 2.6f * (1.2f - size / R), size, burn));
        }
        p.Shards = list.ToArray();
        p.Sparks = Enumerable.Range(0, 90).Select(_ => { double a = rnd.NextDouble() * Math.PI * 2, v = .8 + Math.Pow(rnd.NextDouble(), 2) * 2.4; return new Spark { Vx = (float)(Math.Cos(a) * v), Vy = (float)(Math.Sin(a) * v), Life = (float)(.5 + rnd.NextDouble() * 1.3), Size = (float)(.6 + rnd.NextDouble()), C = (byte)(rnd.Next(2) == 0 ? 4 : 5) }; }).ToArray();
        var sun = SpaceArt.Sun;
        p.Dust = Enumerable.Range(0, 2600).Select(_ => {
            // a direction on a sphere, seen from the front
            double z = rnd.NextDouble() * 2 - 1, a = rnd.NextDouble() * Math.PI * 2, rr = Math.Sqrt(1 - z * z);
            float dx = (float)(rr * Math.Cos(a)), dy = (float)(rr * Math.Sin(a));
            float lit = Math.Clamp(.15f + .85f * (dx * sun.X - dy * sun.Y + (float)z * sun.Z), 0, 1);
            return new Dust { Dx = dx, Dy = dy, Speed = (float)(.35 + Math.Pow(rnd.NextDouble(), 1.5) * 1.4), Size = (float)(.6 + Math.Pow(rnd.NextDouble(), 4) * 2.2), Lit = lit };
        }).ToArray();
    }
    /// gone past the edge of the view
    bool Off(Obj o, float margin) {
        float w = (float)Bounds.Width, h = (float)Bounds.Height;
        float sx = (o.X - camX) / o.Z * F, sy = (o.Y - camY) / o.Z * F;
        return Math.Abs(sx) > w * .5f * margin + 200 || Math.Abs(sy) > h * .5f * margin + 200;
    }

    /* ---------- one frame, handed to the drawing thread ---------- */
    internal struct ImgCmd { public byte Kind; public short Idx; public float X, Y, Scale, Rot, Alpha; }
    internal struct GlowCmd { public float X, Y, Size, Alpha; public byte C; public bool Spike; }
    internal struct LineCmd { public float X0, Y0, X1, Y1, Width, Alpha; public byte C; }
    internal sealed class Boom { public float X, Y, Scale, R, Te; public short Img; public Shard[] Shards = Array.Empty<Shard>(); public SKPoint[][] Dust = Array.Empty<SKPoint[]>(); public float DustA; }
    internal sealed class Frame {
        public float W, H, Roll, BandX, BandY, BandScale, BandRot;
        public bool Sky; public float Time, Yaw, Pitch, SkyRoll; // the sky on the graphics card (when it can be)
        public Boom? Boom;
        public ImgCmd[] Back = Array.Empty<ImgCmd>(), Front = Array.Empty<ImgCmd>();
        public SKPoint[][] Pts = Array.Empty<SKPoint[]>();
        public GlowCmd[] Glows = Array.Empty<GlowCmd>();
        public LineCmd[] Lines = Array.Empty<LineCmd>();
        public Comet[] Comets = Array.Empty<Comet>();
        public LineCmd[] Sparks = Array.Empty<LineCmd>();
    }
    internal const int Levels = 8, Sizes = 2;
    readonly List<SKPoint>[] ptLists = Enumerable.Range(0, 6 * Levels * Sizes).Select(_ => new List<SKPoint>(256)).ToArray();
    readonly List<GlowCmd> glowList = new(512); readonly List<LineCmd> lineList = new(256), lineExtra = new(300);
    /// when, after it starts breaking up, the planet bursts (seconds)
    internal const float Bang = 1.7f;

    public override void Render(DrawingContext dc) {
        double W = Bounds.Width, H = Bounds.Height; if (W < 10 || H < 10) return;
        using var _perf = Rhyolite.Core.Perf.Of("ui: space frame");
        var f = new Frame { W = (float)W, H = (float)H };
        float cx = f.W / 2, cy = f.H / 2, foc = F;
        f.Roll = (float)(.03 * Math.Sin(t * .019) + .012 * Math.Sin(t * .051 + 2));
        f.Sky = !SpaceSky.Failed; f.Time = (float)t; f.Yaw = lookYaw; f.Pitch = lookPitch; f.SkyRoll = f.Roll * .6f;
        f.Comets = comets.ToArray();
        // the sky works: nothing else to work out
        if (SpaceSky.Works) { dc.Custom(new SpaceOp(new Rect(0, 0, W, H), f, null)); return; }
        // the Milky Way: huge, so it can turn and drift without showing an edge
        float diag = MathF.Sqrt(f.W * f.W + f.H * f.H);
        f.BandScale = diag * 1.35f / 1024f; f.BandRot = -.38f;
        f.BandX = cx - camX * foc * .06f + (float)Math.Sin(t * .006) * diag * .18f; f.BandY = cy - camY * foc * .06f;
        var art = SpaceArt.Ready;
        var back = new List<ImgCmd>(); var front = new List<ImgCmd>(); lineExtra.Clear();
        if (art != null) {
            foreach (var o in nebs.OrderByDescending(o => o.Z)) {
                float a = Ss(20, 14.5f, o.Z) * Ss(2.4f, 6.5f, o.Z) * .24f; if (a <= .01f) continue;
                var img = art.Nebulae[o.Img];
                back.Add(new ImgCmd { Kind = 1, Idx = (short)o.Img, X = cx + (o.X - camX) / o.Z * foc, Y = cy + (o.Y - camY) / o.Z * foc, Scale = o.K / o.Z * f.W / img.Width, Rot = o.Rot, Alpha = a });
            }
            foreach (var o in gals.OrderByDescending(o => o.Z)) {
                float a = Ss(30, 24, o.Z) * Ss(3, 6, o.Z) * .6f; if (a <= .01f) continue;
                var img = art.Galaxies[o.Img];
                back.Add(new ImgCmd { Kind = 2, Idx = (short)o.Img, X = cx + (o.X - camX) / o.Z * foc, Y = cy + (o.Y - camY) / o.Z * foc, Scale = o.K / o.Z * f.W / img.Width, Rot = o.Rot, Alpha = a });
            }
            if (planet is { } p) {
                var img = art.Planets[p.Img];
                bool ringed = img.Width > 1000;
                float rImg = ringed ? img.Width / 5f : img.Width / 2.35f;
                float scale = 14f * 16f / p.Z / rImg * (float)Math.Clamp(Math.Min(W, H) / 760, .7, 1.6);
                float a = Ss(16, 13.5f, p.Z);
                float px = cx + (p.X - camX) / p.Z * foc, py = cy + (p.Y - camY) / p.Z * foc;
                // its moon, on a tilted orbit: behind the planet for half of it
                ImgCmd? moon = null;
                if (p.Moon >= 0) {
                    var mi = art.Moons[p.Moon]; float pr = rImg * scale;
                    float mx = MathF.Cos(p.MoonAng) * p.MoonDist * pr, my = MathF.Sin(p.MoonAng) * p.MoonDist * pr * .28f;
                    moon = new ImgCmd { Kind = 4, Idx = (short)p.Moon, X = px + mx, Y = py + my, Scale = pr * .2f / (mi.Width / 2.35f), Rot = 0, Alpha = a };
                }
                bool moonBehind = MathF.Sin(p.MoonAng) < 0;
                if (moon is { } m0 && moonBehind) front.Add(m0);
                if (p.Boom >= 0) {
                    float te = (float)(t - p.Boom);
                    f.Boom = new Boom { X = px, Y = py, Scale = scale, R = rImg, Te = te, Img = (short)p.Img, Shards = p.Shards ?? Array.Empty<Shard>() };
                    // the dust and grit: a shell spreading out, slowing, thinning; by how lit it is (4 levels) and size (2)
                    if (te > Bang && p.Dust != null) {
                        float tt = te - Bang, pr = rImg * scale, dist = (1 - MathF.Exp(-tt * .55f)) / .55f * pr * 1.25f;
                        var buckets = Enumerable.Range(0, 8).Select(_ => new List<SKPoint>()).ToArray();
                        foreach (var d in p.Dust) buckets[Math.Min(3, (int)(d.Lit * 4)) * 2 + (d.Size > 1.4f ? 1 : 0)].Add(new SKPoint(px + d.Dx * d.Speed * dist, py + d.Dy * d.Speed * dist));
                        f.Boom.Dust = buckets.Select(l => l.ToArray()).ToArray();
                        f.Boom.DustA = Math.Clamp(tt / .4f, 0, 1) * Math.Clamp(1 - (tt - 6) / 6, 0, 1);
                    }
                    // sparks: streaks flying out from the blast, slowing and cooling
                    if (te > Bang && p.Sparks != null) {
                        float tt = te - Bang, pr = rImg * scale;
                        foreach (var sp in p.Sparks) {
                            if (tt > sp.Life) continue;
                            float k = 1 - tt / sp.Life, dist = (1 - MathF.Exp(-tt * 1.8f)) / 1.8f;
                            float x1 = px + sp.Vx * dist * pr * 1.6f, y1 = py + sp.Vy * dist * pr * 1.6f;
                            float tailLen = .06f * pr * MathF.Exp(-tt * 1.2f) * 1.6f;
                            float vl = MathF.Sqrt(sp.Vx * sp.Vx + sp.Vy * sp.Vy);
                            lineExtra.Add(new LineCmd { X0 = x1 - sp.Vx * tailLen, Y0 = y1 - sp.Vy * tailLen, X1 = x1, Y1 = y1, Width = sp.Size * Math.Clamp(pr / 140, .6f, 1.6f), Alpha = k * k * .7f, C = sp.C });
                        }
                    }
                } else front.Add(new ImgCmd { Kind = 3, Idx = (short)p.Img, X = px, Y = py, Scale = scale, Rot = p.Rot, Alpha = a });
                if (moon is { } m1 && !moonBehind) front.Add(m1);
            }
        }
        f.Back = back.ToArray(); f.Front = front.ToArray();
        // stars
        foreach (var l in ptLists) l.Clear(); glowList.Clear(); lineList.Clear();
        float sizeK = (float)Math.Clamp(Math.Min(W, H) / 800, .8, 1.5);
        for (int i = 0; i < stars.Length; i++) {
            ref var s = ref stars[i];
            float sx = cx + (s.X - camX) / s.Z * foc, sy = cy + (s.Y - camY) / s.Z * foc;
            if (sx < -40 || sy < -40 || sx > f.W + 40 || sy > f.H + 40) continue;
            float near = 1 - s.Z;
            float lum = .72f * s.Mag * (.14f + .86f * near * near * MathF.Sqrt(near)) * Ss(1, .88f, s.Z) * (.86f + .14f * MathF.Sin(s.Tw));
            float size = (.55f + s.Mag * 2.4f * near * near) * sizeK;
            if (lum < .02f) continue;
            if (s.Z < .32f) { // close: a short streak of where it's just been
                float pz = s.Z + .05f * .16f;
                float ox = cx + (s.X - camX) / pz * foc, oy = cy + (s.Y - camY) / pz * foc;
                lineList.Add(new LineCmd { X0 = ox, Y0 = oy, X1 = sx, Y1 = sy, Width = Math.Max(.7f, size * .7f), Alpha = Math.Min(1, lum * .7f), C = s.C });
            }
            if (lum > .42f || size > 2.4f) glowList.Add(new GlowCmd { X = sx, Y = sy, Size = (4.5f + size * 4.5f + lum * 7) * sizeK, Alpha = Math.Min(1, lum), C = s.C, Spike = lum > .95f && s.Mag > 1 });
            else {
                int lv = Math.Clamp((int)(lum * 3 * Levels), 0, Levels - 1), sz = size > 1.25f ? 1 : 0;
                ptLists[(s.C * Sizes + sz) * Levels + lv].Add(new SKPoint(sx, sy));
            }
        }
        f.Pts = ptLists.Select(l => l.ToArray()).ToArray(); f.Glows = glowList.ToArray(); f.Lines = lineList.ToArray(); f.Comets = comets.ToArray(); f.Sparks = lineExtra.ToArray();
        dc.Custom(new SpaceOp(new Rect(0, 0, W, H), f, art));
    }
    static float Ss(float a, float b, float x) { float k = Math.Clamp((x - a) / (b - a), 0, 1); return k * k * (3 - 2 * k); }
}

/// draws one frame of Space straight onto Skia (on the drawing thread)
sealed class SpaceOp : ICustomDrawOperation {
    readonly SpaceView.Frame f; readonly SpaceArt.Set? art;
    public SpaceOp(Rect b, SpaceView.Frame frame, SpaceArt.Set? a) { Bounds = b; f = frame; art = a; }
    public Rect Bounds { get; }
    public bool HitTest(Point p) => false;
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() { }
    static readonly SKColor[] Sparks = { SKColors.White, SKColors.White, SKColors.White, new(255, 245, 200), new(255, 190, 90), new(255, 110, 40) };
    static readonly SKColor[] Cols = SpaceArt.StarColors.Select(c => new SKColor((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255))).ToArray();

    public void Render(ImmediateDrawingContext context) {
        if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature leaseF) return;
        using var lease = leaseF.Lease();
        var c = lease.SkCanvas;
        float W = f.W, H = f.H, cx = W / 2, cy = H / 2;
        c.Save();
        c.ClipRect(new SKRect(0, 0, W, H));
        using (var black = new SKPaint { Color = SKColors.Black }) c.DrawRect(0, 0, W, H, black);
        if (f.Sky && SpaceSky.Draw(c, lease.GrContext, W, H, f.Time, f.Yaw, f.Pitch, f.SkyRoll)) {
            Comets(c, f, art);
            c.Restore();
            return;
        }
        c.RotateRadians(f.Roll, cx, cy);
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        using var over = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        if (art != null) {
            add.Color = new SKColor(255, 255, 255, 58); // (brighter washed the whole window out grey)
            Place(c, art.Band, f.BandX, f.BandY, f.BandScale, f.BandRot, add);
            foreach (var o in f.Back) {
                var img = o.Kind == 1 ? art.Nebulae[o.Idx] : art.Galaxies[o.Idx];
                add.Color = new SKColor(255, 255, 255, (byte)(o.Alpha * 255));
                Place(c, img, o.X, o.Y, o.Scale, o.Rot, add);
            }
        }
        // stars: the faint ones as points, by colour and brightness; bright ones as glows
        using (var pt = new SKPaint { BlendMode = SKBlendMode.Plus, StrokeCap = SKStrokeCap.Round, IsAntialias = true, Style = SKPaintStyle.Stroke }) {
            for (int col = 0; col < 6; col++) for (int sz = 0; sz < SpaceView.Sizes; sz++) for (int lv = 0; lv < SpaceView.Levels; lv++) {
                var pts = f.Pts[(col * SpaceView.Sizes + sz) * SpaceView.Levels + lv]; if (pts.Length == 0) continue;
                pt.StrokeWidth = sz == 0 ? 1.1f : 1.7f;
                pt.Color = Cols[col].WithAlpha((byte)(40 + lv * 215 / (SpaceView.Levels - 1)));
                c.DrawPoints(SKPointMode.Points, pts, pt);
            }
            pt.StrokeCap = SKStrokeCap.Round;
            foreach (var l in f.Lines) {
                pt.StrokeWidth = l.Width; pt.Color = Cols[l.C].WithAlpha((byte)(l.Alpha * 200));
                c.DrawLine(l.X0, l.Y0, l.X1, l.Y1, pt);
            }
        }
        if (art != null) {
            foreach (var g in f.Glows) {
                add.Color = new SKColor(255, 255, 255, (byte)(g.Alpha * 255));
                c.DrawImage(art.StarGlow[g.C], SKRect.Create(g.X - g.Size / 2, g.Y - g.Size / 2, g.Size, g.Size), add);
                if (g.Spike) { float s = g.Size * 5.5f; add.Color = new SKColor(255, 255, 255, (byte)(g.Alpha * 150)); c.DrawImage(art.Spikes, SKRect.Create(g.X - s / 2, g.Y - s / 2, s, s), add); }
            }
            // planets cover what's behind them
            foreach (var o in f.Front) {
                var img = o.Kind == 3 ? art.Planets[o.Idx] : art.Moons[o.Idx];
                over.Color = new SKColor(255, 255, 255, (byte)(o.Alpha * 255));
                Place(c, img, o.X, o.Y, o.Scale, o.Rot, over);
            }
            if (f.Boom is { } b) Explode(c, b, add, over);
            using (var sp = new SKPaint { BlendMode = SKBlendMode.Plus, StrokeCap = SKStrokeCap.Round, IsAntialias = true, Style = SKPaintStyle.Stroke })
                foreach (var l in f.Sparks) { sp.StrokeWidth = l.Width; sp.Color = Sparks[l.C].WithAlpha((byte)(l.Alpha * 255)); c.DrawLine(l.X0, l.Y0, l.X1, l.Y1, sp); }
        } else {
            // (the pictures are still being painted, the first time: plain glows meanwhile)
            using var p = new SKPaint { BlendMode = SKBlendMode.Plus, IsAntialias = true };
            foreach (var g in f.Glows) { p.Color = Cols[g.C].WithAlpha((byte)(g.Alpha * 255)); c.DrawCircle(g.X, g.Y, g.Size * .09f, p); }
        }
        Comets(c, f, art);
        c.Restore();
        // the edges fall away into darkness, like a lens
        c.Save(); c.ClipRect(new SKRect(0, 0, W, H));
        using (var vg = SKShader.CreateRadialGradient(new SKPoint(cx, cy), MathF.Sqrt(cx * cx + cy * cy), new[] { SKColors.Transparent, SKColors.Transparent, new SKColor(0, 0, 0, 215) }, new[] { 0f, .5f, 1f }, SKShaderTileMode.Clamp))
        using (var vp = new SKPaint { Shader = vg }) c.DrawRect(0, 0, W, H, vp);
        c.Restore();
    }
    /// shooting stars: a bright head and a tail that fades
    static void Comets(SKCanvas c, SpaceView.Frame f, SpaceArt.Set? art) {
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        foreach (var m in f.Comets) {
            float life = m.Age / m.Life, a = MathF.Sin(MathF.PI * Math.Clamp(life, 0, 1));
            float len = MathF.Sqrt(m.Dx * m.Dx + m.Dy * m.Dy); float ux = m.Dx / len, uy = m.Dy / len;
            var tail = new SKPoint(m.X - ux * m.Len, m.Y - uy * m.Len);
            using var sh = SKShader.CreateLinearGradient(new SKPoint(m.X, m.Y), tail, new[] { new SKColor(255, 255, 255, (byte)(a * 255)), new SKColor(160, 200, 255, (byte)(a * 90)), SKColors.Transparent }, new[] { 0f, .25f, 1f }, SKShaderTileMode.Clamp);
            using var p = new SKPaint { Shader = sh, StrokeWidth = 1.8f, StrokeCap = SKStrokeCap.Round, IsAntialias = true, BlendMode = SKBlendMode.Plus, Style = SKPaintStyle.Stroke };
            c.DrawLine(m.X, m.Y, tail.X, tail.Y, p);
            if (art != null) { add.Color = new SKColor(255, 255, 255, (byte)(a * 255)); c.DrawImage(art.StarGlow[1], SKRect.Create(m.X - 9, m.Y - 9, 18, 18), add); }
            else { add.Color = new SKColor(220, 235, 255, (byte)(a * 255)); c.DrawCircle(m.X, m.Y, 1.6f, add); }
        }
    }
    /// a planet blowing up. Breaking up: it shudders and its cracks glow. Then a short flash; a thin flat shock ring races
    /// out; the crust breaks into rock pieces of every size, molten on their inner faces, cooling and darkening as they
    /// tumble away (some towards you, some away); a fireball that quickly cools to dull red; and a dark cloud of dust and
    /// grit that spreads, blots out the stars behind and slowly thins. Lit only by the sun and its own heat
    void Explode(SKCanvas c, SpaceView.Boom b, SKPaint add, SKPaint over) {
        var img = art!.Planets[b.Img]; float te = b.Te, bang = SpaceView.Bang, pr = b.R * b.Scale;
        float tt = te - bang;
        if (tt < 0) {
            float k = te / bang, shake = k * k * k * pr * .012f;
            float sx = b.X + MathF.Sin(te * 71) * shake, sy = b.Y + MathF.Cos(te * 59) * shake;
            over.Color = SKColors.White; Place(c, img, sx, sy, b.Scale, 0, over);
            add.Color = new SKColor(255, 255, 255, (byte)(MathF.Pow(k, 1.6f) * 230));
            Place(c, art.Cracks, sx, sy, pr / (art.Cracks.Width / 2.35f), 0, add);
            add.Color = new SKColor(255, 255, 255, (byte)(MathF.Pow(k, 3) * 90)); float g = pr * 2.6f;
            c.DrawImage(art.StarGlow[5], SKRect.Create(b.X - g / 2, b.Y - g / 2, g, g), add);
            return;
        }
        // the dust cloud first: dark, it sits behind the bright parts and hides the stars behind it
        if (tt < 13) {
            float grow = (1 - MathF.Exp(-tt * .45f)) / .45f;
            float sr = pr * (1.1f + grow * 1.15f), a = Math.Clamp(tt / .8f, 0, 1) * Math.Clamp(1 - (tt - 5) / 8, 0, 1);
            using var sm = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true, Color = new SKColor(255, 255, 255, (byte)(a * 215)) };
            Place(c, art.Smoke, b.X, b.Y, sr * 2 / art.Smoke.Width, tt * .02f + b.Img, sm);
        }
        // the dust and grit, lit on its sunward side
        if (b.DustA > .01f && b.Dust.Length == 8) {
            using var dp = new SKPaint { StrokeCap = SKStrokeCap.Round, IsAntialias = true, Style = SKPaintStyle.Stroke };
            for (int lv = 0; lv < 4; lv++) for (int sz = 0; sz < 2; sz++) {
                var pts = b.Dust[lv * 2 + sz]; if (pts.Length == 0) continue;
                byte v = (byte)(38 + lv * 34);
                dp.StrokeWidth = sz == 0 ? 1.1f : 2f; dp.Color = new SKColor(v, (byte)(v * .9f), (byte)(v * .8f), (byte)(b.DustA * 210));
                c.DrawPoints(SKPointMode.Points, pts, dp);
            }
            // still glowing at first
            if (tt < 1.6f) { var hot = new SKColor(255, 150, 60, (byte)((1 - tt / 1.6f) * 120)); dp.Color = hot; dp.BlendMode = SKBlendMode.Plus; dp.StrokeWidth = 1.2f; foreach (var pts in b.Dust) c.DrawPoints(SKPointMode.Points, pts, dp); }
        }
        // the pieces
        float sc = b.Scale;
        using var shade = new SKPaint { IsAntialias = true };
                foreach (var s in b.Shards) {
            float dist = (1 - MathF.Exp(-tt * .5f)) / .5f;
            float ox = s.Vx * dist * b.R * .8f, oy = s.Vy * dist * b.R * .8f;
            if (s.Burn && tt > .55f) continue;
            float zs = Math.Clamp(1 + s.Vz * dist * .18f, .35f, 2.4f); // towards you or away
            float fade = Math.Clamp(1 - (tt - 7) / 5, 0, 1) * Math.Clamp(zs < .6f ? zs / .6f : 1, 0, 1) * (s.Burn ? 1 - Ss01(tt / .55f) : 1);
            if (fade <= .01f) continue;
            c.Save();
            c.Translate(b.X, b.Y); c.Scale(sc);
            c.Translate(s.Cx * zs + ox, s.Cy * zs + oy); c.Scale(zs); c.RotateRadians(s.Spin * tt); c.Translate(-s.Cx, -s.Cy);
            c.ClipPath(s.Path, SKClipOperation.Intersect, true);
            over.Color = new SKColor(255, 255, 255, (byte)(fade * 255));
            c.DrawImage(img, -img.Width / 2f, -img.Height / 2f, over);
            // turned away from the sun as it tumbles, and scorched: darker over time
            float dark = Math.Clamp(.25f + tt * .09f + .25f * MathF.Sin(s.Spin * tt * 1.3f + s.Cx), 0, .85f);
            shade.Color = new SKColor(4, 3, 3, (byte)(dark * fade * 255));
            c.DrawRect(-img.Width, -img.Height, img.Width * 2, img.Height * 2, shade);
            // the broken inside face, molten, towards the blast: glowing, cooling
            // (only once the pieces have come apart: the faces were inside the planet until then)
            float heat = MathF.Exp(-tt * .45f) * fade * Ss01(tt / .35f);
            if (heat > .02f) {
                float dl = MathF.Sqrt(s.Cx * s.Cx + s.Cy * s.Cy) + 1e-3f;
                var inner = new SKPoint(s.Cx - s.Cx / dl * s.Size, s.Cy - s.Cy / dl * s.Size);
                using var g = SKShader.CreateLinearGradient(inner, new SKPoint(s.Cx, s.Cy), new[] { new SKColor(255, (byte)(80 + heat * 110), (byte)(20 + heat * 40), (byte)(heat * 170)), new SKColor(120, 20, 0, 0) }, null, SKShaderTileMode.Clamp);
                using var gp = new SKPaint { Shader = g, BlendMode = SKBlendMode.Plus };
                c.DrawRect(-img.Width, -img.Height, img.Width * 2, img.Height * 2, gp);
                if (s.Burn) { shade.Color = new SKColor(255, 120, 40, (byte)(Ss01(tt / .4f) * 200 * fade)); shade.BlendMode = SKBlendMode.Plus; c.DrawRect(-img.Width, -img.Height, img.Width * 2, img.Height * 2, shade); shade.BlendMode = SKBlendMode.SrcOver; }
            }
            c.Restore();
        }
        // the fireball: brief, cooling from orange to deep red
        if (tt < 6) { // (over the pieces: it bursts out through them and lights them)
            float fb = pr * (.9f + 2.1f * (1 - MathF.Exp(-tt * 1.5f)));
            float fa = MathF.Exp(-tt * .6f) * Math.Clamp(tt / .06f, 0, 1);
            add.Color = new SKColor(255, (byte)(255 * Math.Clamp(1.1f - tt * .25f, .45f, 1)), (byte)(255 * Math.Clamp(1 - tt * .35f, .2f, 1)), (byte)(fa * 230));
            Place(c, art.Fireball, b.X, b.Y, fb * 2 / art.Fireball.Width, tt * .15f, add);
            add.Color = new SKColor(255, 200, 160, (byte)(fa * 140));
            Place(c, art.Fireball, b.X, b.Y, fb * 1.45f / art.Fireball.Width, -tt * .22f + 2.1f, add);
        }
        // the flash: short, not blinding
        if (tt < .6f) {
            float k = MathF.Exp(-tt * 7);
            add.Color = new SKColor(255, 244, 230, (byte)(k * 230)); float g = pr * (2.4f + tt * 4);
            c.DrawImage(art.StarGlow[2], SKRect.Create(b.X - g / 2, b.Y - g / 2, g, g), add);
            add.Color = new SKColor(255, 255, 255, (byte)(k * 120)); float sp = pr * 3.2f;
            c.DrawImage(art.Spikes, SKRect.Create(b.X - sp / 2, b.Y - sp / 2, sp, sp), add);
        }
        // the shock ring: thin and flat, racing out
        if (tt < 3.2f) {
            float rr = pr * (1.05f + tt * 4.2f), k = MathF.Pow(Math.Clamp(1 - tt / 3.2f, 0, 1), 1.5f) * Math.Clamp(tt / .1f, 0, 1);
            add.Color = new SKColor(255, 255, 255, (byte)(k * 200));
            float s2 = rr * 2 / (art.Shock.Width * .93f);
            c.Save(); c.Translate(b.X, b.Y); c.RotateRadians(.22f + .1f * MathF.Sin(b.Img)); c.Scale(1, .16f); c.Scale(s2);
            c.DrawImage(art.Shock, -art.Shock.Width / 2f, -art.Shock.Height / 2f, add);
            c.Restore();
        }
        // what's left at the middle, dull red, fading
        if (tt < 8) { add.Color = new SKColor(255, 255, 255, (byte)(MathF.Exp(-tt * .5f) * 110)); float g = pr * 1.2f; c.DrawImage(art.StarGlow[5], SKRect.Create(b.X - g / 2, b.Y - g / 2, g, g), add); }
    }
    static float Ss01(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    static void Place(SKCanvas c, SKImage img, float x, float y, float scale, float rot, SKPaint p) {
        c.Save(); c.Translate(x, y); c.RotateRadians(rot); c.Scale(scale);
        c.DrawImage(img, -img.Width / 2f, -img.Height / 2f, p);
        c.Restore();
    }
}
