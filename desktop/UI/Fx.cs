using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Theme effects behind the app: Synthesiser (spectrum bars that move with what's playing) and SirMeme
/// (the picture, big and faint, with small ones floating up).
public static class Fx {
    /// how often a background animation draws: smooth while you're using Rhyolite, a few times a second while it's
    /// behind other windows, and hardly at all when minimised (a full-window redraw 30 times a second kept laptops,
    /// Macs especially, warm even with Rhyolite in the background)
    /// App settings > Performance (on unless switched off)
    /// background effects stop while Settings covers them (they made Settings stutter)
    public static bool Paused;
    public static bool SlowWhenUnfocused {
        get => Core.Data.Options["fxSlowUnfocused"] is not System.Text.Json.Nodes.JsonValue v || !v.TryGetValue<bool>(out var b) || b;
        set { Core.Data.Options["fxSlowUnfocused"] = value; Core.Data.Save(); }
    }
    public static TimeSpan Frame(Window w, int activeMs = 33) {
        if (w.WindowState == WindowState.Minimized || !w.IsVisible) return TimeSpan.FromMilliseconds(1000);
        if (!w.IsActive && SlowWhenUnfocused) return TimeSpan.FromMilliseconds(OperatingSystem.IsMacOS() ? 200 : 125);
        return TimeSpan.FromMilliseconds(OperatingSystem.IsMacOS() ? Math.Max(activeMs, 40) : activeMs);
    }
    public static readonly Panel Layer = new() { IsHitTestVisible = false, ClipToBounds = true };
    static string? kind;
    static SynthView? synth;
    static StickmanView? stickman;

    public static void Apply(string? fx, Window w) {
        if (fx == kind) return;
        kind = fx;
        synth?.Stop(); synth = null;
        stickman?.Stop(); stickman = null;
        Layer.Children.Clear();
        if (fx == "synth") {
            w.Background = new RadialGradientBrush {
                Center = new RelativePoint(.5, 1.1, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.5, 1.1, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(1.2, RelativeUnit.Relative), RadiusY = new RelativeScalar(.9, RelativeUnit.Relative),
                GradientStops = { new(Color.Parse("#2a0f52"), 0), new(Color.Parse("#120828"), .45), new(Color.Parse("#05030c"), 1) } };
            synth = new SynthView(w); Layer.Children.Add(synth);
        } else if (fx == "sirmeme") {
            w.Background = Brushes.Black;
            Layer.Children.Add(new SirMemeView(w));
        } else if (fx == "christmas") {
            // a deep pine night, warmer towards the top where the lights hang
            w.Background = new RadialGradientBrush {
                Center = new RelativePoint(.5, -.15, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.5, -.15, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(1.1, RelativeUnit.Relative), RadiusY = new RelativeScalar(1.15, RelativeUnit.Relative),
                GradientStops = { new(Color.Parse("#2a1418"), 0), new(Color.Parse("#0d2318"), .38), new(Color.Parse("#061009"), .75), new(Color.Parse("#030805"), 1) } };
            Layer.Children.Add(new ChristmasView(w));
        } else if (fx == "newyear") {
            // midnight: deep blue at the top, almost black at the bottom, a purple haze in between
            w.Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new(Color.Parse("#0b1033"), 0), new(Color.Parse("#140b2e"), .55), new(Color.Parse("#05040d"), 1) } };
            Layer.Children.Add(new NewYearView(w));
        } else if (fx == "space") {
            w.Background = Brushes.Black;
            Layer.Children.Add(new SpaceView(w));
        } else if (fx == "stickman") {
            w.Background = Brushes.Black;
            stickman = new StickmanView(w); Layer.Children.Add(stickman);
        } else w.Bind(Window.BackgroundProperty, U.Res("Bg"));
    }
}

/// spectrum bars, mirrored (deep notes in the middle), over a synthwave floor grid and a glow that pulses with the bass
sealed class SynthView : Control {
    const int N = Audio.Bands;
    readonly float[] level = new float[N], peak = new float[N], peakHold = new float[N];
    double bass, scroll, t;
    DateTime last = DateTime.UtcNow;
    readonly DispatcherTimer timer;
    readonly Window win;
    bool listening;
    public SynthView(Window w) {
        win = w;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        timer.Start();
    }
    public void Stop() { timer.Stop(); if (listening) { Audio.Stop(); listening = false; } }

    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        timer.Interval = Fx.Frame(win, 16);
        // minimised: stop reading the sound until it's back
        bool hidden = win.WindowState == WindowState.Minimized || !win.IsVisible;
        if (hidden) { if (listening) { Audio.Stop(); listening = false; } return; }
        if (!listening) { Audio.Start(); listening = true; }
        var now = DateTime.UtcNow; double dt = Math.Min(.05, (now - last).TotalSeconds); last = now; t += dt;
        var target = Audio.Latest;
        bool live = (now - Audio.LatestAt).TotalMilliseconds < 400 && target.Any(v => v > 5);
        // levels: rise fast, fall smoothly; gentle breathing when nothing is playing
        for (int i = 0; i < N; i++) {
            double idle = .05 + .035 * (Math.Sin(t * 1.3 + i * .42) + 1) + .02 * Math.Sin(t * 2.7 - i * .9);
            double want = live ? Math.Max(target[i] / 255.0, .015) : idle;
            level[i] += (float)((want - level[i]) * (want > level[i] ? Math.Min(1, dt * 22) : Math.Min(1, dt * 7)));
            if (level[i] >= peak[i]) { peak[i] = level[i]; peakHold[i] = .25f; }
            else if ((peakHold[i] -= (float)dt) <= 0) peak[i] = (float)Math.Max(level[i], peak[i] - dt * .9);
        }
        bass += ((level[0] + level[1] + level[2] + level[3]) / 4 - bass) * Math.Min(1, dt * 10);
        scroll = (scroll + dt * (.35 + bass * 1.4)) % 1;
        InvalidateVisual();
    }

    static readonly IBrush Grad = Brushes.White;
    public override void Render(DrawingContext ctx) {
        double w = Bounds.Width, h = Bounds.Height; if (w < 10 || h < 10) return;
        double b = bass;
        // horizon glow that pulses with the bass
        double rad = Math.Max(w, h) * (.55 + b * .25);
        ctx.FillRectangle(new RadialGradientBrush {
            Center = new RelativePoint(w / 2, h, RelativeUnit.Absolute), GradientOrigin = new RelativePoint(w / 2, h, RelativeUnit.Absolute),
            RadiusX = new RelativeScalar(rad, RelativeUnit.Absolute), RadiusY = new RelativeScalar(rad, RelativeUnit.Absolute),
            GradientStops = { new(Color.FromArgb((byte)((.2 + b * .35) * 255), 190, 70, 255), 0), new(Color.FromArgb((byte)((.08 + b * .12) * 255), 70, 40, 200), .5), new(Colors.Transparent, 1) } }, new Rect(0, 0, w, h));
        // floor grid, scrolling towards you
        double hz = h * .6;
        var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)((.07 + b * .12) * 255), 120, 200, 255)), 1);
        for (int k = 0; k < 14; k++) { double z = (k + scroll) / 14, y = hz + (h - hz) * z * z; ctx.DrawLine(pen, new Point(0, y), new Point(w, y)); }
        for (int k = -12; k <= 12; k++) ctx.DrawLine(pen, new Point(w / 2 + k * w * .012, hz), new Point(w / 2 + k * w * .16, h));

        // bars (whole pixels, so the caps sit exactly on their bars)
        double baseY = h, maxH = h * .56;
        int count = N * 2; double slot = w / count; double bw = Math.Max(2, Math.Round(slot * .72));
        var grad = new LinearGradientBrush { StartPoint = new RelativePoint(0, baseY, RelativeUnit.Absolute), EndPoint = new RelativePoint(0, baseY - maxH, RelativeUnit.Absolute),
            GradientStops = { new(Color.Parse("#2fe6ff"), 0), new(Color.Parse("#8a5bff"), .45), new(Color.Parse("#e04bff"), .8), new(Color.Parse("#ff5fb4"), 1) } };
        var glow = new LinearGradientBrush { StartPoint = new RelativePoint(0, baseY, RelativeUnit.Absolute), EndPoint = new RelativePoint(0, baseY - maxH, RelativeUnit.Absolute),
            GradientStops = { new(Color.FromArgb(46, 47, 230, 255), 0), new(Color.FromArgb(26, 224, 75, 255), 1) } };
        var bars = new (double x, double bh, double ph)[count];
        for (int j = 0; j < count; j++) {
            int i = j < N ? N - 1 - j : j - N;
            bars[j] = (Math.Round(j * slot + (slot - bw) / 2), Math.Max(3, Math.Round(level[i] * maxH)), Math.Round(peak[i] * maxH));
        }
        var gg = new StreamGeometry();
        using (var c = gg.Open()) foreach (var (x, bh, _) in bars) RoundTop(c, x - Math.Round(bw * .3), baseY - bh - 5, bw + Math.Round(bw * .6), bh + 5, bw);
        ctx.DrawGeometry(glow, null, gg);
        var bg = new StreamGeometry();
        using (var c = bg.Open()) foreach (var (x, bh, _) in bars) RoundTop(c, x, baseY - bh, bw, bh, bw / 2);
        ctx.DrawGeometry(grad, null, bg);
    }
    static void RoundTop(StreamGeometryContext c, double x, double y, double bw, double bh, double r) {
        r = Math.Min(r, Math.Min(bw / 2, bh));
        c.BeginFigure(new Point(x, y + bh), true);
        c.LineTo(new Point(x, y + r)); c.QuadraticBezierTo(new Point(x, y), new Point(x + r, y));
        c.LineTo(new Point(x + bw - r, y)); c.QuadraticBezierTo(new Point(x + bw, y), new Point(x + bw, y + r));
        c.LineTo(new Point(x + bw, y + bh)); c.EndFigure(true);
    }
}

