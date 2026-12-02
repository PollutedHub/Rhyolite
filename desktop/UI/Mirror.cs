using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// A live view of a UI that isn't Rhyolite: the bridge sends its parts (position, colours, text,
/// images) and what changed; clicks, drags, scrolling and typing go back to it.
public sealed class MirrorModel {
    public double W, H; public string Title = "";
    public readonly Dictionary<int, JsonObject> Nodes = new();
    public List<int> Order = new();
    public Dictionary<int, int> Index = new();
    public int Full, OrderVersion;
}

public static class Mirrors {
    public static readonly Dictionary<string, MirrorModel> All = new();
    static readonly List<MirrorView> views = new();
    public static void Register(MirrorView v) { views.RemoveAll(x => x.Gone); views.Add(v); }

    /// a "mirror" message: the whole UI (older bridges), or only what changed
    public static MirrorModel Apply(JsonObject m) {
        var id = m["id"]?.ToJsonString().Trim('"') ?? "";
        All.TryGetValue(id, out var prev);
        var mm = prev; var changed = new HashSet<int>();
        if (m["mirror"] is JsonObject whole) {
            mm = new MirrorModel { W = whole.Num("w"), H = whole.Num("h"), Title = whole.Str("title"), Full = prev?.Full ?? 1, OrderVersion = (prev?.OrderVersion ?? 0) + 1 };
            foreach (var n in whole.Arr("nodes").OfType<JsonObject>()) { var i = (int)n.Long("i"); mm.Nodes[i] = n; mm.Order.Add(i); }
            if (prev != null) {
                foreach (var (i, n) in mm.Nodes) if (!prev.Nodes.TryGetValue(i, out var o) || o.ToJsonString() != n.ToJsonString()) changed.Add(i);
                foreach (var i in prev.Nodes.Keys) if (!mm.Nodes.ContainsKey(i)) changed.Add(i);
            }
        } else {
            if (m.Bool("full") || mm == null) mm = new MirrorModel { Full = (prev?.Full ?? 0) + 1, OrderVersion = prev?.OrderVersion ?? 0, W = prev?.W ?? 0, H = prev?.H ?? 0, Title = prev?.Title ?? "" };
            if (m["head"] is JsonObject head) { if (head["w"] != null) mm.W = head.Num("w"); if (head["h"] != null) mm.H = head.Num("h"); if (head["title"] != null) mm.Title = head.Str("title"); }
            foreach (var n in m.Arr("set").OfType<JsonObject>()) { var i = (int)n.Long("i"); mm.Nodes[i] = (JsonObject)n.DeepClone(); changed.Add(i); }
            foreach (var d in m.Arr("del")) { var i = (int)(d?.GetValue<double>() ?? 0); mm.Nodes.Remove(i); changed.Add(i); }
            if (m["order"] is JsonArray order) { mm.Order = order.Select(x => (int)(x?.GetValue<double>() ?? 0)).ToList(); mm.OrderVersion++; }
        }
        if (m["order"] != null || m["mirror"] != null) { mm.Index = new(); for (int i = 0; i < mm.Order.Count; i++) mm.Index[mm.Order[i]] = i; }
        All[id] = mm;
        foreach (var v in views) if (v.Entry == id) v.MarkDirty(changed);
        return mm;
    }
    public static void Clear() => All.Clear();

    /* ---------- asset images (Roblox's thumbnail of an image asset), cached ---------- */
    static readonly Dictionary<string, Task<Bitmap?>> images = new();
    public static Task<Bitmap?> Image(string id) {
        lock (images) {
            if (images.TryGetValue(id, out var t)) return t;
            return images[id] = Task.Run(async () => {
                if (!ulong.TryParse(id, out _) || id.Length > 20) return null;
                try {
                    string url = "";
                    for (int i = 0; i < 4 && url == ""; i++) {
                        var b = await RobloxWeb.Get($"https://thumbnails.roblox.com/v1/assets?assetIds={id}&returnPolicy=PlaceHolder&size=420x420&format=Png&isCircular=false");
                        var d = b.Arr("data").OfType<JsonObject>().FirstOrDefault();
                        if (d == null) return null;
                        if (d.Str("state") == "Completed") url = d.Str("imageUrl"); else await Task.Delay(1000); // still being rendered
                    }
                    var bytes = await RobloxWeb.Image(url);
                    return bytes == null ? null : new Bitmap(new MemoryStream(bytes));
                } catch { return null; }
            });
        }
    }

