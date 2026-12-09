using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The loading screen's picture and animation: shown in its own window over Roblox (LoadingWindow), or drawn into
/// a WebClient's own window (WebClientCover).
public sealed class LoadingView : Panel {
    readonly Image bg = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    readonly Canvas dots = new();
    readonly Ellipse ring = new() { Width = 150, Height = 150, StrokeThickness = 4 };
    readonly Image logo = new() { Width = 84, Height = 84 };
    readonly Image icon = new() { Width = 56, Height = 56 };
    readonly TextBlock name = new() { FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock creator = new() { FontSize = 13, Opacity = .6, Foreground = Brushes.White };
    readonly StackPanel game;
    readonly TextBlock status = new() { FontSize = 15, Foreground = new SolidColorBrush(Color.Parse("#cfc8e8")), HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border fill = new() { CornerRadius = new CornerRadius(99), HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock pct = new() { FontSize = 12, Opacity = .5, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border[] steps = new Border[4];
    readonly Grid glow;
    readonly List<(Ellipse e, double x, double speed, double sway, double phase)> particles = new();
    readonly Color acc, acc2;
    double shown, t; string key = ""; DateTime outAt; string bgUrl = "", iconUrl = ""; bool customBg;


    readonly bool cover;
    /// cover: drawn off screen into a WebClient's window (no Skip button, no fades that need a window's clock, and
    /// the background blurred once instead of every frame)
    public LoadingView(bool withSkip = true, bool cover = false) {
        this.cover = cover;
        Background = Brushes.Black; ClipToBounds = true;
        var o = Data.Options; acc = Color.Parse(o.Str("theme") == "custom" && o["colors"] is System.Text.Json.Nodes.JsonObject c && c.Str("acc") != "" ? c.Str("acc") : o.Str("theme", "christmas") == "christmas" ? "#ff3b52" : "#7d55ff");
        acc2 = Color.FromRgb((byte)Math.Min(255, acc.R + 44), (byte)Math.Min(255, acc.G + 54), acc.B);
        // background: the game's picture, blurred, slowly drifting (or your own picture, as it is)
        if (o.Str("loadingBg") is { Length: > 0 } custom) try { var b64 = custom[(custom.IndexOf(',') + 1)..]; bg.Source = new Bitmap(new MemoryStream(Convert.FromBase64String(b64))); bg.Opacity = 1; customBg = true; } catch { }
        if (!customBg && !cover) bg.Effect = new BlurEffect { Radius = 26 };
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(customBg ? (byte)0 : (byte)148, 0, 0, 0)) };
        var shade = new Border { Background = new RadialGradientBrush { GradientStops = { new(Colors.Transparent, 0), new(Color.FromArgb(90, 0, 0, 0), .55), new(Color.FromArgb(205, 0, 0, 0), 1) } } };
        glow = new Grid { Width = 900, Height = 900, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -60, 0, 0),
            Background = new RadialGradientBrush { GradientStops = { new(Color.FromArgb(66, acc.R, acc.G, acc.B), 0), new(Colors.Transparent, .62) } } };
        var rnd = new Random();
        for (int i = 0; i < 30; i++) {
            double s = 3 + rnd.NextDouble() * 5;
            var e = new Ellipse { Width = s, Height = s, Fill = i % 3 == 0 ? Brushes.White : new SolidColorBrush(acc), Opacity = 0 };
            dots.Children.Add(e); particles.Add((e, rnd.NextDouble(), 1 / (9 + rnd.NextDouble() * 12), (rnd.NextDouble() - .5) * 120, rnd.NextDouble()));
        }
        // the logo with its spinning ring
        ring.Stroke = new ConicGradientBrush { GradientStops = { new(acc2, 0), new(acc, .3), new(Colors.Transparent, .62), new(Colors.Transparent, 1) } };
        ring.RenderTransformOrigin = RelativePoint.Center;
        logo.Source = U.LogoBitmap;
        var disc = new Border { Width = 122, Height = 122, CornerRadius = new CornerRadius(61), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.Parse("#2d2747")),
            Background = new RadialGradientBrush { GradientOrigin = new RelativePoint(.5, .35, RelativeUnit.Relative), Center = new RelativePoint(.5, .35, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#1d1a2b"), 0), new(Color.Parse("#0e0d15"), 1) } },
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 50, Color = Color.FromArgb(90, acc.R, acc.G, acc.B) }), Child = logo };
        logo.RenderTransformOrigin = RelativePoint.Center;
        var mark = new Grid { Width = 150, Height = 150, Children = { ring, disc } }; disc.HorizontalAlignment = HorizontalAlignment.Center; disc.VerticalAlignment = VerticalAlignment.Center;
        icon.Clip = new RectangleGeometry(new Rect(0, 0, 56, 56), 14, 14);
        game = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(0, 26, 0, 0), Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, Children = { icon, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, creator } } } };
        if (!cover) game.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(500) } };
        status.Margin = new Thickness(0, 22, 0, 0);
        fill.Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new(acc2, 0), new(acc, 1) } };
        fill.BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Color = acc });
        var bar = new Border { Width = 340, Height = 7, CornerRadius = new CornerRadius(99), Background = new SolidColorBrush(Color.FromArgb(23, 255, 255, 255)), ClipToBounds = true, Child = fill, Margin = new Thickness(0, 14, 0, 0) };
        pct.Margin = new Thickness(0, 8, 0, 0);
        var stepRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        string[] labels = ["Starting", "Joining", "Loading", "Ready"];
        for (int i = 0; i < 4; i++) { steps[i] = new Border { CornerRadius = new CornerRadius(99), Padding = new Thickness(10, 4), BorderThickness = new Thickness(1), Child = new TextBlock { Text = labels[i], FontSize = 11, Foreground = Brushes.White } }; stepRow.Children.Add(steps[i]); }
        var mid = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -50, 0, 0), MaxWidth = 560, Children = { mark, game, status, bar, pct, stepRow } };
        mark.HorizontalAlignment = HorizontalAlignment.Center; bar.HorizontalAlignment = HorizontalAlignment.Center;
        var brand = new TextBlock { Text = "R H Y O L I T E", FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = .35, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22) };
        var skip = new Border { Height = 30, Padding = new Thickness(14, 0), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), Background = new SolidColorBrush(Color.FromArgb(178, 20, 18, 30)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 18), Child = new TextBlock { Text = "Skip", FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#cfc8e8")), VerticalAlignment = VerticalAlignment.Center } };
        skip.PointerEntered += (_, _) => skip.BorderBrush = new SolidColorBrush(acc); skip.PointerExited += (_, _) => skip.BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
        skip.Click(Loading.Skip);
        foreach (var part in new Control[] { bg, dim, shade, glow, dots, mid, brand }) Children.Add(part);
        if (withSkip) Children.Add(skip);
        }

    /// the picture blurred once (a blur on every frame drawn off screen costs too much)
    static IImage Blurred(Bitmap src) {
        try {
            int w = Math.Min(src.PixelSize.Width, 640), h = Math.Max(1, src.PixelSize.Height * w / Math.Max(1, src.PixelSize.Width));
            var img = new Image { Source = src, Width = w, Height = h, Stretch = Stretch.Fill, Effect = new BlurEffect { Radius = 18 } };
            img.Measure(new Size(w, h)); img.Arrange(new Rect(0, 0, w, h));
            var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            rtb.Render(img);
            return rtb;
        } catch { return src; }
    }

    /// one frame of animation for this loading state (dt: seconds since the last one)
    public void Step(Loading.State? st, double dt) {
        var now = DateTime.UtcNow; t += dt;
        if (st != null) {
            var k = st.Since.ToString();
            if (k != key) { key = k; shown = 0; outAt = default; Opacity = 1; game.Opacity = 0; }
            if (RobloxWeb.PlaceInfo(st.Place) is { } g && g.Name != "") {
                name.Text = U.Clean(g.Name); creator.Text = g.Creator != "" ? "by " + U.Clean(g.Creator) : ""; game.Opacity = 1;
                if (g.Icon != "" && g.Icon != iconUrl) { iconUrl = g.Icon; RobloxWeb.Image(g.Icon).ContinueWith(x => { if (x.Result is { } b) Dispatcher.UIThread.Post(() => icon.Source = new Bitmap(new MemoryStream(b))); }); }
            }
            var thumb = Loading.Thumb(st.Place);
            if (!customBg && thumb != "" && thumb != bgUrl) { bgUrl = thumb; RobloxWeb.Image(thumb).ContinueWith(x => { if (x.Result is { } b) Dispatcher.UIThread.Post(() => { var bmp = new Bitmap(new MemoryStream(b)); bg.Source = cover ? Blurred(bmp) : bmp; bg.Opacity = 1; }); }); }
        }
        // progress: eases towards where each step is expected to be (it never goes back)
        double target = .06; string label = "Starting Roblox...";
        if (st != null) {
            double age = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (st.StepAt > 0 ? st.StepAt : st.Since)) / 1000.0;
            switch (st.Step) {
                case 0: target = .02 + (1 - Math.Exp(-age / 6)) * .12; label = "Starting Roblox..."; break;
                case 1: target = .15 + Math.Min(age / 10, 1) * .17; label = "Joining the server..."; break;
                case 2: target = .34 + (1 - Math.Exp(-age / 9)) * .6; label = "Loading the game..."; break;
                default: target = 1; label = st.Stage == "Ready" ? "Ready" : st.Stage; break;
            }
            for (int i = 0; i < 4; i++) {
                bool on = st.Step == i || (i == 3 && st.Step == 3), done = st.Step > i;
                steps[i].Opacity = on ? 1 : done ? .8 : .45;
                steps[i].BorderBrush = new SolidColorBrush(on ? acc : Color.FromArgb(20, 255, 255, 255));
                steps[i].Background = new SolidColorBrush(on ? Color.FromArgb(36, acc.R, acc.G, acc.B) : Color.FromArgb(15, 255, 255, 255));
                ((TextBlock)steps[i].Child!).Foreground = on ? new SolidColorBrush(acc2) : Brushes.White;
            }
            if (st.Step == 3 && outAt == default) outAt = now;
        }
        shown += (Math.Max(target, shown) - shown) * Math.Min(dt * (target >= 1 ? 8 : 2.5), 1);
        fill.Width = 340 * shown; pct.Text = Math.Round(shown * 100) + "%"; status.Text = label;
        if (outAt != default) Opacity = Math.Max(0, 1 - (now - outAt).TotalMilliseconds / 700);
        // the moving parts
        ring.RenderTransform = new RotateTransform(t * 360 / 1.15);
        logo.RenderTransform = new ScaleTransform(1 + .03 * (1 - Math.Cos(t * Math.PI * 2 / 2.4)), 1 + .03 * (1 - Math.Cos(t * Math.PI * 2 / 2.4)));
        double pulse = .5 - .5 * Math.Cos(t * Math.PI * 2 / 5); glow.RenderTransform = new ScaleTransform(1 + .08 * pulse, 1 + .08 * pulse); glow.Opacity = 1 - .25 * pulse;
        if (!customBg) { double d = .5 - .5 * Math.Cos(t * Math.PI / 26); bg.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1.04 + .1 * d, 1.04 + .1 * d), new TranslateTransform(-Bounds.Width * .015 * d, -Bounds.Height * .01 * d) } }; }
        for (int i = 0; i < particles.Count; i++) {
            var (e, x, speed, sway, phase) = particles[i];
            double p = (phase + t * speed) % 1;
            Canvas.SetLeft(e, x * Bounds.Width + sway * p); Canvas.SetTop(e, Bounds.Height + 12 - p * Bounds.Height * 1.1);
            e.Opacity = p < .1 ? p / .1 * .55 : p > .9 ? (1 - p) / .1 * .45 : .55 - .1 * (p - .1) / .8;
        }
    }

}

