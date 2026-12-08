using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;
namespace Rhyolite.UI;

/// Space: flying through deep space. A 3D starfield streams past (stars of every colour, the near ones streaking, the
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
    sealed class Obj { public int Img; public float X, Y, Z, Rot, Spin, Speed, K; public int Moon = -1; public float MoonAng, MoonDist; public float BoomAt; public double Boom = -1; public Shard[]? Shards; public Spark[]? Sparks; }
    /// a piece of a planet blowing apart: its outline in the picture's pixels (around the middle), where it flies and how it tumbles
    internal sealed record Shard(SKPath Path, float Cx, float Cy, float Vx, float Vy, float Spin, float Life);
    internal struct Spark { public float Vx, Vy, Life, Size; public byte C; }
    readonly List<Obj> nebs = new(), gals = new();
    Obj? planet; double nextPlanet = 4;
    readonly List<int> planetOrder = new(); int planetNext;
    internal struct Comet { public float X, Y, Dx, Dy, Len, Life, Age; }
    readonly List<Comet> comets = new(); double nextComet = 5;
    bool seeded;

    public SpaceView(Window w) {
        win = w; IsHitTestVisible = false; ClipToBounds = true;
        SpaceArt.Start();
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
            Speed = nebula ? .11f : .33f, K = nebula ? 10f : 2.1f,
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
            Img = img, Z = z, X = ox * w * z / F, Y = oy * h * z / F, Rot = (float)(rnd.NextDouble() - .5) * .5f, Speed = .34f, K = 0,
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
        // stars: more on a bigger window
        int want = (int)Math.Clamp(W * H / 420, 1000, 2800);
        if (stars.Length != want) { var old = stars; stars = new Star[want]; for (int i = 0; i < want; i++) stars[i] = i < old.Length ? old[i] : NewStar(true); }
        const float vs = .05f;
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
                p.Z -= p.Speed * (p.Boom >= 0 ? .35f : 1) * dt; p.MoonAng += dt * .05f;
                if (p.Boom < 0 && p.BoomAt > 0 && p.Z <= p.BoomAt) { p.Boom = t; MakeShards(p, art); }
                bool over = p.Boom >= 0 ? t - p.Boom > 11 : p.Z < .9f || Off(p, 2.2f);
                if (over) { planet = null; nextPlanet = t + 6 + rnd.NextDouble() * 10; }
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
        // shooting stars
        if (t >= nextComet) {
            nextComet = t + 6 + rnd.NextDouble() * 12;
            double ang = Math.PI * (.15 + rnd.NextDouble() * .25) * (rnd.Next(2) == 0 ? 1 : -1) + (rnd.Next(2) == 0 ? 0 : Math.PI);
            float sp = (float)(W * (.55 + rnd.NextDouble() * .5));
            comets.Add(new Comet { X = (float)(rnd.NextDouble() * W), Y = (float)(rnd.NextDouble() * H * .6), Dx = (float)Math.Cos(ang) * sp, Dy = (float)Math.Abs(Math.Sin(ang)) * sp, Len = (float)(90 + rnd.NextDouble() * 180), Life = (float)(.7 + rnd.NextDouble() * .6) });
        }
        for (int i = comets.Count - 1; i >= 0; i--) { var c = comets[i]; c.Age += dt; c.X += c.Dx * dt; c.Y += c.Dy * dt; if (c.Age > c.Life) comets.RemoveAt(i); else comets[i] = c; }
        InvalidateVisual();
    }
    /// the planet's picture cut into pieces: wedges round the middle, split into rings, every edge jagged
    void MakeShards(Obj p, SpaceArt.Set art) {
        var img = art.Planets[p.Img]; float R = img.Width > 1300 ? img.Width / 5f : img.Width / 2.35f;
        int sectors = 9 + rnd.Next(4); var radii = new[] { 0f, .38f, .7f, 1.02f };
        var angles = Enumerable.Range(0, sectors).Select(i => (float)((i + rnd.NextDouble() * .6 - .3) / sectors * Math.PI * 2)).ToArray();
        var list = new List<Shard>();
        // jagged edge between two corners
        void Edge(SKPath path, SKPoint a, SKPoint b) {
            for (int k = 1; k <= 3; k++) {
                float f = k / 4f; float jx = (float)(rnd.NextDouble() - .5) * R * .05f, jy = (float)(rnd.NextDouble() - .5) * R * .05f;
                path.LineTo(a.X + (b.X - a.X) * f + jx, a.Y + (b.Y - a.Y) * f + jy);
            }
            path.LineTo(b);
        }
        for (int i = 0; i < sectors; i++) {
            float a0 = angles[i], a1 = i + 1 < sectors ? angles[i + 1] : angles[0] + MathF.PI * 2;
            for (int k = 0; k < radii.Length - 1; k++) {
                float r0 = radii[k] * R, r1 = radii[k + 1] * R;
                if (k == 0 && rnd.Next(2) == 0) r0 = 0;
                SKPoint P(float a, float r) => new(MathF.Cos(a) * r, MathF.Sin(a) * r);
                var path = new SKPath();
                var c0 = P(a0, r0); path.MoveTo(c0);
                Edge(path, c0, P(a0, r1));
                for (int q = 1; q <= 4; q++) path.LineTo(P(a0 + (a1 - a0) * q / 4f, r1)); // (the outside follows the planet's round edge)
                if (r0 > 0) { Edge(path, P(a1, r1), P(a1, r0)); for (int q = 3; q >= 0; q--) path.LineTo(P(a0 + (a1 - a0) * q / 4f, r0)); }
                else Edge(path, P(a1, r1), new SKPoint(0, 0));
                path.Close();
                float am = (a0 + a1) / 2, rm = (r0 + r1) / 2;
                float cx = MathF.Cos(am) * rm, cy = MathF.Sin(am) * rm;
                float sp = (float)(.25 + rnd.NextDouble() * .55) * (1.25f - radii[k] * .4f);
                list.Add(new Shard(path, cx, cy, (MathF.Cos(am) + (float)(rnd.NextDouble() - .5) * .5f) * sp, (MathF.Sin(am) + (float)(rnd.NextDouble() - .5) * .5f) * sp,
                    (float)(rnd.NextDouble() - .5) * 1.6f, (float)(5 + rnd.NextDouble() * 4)));
            }
        }
        p.Shards = list.ToArray();
        p.Sparks = Enumerable.Range(0, 260).Select(_ => { double a = rnd.NextDouble() * Math.PI * 2, v = .4 + Math.Pow(rnd.NextDouble(), 2) * 2.6; return new Spark { Vx = (float)(Math.Cos(a) * v), Vy = (float)(Math.Sin(a) * v), Life = (float)(1.2 + rnd.NextDouble() * 2.8), Size = (float)(.8 + rnd.NextDouble() * 1.6), C = (byte)(rnd.Next(3) == 0 ? 3 : rnd.Next(2) == 0 ? 4 : 5) }; }).ToArray();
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
    internal sealed class Boom { public float X, Y, Scale, R, Te; public short Img; public Shard[] Shards = Array.Empty<Shard>(); }
    internal sealed class Frame {
        public float W, H, Roll, BandX, BandY, BandScale, BandRot;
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
    internal const float Bang = 2.2f;

    public override void Render(DrawingContext dc) {
        double W = Bounds.Width, H = Bounds.Height; if (W < 10 || H < 10) return;
        using var _perf = Rhyolite.Core.Perf.Of("ui: space frame");
        var f = new Frame { W = (float)W, H = (float)H };
        float cx = f.W / 2, cy = f.H / 2, foc = F;
        f.Roll = (float)(.03 * Math.Sin(t * .019) + .012 * Math.Sin(t * .051 + 2));
        // the Milky Way: huge, so it can turn and drift without showing an edge
        float diag = MathF.Sqrt(f.W * f.W + f.H * f.H);
        f.BandScale = diag * 1.35f / 1024f; f.BandRot = -.38f;
        f.BandX = cx - camX * foc * .06f + (float)Math.Sin(t * .006) * diag * .18f; f.BandY = cy - camY * foc * .06f;
        var art = SpaceArt.Ready;
        var back = new List<ImgCmd>(); var front = new List<ImgCmd>(); lineExtra.Clear();
        if (art != null) {
            foreach (var o in nebs.OrderByDescending(o => o.Z)) {
                float a = Ss(20, 14.5f, o.Z) * Ss(2.4f, 6.5f, o.Z) * .75f; if (a <= .01f) continue;
                var img = art.Nebulae[o.Img];
                back.Add(new ImgCmd { Kind = 1, Idx = (short)o.Img, X = cx + (o.X - camX) / o.Z * foc, Y = cy + (o.Y - camY) / o.Z * foc, Scale = o.K / o.Z * f.W / img.Width, Rot = o.Rot, Alpha = a });
            }
            foreach (var o in gals.OrderByDescending(o => o.Z)) {
                float a = Ss(30, 24, o.Z) * Ss(3, 6, o.Z); if (a <= .01f) continue;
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
                    // sparks: streaks flying out from the blast, slowing and cooling
                    if (te > Bang && p.Sparks != null) {
                        float tt = te - Bang, pr = rImg * scale;
                        foreach (var sp in p.Sparks) {
                            if (tt > sp.Life) continue;
                            float k = 1 - tt / sp.Life, dist = (1 - MathF.Exp(-tt * 1.4f)) / 1.4f;
                            float x1 = px + sp.Vx * dist * pr * 1.6f, y1 = py + sp.Vy * dist * pr * 1.6f;
                            float tailLen = .06f * pr * MathF.Exp(-tt * 1.2f) * 1.6f;
                            float vl = MathF.Sqrt(sp.Vx * sp.Vx + sp.Vy * sp.Vy);
                            lineExtra.Add(new LineCmd { X0 = x1 - sp.Vx * tailLen, Y0 = y1 - sp.Vy * tailLen, X1 = x1, Y1 = y1, Width = sp.Size * Math.Clamp(pr / 120, .7f, 2f), Alpha = k * k, C = sp.C });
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
            float lum = s.Mag * (.16f + .84f * near * near * MathF.Sqrt(near)) * Ss(1, .88f, s.Z) * (.86f + .14f * MathF.Sin(s.Tw));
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
        c.RotateRadians(f.Roll, cx, cy);
        using var add = new SKPaint { BlendMode = SKBlendMode.Plus, FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        using var over = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        if (art != null) {
            add.Color = new SKColor(255, 255, 255, 235);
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
        // shooting stars: a bright head and a tail that fades
        foreach (var m in f.Comets) {
            float life = m.Age / m.Life, a = MathF.Sin(MathF.PI * Math.Clamp(life, 0, 1));
            float len = MathF.Sqrt(m.Dx * m.Dx + m.Dy * m.Dy); float ux = m.Dx / len, uy = m.Dy / len;
            var tail = new SKPoint(m.X - ux * m.Len, m.Y - uy * m.Len);
            using var sh = SKShader.CreateLinearGradient(new SKPoint(m.X, m.Y), tail, new[] { new SKColor(255, 255, 255, (byte)(a * 255)), new SKColor(160, 200, 255, (byte)(a * 90)), SKColors.Transparent }, new[] { 0f, .25f, 1f }, SKShaderTileMode.Clamp);
            using var p = new SKPaint { Shader = sh, StrokeWidth = 1.8f, StrokeCap = SKStrokeCap.Round, IsAntialias = true, BlendMode = SKBlendMode.Plus, Style = SKPaintStyle.Stroke };
            c.DrawLine(m.X, m.Y, tail.X, tail.Y, p);
            if (art != null) { add.Color = new SKColor(255, 255, 255, (byte)(a * 255)); c.DrawImage(art.StarGlow[1], SKRect.Create(m.X - 9, m.Y - 9, 18, 18), add); }
        }
        c.Restore();
        // the edges fall away into darkness, like a lens
        c.Save(); c.ClipRect(new SKRect(0, 0, W, H));
        using (var vg = SKShader.CreateRadialGradient(new SKPoint(cx, cy), MathF.Sqrt(cx * cx + cy * cy), new[] { SKColors.Transparent, SKColors.Transparent, new SKColor(0, 0, 0, 170) }, new[] { 0f, .55f, 1f }, SKShaderTileMode.Clamp))
        using (var vp = new SKPaint { Shader = vg }) c.DrawRect(0, 0, W, H, vp);
        c.Restore();
    }
    /// a planet blowing up: it shakes and its cracks glow white-hot, then a flash, the pieces fly apart and tumble
    /// (lit red from inside, cooling to black), a boiling fireball, a shock wave racing out, sparks
    void Explode(SKCanvas c, SpaceView.Boom b, SKPaint add, SKPaint over) {
        var img = art!.Planets[b.Img]; float te = b.Te, bang = SpaceView.Bang, pr = b.R * b.Scale;
        float tt = te - bang;
        if (tt < 0) {
            // breaking up: shaking harder, the cracks brightening
            float k = te / bang, shake = k * k * pr * .02f;
            float sx = b.X + MathF.Sin(te * 63) * shake, sy = b.Y + MathF.Cos(te * 57) * shake;
            over.Color = SKColors.White; Place(c, img, sx, sy, b.Scale, 0, over);
            add.Color = new SKColor(255, 255, 255, (byte)(Math.Min(1, k * 1.3f) * 255));
            float cs = pr / (art.Cracks.Width / 2.35f);
            Place(c, art.Cracks, sx, sy, cs, te * .05f, add);
            if (k > .6f) Place(c, art.Cracks, sx, sy, cs, te * .05f, add); // (white-hot just before)
            add.Color = new SKColor(255, 255, 255, (byte)(k * k * 200)); float g = pr * (2.2f + k * 2);
            c.DrawImage(art.StarGlow[5], SKRect.Create(b.X - g / 2, b.Y - g / 2, g, g), add);
            return;
        }
        // the fireball, growing and fading
        float fb = pr * (1.1f + 3.6f * (1 - MathF.Exp(-tt * .9f)));
        float fa = Math.Clamp(1 - tt / 12f, 0, 1); fa *= fa;
        add.Color = new SKColor(255, 255, 255, (byte)(fa * 255));
        Place(c, art.Fireball, b.X, b.Y, fb * 2 / art.Fireball.Width, tt * .08f, add);
        if (tt < 3) Place(c, art.Fireball, b.X, b.Y, fb * 1.3f / art.Fireball.Width, -tt * .12f + 1.3f, add);
        // the pieces
        float sc = b.Scale;
        using var hot = new SKPaint { BlendMode = SKBlendMode.Plus, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round };
        foreach (var s in b.Shards) {
            if (tt > s.Life) continue;
            float life = tt / s.Life, dist = (1 - MathF.Exp(-tt * .8f)) / .8f;
            float ox = s.Vx * dist * b.R * 1.05f, oy = s.Vy * dist * b.R * 1.05f;
            c.Save();
            c.Translate(b.X, b.Y); c.Scale(sc);
            c.Translate(s.Cx + ox, s.Cy + oy); c.RotateRadians(s.Spin * tt); c.Translate(-s.Cx, -s.Cy);
            c.ClipPath(s.Path, SKClipOperation.Intersect, true);
            over.Color = new SKColor(255, 255, 255, (byte)(Math.Clamp((1 - life) * 1.6f, 0, 1) * 255));
            c.DrawImage(img, -img.Width / 2f, -img.Height / 2f, over);
            c.Restore();
            // edges still glowing from the blast, cooling
            float heat = MathF.Exp(-tt * .6f) * (1 - life);
            if (heat > .03f) {
                c.Save(); c.Translate(b.X, b.Y); c.Scale(sc); c.Translate(s.Cx + ox, s.Cy + oy); c.RotateRadians(s.Spin * tt); c.Translate(-s.Cx, -s.Cy);
                hot.StrokeWidth = 3 / sc + b.R * .012f; hot.Color = new SKColor(255, (byte)(120 + heat * 120), (byte)(40 + heat * 60), (byte)(Math.Min(1, heat * 1.4f) * 255));
                c.DrawPath(s.Path, hot);
                c.Restore();
            }
        }
        // the flash
        if (tt < 1.4f) {
            float k = MathF.Exp(-tt * 3.2f);
            add.Color = new SKColor(255, 255, 255, (byte)(k * 255)); float g = pr * (5 + tt * 10);
            c.DrawImage(art.StarGlow[2], SKRect.Create(b.X - g / 2, b.Y - g / 2, g, g), add);
            c.DrawImage(art.StarGlow[2], SKRect.Create(b.X - g, b.Y - g, g * 2, g * 2), add);
            add.Color = new SKColor(255, 255, 255, (byte)(k * 200)); float sp = pr * 7;
            c.DrawImage(art.Spikes, SKRect.Create(b.X - sp / 2, b.Y - sp / 2, sp, sp), add);
        }
        // the shock wave
        if (tt < 5) {
            float rr = pr * (1 + tt * 2.4f + tt * tt * .35f), k = Math.Clamp(1 - tt / 5, 0, 1);
            add.Color = new SKColor(255, 255, 255, (byte)(k * k * 255));
            float s2 = rr * 2 / (art.Shock.Width * .9f);
            c.Save(); c.Translate(b.X, b.Y); c.Scale(1, .35f + .1f * MathF.Sin(b.Img)); c.RotateRadians(.3f); c.Scale(s2);
            c.DrawImage(art.Shock, -art.Shock.Width / 2f, -art.Shock.Height / 2f, add);
            c.Restore();
        }
    }
    static void Place(SKCanvas c, SKImage img, float x, float y, float scale, float rot, SKPaint p) {
        c.Save(); c.Translate(x, y); c.RotateRadians(rot); c.Scale(scale);
        c.DrawImage(img, -img.Width / 2f, -img.Height / 2f, p);
        c.Restore();
    }
}
