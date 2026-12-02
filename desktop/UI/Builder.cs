using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// UI Builder: lay out a Rhyolite / Obsidian UI by clicking or dragging, then export it as Lua for
/// Rhyolite, Obsidian, LinoriaLib, Rayfield, Fluent or Kavo (or as a JSON layout to import again).
public static class Builder {
    static MainWindow W => MainWindow.I!;
    static JsonObject st = Load();

    static JsonObject Load() {
        try {
            if (JsonNode.Parse(System.IO.File.ReadAllText(Paths.File("builder.json"))) is JsonObject j && UiBuild.Valid(j)) { UiBuild.Uid = UiBuild.MaxId(j) + 1; return j; }
        } catch { }
        return UiBuild.Fresh();
    }
    static DispatcherTimer? saveTimer;
    static void Save() {
        saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => { saveTimer!.Stop(); SaveNow(); });
        saveTimer.Stop(); saveTimer.Start();
    }
    static void SaveNow() { try { System.IO.File.WriteAllText(Paths.File("builder.json"), st.ToJsonString()); } catch { } }
    public static string Activity() => st.Obj("win").Str("title");

    // undo / redo (typing in one field counts as one step)
    static readonly List<string> hist = new(), fut = new();
    static string lastKey = ""; static DateTime lastAt;
    static void Change(string? key = null) {
        var now = DateTime.UtcNow;
        if (!(key != null && key == lastKey && (now - lastAt).TotalMilliseconds < 1200)) { hist.Add(st.ToJsonString()); if (hist.Count > 100) hist.RemoveAt(0); fut.Clear(); }
        lastKey = key ?? ""; lastAt = now;
    }
    static void Restore(string json) { st = (JsonObject)JsonNode.Parse(json)!; UiBuild.Uid = UiBuild.MaxId(st) + 1; lastKey = ""; Save(); Draw(); }
    static void Undo() { if (hist.Count > 0) { fut.Add(st.ToJsonString()); var j = hist[^1]; hist.RemoveAt(hist.Count - 1); Restore(j); } }
    static void Redo() { if (fut.Count > 0) { hist.Add(st.ToJsonString()); var j = fut[^1]; fut.RemoveAt(fut.Count - 1); Restore(j); } }

    /* ---------- lookups ---------- */
    static JsonArray TabsA => st.Arr("tabs");
    static JsonObject CurTab => UiBuild.Tabs(st).FirstOrDefault(t => t.Long("id") == st.Long("tab")) ?? UiBuild.Tabs(st).First();
    record FItem(JsonObject T, JsonObject B, int I, JsonObject It);
    record FBox(JsonObject T, JsonObject B, int I);
    static FItem? FindItem(long id) {
        foreach (var t in UiBuild.Tabs(st)) foreach (var b in UiBuild.Boxes(t)) { var items = b.Arr("items"); for (int i = 0; i < items.Count; i++) if (items[i] is JsonObject it && it.Long("id") == id) return new(t, b, i, it); }
        return null;
    }
    static FBox? FindBox(long id) {
        foreach (var t in UiBuild.Tabs(st)) { var boxes = t.Arr("boxes"); for (int i = 0; i < boxes.Count; i++) if (boxes[i] is JsonObject b && b.Long("id") == id) return new(t, b, i); }
        return null;
    }
    static (string k, long id)? Sel => st["sel"] is JsonObject s ? (s.Str("k"), s.Long("id")) : null;
    static void SetSel(string? k, long id = 0) => st["sel"] = k == null ? null : new JsonObject { ["k"] = k, ["id"] = id };
    static JsonNode Detach(JsonNode n) { n.Parent?.AsArray()?.Remove(n); return n; }
    static void Insert(JsonArray a, int at, JsonNode n) { if (at >= a.Count) a.Add(n); else a.Insert(Math.Max(0, at), n); }

    /* ---------- editing ---------- */
    static void Select(string? k, long id = 0) { SetSel(k, id); Save(); DrawStage(); DrawProps(); }
    static void AddTab() {
        Change();
        var t = new JsonObject { ["id"] = UiBuild.Nid(), ["name"] = "Tab " + (TabsA.Count + 1), ["icon"] = "layers", ["boxes"] = new JsonArray() };
        TabsA.Add(t); st["tab"] = t.Long("id"); SetSel("tab", t.Long("id")); Save(); Draw();
    }
    static void AddBox(string? side = null, JsonObject? tab = null, int? at = null) {
        Change();
        tab ??= CurTab;
        if (side == null) { int l = UiBuild.Boxes(tab).Count(b => !UiBuild.Right(b)), r = tab.Arr("boxes").Count - l; side = r < l ? "right" : "left"; }
        var b = UiBuild.NewBox(side);
        PlaceBox(tab, b, side, at); st["tab"] = tab.Long("id"); SetSel("box", b.Long("id")); Save(); Draw();
    }
    /// put a groupbox at position `at` among the boxes on that side
    static void PlaceBox(JsonObject tab, JsonObject b, string side, int? at) {
        b["side"] = side;
        var boxes = tab.Arr("boxes"); var same = UiBuild.Boxes(tab).Where(x => x.Str("side", "left") == side || (side == "left" && !UiBuild.Right(x))).ToList();
        var before = at != null && at < same.Count ? same[at.Value] : null;
        if (before != null) boxes.Insert(boxes.IndexOf(before), b); else boxes.Add(b);
    }
    static void AddItem(string t, JsonObject? box = null, int? at = null) {
        Change();
        var target = box;
        if (target == null) {
            var s = Sel;
            if (s is { k: "item" } && FindItem(s.Value.id) is { } fi) { target = fi.B; at = fi.I + 1; }
            else if (s is { k: "box" } && FindBox(s.Value.id) is { } fb) target = fb.B;
            else target = UiBuild.Boxes(CurTab).FirstOrDefault();
        }
        if (target == null) { target = UiBuild.NewBox("left"); CurTab.Arr("boxes").Add(target); }
        var it = UiBuild.NewItem(t, st);
        Insert(target.Arr("items"), at ?? int.MaxValue, it);
        var owner = UiBuild.Tabs(st).FirstOrDefault(tb => UiBuild.Boxes(tb).Contains(target)); if (owner != null) st["tab"] = owner.Long("id");
        SetSel("item", it.Long("id")); Save(); Draw();
    }
    static void MoveItem(long id, JsonObject box, int at) {
        var f = FindItem(id); if (f == null) return;
        Change();
        f.B.Arr("items").RemoveAt(f.I);
        if (f.B == box && at > f.I) at--;
        Insert(box.Arr("items"), Math.Min(at, box.Arr("items").Count), f.It);
        SetSel("item", id); Save(); Draw();
    }
    static void MoveBox(long id, JsonObject tab, string side, int? at) {
        var f = FindBox(id); if (f == null) return;
        Change();
        int sameBefore = f.T == tab && (UiBuild.Right(f.B) ? "right" : "left") == side ? UiBuild.Boxes(tab).Where(x => (UiBuild.Right(x) ? "right" : "left") == side).ToList().IndexOf(f.B) : -1;
        f.T.Arr("boxes").RemoveAt(f.I);
        if (sameBefore >= 0 && at != null && at > sameBefore) at--;
        PlaceBox(tab, f.B, side, at);
        st["tab"] = tab.Long("id"); SetSel("box", id); Save(); Draw();
    }
    static void Remove() {
        var s = Sel; if (s == null) return;
        if (s.Value.k == "item" && FindItem(s.Value.id) is { } fi) {
            Change(); var items = fi.B.Arr("items"); items.RemoveAt(fi.I);
            var n = items.Count > 0 ? items[Math.Min(fi.I, items.Count - 1)] as JsonObject : null;
            if (n != null) SetSel("item", n.Long("id")); else SetSel("box", fi.B.Long("id"));
        } else if (s.Value.k == "box" && FindBox(s.Value.id) is { } fb) { Change(); fb.T.Arr("boxes").RemoveAt(fb.I); SetSel(null); }
        else if (s.Value.k == "tab" && TabsA.Count > 1) {
            var t = UiBuild.Tabs(st).FirstOrDefault(x => x.Long("id") == s.Value.id); if (t == null) return;
            Change(); int i = TabsA.IndexOf(t); TabsA.RemoveAt(i); st["tab"] = ((JsonObject)TabsA[Math.Max(0, i - 1)]!).Long("id"); SetSel(null);
        } else return;
        Save(); Draw();
    }
    static JsonObject CopyItem(JsonObject it) {
        var c = (JsonObject)it.DeepClone(); c["id"] = UiBuild.Nid();
        if (c.Str("flag") != "") c["flag"] = UiBuild.UniqueFlag(Regex.Replace(c.Str("flag"), @"\d+$", ""), st);
        return c;
    }
    static JsonObject CopyBox(JsonObject b) {
        var c = (JsonObject)b.DeepClone(); c["id"] = UiBuild.Nid(); var items = new JsonArray(); c["items"] = items;
        foreach (var it in UiBuild.Items(b)) items.Add(CopyItem(it));
        return c;
    }
    static void Duplicate() {
        var s = Sel; if (s == null) return;
        if (s.Value.k == "item" && FindItem(s.Value.id) is { } fi) { Change(); var c = CopyItem(fi.It); fi.B.Arr("items").Insert(fi.I + 1, c); SetSel("item", c.Long("id")); }
        else if (s.Value.k == "box" && FindBox(s.Value.id) is { } fb) { Change(); var c = CopyBox(fb.B); fb.T.Arr("boxes").Insert(fb.I + 1, c); SetSel("box", c.Long("id")); }
        else if (s.Value.k == "tab" && UiBuild.Tabs(st).FirstOrDefault(x => x.Long("id") == s.Value.id) is { } t) {
            Change();
            var c = (JsonObject)t.DeepClone(); c["id"] = UiBuild.Nid(); c["name"] = t.Str("name") + " copy"; var boxes = new JsonArray(); c["boxes"] = boxes;
            foreach (var b in UiBuild.Boxes(t)) boxes.Add(CopyBox(b));
            TabsA.Insert(TabsA.IndexOf(t) + 1, c); st["tab"] = c.Long("id"); SetSel("tab", c.Long("id"));
        } else return;
        Save(); Draw();
    }
    static void Shift(int d) {
        var s = Sel; if (s == null) return;
        bool Swap(JsonArray a, int i, int j) {
            if (j < 0 || j >= a.Count) return false; Change();
            var x = a[i]!; var y = a[j]!; a[i] = null; a[j] = null; a[i] = y; a[j] = x; return true;
        }
        bool ok = false;
        if (s.Value.k == "item" && FindItem(s.Value.id) is { } fi) ok = Swap(fi.B.Arr("items"), fi.I, fi.I + d);
        else if (s.Value.k == "tab" && UiBuild.Tabs(st).FirstOrDefault(x => x.Long("id") == s.Value.id) is { } t) { int i = TabsA.IndexOf(t); ok = Swap(TabsA, i, i + d); }
        else if (s.Value.k == "box" && FindBox(s.Value.id) is { } fb) {
            var same = UiBuild.Boxes(fb.T).Where(x => UiBuild.Right(x) == UiBuild.Right(fb.B)).ToList(); int j = same.IndexOf(fb.B) + d;
            if (j >= 0 && j < same.Count) ok = Swap(fb.T.Arr("boxes"), fb.I, fb.T.Arr("boxes").IndexOf(same[j]));
        }
        if (ok) { Save(); Draw(); }
    }

    /* ---------- view ---------- */
    static Grid? root; static Border? pal, stage, props; static Canvas? dragLayer;
    static Palette P => st.Str("lib") == "obsidian" ? new Palette("Obsidian", "#0f0f0f", "#191919", "#7d55ff", "#282828", "#ffffff") : AppTheme.Current;
    static double Rad => st.Str("lib") == "obsidian" ? 4 : AppTheme.R;
    static SolidColorBrush Br(string c, double a = 1) { var col = AppTheme.Parse(c); return new SolidColorBrush(Color.FromArgb((byte)(col.A * a), col.R, col.G, col.B)); }

    public static Control Render() {
        root = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,260"), RowDefinitions = new RowDefinitions("Auto,*"), MinHeight = 460, Focusable = true };
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        var segP = Seg([("rhyolite", "Rhyolite"), ("obsidian", "Obsidian")], st.Str("lib", "rhyolite"), v => { Change(); st["lib"] = v; Save(); Draw(); });
        ToolTip.SetTip(segP, "Which UI library the preview looks like (and exports to by default)");
        var title = U.T("UI Builder", 15, bold: true); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(0, 0, 12, 0);
        var btns = U.H(8, Btn("Undo", Undo, "Undo (Ctrl+Z)"), Btn("Redo", Redo, "Redo (Ctrl+Y)"),
            Btn("New", () => { Change(); var lib = st.Str("lib", "rhyolite"); st = UiBuild.Fresh(); st["lib"] = lib; Save(); Draw(); }, "Start over (Undo brings it back)"),
            Btn("Import", Import, "Open a layout exported as JSON"), Btn("Export", OpenExport, "Get the code", primary: true));
        Grid.SetColumn(segP, 1); Grid.SetColumn(btns, 3); bar.Children.Add(title); bar.Children.Add(segP); bar.Children.Add(btns);
        Grid.SetColumnSpan(bar, 3); root.Children.Add(bar);
        pal = Side(); stage = new Border { Margin = new Thickness(8, 0) }; props = Side();
        Grid.SetRow(pal, 1); Grid.SetRow(stage, 1); Grid.SetColumn(stage, 1); Grid.SetRow(props, 1); Grid.SetColumn(props, 2);
        root.Children.Add(pal); root.Children.Add(stage); root.Children.Add(props);
        dragLayer = new Canvas { IsHitTestVisible = false }; Grid.SetRowSpan(dragLayer, 2); Grid.SetColumnSpan(dragLayer, 3); root.Children.Add(dragLayer);
        // keys reach the builder from anywhere in the window (not while typing in a field)
        var me = root;
        EventHandler<KeyEventArgs> h = (_, e) => { if (exportOpen != null) { if (e.Key == Key.Escape) { CloseExport(); e.Handled = true; } return; } OnKey(null, e); };
        me.AttachedToVisualTree += (_, _) => TopLevel.GetTopLevel(me)?.AddHandler(InputElement.KeyDownEvent, h, RoutingStrategies.Bubble);
        me.DetachedFromVisualTree += (_, ev) => (ev.Root as TopLevel)?.RemoveHandler(InputElement.KeyDownEvent, h);
        DrawPalette(); DrawStage(); DrawProps();
        return root;
    }
    static Border Side() => U.Box(null, "Bg", "Out", AppTheme.R);
    static void Draw() { if (root?.Parent != null) W.RenderContent(); }
    public static void Closed() { if (saveTimer?.IsEnabled == true) { saveTimer.Stop(); SaveNow(); } root = null; }

    static Border Btn(string text, Action click, string? tip = null, bool primary = false, bool risky = false) => U.Btn(text, click, risky, primary, 28, null, tip);
    static Border Seg(IList<(string v, string name)> opts, string cur, Action<string> pick) {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (v, name) in opts) {
            var t = U.T(name, 12, v == cur ? 1 : .6);
            var b = new Border { Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(6), Child = t, Background = Brushes.Transparent }.Hand();
            if (v == cur) b.Bg("Main");
            b.Click(() => pick(v)); row.Children.Add(b);
        }
        var box = U.Box(row, "Bg", "Out", 8); box.Padding = new Thickness(2); box.HorizontalAlignment = HorizontalAlignment.Left;
        return box;
    }

    /* ---------- dragging ---------- */
    // drag kinds: ("new", t) | ("item", id) | ("box", id) | ("newbox") | ("newtab")
    record Drag(string K, string T = "", long Id = 0);
    record Zone(Control C, string Kind, Func<Point, int>? Slot, Action<Drag, int> Drop, Func<Drag, bool> Accepts, Func<int, double>? LineY);
    static readonly List<Zone> zones = new();
    static Drag? dragging; static Point dragStart; static bool dragMoved; static Zone? hot; static int hotAt;
    static void Draggable(Control c, Func<Drag> make, Action click) {
        c.PointerPressed += (_, e) => {
            if (!e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return;
            dragging = make(); dragMoved = false; dragStart = e.GetPosition(root); e.Pointer.Capture(c); e.Handled = true;
        };
        c.PointerMoved += (_, e) => {
            if (dragging == null || root == null) return;
            var p = e.GetPosition(root);
            if (!dragMoved && Math.Abs(p.X - dragStart.X) + Math.Abs(p.Y - dragStart.Y) < 5) return;
            dragMoved = true; Hover(p);
        };
        c.PointerReleased += (_, e) => {
            var d = dragging; dragging = null; e.Pointer.Capture(null);
            if (d == null) return;
            if (!dragMoved) { ClearDrop(); click(); return; }
            var z = hot; int at = hotAt; ClearDrop();
            if (z != null) z.Drop(d, at);
        };
        c.PointerCaptureLost += (_, _) => { if (dragging != null) { dragging = null; ClearDrop(); } };
    }
    static void Hover(Point p) {
        if (root == null || dragLayer == null || dragging == null) return;
        Zone? best = null; double bestArea = double.MaxValue; Rect bestR = default;
        foreach (var z in zones) {
            if (!z.Accepts(dragging) || z.C.GetVisualRoot() == null) continue;
            var tl = z.C.TranslatePoint(new Point(0, 0), root); if (tl == null) continue;
            var r = new Rect(tl.Value, z.C.Bounds.Size);
            if (r.Contains(p) && r.Width * r.Height < bestArea) { best = z; bestArea = r.Width * r.Height; bestR = r; }
        }
        hot = best; dragLayer.Children.Clear();
        if (best == null) return;
        var accent = Br(P.Acc);
        if (best.Slot != null && best.LineY != null) {
            hotAt = best.Slot(p - bestR.Position);
            var y = bestR.Y + best.LineY(hotAt);
            var line = new Border { Width = bestR.Width, Height = 2, CornerRadius = new CornerRadius(2), Background = accent, BoxShadow = new BoxShadows(new BoxShadow { Blur = 6, Color = AppTheme.Parse(P.Acc) }) };
            Canvas.SetLeft(line, bestR.X); Canvas.SetTop(line, y - 1); dragLayer.Children.Add(line);
        } else {
            hotAt = 0;
            var o = new Border { Width = bestR.Width, Height = bestR.Height, BorderBrush = accent, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(Rad) };
            Canvas.SetLeft(o, bestR.X); Canvas.SetTop(o, bestR.Y); dragLayer.Children.Add(o);
        }
    }
    static void ClearDrop() { hot = null; dragLayer?.Children.Clear(); }
    /// index among `kids` (children of `parent`) the y position falls before, and where its line goes
    static Func<Point, int> SlotIn(Panel parent, Func<IEnumerable<Control>> kids) => p => {
        var list = kids().ToList();
        for (int i = 0; i < list.Count; i++) { var tl = list[i].TranslatePoint(new Point(0, 0), parent); if (tl != null && p.Y < tl.Value.Y + list[i].Bounds.Height / 2) return i; }
        return list.Count;
    };
    static Func<int, double> LineIn(Panel parent, Func<IEnumerable<Control>> kids) => i => {
        var list = kids().ToList();
        if (list.Count == 0) return 4;
        if (i < list.Count) { var tl = list[i].TranslatePoint(new Point(0, 0), parent); return (tl?.Y ?? 0) - (i == 0 ? 2 : 4); }
        var last = list[^1]; var lt = last.TranslatePoint(new Point(0, 0), parent); return (lt?.Y ?? 0) + last.Bounds.Height + 4;
    };

    /* ---------- palette ---------- */
    static void DrawPalette() {
        if (pal == null) return;
        var p = new StackPanel { Spacing = 4, Margin = new Thickness(8) };
        TextBlock H(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5); x.LetterSpacing = .6; x.Margin = new Thickness(2, p.Children.Count == 0 ? 0 : 6, 2, 2); return x; }
        Border Item(string name, string icon, Func<Drag> d, Action click) {
            var b = U.Box(U.H(8, Icons.Make(icon, 14, "Acc"), U.T(name, 12)), "Main", "Main", 8); b.MinHeight = 30; b.Padding = new Thickness(8, 0);
            b.Child!.VerticalAlignment = VerticalAlignment.Center; b.Hover("Main", "Acc"); b.Cursor = new Cursor(StandardCursorType.SizeAll);
            Draggable(b, d, click);
            return b;
        }
        p.Children.Add(H("Layout"));
        p.Children.Add(Item("Tab", "panel-top", () => new Drag("newtab"), AddTab));
        p.Children.Add(Item("Groupbox", "square", () => new Drag("newbox"), () => AddBox()));
        p.Children.Add(H("Elements"));
        foreach (var (t, k) in UiBuild.Kinds) p.Children.Add(Item(k.Name, k.Icon, () => new Drag("new", t), () => AddItem(t)));
        var hint = U.T("Click to add, or drag into the preview", 11, .45, wrap: true); hint.Margin = new Thickness(0, 6, 0, 0); p.Children.Add(hint);
        pal.Child = U.Scroll(p);
    }

    /* ---------- the preview ---------- */
    static ScrollViewer? pageScroll;
    static void DrawStage() {
        if (stage == null) return;
        var keep = pageScroll?.Offset ?? default;
        zones.Clear();
        var pp = P; double rad = Rad; var sel = Sel;
        bool Is(string k, long id) => sel is { } s && s.k == k && s.id == id;
        var bgB = Br(pp.Bg); var mainB = Br(pp.Main); var outB = Br(pp.Out); var fontB = Br(pp.Font); var accB = Br(pp.Acc);
        TextBlock T(string t, double size = 13, double op = 1, bool bold = false, IBrush? fg = null, bool wrap = false) => new() { Text = t, FontSize = size, Opacity = op, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, Foreground = fg ?? fontB, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Border Bx(Control? c, IBrush bg, double r, double pad = 0) => new() { Child = c, Background = bg, BorderBrush = outB, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(r), Padding = new Thickness(pad) };
        Control Ic(string n, double s, IBrush b) => Icons.Make(n, s, null, b);
        Grid Row(params Control[] kids) { var g = new Grid(); for (int i = 0; i < kids.Length; i++) { g.ColumnDefinitions.Add(new ColumnDefinition(kids[i].Tag as string == "*" ? GridLength.Star : GridLength.Auto)); if (i > 0) kids[i].Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(kids[i], i); g.Children.Add(kids[i]); } return g; }
        TC Star<TC>(TC c) where TC : Control { c.Tag = "*"; return c; }

        Control ItemView(JsonObject it) {
            var t = it.Str("t"); bool risky = it.Bool("risky"); var riskyB = Br("#ff3d3d");
            switch (t) {
                case "toggle": case "checkbox": {
                    bool on = it.Bool("def"); var text = Star(T(it.Str("text"), 13, on ? 1 : .6, fg: risky ? riskyB : null));
                    if (t == "checkbox") {
                        var cb = Bx(on ? Ic("check", 12, Brushes.White) : null, on ? accB : mainB, 4); cb.Width = cb.Height = 18; if (cb.Child != null) cb.Child.HorizontalAlignment = HorizontalAlignment.Center;
                        return Row(cb, text);
                    }
                    var knob = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = fontB, Opacity = on ? 1 : .5, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(on ? 16 : 2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    var sw = Bx(knob, on ? accB : mainB, 9); sw.Width = 32; sw.Height = 18;
                    return Row(text, sw);
                }
                case "button": {
                    var b = Bx(T(it.Str("text"), 13, 1, fg: risky ? riskyB : null), mainB, rad == 4 ? 4 : 8); b.Height = 28; ((Control)b.Child!).HorizontalAlignment = HorizontalAlignment.Center; return b;
                }
                case "slider": {
                    double min = it.Num("min"), max = it.Num("max"), def = it.Num("def"); int r = (int)it.Num("round");
                    string F(double v) => v.ToString("F" + Math.Clamp(r, 0, 6), System.Globalization.CultureInfo.InvariantCulture);
                    var top = Row(Star(T(it.Str("text"), 13, .8)), T(F(def) + "/" + F(max) + it.Str("suffix"), 13, .8));
                    var fill = new Border { CornerRadius = new CornerRadius(7), Background = accB, HorizontalAlignment = HorizontalAlignment.Left };
                    var bar = Bx(fill, mainB, 7); bar.Height = 14; bar.ClipToBounds = true;
                    double pc = max > min ? Math.Clamp((def - min) / (max - min), 0, 1) : 0;
                    bar.SizeChanged += (_, _) => fill.Width = Math.Max(0, (bar.Bounds.Width - 2) * pc);
                    return new StackPanel { Spacing = 5, Children = { top, bar } };
                }
                case "input": {
                    var v = it.Str("def"); var box = Bx(T(v != "" ? v : it.Str("ph"), 13, v != "" ? 1 : .45), mainB, rad == 4 ? 4 : 8); box.Height = 28; box.Padding = new Thickness(8, 0);
                    var sp = new StackPanel { Spacing = 5 }; if (it.Str("text") != "") sp.Children.Add(T(it.Str("text"), 13, .8)); sp.Children.Add(box); return sp;
                }
                case "dropdown": {
                    var d = UiBuild.Strings(it["def"]); var v = d.Count > 0 ? string.Join(", ", d) : "---";
                    var box = Bx(Row(Star(T(v)), Ic("chevron-down", 16, fontB)), mainB, rad == 4 ? 4 : 8); box.Height = 28; box.Padding = new Thickness(8, 0);
                    var sp = new StackPanel { Spacing = 5 }; if (it.Str("text") != "") sp.Children.Add(T(it.Str("text"), 13, .8)); sp.Children.Add(box); return sp;
                }
                case "label": return T(it.Str("text"), 13, .8, wrap: it.Bool("wrap"));
                case "divider": return new Border { Height = 1, Background = outB, Margin = new Thickness(0, 2) };
                case "keybind": {
                    var k = it.Str("key"); var kb = Bx(T(k == "" ? "None" : LayoutView.KeyShow.TryGetValue(k, out var ks) ? ks : k, 11, .8), mainB, 4); kb.MinWidth = 22; kb.Height = 18; kb.Padding = new Thickness(6, 0); ((Control)kb.Child!).HorizontalAlignment = HorizontalAlignment.Center;
                    return Row(Star(T(it.Str("text"), 13, .8)), kb);
                }
                case "color": {
                    var sw = Bx(null, Br(it.Str("color", "#ffffff")), 4); sw.Width = sw.Height = 18;
                    return Row(Star(T(it.Str("text"), 13, .8)), sw);
                }
            }
            return T(t, 13, .5);
        }
        Border Selectable(Control c, bool on, double pad, double r) {
            var w = new Border { Child = c, Padding = new Thickness(pad), Margin = new Thickness(-pad), CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(1.5), BorderBrush = on ? accB : Brushes.Transparent, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            if (!on) { w.PointerEntered += (_, _) => w.BorderBrush = Br(pp.Acc, .55); w.PointerExited += (_, _) => w.BorderBrush = Brushes.Transparent; }
            return w;
        }
        Control Empty(string text, Action click) {
            var e = new Border { BorderBrush = outB, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 14), Opacity = .45, Background = Brushes.Transparent, Child = T(text, 12), Cursor = new Cursor(StandardCursorType.Hand) };
            ((Control)e.Child!).HorizontalAlignment = HorizontalAlignment.Center; e.Click(click); return e;
        }
        Control BoxView(JsonObject tab, JsonObject b) {
            long id = b.Long("id");
            var head = new Border { Height = 34, Padding = new Thickness(12, 0), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = outB, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center } };
            var hs = (StackPanel)head.Child;
            if (b.Str("icon") != "") hs.Children.Add(Ic(b.Str("icon"), 16, accB));
            hs.Children.Add(T(b.Str("name") is { Length: > 0 } n ? n : "Groupbox", 15));
            Draggable(head, () => new Drag("box", Id: id), () => Select("box", id));
            var body = new StackPanel { Spacing = 8, Margin = new Thickness(7), Background = Brushes.Transparent };
            var itemViews = new List<Control>();
            foreach (var it in UiBuild.Items(b)) {
                long iid = it.Long("id");
                var w = Selectable(ItemView(it), Is("item", iid), 3, 4);
                if (it.Str("tip") != "") ToolTip.SetTip(w, it.Str("tip"));
                Draggable(w, () => new Drag("item", Id: iid), () => Select("item", iid));
                body.Children.Add(w); itemViews.Add(w);
            }
            if (b.Arr("items").Count == 0) body.Children.Add(Empty("Drop elements here", () => Select("box", id)));
            body.PointerPressed += (_, e) => { if (e.Source == body) Select("box", id); };
            zones.Add(new Zone(body, "items", SlotIn(body, () => itemViews), (d, at) => { if (d.K == "new") AddItem(d.T, b, at); else MoveItem(d.Id, b, at); }, d => d.K is "item" or "new", LineIn(body, () => itemViews)));
            var g = new Border { Background = bgB, BorderBrush = Is("box", id) ? accB : outB, BorderThickness = new Thickness(Is("box", id) ? 1.5 : 1), CornerRadius = new CornerRadius(rad), Child = new StackPanel { Children = { head, body } } };
            return g;
        }

        // window: title + search, tabs on the left, two columns of groupboxes, footer
        var win = st.Obj("win");
        var ttl = new Border { BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = Is("win", 0) || sel is { k: "win" } ? accB : outB, Padding = new Thickness(12, 0), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            Child = Row(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Background = accB }, Star(T(win.Str("title") is { Length: > 0 } wt ? wt : "Title", 13, 1, bold: true))) }.Tip("Window settings");
        if (sel is { k: "win" }) { ttl.BorderThickness = new Thickness(1.5); ttl.CornerRadius = new CornerRadius(rad, 0, 0, 0); }
        ttl.Click(() => Select("win"));
        var srch = Bx(Row(Ic("search", 14, fontB), T("Search", 13)), mainB, rad == 4 ? 4 : 8); srch.Height = 28; srch.Padding = new Thickness(10, 0); srch.Margin = new Thickness(10, 0); srch.Opacity = .6; srch.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*") }; Grid.SetColumn(srch, 1); top.Children.Add(ttl); top.Children.Add(srch);
        var topB = new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = outB, Child = top };

        var tabs = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6) };
        var cur = CurTab;
        foreach (var t in UiBuild.Tabs(st)) {
            long tid = t.Long("id"); bool on = tid == cur.Long("id");
            var b = new Border { MinHeight = 38, Padding = new Thickness(12, 0), Margin = new Thickness(on ? 0 : 5, 0), CornerRadius = new CornerRadius(rad), Opacity = on ? 1 : .5, Background = on ? mainB : Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
                BorderThickness = new Thickness(1.5), BorderBrush = Is("tab", tid) ? accB : Brushes.Transparent,
                Child = Row(Ic(t.Str("icon") is { Length: > 0 } ic ? ic : "layers", 16, fontB), Star(T(t.Str("name") is { Length: > 0 } tn ? tn : "Tab"))) };
            if (!on) { b.PointerEntered += (_, _) => b.Opacity = .8; b.PointerExited += (_, _) => b.Opacity = .5; }
            b.Click(() => { st["tab"] = tid; Select("tab", tid); });
            var tabRef = t;
            zones.Add(new Zone(b, "tab", null, (d, _) => { if (FindBox(d.Id) is { } f) MoveBox(d.Id, tabRef, UiBuild.Right(f.B) ? "right" : "left", null); }, d => d.K == "box", null));
            tabs.Children.Add(b);
        }
        var plus = new Border { Margin = new Thickness(8, 4), Height = 28, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = outB, Opacity = .5, Background = Brushes.Transparent, Child = T("+ Tab", 12), Cursor = new Cursor(StandardCursorType.Hand) };
        ((Control)plus.Child!).HorizontalAlignment = HorizontalAlignment.Center;
        plus.PointerEntered += (_, _) => { plus.Opacity = 1; plus.BorderBrush = accB; }; plus.PointerExited += (_, _) => { plus.Opacity = .5; plus.BorderBrush = outB; };
        plus.Click(AddTab); tabs.Children.Add(plus);
        var tabsScroll = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var tabsB = new Border { BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = outB, Child = tabsScroll };
        zones.Add(new Zone(tabsB, "tabs", null, (_, _) => AddTab(), d => d.K == "newtab", null));

        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        foreach (var side in new[] { "left", "right" }) {
            var col = new StackPanel { Spacing = 6, MinHeight = 120, Background = Brushes.Transparent };
            var boxViews = new List<Control>();
            foreach (var b in UiBuild.Boxes(cur).Where(x => (UiBuild.Right(x) ? "right" : "left") == side)) { var v = BoxView(cur, b); col.Children.Add(v); boxViews.Add(v); }
            if (boxViews.Count == 0) { var s2 = side; col.Children.Add(Empty("Drop a groupbox here", () => AddBox(s2, cur))); }
            var sd = side; var tabRef = cur;
            zones.Add(new Zone(col, "boxes", SlotIn(col, () => boxViews), (d, at) => { if (d.K == "newbox") AddBox(sd, tabRef, at); else MoveBox(d.Id, tabRef, sd, at); }, d => d.K is "box" or "newbox", LineIn(col, () => boxViews)));
            if (side == "right") { col.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(col, 1); }
            cols.Children.Add(col);
        }
        pageScroll = new ScrollViewer { Content = new Border { Padding = new Thickness(8), Child = cols }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var mid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*") }; Grid.SetColumn(pageScroll, 1); mid.Children.Add(tabsB); mid.Children.Add(pageScroll);
        var foot = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = outB, Child = T(win.Str("footer"), 12, .6) }; ((Control)foot.Child!).HorizontalAlignment = HorizontalAlignment.Center;
        var grid = new Grid { RowDefinitions = new RowDefinitions("44,*,26") };
        Grid.SetRow(mid, 1); Grid.SetRow(foot, 2); grid.Children.Add(topB); grid.Children.Add(mid); grid.Children.Add(foot);
        var w = new Border { Background = bgB, BorderBrush = outB, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(rad), ClipToBounds = true, Child = grid };
        TextElement.SetForeground(w, fontB);
        stage.Child = w;
        Dispatcher.UIThread.Post(() => { if (pageScroll != null) pageScroll.Offset = keep; }, DispatcherPriority.Loaded);
    }

    /* ---------- properties ---------- */
    static void DrawProps() {
        if (props == null) return;
        var p = new StackPanel { Spacing = 10, Margin = new Thickness(10) };
        var s = Sel; string k = s?.k ?? "win";
        void Set(JsonObject obj, string key, JsonNode? v, bool redraw = false) { Change((s != null ? s.Value.k + s.Value.id : "win") + key); obj[key] = v; Save(); if (redraw) Draw(); else DrawStage(); }
        Control Field(string label, Control node, Control? note = null) { var f = new StackPanel { Spacing = 5, Children = { U.T(label, 11, .6, wrap: true), node } }; if (note != null) f.Children.Add(note); p.Children.Add(f); return f; }
        TextBox Box(string text, bool multi = false, bool mono = false) {
            var b = new TextBox { Text = text, FontSize = 12, MinHeight = 28, Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(8), VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center };
            if (multi) { b.AcceptsReturn = true; b.TextWrapping = TextWrapping.NoWrap; b.MinHeight = mono ? 96 : 74; b.MaxHeight = 240; }
            if (mono) { b.AcceptsTab = true; b.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono"); }
            return b;
        }
        TextBox Text(string label, JsonObject obj, string key, string? ph = null, Func<string, string>? fix = null) {
            var b = Box(obj.Str(key)); if (ph != null) b.Watermark = ph;
            b.TextChanged += (_, _) => { var v = b.Text ?? ""; if (fix != null) { var f = fix(v); if (f != v) { b.Text = f; return; } } if (v != obj.Str(key)) Set(obj, key, v); };
            Field(label, b); return b;
        }
        Control Num(string label, JsonObject obj, string key, Action? after = null) {
            var b = Box(obj.Num(key).ToString(System.Globalization.CultureInfo.InvariantCulture));
            b.TextChanged += (_, _) => { if (double.TryParse(b.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v != obj.Num(key)) { Set(obj, key, v); after?.Invoke(); } };
            return new StackPanel { Spacing = 5, Children = { U.T(label, 11, .6), b } };
        }
        void Sw(string label, JsonObject obj, string key, bool redraw = false) {
            var sw = new SwitchView { On = obj.Bool(key) }; var t = U.T(label, 13, obj.Bool(key) ? 1 : .6, wrap: true).Star();
            var r = U.Row(8, t, sw); r.MinHeight = 22; r.Background = Brushes.Transparent; r.Hand();
            r.Click(() => { bool v = !obj.Bool(key); sw.On = v; t.Opacity = v ? 1 : .6; Set(obj, key, v, redraw); });
            p.Children.Add(r);
        }
        void Actions(params (string text, Action f, bool risky)[] list) {
            var g = new Grid();
            for (int i = 0; i < list.Length; i++) { g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); var b = Btn(list[i].text, list[i].f, risky: list[i].risky); if (i > 0) b.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(b, i); g.Children.Add(b); }
            p.Children.Add(g);
        }
        void Title(string t) => p.Children.Add(U.T(t, 14, bold: true));
        string Digits(string v) => Regex.Replace(v, @"\D", "");

        if (k == "win" || (k == "tab" && UiBuild.Tabs(st).All(x => x.Long("id") != s!.Value.id)) || (k == "box" && FindBox(s!.Value.id) == null) || (k == "item" && FindItem(s!.Value.id) == null)) {
            var win = st.Obj("win"); if (st["win"] == null) st["win"] = win;
            Title("Window");
            Text("Title", win, "title");
            Text("Footer", win, "footer");
            Text("Icon (Roblox image ID)", win, "icon", "95816097006870", Digits);
            Sw("UI Settings tab (themes, configs, menu key)", win, "settings");
            Text("Config folder", win, "folder", null, v => Regex.Replace(v, @"[\\:*?""<>|]", ""));
        } else if (k == "tab") {
            var t = UiBuild.Tabs(st).First(x => x.Long("id") == s!.Value.id);
            Title("Tab");
            Text("Name", t, "name");
            Text("Icon (lucide.dev name)", t, "icon", "house");
            Actions(("Move up", () => Shift(-1), false), ("Move down", () => Shift(1), false));
            if (TabsA.Count > 1) Actions(("Duplicate", Duplicate, false), ("Delete", Remove, true)); else Actions(("Duplicate", Duplicate, false));
        } else if (k == "box") {
            var f = FindBox(s!.Value.id)!;
            Title("Groupbox");
            Text("Name", f.B, "name");
            Text("Icon (lucide.dev name)", f.B, "icon", "boxes");
            Field("Side", Seg([("left", "Left"), ("right", "Right")], UiBuild.Right(f.B) ? "right" : "left", v => { if (v != (UiBuild.Right(f.B) ? "right" : "left")) MoveBox(f.B.Long("id"), f.T, v, null); }));
            Actions(("Move up", () => Shift(-1), false), ("Move down", () => Shift(1), false));
            Actions(("Duplicate", Duplicate, false), ("Delete", Remove, true));
        } else {
            var it = FindItem(s!.Value.id)!.It; var t = it.Str("t");
            Title(UiBuild.KindOf(t).Name);
            if (t != "divider") Text("Text", it, "text");
            if (UiBuild.HasFlag.Contains(t)) {
                var warn = U.T("", 11, 1, fg: "Risky");
                void Check() { warn.Text = UiBuild.AllItems(st).Any(x => x != it && x.Str("flag") == it.Str("flag")) ? "Another element already uses this ID" : it.Str("flag") == "" ? "Needs an ID" : ""; warn.IsVisible = warn.Text != ""; }
                var fb = Text("ID (Toggles / Options key)", it, "flag", null, v => Regex.Replace(v, "[^A-Za-z0-9_]", ""));
                ((StackPanel)p.Children[^1]).Children.Add(warn); Check(); fb.TextChanged += (_, _) => Check();
            }
            if (UiBuild.HasTip.Contains(t)) Text("Tooltip", it, "tip");
            switch (t) {
                case "toggle": case "checkbox": Sw("On by default", it, "def"); Sw("Risky (red text)", it, "risky"); break;
                case "button": Sw("Risky (red text)", it, "risky"); Sw("Double click to confirm", it, "dbl"); break;
                case "slider": {
                    void Keep() { if (it.Num("def") < it.Num("min")) it["def"] = it.Num("min"); if (it.Num("def") > it.Num("max")) it["def"] = it.Num("max"); DrawStage(); }
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
                    var cells = new[] { Num("Min", it, "min", Keep), Num("Max", it, "max", Keep), Num("Default", it, "def", Keep), Num("Decimals", it, "round", () => { it["round"] = Math.Clamp(Math.Round(it.Num("round")), 0, 6); Keep(); }) };
                    for (int i = 0; i < 4; i++) { Grid.SetColumn(cells[i], i % 2); Grid.SetRow(cells[i], i / 2); cells[i].Margin = new Thickness(i % 2 == 1 ? 8 : 0, i >= 2 ? 8 : 0, 0, 0); g.Children.Add(cells[i]); }
                    p.Children.Add(g);
                    Text("Suffix", it, "suffix", "%");
                    break;
                }
                case "input": Text("Default", it, "def"); Text("Placeholder", it, "ph"); Sw("Numbers only", it, "num"); Sw("Only when Enter is pressed", it, "fin"); break;
                case "dropdown": {
                    var ta = Box(string.Join("\n", UiBuild.Strings(it["values"])), multi: true);
                    var holder = new StackPanel();
                    void Defaults() {
                        holder.Children.Clear();
                        var cur = UiBuild.Strings(it["def"]); var wrap = new WrapPanel();
                        foreach (var v in UiBuild.Strings(it["values"])) {
                            var on = cur.Contains(v); var b = new Border { Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(6), Child = U.T(v, 12, on ? 1 : .6), Background = Brushes.Transparent, BorderThickness = new Thickness(1) }.Hand();
                            if (on) { b.Bg("Main"); b.Edge("Acc"); } else b.Edge("Out");
                            var val = v;
                            b.Click(() => {
                                Change();
                                if (it.Bool("multi")) { var set = UiBuild.Strings(it["def"]).ToHashSet(); if (!set.Add(val)) set.Remove(val); it["def"] = new JsonArray(UiBuild.Strings(it["values"]).Where(set.Contains).Select(x => (JsonNode)x).ToArray()); }
                                else it["def"] = val;
                                Save(); DrawStage(); Defaults();
                            });
                            wrap.Children.Add(b);
                        }
                        holder.Children.Add(new StackPanel { Spacing = 5, Children = { U.T("Default", 11, .6), wrap } });
                    }
                    ta.TextChanged += (_, _) => {
                        var vals = (ta.Text ?? "").Split('\n').Select(x => x.Trim()).Where(x => x != "").ToList();
                        if (vals.SequenceEqual(UiBuild.Strings(it["values"]))) return;
                        Change("vals" + it.Long("id")); it["values"] = new JsonArray(vals.Select(x => (JsonNode)x).ToArray());
                        if (it.Bool("multi")) it["def"] = new JsonArray(UiBuild.Strings(it["def"]).Where(vals.Contains).Select(x => (JsonNode)x).ToArray());
                        else if (!vals.Contains(it.Str("def"))) it["def"] = vals.FirstOrDefault() ?? "";
                        Save(); DrawStage(); Defaults();
                    };
                    Field("Options (one per line)", ta);
                    var msw = new SwitchView { On = it.Bool("multi") }; var mt = U.T("Pick more than one", 13, it.Bool("multi") ? 1 : .6).Star();
                    var mr = U.Row(8, mt, msw); mr.Background = Brushes.Transparent; mr.Hand();
                    mr.Click(() => {
                        Change(); bool m = !it.Bool("multi"); it["multi"] = m;
                        var d = UiBuild.Strings(it["def"]).Where(v => UiBuild.Strings(it["values"]).Contains(v)).ToList();
                        it["def"] = m ? new JsonArray(d.Select(x => (JsonNode)x).ToArray()) : (JsonNode)(d.FirstOrDefault() ?? UiBuild.Strings(it["values"]).FirstOrDefault() ?? "");
                        Save(); Draw();
                    });
                    p.Children.Add(mr); p.Children.Add(holder); Defaults();
                    break;
                }
                case "label": Sw("Wrap long text", it, "wrap"); break;
                case "keybind": {
                    string Show() { var key = it.Str("key"); return key == "" ? "None" : LayoutView.KeyShow.TryGetValue(key, out var ks) ? ks : key; }
                    Border? kb = null;
                    kb = Btn(Show(), () => {
                        ((TextBlock)((Border)kb!).Child!).Text = "Press a key..."; kb.Edge("Acc");
                        W.ListenKey(name => { if (name != null) Set(it, "key", name); DrawProps(); });
                    }, "Click, then press a key (Esc for none)");
                    kb.HorizontalAlignment = HorizontalAlignment.Left; kb.MinWidth = 70;
                    Field("Key", kb);
                    Field("Mode", Seg([("Toggle", "Toggle"), ("Hold", "Hold"), ("Always", "Always")], it.Str("mode", "Toggle"), v => { Set(it, "mode", v); DrawProps(); }));
                    break;
                }
                case "color": {
                    var sw = new Border { Width = 60, Height = 30, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Background = Br(it.Str("color", "#ffffff")), HorizontalAlignment = HorizontalAlignment.Left }.Edge("Out").Hand();
                    sw.Click(() => {
                        var view = new ColorView { Color = AppTheme.Parse(it.Str("color", "#ffffff")), IsAlphaVisible = false, Width = 300, Height = 330 };
                        view.ColorChanged += (_, ev) => { var c = ev.NewColor; sw.Background = new SolidColorBrush(c); Set(it, "color", $"#{c.R:x2}{c.G:x2}{c.B:x2}"); };
                        var pop = new Popup { PlacementTarget = sw, Placement = PlacementMode.Bottom, IsLightDismissEnabled = true, Child = U.Box(view, "Main", "Out", 8, 6) };
                        W.Overlay(pop);
                    });
                    Field("Default colour", sw);
                    break;
                }
            }
            if (t is not ("label" or "divider")) {
                var ta = Box(it["cb"] is JsonValue cv && cv.TryGetValue<string>(out var cbs) ? cbs : UiBuild.DefaultCb(it), multi: true, mono: true);
                ta.Watermark = "-- Lua, runs when it changes";
                ta.TextChanged += (_, _) => { if ((ta.Text ?? "") != (it["cb"] is JsonValue v && v.TryGetValue<string>(out var x) ? x : UiBuild.DefaultCb(it))) Set(it, "cb", ta.Text ?? ""); };
                Field(t == "button" ? "When pressed (Lua)" : "When it changes (Lua, the new value is Value)", ta);
            }
            Actions(("Move up", () => Shift(-1), false), ("Move down", () => Shift(1), false));
            Actions(("Duplicate", Duplicate, false), ("Delete", Remove, true));
        }
        props.Child = U.Scroll(p);
    }

    static void OnKey(object? sender, KeyEventArgs e) {
        if (e.Handled || e.Source is TextBox || TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is TextBox) return;
        bool mod = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (mod && e.Key == Key.Z) { e.Handled = true; if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Redo(); else Undo(); }
        else if (mod && e.Key == Key.Y) { e.Handled = true; Redo(); }
        else if (mod && e.Key == Key.D) { e.Handled = true; Duplicate(); }
        else if (e.Key is Key.Delete or Key.Back) { if (Sel is { } s && s.k != "win") { e.Handled = true; Remove(); } }
        else if (e.Key == Key.Escape) Select(null);
    }

    static async void Import() {
        var top = TopLevel.GetTopLevel(root); if (top == null) return;
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a UI Builder layout", FileTypeFilter = [new FilePickerFileType("Layout") { Patterns = ["*.json"] }] });
        if (picked.Count == 0) return;
        try {
            await using var s = await picked[0].OpenReadAsync(); using var r = new StreamReader(s);
            var j = JsonNode.Parse(await r.ReadToEndAsync()) as JsonObject; var lay = j?["layout"] as JsonObject ?? j;
            if (!UiBuild.Valid(lay)) throw new Exception();
            Change();
            var win = UiBuild.Fresh().Obj("win"); foreach (var (k, v) in lay!.Obj("win")) win[k] = v?.DeepClone();
            var tabs = (JsonArray)lay.Arr("tabs").DeepClone();
            st = new JsonObject { ["lib"] = lay.Str("lib", "rhyolite"), ["win"] = win, ["tabs"] = tabs, ["tab"] = ((JsonObject)tabs[0]!).Long("id"), ["sel"] = null };
            UiBuild.Uid = UiBuild.MaxId(st) + 1; Save(); Draw();
        } catch { W.Toast("That isn't a UI Builder layout"); }
    }

    /* ---------- export ---------- */
    static Control? exportOpen;
    static void CloseExport() { if (exportOpen != null) { (exportOpen.Parent as Panel)?.Children.Remove(exportOpen); exportOpen = null; } }
    static void OpenExport() {
        CloseExport();
        var target = UiBuild.Targets.Any(t => t.Id == st.Str("target")) ? st.Str("target") : st.Str("lib", "rhyolite");
        var list = new StackPanel { Spacing = 3, Margin = new Thickness(6) };
        var code = new SelectableTextBlock { FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono"), FontSize = 12, LineHeight = 18.6, Margin = new Thickness(14, 12), Foreground = new SolidColorBrush(Color.Parse("#d4d4d4")), TextWrapping = TextWrapping.NoWrap };
        var codeWrap = new ScrollViewer { Content = code, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.Parse("#141414")) };
        var note = U.T("", 12, .6, wrap: true);
        string txt = "";
        Border? copy = null;
        var edB = Btn("Open in Editor", () => { CloseExport(); Editor.OpenScript(st.Obj("win").Str("title") is { Length: > 0 } t ? t : "UI", txt); W.S.View = "editor"; W.RenderAll(); });
        var dl = Btn("Download", async () => {
            var tg = UiBuild.Targets.First(t => t.Id == target);
            var top = TopLevel.GetTopLevel(root); if (top == null) return;
            var f = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save the code", SuggestedFileName = UiBuild.Ident(st.Obj("win").Str("title"), "UI") + (target == "json" ? "" : "-" + tg.Name) + "." + tg.Ext, DefaultExtension = tg.Ext });
            if (f == null) return;
            try { await using var s = await f.OpenWriteAsync(); s.SetLength(0); await using var w = new StreamWriter(s); await w.WriteAsync(txt); W.Toast("Saved " + f.Name); } catch (Exception e) { W.Toast("Couldn't save it: " + e.Message); }
        });
        copy = Btn("Copy", async () => {
            var cb = TopLevel.GetTopLevel(root)?.Clipboard; if (cb != null) await cb.SetTextAsync(txt);
            ((TextBlock)copy!.Child!).Text = "Copied"; DispatcherTimer.RunOnce(() => ((TextBlock)copy.Child!).Text = "Copy", TimeSpan.FromMilliseconds(1200));
        }, primary: true);
        void Show() {
            txt = UiBuild.Export(st, target);
            Highlight(code, txt, target == "json");
            note.Text = UiBuild.Notes.TryGetValue(target, out var n) ? n : "";
            edB.IsVisible = target != "json";
            list.Children.Clear();
            foreach (var t in UiBuild.Targets) {
                bool on = t.Id == target; var id = t.Id;
                var b = new Border { Height = 32, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Opacity = on ? 1 : .6, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                    Child = U.Row(6, U.T(t.Name, 13).Star(), U.T(t.Lang, 10, .6)) }.Hand();
                if (on) { b.Bg("Main"); b.Edge("Acc"); } else { b.PointerEntered += (_, _) => { b.Opacity = .9; b.Bg("Main"); }; b.PointerExited += (_, _) => { b.Opacity = .6; b.Background = Brushes.Transparent; }; }
                b.Click(() => { target = id; st["target"] = id; Save(); Show(); });
                list.Children.Add(b);
            }
        }
        var head = U.Row(8, U.T("Export", 14, bold: true).Star(), Btn("Close", CloseExport)); head.Margin = new Thickness(12, 10);
        var foot = U.Row(8, note.Star(), edB, dl, copy); foot.Margin = new Thickness(12, 10);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("160,*"), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var headB = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = head }.Edge("Out"); Grid.SetColumnSpan(headB, 2);
        var footB = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = foot }.Edge("Out"); Grid.SetColumnSpan(footB, 2); Grid.SetRow(footB, 2);
        var listB = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = U.Scroll(list) }.Edge("Out"); Grid.SetRow(listB, 1);
        Grid.SetRow(codeWrap, 1); Grid.SetColumn(codeWrap, 1);
        grid.Children.Add(headB); grid.Children.Add(listB); grid.Children.Add(codeWrap); grid.Children.Add(footB);
        var m = U.Box(grid, "Bg", "Out", AppTheme.R); m.ClipToBounds = true; m.MaxWidth = 980; m.MaxHeight = 660; m.Margin = new Thickness(24);
        m.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 20, Blur = 60, Color = Color.FromArgb(150, 0, 0, 0) });
        var ov = new Border { Background = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), Child = m };
        ov.PointerPressed += (_, e) => { if (e.Source == ov) CloseExport(); };
        exportOpen = ov; W.AddOverlay(ov);
        Show();
    }
    static readonly Regex LuaHl = new(@"(--[^\n]*)|(""(?:\\.|[^""\\\n])*"")|\b(local|function|end|return|if|then|else|elseif|for|in|do|while|not|and|or|nil|true|false)\b|\b(\d+(?:\.\d+)?)\b", RegexOptions.Compiled);
    static readonly Regex JsonHl = new(@"(""(?:\\.|[^""\\])*"")(\s*:)?|\b(true|false|null)\b|(-?\d+(?:\.\d+)?)", RegexOptions.Compiled);
    static void Highlight(SelectableTextBlock tb, string code, bool json) {
        var inl = new InlineCollection(); int last = 0;
        IBrush C(string c) => new SolidColorBrush(Color.Parse(c));
        void Plain(string s) { if (s.Length > 0) inl.Add(new Run(s)); }
        foreach (Match m in (json ? JsonHl : LuaHl).Matches(code)) {
            Plain(code[last..m.Index]); last = m.Index + m.Length;
            if (json) {
                if (m.Groups[1].Success) { inl.Add(new Run(m.Groups[1].Value) { Foreground = C(m.Groups[2].Success ? "#9cdcfe" : "#ce9178") }); Plain(m.Groups[2].Value); }
                else inl.Add(new Run(m.Value) { Foreground = C(m.Groups[3].Success ? "#c586c0" : "#b5cea8") });
            } else inl.Add(new Run(m.Value) { Foreground = C(m.Groups[1].Success ? "#6a9955" : m.Groups[2].Success ? "#ce9178" : m.Groups[3].Success ? "#c586c0" : "#b5cea8") });
        }
        Plain(code[last..]);
        tb.Inlines = inl;
    }
}
