using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Misc tab: installs and launches the custom rove fork (MiscClient) against a saved
/// account, targeting a Place ID / Job ID, with editor and remote-spy toggles. Each launched
/// client is a chip at the top; "New" goes back to the launch card.
public static class MiscClientPage {
    static MainWindow W => MainWindow.I!;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");
    static Panel? host;
    static bool hooked;
    static int shown;
    static StackPanel? logLines; static ScrollViewer? logScroll;
    static StackPanel? chips; static TextBlock? stateText;
    static long seen;

    static long selectedAccountId = long.TryParse(Prefs.Get("miscAccountId"), out var v) ? v : 0;
    static string placeId = Prefs.Get("miscPlaceId");
    static string jobId = Prefs.Get("miscJobId");
    static bool withEditor = Prefs.Data.Bool("miscEditor", true);
    static bool withSpy = Prefs.Data.Bool("miscSpy", true);
    static int joinWithSessionId;
    /// "launch" | "session" | "editor"
    static string subView = Prefs.Get("miscSubView", "launch");
    public static void GoToLaunch() { subView = "launch"; Prefs.Set("miscSubView", "launch"); shown = 0; W.RenderAll(); }

    static double installPct;
    static string installMsg = "";
    static CancellationTokenSource? installCts;
    /// auto-install fires once per process: when the tab opens, rove is missing, and we're online
    static bool autoTried;

