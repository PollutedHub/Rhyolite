using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The input script editor (a page of its own, opened from the WebClient tab): a code editor with colours, line
/// numbers and mistakes marked as you type; your saved scripts; which WebClients to run on; Run / Stop with the
/// running line lit; what Print() says; "Pick a spot" / "Record clicks" to get positions from a WebClient's window;
/// and a reference you click to insert.
public static class ScriptEditor {
    static MainWindow W => MainWindow.I!;
    static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    static readonly FontFamily Mono = OperatingSystem.IsWindows() ? new FontFamily("Consolas") : new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");

    /* ---------- shared with the WebClient tab ---------- */
    public static string Name = Prefs.Get("webclientScriptName") is { Length: > 0 } n ? n : "My script";
    public static string Text = SavedText(Name) ?? InputScript.Example;
    public static readonly HashSet<uint> Targets = new();
    public static JsonObject Saved() => Data.Options.Obj("webclient").Obj("scripts");
    static string? SavedText(string name) => Saved().TryGetPropertyValue(name, out var v) && v != null ? v.ToString() : null;
    public static void Save(string name, string? text) {
        WebClient.Set(o => {
            if (o["scripts"] is not JsonObject sc) o["scripts"] = sc = new JsonObject();
            if (text == null) sc.Remove(name); else sc[name] = text;
        });
    }
    public static void Load(string name) { Name = name; Prefs.Set("webclientScriptName", name); Text = SavedText(name) ?? ""; }
    /// the other saved scripts: their globals can be called from this one
    public static List<(string name, string text)> Library() =>
        Saved().Where(kv => kv.Key != Name && kv.Value != null).Select(kv => (kv.Key, kv.Value!.ToString())).ToList();
    /// runs the current script on the picked WebClients; a message for the user
    public static string RunNow() {
        var runs = WebClient.Running().Where(r => Targets.Contains(r.Pid)).ToList();
        if (runs.Count == 0) return "Pick a running WebClient to run it on";
        try { InputScript.Start(Text, runs.Select(r => (r.Pid, r.Name != "" ? r.Name : "PID " + r.Pid)), Library()); }
        catch (InputScript.ScriptError e) { return e.Message; }
        return runs.Count == 1 ? "Running" : $"Running on {runs.Count} WebClients";
    }

    /* ---------- the page ---------- */
    static TextEditor? ed; static Marks? marks; static Colours? colours;
    static TextBlock? problem, live, pickText; static StackPanel? output, targetBox, savedBox; static TextBox? nameBox;
    static Border? runBtn, stopBtn, pickBtn, recordBtn;
    static bool hooked, picking, recording;
    static DispatcherTimer? checkTimer;

    public static string Activity() => "Writing an input script";

    public static Control Render() {
        if (!hooked) {
            hooked = true;
            InputScript.Changed += () => Dispatcher.UIThread.Post(ShowRunning);
            InputScript.Printed += (r, t) => Dispatcher.UIThread.Post(() => AddOutput($"{r.Name}: {t}", "#d4d4d4"));
            InputScript.Ended += r => Dispatcher.UIThread.Post(() => {
                AddOutput($"{r.Name}: " + (r.Error != "" ? r.Error : r.Note), r.Error != "" ? "#f14c4c" : "#6a9955");
                if (r.Error != "" && r.ErrorLine > 0 && marks != null) { marks.Error = r.ErrorLine; ed?.TextArea.TextView.InvalidateLayer(KnownLayer.Background); }
            });
            WebClient.Changed += () => Dispatcher.UIThread.Post(() => { if (targetBox?.GetVisualRoot() != null) DrawTargets(); });
            ClickPicker.Clicked += s => Dispatcher.UIThread.Post(() => Picked(s));
            ClickPicker.Scrolled += s => Dispatcher.UIThread.Post(() => Wheel(s));
            ClickPicker.Moved += s => Dispatcher.UIThread.Post(() => { if (live != null) live.Text = $"Pointer: {F(s.X)}, {F(s.Y)}  ({s.Px}, {s.Py} px)"; });
        }
        checkTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => { checkTimer!.Stop(); Recheck(); });

