using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Rhyolite's colour picker (theme colours, the UI Builder, colour pickers in loaded UIs): a saturation / brightness
/// square and a hue bar drawn with gradients (nothing re-rendered per pixel), a hex box, the old and new colour side
/// by side, presets and recent colours. While dragging, `live` is called at most every `liveMs`; `done` once, with
/// the final colour, when the drag ends / a swatch or hex is picked / the picker closes.
public static class ColorPick {
    static MainWindow W => MainWindow.I!;
    static readonly string[] Presets = {
        "#ef4444", "#f97316", "#f59e0b", "#eab308", "#84cc16", "#22c55e", "#10b981", "#14b8a6",
        "#06b6d4", "#0ea5e9", "#3b82f6", "#6366f1", "#8b5cf6", "#a855f7", "#d946ef", "#ec4899",
        "#f43f5e", "#ffffff", "#d4d4d8", "#a1a1aa", "#52525b", "#27272a", "#18181b", "#000000",
    };
    static List<string> Recent() => (Data.Options["recentColors"] as JsonArray ?? new()).Select(x => x?.ToString() ?? "").Where(x => x.Length == 7).Take(8).ToList();
    static void Remember(Color c) {
        var hex = Hex(c); var l = Recent(); l.Remove(hex); l.Insert(0, hex);
        Data.Options["recentColors"] = new JsonArray(l.Take(8).Select(x => (JsonNode)x).ToArray()); Data.Save();
    }
    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    /// closed: after it's closed (redraw what it was opened from here, not in done: that would close it mid-use)
    public static void Show(Control anchor, Color start, Action<Color> live, Action<Color> done, int liveMs = 90, Action? closed = null) {
        var hsv = start.ToHsv();
        double h = hsv.H, s = hsv.S, v = hsv.V;
        Color cur = start, sentLive = start; DateTime lastLive = default; DispatcherTimer? trailing = null; bool finished = false;
        const double SW = 236, SH = 160, HueH = 14;

        // the square: the hue, white from the left, black from the bottom
        var hueFill = new Border { CornerRadius = new CornerRadius(10) };
        var white = new Border { CornerRadius = new CornerRadius(10), Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) } } };
        var black = new Border { CornerRadius = new CornerRadius(10), Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) } } };
        var ring = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2.5), BorderBrush = Brushes.White, IsHitTestVisible = false, BoxShadow = BoxShadows.Parse("0 0 3 0 #80000000") };
        var square = new Canvas { Width = SW, Height = SH, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Cross), ClipToBounds = false };
        foreach (var layer in new Control[] { hueFill, white, black }) { layer.Width = SW; layer.Height = SH; square.Children.Add(layer); }
        square.Children.Add(ring);

        // the hue bar
        var rainbow = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };
        for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(HsvColor.ToRgb(i * 60 % 360, 1, 1), i / 6.0));
        var hueBar = new Border { Width = SW, Height = HueH, CornerRadius = new CornerRadius(HueH / 2), Background = rainbow };
        var hueKnob = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2.5), BorderBrush = Brushes.White, IsHitTestVisible = false, BoxShadow = BoxShadows.Parse("0 0 3 0 #80000000") };
        var hueCanvas = new Canvas { Width = SW, Height = 18, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        Canvas.SetTop(hueBar, (18 - HueH) / 2); hueCanvas.Children.Add(hueBar); hueCanvas.Children.Add(hueKnob);

        // old / new and the hex
        var oldSw = new Border { Width = 34, Height = 30, CornerRadius = new CornerRadius(8, 0, 0, 8), Background = new SolidColorBrush(start) };
        var newSw = new Border { Width = 34, Height = 30, CornerRadius = new CornerRadius(0, 8, 8, 0) };
        ToolTip.SetTip(oldSw, "Before (click to go back to it)");
        var hex = new TextBox { Width = 96, Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono"), MaxLength = 7 };
        bool typing = false;

        void Draw(bool fromHex = false) {
            cur = HsvColor.ToRgb(h, s, v);
            hueFill.Background = new SolidColorBrush(HsvColor.ToRgb(h, 1, 1));
            Canvas.SetLeft(ring, s * SW - 8); Canvas.SetTop(ring, (1 - v) * SH - 8);
            ring.Background = new SolidColorBrush(cur);
            Canvas.SetLeft(hueKnob, Math.Clamp(h / 360 * SW - 9, -2, SW - 16));
            hueKnob.Background = new SolidColorBrush(HsvColor.ToRgb(h, 1, 1));
            newSw.Background = new SolidColorBrush(cur);
            if (!fromHex) { typing = true; hex.Text = Hex(cur); typing = false; }
        }
        void Live() {
            if (cur == sentLive) return;
            var since = (DateTime.UtcNow - lastLive).TotalMilliseconds;
            trailing?.Stop();
            if (since >= liveMs) { lastLive = DateTime.UtcNow; sentLive = cur; live(cur); }
            else trailing = DispatcherTimer.RunOnce(() => { lastLive = DateTime.UtcNow; sentLive = cur; live(cur); }, TimeSpan.FromMilliseconds(liveMs - since)) as DispatcherTimer;
        }
        void Commit() { trailing?.Stop(); if (cur != sentLive) { sentLive = cur; live(cur); } done(cur); Remember(cur); }
        void Set(Color c, bool commit) { var x = c.ToHsv(); if (x.S > 0.001 && x.V > 0.001) h = x.H; s = x.S; v = x.V; Draw(); if (commit) Commit(); else Live(); }

        // dragging (the pointer is captured, so it keeps going outside the square)
        bool dragSq = false, dragHue = false;
        void Sq(Point p) { s = Math.Clamp(p.X / SW, 0, 1); v = 1 - Math.Clamp(p.Y / SH, 0, 1); Draw(); Live(); }
        void Hu(Point p) { h = Math.Clamp(p.X / SW, 0, 1) * 359.9; Draw(); Live(); }
        square.PointerPressed += (_, e) => { dragSq = true; e.Pointer.Capture(square); Sq(e.GetPosition(square)); e.Handled = true; };
        square.PointerMoved += (_, e) => { if (dragSq) Sq(e.GetPosition(square)); };
        square.PointerReleased += (_, e) => { if (!dragSq) return; dragSq = false; e.Pointer.Capture(null); Commit(); };
        hueCanvas.PointerPressed += (_, e) => { dragHue = true; e.Pointer.Capture(hueCanvas); Hu(e.GetPosition(hueCanvas)); e.Handled = true; };
        hueCanvas.PointerMoved += (_, e) => { if (dragHue) Hu(e.GetPosition(hueCanvas)); };
        hueCanvas.PointerReleased += (_, e) => { if (!dragHue) return; dragHue = false; e.Pointer.Capture(null); Commit(); };
        hex.TextChanged += (_, _) => {
            if (typing) return;
            var t = (hex.Text ?? "").Trim(); if (!t.StartsWith('#')) t = "#" + t;
            if (t.Length == 7 && Color.TryParse(t, out var c)) { var x = c.ToHsv(); if (x.S > 0.001 && x.V > 0.001) h = x.H; s = x.S; v = x.V; Draw(fromHex: true); Live(); }
        };
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        oldSw.Hand(); oldSw.Click(() => Set(start, true));

        // presets and recent ones
        Control Swatches(IEnumerable<string> list) {
            var w = new WrapPanel { Width = SW + 4 };
            foreach (var x in list) {
                if (!Color.TryParse(x, out var c)) continue;
                var b = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush(c), BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand) };
                b.Edge("Out"); ToolTip.SetTip(b, x);
                b.Click(() => Set(c, true));
                w.Children.Add(b);
            }
            return w;
        }
        var recent = Recent();
        var col = U.V(10,
            square, hueCanvas,
            U.Row(8, U.H(0, oldSw, newSw), new Panel().Star(), U.T("HEX", 11, .5), hex),
            Swatches(Presets),
            recent.Count > 0 ? U.V(4, U.T("Recent", 11, .5), Swatches(recent)) : null);
        Draw();
        var pop = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, IsLightDismissEnabled = true, Child = U.Box(col, "BgSolid", "Out", 14, 12) };
        pop.Closed += (_, _) => { if (!finished) { finished = true; if (cur != sentLive) Commit(); } closed?.Invoke(); };
        W.Overlay(pop);
    }
}