    public static string Activity() => MiscClient.Running().Count > 0 ? "Running Headless Client" : "Using Headless Client";
    public static bool Visible => true;
    public static void NewSession() => shown = 0;

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            MiscClient.LineAdded += (s, _) => Dispatcher.UIThread.Post(() => { if (Here && s.Id == shown) Catch(s); });
            MiscClient.SessionChanged += s => Dispatcher.UIThread.Post(() => {
                W.RenderSide();
                if (!Here) { if (s.State == "ended") W.Toast($"Headless Client {s.Title}: {s.EndReason}"); return; }
                DrawChips();
                if (s.Id != shown) return;
                if (s.State == "ended") { Draw(); return; }
                if (stateText != null) stateText.Text = StateLine(s);
            });
            MiscClient.Changed += () => Dispatcher.UIThread.Post(() => { if (Here) Draw(); });
            MiscBridge.StatsChanged += _ => Dispatcher.UIThread.Post(() => {
                // lightweight: just rebuild chips so their RAM/FPS/CPU update
                if (Here) DrawChips();
            });
            AccountStore.Saved += () => Dispatcher.UIThread.Post(() => { if (Here && shown == 0) Draw(); });
        }
        if (shown != 0 && MiscClient.Get(shown) == null) shown = 0;
        Draw();
        // auto-install on first open if it's missing. silent, in the background; user can cancel
        if (!autoTried && !MiscClient.Installed && !MiscClient.Busy && MiscClient.Supported
            && string.IsNullOrWhiteSpace(MiscClient.BinaryOverride)) {
            autoTried = true;
            Dispatcher.UIThread.Post(StartInstall, DispatcherPriority.Background);
        }
        return host;
    }
    static bool Here => host?.GetVisualRoot() != null && W.S.View == "misc";

    static void Draw() {
        if (host == null) return;
        host.Children.Clear(); logLines = null; logScroll = null; stateText = null;

        // sub-view switcher: Launch | Editor (Session only shown when one is picked)
        var launchTab = U.Btn("Launch", () => { subView = "launch"; Prefs.Set("miscSubView", "launch"); shown = 0; Draw(); }, primary: subView == "launch", icon: "play", height: 30);
        var editorTab = U.Btn("Editor", () => { subView = "editor"; Prefs.Set("miscSubView", "editor"); Draw(); }, primary: subView == "editor", icon: "code", height: 30);
        var viewSwitch = U.H(6, launchTab, editorTab);

        chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        DrawChips();
        var head = U.Row(10, U.T("Headless Client", 20, bold: true), viewSwitch,
            new ScrollViewer { Content = chips, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }.Star());

        Control body;
        if (subView == "editor") {
            body = MiscEditor.Render();
        } else if (subView == "session" && shown != 0 && MiscClient.Get(shown) is { } curSession) {
            body = SessionView(curSession);
        } else {
            // Default: Launch tab. Always shows the launch card so you can fire off
            // another account even while other sessions are running.
            body = LaunchView();
        }

        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 8, 12) };
        Grid.SetRow(head, 0); Grid.SetRow(body, 1); body.Margin = new Thickness(0, 12, 0, 0);
        g.Children.Add(head); g.Children.Add(body);
        host.Children.Add(g);
    }

    static void DrawChips() {
        if (chips == null) return;
        chips.Children.Clear();
        foreach (var s in MiscClient.All()) {
            var dot = new Avalonia.Controls.Shapes.Ellipse {
                Width = 8, Height = 8,
                Fill = new SolidColorBrush(Color.Parse(s.State switch { "running" => "#3ec46d", "ended" => "#888888", _ => "#e0a526" }))
            };
            var id = s.Id;
            var chip = U.Btn("", () => { shown = id; subView = "session"; Prefs.Set("miscSubView", "session"); Draw(); },
                primary: id == shown && subView == "session", height: 30, tip: StateLine(s));
            var label = s.Title;
            if (s.Running && s.HasBridge && s.StatsAt != default) {
                var ramMb = s.RamBytes / (1024.0 * 1024.0);
                label += $"  ·  {s.Fps:F0} fps · {ramMb:F0}MB · {s.CpuPercent:F0}%";
            }
            chip.Child = U.H(7, dot, U.T(label, 12));
            chips.Children.Add(chip);
        }
        chips.Children.Add(U.Btn("Launch another", () => { shown = 0; subView = "launch"; Prefs.Set("miscSubView", "launch"); Draw(); },
            primary: subView == "launch", icon: "plus", height: 30, tip: "Go back to the launch card"));
    }

    static string StateLine(MiscClient.Session s) => s.State switch {
        "starting" => "Starting...",
        "running" => "Running" + (s.Account == "" ? "" : " · @" + s.Account) + " · " + s.PlaceId,
        _ => s.EndReason,
    };

    /* ---------- launch card ---------- */
    static Control LaunchView() {
        var bin = MiscClient.ResolveBinary();
        var installed = bin != null;
        var build = MiscClient.InstalledBuild;

        // --- Accounts list ---
        var accList = new StackPanel { Spacing = 4 };
        var accounts = AccountStore.All();
        if (accounts.Count == 0) {
            accList.Children.Add(U.T("No accounts yet. Add one in the Accounts tab.", 12, .55, wrap: true).Margin(8, 6, 8, 6));
        } else {
            foreach (var a in accounts) {
                var id = a.UserId;
                var display = a.Display != "" ? a.Display : a.Name;
                var isSel = id == selectedAccountId;
                var dot = new Avalonia.Controls.Shapes.Ellipse {
                    Width = 8, Height = 8,
                    Fill = new SolidColorBrush(Color.Parse(a.Expired ? "#e07070" : a.Locked ? "#888888" : "#3ec46d"))
                };
                var check = Icons.Make("check", 14, "Acc"); check.Opacity = isSel ? 1 : 0;
                var row = new Border {
                    Padding = new Thickness(10, 8),
                    CornerRadius = new CornerRadius(6),
                    Background = Avalonia.Media.Brushes.Transparent,
                    Child = U.Row(8,
                        dot,
                        U.V(1, U.T(display, 13, bold: true), U.T("@" + a.Name + (a.Group != "" ? " · " + a.Group : ""), 11, .55)).Star(),
                        check)
                };
                if (isSel) row.Bg("MainHalf");
                row.PointerEntered += (_, _) => { if (!isSel) row.Bg("MainHalf"); };
                row.PointerExited += (_, _) => { if (!isSel) row.Background = Avalonia.Media.Brushes.Transparent; };
                row.PointerReleased += (_, _) => {
                    selectedAccountId = id;
                    Prefs.Set("miscAccountId", id.ToString());
                    Draw();
                };
                row.Cursor = new Cursor(StandardCursorType.Hand);
                accList.Children.Add(row);
            }
        }
        var accBox = U.Box(new ScrollViewer { Content = accList, MaxHeight = 220, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, "Bg", "Out", 10, 4);
        var goAccounts = U.Btn("Manage accounts", () => { W.S.View = "accounts"; W.RenderAll(); }, icon: "users", height: 30, tip: "Add or edit accounts in the Accounts tab");

        // --- Target ---
        var placeBox = new TextBox {
            Text = placeId, Watermark = "Place ID (e.g. 2753915549)",
            Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = Mono
        };
        placeBox.TextChanged += (_, _) => { placeId = placeBox.Text ?? ""; Prefs.Set("miscPlaceId", placeId); };
        var jobBox = new TextBox {
            Text = jobId, Watermark = "Job ID (optional, UUID of a specific server)",
            Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = Mono
        };
        jobBox.TextChanged += (_, _) => { jobId = jobBox.Text ?? ""; Prefs.Set("miscJobId", jobId); };

        // --- Low-CPU toggles ---
        var lwOn = Prefs.Data.Bool("miscLightweight", true);
        var afkOn = Prefs.Data.Bool("miscAfk", false);
        var lwTg = U.Btn(lwOn ? "Lightweight: on" : "Lightweight: off",
            () => { Prefs.Set("miscLightweight", !lwOn); Draw(); },
            primary: lwOn, icon: "leaf", height: 30, tip: "Skip asset properties — big CPU + RAM win");
        var afkTg = U.Btn(afkOn ? "AFK: on" : "AFK: off",
            () => { Prefs.Set("miscAfk", !afkOn); Draw(); },
            primary: afkOn, icon: "moon", height: 30, tip: "Only stream near character — lowest CPU");

        // --- Join this account's server ---
        var liveForJoin = MiscClient.All().Where(x => x.Running && x.HasBridge && !string.IsNullOrEmpty(x.LiveJobId)).ToList();
        var joinCombo = new ComboBox { MinWidth = 220, Height = 34, PlaceholderText = "None — random server" };
        joinCombo.Items.Add(new ComboBoxItem { Content = "None — random server", Tag = 0 });
        foreach (var lp in liveForJoin) joinCombo.Items.Add(new ComboBoxItem { Content = $"Join @{lp.Account}'s server", Tag = lp.Id });
        var joinIdx = 0;
        for (int i = 0; i < joinCombo.Items.Count; i++) {
            if (joinCombo.Items[i] is ComboBoxItem ci && (int)(ci.Tag ?? 0) == joinWithSessionId) { joinIdx = i; break; }
        }
        joinCombo.SelectedIndex = joinIdx;
        joinCombo.SelectionChanged += (_, _) => {
            if (joinCombo.SelectedItem is ComboBoxItem ci) joinWithSessionId = (int)(ci.Tag ?? 0);
        };

        // --- Launch ---
        void Launch() {
            var chosen = AccountStore.All().FirstOrDefault(x => x.UserId == selectedAccountId);
            try {
                var s = MiscClient.Start(chosen?.UserId ?? 0, chosen?.Name ?? "", placeId.Trim(), jobId.Trim(),
                    false, false, 3600, "__bridge__", joinWithSessionId);
                if (chosen != null) AccountStore.Used(chosen.UserId);
                shown = s.Id; Draw();
            } catch (Exception e) { W.Toast(e.Message); }
        }
        var launchBtn = U.Btn("Launch", Launch, primary: true, icon: "play", height: 36);
        launchBtn.IsEnabled = installed && !MiscClient.Busy;

        // --- Install / status ---
        Control installRow;
        if (MiscClient.Busy) {
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = installPct, Height = 6, MinHeight = 6 };
            var cancel = U.Btn("Cancel", () => { try { installCts?.Cancel(); } catch { } }, risky: true, icon: "x", height: 28);
            installRow = U.V(6, U.T(installMsg, 11, .7), bar, cancel);
        } else if (installed) {
            var buildText = build.Length > 0 ? $"Installed · build {MiscClient.Short(build)}" : "Installed";
            installRow = U.Row(8,
                U.T(buildText, 12, .7).Star(),
                U.Btn("Check for update", StartInstall, icon: "refresh-cw", height: 28),
                U.Btn("Uninstall", () => { try { MiscClient.Uninstall(); Draw(); } catch (Exception e) { W.Toast(e.Message); } }, risky: true, icon: "trash", height: 28));
        } else {
            installRow = U.Row(8,
                U.T("Not installed. Pulls from PollutedHub/customroveforrhyolite release '" + (MiscClient.Rid == "" ? "?" : MiscClient.Rid) + "'.", 11, .7, wrap: true).Star(),
                U.Btn("Install", StartInstall, primary: true, icon: "download", height: 30));
        }

        // Left column: Accounts (takes the empty vertical room).
        // Right column: Target, Join, Binary status, Launch.
        var leftCol = U.V(6,
            U.Row(8, U.T("Accounts", 13, bold: true).Star(), goAccounts),
            accBox);
        ((ScrollViewer)accBox.Child!).MaxHeight = 520;

        var rightCol = U.V(14,
            U.V(6, U.T("Target", 13, bold: true),
                U.Row(8, placeBox.Star(), jobBox.Star())),
            U.V(6, U.T("Performance", 13, bold: true), U.H(8, lwTg, afkTg)),
            U.V(6, U.T("Same-server join", 13, bold: true), joinCombo),
            U.V(6, U.T("Binary", 13, bold: true), installRow),
            U.Row(10,
                U.T("Launch starts a persistent bridge session — jump to the Editor tab to submit scripts.", 11, .45, wrap: true).Star(),
                launchBtn));

        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        Grid.SetColumn(leftCol, 0); Grid.SetColumn(rightCol, 2);
        cols.Children.Add(leftCol); cols.Children.Add(rightCol);

        var card = U.Box(cols, "Main", "Out", 12, 18);
        card.HorizontalAlignment = HorizontalAlignment.Stretch; card.VerticalAlignment = VerticalAlignment.Top;
        return U.Scroll(card);
    }

    static async void StartInstall() {
        if (MiscClient.Busy) return;
        installCts?.Cancel();
        installCts = new CancellationTokenSource();
        var tok = installCts.Token;
        try {
            await MiscClient.Install((pct, msg) => {
                installPct = pct; installMsg = msg;
                Dispatcher.UIThread.Post(Draw);
            }, tok);
            W.Toast("MiscClient installed");
        } catch (OperationCanceledException) {
            W.Toast("Install cancelled");
        } catch (Exception e) {
            W.Toast("Install failed: " + e.Message);
        } finally {
            Dispatcher.UIThread.Post(Draw);
        }
    }

    static void OpenFolder(string path) {
        try {
            Directory.CreateDirectory(path);
            var psi = new System.Diagnostics.ProcessStartInfo { UseShellExecute = true };
            if (OperatingSystem.IsWindows()) { psi.FileName = "explorer.exe"; psi.Arguments = $"\"{path}\""; }
            else if (OperatingSystem.IsMacOS()) { psi.FileName = "open"; psi.Arguments = $"\"{path}\""; }
            else { psi.FileName = "xdg-open"; psi.Arguments = $"\"{path}\""; }
            System.Diagnostics.Process.Start(psi);
        } catch (Exception e) { W.Toast("Couldn't open folder: " + e.Message); }
    }

    /* ---------- running session view ---------- */
    static Control SessionView(MiscClient.Session s) {
        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };

        Control actions = s.Running
            ? U.H(6, U.Btn("Stop", () => MiscClient.Stop(s), risky: true, icon: "square", height: 30))
            : U.H(6, U.Btn("Close", () => { MiscClient.Remove(s.Id); shown = 0; Draw(); }, icon: "x", height: 30));
        stateText = U.T(StateLine(s), 11, .55);
        var bar = U.Box(U.Row(10, U.V(2, U.T(s.Title, 14, bold: true), stateText).Star(), actions), "Main", "Out", 12, 12);
        Grid.SetRow(bar, 0); g.Children.Add(bar);
        bar.Margin = new Thickness(0, 0, 0, 10);

        logLines = new StackPanel { Spacing = 1, Margin = new Thickness(12, 10) };
        seen = 0;
        var (initial, newSeen) = MiscClient.LinesSince(s, seen, 600);
        seen = newSeen;
        foreach (var l in initial) AddLine(l, scroll: false);
        logScroll = new ScrollViewer { Content = logLines, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var logBox = U.Box(logScroll, "Bg", "Out", 12);
        Grid.SetRow(logBox, 1); g.Children.Add(logBox);
        Dispatcher.UIThread.Post(() => logScroll?.ScrollToEnd(), DispatcherPriority.Background);
        return g;
    }

    static void Catch(MiscClient.Session s) {
        var (lines, newSeen) = MiscClient.LinesSince(s, seen, 600);
        seen = newSeen;
        foreach (var l in lines) AddLine(l);
    }

    static void AddLine(string l, bool scroll = true) {
        if (logLines == null) return;
        bool atEnd = logScroll == null || logScroll.Offset.Y >= logScroll.Extent.Height - logScroll.Viewport.Height - 24;
        var t = new SelectableTextBlock {
            Text = l, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Opacity = l.StartsWith("! ") ? 1 : .92,
            Foreground = l.StartsWith("! ") ? new SolidColorBrush(Color.Parse("#e07070")) : l.StartsWith("» ") ? new SolidColorBrush(Color.Parse("#8a9ab0")) : null,
        };
        if (l.StartsWith("» ")) t.FontWeight = FontWeight.Bold;
        logLines.Children.Add(t);
        while (logLines.Children.Count > 600) logLines.Children.RemoveAt(0);
        if (scroll && atEnd) Dispatcher.UIThread.Post(() => logScroll?.ScrollToEnd(), DispatcherPriority.Background);
    }
}