/// The loading screen: a window of its own laid exactly over Roblox's while a game loads.
public sealed class LoadingWindow : Window {
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Pt p);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern bool SystemParametersInfoW(uint a, uint b, out Win32.Rect r, uint c);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Win32.Rect r, int size);
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }

    public static LoadingWindow? I;
    readonly LoadingView view = new();
    readonly DispatcherTimer frame;
    IntPtr owner; bool placed; DateTime unjoinedAt;
    DateTime last = DateTime.UtcNow;

    public LoadingWindow() {
        Title = "Rhyolite Loading"; SystemDecorations = SystemDecorations.None; ShowInTaskbar = false; CanResize = false;
        Background = Brushes.Black; Width = 960; Height = 540; FontFamily = FontFamily.Default;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png")));
        Content = view;
        frame = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => {
            var now = DateTime.UtcNow; double dt = Math.Min((now - last).TotalSeconds, .2); last = now;
            view.Step(Loading.Current.st, dt);
            Opacity = view.Opacity; view.Opacity = 1; // (the window fades, not the picture inside it as well)
        });
        frame.Start();
        Closed += (_, _) => frame.Stop();
        Opened += (_, _) => { if (TryGetPlatformHandle() is { } h) Handle = h.Handle; };
    }
    public IntPtr Handle { get; private set; }

    /* ---------- placing it over Roblox's window (Windows) ---------- */
    public void Place(uint pid) {
        if (!OperatingSystem.IsWindows() || Handle == IntPtr.Zero) return;
        var target = pid != 0 ? Win32.RobloxWindow(pid) : IntPtr.Zero;
        if (target != owner) {
            SetWindowLongPtrW(Handle, -8, target); // owned by Roblox's window: always just above it
            owner = target;
            // being owned joins this window's thread (the app's own) to Roblox's input: a Roblox that stopped answering
            // while it loaded froze the whole app. Un-joined straight away, and kept that way below
            Docking.UnjoinWindows(target, Handle); unjoinedAt = DateTime.UtcNow;
            // (not moving the owner along with it: that would wait on Roblox)
            if (target != IntPtr.Zero) SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
            else if (!placed) SetForegroundWindow(Handle); // Roblox isn't open yet: it can come to the front
            placed = true;
        }
        if (target != IntPtr.Zero && (DateTime.UtcNow - unjoinedAt).TotalSeconds > 2) { Docking.UnjoinWindows(target, Handle); unjoinedAt = DateTime.UtcNow; }
        int x, y, w, h;
        if (target == IntPtr.Zero) {
            SystemParametersInfoW(0x30, 0, out var work, 0);
            int ww = Math.Max(1280, work.R - work.L), wh = Math.Max(720, work.B - work.T);
            w = ww * 3 / 4; h = w * 9 / 16; if (h > wh * 3 / 4) { h = wh * 3 / 4; w = h * 16 / 9; }
            x = work.L + (ww - w) / 2; y = work.T + (wh - h) / 2;
        } else {
            if (Win32.IsIconic(target)) return;
            bool caption = (GetWindowLongW(target, -16) & 0x00C00000) == 0x00C00000;
            if (caption && DwmGetWindowAttribute(target, 9, out var vr, 16) == 0) { x = vr.L; y = vr.T; w = vr.R - vr.L; h = vr.B - vr.T; } // the whole window (with its title bar)
            else { GetClientRect(target, out var cr); var p = new Pt(); ClientToScreen(target, ref p); x = p.X; y = p.Y; w = cr.R - cr.L; h = cr.B - cr.T; }
            if (w < 50 || h < 50) return;
        }
        SetWindowPos(Handle, IntPtr.Zero, x, y, w, h, 0x4 | 0x10 | 0x200);
    }

    /// shown / followed / hidden from the loading loop
    public static void Hook() {
        bool following = false; uint want = 0;
        Loading.Show = pid => Dispatcher.UIThread.Post(() => {
            want = pid;
            if (I == null) { I = new LoadingWindow(); I.Closed += (_, _) => { if (I != null) Loading.Skip(); I = null; }; I.ShowActivated = false; I.Show(); }
            if (!following) {
                following = true;
                DispatcherTimer.Run(() => { if (I == null) { following = false; return false; } I.Place(want); return true; }, TimeSpan.FromMilliseconds(30));
            }
        });
        Loading.Hide = () => Dispatcher.UIThread.Post(() => { if (I != null) { var w = I; I = null; w.Close(); } });
    }
}
