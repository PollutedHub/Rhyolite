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

/// The Misc tab: launches the custom rove fork (MiscClient) against a saved Rhyolite
/// account, targeting an optional Place ID / Job ID, with editor and remote-spy toggles.
/// Each launched client is a chip at the top; "New" goes back to the launch card.
public static class MiscClientPage {
    static MainWindow W => MainWindow.I!;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");
    static Panel? host;
    static bool hooked;
    /// the session shown (0 = launch card)
    static int shown;
    static StackPanel? logLines; static ScrollViewer? logScroll;
    static StackPanel? chips; static TextBlock? stateText;
    static long seen;

    static long selectedAccountId = long.TryParse(Prefs.Get("miscAccountId"), out var v) ? v : 0;
    static string placeId = Prefs.Get("miscPlaceId");
    static string jobId = Prefs.Get("miscJobId");
    static bool withEditor = Prefs.Data.Bool("miscEditor", true);
    static bool withSpy = Prefs.Data.Bool("miscSpy", true);

    public static string Activity() => MiscClient.Running().Count > 0 ? "Running MiscClient" : "Using MiscClient";
    /// always visible — the Misc tab is the primary MiscClient surface
    public static bool Visible => true;
    public static void NewSession() => shown = 0;

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            MiscClient.LineAdded += (s, _) => Dispatcher.UIThread.Post(() => { if (Here && s.Id == shown) Catch(s); });
            MiscClient.SessionChanged += s => Dispatcher.UIThread.Post(() => {
                W.RenderSide();
                if (!Here) { if (s.State == "ended") W.Toast($"MiscClient {s.Title}: {s.EndReason}"); return; }
                DrawChips();
                if (s.Id != shown) return;
                if (s.State == "ended") { Draw(); return; }
                if (stateText != null) stateText.Text = StateLine(s);
            });
            MiscClient.Changed += () => Dispatcher.UIThread.Post(() => { if (Here) DrawChips(); });
            AccountStore.Saved += () => Dispatcher.UIThread.Post(() => { if (Here && shown == 0) Draw(); });
        }
        if (shown != 0 && MiscClient.Get(shown) == null) shown = 0;
        Draw();
        return host;
    }
    static bool Here => host?.GetVisualRoot() != null && W.S.View == "misc";

    static void Draw() {
        if (host == null) return;
        host.Children.Clear(); logLines = null; logScroll = null; stateText = null;
        chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        DrawChips();
        var head = U.Row(10, U.T("MiscClient", 20, bold: true),
            new ScrollViewer { Content = chips, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }.Star());
        var s = shown == 0 ? null : MiscClient.Get(shown);
        var body = s == null ? LaunchView() : SessionView(s);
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
            var chip = U.Btn("", () => { shown = id; Draw(); }, primary: id == shown, height: 30, tip: StateLine(s));
            chip.Child = U.H(7, dot, U.T(s.Title, 12));
            chips.Children.Add(chip);
        }
        chips.Children.Add(U.Btn("New", () => { shown = 0; Draw(); }, primary: shown == 0, icon: "plus", height: 30, tip: "Launch another MiscClient"));
    }

    static string StateLine(MiscClient.Session s) => s.State switch {
        "starting" => "Starting...",
        "running" => "Running" + (s.Account == "" ? "" : " · @" + s.Account),
        _ => s.EndReason,
    };

    /* ---------- launch card ---------- */
    static Control LaunchView() {
        var bin = MiscClient.ResolveBinary();
        var installed = bin != null;

        // --- Accounts list, pulled from Rhyolite's AccountStore ---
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
                    Background = isSel ? Avalonia.Media.Brushes.Transparent : Avalonia.Media.Brushes.Transparent,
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

        // --- Place ID / Job ID ---
        var placeBox = new TextBox {
            Text = placeId, Watermark = "Place ID (e.g. 2753915549)",
            Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = Mono
        };
        placeBox.TextChanged += (_, _) => { placeId = placeBox.Text ?? ""; Prefs.Set("miscPlaceId", placeId); };
        var jobBox = new TextBox {
            Text = jobId, Watermark = "Job ID (optional, to join a specific server)",
            Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = Mono
        };
        jobBox.TextChanged += (_, _) => { jobId = jobBox.Text ?? ""; Prefs.Set("miscJobId", jobId); };

        // --- Options ---
        var editorTg = U.Btn(withEditor ? "Editor: on" : "Editor: off",
            () => { withEditor = !withEditor; Prefs.Set("miscEditor", withEditor); Draw(); },
            primary: withEditor, icon: "pencil", height: 30,
            tip: "Launch with the script editor attached");
        var spyTg = U.Btn(withSpy ? "Remote Spy: on" : "Remote Spy: off",
            () => { withSpy = !withSpy; Prefs.Set("miscSpy", withSpy); Draw(); },
            primary: withSpy, icon: "radar", height: 30,
            tip: "Launch with Remote Spy attached");

        // --- Launch ---
        void Launch() {
            var chosen = AccountStore.All().FirstOrDefault(x => x.UserId == selectedAccountId);
            var accName = chosen?.Name ?? "";
            try {
                var s = MiscClient.Start(accName, withEditor, withSpy, placeId.Trim(), jobId.Trim());
                if (chosen != null) AccountStore.Used(chosen.UserId);
                shown = s.Id; Draw();
            } catch (Exception e) { W.Toast(e.Message); }
        }
        var launchBtn = U.Btn("Launch", Launch, primary: true, icon: "play", height: 36);
        launchBtn.IsEnabled = installed;

        var status = installed
            ? U.T($"Binary: {bin}", 11, .55, wrap: true)
            : U.T("MiscClient binary not found. Set a path below or install a rove build into the app folder.", 11, .7, wrap: true);

        // --- Binary override ---
        var pathBox = new TextBox {
            Text = MiscClient.BinaryOverride,
            Watermark = "Path to rove binary (leave blank to use the installed build)",
            Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center
        };
        pathBox.TextChanged += (_, _) => { MiscClient.BinaryOverride = pathBox.Text ?? ""; };
        var pathApply = U.Btn("Apply", () => Draw(), icon: "check", height: 30);
        var pathOpen = U.Btn("Open folder", () => OpenFolder(MiscClient.Dir), icon: "folder-open", height: 30);

        var card = U.Box(U.V(14,
            U.V(6, U.Row(8, U.T("Accounts", 13, bold: true).Star(), goAccounts), accBox),
            U.V(6, U.T("Target", 13, bold: true),
                U.Row(8, placeBox.Star(), jobBox.Star())),
            U.V(6, U.T("Options", 13, bold: true),
                U.H(8, editorTg, spyTg)),
            U.V(6, U.T("Binary", 13, bold: true),
                U.Row(8, pathBox.Star(), pathApply, pathOpen),
                status),
            U.Row(10, U.T("MiscClient is the custom rove fork. Source: PollutedHub/customroveforrhyolite.", 11, .45, wrap: true).Star(),
                launchBtn)), "Main", "Out", 12, 18);
        card.MaxWidth = 760; card.HorizontalAlignment = HorizontalAlignment.Left; card.VerticalAlignment = VerticalAlignment.Top;
        return U.Scroll(card);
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
            Foreground = l.StartsWith("! ") ? new SolidColorBrush(Color.Parse("#e07070")) : null,
        };
        logLines.Children.Add(t);
        while (logLines.Children.Count > 600) logLines.Children.RemoveAt(0);
        if (scroll && atEnd) Dispatcher.UIThread.Post(() => logScroll?.ScrollToEnd(), DispatcherPriority.Background);
    }
}
