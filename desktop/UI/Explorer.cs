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
/// scripts a Decompile button (Rhyolite Decomp, in the app)
public static class Explorer {
    static MainWindow W => MainWindow.I!;
    sealed class Node { public long Id; public string Name = "", Class = ""; public int N; public List<Node>? Kids; public bool Open, Loading; public int Shown = 300; }
    static readonly Dictionary<long, Node> nodes = new();
    static List<Node>? roots; static bool rootsLoading;
    static long selected; static JsonObject? props;
    static string search = ""; static List<JsonObject>? found; static bool searching;
    static string device = "";
    static Panel? treeHost, propHost;

    static void Send(JsonObject m) { m["type"] = "explorer"; W.Send(m); }

    /// a different account is linked: start again
    static void CheckDevice() {
        var d = W.S.Player + "|" + W.S.UserId;
        if (d == device) return;
        device = d; nodes.Clear(); roots = null; selected = 0; props = null; found = null;
    }

    public static Control Render() {
        CheckDevice();
        if (roots == null && !rootsLoading) { rootsLoading = true; Send(new JsonObject { ["op"] = "children" }); }
        var box = new TextBox { Watermark = "Find by name or class (e.g. RemoteEvent)", Text = search, Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(9) };
        box.TextChanged += (_, _) => { search = box.Text ?? ""; if (search.Trim() == "") { found = null; DrawTree(); } };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && search.Trim() != "") { searching = true; found = null; DrawTree(); Send(new JsonObject { ["op"] = "search", ["query"] = search.Trim() }); } };
        var refresh = U.Btn("Refresh", () => { nodes.Clear(); roots = null; rootsLoading = true; found = null; Send(new JsonObject { ["op"] = "children" }); DrawTree(); }, height: 34, icon: "refresh-cw");
        var head = U.Row(10, U.T("Explorer", 20, bold: true), box.Star(), refresh);
        head.Margin = new Thickness(0, 0, 8, 12);
        treeHost = new Panel(); propHost = new Panel();
        var treeBox = U.Box(treeHost, "Main", "Out", 12, 6);
        var propBox = U.Box(propHost, "Main", "Out", 12, 12);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,12,2*") };
        Grid.SetColumn(propBox, 2); grid.Children.Add(treeBox); grid.Children.Add(propBox);
        grid.Margin = new Thickness(0, 0, 8, 12);
        var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(grid);
        DrawTree(); DrawProps();
        return dock;
    }

    static double scrollKeep;
    static void DrawTree() {
        if (treeHost == null) return;
        var old = treeHost.Children.OfType<ScrollViewer>().FirstOrDefault(); if (old != null) scrollKeep = old.Offset.Y;
        treeHost.Children.Clear();
        var list = new StackPanel { Spacing = 0 };
        if (found != null || searching) {
            list.Children.Add(U.T(searching ? "Searching…" : found!.Count == 0 ? "Nothing found" : found!.Count + (found.Count >= 300 ? "+ found" : " found"), 12, .55).Margin(8, 6, 8, 6));
            foreach (var f in found ?? new()) list.Children.Add(Row(new Node { Id = f.Long("id"), Name = f.Str("name"), Class = f.Str("class"), N = (int)f.Long("n") }, 0, f.Str("path")));
        } else if (roots == null) list.Children.Add(U.T("Loading the game…", 13, .55).Margin(8, 8, 8, 8));
        else foreach (var r in roots) Add(list, r, 0);
        var sv = U.Scroll(list);
        treeHost.Children.Add(sv);
        var keep = scrollKeep;
        Dispatcher.UIThread.Post(() => sv.Offset = new Vector(0, keep), DispatcherPriority.Loaded);
    }
    static void Add(StackPanel list, Node n, int depth) {
        list.Children.Add(Row(n, depth, null));
        if (!n.Open) return;
        if (n.Kids == null) { list.Children.Add(U.T("…", 12, .5).Margin(28 + depth * 16, 2, 0, 2)); return; }
        int i = 0;
        foreach (var k in n.Kids) { if (i++ >= n.Shown) break; Add(list, k, depth + 1); }
        if (n.Kids.Count > n.Shown) {
            var more = U.T($"Show more ({n.Kids.Count - n.Shown} left)", 12, .7, fg: "Acc").Margin(28 + (depth + 1) * 16, 4, 0, 4);
            more.Cursor = new Cursor(StandardCursorType.Hand);
            more.PointerPressed += (_, _) => { n.Shown += 300; DrawTree(); };
            list.Children.Add(more);
        }
    }

    static Control Row(Node n, int depth, string? path) {
        nodes[n.Id] = nodes.TryGetValue(n.Id, out var known) && path != null ? known : n;
        var chev = n.N > 0 ? Icons.Make(n.Open ? "chevron-down" : "chevron-right", 14, "Font") : (Control)new Border { Width = 14 };
        chev.Opacity = .6;
        var chevHit = new Border { Child = chev, Background = Brushes.Transparent, Width = 18, Height = 22 };
        var name = U.T(n.Name, 13, n.Id == selected ? 1 : .88, bold: n.Id == selected);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var cls = U.T(n.Class, 11, .45);
        var right = n.N > 0 ? U.T(n.N.ToString(), 11, .35) : null;
        var row = U.Row(6, chevHit, ClassDot(n.Class), path != null ? U.V(0, name, U.T(path, 10, .4)).Star() : U.H(8, name, cls).Star(), right);
        var b = new Border { Child = row, Padding = new Thickness(8 + depth * 16, 3, 8, 3), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
        if (n.Id == selected) b.Bg("MainHalf");
        b.PointerEntered += (_, _) => { if (n.Id != selected) b.Bg("MainHalf"); };
        b.PointerExited += (_, _) => { if (n.Id != selected) b.Background = Brushes.Transparent; };
        chevHit.PointerPressed += (_, e) => { e.Handled = true; Toggle(n); };
        b.PointerPressed += (_, e) => {
            if (e.ClickCount == 2 && n.N > 0) { Toggle(n); return; }
            selected = n.Id; props = null; DrawTree(); DrawProps();
            Send(new JsonObject { ["op"] = "props", ["id"] = n.Id });
        };
        return b;
    }
    static void Toggle(Node n) {
        n.Open = !n.Open;
        if (n.Open && n.Kids == null && !n.Loading) { n.Loading = true; Send(new JsonObject { ["op"] = "children", ["id"] = n.Id }); }
        DrawTree();
    }

    /// a coloured mark per kind of instance
    static Control ClassDot(string cls) {
        var (icon, col) = cls switch {
            "Script" or "LocalScript" or "ModuleScript" => ("file-code", "#4ec9b0"),
            "RemoteEvent" or "UnreliableRemoteEvent" => ("radio", "#e5c07b"),
            "RemoteFunction" => ("radio", "#c678dd"),
            "BindableEvent" or "BindableFunction" => ("link", "#98c379"),
            "Folder" => ("folder", "#d7ba7d"),
            "Model" => ("box", "#61afef"),
            "Part" or "MeshPart" or "UnionOperation" or "WedgePart" or "TrussPart" => ("square", "#9cdcfe"),
            "Player" => ("user", "#56b6c2"),
            "Humanoid" => ("person-standing", "#56b6c2"),
            "Sound" => ("music", "#e06c75"),
            "ScreenGui" or "Frame" or "TextLabel" or "TextButton" or "ImageLabel" or "ImageButton" or "ScrollingFrame" or "TextBox" => ("layout", "#c586c0"),
            _ when cls.EndsWith("Service") || cls is "Workspace" or "Players" or "Lighting" or "ReplicatedStorage" or "StarterGui" or "CoreGui" => ("server", "#8b5cff"),
            _ when cls.EndsWith("Value") => ("tag", "#b5cea8"),
            _ => ("circle", "#888888"),
        };
        return Icons.Make(icon, 14, brush: new SolidColorBrush(Color.Parse(col)));
    }

    static void DrawProps() {
        if (propHost == null) return;
        propHost.Children.Clear();
        if (selected == 0) { propHost.Children.Add(U.V(8, U.T("Pick something on the left", 14, .7), U.T("Its properties show here. Scripts can be decompiled with Rhyolite Decomp.", 12, .5, wrap: true))); return; }
        if (props == null) { propHost.Children.Add(U.T("Loading…", 13, .55)); return; }
        var p = props;
        var path = p.Str("path");
        var title = U.V(2, U.T(p.Str("name"), 16, bold: true), U.T(p.Str("class"), 12, .55));
        var acts = new WrapPanel { Orientation = Orientation.Horizontal };
        void Act(Control c) { c.Margin = new Thickness(0, 0, 8, 8); acts.Children.Add(c); }
        if (p.Bool("script")) Act(U.Btn("Decompile", () => { W.Toast("Reading the script…"); Send(new JsonObject { ["op"] = "bytecode", ["id"] = selected }); }, primary: true, height: 30, icon: "braces", tip: "Rebuild this script's source with Rhyolite Decomp"));
        Act(U.Btn("Copy path", () => { _ = W.Clipboard?.SetTextAsync(path); W.Toast("Copied the path"); }, height: 30, icon: "copy", tip: path));
        if (p.Str("class") is "RemoteEvent" or "UnreliableRemoteEvent") Act(U.Btn("Fire code", () => { Editor.OpenCode(p.Str("name"), path + ":FireServer()\n"); W.S.View = "editor"; W.RenderAll(); }, height: 30, icon: "send", tip: "Opens a script that fires this remote in the editor"));
        if (p.Str("class") == "RemoteFunction") Act(U.Btn("Invoke code", () => { Editor.OpenCode(p.Str("name"), "local result = " + path + ":InvokeServer()\nprint(result)\n"); W.S.View = "editor"; W.RenderAll(); }, height: 30, icon: "send"));
        Act(U.Btn("Teleport to", () => Send(new JsonObject { ["op"] = "teleport", ["id"] = selected }), height: 30, icon: "map-pin", tip: "Moves your character to it (parts and models)"));
        bool armed = false; Border? del = null;
        del = U.Btn("Destroy", () => {
            if (!armed) { armed = true; W.Toast("Click Destroy again to delete " + p.Str("name") + " (on your side only)"); DispatcherTimer.RunOnce(() => armed = false, TimeSpan.FromSeconds(3)); return; }
            Send(new JsonObject { ["op"] = "destroy", ["id"] = selected });
        }, risky: true, height: 30, icon: "trash-2");
        Act(del);
        var pathText = U.T(path, 11, .6, wrap: true); pathText.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        var list = new StackPanel { Spacing = 2 };
        foreach (var it in (p["props"] as JsonArray ?? new()).OfType<JsonObject>()) {
            var k = U.T(it.Str("k"), 12, .6); k.Width = 130; k.TextTrimming = TextTrimming.CharacterEllipsis;
            var v = new SelectableTextBlock { Text = it.Str("v"), FontSize = 12, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono") };
            v.Fg("Font");
            var r = new DockPanel(); DockPanel.SetDock(k, Dock.Left); r.Children.Add(k); r.Children.Add(v);
            r.Margin = new Thickness(0, 2);
            list.Children.Add(r);
        }
        var col = U.V(12, title, acts, pathText, U.T("Properties", 13, bold: true), list);
        propHost.Children.Add(U.Scroll(col));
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
