using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// A floating window per running WebClient: a live game-state inspector laid out like the Explorer tab —
/// a tree on the left (game > Players > each Player, PlayerGui > each UI on screen) and the selected
/// item's properties on the right. Fed by the game-tap sidecar rhyoblox publishes.
/// One window per pid; reopening brings the existing one to the front.
public static class WebClientLogs {
    sealed class Panel {
        public uint Pid;
        public Window? Win;
        public Avalonia.Controls.Panel? TreeHost, PropHost;
        public TextBlock? Title, Sub;
        public Border? StateChip, Banner;
        public TextBlock? StateText;
        public bool Paused;
        public Border? PauseBtn;
        public HashSet<string> Open = new() { "game", "players", "gui" };
        public string Selected = "self";
        public double LastTs;
        public double TreeScroll, PropScroll;
    }
    static readonly Dictionary<uint, Panel> open = new();
    static bool hooked;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");

    public static void Open(uint pid) {
        if (open.TryGetValue(pid, out var existing) && existing.Win != null) { existing.Win.Activate(); return; }
        var r = WebClient.Of(pid); if (r == null) return;
        var p = new Panel { Pid = pid };
        open[pid] = p;

        // header: icon, who, state chip
        p.Title = U.T(Who(r, null), 18, bold: true);
        p.Sub = U.T("", 11, .5);
        p.StateText = U.T("", 11, .9);
        p.StateChip = new Border { Child = p.StateText, Padding = new Thickness(10, 3), CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center };
        var icon = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Child = Icons.Make("activity", 20) }.Bg("AccSoft");
        ((Control)icon.Child!).HorizontalAlignment = HorizontalAlignment.Center;

        p.PauseBtn = U.Btn("Pause", () => TogglePause(p), height: 30, icon: "pause", tip: "Freeze the view");
        var expand = U.Btn("", () => { p.Open.UnionWith(AllKeys(WebClient.Of(p.Pid))); Rebuild(p); }, height: 30, icon: "unfold-vertical", tip: "Open everything");
        var collapse = U.Btn("", () => { p.Open.Clear(); Rebuild(p); }, height: 30, icon: "fold-vertical", tip: "Fold everything");
        var copy = U.Btn("", () => { _ = p.Win?.Clipboard?.SetTextAsync(DumpText(WebClient.Of(p.Pid))); MainWindow.I?.Toast("Copied the snapshot"); }, height: 30, icon: "copy", tip: "Copy the snapshot as text");
        var head = U.Row(12, icon, U.V(2, U.H(10, p.Title, p.StateChip), p.Sub).Star(), p.PauseBtn, expand, collapse, copy);
        head.Margin = new Thickness(0, 0, 0, 10);

        // shown while the tap is the placeholder skeleton
        var bannerIcon = Icons.Make("triangle-alert", 15, brush: new SolidColorBrush(Color.Parse("#e5c07b")));
        p.Banner = U.Box(U.Row(8, bannerIcon, U.T("Placeholder data: the loaded rhyoblox_tap is the reference skeleton, so the players and UIs below are demo values, not your game.", 12, .85, wrap: true).Star()), "MainHalf", "Out", 9, 8);
        p.Banner.Margin = new Thickness(0, 0, 0, 10);
        p.Banner.IsVisible = false;

        p.TreeHost = new Avalonia.Controls.Panel();
        p.PropHost = new Avalonia.Controls.Panel();
        var treeBox = U.Box(p.TreeHost, "Main", "Out", 12, 6);
        var propBox = U.Box(p.PropHost, "Main", "Out", 12, 0);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,10,4*") };
        Grid.SetColumn(propBox, 2); grid.Children.Add(treeBox); grid.Children.Add(propBox);

        var dock = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(p.Banner, Dock.Top);
        dock.Children.Add(head); dock.Children.Add(p.Banner); dock.Children.Add(grid);

