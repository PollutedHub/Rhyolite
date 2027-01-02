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

public sealed class MainWindow : Window {
    public static MainWindow? I;
    public const string BridgeLine = "loadstring(game:HttpGet(\"https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/addons/RemoteBridge.lua\"))()";
    public readonly State S = new();
    readonly Panel root = new();
    readonly Grid app = new();
    readonly StackPanel sideTabs = new() { Spacing = 2 };
    readonly Border content = new() { Padding = new Thickness(8) };
    readonly TextBlock title = U.T("Rhyolite", 16);
    readonly TextBlock connText = U.T("Waiting for Roblox", 13);
    readonly Border dot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4) };
    readonly TextBlock footInfo = U.T("not connected", 11, .6);
    readonly TextBlock verText = U.T("", 11, .6);
    readonly TextBox search = new() { Watermark = "Search", Height = 32, MinHeight = 32, CornerRadius = new CornerRadius(999), Padding = new Thickness(34, 6, 10, 6), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ComboBox libs = new() { Height = 32, MinWidth = 140, IsVisible = false };
    readonly Border toast = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 40), Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
    Border? showPill; SwitchView? showSw; Border? connPill;
    Border ttlBox = null!, sideBox = null!;
    Control ttlRow = null!; Control[]? sideFoot;
    bool fillingLibs;

    public MainWindow() {
        I = this;
        Title = "Rhyolite"; Width = 1100; Height = 760; MinWidth = 720; MinHeight = 480;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png")));
        FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        FontSize = 13;
        this.Bind(BackgroundProperty, U.Res("Bg"));
        this.Bind(ForegroundProperty, U.Res("Font"));
        // the app draws its own title area on Windows and macOS (the window buttons stay the system's)
        if (!Paths.IsLinux) { ExtendClientAreaToDecorationsHint = true; ExtendClientAreaTitleBarHeightHint = 48; }
        Build();
        Content = scaler;
        scaler.Child = root;
        ApplyScale();
        // Ctrl+K / Cmd+K anywhere (also while typing in a box): the command palette
        AddHandler(KeyDownEvent, (_, e) => {
            if (e.Key == Key.K && (e.KeyModifiers & (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) != 0) { e.Handled = true; CommandPalette.Show(); }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Roblox windows shown in the app belong to this window, and Windows closes a window's own windows with
        // it (which closed those Robloxes): they're handed back before this window goes, so they keep running
        Closing += (_, _) => { try { MultiRoblox.BeforeExit(); Docking.UndockAllBounded(); } catch { } };
        // Windows: maximized, this window (it draws its own title bar) reaches past the screen's usable area,
        // under the taskbar; the page is kept inside the usable area
        if (Paths.IsWindows) {
            void FitScreen() {
                if (WindowState != WindowState.Maximized || Screens.ScreenFromWindow(this) is not { } sc) { root.Margin = default; return; }
                var wa = sc.WorkingArea; double k = RenderScaling; var pos = Position;
                double w = Bounds.Width * k, h = Bounds.Height * k;
                root.Margin = new Thickness(Math.Max(0, wa.X - pos.X) / k, Math.Max(0, wa.Y - pos.Y) / k,
                    Math.Max(0, pos.X + w - wa.Right) / k, Math.Max(0, pos.Y + h - wa.Bottom) / k);
            }
            PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty || e.Property == ClientSizeProperty) FitScreen(); };
            PositionChanged += (_, _) => FitScreen();
        }
        Opened += (_, _) => { MoveToMonitor(); CommunityUi.Start(); };
        KeyDown += OnKey;
        Hub.Instance.ToUI += m => Dispatcher.UIThread.Post(() => { var o = J.Parse(m); if (o != null) Handle(o); });
        foreach (var m in Hub.Instance.Snapshot(App.Version, App.Features())) { var o = J.Parse(m); if (o != null) Handle(o); }
        Core.Server.Refused += (t, why) => Dispatcher.UIThread.Post(() => Toast(t + " · " + why));
        AppTheme.Changed += () => RenderAll();
        ApplyAppTheme();
        RenderAll();
        WatchRunning();
        Activated += (_, _) => Docking.AppActivated(); // docked Robloxes straight back above the app
        // Windows: when the app's window is about to come to the front, it goes just under the docked Robloxes instead
        // of over them (clicking off a Roblox onto the app flashed its black tile until they were raised again)
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(this, (IntPtr h, uint msg, IntPtr wp, IntPtr lp, ref bool handled) => {
            if (msg == 0x0046 /* WM_WINDOWPOSCHANGING */ && lp != IntPtr.Zero) {
                try {
                    var pos = System.Runtime.InteropServices.Marshal.PtrToStructure<WinPos>(lp);
                    if ((pos.flags & 0x0004 /* SWP_NOZORDER */) == 0 && pos.hwndInsertAfter == IntPtr.Zero /* HWND_TOP */ && Docking.LowestDocked() is var low && low != IntPtr.Zero) {
                        pos.hwndInsertAfter = low;
                        System.Runtime.InteropServices.Marshal.StructureToPtr(pos, lp, false);
                    }
                } catch { }
            }
            return IntPtr.Zero;
        });
        Pad.Start();
        // what you're doing, for Discord Rich Presence
        new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => { var (a, d) = Activity(); Discord.SetApp(a, d); }).Start();
    }

    /// onto the monitor picked in App settings > Window (kept the same size, in the middle of it)
    public void MoveToMonitor() {
        if (!Monitors.Supported || Monitors.Find(Monitors.App) is not { } mon) return;
        try {
            // Windows gives monitors in pixels like Avalonia; a Mac in points (Avalonia: points × the display's scaling)
            bool mac = OperatingSystem.IsMacOS();
            var screen = Screens.All.FirstOrDefault(sc => mac
                ? Math.Abs(sc.Bounds.X - mon.Bounds.L * sc.Scaling) < 3 && Math.Abs(sc.Bounds.Y - mon.Bounds.T * sc.Scaling) < 3
                : sc.Bounds.X == mon.Bounds.L && sc.Bounds.Y == mon.Bounds.T);
            if (mac && screen == null) return;
            if (screen != null && Screens.ScreenFromWindow(this)?.Bounds == screen.Bounds) return; // already on it
            bool max = WindowState == WindowState.Maximized;
            if (max) WindowState = WindowState.Normal;
            double k = screen?.Scaling ?? RenderScaling;
            if (mac) {
                // its usable area as Avalonia knows it (the menu bar and Dock taken off), in pixels
                var wa = screen!.WorkingArea; int ww = (int)(Width * k), hh = (int)(Height * k);
                Position = new PixelPoint(wa.X + Math.Max(0, (wa.Width - ww) / 2), wa.Y + Math.Max(0, (wa.Height - hh) / 2));
            } else {
                int w = (int)(Width * k), h = (int)(Height * k);
                var a = mon.Work; int aw = a.R - a.L, ah = a.B - a.T;
                Position = new PixelPoint(a.L + Math.Max(0, (aw - w) / 2), a.T + Math.Max(0, (ah - h) / 2));
            }
            if (max) WindowState = WindowState.Maximized;
        } catch { }
    }

    /// tells Discord what you're doing now (as well as every 5 seconds), e.g. straight after changing settings page
    public void ReportActivity() { var (a, d) = Activity(); Discord.SetApp(a, d); }
    (string, string) Activity() {
        if (Settings.IsOpen) return (Options.Page switch {
            // Discord shows which settings page you're on
            "game" => "Managing Game Settings",
            "headless" => "Managing Headless Client",
            "account" => "Managing Accounts",
            "devices" => "Managing Device Linking",
            "app" => "Managing App Settings",
            "configs" => "Managing Configs",
            "theme" => "Changing the Theme",
            "music" => "Managing the Music Player",
            "alerts" => "Managing Notifications",
            "mcp" => "Managing AI Control",
            "telegram" => "Managing the Telegram Bot",
            "discord" => "Managing Discord Rich Presence",
            _ => "Changing Settings",
        }, "");
        switch (S.View) {
            case "games": return Games.Viewing is { } g ? ("Looking at a game", U.Clean(g)) : ("Browsing Games", "");
            case "launched": return ("Checking Launched", "");
            case "hub": return ("Browsing the Script Hub", "");
            case "explorer": return ("Exploring the game", "");
            case "spy": return ("Watching remotes", "");
            case "guide": return ("Reading the guide", "");
            case "player": return ("Changing player settings", "");
            case "editor": return ("Writing a script", Editor.Activity());
            case "robloxes": return ("Managing Instances", "");
            case "builder": return ("Building a UI", U.Clean(Builder.Activity()));
            case "install": return (Installation.Activity(), "");
            case "accounts": return (AccountsPage.Activity(), "");
            case "farm": return (FarmPage.Activity(), "");
            case "webclient": return (WebClientPage.Activity(), "");
            case "addons": return (AddonsPage.Activity(), "");
            case "mcr": return (McrPage.Activity(), "");
            case "misc": return (MiscClientPage.Activity(), "");
            case "inputscript": return (ScriptEditor.Activity(), "");
            case "stats": return (StatsPage.Activity(), "");
        }
        if (S.View == "loader" || !HasUI) return ("Using Rhyolite", "");
        if (S.Mode == "mirror" && S.Mirror != null) return ("Using Rhyolite", U.Clean(S.Mirror.Title));
        var tab = S.Tab ?? "";
        if (tab.StartsWith("offload", StringComparison.OrdinalIgnoreCase) && S.Layout != null) {
            // the UI loaded into that OffLoad tab
            var t = S.Layout.Arr("tabs").OfType<JsonObject>().FirstOrDefault(x => x.Str("name") == tab);
            var name = "";
            foreach (var b in t.Arr("boxes").OfType<JsonObject>()) {
                if (b["embed"] is not { } e) continue;
                var id = e.ToJsonString().Trim('"');
                var lib = S.Libs.OfType<JsonObject>().FirstOrDefault(l => l["id"]?.ToJsonString().Trim('"') == id);
                if (lib != null) { name = U.Clean(lib.Str("title")); break; }
            }
            return ("Editing " + tab, name);
        }
        return ("Using Rhyolite", S.Layout != null ? U.Clean(S.Layout.Str("title")) + (tab != "" ? " · " + tab : "") : "");
    }

    /* ---------- shell ---------- */
    void Build() {
        Instances.ListChanged += () => { if (S.View == "robloxes") RenderSide(); };
        app.ColumnDefinitions = new ColumnDefinitions("230,*");
        app.RowDefinitions = new RowDefinitions("48,*,24");
        // title (logo + name)
        var ttl = U.H(10, U.Logo(26), title); ttl.Margin = new Thickness(Paths.IsMac ? 78 : 26, 0, 0, 0); ttlRow = ttl;
        ttlBox = new Border { Child = ttl, Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 1, 1) }; ttlBox.Edge("Out");
        Drag(ttlBox); app.Children.Add(ttlBox);
        // top bar
        var top = new Grid { Margin = new Thickness(10, 8, Paths.IsWindows && ExtendClientAreaToDecorationsHint ? 160 / UiScale : 10, 8) }; topBar = top;
        top.ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto,Auto,Auto,Auto");
        var srch = new Panel { Children = { search, Icons.Make("search", 16, "Font").Margin(12, 0, 0, 0) } };
        ((Control)srch.Children[1]).HorizontalAlignment = HorizontalAlignment.Left; ((Control)srch.Children[1]).IsHitTestVisible = false; srch.Children[1].Opacity = .7;
        search.TextChanged += (_, _) => { S.Search = (search.Text ?? "").Trim(); RenderSide(); RenderContent(); };
        top.Children.Add(srch);
        libs.SelectionChanged += (_, _) => { if (!fillingLibs && libs.SelectedItem is ComboBoxItem it && it.Tag is long id) Send(new JsonObject { ["type"] = "select", ["id"] = id }); };
        libs.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(libs, 1); top.Children.Add(libs);
        void Add(int col, Control c) { c.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(c, col); top.Children.Add(c); }
        var bell = U.Pill(new Panel { Children = { Icons.Make("bell", 16, "Font"), Notifications.Badge } }, Notifications.Toggle, "Notifications");
        Notifications.Badge.Margin = new Thickness(0, -2, -6, 0);
        Notifications.BellPill = bell; Notifications.Init();
        Add(2, bell);
        Add(3, U.Pill(Icons.Make("file-code", 16, "Font"), () => { S.View = S.View == "editor" ? Back() : "editor"; RenderAll(); }, "Script editor: write Luau and execute it on a linked device"));
        showSw = new SwitchView();
        showPill = U.Pill(U.H(8, U.T("In game", 13), showSw), () => { S.Shown = !S.Shown; showSw.On = S.Shown; Send(new JsonObject { ["type"] = "showInGame", ["shown"] = S.Shown }); }, "Show or hide the UI inside Roblox");
        Add(4, showPill);
        var loadLabel = U.T("Load UI");
        targetPill = Targets.Pill(); targetPill.Margin = new Thickness(0, 0, 8, 0); targetPill.IsVisible = false;
        Add(5, U.H(0, targetPill, U.Pill(U.H(7, Icons.Make("download", 16, "Font"), loadLabel), () => { S.View = S.View == "loader" && HasUI ? "ui" : "loader"; RenderAll(); }, "Load another UI")));
        // a narrower window: the pills drop their words (icons stay, the words are in the tooltips) so the
        // search box keeps room instead of ending up under the UI picker
        void Fit() {
            bool tight = top.Bounds.Width < 940, tighter = top.Bounds.Width < 760;
            loadLabel.IsVisible = !tight;
            connText.IsVisible = !tight;
            if (showPill.Child is StackPanel sp && sp.Children.Count > 0) sp.Children[0].IsVisible = !tight;
            libs.MaxWidth = tighter ? 110 : tight ? 150 : 220;
        }
        top.SizeChanged += (_, _) => Fit();
        top.ColumnDefinitions[0].MinWidth = 110;
        Add(6, U.Pill(Icons.Make("settings", 16, "Font"), () => Settings.Open(), "Settings: game, account, device and app options"));
        connPill = U.Pill(U.H(8, dot, connText), () => { if (!S.Game) { Toast("Roblox isn't connected yet"); return; } S.View = S.View == "player" ? Back() : "player"; RenderAll(); }, "Player options (walk speed, jump power, noclip)");
        Add(7, connPill);
        var topBox = new Border { Child = top, Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1) }; topBox.Edge("Out");
        Drag(topBox);
        Grid.SetColumn(topBox, 1); app.Children.Add(topBox);
        // sidebar
        // (Load UI stays in the top bar; the bottom of the sidebar shows your Discord account)
        var load = DiscordCard.Build();
        var side = new DockPanel();
        var music = MusicPlayer.Build();
        var sideHold = new StackPanel { Children = { music, load } }; // (one holder, so hiding it leaves their own showing / hiding alone)
        DockPanel.SetDock(sideHold, Dock.Bottom); side.Children.Add(sideHold);
        sideFoot = new Control[] { sideHold };
        side.Children.Add(new ScrollViewer { Content = sideTabs, Padding = new Thickness(0, 6) });
        sideBox = new Border { Child = side, BorderThickness = new Thickness(0, 0, 1, 0) }; sideBox.Edge("Out");
        Grid.SetRow(sideBox, 1); app.Children.Add(sideBox);
        // content
        // announcements from GitHub (community.json) sit above the page
        var contentCol = new DockPanel();
        DockPanel.SetDock(CommunityUi.Banners, Dock.Top); contentCol.Children.Add(CommunityUi.Banners); contentCol.Children.Add(content);
        Grid.SetRow(contentCol, 1); Grid.SetColumn(contentCol, 1); app.Children.Add(contentCol);
        // footer
        var upd = U.T("check for updates", 11, .6); upd.TextDecorations = TextDecorations.Underline; upd.Click(() => _ = Core.Update.Check(true)); upd.Hand();
        var bug = U.T("report a bug", 11, .6); bug.TextDecorations = TextDecorations.Underline; bug.Click(CommunityUi.ReportBug); bug.Hand();
        var foot = U.H(6, U.H(0, U.T("Rhyolite ", 11, .6), verText), U.T("·", 11, .6), upd, U.T("·", 11, .6), bug, U.T("·", 11, .6), footInfo);
        foot.HorizontalAlignment = HorizontalAlignment.Center;
        var footBox = new Border { Child = foot, BorderThickness = new Thickness(0, 1, 0, 0) }; footBox.Edge("Out");
        Grid.SetRow(footBox, 2); Grid.SetColumnSpan(footBox, 2); app.Children.Add(footBox);
        app.Bind(Panel.BackgroundProperty, U.Res("Bg"));
        root.Children.Add(Fx.Layer);
        root.Children.Add(app);
        toast.Bg("Main"); toast.Edge("Out"); toast.Child = U.T("", 13, wrap: true);
        toast.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) } };
        root.Children.Add(toast);
        root.Children.Add(Pad.Layer);
    }
    public Panel RootPanel => root;
    /// "Interface size" (App settings): the whole window drawn smaller or larger (80-125%)
    readonly LayoutTransformControl scaler = new();
    public static double UiScale { get => Math.Clamp(Data.Options.Num("uiScale", 1), .8, 1.25); set { Data.Options["uiScale"] = value; Data.Save(); I?.ApplyScale(); } }
    public void ApplyScale() {
        var s = UiScale; scaler.LayoutTransform = Math.Abs(s - 1) < .01 ? null : new ScaleTransform(s, s);
        // the room kept for Windows' minimise / maximise / close buttons doesn't shrink with the interface size
        // (at a smaller size the status pill went under the minimise button)
        if (topBar != null && Paths.IsWindows && ExtendClientAreaToDecorationsHint) topBar.Margin = new Thickness(10, 8, 160 / s, 8);
    }
    Grid? topBar;
    public Grid AppGrid => app;
    /// LB / RB on a controller: the previous / next tab (Settings' own tabs while it's open)
    public void CycleTab(int d) {
        if (Settings.IsOpen) {
            var ids = Options.Pages.Select(p => p.id).ToArray(); // (controller bumpers: the options pages on the left)
            int i = Array.IndexOf(ids, Options.Page); Options.Page = ids[((i < 0 ? 0 : i) + d + ids.Length) % ids.Length]; Settings.Render(); return;
        }
        var names = S.Layout?.Arr("tabs").OfType<JsonObject>().Select(t => t.Str("name")).ToList() ?? new();
        if (S.View != "ui" || names.Count == 0) return;
        int j = names.IndexOf(S.Tab ?? ""); S.Tab = names[((j < 0 ? 0 : j) + d + names.Count) % names.Count]; S.Search = ""; search.Text = ""; RenderAll();
    }
    void Drag(Control c) => c.PointerPressed += (_, e) => {
        if (e.Source == c && e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) { if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; else BeginMoveDrag(e); }
    };

    bool HasUI => S.Layout != null || (S.Mode == "mirror" && S.Mirror != null);
    string Back() => HasUI ? "ui" : "loader";
    public void AutoView(string v) { if (S.View is not ("robloxes" or "builder" or "install" or "accounts" or "farm" or "webclient" or "addons" or "mcr" or "inputscript" or "stats" or "launched" or "games" or "hub" or "explorer" or "spy" or "guide")) S.View = v; }

    /* ---------- talking to the hub ---------- */
    public void Send(JsonObject m) => Task.Run(() => Hub.Instance.FromUI(m));
    // "p:" keys belong to the Player page, "g:" to graphics, everything else to the loaded UI
    public void SendSet(string k, JsonNode? v) {
        if (k.StartsWith("p:")) Send(new JsonObject { ["type"] = "player", ["key"] = k[2..], ["value"] = v?.DeepClone() });
        else if (k.StartsWith("g:")) Send(new JsonObject { ["type"] = "gfx", ["key"] = k[2..], ["value"] = v?.DeepClone() });
        else Send(new JsonObject { ["type"] = "set", ["k"] = k, ["v"] = v?.DeepClone() });
    }
    public void Set(string k, JsonNode? v) { S.Values[k] = v?.DeepClone(); SendSet(k, v); }

    void Handle(JsonObject m) {
        using var _perf = Perf.Of("ui: bridge message " + m.Str("type"));
        switch (m.Str("type")) {
            case "game":
                S.Game = m.Bool("connected");
                if (!S.Game) { S.Layout = null; S.Libs = new(); S.Mirror = null; S.Mode = "layout"; Mirrors.Clear(); RemoteSpy.Reset(); AutoView("loader"); RenderAll(); }
                else RenderSide(); // (Explorer and Remote Spy show up)
                UpdateConn(); break;
            case "explorer": Explorer.OnMessage(m); break;
            case "spy": RemoteSpy.OnMessage(m); break;
            case "hello": S.Player = m.Str("player"); S.Bridge = m.Str("bridge"); S.UserId = m.Long("userId"); UpdateConn(); break;
            case "libs":
                S.Libs = (JsonArray)m.Arr("libs").DeepClone(); S.Selected = m.Long("selected");
                FillLibs(); RenderSide();
                { var sel = S.Libs.OfType<JsonObject>().FirstOrDefault(l => l.Long("id") == S.Selected);
                  if (sel != null && sel.Str("kind") != "mirror" && S.Mode == "mirror") { S.Mode = "layout"; S.Mirror = null; RenderAll(); } }
                if (S.Libs.Count == 0) { S.Layout = null; AutoView("loader"); RenderAll(); }
                UpdateConn(); break;
            case "layout": {
                bool first = S.Layout == null || S.Mode != "layout";
                S.Mode = "layout";
                S.Layout = (JsonObject)m.Obj("layout").DeepClone();
                S.Values = m.Obj("values").ToDictionary(kv => kv.Key, kv => kv.Value?.DeepClone());
                SetShown(m.Bool("shown", true));
                if (S.Layout["theme"] is JsonObject th) { S.UiTheme = (JsonObject)th.DeepClone(); ApplyAppTheme(); }
                if (first || S.RunKind == "busy") AutoView("ui");
                RenderAll(); UpdateConn(); break;
            }
            case "values":
                foreach (var (k, v) in m.Obj("values")) { S.Values[k] = v?.DeepClone(); if (S.Updaters.TryGetValue(k, out var l)) foreach (var f in l.ToList()) f(v); }
                break;
            case "shown": SetShown(m.Bool("shown")); break;
            case "mirror": {
                var mm = Mirrors.Apply(m);
                if (m["id"]?.ToJsonString().Trim('"') != S.Selected.ToString()) break; // an OffLoad tab's view: its groupbox draws it
                // (a different OffLoad than the one on screen, e.g. the real window after a loading screen: drawn afresh)
                var mid = m["id"]?.ToJsonString().Trim('"') ?? "";
                bool first = S.Mode != "mirror" || S.Mirror == null || shownMirror != mid;
                S.Mode = "mirror"; S.Mirror = mm; shownMirror = mid;
                if (first) { AutoView("ui"); RenderAll(); UpdateConn(); }
                break;
            }
            case "inspect": ShowInspect(m.Str("text")); break;
            case "playerState":
                foreach (var (k, v) in m.Obj("values")) { S.Values[k] = v?.DeepClone(); if (S.Updaters.TryGetValue(k, out var l)) foreach (var f in l.ToList()) f(v); }
                break;
            case "hint": Toast(m.Str("text")); break;
            case "version": S.Version = m.Str("version"); verText.Text = "v" + S.Version; S.Features = m.Obj("features").DeepClone() as JsonObject ?? new(); break;
            case "alert": Notifications.Alert(m); break;
            case "devices": S.Devices = Hub.Instance.Devices; S.LanOn = m.Bool("lan"); Targets.DevicesChanged(); Editor.DevicesChanged(); if (targetPill != null) targetPill.IsVisible = S.Devices.Count >= 2; break;
            case "exec": case "check": case "output": Editor.OnMessage(m); break;
            case "run":
                SetRun(m.Bool("ok") ? (m.Bool("pending") ? "busy" : "ok") : "err", m.Str("text"));
                if (m.Bool("ok") && !m.Bool("pending") && S.View != "editor") { AutoView("ui"); RenderAll(); }
                break;
            case "error": Toast(m.Str("text")); SetRun("err", m.Str("text")); break;
        }
    }

    void FillLibs() {
        fillingLibs = true;
        libs.Items.Clear();
        foreach (var l in S.Libs.OfType<JsonObject>()) {
            var it = new ComboBoxItem { Content = U.Clean(l.Str("title")), Tag = l.Long("id") };
            libs.Items.Add(it);
            if (l.Long("id") == S.Selected) libs.SelectedItem = it;
        }
        fillingLibs = false;
    }
    void SetShown(bool v) { S.Shown = v; if (showSw != null) showSw.On = v; }
    void SetRun(string kind, string text) { S.RunKind = kind; S.RunText = text; if (S.View == "loader") RenderContent(); }

    void UpdateConn() {
        dot.Background = new SolidColorBrush(Color.Parse(S.Game ? "#3ad46a" : "#e05050"));
        connText.Text = S.Game ? (S.Player is { Length: > 0 } ? "@" + S.Player : "Connected") : "Waiting for Roblox";
        footInfo.Text = S.Game ? "connected to Roblox" + (S.Bridge is { Length: > 0 } ? " · bridge " + S.Bridge : " · old bridge, run it again") : "run the bridge line in your executor";
        libs.IsVisible = S.Game && S.Libs.Count >= 2;
        if (showPill != null) showPill.IsVisible = S.Game && (S.Layout != null || S.Mode == "mirror");
        if (S.View == "loader") RenderContent();
    }

    /* ---------- theme ---------- */
    public void ApplyAppTheme() {
        // Christmas is the default now: switched to once (picking another theme afterwards sticks)
        if (Data.Options["christmasDefault"] == null) { Data.Options["christmasDefault"] = true; Data.Options["theme"] = "christmas"; Data.Save(); }
        var choice = Data.Options.Str("theme", "christmas");
        var p = AppTheme.All.TryGetValue(choice, out var x) ? x : AppTheme.All["auto"];
        if (choice == "custom") { var c = Options.Custom(); p = new Palette("Custom", c["bg"], c["main"], c["acc"], c["out"], c["font"]); }
        if (choice == "auto" && S.UiTheme is { } t)
            p = new Palette("Match loaded UI", "#" + t.Str("background", "0f0f0f"), "#" + t.Str("main", "191919"), "#" + t.Str("accent", "7d55ff"), "#" + t.Str("outline", "282828"), "#" + t.Str("font", "ffffff"));
        if (p != AppTheme.Current || Application.Current!.Resources.Count == 0) AppTheme.Apply(p);
        Fx.Apply(p.Fx, this);
    }

    /* ---------- rendering ---------- */
    public void RenderAll() { RenderSide(); RenderContent(); }

    Border SideTab(string icon, string text, bool on, Action click) {
        var b = new Border { MinHeight = 38, Padding = new Thickness(compact ? 0 : 12, 0), CornerRadius = new CornerRadius(AppTheme.R), Margin = new Thickness(on ? 0 : 5, 0), Opacity = on ? 1 : .5, Background = Brushes.Transparent };
        if (compact) { var ic = Icons.Make(icon, 18); ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; b.Child = new StackPanel { Children = { ic }, VerticalAlignment = VerticalAlignment.Center }; ToolTip.SetTip(b, text); ToolTip.SetPlacement(b, PlacementMode.Right); }
        else b.Child = U.H(10, Icons.Make(icon, 16), U.T(text, 13));
        if (on) b.Bg("Main");
        b.PointerEntered += (_, _) => { if (!on) { b.Opacity = .8; b.Margin = new Thickness(2, 0); b.Bg("MainHalf"); } };
        b.PointerExited += (_, _) => { if (!on) { b.Opacity = .5; b.Margin = new Thickness(5, 0); b.Background = Brushes.Transparent; } };
        // the page you're already on: nothing happens (it used to draw the whole page again, which stuttered)
        b.Click(() => { if (!on) click(); });
        return b;
    }

    /// a darker little tab under Instances for one Roblox: click opens it over the whole page with the keyboard on
    /// it (no second click needed), drag moves it up or down the list, Shift+click links it with others
    Border InstanceTab(Proc p, StackPanel list, List<Proc> shown) {
        bool on = Instances.FullPid == p.Pid, linked = InputLink.IsLinked(p.Pid);
        var name = U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox " + p.Pid);
        if (AccountsPage.HideIdentity && (p.Display != "" || p.Name != "")) name = AccountsPage.Stars;
        var av = Launched.RemoteImage(p.UserId != 0 ? RobloxWeb.Avatar(p.UserId) : Task.FromResult<byte[]?>(null), 20, 10);
        var t = U.T(name, 12, on ? 1 : .75); t.TextTrimming = TextTrimming.CharacterEllipsis;
        var grip = Icons.Make("grip-vertical", 12, "Font"); grip.Opacity = .35;
        // (each control can only be put in one place: building the row twice for a linked one crashed the side panel)
        var row = linked ? U.Row(8, av, t.Star(), Icons.Make("link", 12, "Acc")) : U.Row(8, av, t.Star());
        row = U.Row(4, grip, row.Star());
        // icons only: just the avatar (the name is in the tooltip)
        if (compact) { row = U.Row(0, av); av.HorizontalAlignment = HorizontalAlignment.Center; ToolTip.SetTip(av, name); }
        var b = new Border { MinHeight = 32, Padding = compact ? new Thickness(0, 4) : new Thickness(6, 0, 8, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = row, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Classes = { "pad" } };
        b.Bg("Bg"); b.Edge(on || linked ? "Acc" : "Out");
        if (on) t.Fg("Acc");
        b.PointerEntered += (_, _) => { if (!on && !linked) b.Edge("Font"); }; b.PointerExited += (_, _) => { if (!on && !linked) b.Edge("Out"); };
        var pid = p.Pid;
        Point? down = null; bool dragged = false; int startIndex = 0;
        b.PointerPressed += (_, e) => {
            if (!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return;
            down = e.GetPosition(list); dragged = false; startIndex = list.Children.IndexOf(b); e.Pointer.Capture(b); e.Handled = true;
        };
        b.PointerMoved += (_, e) => {
            if (down is not { } d0) return;
            var at = e.GetPosition(list);
            if (!dragged && Math.Abs(at.Y - d0.Y) < 6) return;
            dragged = true; b.Opacity = .7; b.ZIndex = 5;
            // moves past a neighbour once the pointer is over its middle
            int i = list.Children.IndexOf(b);
            for (int j = 0; j < list.Children.Count; j++) {
                if (j == i) continue;
                var c = list.Children[j]; var mid = c.Bounds.Y + c.Bounds.Height / 2;
                if ((j < i && at.Y < mid) || (j > i && at.Y > mid)) { list.Children.Move(i, j); break; }
            }
        };
        void End(bool click, KeyModifiers mods) {
            if (down == null) return;
            down = null; b.Opacity = 1; b.ZIndex = 0;
            if (dragged) {
                int to = list.Children.IndexOf(b);
                if (to != startIndex) Dispatcher.UIThread.Post(() => Instances.MoveTo(p, to, shown));
                return;
            }
            if (!click) return;
            if ((mods.HasFlag(KeyModifiers.Shift) || Win32.ShiftDown()) && InputLink.Supported) { InputLink.Toggle(pid); RenderSide(); Toast(InputLink.IsLinked(pid) ? (InputLink.Count >= 2 ? $"{InputLink.Count} linked" : "Linked. Shift+click another one") : "Unlinked"); return; }
            bool was = S.View == "robloxes"; S.View = "robloxes"; Instances.Show(pid); if (was) RenderSide(); else RenderAll();
            Docking.Focus(pid, 250); // once it's in place: it takes the keyboard and mouse straight away
        }
        // (the click is handled before letting go of the pointer: letting go first counted as "cancelled" and the click did nothing)
        b.PointerReleased += (_, e) => {
            var pt = e.GetPosition(b);
            bool inside = pt.X >= 0 && pt.Y >= 0 && pt.X <= b.Bounds.Width && pt.Y <= b.Bounds.Height;
            End(e.InitialPressMouseButton == MouseButton.Left && inside, e.KeyModifiers);
            e.Pointer.Capture(null);
        };
        b.PointerCaptureLost += (_, _) => End(false, KeyModifiers.None);
        return b.Tip("Open " + name + " over the whole page · drag to move it · Shift+click to control several at once");
    }

    /* ---------- what's running (the sidebar shows Launched only while a Roblox is open) ---------- */
    public static List<Proc> Running = new();
    DispatcherTimer? runningTimer; bool runningBusy;
    void WatchRunning() {
        runningTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => {
            if (runningBusy) return; runningBusy = true;
            Launched.Bg(Manager.List, l => {
                runningBusy = false;
                var now = l.Where(x => x.HasWindow || x.Headless).ToList();
                bool had = Running.Count > 0; Running = now;
                if (had != now.Count > 0) RenderSide();
            }, _ => runningBusy = false);
        });
        runningTimer.Start();
    }
    static string OffLoadName(JsonObject l) {
        var title = l.Str("title");
        if (Prefs.Data.Obj("offloadNames")[title] is JsonValue v && v.TryGetValue<string>(out var n) && n != "") return n;
        // the UI's own name is its ScreenGui's, often "Hub_SomeStyle" (XT_LiquidGlass): the part before the _ is the hub
        var i = title.IndexOf(" · "); var name = U.Clean(i >= 0 ? title[(i + 3)..] : title);
        var u = name.IndexOf('_'); if (u >= 2) name = name[..u];
        return name;
    }
    Border OffLoadTab(JsonObject l) {
        long id = l.Long("id");
        bool on = S.View == "ui" && S.Mode == "mirror" && S.Selected == id;
        var b = SideTab("app-window", OffLoadName(l), on, () => {
            if (on) return; // (already open; also lets a double-click reach it to rename)
            if (S.Selected != id) { S.Selected = id; Send(new JsonObject { ["type"] = "select", ["id"] = id }); }
            S.View = "ui"; RenderAll();
        });
        b.DoubleTapped += (_, e) => { e.Handled = true; Rename(); };
        // (right-click renames too)
        b.AddHandler(PointerReleasedEvent, (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; Rename(); } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        void Rename() {
            if (b.Child is not StackPanel sp || sp.Children.LastOrDefault() is not TextBlock label) return;
            var box = new TextBox { Text = label.Text, MinHeight = 26, Height = 26, Padding = new Thickness(6, 2), FontSize = 13, MinWidth = 120 };
            sp.Children[sp.Children.Count - 1] = box;
            bool done = false;
            void Finish(bool save) {
                if (done) return; done = true;
                var all = (JsonObject)Prefs.Data.Obj("offloadNames").DeepClone();
                var name = (box.Text ?? "").Trim();
                if (save) { if (name == "") all.Remove(l.Str("title")); else all[l.Str("title")] = name; Prefs.Set("offloadNames", all); }
                RenderSide();
            }
            box.KeyDown += (_, k) => { if (k.Key == Key.Enter) Finish(true); else if (k.Key == Key.Escape) Finish(false); };
            box.LostFocus += (_, _) => Finish(true);
            Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); });
        }
        return b.Tip("Double-click (or right-click) to rename");
    }
    public void FullContent(bool on) => content.Padding = new Thickness(on ? 0 : 8);

    /// "Only icons in the side panel on Instances" (App settings): more room for the Robloxes
    bool compact;
    public static bool IconSidebar { get => Data.Options.Bool("iconSidebar"); set { Data.Options["iconSidebar"] = value; Data.Save(); } }
    public void RenderSide() {
        compact = IconSidebar && S.View == "robloxes";
        sideTabs.Children.Clear();
        if (S.F("dock")) {
            bool here = S.View == "robloxes";
            var open = here ? Instances.Listed : new List<Proc>();
            var it = SideTab("layout-grid", "Instances", here && Instances.FullPid == 0, () => { S.View = "robloxes"; Instances.Show(0); RenderAll(); });
            if (open.Count > 0 && !compact && it.Child is StackPanel sp) { var chev = Icons.Make("chevron-down", 14); chev.Opacity = .6; sp.Children.Add(chev); }
            sideTabs.Children.Add(it);
            // a shortcut to each Roblox: opens it over the whole page (drag to change the order)
            if (open.Count > 0) {
                var list = new StackPanel { Spacing = 2, Margin = compact ? new Thickness(8, 2, 8, 6) : new Thickness(14, 2, 6, 6) };
                var ordered = Instances.Ordered(open);
                foreach (var p in ordered) { try { list.Children.Add(InstanceTab(p, list, ordered)); } catch { } } // (one shortcut failing never empties the side panel)
                sideTabs.Children.Add(list);
            }
        }
        // Launched: only while a Roblox is open
        if (Running.Count > 0 || S.View == "launched")
            sideTabs.Children.Add(SideTab("monitor-play", Running.Count > 1 ? $"Launched ({Running.Count})" : "Launched", S.View == "launched", () => { S.View = "launched"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("layout-template", "UI Builder", S.View == "builder", () => { S.View = "builder"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("users", "Accounts", S.View == "accounts", () => { S.View = "accounts"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("sprout", "Farm", S.View == "farm", () => { S.View = "farm"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("chart-line", "Stats", S.View == "stats", () => { S.View = "stats"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("gamepad-2", "Games", S.View == "games", () => { S.View = "games"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("download", "Installation", S.View == "install", () => { S.View = "install"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("globe", "WebClient", S.View is "webclient" or "inputscript", () => { S.View = "webclient"; RenderAll(); }));
        sideTabs.Children.Add(SideTab("puzzle", "Add-ons", S.View == "addons", () => { S.View = "addons"; RenderAll(); }));
        // an add-on that's open gets its own tab (MCR Client: while it's open or connected)
        if (McrPage.Visible) {
            var live = Mcr.Running().Count;
            sideTabs.Children.Add(SideTab("pickaxe", live > 1 ? $"MCR ({live})" : "MCR", S.View == "mcr", () => { S.View = "mcr"; RenderAll(); }));
        }
        sideTabs.Children.Add(SideTab("scroll-text", "Script Hub", S.View == "hub", () => { S.View = "hub"; RenderAll(); }));
        if (MiscClientPage.Visible) {
            var liveMisc = MiscClient.Running().Count;
            sideTabs.Children.Add(SideTab("sparkles", liveMisc > 1 ? $"Headless ({liveMisc})" : "Headless", S.View == "misc", () => { S.View = "misc"; RenderAll(); }));
        }
        // the bridge's tools: only while Roblox is connected
        if (S.Game) {
            sideTabs.Children.Add(SideTab("folder-tree", "Explorer", S.View == "explorer", () => { S.View = "explorer"; RenderAll(); }));
            sideTabs.Children.Add(SideTab("radar", "Remote Spy", S.View == "spy", () => { S.View = "spy"; RenderAll(); }));
        }
        sideTabs.Children.Add(SideTab("book-open", "Guide", S.View == "guide", () => { S.View = "guide"; RenderAll(); }));
        // each OffLoad (a UI loaded from the app) gets its own tab, so you can go back to it; double-click renames it
        foreach (var l in S.Libs.OfType<JsonObject>().Where(l => l.Str("kind") == "mirror")) sideTabs.Children.Add(OffLoadTab(l));
        var uiTitle = S.Mode == "mirror" && S.Mirror != null ? U.Clean(S.Mirror.Title) : S.Layout != null ? U.Clean(S.Layout.Str("title")) : "";
        title.Text = "Rhyolite"; Title = "Rhyolite"; // (the app's name stays, whichever UI is open)
        // a live view gets the whole width (like the web version's full mode)
        bool full = false; // (OffLoads keep the sidebar: each has its own tab there)
        app.ColumnDefinitions[0].Width = full ? new GridLength(0) : new GridLength(compact ? 64 : 230);
        sideBox.IsVisible = ttlBox.IsVisible = !full;
        title.IsVisible = !compact; ttlRow.Margin = new Thickness(compact ? 19 : Paths.IsMac ? 78 : 26, 0, 0, 0);
        if (sideFoot != null) foreach (var c in sideFoot) c.IsVisible = !compact; // (Discord card and music: too wide)
        if (S.View == "player") sideTabs.Children.Add(SideTab("user", "Player", true, () => { }));
        if (S.Layout == null || S.Mode == "mirror") return;
        var tabs = S.Layout.Arr("tabs").OfType<JsonObject>().ToList();
        if (!tabs.Any(t => t.Str("name") == S.Tab)) S.Tab = tabs.FirstOrDefault()?.Str("name");
        foreach (var t in tabs) {
            var name = t.Str("name");
            sideTabs.Children.Add(SideTab(t.Str("icon"), U.Clean(name), S.View == "ui" && name == S.Tab && S.Search == "", () => { S.Tab = name; S.View = "ui"; S.Search = ""; search.Text = ""; RenderAll(); }));
        }
    }

    string shownView = "";
    string shownMirror = "";
    Border? targetPill;
    public void RenderContent() {
        using var _perf = Perf.Of("ui: page " + S.View);
        S.Updaters.Clear(); Menu.Close();
        if (S.View != "robloxes") Instances.Leave();
        if (S.View != "editor") Editor.Closed();
        if (S.View != "builder") Builder.Closed();
        bool newView = S.View != shownView; shownView = S.View;
        content.Child = S.View switch {
            "robloxes" when OperatingSystem.IsWindows() || S.F("dock") => Instances.Render(),
            "robloxes" => Placeholder("Instances", "layout-grid", "Docking Roblox windows into the app works on Windows."),
            "builder" => Builder.Render(),
            "install" => Installation.Render(),
            "accounts" => AccountsPage.Render(),
            "farm" => FarmPage.Render(),
            "webclient" => WebClientPage.Render(),
            "addons" => AddonsPage.Render(),
            "mcr" => McrPage.Render(),
            "misc" => MiscClientPage.Render(),
            "inputscript" => ScriptEditor.Render(),
            "stats" => StatsPage.Render(),
            "launched" => U.Scroll(Launched.Render()),
            "games" => Games.Render(),
            "hub" => ScriptHub.Render(),
            "explorer" when S.Game => Explorer.Render(),
            "spy" when S.Game => RemoteSpy.Render(),
            "explorer" or "spy" => Placeholder(S.View == "spy" ? "Remote Spy" : "Explorer", S.View == "spy" ? "radar" : "folder-tree", "Connect Roblox first: run the bridge line in your executor. This tab shows up while it's connected."),
            "guide" => Guide.Render(),
            "editor" => Editor.Render(),
            "player" => PlayerPage(),
            _ when S.View == "loader" || !HasUI => LoaderView(),
            _ when S.Mode == "mirror" && S.Mirror != null => MirrorPage(),
            _ => LayoutView.Render(),
        };
        if (newView && content.Child is Control cc) Anim.In(cc, 6); // a new page fades in
    }

    /// the Player page: settings for your character in Roblox (through the bridge, "p:" keys)
    Control PlayerPage() {
        JsonObject Sl(string k, string t, int min, int max) => new() { ["k"] = k, ["t"] = "slider", ["text"] = t, ["min"] = min, ["max"] = max, ["rounding"] = 0, ["suffix"] = "" };
        JsonObject FlySl() { var o = Sl("p:flySpeed", "Fly speed", 5, 1000); o["typable"] = true; o["typedMax"] = 10000; return o; }
        JsonObject Tg(string k, string t) => new() { ["k"] = k, ["t"] = "toggle", ["text"] = t };
        JsonObject Lb(string k, string t, string? key = null, string kind = "key") { var o = new JsonObject { ["k"] = k, ["t"] = "label", ["text"] = t }; if (key != null) o["addons"] = new JsonArray(new JsonObject { ["k"] = key, ["t"] = kind, ["press"] = true }); return o; }
        JsonObject Info(string k, string t) => new() { ["k"] = k, ["t"] = "label", ["text"] = t, ["wrap"] = true };
        var L = U.V(6,
            LayoutView.Box("Movement", "player/movement", Sl("p:walkspeed", "Walk speed", 0, 250), Sl("p:jumppower", "Jump power", 0, 300), Tg("p:noclip", "Noclip"), Tg("p:fly", "Fly (Space / A up, Ctrl / B down)"), FlySl(), new JsonObject { ["k"] = "p:reset", ["t"] = "button", ["text"] = "Reset to normal" }),
            LayoutView.Box("Controller binds", "player/pad", Lb("p:pl1", "Walk speed up", "p:pad_speedUp", "pad"), Lb("p:pl2", "Walk speed down", "p:pad_speedDown", "pad"), Lb("p:pl3", "Jump power up", "p:pad_jumpUp", "pad"), Lb("p:pl4", "Jump power down", "p:pad_jumpDown", "pad"), Lb("p:pl5", "Noclip on / off", "p:pad_noclip", "pad"), Lb("p:pl6", "Fly on / off", "p:pad_fly", "pad"),
                Info("p:pinfo", "Click a bind, then press a controller button. For a combo, hold one button and press another (e.g. hold LB, press D-Pad Up) so it doesn't clash with the game. Esc clears it. These work in Roblox like the keyboard keys.")),
            LayoutView.Box("About", "player/about", Info("p:info", (S.Player is { Length: > 0 } ? "@" + S.Player + " · " : "") + "These apply to your character in Roblox and stay on after you respawn. Reset puts the game's own values back.")));
        var R = U.V(6, LayoutView.Box("Keybinds", "player/keybinds", Lb("p:lk1", "Walk speed up", "p:key_speedUp"), Lb("p:lk2", "Walk speed down", "p:key_speedDown"), Sl("p:speedStep", "Walk speed step", 1, 50),
            Lb("p:lk3", "Jump power up", "p:key_jumpUp"), Lb("p:lk4", "Jump power down", "p:key_jumpDown"), Sl("p:jumpStep", "Jump power step", 1, 50), Lb("p:lk5", "Noclip on / off", "p:key_noclip"), Lb("p:lk6", "Fly on / off", "p:key_fly"),
            Info("p:info2", "Click a key to change it (Esc clears it). Hold a speed / jump key to keep changing. The keys work in Roblox even with this app minimised or closed, and everything here saves by itself.")));
        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        R.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(R, 1); cols.Children.Add(L); cols.Children.Add(R);
        return U.Scroll(cols);
    }

    Control MirrorPage() {
        var note = U.T("Live view · Ctrl+click a part to inspect it · sliders and dragging need its OffLoad tab open in Roblox (or popped out)", 11, .5, wrap: true);
        note.HorizontalAlignment = HorizontalAlignment.Center; note.TextAlignment = TextAlignment.Center;
        var d = new DockPanel(); DockPanel.SetDock(note, Dock.Bottom); d.Children.Add(note); d.Children.Add(new MirrorView(S.Selected.ToString(), "fill"));
        return d;
    }
    void ShowInspect(string text) {
        var pre = new SelectableTextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.NoWrap };
        Border? o = null;
        var head = U.Row(8, U.T("What this part is made of", 14, bold: true).Star(), U.Btn("Copy", () => { _ = Clipboard?.SetTextAsync(text); Toast("Copied"); }), U.Btn("Close", () => root.Children.Remove(o!)));
        var box = U.Box(new DockPanel { Children = { head, new ScrollViewer { Content = pre, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) } } }, "BgSolid", "Out", 14, 14);
        DockPanel.SetDock(head, Dock.Top);
        box.MaxWidth = 900; box.MaxHeight = 640; box.Margin = new Thickness(30);
        o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = box };
        o.PointerPressed += (_, e) => { if (e.Source == o) root.Children.Remove(o); };
        AddOverlay(o);
    }

    Control Placeholder(string name, string icon, string text) {
        var p = U.V(10, Icons.Make(icon, 40), U.T(name, 18, bold: true), U.T(text, 13, .6, wrap: true));
        p.HorizontalAlignment = HorizontalAlignment.Center; p.VerticalAlignment = VerticalAlignment.Center; p.MaxWidth = 420;
        foreach (var c in p.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
        return p;
    }

    Control LoaderView() {
        var hero = U.V(6, U.Logo(64), U.T("Rhyolite", 22, bold: true), U.T("Rhyolite UIs on your desktop", 13, .6));
        foreach (var c in hero.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
        hero.Margin = new Thickness(0, 18, 0, 14);
        var ta = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, Watermark = "loadstring(game:HttpGet(\"...\"))()", Text = Prefs.Get("lastSource"), CornerRadius = new CornerRadius(8), FontFamily = FontFamily };
        ta.TextChanged += (_, _) => Prefs.Set("lastSource", ta.Text ?? "");
        void Go() {
            var src = (ta.Text ?? "").Trim();
            if (src == "") { Toast("Paste a loadstring first"); return; }
            if (!S.Game) { SetRun("err", "Roblox isn't connected yet: run the bridge line below in your executor."); return; }
            Prefs.Set("lastSource", src); SetRun("busy", "Sending to Roblox...");
            // bridges from 1.32 load it into their own hidden Rhyolite (an OffLoad tab): any UI shows here,
            // and stays hidden in Roblox until you open it from the app
            // to every account picked next to Load UI (each bridge: OffLoad from 1.32, else run as before)
            foreach (var d in Targets.Chosen()) {
                bool offload = Version.TryParse(d.Bridge ?? "", out var bv) && bv >= new Version(1, 32);
                Send(new JsonObject { ["type"] = offload ? "offload" : "run", ["source"] = src, ["devices"] = new JsonArray(d.Id) });
            }
        }
        ta.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; Go(); } };
        var go = U.Btn("Load", Go, height: 34); go.HorizontalAlignment = HorizontalAlignment.Left; go.MinWidth = 90;
        var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }; fill.Bg(S.RunKind == "err" ? "Risky" : "Acc");
        var prog = U.Box(fill, "Main", "Out", 3, border: 0); prog.Height = 4; prog.ClipToBounds = true;
        prog.SizeChanged += (_, _) => fill.Width = prog.Bounds.Width * (S.RunKind == "busy" ? .6 : S.RunKind is "ok" or "err" ? 1 : 0);
        var status = U.T(S.RunText, 13, .8, fg: S.RunKind == "err" ? "Risky" : "Font", wrap: true);
        var body = U.V(10, U.T("Paste any UI's loadstring. It runs in Roblox through your executor and shows up here; in Roblox it stays hidden until you turn on In game.", 13, 1, wrap: true), ta, go, prog, status);
        var step = U.V(8, U.T(S.Game ? "Roblox is connected." : "Connect Roblox: run this once in your executor (it reconnects by itself):", 13, 1, wrap: true));
        if (!S.Game) {
            var code = new SelectableTextBlock { Text = BridgeLine, TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var copy = U.Btn("Copy", () => { _ = Clipboard?.SetTextAsync(BridgeLine); Toast("Copied"); }, height: 30);
            step.Children.Add(U.Box(U.Row(10, code.Star(), copy), "Main", "Out", 8, 10));
        }
        foreach (var tip in new[] { "Put the line in your executor's autoexec folder to have it run every time.", "UIs you load in the executor yourself show up here too.", "Close this window to quit Rhyolite." })
            step.Children.Add(U.H(8, U.T("•", 13, .6), U.T(tip, 13, .8, wrap: true)));
        body.Children.Add(step.Margin(0, 6, 0, 0));
        if (S.Layout != null) body.Children.Add(U.Btn("Back to " + U.Clean(S.Layout.Str("title")), () => { S.View = "ui"; RenderAll(); }));
        var head = U.H(8, Icons.Make("download", 16), U.T("Load a UI", 15));
        var headBox = new Border { Child = head, Height = 40, Padding = new Thickness(14, 0), BorderThickness = new Thickness(0, 0, 0, 1) }; headBox.Edge("Out");
        var card = U.Box(new StackPanel { Children = { headBox, new Border { Child = body, Padding = new Thickness(14) } } });
        card.MaxWidth = 720; card.HorizontalAlignment = HorizontalAlignment.Stretch;
        var col = U.V(0, hero, card); col.MaxWidth = 720;
        return U.Scroll(col);
    }

    /* ---------- bits ---------- */
    DispatcherTimer? toastTimer;
    public void Toast(string text) {
        bool was = toast.IsVisible && toast.Opacity > 0;
        ((TextBlock)toast.Child!).Text = text; toast.IsVisible = true;
        if (!was) Anim.In(toast, 10); else toast.Opacity = 1;
        toastTimer?.Stop();
        toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        toastTimer.Tick += (_, _) => { toastTimer!.Stop(); toast.Opacity = 0; DispatcherTimer.RunOnce(() => { if (toast.Opacity == 0) toast.IsVisible = false; }, TimeSpan.FromMilliseconds(200)); };
        toastTimer.Start();
    }
    /// a full-window layer above the app (under the toast)
    public void AddOverlay(Control c) { root.Children.Insert(root.Children.IndexOf(toast), c); }
    public void Overlay(Popup pop) { root.Children.Add(pop); pop.Closed += (_, _) => root.Children.Remove(pop); pop.IsOpen = true; }

    Action<string?>? keyListener;
    /// the next key press (or mouse button) is a keybind: name, "None" for Escape, null if cancelled
    public void ListenKey(Action<string?> done) {
        keyListener = done;
        AddHandler(PointerPressedEvent, MouseBind, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
    void MouseBind(object? s, PointerPressedEventArgs e) {
        if (keyListener == null) return;
        var p = e.GetCurrentPoint(this).Properties;
        var f = keyListener; keyListener = null; RemoveHandler(PointerPressedEvent, MouseBind);
        e.Handled = true;
        f(p.IsLeftButtonPressed ? "MB1" : p.IsRightButtonPressed ? "MB2" : null);
    }
    void OnKey(object? s, KeyEventArgs e) {
        if (keyListener != null) {
            e.Handled = true;
            var f = keyListener; keyListener = null; RemoveHandler(PointerPressedEvent, MouseBind);
            f(e.Key == Key.Escape ? "None" : LayoutView.KeyName(e));
        }
    }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
struct WinPos { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
}