/// SirMeme: the picture big and faint in the middle, with small ones floating up
sealed class SirMemeView : Canvas {
    readonly Image big;
    readonly List<(Image img, double left, double width, double dur, double delay)> floats = new();
    readonly DispatcherTimer timer;
    readonly DateTime start = DateTime.UtcNow;
    public SirMemeView(Window win) {
        var bmp = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/sirmeme.png")));
        big = new Image { Source = bmp, Opacity = .16 }; Children.Add(big);
        var rnd = new Random();
        for (int i = 0; i < 14; i++) {
            double w = 34 + rnd.NextDouble() * 40;
            var img = new Image { Source = bmp, Width = w, Opacity = 0, RenderTransformOrigin = RelativePoint.Center };
            floats.Add((img, rnd.NextDouble() * .96, w, 10 + rnd.NextDouble() * 9, rnd.NextDouble() * 18));
            Children.Add(img);
        }
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => { timer!.Interval = Fx.Frame(win); if (win.WindowState != WindowState.Minimized) Tick(); });
        timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        AttachedToVisualTree += (_, _) => timer.Start();
    }
    static double Lerp(double a, double b, double f) => a + (b - a) * f;
    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        double W = Bounds.Width, H = Bounds.Height; if (W < 10) return;
        double bw = Math.Min(W * .58, 640); big.Width = bw;
        double bh = big.Source is Bitmap b ? bw * b.PixelSize.Height / b.PixelSize.Width : bw;
        SetLeft(big, (W - bw) / 2); SetTop(big, (H - bh) / 2);
        double now = (DateTime.UtcNow - start).TotalSeconds;
        foreach (var (img, left, width, dur, delay) in floats) {
            double p = ((now + delay) % dur) / dur; // 0..1 through the float
            // translate / rotate keyframes at 0, 50, 100%; opacity at 0, 12, 88, 100%
            double tx, ty, rot;
            if (p < .5) { double f = p / .5; tx = Lerp(0, 22, f); ty = Lerp(0, -.55 * H, f); rot = Lerp(-8, 8, f); }
            else { double f = (p - .5) / .5; tx = Lerp(22, -12, f); ty = Lerp(-.55 * H, -1.15 * H, f); rot = Lerp(8, -6, f); }
            double op = p < .12 ? Lerp(0, .55, p / .12) : p < .88 ? Lerp(.55, .4, (p - .12) / .76) : Lerp(.4, 0, (p - .88) / .12);
            img.Opacity = op;
            double ih = img.Source is Bitmap bb ? width * bb.PixelSize.Height / bb.PixelSize.Width : width;
            SetLeft(img, left * W); SetTop(img, H + 70 - ih);
            if (img.RenderTransform is TransformGroup { Children: [RotateTransform r, TranslateTransform t] }) { r.Angle = rot; t.X = tx; t.Y = ty; }
            else img.RenderTransform = new TransformGroup { Children = { new RotateTransform(rot), new TranslateTransform(tx, ty) } };
        }
    }
}