        p.Win = new Window {
            Title = "Game inspector · " + Who(r, null) + " · pid " + pid,
            Width = 820, Height = 580, MinWidth = 560, MinHeight = 360,
            Content = dock,
            ShowInTaskbar = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        p.Win.Bg("Bg");
        p.Win.Closed += (_, _) => { open.Remove(pid); };
        if (MainWindow.I != null) p.Win.Show(MainWindow.I); else p.Win.Show();

        WebClient.EnsureTapWatch();
        if (!hooked) { hooked = true; WebClient.TapChanged += OnTapChanged; }
        Rebuild(p);
    }

    static void TogglePause(Panel p) {
        p.Paused = !p.Paused;
        if (p.PauseBtn?.Child is StackPanel sp && sp.Children.LastOrDefault() is TextBlock t) t.Text = p.Paused ? "Resume" : "Pause";
        if (!p.Paused) Rebuild(p);
    }

    static void OnTapChanged() {
        Dispatcher.UIThread.Post(() => {
            foreach (var p in open.Values) {
                if (p.Paused) continue;
                var r = WebClient.Of(p.Pid); if (r == null) continue;
                var ts = r.Tap?.Ts ?? 0;
                if (ts == p.LastTs) continue;
                p.LastTs = ts;
                Rebuild(p);
            }
        });
    }

    /* ---------- names ---------- */

    /// your name: the tap's when it has a real one, otherwise the account Rhyolite launched
    static string Who(WebClient.Run r, WebClient.TapSnapshot? s) {
        var n = s?.SelfName ?? "";
        if (n != "" && n != "WebClient") return n;
        var acc = r.Account?.Name ?? "";
        if (acc != "") return acc;
        if (r.Name != "") return r.Name;
        return r.UserId > 0 ? "Account " + r.UserId : "(unknown)";
    }
    static long WhoId(WebClient.Run r, WebClient.TapSnapshot? s) => s != null && s.SelfUserId > 0 ? s.SelfUserId : r.UserId;
    static bool Skeleton(WebClient.TapSnapshot? s) => s != null && s.Source.Contains("skeleton", StringComparison.OrdinalIgnoreCase);

    /* ---------- the tree model ---------- */

    sealed class Node {
        public string Key = "", Name = "", Class = "", Note = "";
        public bool Dim, You;
        public List<Node> Kids = new();
        public List<(string k, string v)> Props = new();
        public double[]? CFrame;
    }