    public static Color Rgba(string? hex, double transparency) {
        hex = (hex ?? "ffffff").TrimStart('#');
        uint v = uint.TryParse(hex, NumberStyles.HexNumber, null, out var x) ? x : 0xffffff;
        return Color.FromArgb((byte)Math.Round(Math.Clamp(1 - transparency, 0, 1) * 255), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
    static string Mul(string a, string b) {
        uint x = uint.Parse(a.TrimStart('#'), NumberStyles.HexNumber), y = uint.Parse(b.TrimStart('#'), NumberStyles.HexNumber);
        int Ch(int s) => (int)(((x >> s) & 255) * ((y >> s) & 255) / 255);
        return $"{Ch(16):x2}{Ch(8):x2}{Ch(0):x2}";
    }

    /// a toggle track (a short, fully rounded pill about twice as wide as tall) or a knob sitting in one
    static bool TrackLike(JsonObject o, bool ownImage) {
        double h = o.Num("h"), w = o.Num("w");
        bool round = o["sh"] != null ? o.Num("sr") >= h * .4 : ownImage || o.Num("r") >= h * .4;
        return h <= 40 && w >= h * 1.4 && w <= h * 3.2 && round;
    }
    public static bool Pillish(JsonObject n, MirrorModel? m) {
        if (TrackLike(n, true)) return true;
        double x = n.Num("x"), y = n.Num("y"), w = n.Num("w"), h = n.Num("h");
        if (m == null || Math.Abs(w - h) > 4 || w > 40) return false;
        foreach (var o in m.Nodes.Values)
            if (o != n && TrackLike(o, false) && o.Num("h") <= h * 2.2 && o.Num("x") <= x + 1 && o.Num("y") <= y + 1 && o.Num("x") + o.Num("w") >= x + w - 1 && o.Num("y") + o.Num("h") >= y + h - 1) return true;
        return false;
    }

    static (RelativePoint a, RelativePoint b) Dir(double rotation) {
        double r = rotation * Math.PI / 180, c = Math.Cos(r) / 2, s = Math.Sin(r) / 2;
        return (new RelativePoint(.5 - c, .5 - s, RelativeUnit.Relative), new RelativePoint(.5 + c, .5 + s, RelativeUnit.Relative));
    }

    /// one part of the UI
    public static Control Node(JsonObject n, MirrorModel m) {
        double x = n.Num("x"), y = n.Num("y"), w = Math.Max(0, n.Num("w")), h = Math.Max(0, n.Num("h"));
        var d = new Panel { Width = w, Height = h, Tag = (int)n.Long("i") };
        Canvas.SetLeft(d, x); Canvas.SetTop(d, y);
        var bg = n.Str("bg"); double bt = n.Num("bt");
        var shape = new Border();
        if (n.Num("r") > 0) shape.CornerRadius = new CornerRadius(n.Num("r"));
        if (bg != "") {
            if (n["g"] is JsonArray g && g.Count > 1 && g[1] is JsonArray stops) {
                var (a, b) = Dir(g[0]?.GetValue<double>() ?? 0);
                var br = new LinearGradientBrush { StartPoint = a, EndPoint = b };
                foreach (var st in stops.OfType<JsonArray>()) br.GradientStops.Add(new GradientStop(Rgba(Mul(st[1]!.GetValue<string>(), bg), bt), st[0]!.GetValue<double>()));
                shape.Background = br;
            } else shape.Background = new SolidColorBrush(Rgba(bg, bt));
        }
        if (n["s"] is JsonArray stroke && stroke.Count >= 3) { shape.BorderBrush = new SolidColorBrush(Rgba(stroke[0]!.GetValue<string>(), stroke[2]!.GetValue<double>())); shape.BorderThickness = new Thickness(stroke[1]!.GetValue<double>()); }
        d.Children.Add(shape);
        // UIGradient transparency fades the whole part
        if (n["g"] is JsonArray g2 && g2.Count > 2 && g2[2] is JsonArray fades) {
            var (a, b) = Dir(g2[0]?.GetValue<double>() ?? 0); double off = g2.Count > 3 ? g2[3]?.GetValue<double>() ?? 0 : 0;
            var mask = new LinearGradientBrush { StartPoint = a, EndPoint = b };
            foreach (var st in fades.OfType<JsonArray>()) mask.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round((1 - st[1]!.GetValue<double>()) * 255), 0, 0, 0), Math.Clamp(st[0]!.GetValue<double>() + off, 0, 1)));
            d.OpacityMask = mask;
        }
        if (n.Num("ro") != 0) { d.RenderTransformOrigin = RelativePoint.Center; d.RenderTransform = new RotateTransform(n.Num("ro")); }
        if (n["c"] is JsonArray c && c.Count >= 4) {
            double cx = c[0]!.GetValue<double>() - x, cy = c[1]!.GetValue<double>() - y;
            d.Clip = new RectangleGeometry(new Rect(cx, cy, Math.Max(0, c[2]!.GetValue<double>()), Math.Max(0, c[3]!.GetValue<double>())));
        }
        var ic = n.Str("ic", "ffffff"); double it = n.Num("it");
        if (n["sh"] != null) { // 9-slice image (rounded box / pill), drawn in its ImageColor3
            var k = new Border { Background = new SolidColorBrush(Rgba(ic, it)), CornerRadius = new CornerRadius(n.Num("sr")) };
            d.Children.Add(k);
        } else if (n.Str("im") is { Length: > 0 } im && n["sp"] == null) {
            var k = new Border();
            d.Children.Add(k);
            bool tint = ic != "ffffff";
            var stretch = n.Str("sc") switch { "Fit" => Stretch.Uniform, "Crop" => Stretch.UniformToFill, _ => Stretch.Fill };
            void Shape() { if (Pillish(n, m)) { k.Background = new SolidColorBrush(Rgba(ic, it)); k.CornerRadius = new CornerRadius(Math.Min(w, h) / 2); } }
            Image(im).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                var bmp = t.Result;
                if (bmp == null) { Shape(); return; }
                if (tint) { k.Background = new SolidColorBrush(Rgba(ic, it)); k.OpacityMask = new ImageBrush(bmp) { Stretch = stretch }; } // a white icon in ImageColor3
                else k.Child = new Avalonia.Controls.Image { Source = bmp, Stretch = stretch, Opacity = 1 - it };
            }));
        }
        string? text = n["t"] != null ? n.Str("t") : n.Bool("box") && n["ph"] != null ? n.Str("ph") : null;
        if (text != null && n["tc"] != null) {
            var tb = new TextBlock {
                Text = U.Clean(text), FontSize = n.Num("ts", 14), LineHeight = n.Num("ts", 14) * 1.1, FontFamily = FontFamily.Default,
                Foreground = new SolidColorBrush(Rgba(n.Str("tc"), n["t"] != null ? n.Num("tt") : .5)),
                // wrapping on a box only one line tall (very common) is really a single line: shrunk to fit, not wrapped
                TextWrapping = n.Bool("wr") && h > n.Num("ts", 14) * 1.7 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = n.Bool("tr") ? TextTrimming.CharacterEllipsis : TextTrimming.None,
                HorizontalAlignment = n.Str("ax") switch { "Left" => HorizontalAlignment.Left, "Right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center },
                VerticalAlignment = n.Str("ay") switch { "Top" => VerticalAlignment.Top, "Bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Center },
                TextAlignment = n.Str("ax") switch { "Left" => TextAlignment.Left, "Right" => TextAlignment.Right, _ => TextAlignment.Center },
                IsHitTestVisible = false,
            };
            // the app's font is a little wider than Roblox's: a line that doesn't fit is shrunk to fit its
            // box instead of being cut off
            Control body = tb;
            if (tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None)
                body = new Viewbox { Child = tb, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = tb.HorizontalAlignment, VerticalAlignment = tb.VerticalAlignment, IsHitTestVisible = false };
            var holder = new Border { Child = body, Padding = new Thickness(1, 0), IsHitTestVisible = false };
            if (n["pd"] is JsonArray pd && pd.Count >= 4) holder.Padding = new Thickness(pd[0]!.GetValue<double>(), pd[1]!.GetValue<double>(), pd[2]!.GetValue<double>(), pd[3]!.GetValue<double>());
            d.Children.Add(holder);
        }
        return d;
    }
}