/// Christmas: snow drifting down (near flakes bigger, faster and brighter than far ones), a string of
/// fairy lights hanging across the top that twinkle, and a soft drift of snow along the bottom
sealed class ChristmasView : Control {
    readonly Window win;
    readonly DispatcherTimer timer;
    readonly Random rnd = new();
    struct Flake { public double X, Y, R, Speed, Sway, Phase, Alpha; }
    readonly List<Flake> flakes = new();
    static readonly Color[] bulbs = { Color.Parse("#ff3b52"), Color.Parse("#ffd166"), Color.Parse("#3ddc84"), Color.Parse("#5aa9ff"), Color.Parse("#ff8a3d") };
    double t; DateTime last = DateTime.UtcNow;
    public ChristmasView(Window w) {
        win = w; IsHitTestVisible = false;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick());
        timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        AttachedToVisualTree += (_, _) => timer.Start();
    }
    Flake New(double W, double H, bool anywhere) {
        double depth = rnd.NextDouble(); // 0 far .. 1 near
        return new Flake {
            X = rnd.NextDouble() * W, Y = anywhere ? rnd.NextDouble() * H : -10 - rnd.NextDouble() * 40,
            R = .8 + depth * depth * 2.6, Speed = 14 + depth * 46, Sway = 6 + depth * 18, Phase = rnd.NextDouble() * Math.PI * 2,
            Alpha = .35 + depth * .6,
        };
    }
    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        using var _perf = Rhyolite.Core.Perf.Of("ui: christmas effect");
        timer.Interval = Fx.Frame(win, 33);
        if (win.WindowState == WindowState.Minimized || !win.IsVisible) return;
        var now = DateTime.UtcNow; double dt = Math.Min(.06, (now - last).TotalSeconds); last = now; t += dt;
        double W = Bounds.Width, H = Bounds.Height; if (W < 10) return;
        int want = (int)Math.Clamp(W * H / 9000, 60, 260);
        while (flakes.Count < want) flakes.Add(New(W, H, true));
        if (flakes.Count > want) flakes.RemoveRange(want, flakes.Count - want);
        for (int i = 0; i < flakes.Count; i++) {
            var f = flakes[i];
            f.Y += f.Speed * dt; f.Phase += dt * (.6 + f.R * .15);
            if (f.Y > H + 6) f = New(W, H, false);
            flakes[i] = f;
        }
        InvalidateVisual();
    }
    // white at 32 levels of see-through, made once (a new brush for every flake, 30 times a second, kept the app busy)
    static readonly IBrush[] snowBrush = Enumerable.Range(0, 32).Select(i => (IBrush)new SolidColorBrush(Color.FromArgb((byte)(i * 255 / 31), 255, 255, 255)).ToImmutable()).ToArray();
    // the lights' brushes, made once (new ones every frame for every bulb kept the computer busy)
    static readonly IBrush[] glowBrush = bulbs.Select(c => (IBrush)new RadialGradientBrush { GradientStops = { new(Color.FromArgb(170, c.R, c.G, c.B), 0), new(Color.FromArgb(0, c.R, c.G, c.B), 1) } }.ToImmutable()).ToArray();
    static readonly IBrush[] bulbBrush = bulbs.Select(c => (IBrush)new SolidColorBrush(c).ToImmutable()).ToArray();
    static readonly IBrush shine = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)).ToImmutable(), cap = new SolidColorBrush(Color.Parse("#2b3a30")).ToImmutable();
    static readonly IPen wirePen = new Pen(new SolidColorBrush(Color.FromArgb(150, 30, 45, 35)).ToImmutable(), 1.4).ToImmutable();
    static readonly IBrush driftBrush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new(Color.FromArgb(60, 255, 255, 255), 0), new(Color.FromArgb(20, 220, 235, 255), 1) } }.ToImmutable();
    public override void Render(DrawingContext dc) {
        using var _perf = Rhyolite.Core.Perf.Of("ui: christmas draw");
        double W = Bounds.Width, H = Bounds.Height; if (W < 10) return;
        // snow
        foreach (var f in flakes) {
            double x = f.X + Math.Sin(f.Phase) * f.Sway;
            dc.DrawEllipse(snowBrush[Math.Clamp((int)(f.Alpha * 31), 0, 31)], null, new Point(x, f.Y), f.R, f.R);
        }
        // a soft drift along the bottom
        var drift = new StreamGeometry();
        using (var g = drift.Open()) {
            g.BeginFigure(new Point(0, H), true);
            for (double x = 0; x <= W + 20; x += 20) g.LineTo(new Point(x, H - 10 - 6 * Math.Sin(x / 90) - 4 * Math.Sin(x / 37 + 1)));
            g.LineTo(new Point(W, H)); g.EndFigure(true);
        }
        dc.DrawGeometry(driftBrush, null, drift);
        // fairy lights: a wire dipping between hooks, a bulb every so often
        double span = Math.Clamp(W / 5, 160, 320), sag = 24, top = -2;
        var wire = wirePen;
        int idx = 0;
        for (double x0 = -span / 2; x0 < W + span; x0 += span) {
            Point P(double u) => new(x0 + u * span, top + sag * 4 * u * (1 - u));
            var seg = new StreamGeometry();
            using (var g = seg.Open()) { g.BeginFigure(P(0), false); for (int k = 1; k <= 16; k++) g.LineTo(P(k / 16.0)); g.EndFigure(false); }
            dc.DrawGeometry(null, wire, seg);
            for (int k = 1; k <= 5; k++) {
                var at = P(k / 6.0); var c = bulbs[idx % bulbs.Length]; idx++;
                double tw = .55 + .45 * Math.Sin(t * (1.3 + (idx % 3) * .4) + idx * 1.7); // twinkle
                int bi = (idx - 1) % bulbs.Length;
                using (dc.PushOpacity(tw)) {
                    dc.DrawEllipse(glowBrush[bi], null, new Point(at.X, at.Y + 8), 24, 24);
                    dc.DrawEllipse(shine, null, new Point(at.X - 1.3, at.Y + 6), 1.3, 1.8);
                }
                dc.DrawRectangle(cap, null, new Rect(at.X - 2, at.Y, 4, 3));
                using (dc.PushOpacity(.6 + .4 * tw)) dc.DrawEllipse(bulbBrush[bi], null, new Point(at.X, at.Y + 8), 4.4, 6);
            }
        }
    }
}