    static Node Build(WebClient.Run r, WebClient.TapSnapshot s) {
        var game = new Node { Key = "game", Name = "game", Class = "DataModel" };
        var players = new Node { Key = "players", Name = "Players", Class = "Players" };
        var gui = new Node { Key = "gui", Name = "PlayerGui", Class = "PlayerGui" };
        game.Kids.Add(players); game.Kids.Add(gui);

        // you first
        var me = new Node { Key = "self", Name = Who(r, s), Class = "Player", You = true, CFrame = s.SelfCFrame };
        long myId = WhoId(r, s);
        me.Props.Add(("Name", me.Name));
        me.Props.Add(("UserId", myId > 0 ? myId.ToString(CultureInfo.InvariantCulture) : "nil"));
        me.Props.Add(("Health", s.SelfHealth >= 0 ? s.SelfHealth.ToString("0.##", CultureInfo.InvariantCulture) : "nil"));
        if (s.SelfStale) me.Props.Add(("Stale", "true"));
        if (s.SelfStale) me.Note = "stale";
        players.Kids.Add(me);

        var seen = new HashSet<string>();
        foreach (var pl in s.Players) {
            if (pl.UserId > 0 && pl.UserId == myId) continue; // that's you, already shown
            var key = "p:" + (pl.UserId > 0 ? pl.UserId.ToString(CultureInfo.InvariantCulture) : pl.Name);
            if (!seen.Add(key)) continue;
            var n = new Node { Key = key, Name = pl.Name != "" ? pl.Name : "(unnamed)", Class = "Player", CFrame = pl.CFrame };
            n.Props.Add(("Name", n.Name));
            if (pl.UserId > 0) n.Props.Add(("UserId", pl.UserId.ToString(CultureInfo.InvariantCulture)));
            if (pl.Team != "") n.Props.Add(("TeamColor", pl.Team));
            if (pl.Health >= 0) n.Props.Add(("Health", pl.Health.ToString("0.##", CultureInfo.InvariantCulture)));
            if (pl.Distance >= 0) { n.Props.Add(("Distance", pl.Distance.ToString("0.0", CultureInfo.InvariantCulture))); n.Note = pl.Distance.ToString("0", CultureInfo.InvariantCulture) + " studs"; }
            players.Kids.Add(n);
        }
        players.Note = players.Kids.Count.ToString(CultureInfo.InvariantCulture);

        for (int i = 0; i < s.Uis.Count; i++) {
            var u = s.Uis[i];
            var n = new Node { Key = "ui:" + i + ":" + u.Name, Name = u.Name != "" ? u.Name : "(unnamed)", Class = u.Class != "" ? u.Class : "GuiObject", Dim = !u.Visible };
            n.Props.Add(("Name", n.Name));
            n.Props.Add(("ClassName", n.Class));
            n.Props.Add(("Visible", u.Visible ? "true" : "false"));
            if (u.AbsW > 0 || u.AbsH > 0) {
                n.Props.Add(("AbsolutePosition", u.AbsX + ", " + u.AbsY));
                n.Props.Add(("AbsoluteSize", u.AbsW + ", " + u.AbsH));
            }
            if (u.Text != "") { n.Props.Add(("Text", u.Text)); n.Note = Short(u.Text, 28); }
            gui.Kids.Add(n);
        }
        gui.Note = gui.Kids.Count.ToString(CultureInfo.InvariantCulture);

        game.Props.Add(("Name", "game"));
        game.Props.Add(("ClassName", "DataModel"));
        game.Props.Add(("PlaceId", r.Place > 0 ? r.Place.ToString(CultureInfo.InvariantCulture) : "nil"));
        if (r.Job != "") game.Props.Add(("JobId", r.Job));
        game.Props.Add(("State", r.State));
        game.Props.Add(("Tap", s.Loaded ? "loaded" : "not loaded"));
        if (s.Source != "") game.Props.Add(("TapSource", s.Source));
        if (s.Error != "") game.Props.Add(("TapError", s.Error));
        players.Props.Add(("ClassName", "Players"));
        players.Props.Add(("Count", players.Kids.Count.ToString(CultureInfo.InvariantCulture)));
        gui.Props.Add(("ClassName", "PlayerGui"));
        gui.Props.Add(("Count", gui.Kids.Count.ToString(CultureInfo.InvariantCulture)));
        gui.Props.Add(("Visible", gui.Kids.Count(k => !k.Dim).ToString(CultureInfo.InvariantCulture)));
        return game;
    }
    static IEnumerable<string> AllKeys(WebClient.Run? r) {
        if (r?.Tap == null) yield break;
        var stack = new Stack<Node>(); stack.Push(Build(r, r.Tap));
        while (stack.Count > 0) { var n = stack.Pop(); if (n.Kids.Count > 0) yield return n.Key; foreach (var k in n.Kids) stack.Push(k); }
    }
    static Node? Find(Node n, string key) {
        if (n.Key == key) return n;
        foreach (var k in n.Kids) { var f = Find(k, key); if (f != null) return f; }
        return null;
    }

    /* ---------- drawing ---------- */

