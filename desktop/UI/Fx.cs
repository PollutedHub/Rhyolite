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
    public static readonly Panel Layer = new() { IsHitTestVisible = false, ClipToBounds = true };
    static string? kind;
    static SynthView? synth;

    public static void Apply(string? fx, Window w) {
        if (fx == kind) return;
        kind = fx;
        synth?.Stop(); synth = null;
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
        // peak caps: small pills in the bar's colour, just above it, fading as they fall onto it
        foreach (var (x, bh, ph) in bars) {
            double lift = ph - bh; if (lift < 2) continue;
            double a = Math.Min(1, lift / 18);
            using (ctx.PushOpacity(.35 + .6 * a)) ctx.DrawRectangle(grad, null, new RoundedRect(new Rect(x, baseY - ph - 4, bw, 3), 1.5));
        }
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
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => { if (win.WindowState != WindowState.Minimized) Tick(); });
        timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        AttachedToVisualTree += (_, _) => timer.Start();
    }
    static double Lerp(double a, double b, double f) => a + (b - a) * f;
    void Tick() {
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