/// draws one mirrored UI; "fill": as big as the space allows, "width": as wide as its box
public sealed class MirrorView : Panel {
    public readonly string Entry;
    readonly string mode;
    readonly Canvas stage = new() { ClipToBounds = true };
    readonly LayoutTransformControl scaler = new();
    readonly Dictionary<int, Control> drawn = new();
    HashSet<int>? dirty; int drawnFull = -1, orderSeen = -1; bool queued;
    public bool Gone;
    double scale = 1, shownScale = -1;

    public MirrorView(string entry, string mode) {
        Entry = entry; this.mode = mode;
        scaler.Child = stage; scaler.HorizontalAlignment = HorizontalAlignment.Center; scaler.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(scaler);
        stage.Background = Brushes.Transparent;
        Mirrors.Register(this);
        DetachedFromVisualTree += (_, _) => Gone = true;
        AttachedToVisualTree += (_, _) => { Gone = false; Mirrors.Register(this); Queue(); };
        SizeChanged += (_, _) => Fit();
        Input();
    }
    public void MarkDirty(HashSet<int> ids) { dirty ??= new(); dirty.UnionWith(ids); Queue(); }
    void Queue() { if (queued) return; queued = true; Dispatcher.UIThread.Post(() => { queued = false; Draw(); }, DispatcherPriority.Render); }