    static void Rebuild(Panel p) {
        var r = WebClient.Of(p.Pid);
        if (r == null || p.TreeHost == null || p.PropHost == null) return;
        var s = r.Tap;
        p.Title!.Text = Who(r, s);
        if (p.Win != null) p.Win.Title = "Game inspector · " + Who(r, s) + " · pid " + p.Pid;
        p.Sub!.Text = SubText(r, s);
        bool ok = s != null && s.Loaded && s.Error == "";
        p.StateText!.Text = s == null ? "waiting" : !s.Loaded ? "tap not loaded" : s.Error != "" ? "tap error" : s.SelfStale ? "stale" : "live";
        var chip = Color.Parse(ok && !(s!.SelfStale) ? "#4ade80" : s == null ? "#8a8a8a" : "#f87171");
        p.StateChip!.Background = new SolidColorBrush(Color.FromArgb(0x2e, chip.R, chip.G, chip.B));
        p.StateText.Foreground = new SolidColorBrush(chip);
        p.Banner!.IsVisible = Skeleton(s);

        if (p.TreeHost.Children.OfType<ScrollViewer>().FirstOrDefault() is { } tsv) p.TreeScroll = tsv.Offset.Y;
        if (p.PropHost.Children.OfType<ScrollViewer>().FirstOrDefault() is { } psv) p.PropScroll = psv.Offset.Y;
        p.TreeHost.Children.Clear(); p.PropHost.Children.Clear();

        if (s == null) {
            p.TreeHost.Children.Add(Empty("loader", "Waiting for game data", "The sidecar appears once rhyoblox_tap fills in state:\n" + r.GameTapPath));
            p.PropHost.Children.Add(Empty("mouse-pointer-click", "Nothing to show yet", ""));
            return;
        }
        var root = Build(r, s);
        if (Find(root, p.Selected) == null) p.Selected = "self";

        var list = new StackPanel { Spacing = 1, Margin = new Thickness(0, 2) };
        Add(p, list, root, 0);
        var sv = U.Scroll(list);
        p.TreeHost.Children.Add(sv);
        var keepT = p.TreeScroll;
        Dispatcher.UIThread.Post(() => sv.Offset = new Vector(0, keepT), DispatcherPriority.Loaded);

        DrawProps(p, Find(root, p.Selected)!);
    }

    static string SubText(WebClient.Run r, WebClient.TapSnapshot? s) {
        var sb = new StringBuilder();
        long id = WhoId(r, s);
        if (id > 0) sb.Append("UserId ").Append(id).Append("  ·  ");
        sb.Append("pid ").Append(r.Pid);
        if (r.Place > 0) sb.Append("  ·  place ").Append(r.Place);
        if (s != null) sb.Append("  ·  updated ").Append(TimeFromEpoch(s.Ts));
        if (s != null && s.Error != "") sb.Append("  ·  ").Append(s.Error);
        return sb.ToString();
    }

    static void Add(Panel p, StackPanel list, Node n, int depth) {
        list.Children.Add(Row(p, n, depth));
        if (n.Kids.Count == 0 || !p.Open.Contains(n.Key)) return;
        foreach (var k in n.Kids) Add(p, list, k, depth + 1);
        if (n.Key == "players" && n.Kids.Count == 1) list.Children.Add(Note("No other players reported by the tap", depth + 1));
        if (n.Key == "gui" && n.Kids.Count == 0) list.Children.Add(Note("No UIs reported by the tap", depth + 1));
    }
    static Control Note(string t, int depth) => U.T(t, 11, .45).Margin(34 + depth * 16, 3, 8, 3);

