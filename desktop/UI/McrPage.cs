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

/// The MCR tab (opened from Add-ons): sign in and join a Minecraft server with MCR Client, then chat and run
/// commands. Each connection is a chip at the top; "New" goes back to the sign-in card.
public static class McrPage {
    static MainWindow W => MainWindow.I!;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");
    static Panel? host;
    static bool hooked;
    /// the connection shown (0 = the sign-in card)
    static int shown;
    static StackPanel? logLines; static ScrollViewer? logScroll; static TextBox? input;
    static Border? signInBox; static StackPanel? chips; static TextBlock? stateText;
    /// how many of the shown connection's lines are in the log already
    static long seen;
    static string kind = Prefs.Get("mcrKind", "microsoft");
    static string name = Prefs.Get("mcrName"), server = Prefs.Get("mcrServer");
    static readonly List<string> sent = new(); static int sentAt;
    /// where typed /commands go: "server" (straight to the server) or "mcr" (MCR's own commands)
    static string sendTo = Prefs.Get("mcrSendTo", "server");
    static bool showControls = Prefs.Data.Bool("mcrControls", true);
    static Border? controlsHost; static string drawnMacro = "";

    public static string Activity() => Mcr.Running().Count > 0 ? "Playing Minecraft with MCR" : "Using MCR Client";
    /// the side panel shows the MCR tab while it's open or something is connected
    public static bool Visible => Mcr.Installed && (W.S.View == "mcr" || Mcr.All().Count > 0);
    public static void NewConnection() => shown = 0;

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            Mcr.LineAdded += (s, _) => Dispatcher.UIThread.Post(() => { if (Here && s.Id == shown) Catch(s); });
            Mcr.SessionChanged += s => Dispatcher.UIThread.Post(() => {
                W.RenderSide();
                if (!Here) { if (s.State == "ended" && !s.Stopping) W.Toast($"MCR {s.Name}: {s.EndReason}"); return; }
                DrawChips();
                if (s.Id != shown) return;
                if (s.State == "ended") { Draw(); return; } // (Disconnect becomes Reconnect, typing turns off)
                if (stateText != null) stateText.Text = StateLine(s);
                DrawSignIn(); if (s.Macro != drawnMacro) DrawControls(); // (a custom button started or stopped)
            });
            Mcr.Changed += () => Dispatcher.UIThread.Post(() => { if (Here) { DrawChips(); } });
        }
        if (shown != 0 && Mcr.Get(shown) == null) shown = 0;
        Draw();
        return host;
    }
    static bool Here => host?.GetVisualRoot() != null && W.S.View == "mcr";

    static void Draw() {
        if (host == null) return;
        host.Children.Clear(); logLines = null; logScroll = null; input = null; signInBox = null; stateText = null; controlsHost = null;
        if (!Mcr.Installed) {
            var p = U.V(10, Icons.Make("pickaxe", 40), U.T("MCR Client", 18, bold: true), U.T("Install it in Add-ons first.", 13, .6),
                U.Btn("Go to Add-ons", () => { W.S.View = "addons"; W.RenderAll(); }, primary: true, height: 32));
            p.HorizontalAlignment = HorizontalAlignment.Center; p.VerticalAlignment = VerticalAlignment.Center;
            foreach (var c in p.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
            host.Children.Add(p); return;
        }
        chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        DrawChips();
        var head = U.Row(10, U.T("MCR Client", 20, bold: true), new ScrollViewer { Content = chips, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }.Star());
        var s = shown == 0 ? null : Mcr.Get(shown);
        var body = s == null ? LoginView() : SessionView(s);
        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 8, 12) };
        Grid.SetRow(head, 0); Grid.SetRow(body, 1); body.Margin = new Thickness(0, 12, 0, 0);
        g.Children.Add(head); g.Children.Add(body);
        host.Children.Add(g);
        if (s != null) Dispatcher.UIThread.Post(() => input?.Focus(), DispatcherPriority.Background);
    }

    /* ---------- the connection chips ---------- */
    static void DrawChips() {
        if (chips == null) return;
        chips.Children.Clear();
        foreach (var s in Mcr.All()) {
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.Parse(s.State switch { "joined" => "#3ec46d", "ended" => "#888888", _ => "#e0a526" })) };
            var id = s.Id;
            var chip = U.Btn("", () => { shown = id; Draw(); }, primary: id == shown, height: 30, tip: StateText(s));
            chip.Child = U.H(7, dot, U.T(s.Title, 12));
            chips.Children.Add(chip);
        }
        chips.Children.Add(U.Btn("New", () => { shown = 0; Draw(); }, primary: shown == 0, icon: "plus", height: 30, tip: "Join another server or with another account"));
    }
    static string StateLine(Mcr.Session s) => StateText(s) + (s.Kind == "microsoft" ? " · Microsoft" : " · offline");
    /// adds the lines that came in since the log was drawn
    static void Catch(Mcr.Session s) { foreach (var l in Mcr.LinesSince(s, ref seen, 600)) AddLine(l); }
    static string StateText(Mcr.Session s) => s.State switch {
        "starting" => "Connecting...",
        "signin" => "Waiting for you to sign in with Microsoft",
        "joined" => "Connected",
        _ => s.EndReason,
    };

    /* ---------- sign in ---------- */
    static Control LoginView() {
        var nameBox = Box(name, kind == "microsoft" ? "Your Minecraft name or Microsoft email" : "Player name (1 to 16 letters, numbers or _)");
        var serverBox = Box(server, "Server address, like play.example.net or play.example.net:25565");
        nameBox.TextChanged += (_, _) => { name = nameBox.Text ?? ""; Prefs.Set("mcrName", name); };
        serverBox.TextChanged += (_, _) => { server = serverBox.Text ?? ""; Prefs.Set("mcrServer", server); };
        var kinds = U.H(6,
            U.Btn("Microsoft", () => { kind = "microsoft"; Prefs.Set("mcrKind", kind); Draw(); }, primary: kind == "microsoft", icon: "log-in", height: 30),
            U.Btn("Offline", () => { kind = "offline"; Prefs.Set("mcrKind", kind); Draw(); }, primary: kind == "offline", icon: "user", height: 30));
        var hint = kind == "microsoft"
            ? "For normal Minecraft Java accounts. MCR shows a code here; enter it on Microsoft's page once. After that, the sign-in is remembered."
            : "Only for servers that allow offline players (cracked or your own test server). No password.";
        void Go() {
            try { var s = Mcr.Start(kind, name, server); shown = s.Id; Remember(server); Draw(); }
            catch (Exception e) { W.Toast(e.Message); }
        }
        nameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) serverBox.Focus(); };
        serverBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        var recent = Recent();
        WrapPanel? recentRow = null;
        if (recent.Count > 0) {
            recentRow = new WrapPanel();
            foreach (var r in recent) {
                var v = r;
                var b = U.Btn(v, () => { server = v; serverBox.Text = v; Prefs.Set("mcrServer", v); }, height: 26);
                b.Margin = new Thickness(0, 0, 6, 6); recentRow.Children.Add(b);
            }
        }
        var card = U.Box(U.V(12,
            U.V(6, U.T("Account", 13, bold: true), kinds, U.T(hint, 11, .55, wrap: true)),
            U.V(6, U.T(kind == "microsoft" ? "Minecraft name or email" : "Player name", 13, bold: true), nameBox),
            U.V(6, U.T("Server", 13, bold: true), serverBox, recentRow),
            U.Row(10, U.T("Your sign-ins and servers are kept in MCR's own folder (Add-ons).", 11, .45, wrap: true).Star(),
                U.Btn("Connect", Go, primary: true, icon: "play", height: 34))), "Main", "Out", 12, 18);
        card.MaxWidth = 620; card.HorizontalAlignment = HorizontalAlignment.Left; card.VerticalAlignment = VerticalAlignment.Top;
        return U.Scroll(card);
    }
    static TextBox Box(string text, string hint) =>
        new() { Text = text, Watermark = hint, Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
    static List<string> Recent() => Prefs.Get("mcrRecent").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    static void Remember(string srv) {
        srv = srv.Trim(); if (srv == "") return;
        var l = Recent(); l.RemoveAll(x => x.Equals(srv, StringComparison.OrdinalIgnoreCase)); l.Insert(0, srv);
        Prefs.Set("mcrRecent", string.Join('\n', l.Take(6)));
    }

    /* ---------- a connection ---------- */
    static Control SessionView(Mcr.Session s) {
        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        // the top bar: who and where, and what it's doing
        var controlsBtn = U.Btn("Controls", () => { showControls = !showControls; Prefs.Set("mcrControls", showControls); Draw(); }, primary: showControls, icon: "gamepad-2", height: 30, tip: "Walk, look, actions and your own buttons");
        Control stop = s.Running
            ? U.H(6, controlsBtn, U.Btn("Disconnect", () => s.Stop(), risky: true, icon: "unplug", height: 30))
            : U.H(6, controlsBtn, U.Btn("Reconnect", () => Reconnect(s), primary: true, icon: "refresh-cw", height: 30), U.Btn("", () => { Mcr.Remove(s.Id); shown = 0; Draw(); }, icon: "x", height: 30, tip: "Close this tab"));
        stateText = U.T(StateLine(s), 11, .55);
        var bar = U.Box(U.Row(10, U.V(2, U.T(s.Title, 14, bold: true), stateText).Star(), stop), "Main", "Out", 12, 12);
        Grid.SetRow(bar, 0); g.Children.Add(bar);
        bar.Margin = new Thickness(0, 0, 0, 10);
        signInBox = new Border(); Grid.SetRow(signInBox, 1); g.Children.Add(signInBox);
        DrawSignIn();
        // the log
        logLines = new StackPanel { Spacing = 1, Margin = new Thickness(12, 10) };
        seen = 0;
        foreach (var l in Mcr.LinesSince(s, ref seen, 600)) AddLine(l, scroll: false);
        logScroll = new ScrollViewer { Content = logLines, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var logBox = U.Box(logScroll, "Bg", "Out", 12);
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions(showControls ? "*,330" : "*") };
        middle.Children.Add(logBox);
        if (showControls) {
            controlsHost = new Border { Margin = new Thickness(10, 0, 0, 0) };
            Grid.SetColumn(controlsHost, 1); middle.Children.Add(controlsHost);
            DrawControls();
        }
        Grid.SetRow(middle, 2); g.Children.Add(middle);
        Dispatcher.UIThread.Post(() => logScroll?.ScrollToEnd(), DispatcherPriority.Background);
        // typing: chat, or /commands
        input = new TextBox { Watermark = !s.Running ? "Not connected" : sendTo == "server" ? "Chat, or a server command like /spawn   (↑ for the last one)" : "Chat, or an MCR command like /move get   (↑ for the last one)", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = s.Running, FontFamily = Mono };
        void Send() {
            var t = (input!.Text ?? "").Trim(); if (t == "") return;
            // Server: a /command goes to the server even when MCR has one with that name (MCR sends "//x" on as "/x")
            var line = sendTo == "server" && t.StartsWith('/') && !t.StartsWith("//") ? "/" + t : t;
            if (!s.Send(line)) { W.Toast("Not connected"); return; }
            sent.Add(t); if (sent.Count > 50) sent.RemoveAt(0); sentAt = sent.Count;
            input.Text = "";
        }
        input.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Send(); e.Handled = true; }
            else if (e.Key == Key.Up && sent.Count > 0) { sentAt = Math.Max(0, sentAt - 1); input.Text = sent[sentAt]; input.CaretIndex = input.Text.Length; e.Handled = true; }
            else if (e.Key == Key.Down && sent.Count > 0) { sentAt = Math.Min(sent.Count, sentAt + 1); input.Text = sentAt < sent.Count ? sent[sentAt] : ""; input.CaretIndex = input.Text?.Length ?? 0; e.Handled = true; }
        };
        Control Quick(string cmd, string tip) => U.Btn(cmd, () => { if (!s.Send(cmd)) W.Toast("Not connected"); }, height: 34, tip: tip);
        var target = U.Btn(sendTo == "server" ? "To server" : "To MCR", () => {
                sendTo = sendTo == "server" ? "mcr" : "server"; Prefs.Set("mcrSendTo", sendTo); var keep = input.Text; Draw(); if (input != null) input.Text = keep;
            }, icon: sendTo == "server" ? "server" : "pickaxe", height: 34,
            tip: sendTo == "server" ? "Your /commands go to the server (click: to MCR's own commands)" : "Your /commands go to MCR (click: to the server)");
        var bottom = U.Row(6, target, input.Star(), U.Btn("Send", Send, primary: true, icon: "send", height: 34),
            Quick("/list", "Who's online"), Quick("/health", "Your health and hunger"), Quick("/help", "Every MCR command"));
        bottom.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetRow(bottom, 3); g.Children.Add(bottom);
        return g;
    }
    static void DrawControls() {
        if (controlsHost == null) return;
        var s = Mcr.Get(shown); if (s == null) { controlsHost.Child = null; return; }
        drawnMacro = s.Macro;
        var keep = (controlsHost.Child as ScrollViewer)?.Offset;
        controlsHost.Child = McrControls.Render(s, DrawControls);
        if (keep is { } k && controlsHost.Child is ScrollViewer sv) Dispatcher.UIThread.Post(() => sv.Offset = k, DispatcherPriority.Background);
    }
    static void Reconnect(Mcr.Session old) {
        try { Mcr.Remove(old.Id); var s = Mcr.Start(old.Kind, old.Name, old.Server); shown = s.Id; Draw(); }
        catch (Exception e) { W.Toast(e.Message); }
    }
    /// the Microsoft sign-in card, while MCR is waiting for it
    static void DrawSignIn() {
        if (signInBox == null) return;
        var s = Mcr.Get(shown);
        if (s == null || !s.Running || (s.SignInCode == "" && s.SignInUrl == "")) { signInBox.Child = null; return; }
        var url = s.SignInUrl; var code = s.SignInCode;
        var codeText = new SelectableTextBlock { Text = code == "" ? "(see the log)" : code, FontFamily = Mono, FontSize = 26, FontWeight = FontWeight.Bold, LetterSpacing = 3 };
        var btns = U.H(6,
            code != "" ? U.Btn("Copy code", () => { _ = W.Clipboard?.SetTextAsync(code); W.Toast("Code copied"); }, icon: "copy", height: 32) : null,
            url != "" ? U.Btn("Open Microsoft page", () => OpenUrl(url), primary: true, icon: "external-link", height: 32) : null);
        signInBox.Child = U.Box(U.V(8,
            U.T("Sign in with Microsoft", 14, bold: true),
            U.T("Open the page, type this code and sign in with the account that owns Minecraft. MCR carries on by itself once you're done.", 12, .6, wrap: true),
            U.Row(14, codeText.Star(), btns)), "Main", "Acc", 12, 14).Margin(0, 0, 0, 10);
    }
    static void OpenUrl(string url) {
        try {
            if (OperatingSystem.IsWindows()) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            else System.Diagnostics.Process.Start(OperatingSystem.IsMacOS() ? "open" : "xdg-open", url);
        } catch { W.Toast("Couldn't open the browser: " + url); }
    }

    static void AddLine(string l, bool scroll = true) {
        if (logLines == null) return;
        bool atEnd = logScroll == null || logScroll.Offset.Y >= logScroll.Extent.Height - logScroll.Viewport.Height - 24;
        var t = new SelectableTextBlock { Text = l, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = l.StartsWith("» ") ? .6 : .92 };
        if (l.StartsWith("» ") || l.Contains("successfully joined", StringComparison.OrdinalIgnoreCase)) t.FontWeight = FontWeight.Bold;
        logLines.Children.Add(t);
        while (logLines.Children.Count > 600) logLines.Children.RemoveAt(0);
        if (scroll && atEnd) Dispatcher.UIThread.Post(() => logScroll?.ScrollToEnd(), DispatcherPriority.Background);
    }
}
