using Avalonia.VisualTree;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
namespace Rhyolite.UI;

/// Building blocks in the app's look (the web version's CSS classes as functions).
public static class U {
    public static IObservable<object?> Res(string key) => Application.Current!.GetResourceObservable(key);
    public static T Bg<T>(this T c, string key) where T : Control { c.Bind(c is Border ? Border.BackgroundProperty : c is Panel ? Panel.BackgroundProperty : TemplatedControl.BackgroundProperty, Res(key)); return c; }
    public static T Fg<T>(this T c, string key) where T : Control { c.Bind(c is TextBlock ? TextBlock.ForegroundProperty : TemplatedControl.ForegroundProperty, Res(key)); return c; }
    public static Border Edge(this Border b, string key) { b.Bind(Border.BorderBrushProperty, Res(key)); return b; }
    public static T Tip<T>(this T c, string? tip) where T : Control { if (!string.IsNullOrEmpty(tip)) ToolTip.SetTip(c, tip); return c; }
    public static T Hand<T>(this T c) where T : InputElement { c.Cursor = new Cursor(StandardCursorType.Hand); return c; }
    public static T Margin<T>(this T c, double l, double t, double r, double b) where T : Layoutable { c.Margin = new Thickness(l, t, r, b); return c; }

    /// strips Roblox rich text (<font ...>) like the web version's clean()
    public static string Clean(string? s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]*>", "").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");

    public static TextBlock T(string? text, double size = 13, double opacity = 1, bool bold = false, string fg = "Font", bool wrap = false) {
        var t = new TextBlock { Text = text ?? "", FontSize = size, Opacity = opacity, VerticalAlignment = VerticalAlignment.Center, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis };
        if (bold) t.FontWeight = FontWeight.Bold;
        return t.Fg(fg);
    }
    public static StackPanel V(double gap, params Control?[] kids) { var p = new StackPanel { Spacing = gap }; foreach (var k in kids) if (k != null) p.Children.Add(k); return p; }
    public static StackPanel H(double gap, params Control?[] kids) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap }; foreach (var k in kids) if (k != null) p.Children.Add(k); return p; }
    /// a row: fixed children on the left, one stretching child, fixed ones on the right
    public static Grid Row(double gap, params Control?[] kids) {
        var g = new Grid();
        var list = kids.Where(k => k != null).ToList();
        for (int i = 0; i < list.Count; i++) {
            var k = list[i]!;
            g.ColumnDefinitions.Add(new ColumnDefinition(k.Tag as string == "*" ? GridLength.Star : GridLength.Auto));
            if (i > 0) k.Margin = new Thickness(k.Margin.Left + gap, k.Margin.Top, k.Margin.Right, k.Margin.Bottom);
            Grid.SetColumn(k, i); g.Children.Add(k);
        }
        return g;
    }
    public static T Star<T>(this T c) where T : Control { c.Tag = "*"; return c; }

    public static Border Box(Control? child, string bg = "Bg", string edge = "Out", double radius = AppTheme.R, double pad = 0, double border = 1) {
        var b = new Border { Child = child, CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(border), Padding = new Thickness(pad) };
        b.Bg(bg); if (border > 0) b.Edge(edge);
        return b;
    }
    /// border turns the accent colour while the pointer is over it
    public static Border Hover(this Border b, string normal = "Out", string over = "Acc") {
        b.PointerEntered += (_, _) => b.Edge(over); b.PointerExited += (_, _) => b.Edge(normal);
        return b;
    }
    public static T Click<T>(this T c, Action f) where T : Control {
        c.Hand(); c.Classes.Add("pad"); // reachable with a controller's D-pad
        c.PointerReleased += (s, e) => {
            // a controller's pointer has no hover: it counts if it's let go over the control
            bool over = c.IsPointerOver || (Pad.Owns(e.Pointer) && new Rect(c.Bounds.Size).Contains(e.GetPosition(c)));
            if (e.InitialPressMouseButton == MouseButton.Left && over) { e.Handled = true; f(); }
        };
        c.PointerPressed += (s, e) => { if (e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) e.Handled = true; };
        return c;
    }
    public static T RightClick<T>(this T c, Action f) where T : Control {
        c.PointerReleased += (s, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; f(); } };
        return c;
    }

    /// the web version's .btn
    public static Border Btn(string text, Action click, bool risky = false, bool primary = false, double height = 28, string? icon = null, string? tip = null) {
        var t = T(text, 13, 1, fg: risky ? "Risky" : primary ? "Font" : "Font"); t.HorizontalAlignment = HorizontalAlignment.Center;
        Control content = icon == null ? t : H(7, Icons.Make(icon, 14, primary ? "Font" : "Acc"), t);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Box(content, primary ? "Acc" : "Main", primary ? "Acc" : "Out", 8);
        b.Height = height; b.Padding = new Thickness(10, 0);
        if (!primary) b.Hover();
        b.Click(click).Tip(tip);
        b.PointerPressed += (_, _) => b.RenderTransform = new ScaleTransform(.98, .98);
        b.PointerReleased += (_, _) => b.RenderTransform = null;
        b.PointerCaptureLost += (_, _) => b.RenderTransform = null;
        return b;
    }

    /// a top-bar pill (.pill)
    public static Border Pill(Control content, Action? click = null, string? tip = null) {
        var b = Box(content, "Main", "Out", 999); b.Height = 32; b.Padding = new Thickness(10, 0); b.MinWidth = 32;
        content.HorizontalAlignment = HorizontalAlignment.Center; content.VerticalAlignment = VerticalAlignment.Center;
        if (click != null) b.Click(click).Hover();
        return b.Tip(tip);
    }

    public static Border Line(double h = 1) { var b = new Border { Height = h }; b.Bg("Out"); return b; }

    /// the logo, loaded once and shared (a picture made for every card and tab kept memory the app never gave back)
    static Avalonia.Media.Imaging.Bitmap? logo;
    public static Avalonia.Media.Imaging.Bitmap LogoBitmap => logo ??= new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png")));
    public static Control Logo(double size) => new Image { Width = size, Height = size, Source = LogoBitmap };

    public static ScrollViewer Scroll(Control content) => new() { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
}