    void Draw() {
        if (!Mirrors.All.TryGetValue(Entry, out var m) || editing != null) return;
        stage.Width = m.W; stage.Height = m.H;
        bool all = drawnFull != m.Full;
        IEnumerable<int> ids = all ? m.Nodes.Keys.ToList() : (IEnumerable<int>?)dirty ?? Array.Empty<int>();
        dirty = null; drawnFull = m.Full;
        if (all) foreach (var id in drawn.Keys.Where(k => !m.Nodes.ContainsKey(k)).ToList()) { stage.Children.Remove(drawn[id]); drawn.Remove(id); }
        foreach (var id in ids) {
            drawn.TryGetValue(id, out var old);
            if (!m.Nodes.TryGetValue(id, out var n)) { if (old != null) { stage.Children.Remove(old); drawn.Remove(id); } continue; }
            var c = Mirrors.Node(n, m);
            // each part sits in its own slot, so an update swaps the slot's content (no searching the whole list)
            if (old is Canvas slot) { slot.Children.Clear(); slot.Children.Add(c); }
            else { slot = new Canvas(); slot.Children.Add(c); stage.Children.Add(slot); drawn[id] = slot; }
            slot.ZIndex = m.Index.GetValueOrDefault(id);
        }
        if (all || orderSeen != m.OrderVersion) { orderSeen = m.OrderVersion; foreach (var (id, c) in drawn) c.ZIndex = m.Index.GetValueOrDefault(id); }
        Fit();
    }
    void Fit() {
        if (!Mirrors.All.TryGetValue(Entry, out var m) || m.W <= 0 || m.H <= 0) return;
        if (mode == "fill") scale = Math.Clamp(Math.Min((Bounds.Width - 24) / m.W, (Bounds.Height - 30) / m.H), .2, 2);
        else scale = Math.Clamp((Bounds.Width > 0 ? Bounds.Width : m.W) / m.W, .2, 1.5);
        if (double.IsNaN(scale) || scale <= 0) scale = 1;
        // (a new transform re-lays-out every part, so only when the size really changed)
        if (Math.Abs(scale - shownScale) > 0.0001) { shownScale = scale; scaler.LayoutTransform = new ScaleTransform(scale, scale); }
        if (mode != "fill") Height = m.H * scale;
    }

    /* ---------- input ---------- */
    (double x, double y, int? id, bool box)? down; DateTime lastMove; TextBox? editing;
    static void Send(JsonObject o) => MainWindow.I!.Send(o);
    JsonObject In(string ev) => new() { ["type"] = "mirrorInput", ["e"] = long.TryParse(Entry, out var n) ? JsonValue.Create(n) : JsonValue.Create(Entry), ["ev"] = ev };
    (double, double) At(PointerEventArgs e) { var p = e.GetPosition(stage); return (Math.Round(p.X, 1), Math.Round(p.Y, 1)); }
    int? IdOf(object? src) { for (var c = src as Control; c != null && c != stage; c = c.Parent as Control) if (c.Tag is int i) return i; return null; }
    JsonObject? NodeOf(int? id) => id is int i && Mirrors.All.TryGetValue(Entry, out var m) && m.Nodes.TryGetValue(i, out var n) ? n : null;

