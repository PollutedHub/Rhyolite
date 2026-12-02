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
    static Control? root; static WrapPanel? grid; static ScrollViewer? scroll; static TextBlock? count;
    static readonly Dictionary<uint, (Border tile, Border slot, Action<Proc> update)> tiles = new();
    static DispatcherTimer? refresh, report; static bool away;
    static Border? popup;
    static JsonObject Sizes => Prefs.Data.Obj("instanceSizes");
    static bool KeepDocked => Prefs.Data.Bool("keepDocked");
    static string KeyOf(Proc p) => (p.UserId != 0 ? p.UserId : p.Pid).ToString();

    public static Control Render() {
        away = false;
        refresh ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh());
        report ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Report());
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
        var bar = U.Row(10, U.T("Instances", 16, bold: true), count, new Panel().Star(), keep, reset, all);
        grid = new WrapPanel();
        scroll = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, _) => Layout();
        scroll.ScrollChanged += (_, _) => Report(); // the Roblox windows follow the scrolling straight away
        var dock = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); bar.Margin = new Thickness(0, 0, 0, 10);
        dock.Children.Add(bar); dock.Children.Add(scroll);
        root = dock;
        Draw(); Refresh();
        return root;
    }

    /// another tab: with Keep Docked they stay in the app out of sight, otherwise back to the desktop
    public static void Leave() {
        if (root == null || away) return;
        refresh?.Stop(); ClosePopup();
        if (KeepDocked) { away = true; return; } // report keeps sending "hold"
        report?.Stop();
        Docking.Set(new Docking.Layout(false, false, false, new(), new()));
        root = null; grid = null; tiles.Clear(); procs = new();
    }

    static void Refresh() {
        Launched.Bg(Manager.List, list => {
            list = list.Where(p => p.HasWindow || p.Headless).ToList(); // not ones left in the tray with no window
            string Sig(List<Proc> l) => string.Join(",", l.Select(p => $"{p.Pid}:{(p.Headless ? 1 : 0)}:{p.UserId}"));
            outside.RemoveWhere(pid => !list.Any(p => p.Pid == pid));
            if (focus != 0 && !list.Any(p => p.Pid == focus)) focus = 0;
            bool changed = Sig(list) != Sig(procs);
            procs = list;
            if (changed) Draw(); else foreach (var p in list) if (tiles.TryGetValue(p.Pid, out var t)) t.update(p);
            if (count != null) count.Text = list.Count == 1 ? "1 open" : list.Count + " open";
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
        grid.Children.Clear(); tiles.Clear();
        var list = procs.Where(p => focus == 0 || p.Pid == focus).ToList();
        if (list.Count == 0) {
            var e = U.T("No Roblox windows open. Launch games from Settings > Games, and each one shows up here.", 13, .5, wrap: true);
            e.Margin = new Thickness(40); e.TextAlignment = TextAlignment.Center; e.Width = 600; grid.Children.Add(e); return;
        }
        foreach (var p in list) grid.Children.Add(Tile(p));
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
        void Update(Proc q) {
            nm.Text = U.Clean(q.Display != "" ? q.Display : q.Name != "" ? q.Name : "Finding account…");
            sub.Text = string.Join(" · ", new[] { q.Name != "" ? "@" + U.Clean(q.Name) : "", U.Clean(q.Game) }.Where(x => x != "")) is { Length: > 0 } s ? s : "Roblox";
            st.Text = q.Headless ? "Headless" : q.Focused ? "Active" : "Idle"; st.Fg(q.Focused ? "Acc" : "Font"); stBox.Edge(q.Focused ? "Acc" : "Out");
            l1.Text = string.Join(" · ", new[] { q.Fps > 0 ? q.Fps + " FPS" : "", $"{q.Cpu:0.0}% CPU" }.Where(x => x != ""));
            l2.Text = Launched.FmtRam(q.Ram) + " · up " + Launched.FmtUp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - q.Started);
            tile.Edge(q.Focused ? "Acc" : "Out");
        }
        Update(p);
        if (focus == 0) Resizable(tile);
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
        if (focus != 0) { foreach (var (_, t) in tiles) { t.tile.Width = W0 - Gap; t.tile.Height = Math.Max(200, scroll.Bounds.Height - Gap - 2); } return; }
        int cols = W0 >= 3 * 300 + 3 * Gap ? 3 : W0 >= 2 * 280 + 2 * Gap ? 2 : 1;
        double w = Math.Floor((W0 - Gap * cols) / cols), h = Math.Round((w - Pad * 2) * 9 / 16) + Head + Pad;
        foreach (var (_, t) in tiles) {
            var sz = Sizes[(string)t.tile.Tag!] as JsonObject;
            t.tile.Width = Math.Min(sz != null ? sz.Num("w") : w, W0 - Gap); t.tile.Height = sz != null ? sz.Num("h") : h;
        }
    }

    /// where each Roblox window goes, in the app window's pixels (the dock follows the app as it moves)
    static void Report() {
        if (away) { Docking.Set(new Docking.Layout(true, true, true, new(), new())); return; }
        if (root == null || scroll == null || !root.IsVisible) return;
        double k = W.RenderScaling;
        bool parked = Settings.IsOpen || W.WindowState == WindowState.Minimized || Games.Busy;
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
        foreach (var c in new Control?[] { popup?.Child, Notifications.PanelIfOpen }) {
            if (c == null || !c.IsVisible || c.TranslatePoint(new Point(0, 0), W) is not { } p0) continue;
            holes.Add(((int)(p0.X * k), (int)(p0.Y * k), (int)(c.Bounds.Width * k), (int)(c.Bounds.Height * k)));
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
        var box = U.Box(dock, "Bg", "Out", 16, 16);
        box.Width = 480; box.MaxHeight = Math.Min(680, Math.Max(300, W.Bounds.Height - 80)); box.Margin = new Thickness(0, 20); box.HorizontalAlignment = HorizontalAlignment.Center; box.VerticalAlignment = VerticalAlignment.Center;
        popup = new Border { Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), Child = box };
        popup.PointerPressed += (_, e) => { if (e.Source == popup) ClosePopup(); };
        W.AddOverlay(popup);
    }
    static bool muteHooked;
    static void ClosePopup() { if (popup != null) { (popup.Parent as Panel)?.Children.Remove(popup); popup = null; } }
}