    static Control Row(Panel p, Node n, int depth) {
        bool sel = n.Key == p.Selected, isOpen = p.Open.Contains(n.Key), kids = n.Kids.Count > 0;
        var chev = kids ? Icons.Make(isOpen ? "chevron-down" : "chevron-right", 13, "Font") : (Control)new Border { Width = 13 };
        chev.Opacity = .55;
        var chevHit = new Border { Child = chev, Background = Brushes.Transparent, Width = 18, Height = 24 };
        var name = U.T(n.Name, 13, n.Dim ? .45 : sel ? 1 : .9, bold: sel);
        Control? you = n.You ? new Border { Child = U.T("You", 10, 1, fg: "Acc"), Padding = new Thickness(6, 0), CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center }.Bg("AccSoft") : null;
        var label = U.H(8, name, you, U.T(n.Class, 11, .4));
        Control? note = n.Note != "" ? new Border { Child = U.T(n.Note, 10, .6), Padding = new Thickness(6, 0), CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center }.Bg("Bg") : null;
        var row = U.Row(6, chevHit, Badge(n.Class, 20, n.Dim), label.Star(), note);
        var guides = new Canvas { IsHitTestVisible = false };
        for (int d = 0; d < depth; d++) { var line = new Border { Width = 1, Height = 40, Opacity = .6 }; line.Bg("Out"); Canvas.SetLeft(line, 8 + d * 16 + 9); Canvas.SetTop(line, -4); guides.Children.Add(line); }
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4), IsVisible = sel }; bar.Bg("Acc");
        var b = new Border { Child = row, Padding = new Thickness(8 + depth * 16, 2, 8, 2), CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, MinHeight = 28 };
        var holder = new Avalonia.Controls.Panel { Children = { b, guides, bar }, ClipToBounds = true };
        if (sel) b.Bg("AccSoft");
        b.PointerEntered += (_, _) => { if (n.Key != p.Selected) b.Bg("MainHalf"); };
        b.PointerExited += (_, _) => { if (n.Key != p.Selected) b.Background = Brushes.Transparent; };
        void Toggle() { if (!p.Open.Remove(n.Key)) p.Open.Add(n.Key); Rebuild(p); }
        chevHit.PointerPressed += (_, e) => { e.Handled = true; if (kids) Toggle(); };
        b.PointerPressed += (_, e) => {
            if (e.ClickCount == 2 && kids) { Toggle(); return; }
            p.Selected = n.Key; p.PropScroll = 0; Rebuild(p);
        };
        return holder;
    }

    static void DrawProps(Panel p, Node n) {
        var title = U.Row(12, Badge(n.Class, 40, n.Dim), U.V(2, U.H(8, U.T(n.Name, 16, bold: true), n.You ? new Border { Child = U.T("You", 10, 1, fg: "Acc"), Padding = new Thickness(6, 0), CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center }.Bg("AccSoft") : null), U.T(n.Class, 12, .55)).Star());
        var col = U.V(12, title);

        col.Children.Add(Section("Properties", Table(n.Props)));
        if (n.CFrame is { Length: 16 } m) {
            var pos = new[] { m[3], m[7], m[11] };
            var right = new[] { m[0], m[4], m[8] };
            var up = new[] { m[1], m[5], m[9] };
            var look = new[] { -m[2], -m[6], -m[10] };
            col.Children.Add(Section("CFrame", Table(new() {
                ("Position", Fmt3(pos)), ("LookVector", Fmt3(look)), ("RightVector", Fmt3(right)), ("UpVector", Fmt3(up)),
                ("Matrix", string.Join(", ", m.Take(12).Select(x => x.ToString("0.###", CultureInfo.InvariantCulture)))),
            })));
        } else if (n.Class == "Player") {
            col.Children.Add(Section("CFrame", U.T("nil", 12, .45).Margin(10, 4, 0, 4)));
        }
        col.Margin = new Thickness(14);
        var sv = U.Scroll(col);
        p.PropHost!.Children.Add(sv);
        var keep = p.PropScroll;
        Dispatcher.UIThread.Post(() => sv.Offset = new Vector(0, keep), DispatcherPriority.Loaded);
    }
    static Control Section(string name, Control body) => U.V(6, U.T(name, 13, bold: true), body);
    static Control Table(List<(string k, string v)> rows) {
        var table = new StackPanel();
        int i = 0;
        foreach (var (key, val) in rows) {
            var k = U.T(key, 12, .6); k.Width = 128; ToolTip.SetTip(k, key);
            var r = new DockPanel(); DockPanel.SetDock(k, Dock.Left); r.Children.Add(k); r.Children.Add(Value(val));
            var cell = new Border { Child = r, Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(6) };
            if (i++ % 2 == 1) cell.Bg("Bg");
            table.Children.Add(cell);
        }
        if (i == 0) table.Children.Add(U.T("No properties", 12, .5).Margin(10, 6, 0, 6));
        return table;
    }
    /// a value, tinted like the Explorer: true / false, numbers, colours with a swatch
    static Control Value(string v) {
        var t = new SelectableTextBlock { Text = v, FontSize = 12, TextWrapping = TextWrapping.Wrap, FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center };
        if (v is "true") t.Foreground = new SolidColorBrush(Color.Parse("#4ade80"));
        else if (v is "false") t.Foreground = new SolidColorBrush(Color.Parse("#f87171"));
        else if (v is "nil" or "") { t.Fg("Font"); t.Opacity = .45; if (v == "") t.Text = "(empty)"; }
        else if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) t.Foreground = new SolidColorBrush(Color.Parse("#b5cea8"));
        else t.Fg("Font");
        if (v.Length == 7 && v[0] == '#' && Color.TryParse(v, out var c)) {
            var sw = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(c), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center }; sw.Edge("Out");
            return U.H(8, sw, t);
        }
        return t;
    }
    static Control Empty(string icon, string title, string sub) {
        var ic = Icons.Make(icon, 26, "Font"); ic.Opacity = .4; ic.HorizontalAlignment = HorizontalAlignment.Center;
        var t = U.T(title, 13, .75, bold: true); t.HorizontalAlignment = HorizontalAlignment.Center;
        var s = U.T(sub, 11, .5, wrap: true); s.TextAlignment = TextAlignment.Center; s.MaxWidth = 320; s.HorizontalAlignment = HorizontalAlignment.Center;
        return U.V(6, ic, t, s).Margin(10, 40, 10, 10);
    }

    /* ---------- class icons (same look as the Explorer tab) ---------- */
    static (string icon, string color) Kind(string cls) => cls switch {
        "DataModel" => ("globe", "#8b5cff"),
        "Players" => ("users", "#8b5cff"),
        "PlayerGui" => ("monitor", "#8b5cff"),
        "Player" => ("user", "#56b6c2"),
        "ScreenGui" or "SurfaceGui" or "BillboardGui" => ("monitor", "#c586c0"),
        "Frame" or "ScrollingFrame" or "CanvasGroup" => ("layout", "#c586c0"),
        "TextLabel" or "TextButton" or "TextBox" => ("type", "#c586c0"),
        "ImageLabel" or "ImageButton" or "ViewportFrame" => ("image", "#c586c0"),
        _ => ("square", "#c586c0"),
    };
    static Control Badge(string cls, double size, bool dim = false) {
        var (icon, col) = Kind(cls);
        var c = Color.Parse(col);
        var ic = Icons.Make(icon, size * .62, brush: new SolidColorBrush(c));
        ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .28), Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)), Child = ic, Opacity = dim ? .5 : 1 };
    }

    /* ---------- text helpers + copy ---------- */
    static string Short(string s, int n) => s.Length > n ? s.Substring(0, n - 1) + "…" : s;
    static string Fmt3(double[] v) => v[0].ToString("0.00", CultureInfo.InvariantCulture) + ", " + v[1].ToString("0.00", CultureInfo.InvariantCulture) + ", " + v[2].ToString("0.00", CultureInfo.InvariantCulture);
    static string TimeFromEpoch(double ts) {
        if (ts <= 0) return "?";
        return DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000)).LocalDateTime.ToString("HH:mm:ss");
    }

    static string DumpText(WebClient.Run? r) {
        if (r == null || r.Tap == null) return "(no snapshot)";
        var sb = new StringBuilder();
        void Walk(Node n, int d) {
            sb.Append(new string(' ', d * 2)).Append(n.Name).Append(" [").Append(n.Class).Append(']').AppendLine(n.Dim ? " (hidden)" : "");
            foreach (var (k, v) in n.Props) if (k != "Name" && k != "ClassName") sb.Append(new string(' ', d * 2 + 4)).Append(k).Append(" = ").AppendLine(v);
            if (n.CFrame is { Length: 16 } m) sb.Append(new string(' ', d * 2 + 4)).Append("Position = ").AppendLine(Fmt3(new[] { m[3], m[7], m[11] }));
            foreach (var k in n.Kids) Walk(k, d + 1);
        }
        Walk(Build(r, r.Tap), 0);
        return sb.ToString();
    }
}
