using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Instances tab (Windows): every Roblox window docked into a tile here.
public static class Instances {
    static MainWindow W => MainWindow.I!;
    const double Head = 44, Gap = 10, Pad = 6;
    static List<Proc> procs = new();
    static readonly HashSet<uint> outside = new(); // sent back to the desktop
    static uint focus;                              // one shown big (0 = all)
    static bool full;                               // that one covers the whole page (from the sidebar)
    static Control? bar;
    static readonly Dictionary<uint, string> tileSig = new(); // a tile is only rebuilt when this changes
    /// the open Roblox windows (for the sidebar's list under Instances)
    public static List<Proc> Listed => procs;
    public static uint FullPid => full ? focus : 0;
    public static event Action? ListChanged;
    static string sideSig = "";
    static string GridKind => Prefs.Data.Str("instanceGrid") is { Length: > 0 } g ? g : "auto";
    static Control? root; static WrapPanel? grid; static ScrollViewer? scroll; static TextBlock? count;
    static readonly Dictionary<uint, (Border tile, Border slot, Action<Proc> update)> tiles = new();
    static DispatcherTimer? refresh, report; static bool away;
    static Border? popup;
    static JsonObject Sizes => Prefs.Data.Obj("instanceSizes");
    static bool KeepDocked => Prefs.Data["keepDocked"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) ? b : true; // on unless switched off
    static string KeyOf(Proc p) => (p.UserId != 0 ? p.UserId : p.Pid).ToString();

