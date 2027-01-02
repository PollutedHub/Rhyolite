using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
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
    static StackPanel? tabs; static string tabSig = ""; // the tab strip (like a browser's): one tab per open Roblox
    static readonly Dictionary<uint, string> tileSig = new(); // a tile is only rebuilt when this changes
    /// the open Roblox windows (for the sidebar's list under Instances)
    public static List<Proc> Listed => procs;
    public static uint FullPid => full ? focus : 0;
    public static event Action? ListChanged;
    static string sideSig = "";
    static string GridKind => Prefs.Data.Str("instanceGrid") is { Length: > 0 } g ? g : "auto";
    static Control? root; static WrapPanel? grid; static ScrollViewer? scroll; static TextBlock? count, linkText; static Border? unlink;
    static Action linkChanged = () => { };
    static readonly Dictionary<uint, (Border tile, Border slot, Action<Proc> update)> tiles = new();
    static DispatcherTimer? refresh, report; static bool away;
    static Border? popup;
    static JsonObject Sizes => Prefs.Data.Obj("instanceSizes");
    static bool KeepDocked => Prefs.Data["keepDocked"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var b) ? b : true; // on unless switched off
    static string KeyOf(Proc p) => (p.UserId != 0 ? p.UserId : p.Pid).ToString();

    /* ---------- the order you dragged them into (the sidebar's list, and the tiles here) ---------- */
    static List<string> SavedOrder => (Prefs.Data["instanceOrder"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x != "").ToList() ?? new();
    public static List<Proc> Ordered(IEnumerable<Proc> list) {
        var order = SavedOrder;
        return list.OrderBy(p => { int i = order.IndexOf(KeyOf(p)); return i < 0 ? int.MaxValue : i; }).ThenBy(p => p.Started).ToList();
    }
    /// moves one in the order (from the sidebar: dragged up or down)
    public static void MoveTo(Proc p, int index, List<Proc> shown) {
        var keys = shown.Select(KeyOf).ToList();
        var k = KeyOf(p); keys.Remove(k); keys.Insert(Math.Clamp(index, 0, keys.Count), k);
        // ones not open right now keep their places after these
        foreach (var old in SavedOrder) if (!keys.Contains(old)) keys.Add(old);
        Prefs.Set("instanceOrder", new JsonArray(keys.Take(200).Select(x => (JsonNode)x).ToArray()));
        procs = Ordered(procs);
        if (root != null) Draw();
        ListChanged?.Invoke();
    }

    /// two swap places (a tile dragged onto another)
    public static void Swap(Proc a, Proc b) {
        var shown = Ordered(procs);
        var keys = shown.Select(KeyOf).ToList();
        int i = keys.IndexOf(KeyOf(a)), j = keys.IndexOf(KeyOf(b));
        if (i < 0 || j < 0 || i == j) return;
        (keys[i], keys[j]) = (keys[j], keys[i]);
        foreach (var old in SavedOrder) if (!keys.Contains(old)) keys.Add(old);
        Prefs.Set("instanceOrder", new JsonArray(keys.Take(200).Select(x => (JsonNode)x).ToArray()));
        procs = Ordered(procs);
        if (root != null) Draw();
        ListChanged?.Invoke();
    }
    /// the tile under a point on the grid (for dragging one onto another)
    static uint TileAt(Point at, uint not) {
        if (grid == null) return 0;
        foreach (var (pid, t) in tiles) {
            if (pid == not || t.tile.GetVisualRoot() == null) continue;
            var o = t.tile.TranslatePoint(new Point(0, 0), grid); if (o is not { } tl) continue;
            if (at.X >= tl.X && at.Y >= tl.Y && at.X <= tl.X + t.tile.Bounds.Width && at.Y <= tl.Y + t.tile.Bounds.Height) return pid;
        }
        return 0;
    }

    /// the volume pop-up under a tile's speaker (the Roblox windows get a hole where it sits)
    static Avalonia.Controls.Primitives.Popup? volPop;
    static void OpenVolume(Control anchor, uint pid, long uid, Action look) {
        volPop?.Close();
        var muteSw = new SwitchView { On = Mute.IsMuted(pid) };
        var pct = U.T(Math.Round(Mute.VolumeOf(pid) * 100) + "%", 12, .8); pct.Width = 40; pct.TextAlignment = TextAlignment.Right;
        var slider = Launched.Range(0, 100, 1, Math.Round(Mute.VolumeOf(pid) * 100), v => pct.Text = (int)v + "%", v => {
            var id = procs.FirstOrDefault(q => q.Pid == pid)?.UserId is long u and not 0 ? u : uid;
            Mute.SetVolume(pid, id, v / 100.0);
        });
        slider.Width = 170;
        var muteRow = new Border { Background = Brushes.Transparent, Child = U.Row(10, U.T("Mute", 13).Star(), muteSw) }.Click(() => {
            var id = procs.FirstOrDefault(q => q.Pid == pid)?.UserId is long u and not 0 ? u : uid;
            muteSw.On = Mute.Toggle(pid, id); look();
        });
        var box = U.Box(U.V(10, U.T("Volume", 12, .6, bold: true), U.Row(8, Icons.Make("volume-1", 14, "Font"), slider.Star(), pct), muteRow), "BgSolid", "Out", 10, 12);
        box.Width = 260; box.BoxShadow = BoxShadows.Parse("0 12 30 0 #80000000");
        var pop = new Avalonia.Controls.Primitives.Popup { PlacementTarget = anchor, Placement = PlacementMode.BottomEdgeAlignedRight, VerticalOffset = 6, IsLightDismissEnabled = true, Child = box };
        pop.Closed += (_, _) => { W.RootPanel.Children.Remove(pop); if (volPop == pop) volPop = null; };
        W.RootPanel.Children.Add(pop); volPop = pop; pop.IsOpen = true;
        Anim.In(box, -4, 1, 120);
    }

    public static Control Render() {
        away = false;
        refresh ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh());
        // (normal priority: if a busy window held these back for seconds, the dock thought the page had gone,
        // put every Roblox back on the desktop and took them again: the black flash and "Placing the Roblox window")
        report ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => Report());
        refresh.Start(); if (OperatingSystem.IsWindows()) report.Start(); // (docking is Windows only)
        if (root != null) { Layout(); Refresh(); return root; } // shown again as it was
        count = U.T("", 12, .5);
        Border BarBtn(string t, string tip, Action a, bool on = false) { var b = U.Btn(t, a, height: 30, tip: tip); if (on) b.Edge("Acc"); return b; }
        Border? keep = null;
        // stays highlighted while it's on
        void KeepLook() { bool on = KeepDocked; keep!.Edge(on ? "Acc" : "Out"); if (on) keep!.Bg("AccSoft"); else keep!.Bg("Main"); if (keep!.Child is TextBlock kt) kt.Fg(on ? "Acc" : "Font"); }
        keep = BarBtn("Keep Docked", "Leave them in the app (out of sight) when you go to another tab, instead of back to the desktop", () => {
            var on = !KeepDocked; Prefs.Set("keepDocked", on); KeepLook();
            W.Toast(on ? "They stay in the app when you switch tabs" : "They go back to the desktop when you switch tabs");
        });
        keep.PointerExited += (_, _) => KeepLook(); // (after the button's own hover look)
        KeepLook();
        var limitAll = U.Box(Icons.Make("memory-stick", 15, "Font"), "Main", "Out", 8); limitAll.Width = limitAll.Height = 30; limitAll.Child!.HorizontalAlignment = HorizontalAlignment.Center; limitAll.Hover();
        limitAll.Click(OpenLimitAll).Tip("Limit all: the same limits for every Roblox here (3D rendering, FPS, RAM, CPU, auto clear)");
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
        // linked (Shift+click): what you do in one goes to all of them
        linkText = U.T("", 12, fg: "Acc");
        unlink = U.Btn("Unlink", () => { InputLink.Clear(); Draw(); }, height: 30, icon: "unlink", tip: "Stop sending input to all of them");
        void LinkLook() { int n = InputLink.Count; linkText!.Text = n >= 2 ? $"{n} linked · input goes to all" : n == 1 ? "Press Link on another one" : ""; unlink!.IsVisible = n > 0; }
        InputLink.Changed -= linkChanged; linkChanged = () => Avalonia.Threading.Dispatcher.UIThread.Post(() => { LinkLook(); Draw(); }); InputLink.Changed += linkChanged;
        LinkLook();
        var eye = AccountsPage.EyeButton(() => { foreach (var p in procs) if (tiles.TryGetValue(p.Pid, out var t)) t.update(p); });
        bar = U.Row(10, U.T("Instances", 16, bold: true), count, linkText, new Panel().Star(), unlink, gridBtn, keep, limitAll, eye, reset, all);
        if (InputLink.Supported) ToolTip.SetTip(count, "Click a tile's name to play it · Shift+click names to control several at once");
        bar.IsVisible = !full;
        grid = new WrapPanel();
        scroll = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, _) => Layout();
        scroll.ScrollChanged += (_, _) => Report(); // the Roblox windows follow the scrolling straight away
        var dock = new DockPanel(); DockPanel.SetDock(bar!, Dock.Top); bar!.Margin = new Thickness(0, 0, 0, 10);
        tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var tabScroll = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        tabScroll.Margin = new Thickness(0, 0, 0, 6);
        DockPanel.SetDock(tabScroll, Dock.Top);
        tabSig = "";
        dock.Children.Add(tabScroll); dock.Children.Add(bar); dock.Children.Add(scroll);
        DrawTabs();
        root = dock;
        Draw(); Refresh();
        return root;
    }

    /// from the sidebar: one Roblox over the whole page (pid), or every one in the grid (0)
    public static void Show(uint pid) {
        focus = pid; full = pid != 0;
        W.FullContent(full);
        if (bar != null) bar.IsVisible = !full;
        DrawTabs();
        if (root != null) { Draw(); Report(); }
    }

    /// Tabs, like a browser: "All" (the grid) and one tab per open Roblox (WebClients marked). Click a tab to show that
    /// one over the whole page; its × closes it. Shown once two or more are open, or while one is open full-page.
    static void DrawTabs() {
        if (tabs == null) return;
        var sig = $"{full}|{focus}|{AccountsPage.HideIdentity}|" + string.Join(",", procs.Select(p => $"{p.Pid}:{p.UserId}:{p.Display}:{p.Name}:{p.WebClient}"));
        if (sig == tabSig) return;
        tabSig = sig;
        tabs.Children.Clear();
        if (tabs.Parent is Control holder) { holder.IsVisible = procs.Count >= 2 || full; holder.Margin = full ? new Thickness(6, 6, 6, 6) : new Thickness(0, 0, 0, 6); }
        Border Tab(Control icon, string text, bool on, Action click, Action? close, string tip) {
            var t = U.T(text, 12, on ? 1 : .75, bold: on); t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 150; t.VerticalAlignment = VerticalAlignment.Center;
            var row = U.H(7, icon, t);
            if (close != null) {
                var x = Icons.Make("x", 13, "Font"); x.Opacity = .55; x.VerticalAlignment = VerticalAlignment.Center;
                var xb = new Border { Child = x, Padding = new Thickness(3), CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
                xb.PointerPressed += (_, e) => { e.Handled = true; close(); };
                xb.PointerEntered += (_, _) => x.Opacity = 1; xb.PointerExited += (_, _) => x.Opacity = .55;
                ToolTip.SetTip(xb, "Close it");
                row.Children.Add(xb);
            }
            var b = U.Box(row, on ? "Main" : "Bg", on ? "Acc" : "Out", 9); b.Padding = new Thickness(10, 5, close != null ? 5 : 10, 5); b.Height = 32;
            b.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            b.PointerPressed += (_, e) => { if (e.GetCurrentPoint(b).Properties.IsMiddleButtonPressed && close != null) close(); else click(); };
            ToolTip.SetTip(b, tip);
            return b;
        }
        tabs.Children.Add(Tab(Icons.Make("layout-grid", 14, full ? "Font" : "Acc"), "All", !full, () => { W.S.View = "robloxes"; Show(0); W.RenderSide(); }, null, "Every Roblox, side by side"));
        foreach (var p in procs) {
            var pid = p.Pid; var name = U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox");
            if (AccountsPage.HideIdentity && (p.Display != "" || p.Name != "")) name = AccountsPage.Stars;
            Control icon = p.WebClient ? U.Logo(16) : Icons.Make("gamepad-2", 14, "Font");
            var tip = (p.WebClient ? "WebClient · " : "Roblox · ") + (p.Game != "" ? U.Clean(p.Game) : "PID " + pid) + " · middle-click or × to close";
            tabs.Children.Add(Tab(icon, name, full && focus == pid, () => { W.S.View = "robloxes"; Show(pid); W.RenderSide(); },
                () => Launched.Bg(() => { Manager.Kill(pid); return 0; }, _ => { W.Toast("Closed " + name); Refresh(); }), tip));
        }
    }

    /// another tab: with Keep Docked they stay in the app out of sight, otherwise back to the desktop
    public static void Leave() {
        if (root == null || away) return;
        refresh?.Stop(); ClosePopup(); W.FullContent(false);
        if (KeepDocked) { away = true; awaySent = 0; Report(); return; } // report keeps sending "hold"
        report?.Stop();
        Docking.Set(new Docking.Layout(false, false, false, new(), new()));
        root = null; grid = null; tiles.Clear(); tileSig.Clear(); procs = new(); full = false; focus = 0; ListChanged?.Invoke();
    }

    static void Refresh() {
        Launched.Bg(Manager.List, list => {
            using var _perf = Perf.Of("ui: instances refresh");
            list = Ordered(list.Where(p => p.HasWindow || p.Headless)); // not ones left in the tray with no window
            InputLink.Keep(list.Select(p => p.Pid));
            string Sig(List<Proc> l) => string.Join(",", l.Select(p => $"{p.Pid}:{(p.Headless ? 1 : 0)}:{p.UserId}"));
            outside.RemoveWhere(pid => !list.Any(p => p.Pid == pid));
            if (focus != 0 && !list.Any(p => p.Pid == focus)) { focus = 0; if (full) { full = false; W.FullContent(false); if (bar != null) bar.IsVisible = true; } }
            bool changed = Sig(list) != Sig(procs);
            procs = list;
            if (changed) {
                // a Roblox that closed: its tile fades out first, then the rest move up
                var gone = tiles.Where(kv => !list.Any(p => p.Pid == kv.Key) && kv.Value.tile.GetVisualRoot() != null && kv.Value.tile.IsHitTestVisible).Select(kv => kv.Value.tile).ToList();
                if (gone.Count > 0 && list.Count > 0) { int left = gone.Count; foreach (var g in gone) { g.IsHitTestVisible = false; Anim.Out(g, () => { if (--left == 0) Draw(); }, 0, .92, 200); } }
                else Draw();
            } else foreach (var p in list) if (tiles.TryGetValue(p.Pid, out var t)) t.update(p);
            if (count != null) count.Text = list.Count == 1 ? "1 open" : list.Count + " open";
            DrawTabs();
            if (full && focus == 0) Show(0);
            var ss = string.Join(",", list.Select(p => $"{p.Pid}:{p.Display}:{p.Name}:{p.UserId}"));
            if (ss != sideSig) { sideSig = ss; ListChanged?.Invoke(); }
        });
    }

    /// "Join account": the saved accounts that aren't playing; the one picked (or all of them) starts in this Roblox's
    /// server. The server comes from its log (no bridge needed); a full server is caught before starting when Roblox's
    /// public server list shows it. No server in the log yet: Roblox's "join user" (their joins have to be open).
    static void JoinMenu(Control anchor, uint pid, long hostUser, string hostName, long place, string game) {
        if (place == 0) { W.Toast(hostName + " isn't in a game"); return; }
        var playing = Manager.List().Select(x => x.UserId).ToHashSet();
        var free = AccountStore.All().Where(a => !a.Expired && !playing.Contains(a.UserId) && a.UserId != hostUser).ToList();
        if (free.Count == 0) { W.Toast("Every saved account is already playing (or signed out)"); return; }
        var items = free.Select(a => U.Clean(a.Display != "" ? a.Display : a.Name)).ToList();
        if (free.Count > 1) items.Add($"Every other account ({free.Count})");
        Menu.Show(anchor, items, Array.Empty<string>(), pick => {
            var who = pick.StartsWith("Every other account") ? free : free.Where(a => U.Clean(a.Display != "" ? a.Display : a.Name) == pick).Take(1).ToList();
            _ = Task.Run(async () => {
                var job = Accounts.JobFor(pid);
                if (job != "") {
                    // full? (only public servers are listed; a server not found is tried anyway)
                    var (found, playingN, max) = await FindServer(place, job);
                    if (found && max - playingN < who.Count) {
                        Dispatcher.UIThread.Post(() => W.Toast(max - playingN <= 0 ? $"{hostName}'s server is full ({playingN}/{max})" : $"{hostName}'s server only has room for {max - playingN} more"));
                        if (max - playingN <= 0) return;
                        who = who.Take(max - playingN).ToList();
                    }
                }
                for (int i = 0; i < who.Count; i++) {
                    var a = who[i]; var name = U.Clean(a.Display != "" ? a.Display : a.Name);
                    Dispatcher.UIThread.Post(() => W.Toast($"{name} is joining {hostName}" + (game != "" ? " in " + game : "") + "…"));
                    try {
                        if (job != "") await AccountLauncher.Start(a, place, job);
                        else await AccountLauncher.Start(a, 0, followUser: hostUser); // its log has no server yet: Roblox's join user
                    } catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast($"{name}: {e.Message}")); }
                    if (i < who.Count - 1) await Task.Delay(TimeSpan.FromSeconds(Math.Max(3, AccountSettings.Get().LaunchDelay)));
                }
            });
            return null;
        });
    }
    /// a server in the game's public list (up to 5 pages of 100): (found, players, max players)
    static async Task<(bool, int, int)> FindServer(long place, string job) {
        try {
            string cursor = "";
            for (int page = 0; page < 5; page++) {
                var json = await RobloxWeb.Http.GetStringAsync($"https://games.roblox.com/v1/games/{place}/servers/Public?limit=100&sortOrder=Desc" + (cursor != "" ? "&cursor=" + Uri.EscapeDataString(cursor) : ""));
                if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject o) break;
                foreach (var s in (o["data"] as System.Text.Json.Nodes.JsonArray ?? new()).OfType<System.Text.Json.Nodes.JsonObject>())
                    if (s.Str("id") == job) return (true, (int)s.Long("playing"), (int)s.Long("maxPlayers"));
                cursor = o.Str("nextPageCursor"); if (cursor == "") break;
            }
        } catch { }
        return (false, 0, 0);
    }

    static Border IconBtn(string icon, string tip, Action a) {
        var b = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Child = Icons.Make(icon, 15, "Font"), Background = Brushes.Transparent, Opacity = .7 };
        b.Child.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerEntered += (_, _) => { b.Opacity = 1; b.Bg("MainHalf"); }; b.PointerExited += (_, _) => { b.Opacity = .7; b.Background = Brushes.Transparent; };
        return b.Click(a).Tip(tip);
    }

    static void Draw() {
        using var _perf = Perf.Of("ui: instances tiles");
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
            var sig = $"{p.Headless}|{p.UserId}|{outside.Contains(p.Pid)}|{focus}|{full}|{procs.Count > 1}|{InputLink.IsLinked(p.Pid)}";
            if (tiles.TryGetValue(p.Pid, out var t) && tileSig.GetValueOrDefault(p.Pid) == sig) { t.update(p); want.Add(t.tile); continue; }
            bool isNew = !tiles.ContainsKey(p.Pid) && grid.Children.Count > 0 && grid.Children[0] is Border; // (a new one, not a rebuilt one or the first drawing)
            var nt = Tile(p); if (isNew) Anim.In(nt, 10, .95, 220);
            want.Add(nt); tileSig[p.Pid] = sig;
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
        AccountsPage.HoldToSee(nm); AccountsPage.HoldToSee(sub);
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
            // the speaker: a pop-up with this Roblox's volume and mute
            mb = IconBtn("volume-2", "Volume", () => OpenVolume(mb!, pid, uid, Look));
            mb.Margin = new Thickness(4, 0, 0, 0); head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(mb, head.ColumnDefinitions.Count - 1); head.Children.Add(mb);
            Look();
        }
        // Anti-AFK's countdown for this Roblox (click: do it now)
        var afkText = U.T("", 11, bold: true);
        var afk = U.Box(U.H(4, Icons.Make("timer", 13, "Acc"), afkText), "Bg", "Out", 8); afk.Padding = new Thickness(7, 0); afk.Height = 28; afk.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        afk.Margin = new Thickness(4, 0, 0, 0); afk.VerticalAlignment = VerticalAlignment.Center;
        { var pid0 = p.Pid; afk.PointerPressed += (_, _) => { AntiAfk.Now(pid0); W.Toast("Anti-AFK: doing it now"); }; }
        head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(afk, head.ColumnDefinitions.Count - 1); head.Children.Add(afk);
        Btn("memory-stick", "Limiter (3D rendering, FPS, RAM, CPU, auto clear)", () => OpenLimits(p.Pid));
        if (Silent.On && Silent.Viewing(p.Pid)) { var pidH = p.Pid; Btn("eye-off", "Hide it again (headless: hidden, not drawing)", () => { Launched.Bg(() => { Silent.Hide(pidH); return 0; }, _ => Refresh()); }); }
        { var pidJ = p.Pid; var uidJ = p.UserId; var nameJ = U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox");
          Border? jb = null;
          jb = IconBtn("gamepad-2", "Join another game (teleports with the bridge, otherwise starts the account again there)", () => GamePick.Show(jb!, nameJ, (place, game) => GamePick.Move(pidJ, uidJ, nameJ, place, game)));
          jb.Margin = new Thickness(4, 0, 0, 0); head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(jb, head.ColumnDefinitions.Count - 1); head.Children.Add(jb);
          // join account: another saved account into this one's server (same game, same server; read from its log, no bridge)
          Border? ja = null; var placeJ = p.PlaceId; var gameJ = p.Game;
          ja = IconBtn("user-plus", "Join account: start another saved account in this one's server (same game, same server)", () => JoinMenu(ja!, pidJ, uidJ, nameJ, placeJ, gameJ));
          ja.Margin = new Thickness(4, 0, 0, 0); head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(ja, head.ColumnDefinitions.Count - 1); head.Children.Add(ja); }
        Btn("external-link", "Back to the desktop", () => { outside.Add(p.Pid); Draw(); W.Toast("Moved back to your desktop"); });
        if (InputLink.Supported && !p.Headless) {
            // link: what you do in one linked Roblox goes to all of them (same as Shift+clicking the name)
            var pidL = p.Pid; bool on = InputLink.IsLinked(pidL);
            var lb = IconBtn(on ? "link" : "link-2", on ? "Linked: click to unlink" : "Link: control this one together with other linked ones", () => {
                InputLink.Toggle(pidL);
                W.Toast(InputLink.IsLinked(pidL) ? (InputLink.Count >= 2 ? $"{InputLink.Count} linked: what you do in one goes to all of them" : "Linked. Now press Link on another one") : "Unlinked");
            });
            lb.Margin = new Thickness(4, 0, 0, 0);
            if (on) { lb.Child = Icons.Make("link", 15, "Acc"); lb.Child.HorizontalAlignment = HorizontalAlignment.Center; lb.Opacity = 1; lb.Bg("AccSoft"); }
            head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(lb, head.ColumnDefinitions.Count - 1); head.Children.Add(lb);
        }
        { var pid1 = p.Pid; var name1 = U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox");
          var off = IconBtn("power", "Close this Roblox", () => Launched.Bg(() => { Manager.Kill(pid1); return 0; }, _ => { W.Toast("Closed " + name1); Refresh(); }));
          off.Margin = new Thickness(4, 0, 0, 0); off.Child = Icons.Make("power", 15, "Risky"); off.Child.HorizontalAlignment = HorizontalAlignment.Center;
          head.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(off, head.ColumnDefinitions.Count - 1); head.Children.Add(off); }
        // the name: click to play it (it's focused straight away), Shift+click to link it with others
        { var pid2 = p.Pid;
          info.Background = Brushes.Transparent; info.Cursor = new Cursor(StandardCursorType.Hand);
          // drag the name (or the picture) onto another tile: the two swap places
          Point? down = null; bool dragging = false; uint over = 0;
          void Mark(uint pid, bool on) { if (pid != 0 && tiles.TryGetValue(pid, out var t)) { t.tile.Edge(on ? "Acc" : "Out"); t.tile.BorderThickness = new Thickness(on ? 2 : 1); } }
          bool EndDrag() {
              bool wasDrag = dragging; down = null; dragging = false; info.Cursor = new Cursor(StandardCursorType.Hand);
              if (!wasDrag) return false;
              if (tiles.TryGetValue(pid2, out var me)) me.tile.Opacity = 1;
              var target = over; Mark(over, false); over = 0;
              var a = procs.FirstOrDefault(q => q.Pid == pid2); var b = procs.FirstOrDefault(q => q.Pid == target);
              if (a != null && b != null) Dispatcher.UIThread.Post(() => { Swap(a, b); W.Toast("Swapped"); });
              return true;
          }
          void Draggable(Control c) {
              c.PointerPressed += (_, e) => { if (full || grid == null || !e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return; down = e.GetPosition(grid); dragging = false; e.Pointer.Capture(c); };
              c.PointerMoved += (_, e) => {
                  if (down is not { } d0 || grid == null) return;
                  var at = e.GetPosition(grid);
                  if (!dragging && Math.Abs(at.X - d0.X) + Math.Abs(at.Y - d0.Y) < 10) return;
                  if (!dragging) { dragging = true; c.Cursor = info.Cursor = new Cursor(StandardCursorType.DragMove); if (tiles.TryGetValue(pid2, out var me)) me.tile.Opacity = .55; }
                  var t = TileAt(at, pid2);
                  if (t != over) { Mark(over, false); Mark(t, true); over = t; }
              };
          }
          Draggable(info); Draggable(av);
          av.Cursor = new Cursor(StandardCursorType.Hand);
          av.PointerReleased += (_, e) => { if (e.InitialPressMouseButton != MouseButton.Left) return; e.Pointer.Capture(null); if (EndDrag()) e.Handled = true; };
          info.PointerReleased += (_, e) => {
              if (e.InitialPressMouseButton != MouseButton.Left) return;
              e.Handled = true; e.Pointer.Capture(null);
              if (EndDrag()) return;
              if ((e.KeyModifiers.HasFlag(KeyModifiers.Shift) || Win32.ShiftDown()) && InputLink.Supported) { InputLink.Toggle(pid2); W.Toast(InputLink.IsLinked(pid2) ? (InputLink.Count >= 2 ? "Linked: what you do in one goes to all of them" : "Shift+click another one to link them") : "Unlinked"); }
              else if (procs.FirstOrDefault(q => q.Pid == pid2) is { Headless: true } && Silent.PeekOn) Launched.Bg(() => { Silent.Peek(pid2); return 0; }, _ => { }); // shown while it has the keyboard
              else Docking.Focus(pid2);
          };
          ToolTip.SetTip(info, (InputLink.Supported ? "Click to play this one · Shift+click to control it together with others" : "Click to play this one") + " · drag onto another one to swap them"); }
        bool isLinked = InputLink.IsLinked(p.Pid);
        var slot = new Border { Margin = new Thickness(Pad, 4, Pad, Pad), CornerRadius = new CornerRadius(6) }; slot.Bg("Bg");
        var inside = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (outside.Contains(p.Pid)) inside.Children.Add(U.V(8, U.T("On your desktop", 13, .6), U.Btn("Bring it back", () => { outside.Remove(p.Pid); Draw(); })));
        else if (p.Headless && WebClient.Of(p.Pid)?.Full == true) inside.Children.Add(U.V(8, U.T("Full headless (running, nothing drawn)", 13, .6),
            U.Btn("Restart with a window", () => { W.Toast("Restarting it with a window…"); Launched.Bg(() => { WebClient.Reopen(p.Pid); return 0; }, _ => Refresh()); }, tip: "There's no picture to show in Full headless. This rejoins the game with a window")));
        else if (p.Headless) inside.Children.Add(U.V(8, U.T("Headless (hidden, not drawing)", 13, .6), U.Btn("View it", () => Launched.Bg(() => { if (Silent.PeekOn) Silent.Peek(p.Pid); else if (Silent.On) Silent.View(p.Pid); else Manager.SetHeadless(p.Pid, false); return 0; }, _ => Refresh()))));
        else inside.Children.Add(U.T("Placing the Roblox window…", 13, .5));
        slot.Child = inside;
        var body = new DockPanel(); DockPanel.SetDock(head, Dock.Top); body.Children.Add(head); body.Children.Add(slot);
        var tile = U.Box(body, "Main", "Out", 12); tile.Margin = new Thickness(0, 0, Gap, Gap); tile.Tag = KeyOf(p);
        if (full) { head.IsVisible = false; slot.Margin = default; slot.CornerRadius = default; tile.Margin = default; tile.CornerRadius = default; tile.BorderThickness = default; tile.Padding = default; }
        void Update(Proc q) {
            var realName = U.Clean(q.Display != "" ? q.Display : q.Name != "" ? q.Name : "Finding account…");
            var realSub = string.Join(" · ", new[] { q.WebClient ? "WebClient" : "", q.Name != "" ? "@" + U.Clean(q.Name) : "", U.Clean(q.Game) }.Where(x => x != "")) is { Length: > 0 } s ? s : "Roblox";
            // Hide identity (the eye in Accounts and here): stars, hold the mouse button on them to see
            bool hide = AccountsPage.HideIdentity && (q.Display != "" || q.Name != "");
            nm.Tag = hide ? realName : null; sub.Tag = hide ? realSub : null;
            nm.Text = hide ? AccountsPage.Stars : realName;
            sub.Text = hide ? string.Join(" · ", new[] { q.WebClient ? "WebClient" : "", q.Name != "" ? "@" + AccountsPage.Stars : "", U.Clean(q.Game) }.Where(x => x != "")) : realSub;
            st.Text = q.Headless ? "Headless" : isLinked ? "Linked" : q.Focused ? "Active" : "Idle"; st.Fg(q.Focused || isLinked ? "Acc" : "Font"); stBox.Edge(q.Focused || isLinked ? "Acc" : "Out");
            l1.Text = string.Join(" · ", new[] { q.Fps > 0 ? q.Fps + " FPS" : "", $"{q.Cpu:0.0}% CPU", OperatingSystem.IsWindows() ? Launched.FmtGpu(q.Gpu) + " GPU" : "" }.Where(x => x != ""));
            l2.Text = Launched.FmtRam(q.Ram) + " · up " + Launched.FmtUp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - q.Started);
            tile.Edge(q.Focused || isLinked ? "Acc" : "Out");
            tile.BorderThickness = new Thickness(isLinked && !full ? 2 : full ? 0 : 1);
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
    // a size is never below this (a window squeezed very small, or minimising, made it negative: RHY-108)
    static double Sz(double v, double min = 40) => double.IsFinite(v) ? Math.Max(min, v) : min;
    static void Layout() {
        if (grid == null || scroll == null) return;
        double W0 = scroll.Bounds.Width - 2;
        if (W0 < 120 || scroll.Bounds.Height < 60) return; // too small to lay out (minimising, snapping)
        double H0 = scroll.Bounds.Height - 2;
        if (full) { foreach (var (_, t) in tiles) { t.tile.Width = Sz(W0 + 2); t.tile.Height = Sz(H0 + 2); } return; }
        if (focus != 0) { foreach (var (_, t) in tiles) { t.tile.Width = Sz(W0 - Gap); t.tile.Height = Sz(Math.Max(200, H0 - Gap)); } return; }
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
            foreach (var (_, t) in tiles) { t.tile.Width = Sz(fw); t.tile.Height = Sz(fh); }
            return;
        }
        int cols = GridKind is "1" or "2" or "3" or "4" ? int.Parse(GridKind) : W0 >= 3 * 300 + 3 * Gap ? 3 : W0 >= 2 * 280 + 2 * Gap ? 2 : 1;
        double w = Math.Floor((W0 - Gap * cols) / cols), h = Math.Round((w - Pad * 2) * 9 / 16) + Head + Pad;
        foreach (var (_, t) in tiles) {
            var sz = GridKind == "auto" ? Sizes[(string)t.tile.Tag!] as JsonObject : null;
            t.tile.Width = Sz(Math.Min(sz != null ? sz.Num("w") : w, W0 - Gap)); t.tile.Height = Sz(sz != null ? sz.Num("h") : h);
        }
    }

    /// a control's area in the window's own coordinates: both corners mapped, so it's right with the window's
    /// interface size (App settings) too (Bounds.Size is the control's own, unscaled size)
    static Rect? InWindow(Control c) {
        if (c.TranslatePoint(new Point(0, 0), W) is not { } a || c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), W) is not { } b) return null;
        return new Rect(a, b);
    }

    /// where each Roblox window goes, in the app window's pixels (the dock follows the app as it moves)
    static long awaySent;
    static void Report() {
        // (a mistake in here mustn't throw 20 times a second)
        try { ReportNow(); } catch (Exception e) { if (Environment.TickCount64 - reportErr > 60_000) { reportErr = Environment.TickCount64; Program.LogCrash(2, "instances", e); } }
    }
    static long reportErr = -60_000;
    static void ReportNow() {
        using var _perf = Perf.Of("ui: instances dock report");
        // on another tab: the layout doesn't change, so once a second is plenty (keeps the dock from timing out)
        if (away) { if (Environment.TickCount64 - awaySent < 1000) return; awaySent = Environment.TickCount64; Docking.Set(new Docking.Layout(true, true, true, new(), new())); return; }
        if (root == null || scroll == null || !root.IsVisible) return;
        double k = W.RenderScaling;
        bool over = Settings.IsOpen || Games.Busy;
        // Keep Docked off: something over the page (Settings, Games) counts as leaving it: back on the desktop until it closes
        if (over && !KeepDocked) { Docking.Set(new Docking.Layout(false, false, false, new(), new())); return; }
        // the updating screen is over everything: the Roblox windows step out of sight (still docked) meanwhile
        bool parked = over || W.WindowState == WindowState.Minimized || UpdateScreen.Showing;
        var view = InWindow(scroll) ?? default;
        var slots = new List<Docking.Slot>();
        foreach (var (pid, t) in tiles) {
            if (outside.Contains(pid)) continue;
            if (procs.FirstOrDefault(p => p.Pid == pid)?.Headless == true) continue;
            if (InWindow(t.slot) is not { } r) continue;
            var vis = r.Intersect(view);
            if (vis.Width < 4 || vis.Height < 4) { slots.Add(new Docking.Slot(pid, 0, 0, 0, 0, Hide: true)); continue; }
            // in whole pixels; a part cut off by less than 2 pixels (rounding, mostly maximised) counts as not cut off,
            // so the window's visible area doesn't keep switching (each switch flashed the Roblox black)
            int rx = (int)Math.Round(r.X * k), ry = (int)Math.Round(r.Y * k), rw = (int)Math.Round(r.Width * k), rh = (int)Math.Round(r.Height * k);
            int cx = (int)Math.Round((vis.X - r.X) * k), cy = (int)Math.Round((vis.Y - r.Y) * k), cw = (int)Math.Round(vis.Width * k), ch = (int)Math.Round(vis.Height * k);
            bool whole = cx <= 2 && cy <= 2 && cx + cw >= rw - 2 && cy + ch >= rh - 2;
            (int, int, int, int)? clip = whole ? null : (cx, cy, cw, ch);
            slots.Add(new Docking.Slot(pid, rx, ry, rw, rh, false, clip));
        }
        // ones not shown right now (another one is big) stay in the app, out of sight
        if (focus != 0) foreach (var p in procs) if (p.Pid != focus && !outside.Contains(p.Pid) && !p.Headless) slots.Add(new Docking.Slot(p.Pid, 0, 0, 0, 0, Hide: true));
        // the app's pop-ups over the tiles: the Roblox windows get a hole there
        var holes = new List<(int, int, int, int)>();
        foreach (var c in new Control?[] { popup?.Child, Notifications.PanelIfOpen, Menu.OpenChild, volPop?.IsOpen == true ? volPop.Child : null }) {
            if (c == null || !c.IsVisible) continue;
            // (pop-ups are their own windows: their corners go through the screen)
            Rect? hr = InWindow(c);
            if (hr == null && TopLevel.GetTopLevel(c) != null) { var a = W.PointToClient(c.PointToScreen(new Point(0, 0))); var b = W.PointToClient(c.PointToScreen(new Point(c.Bounds.Width, c.Bounds.Height))); hr = new Rect(a, b); }
            if (hr is not { } h) continue;
            holes.Add(((int)(h.X * k), (int)(h.Y * k), (int)(h.Width * k), (int)(h.Height * k)));
        }
        Docking.Set(new Docking.Layout(true, parked, false, slots, holes));
    }

    /// the limiter for one instance (the Roblox windows get a hole where it sits)
    static void OpenLimits(uint pid) {
        var p = procs.FirstOrDefault(q => q.Pid == pid); if (p == null) return;
        // headless: its limits are the Headless settings page
        if (p.Headless && !p.WebClient) { Options.Page = "headless"; Settings.Open("options"); return; }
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
    /// "Limit all": one set of limits put on every Roblox here (each one's own limiter can still change it after)
    static void OpenLimitAll() {
        var S = W.S;
        var list = procs.ToList();
        if (list.Count == 0) { W.Toast("No Roblox is open"); return; }
        ClosePopup();
        var first = list[0];
        int ram = first.RamLimit, cpu = first.CpuLimit, every = first.AutoEvery, target = first.AutoTarget, fps = 0;
        string mode = first.CpuMode is "strict" or "smooth" ? first.CpuMode : "auto"; bool clean = first.CpuClean, threeD = !first.No3D;
        IDisposable? timer = null;
        void Apply(string msg, Action<Proc> each) {
            timer?.Dispose();
            timer = DispatcherTimer.RunOnce(() => {
                var targets = procs.ToList();
                Launched.Bg(() => { int n = 0; foreach (var p in targets) try { each(p); n++; } catch { } return n; }, n => W.Toast($"{msg} · {n} Roblox{(n == 1 ? "" : "es")}"), e => W.Toast(e.Message));
            }, TimeSpan.FromMilliseconds(300));
        }
        void Limits() => Apply(ram > 0 || cpu > 0 ? "Limits set" : "Limits off", p => Manager.Limit(new LimitRequest { Pid = p.Pid, Ram = ram, Cpu = cpu, Mode = mode, Cores = p.Cores, Priority = p.Priority }));
        var col = new StackPanel { Spacing = 10 };
        Control Row(string name, TextBlock value, Control input) { var g = U.V(4, U.Row(8, U.T(name, 13).Star(), value), input); return g; }
        Border Switch(string text, string sub, bool on, Action<bool> set) {
            var sw = new SwitchView { On = on };
            var r = new Border { Child = U.Row(10, U.V(1, U.T(text, 13), U.T(sub, 11, .5, wrap: true)).Star(), sw), Background = Brushes.Transparent };
            r.Click(() => { sw.On = !sw.On; set(sw.On); }); return r;
        }
        // 3D + FPS (through the bridge)
        col.Children.Add(Switch("3D rendering", "Off: black screens, much less GPU (each Roblox needs the bridge; saved until it runs)", threeD, on => { threeD = on; Apply(on ? "3D rendering on" : "3D rendering off", p => Manager.SetNo3D(p.Pid, !on)); }));
        int[] FPS = [0, 5, 10, 15, 20, 30, 45, 60, 75, 90, 120, 144];
        var fpsV = U.T("No cap", 12, .8);
        col.Children.Add(Row("FPS cap (with the bridge)", fpsV, Launched.Range(0, FPS.Length - 1, 1, 0, v => fpsV.Text = FPS[(int)v] == 0 ? "No cap" : FPS[(int)v] + " FPS", v => {
            fps = FPS[(int)v];
            Apply(fps == 0 ? "FPS cap off" : $"FPS capped at {fps}", p => { if (p.UserId != 0) Hub.Instance.SendToUser(p.UserId, System.Text.Json.JsonSerializer.Serialize(new { type = "fpscap", fps })); });
        })));
        col.Children.Add(U.Line());
        // RAM + CPU limits
        if (S.F("ramLimit")) {
            string RamT(int v) => v > 0 ? (v >= 1024 ? (v / 1024.0).ToString("0.#") + " GB" : v + " MB") : "None";
            var ramV = U.T(RamT(ram), 12, .8);
            col.Children.Add(Row("RAM limit (each)", ramV, Launched.Range(0, 8192, 128, ram, v => ramV.Text = RamT((int)v), v => { ram = (int)v; Limits(); })));
        }
        var cpuV = U.T(cpu > 0 ? cpu + "% of the PC" : "None", 12, .8);
        col.Children.Add(Row("CPU limit (each)", cpuV, Launched.Range(0, 100, 1, cpu, v => cpuV.Text = (int)v > 0 ? (int)v + "% of the PC" : "None", v => { cpu = (int)v; Limits(); })));
        var modes = new List<(string, string, string)> { ("auto", "Auto", "Tunes FPS / cores to hit the limit") };
        if (S.F("smooth")) modes.Add(("smooth", "Smooth", "Fewer cores"));
        if (S.F("strict")) modes.Add(("strict", "Strict", "A hard cap from Windows (no bridge needed)"));
        if (modes.Count > 1) col.Children.Add(Launched.Seg(modes, mode, v => { mode = v; if (cpu > 0) Limits(); }));
        col.Children.Add(U.Line());
        // auto clear + CPU cleaner
        if (S.F("ramLimit")) {
            int[] EVERY = [0, 5, 10, 15, 30, 45, 60, 90, 120, 180, 300, 600];
            string EvT(int v) => v == 0 ? "Off" : v >= 60 ? (v / 60.0).ToString("0.#") + " min" : v + " s";
            var evV = U.T(EvT(every), 12, .8);
            col.Children.Add(Row("Auto clear RAM every", evV, Launched.Range(0, EVERY.Length - 1, 1, Math.Max(0, Array.IndexOf(EVERY, every)), v => evV.Text = EvT(EVERY[(int)v]), v => {
                every = EVERY[(int)v]; Apply(every > 0 ? $"Clearing RAM every {EvT(every)}" : "Auto clear off", p => Manager.SetAutoClear(p.Pid, every, target, clean));
            })));
        }
        col.Children.Add(Switch("CPU cleaner", "Power-saving and lower priority for every one", clean, on => { clean = on; Apply(on ? "CPU cleaner on" : "CPU cleaner off", p => Manager.SetAutoClear(p.Pid, every, target, on)); }));

        var done = U.Btn("Done", ClosePopup, height: 30);
        var hd = U.Row(10, U.V(1, U.T("Limit all", 15, bold: true), U.T($"Applies to every Roblox here ({list.Count}) as you change it", 11, .55)).Star(), done);
        var dock = new DockPanel(); DockPanel.SetDock(hd, Dock.Top); hd.Margin = new Thickness(0, 0, 0, 12);
        col.Margin = new Thickness(0, 0, 14, 0);
        dock.Children.Add(hd); dock.Children.Add(U.Scroll(col));
        var box = U.Box(dock, "BgSolid", "Out", 16, 16);
        box.Width = 480; box.MaxHeight = Math.Min(680, Math.Max(300, W.Bounds.Height - 80)); box.Margin = new Thickness(0, 20); box.HorizontalAlignment = HorizontalAlignment.Center; box.VerticalAlignment = VerticalAlignment.Center;
        popup = new Border { Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), Child = box };
        popup.PointerPressed += (_, e) => { if (e.Source == popup) ClosePopup(); };
        W.AddOverlay(popup);
    }
    static bool muteHooked;
    static void ClosePopup() { if (popup != null) { (popup.Parent as Panel)?.Children.Remove(popup); popup = null; } }
}
