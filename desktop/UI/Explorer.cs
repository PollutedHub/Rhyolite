using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Explorer (a tab while a bridge is connected): the game's instances as a tree, their properties, and for
/// scripts a Decompile button (Rhyolite Decomp, in the app). Arrow keys move through the tree (left / right fold).
public static class Explorer {
    static MainWindow W => MainWindow.I!;
    sealed class Node { public long Id; public string Name = "", Class = ""; public int N; public List<Node>? Kids; public bool Open, Loading; public int Shown = 300; public int Depth; }
    static readonly Dictionary<long, Node> nodes = new();
    static List<Node>? roots; static bool rootsLoading;
    static long selected; static JsonObject? props;
    static string search = ""; static List<JsonObject>? found; static bool searching;
    static string filter = "all", propFilter = "";
    static string device = "";
    static Panel? treeHost, propHost;
    static readonly List<Node> visible = new(); // the tree's rows in order (for the arrow keys)
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");

    static void Send(JsonObject m) { m["type"] = "explorer"; W.Send(m); }

    /// a different account is linked: start again
    static void CheckDevice() {
        var d = W.S.Player + "|" + W.S.UserId;
        if (d == device) return;
        device = d; nodes.Clear(); roots = null; selected = 0; props = null; found = null;
    }

    /* ---------- kinds of instance: icon, colour, filter group ---------- */
    static (string icon, string color, string group) Kind(string cls) => cls switch {
        "Script" => ("file-code", "#4ec9b0", "scripts"),
        "LocalScript" => ("file-code", "#56b6c2", "scripts"),
        "ModuleScript" => ("file-code-2", "#c586c0", "scripts"),
        "RemoteEvent" or "UnreliableRemoteEvent" => ("radio", "#e5c07b", "remotes"),
        "RemoteFunction" => ("radio-tower", "#d19a66", "remotes"),
        "BindableEvent" or "BindableFunction" => ("link", "#98c379", "remotes"),
        "Folder" => ("folder", "#d7ba7d", "other"),
        "Model" or "Actor" => ("box", "#61afef", "models"),
        "Part" or "MeshPart" or "UnionOperation" or "WedgePart" or "TrussPart" or "CornerWedgePart" or "SpawnLocation" or "Seat" or "VehicleSeat" => ("square", "#9cdcfe", "parts"),
        "Camera" => ("camera", "#9cdcfe", "other"),
        "Player" => ("user", "#56b6c2", "other"),
        "Humanoid" => ("person-standing", "#56b6c2", "models"),
        "Tool" => ("wrench", "#e5c07b", "models"),
        "Sound" or "SoundGroup" => ("music", "#e06c75", "other"),
        "Animation" or "Animator" or "AnimationController" => ("film", "#e06c75", "other"),
        "Decal" or "Texture" or "SurfaceAppearance" => ("image", "#c586c0", "parts"),
        "ParticleEmitter" or "Beam" or "Trail" or "Fire" or "Smoke" or "Sparkles" => ("sparkles", "#f78c6c", "parts"),
        "PointLight" or "SpotLight" or "SurfaceLight" => ("lightbulb", "#ffcb6b", "parts"),
        "Attachment" or "Weld" or "WeldConstraint" or "Motor6D" or "HingeConstraint" or "RopeConstraint" => ("anchor", "#82aaff", "parts"),
        "ScreenGui" or "SurfaceGui" or "BillboardGui" => ("monitor", "#c586c0", "gui"),
        "Frame" or "ScrollingFrame" or "CanvasGroup" => ("layout", "#c586c0", "gui"),
        "TextLabel" or "TextButton" or "TextBox" => ("type", "#c586c0", "gui"),
        "ImageLabel" or "ImageButton" or "ViewportFrame" => ("image", "#c586c0", "gui"),
        "UICorner" or "UIStroke" or "UIGradient" or "UIListLayout" or "UIGridLayout" or "UIPadding" or "UIScale" or "UIAspectRatioConstraint" => ("paintbrush", "#a78bfa", "gui"),
        _ when cls.EndsWith("Service") || cls is "Workspace" or "Players" or "Lighting" or "ReplicatedStorage" or "ReplicatedFirst" or "StarterGui" or "StarterPack" or "StarterPlayer" or "CoreGui" or "Teams" or "Chat" or "SoundService" => ("server", "#8b5cff", "other"),
        _ when cls.EndsWith("Value") => ("tag", "#b5cea8", "values"),
        _ => ("circle", "#8a8a8a", "other"),
    };
    /// a class's icon on a softly tinted square
    static Control Badge(string cls, double size = 20) {
        var (icon, col, _) = Kind(cls);
        var c = Color.Parse(col);
        var ic = Icons.Make(icon, size * .62, brush: new SolidColorBrush(c));
        ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .28), Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)), Child = ic };
    }
    static readonly (string id, string label)[] Filters = { ("all", "All"), ("scripts", "Scripts"), ("remotes", "Remotes"), ("models", "Models"), ("parts", "Parts"), ("gui", "UI"), ("values", "Values") };
    static bool Passes(Node n) => filter == "all" || Kind(n.Class).group == filter;

    public static Control Render() {
        CheckDevice();
        if (roots == null && !rootsLoading) { rootsLoading = true; Send(new JsonObject { ["op"] = "children" }); }
        // search: Enter looks through the whole game
        var box = new TextBox { Watermark = "Find anything by name or class (Enter)", Text = search, Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(9), Padding = new Thickness(32, 0, 10, 0) };
        var glass = Icons.Make("search", 15, "Font"); glass.Opacity = .5; glass.IsHitTestVisible = false; glass.HorizontalAlignment = HorizontalAlignment.Left; glass.VerticalAlignment = VerticalAlignment.Center; glass.Margin = new Thickness(11, 0, 0, 0);
        var searchBox = new Panel { Children = { box, glass } };
        box.TextChanged += (_, _) => { search = box.Text ?? ""; if (search.Trim() == "") { found = null; searching = false; DrawTree(); } };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && search.Trim() != "") { searching = true; found = null; DrawTree(); Send(new JsonObject { ["op"] = "search", ["query"] = search.Trim() }); } };
        var refresh = U.Btn("", () => { nodes.Clear(); roots = null; rootsLoading = true; found = null; Send(new JsonObject { ["op"] = "children" }); DrawTree(); }, height: 34, icon: "refresh-cw", tip: "Load the game's tree again");
        var collapse = U.Btn("", () => { foreach (var n in nodes.Values) n.Open = false; DrawTree(); }, height: 34, icon: "fold-vertical", tip: "Fold everything");
        var title = U.V(1, U.T("Explorer", 20, bold: true), U.T((W.S.Player ?? "").Trim('.', ' ') != "" ? "Linked to " + W.S.Player : "The game, live from the bridge", 11, .5));
        var head = U.Row(12, title, searchBox.Star(), collapse, refresh);
        head.Margin = new Thickness(0, 0, 8, 10);
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 8, 10) };
        foreach (var (id, label) in Filters) {
            bool on = filter == id;
            var chip = new Border { Child = U.T(label, 12, on ? 1 : .7, fg: on ? "Acc" : "Font"), Padding = new Thickness(11, 4), Margin = new Thickness(0, 0, 6, 0), CornerRadius = new CornerRadius(999), BorderThickness = new Thickness(1) };
            chip.Bg(on ? "AccSoft" : "Main"); chip.Edge(on ? "Acc" : "Out"); chip.Hand();
            chip.Click(() => { filter = id; Dispatcher.UIThread.Post(() => W.RenderAll()); });
            chips.Children.Add(chip);
        }
        treeHost = new Panel { Focusable = true, Background = Brushes.Transparent }; propHost = new Panel();
        treeHost.KeyDown += (_, e) => Keys(e);
        var treeBox = U.Box(treeHost, "Main", "Out", 12, 6);
        var propBox = U.Box(propHost, "Main", "Out", 12, 0);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,12,2*") };
        Grid.SetColumn(propBox, 2); grid.Children.Add(treeBox); grid.Children.Add(propBox);
        grid.Margin = new Thickness(0, 0, 8, 12);
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(chips, Dock.Top);
        dock.Children.Add(head); dock.Children.Add(chips); dock.Children.Add(grid);
        DrawTree(); DrawProps();
        return dock;
    }

    /* ---------- the tree ---------- */
    static double scrollKeep;
    static void DrawTree() {
        if (treeHost == null) return;
        var old = treeHost.Children.OfType<ScrollViewer>().FirstOrDefault(); if (old != null) scrollKeep = old.Offset.Y;
        treeHost.Children.Clear(); visible.Clear();
        var list = new StackPanel { Spacing = 1, Margin = new Thickness(0, 2) };
        if (found != null || searching) {
            var items = (found ?? new()).Select(f => new Node { Id = f.Long("id"), Name = f.Str("name"), Class = f.Str("class"), N = (int)f.Long("n") }).ToList();
            var paths = (found ?? new()).ToDictionary(f => f.Long("id"), f => f.Str("path"));
            var shown = items.Where(Passes).ToList();
            list.Children.Add(Note(searching ? "Searching the game…" : shown.Count == 0 ? "Nothing found" : $"{shown.Count}{(found!.Count >= 300 ? "+" : "")} found"));
            foreach (var n in shown) list.Children.Add(Row(n, 0, paths.GetValueOrDefault(n.Id)));
        } else if (roots == null) list.Children.Add(Empty("loader", "Loading the game…", "The bridge is reading the game's top level"));
        else {
            foreach (var r in roots) Add(list, r, 0);
            if (filter != "all" && visible.Count == 0) list.Children.Add(Empty("filter", "None in the open folders", "Open folders to look inside them, or search (Enter) to look through the whole game"));
        }
        var sv = U.Scroll(list);
        treeHost.Children.Add(sv);
        var keep = scrollKeep;
        Dispatcher.UIThread.Post(() => sv.Offset = new Vector(0, keep), DispatcherPriority.Loaded);
    }
    static Control Note(string t) => U.T(t, 11, .5).Margin(10, 6, 10, 6);
    static Control Empty(string icon, string title, string sub) {
        var ic = Icons.Make(icon, 26, "Font"); ic.Opacity = .4; ic.HorizontalAlignment = HorizontalAlignment.Center;
        var t = U.T(title, 13, .75, bold: true); t.HorizontalAlignment = HorizontalAlignment.Center;
        var s = U.T(sub, 11, .5, wrap: true); s.TextAlignment = TextAlignment.Center; s.MaxWidth = 300; s.HorizontalAlignment = HorizontalAlignment.Center;
        return U.V(6, ic, t, s).Margin(10, 40, 10, 10);
    }
    static void Add(StackPanel list, Node n, int depth) {
        n.Depth = depth;
        // with a filter: folders and services stay (to reach things inside), the rest only if they match
        bool show = Passes(n) || n.N > 0;
        if (show) list.Children.Add(Row(n, depth, null));
        if (!n.Open) return;
        if (n.Kids == null) { list.Children.Add(Note("Loading…").Margin(34 + depth * 16, 2, 0, 2)); return; }
        int i = 0;
        foreach (var k in n.Kids) { if (i++ >= n.Shown) break; Add(list, k, depth + 1); }
        if (n.Kids.Count > n.Shown) {
            var more = U.T($"Show more ({n.Kids.Count - n.Shown} left)", 12, .8, fg: "Acc").Margin(34 + (depth + 1) * 16, 4, 0, 4);
            more.Cursor = new Cursor(StandardCursorType.Hand);
            more.PointerPressed += (_, _) => { n.Shown += 300; DrawTree(); };
            list.Children.Add(more);
        }
    }

    static Control Row(Node n, int depth, string? path) {
        nodes[n.Id] = nodes.TryGetValue(n.Id, out var known) && path != null ? known : n;
        if (path == null) visible.Add(n);
        bool sel = n.Id == selected;
        var chev = n.N > 0 ? Icons.Make(n.Open ? "chevron-down" : "chevron-right", 13, "Font") : (Control)new Border { Width = 13 };
        chev.Opacity = .55;
        var chevHit = new Border { Child = chev, Background = Brushes.Transparent, Width = 18, Height = 24 };
        var name = U.T(n.Name, 13, sel ? 1 : .9, bold: sel); name.TextTrimming = TextTrimming.CharacterEllipsis;
        Control label = path != null
            ? U.V(0, U.H(8, name, U.T(n.Class, 11, .45)), new TextBlock { Text = path, FontSize = 10, Opacity = .45, FontFamily = Mono, TextTrimming = TextTrimming.CharacterEllipsis })
            : U.H(8, name, U.T(n.Class, 11, .4));
        Control? count = n.N > 0 ? new Border { Child = U.T(n.N.ToString(CultureInfo.InvariantCulture), 10, .6), Padding = new Thickness(6, 0), CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center }.Bg("Bg") : null;
        var row = U.Row(6, chevHit, Badge(n.Class), label.Star(), count);
        // indent guides: a faint line per level
        var guides = new Canvas { IsHitTestVisible = false };
        for (int d = 0; d < depth; d++) { var line = new Border { Width = 1, Height = 40, Opacity = .6 }; line.Bg("Out"); Canvas.SetLeft(line, 8 + d * 16 + 9); Canvas.SetTop(line, -4); guides.Children.Add(line); }
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4), IsVisible = sel }; bar.Bg("Acc");
        var b = new Border { Child = row, Padding = new Thickness(8 + depth * 16, 2, 8, 2), CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, MinHeight = 28 };
        var holder = new Panel { Children = { b, guides, bar }, ClipToBounds = true };
        if (sel) b.Bg("AccSoft");
        b.PointerEntered += (_, _) => { if (n.Id != selected) b.Bg("MainHalf"); };
        b.PointerExited += (_, _) => { if (n.Id != selected) b.Background = Brushes.Transparent; };
        chevHit.PointerPressed += (_, e) => { e.Handled = true; Toggle(n); };
        b.PointerPressed += (_, e) => {
            treeHost?.Focus();
            if (e.ClickCount == 2 && n.N > 0) { Toggle(n); return; }
            Select(n);
        };
        return holder;
    }
    static void Select(Node n) {
        selected = n.Id; props = null; DrawTree(); DrawProps();
        Send(new JsonObject { ["op"] = "props", ["id"] = n.Id });
    }
    static void Toggle(Node n) {
        n.Open = !n.Open;
        if (n.Open && n.Kids == null && !n.Loading) { n.Loading = true; Send(new JsonObject { ["op"] = "children", ["id"] = n.Id }); }
        DrawTree();
    }
    /// ↑ ↓ move, → opens (or goes in), ← folds (or goes up), Enter opens / folds
    static void Keys(KeyEventArgs e) {
        if (visible.Count == 0) return;
        int i = visible.FindIndex(n => n.Id == selected);
        Node? cur = i >= 0 ? visible[i] : null;
        switch (e.Key) {
            case Key.Down: Select(visible[Math.Min(visible.Count - 1, i + 1)]); break;
            case Key.Up: Select(visible[Math.Max(0, i <= 0 ? 0 : i - 1)]); break;
            case Key.Right when cur != null:
                if (cur.N > 0 && !cur.Open) Toggle(cur); else if (cur.Open && cur.Kids is { Count: > 0 } k) Select(k[0]);
                break;
            case Key.Left when cur != null:
                if (cur.Open) Toggle(cur);
                else { var parent = nodes.Values.FirstOrDefault(p => p.Kids?.Contains(cur) == true); if (parent != null) Select(parent); }
                break;
            case Key.Enter when cur is { N: > 0 }: Toggle(cur); break;
            default: return;
        }
        e.Handled = true;
    }

    /* ---------- the properties ---------- */
    static void DrawProps() {
        if (propHost == null) return;
        propHost.Children.Clear();
        if (selected == 0) { propHost.Children.Add(Empty("mouse-pointer-click", "Pick something on the left", "Its properties show here. Scripts can be decompiled with Rhyolite Decomp.")); return; }
        if (props == null) { propHost.Children.Add(Empty("loader", "Loading…", "")); return; }
        var p = props;
        var path = p.Str("path");
        // header: the icon, name, class and path
        var title = U.Row(12, Badge(p.Str("class"), 40), U.V(2, U.T(p.Str("name"), 16, bold: true), U.T(p.Str("class"), 12, .55)).Star());
        var pathText = new SelectableTextBlock { Text = path, FontSize = 11, FontFamily = Mono, TextWrapping = TextWrapping.Wrap, Opacity = .75 }; pathText.Fg("Font");
        var copy = U.Btn("", () => { _ = W.Clipboard?.SetTextAsync(path); W.Toast("Copied the path"); }, height: 26, icon: "copy", tip: "Copy the path");
        var pathBox = U.Box(U.Row(8, pathText.Star(), copy), "Bg", "Out", 8, 8);
        // actions
        var acts = new WrapPanel { Orientation = Orientation.Horizontal };
        void Act(Control c) { c.Margin = new Thickness(0, 0, 6, 6); acts.Children.Add(c); }
        if (p.Bool("script")) Act(U.Btn("Decompile", () => { W.Toast("Reading the script…"); Send(new JsonObject { ["op"] = "bytecode", ["id"] = selected }); }, primary: true, height: 30, icon: "braces", tip: "Rebuild this script's source with Rhyolite Decomp"));
        if (p.Str("class") is "RemoteEvent" or "UnreliableRemoteEvent") Act(U.Btn("Fire code", () => { Editor.OpenCode(p.Str("name"), path + ":FireServer()\n"); W.S.View = "editor"; W.RenderAll(); }, height: 30, icon: "send", tip: "Opens a script that fires this remote in the editor"));
        if (p.Str("class") == "RemoteFunction") Act(U.Btn("Invoke code", () => { Editor.OpenCode(p.Str("name"), "local result = " + path + ":InvokeServer()\nprint(result)\n"); W.S.View = "editor"; W.RenderAll(); }, height: 30, icon: "send"));
        Act(U.Btn("Teleport to", () => Send(new JsonObject { ["op"] = "teleport", ["id"] = selected }), height: 30, icon: "map-pin", tip: "Moves your character to it (parts and models)"));
        bool armed = false;
        Act(U.Btn("Destroy", () => {
            if (!armed) { armed = true; W.Toast("Click Destroy again to delete " + p.Str("name") + " (on your side only)"); DispatcherTimer.RunOnce(() => armed = false, TimeSpan.FromSeconds(3)); return; }
            Send(new JsonObject { ["op"] = "destroy", ["id"] = selected });
        }, risky: true, height: 30, icon: "trash-2"));
        // properties: filter + a striped table
        var all = (p["props"] as JsonArray ?? new()).OfType<JsonObject>().ToList();
        var table = new StackPanel { Spacing = 0 };
        void Fill() {
            table.Children.Clear();
            var q = propFilter.Trim();
            int row = 0;
            foreach (var it in all) {
                var key = it.Str("k"); var val = it.Str("v");
                if (q != "" && !key.Contains(q, StringComparison.OrdinalIgnoreCase) && !val.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                var k = U.T(key, 12, .6); k.Width = 128; k.TextTrimming = TextTrimming.CharacterEllipsis; k.VerticalAlignment = VerticalAlignment.Center; ToolTip.SetTip(k, key);
                var r = new DockPanel(); DockPanel.SetDock(k, Dock.Left); r.Children.Add(k); r.Children.Add(Value(val));
                var cell = new Border { Child = r, Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(6) };
                if (row++ % 2 == 1) cell.Bg("Bg");
                table.Children.Add(cell);
            }
            if (row == 0) table.Children.Add(U.T(all.Count == 0 ? "No properties" : "No property matches", 12, .5).Margin(10, 6, 0, 6));
        }
        var pf = new TextBox { Watermark = "Filter properties", Text = propFilter, Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(8) };
        pf.TextChanged += (_, _) => { propFilter = pf.Text ?? ""; Fill(); };
        Fill();
        var propsHead = U.Row(8, U.T("Properties", 13, bold: true), U.T(all.Count.ToString(CultureInfo.InvariantCulture), 11, .45).Star(), pf);
        pf.Width = 172;
        var col = U.V(12, title, pathBox, acts, propsHead, table);
        col.Margin = new Thickness(14);
        propHost.Children.Add(U.Scroll(col));
    }
    /// a property's value, with a hint of what it is: true / false coloured, numbers tinted, colours with a swatch
    static Control Value(string v) {
        var t = new SelectableTextBlock { Text = v, FontSize = 12, TextWrapping = TextWrapping.Wrap, FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center };
        if (v is "true") t.Foreground = new SolidColorBrush(Color.Parse("#4ade80"));
        else if (v is "false") t.Foreground = new SolidColorBrush(Color.Parse("#f87171"));
        else if (v is "nil" or "") { t.Fg("Font"); t.Opacity = .45; if (v == "") t.Text = "(empty)"; }
        else if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) t.Foreground = new SolidColorBrush(Color.Parse("#b5cea8"));
        else t.Fg("Font");
        // "0.5, 0.2, 1" (a Color3) or "#ffaa00": a swatch in front
        Color? col = null;
        var parts = v.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 3 && parts.All(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 0 && d <= 1) && v.Contains('.')) {
            var d = parts.Select(x => (byte)Math.Round(double.Parse(x, CultureInfo.InvariantCulture) * 255)).ToArray(); col = Color.FromRgb(d[0], d[1], d[2]);
        } else if (v.Length == 7 && v[0] == '#' && Color.TryParse(v, out var hc)) col = hc;
        if (col is not { } c) return t;
        var sw = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(c), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center }; sw.Edge("Out");
        return U.H(8, sw, t);
    }

    public static void OnMessage(JsonObject m) {
        switch (m.Str("op")) {
            case "children": {
                var items = (m["items"] as JsonArray ?? new()).OfType<JsonObject>().Select(o => new Node { Id = o.Long("id"), Name = o.Str("name"), Class = o.Str("class"), N = (int)o.Long("n") }).ToList();
                foreach (var it in items) if (nodes.TryGetValue(it.Id, out var known)) { it.Open = known.Open; it.Kids = known.Kids; }
                foreach (var it in items) nodes[it.Id] = it;
                if (m["id"] == null) { roots = items; rootsLoading = false; }
                else if (nodes.TryGetValue(m.Long("id"), out var n)) { n.Kids = items; n.Loading = false; n.N = items.Count; }
                Redraw(); break;
            }
            case "props": if (m.Long("id") == selected) { props = m; if (propHost?.GetVisualRoot() != null) DrawProps(); } break;
            case "search": searching = false; found = (m["items"] as JsonArray ?? new()).OfType<JsonObject>().ToList(); Redraw(); break;
            case "bytecode": {
                if (m.Str("error") is { Length: > 0 } err) { W.Toast(err); break; }
                byte[] bc; try { bc = Convert.FromBase64String(m.Str("b64")); } catch { W.Toast("The script's bytecode came through broken"); break; }
                DecompView.Show(m.Str("name") is { Length: > 0 } nm ? nm : "Script", bc);
                break;
            }
            case "destroyed": {
                if (nodes.TryGetValue(m.Long("id"), out var n)) foreach (var par in nodes.Values) par.Kids?.Remove(n);
                roots?.RemoveAll(r => r.Id == m.Long("id"));
                if (selected == m.Long("id")) { selected = 0; props = null; }
                W.Toast("Destroyed"); Redraw(); if (propHost?.GetVisualRoot() != null) DrawProps(); break;
            }
            case "gone": W.Toast("That's gone from the game (refresh)"); break;
            case "error": W.Toast("Explorer: " + m.Str("error")); break;
        }
    }
    static void Redraw() { if (treeHost?.GetVisualRoot() != null) DrawTree(); }
}
