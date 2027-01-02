using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Misc tab's code editor panel: write Luau, press Run, rove joins the place,
/// executes the script, streams output back, session ends. One script per run — this
/// matches rove's own executor model (see docs.rove.wtf/apps).
///
/// Scripts live under <addons>/misc/scripts/*.luau and persist across sessions.
public static class MiscEditor {
    static MainWindow W => MainWindow.I!;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");

    public static string ScriptsDir {
        get { var d = Path.Combine(MiscClient.Dir, "scripts"); Directory.CreateDirectory(d); return d; }
    }

    static string currentName = Prefs.Get("miscEditorScript", "hello.luau");
    static TextEditor? ed;
    static Panel? host;
    static StackPanel? tabs;
    static StackPanel? outLines;
    static ScrollViewer? outScroll;
    static TextBlock? statusText;
    static Border? runBtn;
    static int runningSessionId;
    static long outSeen;
    static bool hooked;
    /// "all" or a session id as a string — which live bridge(s) Run submits to
    static string submitTarget = Prefs.Get("miscEditorTarget", "all");

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            MiscClient.LineAdded += (s, line) => Dispatcher.UIThread.Post(() => {
                // Editor pane shows prints from every live bridge session (prefixed when more
                // than one is live). runningSessionId is stale under the target-picker flow.
                if (!Here || !s.HasBridge) return;
                var liveCount = MiscClient.All().Count(x => x.Running && x.HasBridge);
                AppendOut(liveCount > 1 ? $"[s{s.Id}] {line}" : line);
            });
            MiscClient.SessionChanged += s => Dispatcher.UIThread.Post(() => {
                if (s.Id != runningSessionId) return;
                if (statusText != null) statusText.Text = StateLine(s);
                UpdateRunBtn();
                if (s.State == "ended") { runningSessionId = 0; if (Here) Draw(); }
            });
            MiscBridge.Connected += (sid, on) => Dispatcher.UIThread.Post(() => { if (Here) Draw(); });
        }
        EnsureDefault();
        Draw();
        return host;
    }

    static bool Here => host?.GetVisualRoot() != null && W.S.View == "misc";

    static void EnsureDefault() {
        if (!ScriptExists(currentName)) {
            var first = ScriptList().FirstOrDefault();
            if (first != null) { currentName = first; Prefs.Set("miscEditorScript", currentName); }
            else {
                currentName = "hello.luau";
                WriteScript(currentName,
                    "-- Runs in a real rove client, in a live Roblox server.\n" +
                    "print(\"hello from\", identifyexecutor())\n\n" +
                    "local player = game:GetService(\"Players\").LocalPlayer\n" +
                    "local count = #game:GetDescendants()\n" +
                    "print(player.Name, \"is in a world of\", count, \"instances\")\n\n" +
                    "local part = Instance.new(\"Part\")\n" +
                    "part.Name = \"MadeOnRhyolite\"\n" +
                    "part.Size = Vector3.new(4, 1, 2)\n" +
                    "part.Parent = workspace\n\n" +
                    "print(part:GetFullName(), \"spawned\")\n");
                Prefs.Set("miscEditorScript", currentName);
            }
        }
    }

    static void Draw() {
        if (host == null) return;
        host.Children.Clear();

        // top row: script tabs + New/Rename/Delete
        tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        DrawTabs();
        var scrollTabs = new ScrollViewer {
            Content = tabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var newBtn = U.Btn("New", NewScript, icon: "plus", height: 30);
        var renameBtn = U.Btn("Rename", RenameCurrent, icon: "pencil", height: 30);
        var deleteBtn = U.Btn("Delete", DeleteCurrent, risky: true, icon: "trash", height: 30);
        var openFolder = U.Btn("Open folder", () => OpenFolder(ScriptsDir), icon: "folder-open", height: 30);
        var topBar = U.Row(8, scrollTabs.Star(), newBtn, renameBtn, deleteBtn, openFolder);

        // editor
        ed = new TextEditor {
            FontFamily = Mono, FontSize = 13,
            Background = new SolidColorBrush(Color.Parse("#151621")),
            Foreground = new SolidColorBrush(Color.Parse("#d4d4d4")),
            ShowLineNumbers = true,
            LineNumbersForeground = new SolidColorBrush(Color.Parse("#6e7681")),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(6, 8, 0, 8),
            WordWrap = false,
        };
        ed.Options.ConvertTabsToSpaces = true;
        ed.Options.IndentationSize = 4;
        ed.Options.HighlightCurrentLine = true;
        ed.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255));
        ed.Document = new TextDocument(ReadScript(currentName));
        ed.TextChanged += (_, _) => SaveDebounced();
        ed.TextArea.AddHandler(InputElement.KeyDownEvent, (_, e) => {
            if (e.Key == Key.Enter && (e.KeyModifiers & KeyModifiers.Control) != 0) {
                Run();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        var edBox = U.Box(ed, "Bg", "Out", 10);

        // output pane
        outLines = new StackPanel { Spacing = 1, Margin = new Thickness(12, 8) };
        outSeen = 0;
        outScroll = new ScrollViewer { Content = outLines, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var outBox = U.Box(outScroll, "Bg", "Out", 10);

        // bottom bar: target picker + Run + status
        var liveSessions = MiscClient.All().Where(x => x.Running && x.HasBridge && MiscBridge.IsLive(x.Id)).ToList();
        var targetCombo = new ComboBox { MinWidth = 180, Height = 34, PlaceholderText = "No session" };
        targetCombo.Items.Add(new ComboBoxItem { Content = liveSessions.Count > 1 ? $"All accounts ({liveSessions.Count})" : "All accounts", Tag = "all" });
        foreach (var s in liveSessions) {
            targetCombo.Items.Add(new ComboBoxItem { Content = $"@{s.Account} · session {s.Id}", Tag = s.Id.ToString() });
        }
        var idx = 0;
        if (submitTarget != "all") {
            for (int i = 0; i < targetCombo.Items.Count; i++) {
                if (targetCombo.Items[i] is ComboBoxItem ci && (ci.Tag?.ToString() ?? "") == submitTarget) { idx = i; break; }
            }
        }
        targetCombo.SelectedIndex = idx;
        targetCombo.SelectionChanged += (_, _) => {
            if (targetCombo.SelectedItem is ComboBoxItem ci) {
                submitTarget = ci.Tag?.ToString() ?? "all";
                Prefs.Set("miscEditorTarget", submitTarget);
            }
        };
        var statusLine = liveSessions.Count switch {
            0 => "no session — press Launch in the Launch tab first",
            1 => $"ready · 1 session live",
            _ => $"ready · {liveSessions.Count} sessions live",
        };
        statusText = U.T(statusLine, 11, .6);
        runBtn = U.Btn("Run (Ctrl+Enter)", Run, primary: true, icon: "play", height: 34);
        runBtn.IsEnabled = liveSessions.Count > 0;
        UpdateRunBtn();
        var clearBtn = U.Btn("Clear", () => { outLines?.Children.Clear(); }, icon: "x", height: 34, tip: "Clear the terminal");
        var offloadBtn = U.Btn("Load UI bridge", LoadOffLoadBridge, icon: "layout-template", height: 34,
            tip: "Submit Rhyolite's RemoteBridge to the selected session so UI libraries OffLoad into a rhyolite panel");
        offloadBtn.IsEnabled = liveSessions.Count > 0;
        var bottomBar = U.Row(10,
            U.V(2, U.T("Terminal", 12, bold: true), statusText).Star(),
            offloadBtn, clearBtn, targetCombo, runBtn);

        // layout: editor | output side-by-side, bottom bar under
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,4,*") };
        Grid.SetColumn(edBox, 0); Grid.SetColumn(outBox, 2);
        middle.Children.Add(edBox); middle.Children.Add(outBox);

        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 0) };
        topBar.Margin = new Thickness(0, 0, 0, 10);
        middle.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetRow(topBar, 0); Grid.SetRow(middle, 1); Grid.SetRow(bottomBar, 2);
        g.Children.Add(topBar); g.Children.Add(middle); g.Children.Add(bottomBar);
        host.Children.Add(g);
    }

    static void DrawTabs() {
        if (tabs == null) return;
        tabs.Children.Clear();
        foreach (var name in ScriptList()) {
            var n = name;
            var isCur = n == currentName;
            var chip = U.Btn(n, () => { SaveCurrent(); currentName = n; Prefs.Set("miscEditorScript", n); Draw(); },
                primary: isCur, height: 28);
            tabs.Children.Add(chip);
        }
    }

    /* ---------- scripts on disk ---------- */

    static List<string> ScriptList() {
        try {
            return Directory.EnumerateFiles(ScriptsDir, "*.luau").Concat(Directory.EnumerateFiles(ScriptsDir, "*.lua"))
                .Select(Path.GetFileName).Where(n => n != null).Cast<string>()
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        } catch { return new(); }
    }
    static bool ScriptExists(string name) => File.Exists(Path.Combine(ScriptsDir, name));
    static string ReadScript(string name) {
        try { return File.ReadAllText(Path.Combine(ScriptsDir, name)); } catch { return ""; }
    }
    static void WriteScript(string name, string content) {
        try { File.WriteAllText(Path.Combine(ScriptsDir, name), content); } catch { }
    }

    static DispatcherTimer? saveTimer;
    static void SaveDebounced() {
        saveTimer?.Stop();
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saveTimer.Tick += (_, _) => { saveTimer?.Stop(); SaveCurrent(); };
        saveTimer.Start();
    }
    static void SaveCurrent() {
        if (ed == null) return;
        try { WriteScript(currentName, ed.Document.Text); } catch { }
    }

    static void NewScript() {
        SaveCurrent();
        var baseName = "new-script";
        var n = baseName + ".luau"; int i = 2;
        while (ScriptExists(n)) { n = $"{baseName}-{i}.luau"; i++; }
        WriteScript(n, "-- new script\nprint(\"hi\")\n");
        currentName = n; Prefs.Set("miscEditorScript", n); Draw();
    }

    static void RenameCurrent() {
        PromptText("Rename script", currentName, newName => {
            if (string.IsNullOrWhiteSpace(newName) || newName == currentName) return;
            newName = SanitizeName(newName);
            if (ScriptExists(newName)) { W.Toast("A script with that name already exists"); return; }
            SaveCurrent();
            try { File.Move(Path.Combine(ScriptsDir, currentName), Path.Combine(ScriptsDir, newName)); } catch (Exception e) { W.Toast(e.Message); return; }
            currentName = newName; Prefs.Set("miscEditorScript", newName); Draw();
        });
    }

    static void DeleteCurrent() {
        if (ScriptList().Count <= 1) { W.Toast("Can't delete the last script"); return; }
        try { File.Delete(Path.Combine(ScriptsDir, currentName)); } catch (Exception e) { W.Toast(e.Message); return; }
        var rest = ScriptList();
        currentName = rest.FirstOrDefault() ?? "hello.luau";
        Prefs.Set("miscEditorScript", currentName);
        Draw();
    }

    static string SanitizeName(string s) {
        s = s.Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c.ToString(), "");
        if (s.Length == 0) s = "script";
        if (!s.EndsWith(".luau", StringComparison.OrdinalIgnoreCase) && !s.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            s += ".luau";
        return s;
    }

    static void PromptText(string title, string initial, Action<string> onOk) {
        var box = new TextBox { Text = initial, Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
        var win = new Window {
            Title = title, Width = 380, Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false, ShowInTaskbar = false,
            SystemDecorations = SystemDecorations.BorderOnly,
        };
        Action confirm = () => { onOk(box.Text ?? ""); win.Close(); };
        var ok = U.Btn("OK", confirm, primary: true, height: 30);
        var cancel = U.Btn("Cancel", win.Close, height: 30);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) confirm(); else if (e.Key == Key.Escape) win.Close(); };
        win.Content = U.Box(U.V(10, U.T(title, 14, bold: true), box, U.H(8, ok, cancel)), "Main", "Out", 12, 16);
        win.ShowDialog(W);
        Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Background);
    }

    /* ---------- run ---------- */

    static void UpdateRunBtn() {
        if (runBtn == null) return;
        runBtn.IsEnabled = MiscClient.Installed;
    }

    static async void Run() {
        SaveCurrent();
        var liveSessions = MiscClient.All().Where(s => s.Running && s.HasBridge && MiscBridge.IsLive(s.Id)).ToList();
        if (liveSessions.Count == 0) {
            W.Toast("No live session. Press Launch in the Launch tab first.");
            return;
        }
        List<MiscClient.Session> targets;
        if (submitTarget == "all") {
            targets = liveSessions;
        } else {
            var picked = liveSessions.FirstOrDefault(s => s.Id.ToString() == submitTarget);
            if (picked == null) {
                // The selection combobox rebuilds on every Draw and can fire SelectionChanged
                // with a stale session id. Fall back to "all" silently — no toast spam.
                submitTarget = "all";
                Prefs.Set("miscEditorTarget", "all");
                targets = liveSessions;
            } else {
                targets = new() { picked };
            }
        }
        var src = ed?.Document.Text ?? "";
        // Fire-and-forget over localhost — the UI stops blocking on rove's VM poll cycle.
        // Prints stream back through LinePosted and show up in the output pane as they arrive.
        foreach (var t in targets) {
            try { _ = MiscBridge.SendSubmission(t.Id, src); }
            catch (Exception e) { AppendOut($"! [session {t.Id}] {e.Message}"); }
        }
        if (statusText != null) statusText.Text = $"ran on {targets.Count} session(s)";
    }

    public static void StopSession() {
        // No longer used from the Editor — session management is in the Launch tab.
    }

    /// Submits rhyolite's RemoteBridge.lua to the chosen session so UI libraries
    /// (Obsidian, Linoria, Rayfield) OffLoad their panels into rhyolite's app.
    /// Safer than baking it into the launch script: if RemoteBridge errors on a
    /// missing executor API, only this submission dies — the base bridge stays up.
    static async void LoadOffLoadBridge() {
        var liveSessions = MiscClient.All().Where(s => s.Running && s.HasBridge && MiscBridge.IsLive(s.Id)).ToList();
        if (liveSessions.Count == 0) { W.Toast("No live session to load OffLoad into."); return; }
        List<MiscClient.Session> targets = submitTarget == "all"
            ? liveSessions
            : new() { liveSessions.FirstOrDefault(s => s.Id.ToString() == submitTarget) ?? liveSessions[0] };
        string remoteBody;
        try {
            using var rs = typeof(MiscClient).Assembly.GetManifestResourceStream("RemoteBridge.lua")!;
            using var sr = new StreamReader(rs);
            remoteBody = await sr.ReadToEndAsync();
        } catch (Exception e) { AppendOut("! couldn't load embedded RemoteBridge: " + e.Message); return; }
        AppendOut($"» loading OffLoad bridge on {targets.Count} session(s)...");
        foreach (var t in targets) {
            try { _ = MiscBridge.SendSubmission(t.Id, remoteBody); }
            catch (Exception e) { AppendOut($"! [session {t.Id}] {e.Message}"); }
        }
    }

    static void Catch(MiscClient.Session s) {
        var (lines, newSeen) = MiscClient.LinesSince(s, outSeen, 600);
        outSeen = newSeen;
        foreach (var l in lines) AppendOut(l);
    }

    static void AppendOut(string l) {
        if (outLines == null) return;
        bool atEnd = outScroll == null || outScroll.Offset.Y >= outScroll.Extent.Height - outScroll.Viewport.Height - 24;
        var t = new SelectableTextBlock {
            Text = l, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Opacity = l.StartsWith("! ") ? 1 : .92,
            Foreground = l.StartsWith("! ") ? new SolidColorBrush(Color.Parse("#e07070"))
                      : l.StartsWith("» ") ? new SolidColorBrush(Color.Parse("#8a9ab0"))
                      : new SolidColorBrush(Color.Parse("#ffffff")),
        };
        if (l.StartsWith("» ")) t.FontWeight = FontWeight.Bold;
        outLines.Children.Add(t);
        while (outLines.Children.Count > 800) outLines.Children.RemoveAt(0);
        if (atEnd) Dispatcher.UIThread.Post(() => outScroll?.ScrollToEnd(), DispatcherPriority.Background);
    }

    static string StateLine(MiscClient.Session s) => s.State switch {
        "starting" => "starting...",
        "running" => "running",
        _ => s.EndReason,
    };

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
}