        // the code
        ed = new TextEditor {
            FontFamily = Mono, FontSize = 14, Background = B("#1e1e1e"), Foreground = B("#d4d4d4"), ShowLineNumbers = true, LineNumbersForeground = B("#6e7681"),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(6, 8, 0, 8), WordWrap = false,
        };
        ed.Options.ConvertTabsToSpaces = true; ed.Options.IndentationSize = 2; ed.Options.HighlightCurrentLine = true; ed.Options.EnableHyperlinks = false; ed.Options.EnableEmailHyperlinks = false;
        ed.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255));
        ed.TextArea.TextView.CurrentLineBorder = new Pen(B("#282828"), 1);
        ed.TextArea.SelectionBrush = B("#264f78"); ed.TextArea.SelectionCornerRadius = 0; ed.TextArea.SelectionForeground = null;
        ed.TextArea.Caret.CaretBrush = B("#aeafad");
        ed.TextArea.TextView.Margin = new Thickness(10, 0, 0, 0);
        colours = new Colours(); marks = new Marks();
        ed.TextArea.TextView.LineTransformers.Add(colours);
        ed.TextArea.TextView.BackgroundRenderers.Add(marks);
        ed.Document = new TextDocument(Text);
        ed.TextChanged += (_, _) => { Text = ed.Text; checkTimer!.Stop(); checkTimer.Start(); };
        ed.AddHandler(InputElement.KeyDownEvent, (_, e) => {
            bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
            if (ctrl && e.Key == Key.S) { SaveNow(); e.Handled = true; }
            else if (e.Key == Key.F5 && (e.KeyModifiers & KeyModifiers.Shift) != 0) { InputScript.StopAll(); e.Handled = true; }
            else if (e.Key == Key.F5) { W.Toast(RunNow()); e.Handled = true; }
            else if (e.Key == Key.Enter && !ctrl) { // keep the indent; one more after {
                var line = ed.Document.GetLineByOffset(ed.CaretOffset);
                var text = ed.Document.GetText(line.Offset, ed.CaretOffset - line.Offset);
                var indent = Regex.Match(text, @"^\s*").Value + (text.TrimEnd().EndsWith("{") ? "  " : "");
                ed.Document.Insert(ed.CaretOffset, "\n" + indent); e.Handled = true;
            } else if (e.Key == Key.OemCloseBrackets && (e.KeyModifiers & KeyModifiers.Shift) != 0) { // "}" lines up with its block
                var line = ed.Document.GetLineByOffset(ed.CaretOffset);
                var text = ed.Document.GetText(line.Offset, ed.CaretOffset - line.Offset);
                if (text.Trim() == "" && text.Length >= 2) ed.Document.Remove(ed.CaretOffset - 2, 2);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // top bar
        nameBox = new TextBox { Text = Name, Watermark = "Script name", Width = 220, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
        nameBox.TextChanged += (_, _) => { Name = (nameBox.Text ?? "").Trim(); Prefs.Set("webclientScriptName", Name); };
        var back = U.Btn("Back", Close, height: 32, icon: "chevron-left");
        var newBtn = U.Btn("New", () => { Name = UniqueName("New script"); nameBox.Text = Name; ed.Text = "-- your script\n"; }, height: 32, icon: "plus");
        var save = U.Btn("Save", SaveNow, height: 32, icon: "save", tip: "Ctrl+S");
        var del = U.Btn("", () => { Save(Name, null); DrawSaved(); W.Toast("Deleted " + Name); }, risky: true, height: 32, icon: "trash-2", tip: "Delete this saved script");
        runBtn = U.Btn("Run", () => W.Toast(RunNow()), primary: true, height: 32, icon: "play", tip: "F5: runs it on the WebClients ticked on the right, in the background");
        stopBtn = U.Btn("Stop", InputScript.StopAll, risky: true, height: 32, icon: "square", tip: "Shift+F5");
        var top = U.Row(8, back, U.T("Input script", 18, bold: true), nameBox, new Panel().Star(), newBtn, save, del, stopBtn, runBtn);
        top.Margin = new Thickness(0, 0, 0, 8);

        // left: saved scripts
        savedBox = new StackPanel { Spacing = 4 };
        var left = new Border { Width = 190, Child = U.Scroll(U.V(6, Head("Saved"), savedBox)), Margin = new Thickness(0, 0, 8, 0) };

        // right: run on, pick a spot, output, reference
        targetBox = new StackPanel { Spacing = 4 };
        pickText = U.T("", 12, .8, wrap: true); pickText.FontFamily = Mono;
        live = U.T(ClickPicker.Supported ? "" : "Picking spots works on Windows", 11, .55); live.FontFamily = Mono;
        pickBtn = U.Btn("Pick a spot", () => { picking = !picking; recording = false; Picker(); }, height: 30, icon: "crosshair",
            tip: "Click once in a WebClient's window: its spot goes into the script as Click(x, y)");
        recordBtn = U.Btn("Record clicks", () => { recording = !recording; picking = false; Picker(); }, height: 30, icon: "circle-dot",
            tip: "Every click you make in a WebClient's window goes into the script, with the waits between them");
        output = new StackPanel { Spacing = 2 };
        var outScroll = new ScrollViewer { Content = output, Height = 150, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var outBox = new Border { Background = B("#181818"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6), Child = outScroll };
        var right = new Border {
            Width = 330, Margin = new Thickness(8, 0, 0, 0),
            Child = U.Scroll(U.V(10,
                Head("Run on"), targetBox,
                Head("Spots on screen"), U.H(6, pickBtn, recordBtn), pickText, live,
                Head("Output"), outBox,
                Head("Reference (click to insert)"), Reference())),
        };

        problem = U.T("", 12, wrap: true); problem.FontFamily = Mono;
        var probBar = new Border { Background = B("#181818"), Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(0, 0, 6, 6), Child = problem };
        var edBox = new DockPanel();
        DockPanel.SetDock(probBar, Dock.Bottom); edBox.Children.Add(probBar);
        edBox.Children.Add(new Border { CornerRadius = new CornerRadius(6, 6, 0, 0), ClipToBounds = true, Child = ed });

        var body = new DockPanel();
        DockPanel.SetDock(left, Dock.Left); DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(left); body.Children.Add(right); body.Children.Add(edBox);
        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); page.Children.Add(top); page.Children.Add(body);

        DrawSaved(); DrawTargets(); ShowRunning(); Recheck(); Picker();
        return page;
    }

    static string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    static Control Head(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8; x.Margin = new Thickness(2, 4, 0, 2); return x; }

    static void Close() {
        picking = recording = false; ClickPicker.Stop();
        W.S.View = "webclient"; W.RenderAll();
    }
    static string UniqueName(string b) { var s = Saved(); if (!s.ContainsKey(b)) return b; for (int i = 2; ; i++) if (!s.ContainsKey($"{b} {i}")) return $"{b} {i}"; }
    static void SaveNow() {
        if (Name == "") { W.Toast("Give the script a name"); return; }
        Save(Name, Text); DrawSaved(); Recheck(); W.Toast("Saved " + Name);
    }

    static void DrawSaved() {
        if (savedBox == null) return;
        savedBox.Children.Clear();
        var saved = Saved();
        if (saved.Count == 0) savedBox.Children.Add(U.T("Nothing saved yet: Ctrl+S saves this one.", 11, .5, wrap: true));
        foreach (var (k, _) in saved) {
            var key = k; bool on = key == Name;
            var t = U.T(key, 13, on ? 1 : .75, bold: on); t.TextTrimming = TextTrimming.CharacterEllipsis;
            var b = U.Box(t, on ? "Main" : "Bg", on ? "Acc" : "Out", 8); b.Padding = new Thickness(10, 6);
            b.Click(() => { Load(key); if (nameBox != null) nameBox.Text = key; if (ed != null) ed.Text = Text; DrawSaved(); Recheck(); });
            savedBox.Children.Add(b);
        }
    }

    static void DrawTargets() {
        if (targetBox == null) return;
        targetBox.Children.Clear();
        var runs = WebClient.Running();
        Targets.RemoveWhere(p => !runs.Any(r => r.Pid == p));
        if (runs.Count == 0) { targetBox.Children.Add(U.T("No WebClient running: launch one from the WebClient tab.", 12, .5, wrap: true)); return; }
        foreach (var r in runs) {
            var pid = r.Pid; bool on = Targets.Contains(pid);
            var sw = new SwitchView(true) { On = on };
            var sz = InputScript.WindowSize(pid);
            var row = U.Row(8, sw, U.V(1, U.T(r.Name != "" ? r.Name : "PID " + pid, 13), U.T(sz.Width > 0 ? $"{sz.Width} x {sz.Height}" + (r.Headless ? " · headless" : "") : r.State, 11, .5)).Star());
            var b = new Border { Child = row, Background = Brushes.Transparent, Padding = new Thickness(2) };
            b.Click(() => { if (!Targets.Remove(pid)) Targets.Add(pid); sw.On = Targets.Contains(pid); });
            targetBox.Children.Add(b);
        }
    }

    static void ShowRunning() {
        if (ed == null || marks == null) return;
        var running = InputScript.Running();
        if (stopBtn != null) stopBtn.IsVisible = running.Count > 0;
        marks.Running = running.Select(r => r.Line).Where(l => l > 0).ToHashSet();
        ed.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    static void AddOutput(string text, string colour) {
        if (output == null) return;
        var t = new TextBlock { Text = $"{DateTime.Now:HH:mm:ss}  {text}", FontFamily = Mono, FontSize = 12, Foreground = B(colour), TextWrapping = TextWrapping.Wrap };
        output.Children.Add(t);
        while (output.Children.Count > 200) output.Children.RemoveAt(0);
        if (output.Parent is ScrollViewer sv) Dispatcher.UIThread.Post(() => sv.ScrollToEnd(), DispatcherPriority.Background);
    }

    static void Recheck() {
        if (problem == null || marks == null || ed == null) return;
        var lib = Library();
        var e = InputScript.Check(Text, lib);
        // globals get their own colour: redrawn only when the names change
        var names = InputScript.GlobalNames(Text, lib);
        if (!names.SetEquals(Colours.Globals)) { Colours.Globals = names; ed.TextArea.TextView.Redraw(); }
        marks.Error = e?.LineNo ?? 0;
        problem.Text = e == null ? "No mistakes" : e.Message;
        problem.Foreground = B(e == null ? "#6a9955" : "#f14c4c");
        ed.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    /* ---------- spots ---------- */
    static DateTime lastRecorded;
    static void Picker() {
        bool on = picking || recording;
        if (on) ClickPicker.Start(); else ClickPicker.Stop();
        if (pickBtn != null) { pickBtn.Edge(picking ? "Acc" : "Out"); }
        if (recordBtn != null) { recordBtn.Edge(recording ? "Acc" : "Out"); }
        if (pickText != null && on) pickText.Text = picking ? "Click in a WebClient's window…" : "Recording: every click in a WebClient's window is added. Press Record clicks again to stop.";
        if (!on && live != null && ClickPicker.Supported) live.Text = "";
        lastRecorded = DateTime.Now;
    }
    static void Picked(ClickPicker.Spot s) {
        if (!(picking || recording) || ed == null) return;
        string cmd = s.Button switch { 3 => "RightClick", 2 => "MiddleClick", _ => "Click" } + $"({F(s.X)}, {F(s.Y)})";
        var lines = new List<string>();
        if (recording) {
            var wait = (DateTime.Now - lastRecorded).TotalSeconds; lastRecorded = DateTime.Now;
            if (wait >= 0.1) lines.Add($"Stall({F(Math.Round(wait, 1))})");
        }
        lines.Add(cmd + $"  -- {s.Px}, {s.Py} px");
        Insert(string.Join("\n", lines));
        if (pickText != null) pickText.Text = $"{cmd}\n{s.Px}, {s.Py} px in a {InputScript.WindowSize(s.Pid).Width} x {InputScript.WindowSize(s.Pid).Height} window";
        if (picking) { picking = false; Picker(); }
    }

    // wheel turns while recording: one Scroll(n) for notches close together (the line is rewritten as they come)
    static double wheelSum; static DateTime wheelAt; static int wheelLine;
    static void Wheel(ClickPicker.Spot s) {
        if (!recording || ed == null) return;
        var now = DateTime.Now;
        int caretLine = ed.Document.GetLineByOffset(ed.CaretOffset).LineNumber;
        if ((now - wheelAt).TotalMilliseconds < 500 && wheelLine == caretLine) {
            wheelSum += s.Wheel; wheelAt = now; lastRecorded = now;
            var line = ed.Document.GetLineByNumber(caretLine);
            var cur = ed.Document.GetText(line.Offset, line.Length);
            var indent = Regex.Match(cur, @"^\s*").Value;
            var text = indent + $"Scroll({F(wheelSum)})";
            ed.Document.Replace(line.Offset, line.Length, text); ed.CaretOffset = line.Offset + text.Length;
            return;
        }
        var lines = new List<string>();
        var wait = (now - lastRecorded).TotalSeconds; lastRecorded = now;
        if (wait >= 0.1) lines.Add($"Stall({F(Math.Round(wait, 1))})");
        lines.Add($"Mouse.Move({F(s.X)}, {F(s.Y)})");
        wheelSum = s.Wheel; wheelAt = now;
        lines.Add($"Scroll({F(wheelSum)})");
        Insert(string.Join("\n", lines));
        wheelLine = ed.Document.GetLineByOffset(ed.CaretOffset).LineNumber;
    }

    /// on a new line under the caret's line, with its indent
    static void Insert(string text) {
        if (ed == null) return;
        var line = ed.Document.GetLineByOffset(ed.CaretOffset);
        var cur = ed.Document.GetText(line.Offset, line.Length);
        var indent = Regex.Match(cur, @"^\s*").Value + (cur.TrimEnd().EndsWith("{") ? "  " : "");
        var block = string.Join("\n", text.Split('\n').Select(l => indent + l));
        if (cur.Trim() == "") { ed.Document.Replace(line.Offset, line.Length, block); ed.CaretOffset = line.Offset + block.Length; }
        else { ed.Document.Insert(line.EndOffset, "\n" + block); ed.CaretOffset = line.EndOffset + 1 + block.Length; }
        ed.Focus();
    }

    /* ---------- reference ---------- */
    static readonly (string group, (string code, string what)[] items)[] Ref = {
        ("Moving", new[] {
            ("Walk.Straight(1)", "hold W (seconds)"), ("Walk.Backwards(1)", "hold S"), ("Walk.Left(1)", "hold A"), ("Walk.Right(1)", "hold D"),
            ("Walk.Straight(2)+Left(2)", "+ holds them together"), ("Jump(2)", "jump times (, seconds apart)"),
            ("ShiftLock(true, 5)", "on (for seconds), false = off"), ("Key(E, 1)", "press / hold a key"), ("Stall(1)", "wait") }),
        ("Mouse and camera", new[] {
            ("Click.Centre()", "left click in the middle"), ("Click(0.5, 0.5)", "0-1 across, down"), ("Click.Px(400, 300)", "in pixels"),
            ("RightClick(0.5, 0.5)", "right click"), ("Mouse.Move(0.5, 0.5)", "move the pointer"), ("Scroll(3)", "wheel notches"),
            ("Camera.Rotate(90)", "turn right (degrees)"), ("Camera.Rotate(-45, 15)", "left 45, up 15"), ("Camera.Zoom(3)", "zoom in (- out)"),
            ("Camera.Sensitivity(1)", "match Roblox's setting") }),
        ("Controller", new[] {
            ("Pad.A()", "press A (Cross)"), ("Pad.RT(1)", "hold RT / R2 (seconds)"), ("Pad.LB(1)", "LB / L1"), ("Pad.Start()", "Start / Options"),
            ("Pad.LeftStick(0, -1, 1)", "stick x, y (-1 to 1), seconds"), ("Pad.RightStick(1, 0, 1)", "turns the camera"), ("Pad.Off()", "unplug it") }),
        ("Logic", new[] {
            ("var n = 0", "a variable"), ("n += 1", "change it"), ("if RobloxWidth < 640 {\n  Stop()\n}", "if (else / else if)"),
            ("while Time < 60 {\n  Stall(1)\n}", "while"), ("Repeat(5) {\n  Jump()\n}", "repeat"), ("Loop {\n  Stall(1)\n}", "until stopped"),
            ("Break", "leave the loop"), ("Print(\"size: \", GetRobloxSize())", "show in Output"), ("Stop()", "end the script") }),
        ("Globals", new[] {
            ("global Dodge {\n  Jump()\n  Walk.Left(0.5)\n}", "make one (at the top level)"), ("Dodge()", "run it: from any script"),
            ("global Strafe(secs) {\n  Walk.Left(secs)\n}", "one that takes values"), ("Strafe(2)", "run it with a value"),
            ("Return", "leave the global early") }),
        ("Walls", new[] {
            ("Walk.Straight() until Stuck", "walk until you hit something"), ("Walk.Straight(10) until Stuck", "10 s at most"),
            ("if Stuck {\n  Jump()\n}", "blocked right now?"), ("Moved(1)", "anything moved in the last second"),
            ("Wait(30) until not Moved(1)", "wait for things to stop"), ("Stuck.Sensitivity(1)", "higher: says stuck sooner") }),
        ("Values", new[] {
            ("GetRobloxSize()", "the WebClient window (.X .Y)"), ("GetScreenSize()", "your screen (.X .Y)"), ("RobloxWidth", "also RobloxHeight"),
            ("ScreenWidth", "also ScreenHeight"), ("Time", "seconds since it started"), ("Random(1, 10)", "a random number") }),
    };
    static Control Reference() {
        var col = new StackPanel { Spacing = 2 };
        foreach (var (group, items) in Ref) {
            col.Children.Add(U.T(group, 12, .7, bold: true).Margin(0, 6, 0, 2));
            foreach (var (code, what) in items) {
                var c = new TextBlock { Text = code.Replace("\n", " "), FontFamily = Mono, FontSize = 12, Foreground = B("#dcdcaa"), TextTrimming = TextTrimming.CharacterEllipsis };
                var row = new Border { Child = U.V(0, c, U.T(what, 11, .5)), Padding = new Thickness(6, 3), CornerRadius = new CornerRadius(5), Background = Brushes.Transparent };
                row.PointerEntered += (_, _) => row.Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
                row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
                var ins = code;
                row.Click(() => Insert(ins));
                ToolTip.SetTip(row, "Click to put it in the script");
                col.Children.Add(row);
            }
        }
        return col;
    }

    /* ---------- colours ---------- */
    sealed class Colours : DocumentColorizingTransformer {
        static readonly IBrush Com = B("#6a9955"), Str = B("#ce9178"), Num = B("#b5cea8"), Kw = B("#c586c0"), Cmd = B("#dcdcaa"), Fn = B("#4ec9b0"), Val = B("#569cd6"), Var = B("#9cdcfe"), Glob = B("#d7ba7d");
        /// the globals this script and the saved ones make (set by Recheck)
        public static HashSet<string> Globals = new(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Cmds = new(InputScript.CommandNames, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Fns = new(InputScript.FunctionNames, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Vals = new(InputScript.ValueNames, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Kws = new(InputScript.Keywords, StringComparer.OrdinalIgnoreCase);
        static readonly Regex Tok = new(@"(--.*|//.*)|(""[^""]*""?|'[^']*'?)|(\b\d+(\.\d+)?\b)|([A-Za-z_][\w]*(\.[A-Za-z_]\w*)*)", RegexOptions.Compiled);
        protected override void ColorizeLine(DocumentLine line) {
            var text = CurrentContext.Document.GetText(line);
            foreach (Match m in Tok.Matches(text)) {
                IBrush? fg = null; bool it = false;
                if (m.Groups[1].Success) { fg = Com; it = true; }
                else if (m.Groups[2].Success) fg = Str;
                else if (m.Groups[3].Success) fg = Num;
                else {
                    var w = m.Value;
                    if (Kws.Contains(w)) fg = Kw;
                    else if (Globals.Contains(w)) fg = Glob;
                    else if (Cmds.Contains(w) || (w.Contains('.') && Cmds.Any(c => c.EndsWith("." + w.Split('.')[^1], StringComparison.OrdinalIgnoreCase)) && w.StartsWith("Walk", StringComparison.OrdinalIgnoreCase))) fg = Cmd;
                    else if (Fns.Contains(w)) fg = Fn;
                    else if (Vals.Contains(w) || Regex.IsMatch(w, @"\.(X|Y|Width|Height)$", RegexOptions.IgnoreCase)) fg = Val;
                    else if (Cmds.Contains("Walk." + w) || Cmds.Contains("Pad." + w)) fg = Cmd; // after a +
                    else fg = Var;
                }
                int s = line.Offset + m.Index, e = s + m.Length;
                var brush = fg; var italic = it;
                ChangeLinePart(s, e, el => {
                    el.TextRunProperties.SetForegroundBrush(brush);
                    if (italic) { var tf = el.TextRunProperties.Typeface; el.TextRunProperties.SetTypeface(new Typeface(tf.FontFamily, FontStyle.Italic, tf.Weight)); }
                });
            }
        }
    }

    /// the line with a mistake (red) and the lines running now (lit)
    sealed class Marks : IBackgroundRenderer {
        public int Error; public HashSet<int> Running = new();
        public KnownLayer Layer => KnownLayer.Background;
        public void Draw(TextView tv, DrawingContext dc) {
            if (!tv.VisualLinesValid) return;
            foreach (var vl in tv.VisualLines) {
                int n = vl.FirstDocumentLine.LineNumber;
                bool err = n == Error, run = Running.Contains(n);
                if (!err && !run) continue;
                var y = vl.VisualTop - tv.ScrollOffset.Y;
                var rect = new Rect(0, y, tv.Bounds.Width, vl.Height);
                dc.FillRectangle(new SolidColorBrush(err ? Color.FromArgb(45, 241, 76, 76) : Color.FromArgb(45, 255, 59, 82)), rect);
                if (run) dc.FillRectangle(B("#ff3b52"), new Rect(0, y, 3, vl.Height));
                if (err) dc.DrawLine(new Pen(B("#f14c4c"), 1), new Point(0, y + vl.Height - 1), new Point(tv.Bounds.Width, y + vl.Height - 1));
            }
        }
    }
}