    /// the button or text box under the pointer, top-most first. Clear ones (an invisible button laid over
    /// a toggle row, a text box with no fill) draw nothing, so the pointer lands on whatever is behind them;
    /// this finds them by where they are instead
    int? BoxAt(double x, double y) {
        if (!Mirrors.All.TryGetValue(Entry, out var m)) return null;
        for (int k = m.Order.Count - 1; k >= 0; k--) {
            if (!m.Nodes.TryGetValue(m.Order[k], out var n) || !(n.Bool("bn") || n.Bool("box"))) continue;
            double nx = n.Num("x"), ny = n.Num("y"), nw = n.Num("w"), nh = n.Num("h");
            if (n["c"] is JsonArray c && c.Count == 4) { nx = (double)c[0]!; ny = (double)c[1]!; nw = (double)c[2]!; nh = (double)c[3]!; }
            if (x >= nx && y >= ny && x <= nx + nw && y <= ny + nh) return m.Order[k];
        }
        return null;
    }

    void Input() {
        stage.PointerPressed += (_, e) => {
            if (editing != null) return;
            var id = IdOf(e.Source);
            { var (bx, by) = At(e); if (BoxAt(bx, by) is int b0) id = b0; } // the button / text box under the pointer
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { var q = In("inspect"); q.Remove("ev"); q["type"] = "inspect"; q["id"] = id; var (ix, iy) = At(e); q["x"] = ix; q["y"] = iy; Send(q); MainWindow.I!.Toast("Inspecting..."); e.Handled = true; return; }
            var (x, y) = At(e);
            // a see-through text box (no fill, nothing typed yet) isn't what the pointer lands on: the click
            // goes to the frame behind it, so look for a text box under the pointer
            down = (x, y, id, NodeOf(id)?.Bool("box") == true);
            e.Pointer.Capture(stage);
            var o = In("down"); o["x"] = x; o["y"] = y; o["id"] = id; Send(o); e.Handled = true;
        };
        stage.PointerMoved += (_, e) => {
            if (down == null || (DateTime.UtcNow - lastMove).TotalMilliseconds < 30) return; lastMove = DateTime.UtcNow;
            var (x, y) = At(e); var o = In("move"); o["x"] = x; o["y"] = y; o["id"] = down.Value.id; Send(o);
        };
        stage.PointerReleased += (_, e) => {
            if (down == null) return;
            var (x, y) = At(e); var d = down.Value; down = null;
            bool click = Math.Sqrt((x - d.x) * (x - d.x) + (y - d.y) * (y - d.y)) < 6;
            var o = In("up"); o["x"] = x; o["y"] = y; o["id"] = d.id; o["click"] = click; Send(o);
            if (click && d.box && NodeOf(d.id) is { } n) Edit(n);
        };
        stage.PointerWheelChanged += (_, e) => { var o = In("wheel"); o["id"] = IdOf(e.Source); o["dy"] = -e.Delta.Y * 100; Send(o); e.Handled = true; };
    }
    /// a text box in the UI: typed here, sent when done
    void Edit(JsonObject n) {
        var box = new TextBox { Text = n.Str("t"), Width = n.Num("w"), Height = n.Num("h"), MinHeight = 0, FontSize = n.Num("ts", 14), Padding = new Thickness(4, 0), VerticalContentAlignment = VerticalAlignment.Center };
        Canvas.SetLeft(box, n.Num("x")); Canvas.SetTop(box, n.Num("y")); box.ZIndex = 1_000_000;
        stage.Children.Add(box); editing = box;
        bool finished = false;
        void Done(bool save) {
            if (finished) return; finished = true;
            if (save) { var o = In("text"); o["id"] = n.Long("i"); o["value"] = box.Text ?? ""; Send(o); }
            stage.Children.Remove(box); editing = null; Draw();
        }
        box.KeyDown += (_, e) => { e.Handled = true; if (e.Key == Key.Enter) Done(true); if (e.Key == Key.Escape) Done(false); };
        box.LostFocus += (_, _) => Done(true);
        Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); });
    }
}