/// New Year: a midnight sky with twinkling stars, fireworks bursting (rockets with trails, bursts that fall and
/// fade, glitter), a little confetti, and a big glowing gold "2027" with a light that sweeps across it
sealed class NewYearView : Control {
    readonly Window win;
    readonly DispatcherTimer timer;
    readonly Random rnd = new();
    struct Star { public double X, Y, R, Phase, Speed; }
    struct Rocket { public double X, Y, Vx, Vy; public int Color; }
    struct Spark { public double X, Y, Vx, Vy, Life, Max, R; public int Color; public bool Glitter; }
    struct Conf { public double X, Y, Vy, Sway, Phase, Spin, Size; public int Color; }
    struct Flash { public double X, Y, Life; public int Color; }
    readonly List<Star> stars = new();
    readonly List<Rocket> rockets = new();
    readonly List<Spark> sparks = new();
    readonly List<Conf> confetti = new();
    readonly List<Flash> flashes = new();
    static readonly Color[] cols = { Color.Parse("#ffd166"), Color.Parse("#ff4d6d"), Color.Parse("#4dd0ff"), Color.Parse("#b388ff"), Color.Parse("#7cff8a"), Color.Parse("#ff9e3d"), Color.Parse("#ffffff") };
    // each colour at 32 levels of see-through, made once
    static readonly IBrush[][] brush = cols.Select(c => Enumerable.Range(0, 32).Select(i => (IBrush)new SolidColorBrush(Color.FromArgb((byte)(i * 255 / 31), c.R, c.G, c.B)).ToImmutable()).ToArray()).ToArray();
    static IBrush B(int c, double a) => brush[c][Math.Clamp((int)(a * 31), 0, 31)];
    double t, nextLaunch = .6; DateTime last = DateTime.UtcNow;
    Geometry? text; Size textFor; Rect textBox;