/// a toggle switch (.sw) / checkbox (.cb) that shows on / off
public sealed class SwitchView : Border {
    readonly Border knob; readonly bool box; readonly Control? tick;
    bool on;
    public SwitchView(bool checkbox = false) {
        box = checkbox;
        BorderThickness = new Thickness(1); this.Edge("Out");
        VerticalAlignment = VerticalAlignment.Center;
        if (checkbox) {
            Width = 18; Height = 18; CornerRadius = new CornerRadius(4);
            tick = Icons.Make("check", 12, brush: Brushes.White); tick.Opacity = 0; tick.HorizontalAlignment = HorizontalAlignment.Center;
            Child = tick; knob = new Border();
        } else {
            Width = 32; Height = 18; CornerRadius = new CornerRadius(9);
            knob = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, 0), Opacity = .5 };
            knob.Bg("Font");
            knob.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.ThicknessTransition { Property = MarginProperty, Duration = TimeSpan.FromMilliseconds(150) } };
            Child = knob;
        }
        Show(false);
    }
    public bool On { get => on; set => Show(value); }
    void Show(bool v) {
        on = v;
        this.Bg(v ? "Acc" : "Main");
        if (box) { if (tick != null) tick.Opacity = v ? 1 : 0; }
        else { knob.Margin = new Thickness(v ? 16 : 2, 0, 0, 0); knob.Opacity = v ? 1 : .5; }
    }
}

