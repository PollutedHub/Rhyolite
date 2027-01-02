using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The WebClient tab: install / update the WebClient (rhyoblox), start accounts in it, see the running ones and why
/// the last ones closed, and its options (window, FPS, headless, the CPU / RAM helpers).
public static class WebClientPage {
    static MainWindow W => MainWindow.I!;
    static Panel? host;
    static StackPanel? live;        // running + recently closed: redrawn on its own, so typing in the boxes isn't interrupted
    static StackPanel? installBox;  // the install card: redrawn while installing
    static bool hooked;
    static string latest = ""; static DateTime latestAt;
    static double progress = -1; static string progressText = "";
    static CancellationTokenSource? cancel;
    static readonly HashSet<long> picked = new();
    static string place = Prefs.Get("webclientPlace"), server = "";
    static bool launching;

    public static string Activity() => WebClient.Busy ? "Installing the WebClient" : "Using the WebClient";

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            WebClient.Changed += () => Dispatcher.UIThread.Post(() => { if (host?.GetVisualRoot() != null) { DrawLive(); DrawInstall(); DrawScriptTargets(); } });
            InputScript.Changed += () => Dispatcher.UIThread.Post(ShowScriptStatus);
            InputScript.Ended += r => Dispatcher.UIThread.Post(() => { if (W.S.View != "inputscript") W.Toast($"{r.Name}: " + (r.Error != "" ? r.Error : r.Note)); });
        }
        Draw();
        CheckLatest(false);
        return host;
    }

    static Control Head(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8; x.Margin = new Thickness(2, 14, 0, 4); return x; }
    static Border Card(params Control[] rows) {
        var col = new StackPanel { Spacing = 0 };
        for (int i = 0; i < rows.Length; i++) { if (i > 0) col.Children.Add(U.Line().Margin(0, 8, 0, 8)); col.Children.Add(rows[i]); }
        return U.Box(col, "Main", "Out", 12, 14);
    }
    static Control Row(string title, string sub, Control? input) {
        var t = sub != "" ? U.V(1, U.T(title, 13), U.T(sub, 11, .5, wrap: true)) : (Control)U.T(title, 13);
        return input == null ? t : U.Row(12, t.Star(), input);
    }
    static Control Switch(string title, string sub, bool on, Action<bool> set) {
        var sw = new SwitchView { On = on };
        var r = new Border { Child = Row(title, sub, sw), Background = Brushes.Transparent };
        return r.Click(() => { sw.On = !sw.On; set(sw.On); });
    }
    static TextBox Box(string text, string hint, double width = double.NaN) =>
        new() { Text = text, Watermark = hint, Width = width, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
    /// a row of choices, the current one lit
    static Control Choice<T>(IEnumerable<(string label, T value)> opts, T current, Action<T> set) {
        var p = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var list = opts.ToList();
        void Fill() {
            p.Children.Clear();
            foreach (var (label, value) in list) {
                var v = value;
                var b = U.Btn(label, () => { current = v; Fill(); set(v); }, primary: EqualityComparer<T>.Default.Equals(v, current), height: 28);
                b.Margin = new Thickness(4, 2, 0, 2);
                p.Children.Add(b);
            }
        }
        Fill();
        return p;
    }
    /// a number box that saves when you leave it (or press Enter)
    static TextBox Num(int value, int min, int max, Action<int> set, double width = 70, string hint = "") {
        var t = Box(value > 0 ? value.ToString() : "", hint, width);
        void Commit() {
            var s = (t.Text ?? "").Trim();
            int v = s == "" ? 0 : int.TryParse(s, out var n) ? Math.Clamp(n, min, max) : -1;
            if (v < 0) { t.Text = value > 0 ? value.ToString() : ""; return; }
            if (v != value) { value = v; set(v); }
            t.Text = v > 0 ? v.ToString() : "";
        }
        t.LostFocus += (_, _) => Commit();
        t.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Commit(); };
        return t;
    }
    // (the switch or button pressed shows its new state itself: drawing the whole page again made it flash)
    static void Save(string key, System.Text.Json.Nodes.JsonNode? v) => WebClient.Set(o => o[key] = v);

    static void Draw() {
        if (host == null) return;
        var keep = host.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        host.Children.Clear();
        var page = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 20) };
        page.Children.Add(U.Row(10, U.Logo(34), U.V(2, U.T("WebClient", 20, bold: true),
            U.T("Roblox's own web player, running natively. Light, starts fast, several accounts at once, and it can run with no window at all.", 12, .55, wrap: true)).Star()));
        if (!WebClient.Supported) {
            page.Children.Add(U.Box(U.V(6, U.T("Windows only", 14, bold: true), U.T("The WebClient is built for Windows.", 12, .55, wrap: true)), "Main", "Out", 12, 18));
            host.Children.Add(U.Scroll(page)); return;
        }
        installBox = new StackPanel();
        page.Children.Add(installBox);
        DrawInstall();
        if (WebClient.Installed) {
            page.Children.Add(Head("Launch"));
            page.Children.Add(LaunchCard());
            live = new StackPanel { Spacing = 8 };
            page.Children.Add(live);
            DrawLive();
            page.Children.Add(Head("Input scripts"));
            page.Children.Add(ScriptCard());
            page.Children.Add(Head("Window and FPS"));
            page.Children.Add(WindowCard());
            page.Children.Add(Head("CPU and RAM helpers"));
            page.Children.Add(HelpersCard());
            page.Children.Add(Head("Other"));
            page.Children.Add(OtherCard());
        } else live = null;
        var sv = U.Scroll(page);
        host.Children.Add(sv);
        if (keep is { } k) Dispatcher.UIThread.Post(() => sv.Offset = k, DispatcherPriority.Background);
    }

    /* ---------- install ---------- */
    static void CheckLatest(bool force) {
        if (!WebClient.Supported || (!force && (DateTime.UtcNow - latestAt).TotalMinutes < 10)) return;
        latestAt = DateTime.UtcNow;
        Task.Run(async () => {
            try { var b = await WebClient.LatestBuild(); Dispatcher.UIThread.Post(() => { latest = b; DrawInstall(); }); }
            catch { Dispatcher.UIThread.Post(() => { if (force) W.Toast("Couldn't check for a WebClient update"); }); }
        });
    }
    static void DrawInstall() {
        if (installBox == null) return;
        installBox.Children.Clear();
        bool inst = WebClient.Installed; var have = WebClient.InstalledBuild;
        bool update = inst && latest != "" && have != "" && latest != have;
        Control body;
        if (WebClient.Busy || progress >= 0) {
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = Math.Max(0, progress), Height = 6, IsIndeterminate = progress < 0 };
            body = U.V(8, U.Row(10, U.T(progressText == "" ? "Installing..." : progressText, 13).Star(), U.Btn("Cancel", () => cancel?.Cancel(), height: 28)), bar);
        } else if (!inst) {
            body = U.Row(12, U.V(2, U.T("Not installed", 14, bold: true), U.T("About 160 MB download, from the rhyoblox release on GitHub. Nothing else on the PC changes.", 11, .55, wrap: true)).Star(),
                U.Btn("Install", Install, primary: true, icon: "download", height: 32));
        } else {
            var status = update ? $"Update available: {WebClient.Short(have)} → {WebClient.Short(latest)}" : have != "" ? $"Installed · build {WebClient.Short(have)}" + (latest == have ? " (latest)" : "") : "Installed";
            var btns = U.H(6,
                update ? U.Btn("Update", Install, primary: true, icon: "download", height: 30) : U.Btn("Check", () => CheckLatest(true), icon: "refresh-cw", height: 30, tip: "Check for a newer build"),
                U.Btn("", () => Open(WebClient.Dir), icon: "folder-open", height: 30, tip: "Open its folder"),
                U.Btn("", Uninstall, risky: true, icon: "trash-2", height: 30, tip: "Uninstall"));
            body = U.Row(12, U.V(2, U.T(status, 14, bold: true), U.T(WebClient.Running().Count is var n && n > 0 ? $"{n} running" : "Ready", 11, .55)).Star(), btns);
        }
        installBox.Children.Add(U.Box(body, "Main", update ? "Acc" : "Out", 12, 14));
    }
    static void Install() {
        if (WebClient.Busy) return;
        if (WebClient.Running().Count > 0) { W.Toast("Close the WebClient instances first"); return; }
        cancel = new CancellationTokenSource(); var ct = cancel.Token;
        progress = 0; progressText = "Starting..."; DrawInstall();
        Task.Run(async () => {
            try {
                await WebClient.Install((p, t) => Dispatcher.UIThread.Post(() => { progress = p; progressText = t; DrawInstall(); }), ct);
                Dispatcher.UIThread.Post(() => { progress = -1; latest = WebClient.InstalledBuild; W.Toast("WebClient installed"); Draw(); });
            } catch (Exception e) {
                Dispatcher.UIThread.Post(() => { progress = -1; W.Toast(e is OperationCanceledException ? "Install cancelled" : "WebClient install failed: " + e.Message); Draw(); });
            }
        });
    }
    static void Uninstall() {
        try { WebClient.Uninstall(); W.Toast("WebClient removed (your settings stay)"); } catch (Exception e) { W.Toast(e.Message); }
        Draw();
    }
    static void Open(string path) {
        try { Directory.CreateDirectory(path); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); } catch { }
    }
    static void OpenLog(string path) {
        try { if (File.Exists(path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); else W.Toast("That log is gone"); } catch { }
    }

    /* ---------- launch ---------- */
    static string AccName(SavedAccount a) => a.Display != "" ? a.Display : a.Name != "" ? a.Name : a.UserId.ToString();
    static Control LaunchCard() {
        var accs = AccountStore.All();
        Control who;
        if (accs.Count == 0) who = U.T("No saved accounts yet: add them in Accounts.", 12, .55);
        else {
            var wrap = new WrapPanel();
            var running = WebClient.Running().Select(r => r.UserId).ToHashSet();
            foreach (var a in accs) {
                var id = a.UserId; bool on = picked.Contains(id);
                var label = AccName(a) + (a.Expired ? " (sign in again)" : running.Contains(id) ? " · running" : "");
                var b = U.Btn(label, () => { if (!picked.Remove(id)) picked.Add(id); Draw(); }, primary: on, height: 28);
                b.Margin = new Thickness(0, 0, 6, 6); b.Opacity = a.Expired ? .5 : 1;
                wrap.Children.Add(b);
            }
            var all = U.Btn(picked.Count == accs.Count ? "None" : "All", () => { if (picked.Count == accs.Count) picked.Clear(); else foreach (var a in accs) picked.Add(a.UserId); Draw(); }, height: 28);
            all.Margin = new Thickness(0, 0, 6, 6); wrap.Children.Add(all);
            who = wrap;
        }
        var game = Box(place, "Place ID or game link", 300);
        game.TextChanged += (_, _) => { place = game.Text ?? ""; Prefs.Set("webclientPlace", place); };
        var srv = Box(server, "Server ID or link (optional)", 300);
        srv.TextChanged += (_, _) => server = srv.Text ?? "";
        int n = picked.Count(id => accs.Any(a => a.UserId == id));
        var go = U.Btn(launching ? "Starting..." : n > 1 ? $"Launch {n}" : "Launch", () => Launch(WebClient.Marker), primary: true, icon: "play", height: 32);
        go.IsEnabled = !launching;
        Border? chrome = null;
        if (ChromePlay.Available) {
            chrome = U.Btn("Open in Chrome", () => Launch(ChromePlay.Marker), icon: "globe", height: 32,
                tip: "Roblox's own Web Play in Google Chrome: each account in its own Chrome profile, signed in, on the game's page. Press Play in browser there (only accounts in Roblox's beta have it)");
            chrome.IsEnabled = !launching;
        }
        return Card(U.V(6, U.T("Accounts", 13), who), Row("Game", "", game), Row("Server", "Leave empty for any server (the WebClient only)", srv), U.Row(10, U.T(n == 0 ? "Pick one or more accounts" : $"{n} account{(n == 1 ? "" : "s")} picked", 12, .55).Star(), chrome, go));
    }
    static void Launch(string how) {
        var todo = AccountStore.All().Where(a => picked.Contains(a.UserId)).ToList();
        if (todo.Count == 0) { W.Toast("Pick an account first"); return; }
        long pl = Launch_ParsePlace(place);
        if (pl == 0) { W.Toast("Enter a place ID or game link"); return; }
        var job = WebClient.ParseJob(server);
        if (server.Trim() != "" && job == "") { W.Toast("That server ID isn't valid"); return; }
        launching = true; Draw();
        Task.Run(async () => {
            int ok = 0;
            foreach (var a in todo) {
                try { await AccountLauncher.Start(a, pl, how == ChromePlay.Marker ? "" : job, how); ok++; }
                catch (AccountException e) { Dispatcher.UIThread.Post(() => W.Toast($"{AccName(a)}: {e.Message} ({e.Code})")); }
                catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast($"{AccName(a)}: {e.Message}")); }
                if (a != todo[^1]) await Task.Delay((int)(Math.Max(1, AccountSettings.Get().LaunchDelay) * 1000));
            }
            var what = how == ChromePlay.Marker ? "Chrome" : "WebClient";
            Dispatcher.UIThread.Post(() => { launching = false; if (ok > 0) W.Toast(ok == 1 ? $"{what} started" : $"{ok} {what}s started"); Draw(); });
        });
    }
    static long Launch_ParsePlace(string s) => long.TryParse(s.Trim(), out var id) && id > 0 ? id : Core.Launch.ParsePlace(s);

    /* ---------- running / closed ---------- */
    static string State(string s) => s switch {
        "starting" => "Starting", "loading" => "Loading", "joined" => "Loading the game", "in-game" => "In game", "left" => "Left the game",
        "join-failed" => "Couldn't join", "gpu-lost" => "GPU lost", "exiting" => "Closing", _ => s,
    };
    static void DrawLive() {
        if (live == null) return;
        live.Children.Clear();
        var runs = WebClient.Running();
        var procs = runs.Count > 0 ? Manager.List().ToDictionary(p => p.Pid) : new Dictionary<uint, Proc>();
        if (runs.Count > 0) {
            var stopAll = runs.Count > 1 ? U.Btn("Close all", () => { WebClient.StopAll(); }, risky: true, height: 26) : null;
            live.Children.Add(U.Row(10, Head("Running").Star(), stopAll));
            var rows = new List<Control>();
            foreach (var r in runs) {
                var pid = r.Pid; var log = r.LogPath;
                var bits = new List<string> { State(r.State) };
                if (r.Fps > 0) bits.Add($"{r.Fps:0} FPS" + (r.FpsCap > 0 ? $" (cap {r.FpsCap})" : ""));
                if (procs.TryGetValue(pid, out var p)) { bits.Add(Procs.Mb(p.Ram)); bits.Add($"{p.Cpu:0}% CPU"); }
                if (r.Headless) bits.Add("headless");
                var game = RobloxWeb.PlaceInfo(r.Place)?.Name ?? ("Place " + r.Place);
                var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(r.State == "in-game" ? Color.Parse("#3ad07a") : r.State is "join-failed" or "gpu-lost" ? Color.Parse("#ff5a5a") : Color.Parse("#f0b43c")) };
                rows.Add(U.Row(10, dot, U.V(1, U.T($"{(r.Name != "" ? r.Name : "Account " + r.UserId)} · {game}", 13), U.T(string.Join(" · ", bits), 11, .55)).Star(),
                    U.H(6, U.Btn("Test input", () => TestInput(pid, r.Name), height: 28, tip: "Makes its character jump (Space) without bringing it to the front: background input"),
                           U.Btn("", () => OpenLog(log), icon: "file-text", height: 28, tip: "Show its log"),
                           U.Btn("", () => WebClient.Stop(pid), risky: true, icon: "power", height: 28, tip: "Close it"))));
            }
            live.Children.Add(Card(rows.ToArray()));
        }
        var ended = WebClient.Ended();
        if (ended.Count > 0) {
            live.Children.Add(U.Row(10, Head("Recently closed").Star(), U.Btn("Clear", WebClient.ClearEnded, height: 26)));
            var rows = new List<Control>();
            foreach (var r in ended.Take(8)) {
                var log = r.LogPath;
                bool bad = r.ExitCode != 0 && r.ExitCode != int.MinValue && !r.Stopping;
                var why = U.T(r.ExitReason, 11, bad ? 1 : .55, fg: bad ? "Risky" : "Font", wrap: true);
                rows.Add(U.Row(10, U.V(1, U.T($"{(r.Name != "" ? r.Name : "Account " + r.UserId)} · {r.Ended:HH:mm}", 13), why).Star(),
                    U.Btn("", () => OpenLog(log), icon: "file-text", height: 28, tip: "Show its log")));
            }
            live.Children.Add(Card(rows.ToArray()));
        }
    }

    static void TestInput(uint pid, string name) {
        Task.Run(() => {
            bool ok = WebClient.Press(pid, 44, 120); // Space: jump
            Dispatcher.UIThread.Post(() => W.Toast(ok ? $"Sent a jump to {(name != "" ? name : "it")} in the background: it should have jumped without coming to the front"
                                                     : "That WebClient has no background input yet: update the WebClient, then start it again"));
        });
    }

    /* ---------- input scripts (the editor is its own page: ScriptEditor) ---------- */
    static StackPanel? scriptTargetBox; static TextBlock? scriptStatus; static Border? stopBtn;

    static Control ScriptCard() {
        var list = new WrapPanel();
        foreach (var (k, _) in ScriptEditor.Saved()) {
            var key = k;
            var b = U.Btn(key, () => { ScriptEditor.Load(key); Draw(); }, primary: key == ScriptEditor.Name, height: 26);
            b.Margin = new Thickness(0, 0, 6, 6); list.Children.Add(b);
        }
        var open = U.Btn("Open editor", OpenEditor, primary: true, icon: "code", height: 30, tip: "The full script editor: colours, mistakes as you type, saved scripts, pick spots on screen, output");
        var run = U.Btn("Run", () => W.Toast(ScriptEditor.RunNow()), icon: "play", height: 30, tip: "Runs \"" + ScriptEditor.Name + "\" on the WebClients ticked below, in the background");
        stopBtn = U.Btn("Stop", InputScript.StopAll, risky: true, icon: "square", height: 30);
        scriptStatus = U.T("", 12, .6, wrap: true);
        scriptTargetBox = new StackPanel();
        DrawScriptTargets(); ShowScriptStatus();
        var lines = ScriptEditor.Text.Replace("\r", "").Split('\n');
        var preview = U.T(string.Join("\n", lines.Take(6)) + (lines.Length > 6 ? "\n…" : ""), 12, .7);
        preview.FontFamily = new FontFamily(OperatingSystem.IsWindows() ? "Consolas" : "avares://RhyoliteLoader/Assets#Roboto Mono");
        return Card(
            U.Row(10, U.V(2, U.T("Your own input as a script: walking, jumping, clicks, the camera, a controller, with variables and ifs. It plays into the WebClients you pick in the background.", 12, .6, wrap: true)).Star(), open),
            U.V(6, list.Children.Count > 0 ? list : U.T("No saved scripts yet: open the editor to write one.", 12, .5), U.Box(preview, "Bg", "Out", 8, 10)),
            U.V(6, U.T("Run \"" + ScriptEditor.Name + "\" on", 13), scriptTargetBox),
            U.Row(10, scriptStatus.Star(), stopBtn, run));
    }
    static void OpenEditor() { W.S.View = "inputscript"; W.RenderAll(); }

    static void DrawScriptTargets() {
        if (scriptTargetBox == null) return;
        scriptTargetBox.Children.Clear();
        var runs = WebClient.Running();
        ScriptEditor.Targets.RemoveWhere(p => !runs.Any(r => r.Pid == p));
        if (runs.Count == 0) { scriptTargetBox.Children.Add(U.T("No WebClient running: launch one above.", 12, .5)); return; }
        var wrap = new WrapPanel();
        foreach (var r in runs) {
            var pid = r.Pid; bool on = ScriptEditor.Targets.Contains(pid);
            var b = U.Btn(r.Name != "" ? r.Name : "PID " + pid, () => { if (!ScriptEditor.Targets.Remove(pid)) ScriptEditor.Targets.Add(pid); DrawScriptTargets(); }, primary: on, height: 28);
            b.Margin = new Thickness(0, 0, 6, 6); wrap.Children.Add(b);
        }
        var all = U.Btn(ScriptEditor.Targets.Count == runs.Count ? "None" : "All", () => { if (ScriptEditor.Targets.Count == runs.Count) ScriptEditor.Targets.Clear(); else foreach (var r in runs) ScriptEditor.Targets.Add(r.Pid); DrawScriptTargets(); }, height: 28);
        all.Margin = new Thickness(0, 0, 6, 6); wrap.Children.Add(all);
        scriptTargetBox.Children.Add(wrap);
    }

    static void ShowScriptStatus() {
        if (scriptStatus == null) return;
        var running = InputScript.Running();
        if (stopBtn != null) stopBtn.IsVisible = running.Count > 0;
        scriptStatus.Text = running.Count > 0 ? string.Join(" · ", running.Select(r => $"{r.Name}: line {r.Line}" + (r.Note != "" ? " (" + r.Note + ")" : ""))) : "";
    }

    /* ---------- options ---------- */
    static Control WindowCard() {
        var s = WebClient.Get();
        var w = Num(s.Width, 320, 7680, v => Save("width", v == 0 ? 1280 : v), 70, "1280");
        var h = Num(s.Height, 240, 4320, v => Save("height", v == 0 ? 720 : v), 70, "720");
        var size = U.H(6, w, U.T("×", 13, .6), h);
        size.VerticalAlignment = VerticalAlignment.Center;
        var presets = Choice(new[] { ("800×600", (800, 600)), ("1280×720", (1280, 720)), ("1600×900", (1600, 900)), ("1920×1080", (1920, 1080)) }, (s.Width, s.Height),
            v => { WebClient.Set(o => { o["width"] = v.Item1; o["height"] = v.Item2; }); w.Text = v.Item1.ToString(); h.Text = v.Item2.ToString(); });
        var fps = Choice(new[] { ("Off", 0), ("30", 30), ("60", 60), ("120", 120), ("144", 144), ("240", 240) }, s.FpsCap, v => Save("fpsCap", v));
        var bg = Choice(new[] { ("Same", 0), ("5", 5), ("15", 15), ("30", 30) }, s.BgFps, v => Save("bgFps", v));
        return Card(
            Row("Window size", "The size it opens at (you can still resize it)", size),
            presets,
            Row("FPS cap", "Steady frame pacing at this rate: lower uses less CPU and GPU, and stops spikes from a GPU running flat out", fps),
            Row("FPS when not focused", "While you're using another window", bg),
            Switch("Headless", "No window, no sound, 10 FPS and low priority: for AFK and farming. It stays in game, and you can view it any time from Instances or Launched", s.Headless, v => Save("headless", v)),
            Switch("Full headless", "Nothing is drawn at all, so it can't be viewed (Instances can restart it with a window). Runs at 20 FPS unless you set an FPS cap. Includes Headless. How much RAM it uses depends on the game", s.FullHeadless, v => Save("fullHeadless", v)),
            Switch("Mute", "No sound", s.Mute, v => Save("mute", v)));
    }
    static Control HelpersCard() {
        var s = WebClient.Get();
        var cpu = Choice(new[] { ("Off", 0), ("50%", 50), ("25%", 25), ("10%", 10) }, s.CpuCap, v => Save("cpuCap", v));
        var prio = Choice(new[] { ("Normal", ""), ("Below", "below"), ("Idle", "idle") }, s.Priority, v => Save("priority", v));
        var trim = Choice(new[] { ("Off", 0), ("30 s", 30), ("1 min", 60), ("5 min", 300) }, s.TrimEvery, v => Save("trimEvery", v));
        var saver = Choice(new[] { ("Off", 0), ("Balanced", 1), ("Max", 2) }, s.MemorySaver, v => Save("memorySaver", v));
        return Card(
            Row("Memory saver", "Balanced: lowest texture quality, no grass or post effects, simpler distant meshes, fewer engine threads. Max: also the smallest textures and no lighting (blurry, for AFK). Headless uses Max unless this is Off", saver),
            Row("CPU cap", "Keeps it to this much of the PC, by giving it fewer cores (stays smooth)", cpu),
            Row("Priority", "Lower lets other programs go first", prio),
            Switch("Eco mode", "Windows' power-saving mode for it: cooler and quieter, a little slower", s.EcoMode, v => Save("eco", v)),
            Row("Free RAM", "Moves memory it isn't using out of RAM on a timer", trim),
            U.T("These go on each WebClient as it starts. Change one on a running WebClient in Launched.", 11, .5, wrap: true));
    }
    static Control OtherCard() {
        var s = WebClient.Get();
        var size = U.T("", 12, .55); size.VerticalAlignment = VerticalAlignment.Center;
        void Measure() => Launched.Bg(WebClient.SharedSize, n => size.Text = Procs.Mb((ulong)n));
        Measure();
        var clear = U.Btn("Clear", () => Launched.Bg(() => { WebClient.ClearShared(); return 0; }, _ => { W.Toast("Shared downloads cleared"); Measure(); }), height: 28);
        return Card(
            Switch("Close when leaving the game", "It closes itself when the player leaves or is kicked, instead of sitting on the menu", s.ExitOnLeave, v => Save("exitOnLeave", v)),
            Switch("Rejoin if it closes", "Starts it again in the same game when it closes on its own (up to 5 times; not when you close it)", s.AutoRejoin, v => Save("autoRejoin", v)),
            Switch("Offer it in Accounts", "Accounts' Launch lets you pick the WebClient next to Roblox", s.InPicker, v => Save("inPicker", v)),
            Switch("Update automatically", "Installs a new build when one is out and no WebClient is running", s.AutoUpdate, v => Save("autoUpdate", v)),
            Row("Shared downloads", "Textures, meshes and sounds one account downloads are kept and used by all of them, also after an update (up to 10 GB)", U.H(8, size, clear)),
            U.Row(10, U.T("Logs from each run (the newest 30)", 12, .55).Star(), U.Btn("Open", () => Open(WebClient.RunsDir), icon: "folder-open", height: 28)));
    }
}