    public NewYearView(Window w) {
        win = w; IsHitTestVisible = false;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick());
        timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        AttachedToVisualTree += (_, _) => timer.Start();
    }

    void Launch(double W, double H) {
        double x = W * (.12 + rnd.NextDouble() * .76);
        double apex = H * (.12 + rnd.NextDouble() * .3);
        double vy = -Math.Sqrt(2 * 260 * (H - apex)); // reaches the apex under gravity 260
        rockets.Add(new Rocket { X = x, Y = H + 4, Vx = (rnd.NextDouble() - .5) * 40, Vy = vy, Color = rnd.Next(cols.Length) });
    }
    void Burst(Rocket r) {
        int n = 60 + rnd.Next(50);
        int c2 = rnd.NextDouble() < .35 ? rnd.Next(cols.Length) : r.Color; // some bursts have two colours
        double speed = 90 + rnd.NextDouble() * 70;
        bool ring = rnd.NextDouble() < .25;
        for (int i = 0; i < n; i++) {
            double a = i * Math.PI * 2 / n + rnd.NextDouble() * .08;
            double s = ring ? speed : speed * (.35 + Math.Sqrt(rnd.NextDouble()) * .65);
            double life = 1.3 + rnd.NextDouble() * .9;
            sparks.Add(new Spark { X = r.X, Y = r.Y, Vx = Math.Cos(a) * s, Vy = Math.Sin(a) * s, Life = life, Max = life, R = 1.4 + rnd.NextDouble() * 1.2, Color = i % 3 == 0 ? c2 : r.Color, Glitter = rnd.NextDouble() < .3 });
        }
        flashes.Add(new Flash { X = r.X, Y = r.Y, Life = .5, Color = r.Color });
    }

    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        timer.Interval = Fx.Frame(win, 33);
        if (win.WindowState == WindowState.Minimized || !win.IsVisible) return;
        var now = DateTime.UtcNow; double dt = Math.Min(.06, (now - last).TotalSeconds); last = now; t += dt;
        double W = Bounds.Width, H = Bounds.Height; if (W < 10) return;
        int wantStars = (int)Math.Clamp(W * H / 7000, 60, 300);
        while (stars.Count < wantStars) stars.Add(new Star { X = rnd.NextDouble() * W, Y = rnd.NextDouble() * H * .8, R = .4 + rnd.NextDouble() * 1.3, Phase = rnd.NextDouble() * 6.3, Speed = .6 + rnd.NextDouble() * 2 });
        if (stars.Count > wantStars) stars.RemoveRange(wantStars, stars.Count - wantStars);
        int wantConf = (int)Math.Clamp(W / 18, 24, 90);
        while (confetti.Count < wantConf) confetti.Add(NewConf(W, H, true));
        // fireworks
        nextLaunch -= dt;
        if (nextLaunch <= 0 && rockets.Count < 4) { Launch(W, H); if (rnd.NextDouble() < .3) Launch(W, H); nextLaunch = .7 + rnd.NextDouble() * 1.6; }
        for (int i = rockets.Count - 1; i >= 0; i--) {
            var r = rockets[i];
            r.Vy += 260 * dt; r.X += r.Vx * dt; r.Y += r.Vy * dt;
            // a trail of small sparks
            if (rnd.NextDouble() < .8) sparks.Add(new Spark { X = r.X, Y = r.Y, Vx = (rnd.NextDouble() - .5) * 14, Vy = 20 + rnd.NextDouble() * 20, Life = .45, Max = .45, R = 1.1, Color = 0 });
            if (r.Vy >= -10) { Burst(r); rockets.RemoveAt(i); } else rockets[i] = r;
        }
        for (int i = sparks.Count - 1; i >= 0; i--) {
            var s = sparks[i];
            s.Life -= dt;
            if (s.Life <= 0) { sparks.RemoveAt(i); continue; }
            s.Vx *= 1 - 1.4 * dt; s.Vy = s.Vy * (1 - 1.4 * dt) + 70 * dt;
            s.X += s.Vx * dt; s.Y += s.Vy * dt;
            sparks[i] = s;
        }
        if (sparks.Count > 1400) sparks.RemoveRange(0, sparks.Count - 1400);
        for (int i = flashes.Count - 1; i >= 0; i--) { var f = flashes[i]; f.Life -= dt; if (f.Life <= 0) flashes.RemoveAt(i); else flashes[i] = f; }
        for (int i = 0; i < confetti.Count; i++) {
            var c = confetti[i];
            c.Y += c.Vy * dt; c.Phase += dt * 1.7; c.Spin += dt * 4;
            if (c.Y > H + 10) c = NewConf(W, H, false);
            confetti[i] = c;
        }
        InvalidateVisual();
    }
    Conf NewConf(double W, double H, bool anywhere) => new() {
        X = rnd.NextDouble() * W, Y = anywhere ? rnd.NextDouble() * H : -10, Vy = 18 + rnd.NextDouble() * 26, Sway = 8 + rnd.NextDouble() * 16,
        Phase = rnd.NextDouble() * 6.3, Spin = rnd.NextDouble() * 6.3, Size = 2.5 + rnd.NextDouble() * 3, Color = rnd.Next(cols.Length - 1),
    };

    void BuildText(double W, double H) {
        if (text != null && textFor == new Size(W, H)) return;
        textFor = new Size(W, H);
        double size = Math.Clamp(Math.Min(W / 3.6, H / 2.4), 90, 300);
        var ft = new FormattedText("2027", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Black), size, Brushes.White);
        var origin = new Point((W - ft.Width) / 2, H * .30 - ft.Height / 2);
        text = ft.BuildGeometry(origin);
        textBox = new Rect(origin, new Size(ft.Width, ft.Height));
    }

    static readonly IPen[] glowPens = {
        new Pen(new SolidColorBrush(Color.FromArgb(14, 255, 200, 90)).ToImmutable(), 34, lineJoin: PenLineJoin.Round).ToImmutable(),
        new Pen(new SolidColorBrush(Color.FromArgb(24, 255, 205, 100)).ToImmutable(), 20, lineJoin: PenLineJoin.Round).ToImmutable(),
        new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 215, 120)).ToImmutable(), 9, lineJoin: PenLineJoin.Round).ToImmutable(),
    };

    public override void Render(DrawingContext dc) {
        double W = Bounds.Width, H = Bounds.Height; if (W < 10) return;
        // stars
        foreach (var s in stars) {
            double a = .25 + .75 * (.5 + .5 * Math.Sin(t * s.Speed + s.Phase));
            dc.DrawEllipse(B(6, a * .85), null, new Point(s.X, s.Y), s.R, s.R);
        }
        // bursts light the sky for a moment
        foreach (var f in flashes) {
            var c = cols[f.Color]; double a = f.Life / .5;
            var g = new RadialGradientBrush { GradientStops = { new(Color.FromArgb((byte)(60 * a), c.R, c.G, c.B), 0), new(Color.FromArgb(0, c.R, c.G, c.B), 1) } };
            dc.DrawEllipse(g, null, new Point(f.X, f.Y), 220, 220);
        }
        // 2027: a soft gold glow, the gold letters, and a light sweeping across every few seconds
        BuildText(W, H);
        if (text != null) {
            double pulse = .82 + .18 * Math.Sin(t * 1.3);
            using (dc.PushOpacity(.62 * pulse)) foreach (var p in glowPens) dc.DrawGeometry(null, p, text);
            double sweep = (t % 5.5) / 5.5 * 1.8 - .4; // -0.4 .. 1.4 across the word
            var fill = new LinearGradientBrush {
                StartPoint = new RelativePoint(textBox.Left, textBox.Top, RelativeUnit.Absolute), EndPoint = new RelativePoint(textBox.Right, textBox.Bottom, RelativeUnit.Absolute),
                GradientStops = {
                    new(Color.FromArgb(150, 255, 196, 77), 0), new(Color.FromArgb(150, 255, 224, 140), Math.Clamp(sweep - .12, 0, 1)),
                    new(Color.FromArgb(205, 255, 250, 225), Math.Clamp(sweep, 0, 1)), new(Color.FromArgb(150, 255, 214, 110), Math.Clamp(sweep + .12, 0, 1)), new(Color.FromArgb(150, 230, 150, 50), 1),
                },
            };
            dc.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 236, 180)), 1.2), text);
        }
        // rockets and sparks
        foreach (var r in rockets) dc.DrawEllipse(B(0, 1), null, new Point(r.X, r.Y), 2, 2);
        foreach (var s in sparks) {
            double life = s.Life / s.Max;
            double a = s.Glitter ? life * (Math.Sin(t * 40 + s.X) > 0 ? 1 : .25) : life;
            double rr = s.R * (.6 + .4 * life);
            if (life > .55 && s.Max > .5) dc.DrawEllipse(B(s.Color, a * .25), null, new Point(s.X, s.Y), rr * 3, rr * 3);
            dc.DrawEllipse(B(s.Color, a), null, new Point(s.X, s.Y), rr, rr);
        }
        // confetti: little turning pieces of paper
        foreach (var c in confetti) {
            double x = c.X + Math.Sin(c.Phase) * c.Sway, w = c.Size * Math.Abs(Math.Cos(c.Spin)) + .6;
            dc.DrawRectangle(B(c.Color, .55), null, new Rect(x - w / 2, c.Y - c.Size * .35, w, c.Size * .7));
        }
    }
}