/// the dropdown list (.menu): a popup under `anchor`, with a search box when it's long
public static class Menu {
    static Popup? open;
    public static void Close() { if (open != null) { open.IsOpen = false; open = null; } }
    public static Control? OpenChild => open?.IsOpen == true ? open.Child : null;
    /// pick returns the new selection for multi-select menus (they stay open), null closes it
    public static void Show(Control anchor, IList<string> values, ICollection<string> selected, Func<string, ICollection<string>?> pick, bool multi = false) {
        Close();
        var sel = new HashSet<string>(selected);
        Popup? self = null;
        var list = new StackPanel { Spacing = 1 };
        string filter = "";
        void Draw() {
            list.Children.Clear();
            foreach (var v in values) {
                if (filter != "" && !v.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                var row = new Border { Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(6), Child = U.T(v, 13, sel.Contains(v) ? 1 : .75, fg: sel.Contains(v) ? "Acc" : "Font") };
                row.Background = Brushes.Transparent;
                row.PointerEntered += (_, _) => row.Bg("MainHalf"); row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
                var value = v;
                // a pick can open another menu (Move to group…): only close this one, never the menu it just opened
                row.Click(() => { var r = pick(value); if (multi && r != null) { sel = new HashSet<string>(r); Draw(); } else if (self != null) { if (open == self) Close(); else self.IsOpen = false; } });
                list.Children.Add(row);
            }
            if (list.Children.Count == 0) list.Children.Add(U.T("No options", 13, .5).Margin(8, 5, 8, 5));
        }
        var stack = new StackPanel { Spacing = 4 };
        if (values.Count > 8) {
            var s = new TextBox { Watermark = "Search", Height = 28, MinHeight = 28, Padding = new Thickness(8, 4) };
            s.TextChanged += (_, _) => { filter = s.Text ?? ""; Draw(); };
            stack.Children.Add(s);
            Dispatcher(() => s.Focus());
        }
        stack.Children.Add(new ScrollViewer { Content = list, MaxHeight = 250 });
        var box = U.Box(stack, "Main", "Out", 8, 4);
        box.Child!.SetValue(TextElement.FontFamilyProperty, MainWindow.I?.FontFamily ?? FontFamily.Default);
        box.MinWidth = Math.Max(anchor.Bounds.Width, 120);
        box.BoxShadow = BoxShadows.Parse("0 12 30 0 #80000000");
        Draw();
        var pop = new Popup { PlacementTarget = anchor, Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 4, IsLightDismissEnabled = true, Child = box };
        var host = TopLevel.GetTopLevel(anchor) as Window;
        if (host?.Content is Panel root) {
            root.Children.Add(pop);
            pop.Closed += (_, _) => { root.Children.Remove(pop); if (open == pop) open = null; };
        }
        self = pop; open = pop; pop.IsOpen = true;
        if (pop.Child is Control pc) Anim.In(pc, -4, 1, 120);
    }
    static void Dispatcher(Action a) => Avalonia.Threading.Dispatcher.UIThread.Post(a, Avalonia.Threading.DispatcherPriority.Background);
}

/// short, smooth fades and slides for things appearing / going away
public static class Anim {
    static readonly Avalonia.Animation.Easings.Easing ease = new Avalonia.Animation.Easings.CubicEaseOut();
    static void Setup(Control c, int ms) {
        var d = TimeSpan.FromMilliseconds(ms);
        c.Transitions = new Avalonia.Animation.Transitions {
            new Avalonia.Animation.DoubleTransition { Property = Visual.OpacityProperty, Duration = d, Easing = ease },
            new Avalonia.Animation.TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = d, Easing = ease },
        };
    }
    static Avalonia.Media.Transformation.TransformOperations Ops(double dy, double scale) =>
        Avalonia.Media.Transformation.TransformOperations.Parse(FormattableString.Invariant($"translateY({dy}px) scale({scale})"));
    /// fades in (and slides up dy / grows from scale) as it appears
    public static void In(Control c, double dy = 8, double scale = 1, int ms = 180) {
        Setup(c, ms);
        Next(c); // (a hide still fading out doesn't finish after this)
        c.Opacity = 0; c.RenderTransform = Ops(dy, scale);
        void Go() => Dispatcher.UIThread.Post(() => { c.Opacity = 1; c.RenderTransform = Ops(0, 1); }, DispatcherPriority.Background);
        if (c.GetVisualRoot() != null) Go();
        else { EventHandler<VisualTreeAttachmentEventArgs>? h = null; h = (_, _) => { c.AttachedToVisualTree -= h; Go(); }; c.AttachedToVisualTree += h; }
    }
    /// fades out, then done()
    // which show / hide is the latest for each control (reading Opacity mid-fade could miss 0, so a hidden panel
    // sometimes stayed in place, invisible but still clickable)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> gen = new();
    static int Next(Control c) { int g = (gen.TryGetValue(c, out var o) ? (int)o : 0) + 1; gen.AddOrUpdate(c, g); return g; }
    public static void Out(Control c, Action done, double dy = 8, double scale = 1, int ms = 140) {
        Setup(c, ms);
        int me = Next(c);
        c.Opacity = 0; c.RenderTransform = Ops(dy, scale);
        DispatcherTimer.RunOnce(() => { if (gen.TryGetValue(c, out var o) && (int)o == me) done(); }, TimeSpan.FromMilliseconds(ms));
    }
}