    public static Control Render() {
        away = false;
        refresh ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh());
        // (normal priority: if a busy window held these back for seconds, the dock thought the page had gone,
        // put every Roblox back on the desktop and took them again: the black flash and "Placing the Roblox window")
        report ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => Report());
        refresh.Start(); report.Start();
        if (root != null) { Layout(); Refresh(); return root; } // shown again as it was
        count = U.T("", 12, .5);
        Border BarBtn(string t, string tip, Action a, bool on = false) { var b = U.Btn(t, a, height: 30, tip: tip); if (on) b.Edge("Acc"); return b; }
        Border? keep = null;
        // stays highlighted while it's on
        void KeepLook() { bool on = KeepDocked; keep!.Edge(on ? "Acc" : "Out"); if (on) keep.Bg("AccSoft"); else keep.Bg("Main"); if (keep.Child is TextBlock kt) kt.Fg(on ? "Acc" : "Font"); }
        keep = BarBtn("Keep Docked", "Leave them in the app (out of sight) when you go to another tab, instead of back to the desktop", () => {
            var on = !KeepDocked; Prefs.Set("keepDocked", on); KeepLook();
            W.Toast(on ? "They stay in the app when you switch tabs" : "They go back to the desktop when you switch tabs");
        });
        keep.PointerExited += (_, _) => KeepLook(); // (after the button's own hover look)
        KeepLook();
        var reset = BarBtn("Reset sizes", "Back to three to a row", () => { Prefs.Set("instanceSizes", new JsonObject()); Layout(); });
        var all = BarBtn("Back to the desktop", "Put every Roblox window back", () => { foreach (var p in procs) outside.Add(p.Pid); Draw(); });
        // how the tiles are laid out
        string[] kinds = { "auto", "1", "2", "3", "4", "fit" };
        string Label(string k) => k switch { "auto" => "Auto", "fit" => "Fit to page", "1" => "1 per row", _ => k + " per row" };
        Border? gridBtn = null;
        void GridLook() { if (gridBtn!.Child is StackPanel sp && sp.Children.LastOrDefault() is TextBlock t) t.Text = Label(GridKind); }
        gridBtn = U.Btn("Auto", () => Menu.Show(gridBtn!, kinds.Select(Label).ToList(), new[] { Label(GridKind) }, pick => {
            Prefs.Set("instanceGrid", kinds.First(k => Label(k) == pick));
            if (GridKind != "auto") Prefs.Set("instanceSizes", new JsonObject()); // a set layout replaces sizes dragged by hand
            GridLook(); Draw(); return null;
        }), height: 30, icon: "layout-grid", tip: "Layout: how many to a row, or all fitted on the page");
        GridLook();
        bar = U.Row(10, U.T("Instances", 16, bold: true), count, new Panel().Star(), gridBtn, keep, reset, all);
        bar.IsVisible = !full;
        grid = new WrapPanel();
        scroll = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, _) => Layout();
        scroll.ScrollChanged += (_, _) => Report(); // the Roblox windows follow the scrolling straight away
        var dock = new DockPanel(); DockPanel.SetDock(bar!, Dock.Top); bar!.Margin = new Thickness(0, 0, 0, 10);
        dock.Children.Add(bar); dock.Children.Add(scroll);
        root = dock;
        Draw(); Refresh();
        return root;
    }

    /// from the sidebar: one Roblox over the whole page (pid), or every one in the grid (0)
    public static void Show(uint pid) {
        focus = pid; full = pid != 0;
        W.FullContent(full);
        if (bar != null) bar.IsVisible = !full;
        if (root != null) { Draw(); Report(); }
    }

    /// another tab: with Keep Docked they stay in the app out of sight, otherwise back to the desktop
    public static void Leave() {
        if (root == null || away) return;
        refresh?.Stop(); ClosePopup(); W.FullContent(false);
        if (KeepDocked) { away = true; return; } // report keeps sending "hold"
        report?.Stop();
        Docking.Set(new Docking.Layout(false, false, false, new(), new()));
        root = null; grid = null; tiles.Clear(); tileSig.Clear(); procs = new(); full = false; focus = 0; ListChanged?.Invoke();
    }

    static void Refresh() {
        Launched.Bg(Manager.List, list => {
            list = list.Where(p => p.HasWindow || p.Headless).ToList(); // not ones left in the tray with no window
            string Sig(List<Proc> l) => string.Join(",", l.Select(p => $"{p.Pid}:{(p.Headless ? 1 : 0)}:{p.UserId}"));
            outside.RemoveWhere(pid => !list.Any(p => p.Pid == pid));
            if (focus != 0 && !list.Any(p => p.Pid == focus)) { focus = 0; if (full) { full = false; W.FullContent(false); if (bar != null) bar.IsVisible = true; } }
            bool changed = Sig(list) != Sig(procs);
            procs = list;
            if (changed) Draw(); else foreach (var p in list) if (tiles.TryGetValue(p.Pid, out var t)) t.update(p);
            if (count != null) count.Text = list.Count == 1 ? "1 open" : list.Count + " open";
            if (full && focus == 0) Show(0);
            var ss = string.Join(",", list.Select(p => $"{p.Pid}:{p.Display}:{p.Name}:{p.UserId}"));
            if (ss != sideSig) { sideSig = ss; ListChanged?.Invoke(); }
        });
    }

    static Border IconBtn(string icon, string tip, Action a) {
        var b = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Child = Icons.Make(icon, 15, "Font"), Background = Brushes.Transparent, Opacity = .7 };
        b.Child.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerEntered += (_, _) => { b.Opacity = 1; b.Bg("MainHalf"); }; b.PointerExited += (_, _) => { b.Opacity = .7; b.Background = Brushes.Transparent; };
        return b.Click(a).Tip(tip);
    }

    static void Draw() {
        if (grid == null) return;
        var list = procs.Where(p => focus == 0 || p.Pid == focus).ToList();
        if (list.Count == 0) {
            grid.Children.Clear(); tiles.Clear(); tileSig.Clear();
            var e = U.T("No Roblox windows open. Launch games from Settings > Games, and each one shows up here.", 13, .5, wrap: true);
            e.Margin = new Thickness(40); e.TextAlignment = TextAlignment.Center; e.Width = 600; grid.Children.Add(e); return;
        }
        // tiles that didn't change are kept as they are (no rebuilding, no fetching the picture again)
        var want = new List<Control>();
        foreach (var p in list) {
            var sig = $"{p.Headless}|{p.UserId}|{outside.Contains(p.Pid)}|{focus}|{full}|{procs.Count > 1}";
            if (tiles.TryGetValue(p.Pid, out var t) && tileSig.GetValueOrDefault(p.Pid) == sig) { t.update(p); want.Add(t.tile); continue; }
            want.Add(Tile(p)); tileSig[p.Pid] = sig;
        }
        foreach (var pid in tiles.Keys.Where(k => !list.Any(p => p.Pid == k)).ToList()) { tiles.Remove(pid); tileSig.Remove(pid); }
        if (!grid.Children.SequenceEqual(want)) { grid.Children.Clear(); foreach (var c in want) grid.Children.Add(c); }
        Layout();
    }

    static Control Tile(Proc p) {
        var av = Launched.RemoteImage(p.UserId != 0 ? RobloxWeb.Avatar(p.UserId) : Task.FromResult<byte[]?>(null), 28, 14);
        TextBlock nm = U.T("", 13, bold: true), st = U.T("", 11), sub = U.T("", 11, .5), l1 = U.T("", 11, .8), l2 = U.T("", 11, .6);
        l1.HorizontalAlignment = l2.HorizontalAlignment = HorizontalAlignment.Right;
        var stBox = U.Box(st, "Bg", "Out", 999); stBox.Padding = new Thickness(7, 0);
        // the name shrinks (…) instead of running into the stats; the Idle / Active tag sits with the CPU
        nm.TextTrimming = sub.TextTrimming = TextTrimming.CharacterEllipsis; stBox.VerticalAlignment = VerticalAlignment.Center;
        var info = U.V(1, nm, sub).Star(); info.ClipToBounds = true;
        var top = U.H(6, stBox, l1); top.HorizontalAlignment = HorizontalAlignment.Right;
        var live = U.V(1, top, l2);
        var head = U.Row(8, av, info, live);
        head.Height = Head - Pad; head.Margin = new Thickness(Pad, Pad, Pad, 0);
        void Btn(string icon, string tip, Action a) { var b = IconBtn(icon, tip, a); b.Margin = new Thickness(4, 0, 0, 0); head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(b, head.ColumnDefinitions.Count - 1); head.Children.Add(b); }
        if (focus != 0) Btn("minimize-2", "Show all", () => { focus = 0; Draw(); });
        else if (procs.Count > 1) Btn("maximize-2", "Make this one big", () => { focus = p.Pid; Draw(); });
        {   // speaker: mute / unmute this Roblox
            var pid = p.Pid; var uid = p.UserId;
            Border? mb = null;
            void Look() { bool m = Mute.IsMuted(pid); mb!.Child = Icons.Make(m ? "volume-x" : "volume-2", 15, m ? "Risky" : "Font"); mb.Child.HorizontalAlignment = HorizontalAlignment.Center; ToolTip.SetTip(mb, m ? "Unmute" : "Mute"); }
            if (!muteHooked) { muteHooked = true; Mute.Problem += t => Avalonia.Threading.Dispatcher.UIThread.Post(() => W.Toast(t)); }
            mb = IconBtn("volume-2", "Mute", () => { Mute.Toggle(pid, procs.FirstOrDefault(q => q.Pid == pid)?.UserId is long u and not 0 ? u : uid); Look(); });
            mb.Margin = new Thickness(4, 0, 0, 0); head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(mb, head.ColumnDefinitions.Count - 1); head.Children.Add(mb);
            Look();
        }
        // Anti-AFK's countdown for this Roblox (click: do it now)
        var afkText = U.T("", 11, bold: true);
        var afk = U.Box(U.H(4, Icons.Make("timer", 13, "Acc"), afkText), "Bg", "Out", 8); afk.Padding = new Thickness(7, 0); afk.Height = 28; afk.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        afk.Margin = new Thickness(4, 0, 0, 0); afk.VerticalAlignment = VerticalAlignment.Center;
        { var pid0 = p.Pid; afk.PointerPressed += (_, _) => { AntiAfk.Now(pid0); W.Toast("Anti-AFK: doing it now"); }; }
        head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(afk, head.ColumnDefinitions.Count - 1); head.Children.Add(afk);
        if (!p.Headless) Btn("memory-stick", "Limiter (RAM, CPU, auto clear)", () => OpenLimits(p.Pid));
        Btn("external-link", "Back to the desktop", () => { outside.Add(p.Pid); Draw(); W.Toast("Moved back to your desktop"); });
        var slot = new Border { Margin = new Thickness(Pad, 4, Pad, Pad), CornerRadius = new CornerRadius(6) }; slot.Bg("Bg");
        var inside = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (outside.Contains(p.Pid)) inside.Children.Add(U.V(8, U.T("On your desktop", 13, .6), U.Btn("Bring it back", () => { outside.Remove(p.Pid); Draw(); })));
        else if (p.Headless) inside.Children.Add(U.V(8, U.T("Headless (hidden)", 13, .6), U.Btn("Show it", () => Launched.Bg(() => { Manager.SetHeadless(p.Pid, false); return 0; }, _ => Refresh()))));
        else inside.Children.Add(U.T("Placing the Roblox window…", 13, .5));
        slot.Child = inside;
        var body = new DockPanel(); DockPanel.SetDock(head, Dock.Top); body.Children.Add(head); body.Children.Add(slot);
        var tile = U.Box(body, "Main", "Out", 12); tile.Margin = new Thickness(0, 0, Gap, Gap); tile.Tag = KeyOf(p);
        if (full) { head.IsVisible = false; slot.Margin = default; slot.CornerRadius = default; tile.Margin = default; tile.CornerRadius = default; tile.BorderThickness = default; tile.Padding = default; }
        void Update(Proc q) {
            nm.Text = U.Clean(q.Display != "" ? q.Display : q.Name != "" ? q.Name : "Finding account…");
            sub.Text = string.Join(" · ", new[] { q.Name != "" ? "@" + U.Clean(q.Name) : "", U.Clean(q.Game) }.Where(x => x != "")) is { Length: > 0 } s ? s : "Roblox";
            st.Text = q.Headless ? "Headless" : q.Focused ? "Active" : "Idle"; st.Fg(q.Focused ? "Acc" : "Font"); stBox.Edge(q.Focused ? "Acc" : "Out");
            l1.Text = string.Join(" · ", new[] { q.Fps > 0 ? q.Fps + " FPS" : "", $"{q.Cpu:0.0}% CPU", OperatingSystem.IsWindows() ? Launched.FmtGpu(q.Gpu) + " GPU" : "" }.Where(x => x != ""));
            l2.Text = Launched.FmtRam(q.Ram) + " · up " + Launched.FmtUp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - q.Started);
            tile.Edge(q.Focused ? "Acc" : "Out");
            var next = q.Headless ? null : AntiAfk.Next(q.Pid);
            afk.IsVisible = next != null;
            if (next is { } n) { afkText.Text = n.TotalSeconds < 1 ? "now" : $"{(int)n.TotalMinutes}:{n.Seconds:00}"; ToolTip.SetTip(afk, "Anti-AFK: next one in " + afkText.Text + ". Last: " + AntiAfk.LastFor(q.Pid) + ". Click to do it now"); }
        }
        Update(p);
        // a narrow tile drops the stats (then the name's second line) so nothing spills out of its box
        tile.SizeChanged += (_, e) => { live.IsVisible = e.NewSize.Width >= 470; sub.IsVisible = e.NewSize.Width >= 300; };
        if (focus == 0 && GridKind == "auto") Resizable(tile);
        tiles[p.Pid] = (tile, slot, Update);
        return tile;
    }

    /// drag a tile's right / bottom edge or corner to resize it (kept per account)
    static void Resizable(Border tile) {
        Point? start = null; Size from = default; string edge = "";
        string EdgeAt(Point p) { bool r = p.X > tile.Bounds.Width - Pad - 2, b = p.Y > tile.Bounds.Height - Pad - 2; return r && b ? "rb" : r ? "r" : b ? "b" : ""; }
        tile.PointerMoved += (_, e) => {
            var p = e.GetPosition(tile);
            if (start is { } s0) {
                double w = from.Width, h = from.Height;
                if (edge.Contains('r')) w += p.X - s0.X; if (edge.Contains('b')) h += p.Y - s0.Y;
                w = Math.Clamp(Math.Round(w), 260, Math.Max(260, grid!.Bounds.Width - Gap)); h = Math.Max(170, Math.Round(h));
                tile.Width = w; tile.Height = h;
                var all = Sizes; all[(string)tile.Tag!] = new JsonObject { ["w"] = w, ["h"] = h }; Prefs.Data["instanceSizes"] = all;
                return;
            }
            var ed = EdgeAt(p);
            tile.Cursor = new Cursor(ed == "rb" ? StandardCursorType.BottomRightCorner : ed == "r" ? StandardCursorType.RightSide : ed == "b" ? StandardCursorType.BottomSide : StandardCursorType.Arrow);
        };
        tile.PointerPressed += (_, e) => {
            var p = e.GetPosition(tile); var ed = EdgeAt(p);
            if (ed == "" || !e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) return;
            edge = ed; start = p; from = tile.Bounds.Size; e.Pointer.Capture(tile); e.Handled = true;
        };
        tile.PointerReleased += (_, _) => { if (start != null) { start = null; Prefs.Save(); } };
        tile.PointerCaptureLost += (_, _) => start = null;
    }

    /// three to a row when there's room, 16:9
    static void Layout() {
        if (grid == null || scroll == null) return;
        double W0 = scroll.Bounds.Width - 2;
        if (W0 <= 0) return;
        double H0 = scroll.Bounds.Height - 2;
        if (full) { foreach (var (_, t) in tiles) { t.tile.Width = W0 + 2; t.tile.Height = H0 + 2; } return; }
        if (focus != 0) { foreach (var (_, t) in tiles) { t.tile.Width = W0 - Gap; t.tile.Height = Math.Max(200, H0 - Gap); } return; }
        int n = Math.Max(1, tiles.Count);
        if (GridKind == "fit") {
            // every one on the page with no scrolling: the column count that gives the biggest picture
            int bestC = 1; double best = 0;
            for (int c = 1; c <= n; c++) {
                int r = (int)Math.Ceiling(n / (double)c);
                double cw = (W0 - Gap * c) / c, ch = (H0 - Gap * r) / r;
                double pic = Math.Min(cw - Pad * 2, (ch - Head - Pad) * 16 / 9);
                if (pic > best) { best = pic; bestC = c; }
            }
            int rows = (int)Math.Ceiling(n / (double)bestC);
            double fw = Math.Floor((W0 - Gap * bestC) / bestC), fh = Math.Max(140, Math.Floor((H0 - Gap * rows) / rows));
            foreach (var (_, t) in tiles) { t.tile.Width = fw; t.tile.Height = fh; }
            return;
        }
        int cols = GridKind is "1" or "2" or "3" or "4" ? int.Parse(GridKind) : W0 >= 3 * 300 + 3 * Gap ? 3 : W0 >= 2 * 280 + 2 * Gap ? 2 : 1;
        double w = Math.Floor((W0 - Gap * cols) / cols), h = Math.Round((w - Pad * 2) * 9 / 16) + Head + Pad;
        foreach (var (_, t) in tiles) {
            var sz = GridKind == "auto" ? Sizes[(string)t.tile.Tag!] as JsonObject : null;
            t.tile.Width = Math.Min(sz != null ? sz.Num("w") : w, W0 - Gap); t.tile.Height = sz != null ? sz.Num("h") : h;
        }
    }

    /// where each Roblox window goes, in the app window's pixels (the dock follows the app as it moves)
    static void Report() {
        if (away) { Docking.Set(new Docking.Layout(true, true, true, new(), new())); return; }
        if (root == null || scroll == null || !root.IsVisible) return;
        double k = W.RenderScaling;
        bool over = Settings.IsOpen || Games.Busy;
        // Keep Docked off: something over the page (Settings, Games) counts as leaving it: back on the desktop until it closes
        if (over && !KeepDocked) { Docking.Set(new Docking.Layout(false, false, false, new(), new())); return; }
        // the updating screen is over everything: the Roblox windows step out of sight (still docked) meanwhile
        bool parked = over || W.WindowState == WindowState.Minimized || UpdateScreen.Showing;
        var view = scroll.TranslatePoint(new Point(0, 0), W) is { } vp ? new Rect(vp, scroll.Bounds.Size) : default;
        var slots = new List<Docking.Slot>();
        foreach (var (pid, t) in tiles) {
            if (outside.Contains(pid)) continue;
            if (procs.FirstOrDefault(p => p.Pid == pid)?.Headless == true) continue;
            if (t.slot.TranslatePoint(new Point(0, 0), W) is not { } at) continue;
            var r = new Rect(at, t.slot.Bounds.Size);
            var vis = r.Intersect(view);
            if (vis.Width < 4 || vis.Height < 4) { slots.Add(new Docking.Slot(pid, 0, 0, 0, 0, Hide: true)); continue; }
            (int, int, int, int)? clip = vis == r ? null : ((int)Math.Round((vis.X - r.X) * k), (int)Math.Round((vis.Y - r.Y) * k), (int)Math.Round(vis.Width * k), (int)Math.Round(vis.Height * k));
            slots.Add(new Docking.Slot(pid, (int)Math.Round(r.X * k), (int)Math.Round(r.Y * k), (int)Math.Round(r.Width * k), (int)Math.Round(r.Height * k), false, clip));
        }
        // ones not shown right now (another one is big) stay in the app, out of sight
        if (focus != 0) foreach (var p in procs) if (p.Pid != focus && !outside.Contains(p.Pid) && !p.Headless) slots.Add(new Docking.Slot(p.Pid, 0, 0, 0, 0, Hide: true));
        // the app's pop-ups over the tiles: the Roblox windows get a hole there
        var holes = new List<(int, int, int, int)>();
        foreach (var c in new Control?[] { popup?.Child, Notifications.PanelIfOpen, Menu.OpenChild }) {
            if (c == null || !c.IsVisible) continue;
            var p0 = c.TranslatePoint(new Point(0, 0), W) ?? (TopLevel.GetTopLevel(c) != null ? W.PointToClient(c.PointToScreen(new Point(0, 0))) : (Point?)null);
            if (p0 == null) continue;
            holes.Add(((int)(p0.Value.X * k), (int)(p0.Value.Y * k), (int)(c.Bounds.Width * k), (int)(c.Bounds.Height * k)));
        }
        Docking.Set(new Docking.Layout(true, parked, false, slots, holes));
    }

    /// the limiter for one instance (the Roblox windows get a hole where it sits)
    static void OpenLimits(uint pid) {
        var p = procs.FirstOrDefault(q => q.Pid == pid); if (p == null) return;
        ClosePopup();
        var done = U.Btn("Done", ClosePopup, height: 30);
        var hd = U.Row(10, U.T("Limits · " + U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox"), 15, bold: true).Star(), done);
        // header on top, the rest scrolls (it never goes past the window)
        var dock = new DockPanel(); DockPanel.SetDock(hd, Dock.Top); hd.Margin = new Thickness(0, 0, 0, 12);
        var body = Launched.Limits(p); body.Margin = new Thickness(0, 0, 14, 0); // room for the scroll bar
        dock.Children.Add(hd); dock.Children.Add(U.Scroll(body));
        var box = U.Box(dock, "BgSolid", "Out", 16, 16);
        box.Width = 480; box.MaxHeight = Math.Min(680, Math.Max(300, W.Bounds.Height - 80)); box.Margin = new Thickness(0, 20); box.HorizontalAlignment = HorizontalAlignment.Center; box.VerticalAlignment = VerticalAlignment.Center;
        popup = new Border { Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), Child = box };
        popup.PointerPressed += (_, e) => { if (e.Source == popup) ClosePopup(); };
        W.AddOverlay(popup);
    }
    static bool muteHooked;
    static void ClosePopup() { if (popup != null) { (popup.Parent as Panel)?.Children.Remove(popup); popup = null; } }
}
