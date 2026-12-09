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
            InputScript.Ended += r => Dispatcher.UIThread.Post(() => W.Toast($"{r.Name}: " + (r.Error != "" ? r.Error : r.Note == "stopped" ? "script stopped" : "script finished")));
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
        foreach (var (label, value) in opts) {
            var v = value;
            var b = U.Btn(label, () => set(v), primary: EqualityComparer<T>.Default.Equals(v, current), height: 28);
            b.Margin = new Thickness(4, 2, 0, 2);
            p.Children.Add(b);
        }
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
    static void Save(string key, System.Text.Json.Nodes.JsonNode? v, bool redraw = true) {
        WebClient.Set(o => o[key] = v);
        if (redraw) Draw();
    }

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
        "starting" => "Starting", "loading" => "Loading", "in-game" => "In game", "left" => "Left the game",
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

    /* ---------- input scripts ---------- */
    static string scriptName = Prefs.Get("webclientScriptName") is { Length: > 0 } sn ? sn : "My script";
    static string scriptText = Saved().TryGetPropertyValue(scriptName, out var st) && st is not null ? st.ToString() : InputScript.Example;
    static readonly HashSet<uint> scriptTargets = new();
    static StackPanel? scriptTargetBox; static TextBlock? scriptStatus; static WrapPanel? scriptList; static Border? stopBtn;
    static System.Text.Json.Nodes.JsonObject Saved() {
        var o = WebClient.Get(); _ = o;
        return Data.Options.Obj("webclient").Obj("scripts");
    }
    static void SaveScript(string name, string? text) {
        WebClient.Set(o => {
            if (o["scripts"] is not System.Text.Json.Nodes.JsonObject sc) o["scripts"] = sc = new System.Text.Json.Nodes.JsonObject();
            if (text == null) sc.Remove(name); else sc[name] = text;
        });
    }

    static Control ScriptCard() {
        var editor = new TextBox {
            Text = scriptText, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, Height = 230,
            FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono"), FontSize = 12.5,
        };
        editor.TextChanged += (_, _) => scriptText = editor.Text ?? "";
        var name = Box(scriptName, "Script name", 200);
        name.TextChanged += (_, _) => { scriptName = (name.Text ?? "").Trim(); Prefs.Set("webclientScriptName", scriptName); };
        scriptList = new WrapPanel();
        void DrawList() {
            scriptList!.Children.Clear();
            foreach (var (k, v) in Saved()) {
                var key = k; var text = v?.ToString() ?? "";
                var b = U.Btn(key, () => { scriptName = key; name.Text = key; editor.Text = text; }, primary: key == scriptName, height: 26);
                b.Margin = new Thickness(0, 0, 6, 6); scriptList.Children.Add(b);
            }
        }
        DrawList();
        var save = U.Btn("Save", () => {
            if (scriptName == "") { W.Toast("Give the script a name"); return; }
            SaveScript(scriptName, scriptText); DrawList(); W.Toast("Saved " + scriptName);
        }, icon: "save", height: 30);
        var del = U.Btn("", () => { SaveScript(scriptName, null); DrawList(); W.Toast("Deleted " + scriptName); }, risky: true, icon: "trash-2", height: 30, tip: "Delete this saved script");
        var check = U.Btn("Check", () => {
            try { InputScript.Parse(scriptText); W.Toast("No mistakes found"); } catch (InputScript.ScriptError e) { W.Toast(e.Message); }
        }, icon: "circle-check", height: 30);
        var run = U.Btn("Run", RunScript, primary: true, icon: "play", height: 30, tip: "Runs it on the WebClients picked above, in the background");
        stopBtn = U.Btn("Stop", () => InputScript.StopAll(), risky: true, icon: "square", height: 30);
        scriptStatus = U.T("", 12, .6, wrap: true);
        scriptTargetBox = new StackPanel();
        DrawScriptTargets(); ShowScriptStatus();
        var help = U.T(
            "Walk.Straight(15)  hold W 15 s  ·  Walk.Backwards / Left / Right  ·  Walk.Straight(3)+Left(3) together\n" +
            "Jump(3)  Jump(3, 0.8)  ·  ShiftLock(true)  ShiftLock(true, 10)  ·  Stall(2)\n" +
            "Key(E)  Key(E, 2)  ·  Click()  Click(0.5, 0.8)  RightClick()  ·  Mouse.Move(0.5, 0.5)  ·  Scroll(3)\n" +
            "Pad.RT(2)  Pad.R2(2)  Pad.A()  Pad.LB(1)  Pad.Start()  ·  Pad.LeftStick(0, -1, 2)  Pad.RightStick(1, 0, 1)\n" +
            "Repeat(5) { ... }  Loop { ... }  ·  Print(text)  ·  -- comment", 11, .55, wrap: true);
        help.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        return Card(
            U.V(4, U.T("Your own input, as a script: played into the WebClients you pick, in the background (they don't need to be in front). Times are in seconds.", 12, .6, wrap: true), scriptList),
            U.Row(8, name, new Panel().Star(), check, save, del),
            editor,
            help,
            U.V(6, U.T("Run on", 13), scriptTargetBox),
            U.Row(10, scriptStatus.Star(), stopBtn, run));
    }

    static void DrawScriptTargets() {
        if (scriptTargetBox == null) return;
        scriptTargetBox.Children.Clear();
        var runs = WebClient.Running();
        scriptTargets.RemoveWhere(p => !runs.Any(r => r.Pid == p));
        if (runs.Count == 0) { scriptTargetBox.Children.Add(U.T("No WebClient running: launch one above.", 12, .5)); return; }
        var wrap = new WrapPanel();
        foreach (var r in runs) {
            var pid = r.Pid; bool on = scriptTargets.Contains(pid);
            var b = U.Btn(r.Name != "" ? r.Name : "PID " + pid, () => { if (!scriptTargets.Remove(pid)) scriptTargets.Add(pid); DrawScriptTargets(); }, primary: on, height: 28);
            b.Margin = new Thickness(0, 0, 6, 6); wrap.Children.Add(b);
        }
        var all = U.Btn(scriptTargets.Count == runs.Count ? "None" : "All", () => { if (scriptTargets.Count == runs.Count) scriptTargets.Clear(); else foreach (var r in runs) scriptTargets.Add(r.Pid); DrawScriptTargets(); }, height: 28);
        all.Margin = new Thickness(0, 0, 6, 6); wrap.Children.Add(all);
        scriptTargetBox.Children.Add(wrap);
    }

    static void RunScript() {
        var runs = WebClient.Running().Where(r => scriptTargets.Contains(r.Pid)).ToList();
        if (runs.Count == 0) { W.Toast("Pick a running WebClient to run it on"); return; }
        try { InputScript.Start(scriptText, runs.Select(r => (r.Pid, r.Name != "" ? r.Name : "PID " + r.Pid))); }
        catch (InputScript.ScriptError e) { W.Toast(e.Message); return; }
        W.Toast(runs.Count == 1 ? "Running" : $"Running on {runs.Count} WebClients");
    }

    static void ShowScriptStatus() {
        if (scriptStatus == null) return;
        var running = InputScript.Running();
        if (stopBtn != null) stopBtn.IsVisible = running.Count > 0;
        if (running.Count > 0) { scriptStatus.Text = string.Join(" · ", running.Select(r => $"{r.Name}: line {r.Line}" + (r.Note != "" ? " (" + r.Note + ")" : ""))); return; }
        scriptStatus.Text = "";
    }

    /* ---------- options ---------- */
    static Control WindowCard() {
        var s = WebClient.Get();
        var w = Num(s.Width, 320, 7680, v => Save("width", v == 0 ? 1280 : v, false), 70, "1280");
        var h = Num(s.Height, 240, 4320, v => Save("height", v == 0 ? 720 : v, false), 70, "720");
        var size = U.H(6, w, U.T("×", 13, .6), h);
        size.VerticalAlignment = VerticalAlignment.Center;
        var presets = Choice(new[] { ("800×600", (800, 600)), ("1280×720", (1280, 720)), ("1600×900", (1600, 900)), ("1920×1080", (1920, 1080)) }, (s.Width, s.Height),
            v => { WebClient.Set(o => { o["width"] = v.Item1; o["height"] = v.Item2; }); Draw(); });
        var fps = Choice(new[] { ("Off", 0), ("30", 30), ("60", 60), ("120", 120), ("144", 144), ("240", 240) }, s.FpsCap, v => Save("fpsCap", v));
        var bg = Choice(new[] { ("Same", 0), ("5", 5), ("15", 15), ("30", 30) }, s.BgFps, v => Save("bgFps", v));
        return Card(
            Row("Window size", "The size it opens at (you can still resize it)", size),
            presets,
            Row("FPS cap", "Steady frame pacing at this rate: lower uses less CPU and GPU, and stops spikes from a GPU running flat out", fps),
            Row("FPS when not focused", "While you're using another window", bg),
            Switch("Headless", "No window, no sound, 10 FPS and low priority: for AFK and farming. It stays in game and shows in Launched", s.Headless, v => Save("headless", v)),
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
        return Card(
            Switch("Close when leaving the game", "It closes itself when the player leaves or is kicked, instead of sitting on the menu", s.ExitOnLeave, v => Save("exitOnLeave", v)),
            Switch("Rejoin if it closes", "Starts it again in the same game when it closes on its own (up to 5 times; not when you close it)", s.AutoRejoin, v => Save("autoRejoin", v)),
            Switch("Offer it in Accounts", "Accounts' Launch lets you pick the WebClient next to Roblox", s.InPicker, v => Save("inPicker", v)),
            Switch("Update automatically", "Installs a new build when one is out and no WebClient is running", s.AutoUpdate, v => Save("autoUpdate", v)),
            U.Row(10, U.T("Logs from each run (the newest 30)", 12, .55).Star(), U.Btn("Open", () => Open(WebClient.RunsDir), icon: "folder-open", height: 28)));
    }
}
