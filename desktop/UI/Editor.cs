using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The script editor: write Luau, check it, and execute it on a linked device (VS Code colours,
/// auto-indent, bracket pairs, suggestions; problems from a quick check while typing and from Roblox).
public static class Editor {
    sealed class FileItem { public int Id { get; set; } public string Name { get; set; } = ""; public string Code { get; set; } = ""; public bool FromBuilder { get; set; } }
    sealed class Store { public List<FileItem> Files { get; set; } = new(); public int Active { get; set; } = 1; public int Device { get; set; } }
    record Out(string Kind, string Text, int Line, string Time);
    static readonly JsonSerializerOptions JO = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    static Store st = Load();
    static readonly List<Out> output = new();
    static List<Luau.Diag> local = new(); static Luau.Diag? remote, runtime;
    static string panelTab = "output";
    static int checkSeq, runSeq, closeArm;
    static (string tag, int device, IDisposable timer)? running;
    static readonly Dictionary<string, string> extra = new();

    // the open view
    static TextEditor? ed; static Panel? root; static ComboBox? dev; static Border? run; static StackPanel? plist; static TextBlock? tProb, tOut; static Border? clearB;
    static StackPanel? status; static Canvas? popLayer; static Border? pop; static StackPanel? tabs;
    static readonly Colors colors = new(); static readonly Squiggles squiggles = new();
    static bool loading; static DispatcherTimer? localTimer, remoteTimer, saveTimer;

    static FileItem File => st.Files.FirstOrDefault(f => f.Id == st.Active) ?? st.Files[0];

    static Store Load() {
        try { if (JsonSerializer.Deserialize<Store>(System.IO.File.ReadAllText(Paths.File("editor.json")), JO) is { Files.Count: > 0 } s) return s; } catch { }
        return new Store { Files = { new FileItem { Id = 1, Name = "Script 1", Code = "-- Write Luau here, pick a device, then press Execute (Ctrl+Enter)\nlocal Players = game:GetService(\"Players\")\nlocal player = Players.LocalPlayer\n\nprint(\"Hello from Rhyolite,\", player.Name)\n" } }, Active = 1 };
    }
    static void Save() {
        saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => { saveTimer!.Stop(); SaveNow(); });
        saveTimer.Stop(); saveTimer.Start();
    }
    static void SaveNow() { try { System.IO.File.WriteAllText(Paths.File("editor.json"), JsonSerializer.Serialize(st, JO)); } catch { } }

    static List<Device> Devices() => MainWindow.I!.S.Devices.OrderByDescending(d => d.Active).ToList();
    static Device? Picked() => Targets.Chosen().FirstOrDefault();
    static void TargetsChanged() { if (ed != null) { RemoteCheckSoon(); Caret(); } }
    static bool VerOK(Device d) { var p = d.Bridge.Split('.'); int a = p.Length > 0 && int.TryParse(p[0], out var x) ? x : 0, b = p.Length > 1 && int.TryParse(p[1], out var y) ? y : 0; return a * 1000 + b >= 1013; }
    static string DevName(Device d) => Options.Kind(d).name;
    static void Toast(string t) => MainWindow.I?.Toast(t);
    static void Send(object o) => MainWindow.I!.Send(JsonSerializer.SerializeToNode(o)!.AsObject());

    static readonly FontFamily Mono = OperatingSystem.IsWindows() ? new FontFamily("Consolas") : OperatingSystem.IsMacOS() ? new FontFamily("Menlo") : new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
    static SolidColorBrush B(string c) => new(Color.Parse(c));

    /* ---------- view ---------- */
    public static Control Render() {
        Closed();
        var shell = new DockPanel { MinHeight = 420 };
        var frame = new Border { CornerRadius = new CornerRadius(AppTheme.R), BorderThickness = new Thickness(1), ClipToBounds = true, Background = B("#1e1e1e"), Child = shell }.Edge("Out");

        // top bar: tabs, open / save, device, execute
        tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var tabScroll = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        dev = new ComboBox { Height = 28, MinHeight = 28, MaxWidth = 260, FontSize = 12, Padding = new Thickness(8, 0), VerticalContentAlignment = VerticalAlignment.Center, Background = B("#252526"), BorderBrush = B("#333"), Foreground = B("#ccc") };
        ToolTip.SetTip(dev, "Which linked device runs the script");
        dev.SelectionChanged += (_, _) => { if (dev.SelectedItem is ComboBoxItem { Tag: int id } && id != st.Device) { st.Device = id; Save(); RemoteCheckSoon(); Caret(); } };
        run = new Border { Height = 28, Padding = new Thickness(14, 0), CornerRadius = new CornerRadius(7), Margin = new Thickness(6, 0, 0, 0),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { Icons.Make("play", 12, null, Brushes.White), new TextBlock { Text = "Execute", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White } } } }
            .Bg("Acc").Hand().Tip("Run on the picked device (Ctrl+Enter)");
        run.Click(Execute);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), Background = B("#181818"), Margin = new Thickness(0) };
        var barB = new Border { Padding = new Thickness(6), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = B("#2b2b2b"), Background = B("#181818"), Child = bar };
        var openB = EdBtn("Open", OpenFile, "Open a .lua / .luau / .txt file"); var saveB = EdBtn("Save", SaveFile, "Save this script as a .lua file");
        openB.Margin = new Thickness(6, 0, 0, 0); saveB.Margin = dev.Margin = new Thickness(6, 0, 0, 0);
        // which account(s) run it: the same picker as next to Load UI (one, several with Ctrl+click, or all)
        var pick = Targets.Pill(28); pick.Margin = new Thickness(6, 0, 0, 0);
        Targets.Changed -= TargetsChanged; Targets.Changed += TargetsChanged;
        Grid.SetColumn(openB, 1); Grid.SetColumn(saveB, 2); Grid.SetColumn(pick, 3); Grid.SetColumn(run, 4);
        bar.Children.Add(tabScroll); bar.Children.Add(openB); bar.Children.Add(saveB); bar.Children.Add(pick); bar.Children.Add(run);
        DockPanel.SetDock(barB, Dock.Top); shell.Children.Add(barB);

        // status line and the problems / output panel
        status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, VerticalAlignment = VerticalAlignment.Center };
        var statusB = new Border { Height = 22, Padding = new Thickness(10, 0), Child = status }.Bg("Acc");
        DockPanel.SetDock(statusB, Dock.Bottom); shell.Children.Add(statusB);
        tProb = PTab("Problems", () => { panelTab = "problems"; DrawPanel(); }); tOut = PTab("Output", () => { panelTab = "output"; DrawPanel(); });
        clearB = EdBtn("Clear", () => { output.Clear(); DrawPanel(); }, null, 22);
        var ptabs = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        Grid.SetColumn(tOut, 1); Grid.SetColumn(clearB, 3); ptabs.Children.Add(tProb); ptabs.Children.Add(tOut); ptabs.Children.Add(clearB);
        plist = new StackPanel { Margin = new Thickness(0, 4) };
        var plistScroll = new ScrollViewer { Content = plist, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var panel = new DockPanel { Height = 170, Background = B("#181818") };
        var ptabsB = new Border { Padding = new Thickness(8, 4), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = B("#262626"), Child = ptabs };
        DockPanel.SetDock(ptabsB, Dock.Top); panel.Children.Add(ptabsB); panel.Children.Add(plistScroll);
        var panelB = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = B("#2b2b2b"), Child = panel };
        DockPanel.SetDock(panelB, Dock.Bottom); shell.Children.Add(panelB);

        // the code
        ed = new TextEditor {
            FontFamily = Mono, FontSize = 13, Background = B("#1e1e1e"), Foreground = B("#d4d4d4"), ShowLineNumbers = true, LineNumbersForeground = B("#6e7681"),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(6, 8, 0, 8), WordWrap = false,
        };
        ed.Options.ConvertTabsToSpaces = false; ed.Options.IndentationSize = 4; ed.Options.HighlightCurrentLine = true; ed.Options.EnableHyperlinks = false; ed.Options.EnableEmailHyperlinks = false;
        ed.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255));
        ed.TextArea.TextView.CurrentLineBorder = new Pen(B("#282828"), 1);
        ed.TextArea.SelectionBrush = B("#264f78"); ed.TextArea.SelectionCornerRadius = 0; ed.TextArea.SelectionForeground = null;
        ed.TextArea.Caret.CaretBrush = B("#aeafad");
        ed.TextArea.TextView.Margin = new Thickness(10, 0, 0, 0);
        ed.TextArea.TextView.LineTransformers.Add(colors);
        ed.TextArea.TextView.BackgroundRenderers.Add(squiggles);
        loading = true; ed.Document = new TextDocument(File.Code); loading = false;
        Relex();
        ed.TextChanged += (_, _) => OnInput();
        ed.TextArea.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        ed.TextArea.TextEntering += OnTextEntering;
        ed.TextArea.TextEntered += (_, e) => { if (e.Text is { Length: 1 } t && char.IsAsciiLetterLower(t[0])) OutdentKeyword(); };
        ed.TextArea.Caret.PositionChanged += (_, _) => Caret();
        ed.TextArea.AddHandler(InputElement.PointerPressedEvent, (_, _) => ClosePop(), RoutingStrategies.Tunnel);
        ed.TextArea.LostFocus += (_, _) => DispatcherTimer.RunOnce(() => { if (ed is { IsFocused: false } && !ed.TextArea.IsFocused) ClosePop(); }, TimeSpan.FromMilliseconds(150));
        ed.TextArea.TextView.ScrollOffsetChanged += (_, _) => ClosePop();
        pop = new Border { IsVisible = false, MinWidth = 220, MaxWidth = 340, Background = B("#252526"), BorderBrush = B("#454545"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(3),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 20, Color = Color.FromArgb(128, 0, 0, 0) }) };
        popLayer = new Canvas { Children = { pop } };
        root = new Panel { Children = { ed, popLayer } };
        shell.Children.Add(root);

        DrawTabs(); FillDevices(); Local(); DrawPanel(); Caret();
        DispatcherTimer.RunOnce(() => ed?.Focus(), TimeSpan.FromMilliseconds(50));
        return frame;
    }

    static Border EdBtn(string text, Action click, string? tip = null, double h = 28) {
        var b = new Border { Height = h, Padding = new Thickness(11, 0), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), BorderBrush = B("#333"), Background = B("#252526"),
            Child = new TextBlock { Text = text, FontSize = h < 28 ? 11 : 12, Foreground = B("#ccc"), VerticalAlignment = VerticalAlignment.Center } }.Hand().Tip(tip);
        b.PointerEntered += (_, _) => { b.Bind(Border.BorderBrushProperty, U.Res("Acc")); ((TextBlock)b.Child!).Foreground = Brushes.White; };
        b.PointerExited += (_, _) => { b.BorderBrush = B("#333"); ((TextBlock)b.Child!).Foreground = B("#ccc"); };
        return b.Click(click);
    }
    static TextBlock PTab(string text, Action click) {
        var t = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, LetterSpacing = .6, Padding = new Thickness(8, 4), Foreground = B("#8b8b8b") }.Hand();
        t.PointerPressed += (_, _) => click();
        return t;
    }

    public static void Closed() { ClosePop(); if (ed != null) { File.Code = ed.Text; SaveNow(); } ed = null; root = null; }
    public static string Activity() => File.Name;

    static void DrawTabs() {
        if (tabs == null) return;
        tabs.Children.Clear();
        foreach (var f in st.Files) {
            bool on = f.Id == st.Active;
            var name = new TextBlock { Text = f.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = on ? Brushes.White : B("#9d9d9d") };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { name } };
            var t = new Border { Height = 28, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                Background = on ? B("#1e1e1e") : Brushes.Transparent, BorderBrush = on ? B("#2b2b2b") : Brushes.Transparent }.Hand();
            if (on) { var line = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-10, 0, -10, -1) }.Bg("Acc"); t.Child = new Panel { Children = { row, line } }; } else t.Child = row;
            if (st.Files.Count > 1) {
                var x = new TextBlock { Text = "×", FontSize = 14, Opacity = .6, VerticalAlignment = VerticalAlignment.Center, Foreground = name.Foreground }.Hand().Tip("Close");
                x.PointerEntered += (_, _) => x.Opacity = 1; x.PointerExited += (_, _) => x.Opacity = .6;
                x.PointerPressed += (_, e) => { e.Handled = true; CloseFile(f.Id); };
                row.Children.Add(x);
            }
            t.PointerPressed += (_, e) => {
                if (e.ClickCount == 2 && on) { Rename(f, row, name); e.Handled = true; return; }
                if (on) return;
                if (ed != null) File.Code = ed.Text;
                st.Active = f.Id; Save(); remote = runtime = null; Switch();
            };
            tabs.Children.Add(t);
        }
        var add = new Border { Height = 28, Padding = new Thickness(9, 0), CornerRadius = new CornerRadius(7), Child = new TextBlock { Text = "+", FontSize = 16, Foreground = B("#9d9d9d"), VerticalAlignment = VerticalAlignment.Center } }.Hand().Tip("New script");
        add.Click(() => { if (ed != null) File.Code = ed.Text; int id = st.Files.Max(x => x.Id) + 1; st.Files.Add(new FileItem { Id = id, Name = "Script " + id }); st.Active = id; Save(); Switch(); });
        tabs.Children.Add(add);
    }
    static void Switch() {
        DrawTabs();
        if (ed == null) return;
        loading = true; ed.Document = new TextDocument(File.Code); loading = false;
        Relex(); Local(); ClosePop(); RemoteCheckSoon(); ed.Focus();
    }
    static void Rename(FileItem f, StackPanel row, TextBlock name) {
        var box = new TextBox { Text = f.Name, Width = 120, Height = 22, MinHeight = 22, FontSize = 12, Padding = new Thickness(5, 1), Background = B("#252526"), Foreground = Brushes.White };
        box.Bind(TextBox.BorderBrushProperty, U.Res("Acc"));
        int i = row.Children.IndexOf(name); row.Children[i] = box;
        bool done = false;
        void Done(bool keep) { if (done) return; done = true; if (keep) { var v = (box.Text ?? "").Trim(); if (v != "") f.Name = v.Length > 40 ? v[..40] : v; Save(); } DrawTabs(); }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Done(true); if (e.Key == Key.Escape) Done(false); };
        box.LostFocus += (_, _) => Done(true);
        DispatcherTimer.RunOnce(() => { box.Focus(); box.SelectAll(); }, TimeSpan.FromMilliseconds(20));
    }
    static void CloseFile(int id) {
        var f = st.Files.FirstOrDefault(x => x.Id == id); if (f == null) return;
        var code = f.Id == st.Active && ed != null ? ed.Text : f.Code;
        if (code.Trim() != "") {
            // closing a script with code in it needs a second click within 2 s
            if (closeArm != id) { closeArm = id; Toast($"Click × again to close \"{f.Name}\" (its code is deleted)"); DispatcherTimer.RunOnce(() => { if (closeArm == id) closeArm = 0; }, TimeSpan.FromSeconds(2)); return; }
            closeArm = 0;
        }
        if (ed != null && st.Active != id) File.Code = ed.Text;
        st.Files.Remove(f);
        if (st.Active == id) st.Active = st.Files[0].Id;
        Save(); remote = runtime = null; Switch();
    }

    static async void OpenFile() {
        var top = TopLevel.GetTopLevel(ed); if (top == null) return;
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a script", AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Luau script") { Patterns = ["*.lua", "*.luau", "*.txt"] }] });
        if (picked.Count == 0) return;
        try {
            await using var s = await picked[0].OpenReadAsync(); using var r = new StreamReader(s); var code = await r.ReadToEndAsync();
            if (ed != null) File.Code = ed.Text;
            int id = st.Files.Max(x => x.Id) + 1; st.Files.Add(new FileItem { Id = id, Name = Regex.Replace(picked[0].Name, @"\.(lua|luau|txt)$", "", RegexOptions.IgnoreCase), Code = code });
            st.Active = id; Save(); Switch();
        } catch (Exception e) { Toast("Couldn't open it: " + e.Message); }
    }
    static async void SaveFile() {
        var top = TopLevel.GetTopLevel(ed); if (top == null || ed == null) return;
        var f = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save the script", SuggestedFileName = File.Name + ".lua", DefaultExtension = "lua",
            FileTypeChoices = [new FilePickerFileType("Luau script") { Patterns = ["*.lua", "*.luau"] }] });
        if (f == null) return;
        try { await using var s = await f.OpenWriteAsync(); s.SetLength(0); await using var w = new StreamWriter(s); await w.WriteAsync(ed.Text); Toast("Saved " + f.Name); }
        catch (Exception e) { Toast("Couldn't save it: " + e.Message); }
    }

    static bool filling;
    static void FillDevices() {
        if (dev == null || run == null) return;
        filling = true; dev.Items.Clear();
        var list = Devices();
        if (list.Count == 0) { dev.Items.Add(new ComboBoxItem { Content = "No device linked", Tag = 0 }); dev.SelectedIndex = 0; dev.IsEnabled = false; run.Opacity = .4; filling = false; return; }
        dev.IsEnabled = true; run.Opacity = 1;
        var picked = Picked();
        foreach (var d in list) {
            var it = new ComboBoxItem { Content = DevName(d) + (d.Player is { Length: > 0 } and not "?" ? " · @" + d.Player : "") + (d.Executor != "" ? " · " + d.Executor : "") + (d.Active ? " (shown)" : ""), Tag = d.Id, FontSize = 12 };
            dev.Items.Add(it); if (picked != null && d.Id == picked.Id) dev.SelectedItem = it;
        }
        filling = false;
    }
    public static void DevicesChanged() { if (ed != null && !filling) { FillDevices(); Caret(); } }

    /* ---------- problems, colours ---------- */
    static List<Luau.Diag> Diags() {
        var all = new List<Luau.Diag>(local);
        foreach (var d in new[] { remote, runtime }) if (d != null) { all.RemoveAll(x => x.Line == d.Line); all.Insert(0, d); }
        return all;
    }
    static void Relex() { if (ed != null) colors.Set(ed.Text); }
    static void Local() {
        if (ed == null) return;
        local = Luau.Check(ed.Text); Redraw();
    }
    static void Redraw() {
        if (ed == null) return;
        var ds = Diags(); squiggles.Set(ds); ed.TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Selection);
        tProb!.Text = "PROBLEMS" + (ds.Count > 0 ? $" ({ds.Count})" : "");
        PTabColors();
        if (panelTab == "problems") DrawPanel();
        Caret();
    }
    static void PTabColors() {
        bool has = Diags().Any(d => d.Sev == "error");
        tProb!.Foreground = B(panelTab == "problems" ? (has ? "#f48771" : "#e7e7e7") : (has ? "#f14c4c" : "#8b8b8b"));
        tOut!.Foreground = B(panelTab == "output" ? "#e7e7e7" : "#8b8b8b");
        tProb.TextDecorations = panelTab == "problems" ? TextDecorations.Underline : null;
        tOut.TextDecorations = panelTab == "output" ? TextDecorations.Underline : null;
    }

    static void Caret() {
        if (ed == null || status == null) return;
        var c = ed.TextArea.Caret; int sel = ed.SelectionLength;
        var ds = Diags(); int errs = ds.Count(d => d.Sev == "error"); var d = Picked();
        TextBlock S(string t, bool bold = false) => new() { Text = t, FontSize = 11, Foreground = Brushes.White, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
        status.Children.Clear();
        status.Children.Add(S($"Ln {c.Line}, Col {c.Column}" + (sel > 0 ? $" ({sel} selected)" : "")));
        status.Children.Add(S("Luau"));
        status.Children.Add(S(errs > 0 ? $"{errs} problem{(errs > 1 ? "s" : "")}" : "No problems", errs > 0));
        status.Children.Add(S(d != null ? (VerOK(d) ? "Checked by Roblox on " + DevName(d) : "Run the newest bridge on that device for Roblox's checks") : "Link a device to execute"));
        ((Control)status.Children[^1]).Opacity = .85;
    }
    static void DrawPanel() {
        if (plist == null) return;
        PTabColors(); clearB!.IsVisible = panelTab == "output";
        plist.Children.Clear();
        TextBlock M(string t, string c, bool italic = false) => new() { Text = t, FontFamily = Mono, FontSize = 12, LineHeight = 18, Foreground = B(c), FontStyle = italic ? FontStyle.Italic : FontStyle.Normal, TextWrapping = TextWrapping.Wrap };
        if (panelTab == "problems") {
            var ds = Diags();
            if (ds.Count == 0) { plist.Children.Add(new Border { Padding = new Thickness(14, 6), Child = M("No problems found", "#6e7681", true) }); return; }
            foreach (var d in ds) {
                var msg = M(d.Msg, "#cccccc");
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*,Auto") };
                var ic = M(d.Sev == "error" ? "⨯" : "!", d.Sev == "error" ? "#f14c4c" : "#cca700"); var src = M((d.From == "roblox" ? "Roblox" : d.From == "runtime" ? "while running" : "check") + $" · Ln {d.Line}", "#6e7681");
                Grid.SetColumn(msg, 1); Grid.SetColumn(src, 2); src.Margin = new Thickness(8, 0, 0, 0);
                g.Children.Add(ic); g.Children.Add(msg); g.Children.Add(src);
                var r = new Border { Padding = new Thickness(14, 2), Background = Brushes.Transparent, Child = g }.Hand();
                r.PointerEntered += (_, _) => r.Background = B("#2a2d2e"); r.PointerExited += (_, _) => r.Background = Brushes.Transparent;
                int line = d.Line; r.PointerPressed += (_, _) => GoLine(line);
                plist.Children.Add(r);
            }
        } else {
            if (output.Count == 0) { plist.Children.Add(new Border { Padding = new Thickness(14, 6), Child = M("Output from print / warn and errors shows here when you execute", "#6e7681", true) }); return; }
            foreach (var o in output) {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                var m = M(o.Text, o.Kind switch { "warn" => "#cca700", "error" => "#f48771", "info" => "#8b8b8b", "ok" => "#89d185", _ => "#d4d4d4" });
                var t = M(o.Time, "#6e7681"); t.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(m, 1); g.Children.Add(t); g.Children.Add(m);
                var r = new Border { Padding = new Thickness(14, 1), Background = Brushes.Transparent, Child = g };
                if (o.Line > 0) { int line = o.Line; r.Hand(); r.PointerPressed += (_, _) => GoLine(line); }
                plist.Children.Add(r);
            }
            if (plist.Parent is ScrollViewer sv) Dispatcher.UIThread.Post(() => sv.ScrollToEnd(), DispatcherPriority.Background);
        }
    }
    static void GoLine(int n) {
        if (ed == null) return;
        n = Math.Clamp(n, 1, ed.Document.LineCount); var L = ed.Document.GetLineByNumber(n);
        ed.Focus(); ed.Select(L.Offset, L.Length); ed.ScrollToLine(n); Caret();
    }
    static void Log(string kind, string text, int line = 0) {
        output.Add(new Out(kind, text, line, DateTime.Now.ToString("HH:mm:ss")));
        if (output.Count > 800) output.RemoveRange(0, output.Count - 800);
        if (ed != null && panelTab == "output") DrawPanel();
    }

    /* ---------- typing ---------- */
    static void OnInput() {
        if (ed == null) return;
        File.Code = ed.Text; Save(); Relex();
        if (loading) return;
        runtime = null;
        localTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => { localTimer!.Stop(); Local(); });
        localTimer.Stop(); localTimer.Start();
        Redraw(); RemoteCheckSoon();
        Dispatcher.UIThread.Post(() => Suggest(false), DispatcherPriority.Background);
    }
    static string Text => ed!.Text;
    static void Ins(string text) { int a = ed!.SelectionStart, l = ed.SelectionLength; ed.Document.Replace(a, l, text); ed.TextArea.ClearSelection(); ed.CaretOffset = a + text.Length; }
    static void SetSel(int a, int b) { if (a == b) { ed!.TextArea.ClearSelection(); ed.CaretOffset = a; } else ed!.Select(a, b - a); }
    static int LineStart(string v, int at) => at <= 0 ? 0 : v.LastIndexOf('\n', at - 1) + 1;
    static bool NeedsEnd(string line) => Regex.IsMatch(line, @"(\bthen|\bdo|\brepeat|\bfunction\b[^)]*\))\s*(--.*)?$");
    static readonly Dictionary<string, string> Pairs = new() { ["("] = ")", ["["] = "]", ["{"] = "}", ["\""] = "\"", ["'"] = "'" };

    static void OnKey(object? sender, KeyEventArgs e) {
        if (ed == null) return;
        var v = Text; int a = ed.SelectionStart, b = a + ed.SelectionLength;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (pop!.IsVisible) {
            if (e.Key is Key.Down or Key.Up) { e.Handled = true; MovePop(e.Key == Key.Down ? 1 : -1); return; }
            // Tab always takes the suggestion; Enter only once one was picked (arrows / Ctrl+Space),
            // so typing "then" + Enter still starts a new line
            if (e.Key == Key.Tab || (e.Key == Key.Enter && popPicked)) { e.Handled = true; AcceptPop(); return; }
            if (e.Key == Key.Enter) ClosePop();
            if (e.Key == Key.Escape) { e.Handled = true; ClosePop(); return; }
        }
        if ((ctrl && e.Key == Key.Enter) || e.Key == Key.F5) { e.Handled = true; Execute(); return; }
        if (ctrl && e.Key == Key.S) { e.Handled = true; Toast("Saved (scripts save by themselves)"); return; }
        if (ctrl && e.Key == Key.Space) { e.Handled = true; Suggest(true); return; }
        if (ctrl && e.Key is Key.Oem2 or Key.Divide) { e.Handled = true; ToggleComment(); return; }
        if (e.Key == Key.Tab) {
            e.Handled = true;
            if ((a != b && v[a..b].Contains('\n')) || shift) { IndentLines(shift ? -1 : 1); return; }
            Ins("\t"); return;
        }
        if (e.Key == Key.Enter && !ctrl) {
            e.Handled = true;
            int ls = LineStart(v, a); var line = v[ls..a]; var ind = Regex.Match(line, @"^[\t ]*").Value;
            bool opens = Regex.IsMatch(line, @"(\bthen|\bdo|\belse|\brepeat|\bfunction\b[^)]*\)|[{(\[])\s*(--.*)?$") && !Regex.IsMatch(line, @"\bend\b\s*[)}\],]*\s*$");
            char next = a < v.Length ? v[a] : '\0';
            if (opens && next is '}' or ')' or ']' && Regex.IsMatch(line, @"[{(\[]\s*$")) { Ins("\n" + ind + "\t\n" + ind); var p = ed.CaretOffset - ind.Length - 1; SetSel(p, p); return; }
            if (opens && NeedsEnd(line)) {
                // close the block like Studio does, unless the next lines are already inside it (by indentation)
                var rest = v[b..].Split('\n').Skip(1); var nextLine = rest.FirstOrDefault(l => l.Trim() != "") ?? "";
                static int W(string x) => x.Replace("\t", "    ").Length;
                int nextInd = W(Regex.Match(nextLine, @"^[\t ]*").Value), myInd = W(ind);
                bool closed = nextLine.Trim() != "" && (nextInd > myInd || (nextInd == myInd && Regex.IsMatch(nextLine, @"^\s*(end|until|else|elseif)\b")));
                if (!closed) {
                    var word = Regex.IsMatch(line, @"\brepeat\s*$") ? "until " : "end";
                    Ins("\n" + ind + "\t\n" + ind + word); var p = ed.CaretOffset - ind.Length - word.Length - 1; SetSel(p, p); return;
                }
            }
            Ins("\n" + ind + (opens ? "\t" : "")); return;
        }
        if (e.Key == Key.Back && a == b && a > 0 && a < v.Length && Pairs.TryGetValue(v[a - 1].ToString(), out var close) && v[a].ToString() == close) {
            e.Handled = true; ed.Document.Remove(a - 1, 2); SetSel(a - 1, a - 1); return;
        }
    }
    static void OnTextEntering(object? sender, TextInputEventArgs e) {
        if (ed == null || e.Text is not { Length: 1 } k) return;
        var v = Text; int a = ed.SelectionStart, b = a + ed.SelectionLength;
        char after = a < v.Length ? v[a] : '\0';
        if (Pairs.TryGetValue(k, out var close)) {
            if (k is "\"" or "'" && after.ToString() == k && a == b) { e.Handled = true; SetSel(a + 1, a + 1); return; }
            if (a != b) { e.Handled = true; var inner = v[a..b]; Ins(k + inner + close); return; }
            if (after == '\0' || char.IsWhiteSpace(after) || after is ')' or ']' or '}' or ',') {
                if (k is "\"" or "'" && a > 0 && (char.IsLetterOrDigit(v[a - 1]) || v[a - 1] == '_')) return;
                e.Handled = true; Ins(k + close); SetSel(a + 1, a + 1); return;
            }
        }
        if (k is ")" or "]" or "}" && after.ToString() == k && a == b) { e.Handled = true; SetSel(a + 1, a + 1); }
    }
    /// typing "end" / "else" lines up with the block it belongs to
    static void OutdentKeyword() {
        var v = Text; int a = ed!.CaretOffset; int ls = LineStart(v, a); var line = v[ls..a];
        var m = Regex.Match(line, @"^([\t ]+)(end|else|elseif|until)$"); if (!m.Success || (a < v.Length && v[a] != '\n' && v[a] != '\r')) return;
        var prev = v[..ls].Split('\n'); int depth = 0; string? target = null;
        for (int i = prev.Length - 2; i >= 0; i--) {
            var L = prev[i]; if (L.Trim() == "") continue;
            if (Regex.IsMatch(L, @"^\s*(end|until)\b")) depth++;
            bool isElse = Regex.IsMatch(L, @"^\s*(else|elseif)\b");
            if ((NeedsEnd(L) && !Regex.IsMatch(L, @"\bend\b")) || isElse) {
                if (depth == 0) { target = Regex.Match(L, @"^[\t ]*").Value; break; }
                if (!isElse) depth--;
            }
        }
        if (target == null || target == m.Groups[1].Value) return;
        ed.Document.Replace(ls, m.Groups[1].Length, target); SetSel(ls + target.Length + m.Groups[2].Length, ls + target.Length + m.Groups[2].Length);
    }
    static void IndentLines(int dir) {
        var v = Text; int a = LineStart(v, ed!.SelectionStart), b = ed.SelectionStart + ed.SelectionLength; if (b > a && v[b - 1] == '\n') b--;
        var lines = v[a..b].Split('\n');
        var o = string.Join("\n", lines.Select(l => dir > 0 ? "\t" + l : Regex.Replace(l, @"^(\t| {1,4})", "")));
        ed.Document.Replace(a, b - a, o); ed.Select(a, o.Length);
    }
    static void ToggleComment() {
        var v = Text; int a = LineStart(v, ed!.SelectionStart), b = ed.SelectionStart + ed.SelectionLength; int nl = v.IndexOf('\n', b); b = nl < 0 ? v.Length : nl;
        var lines = v[a..b].Split('\n'); bool all = lines.Where(l => l.Trim() != "").All(l => Regex.IsMatch(l, @"^\s*--"));
        var o = string.Join("\n", lines.Select(l => l.Trim() == "" ? l : all ? Regex.Replace(l, @"^(\s*)-- ?", "$1") : Regex.Replace(l, @"^(\s*)", "$1-- ")));
        ed.Document.Replace(a, b - a, o); ed.Select(a, o.Length);
    }

    /* ---------- suggestions ---------- */
    record Item(string T, string K);
    static List<Item> popItems = new(); static int popIndex, popFrom; static bool popPicked;
    static void Suggest(bool force) {
        if (ed == null) return;
        if (ed.SelectionLength > 0) { ClosePop(); return; }
        var v = Text; int a = ed.CaretOffset; var before = v[..a];
        var word = Regex.Match(before, @"([A-Za-z_][A-Za-z0-9_]*)?$").Groups[1].Value;
        var lineText = before[(before.LastIndexOf('\n') + 1)..];
        // inside a comment or a string: only GetService("...") names
        var svc = Regex.Match(lineText, @"GetService\(\s*[""']([A-Za-z]*)$");
        if (!svc.Success && (Regex.Replace(lineText, @"([""'])(?:\\.|(?!\1).)*\1", "").Contains("--") || Regex.IsMatch(lineText, @"([""'])(?:\\.|(?!\1).)*$"))) { ClosePop(); return; }
        int sepAt = before.Length - word.Length - 1; char sep = sepAt >= 0 ? before[sepAt] : '\0';
        List<Item> pool;
        if (svc.Success) pool = Luau.Services.Select(s => new Item(s, "service")).ToList();
        else if (sep == ':') pool = Luau.Methods.Select(s => new Item(s, "method")).ToList();
        else if (sep == '.') {
            var obj = Regex.Match(before, @"([A-Za-z_][A-Za-z0-9_]*)\.[A-Za-z0-9_]*$").Groups[1].Value;
            pool = Luau.Libs.TryGetValue(obj, out var lib) ? lib.Select(s => new Item(s, "function")).ToList() : Luau.Members.Select(s => new Item(s, "property")).ToList();
        } else {
            if (word == "" && !force) { ClosePop(); return; }
            var seen = new HashSet<string>(); pool = new();
            void AddAll(IEnumerable<string> arr, string k) { foreach (var s in arr) if (seen.Add(s)) pool.Add(new Item(s, k)); }
            AddAll(Luau.KwCtrl.Concat(Luau.KwOther), "keyword"); AddAll(Luau.Globals, "global");
            AddAll(Regex.Matches(v, @"[A-Za-z_][A-Za-z0-9_]{2,}").Select(x => x.Value).Where(s => s != word), "name");
        }
        if (!svc.Success && sep != '.' && sep != ':' && (Luau.KwCtrl.Contains(word) || Luau.KwOther.Contains(word))) { ClosePop(); return; } // a finished keyword
        var typed = svc.Success ? svc.Groups[1].Value : word; var lw = typed.ToLowerInvariant();
        var items = pool.Where(p => p.T.ToLowerInvariant().StartsWith(lw) && p.T != typed).ToList();
        if (lw.Length >= 3) items.AddRange(pool.Where(p => !p.T.ToLowerInvariant().StartsWith(lw) && p.T.ToLowerInvariant().Contains(lw)));
        if (items.Count == 0 || (!force && !svc.Success && sep != '.' && sep != ':' && word.Length < 2)) { ClosePop(); return; }
        popItems = items.Take(9).ToList(); popIndex = 0; popFrom = a - typed.Length; popPicked = force;
        DrawPop();
    }
    static void DrawPop() {
        if (ed == null || pop == null || popLayer == null) return;
        var list = new StackPanel();
        for (int i = 0; i < popItems.Count; i++) {
            var p = popItems[i]; int idx = i;
            var kc = p.K switch { "keyword" => "#c586c0", "method" or "function" => "#dcdcaa", "global" or "service" => "#4ec9b0", _ => "#9cdcfe" };
            var badge = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Background = B("#333"), Child = new TextBlock { Text = p.K[..1].ToUpperInvariant(), FontSize = 10, FontWeight = FontWeight.Bold, Foreground = B(kc), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var r = new Border { Padding = new Thickness(8, 3), CornerRadius = new CornerRadius(4), Background = i == popIndex ? B("#04395e") : Brushes.Transparent,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { badge, new TextBlock { Text = p.T, FontFamily = Mono, FontSize = 12, Foreground = i == popIndex ? Brushes.White : B("#ccc"), VerticalAlignment = VerticalAlignment.Center } } } }.Hand();
            r.PointerPressed += (_, e) => { e.Handled = true; popIndex = idx; AcceptPop(); };
            list.Children.Add(r);
        }
        pop.Child = list;
        // under the start of the word
        var tv = ed.TextArea.TextView; var loc = ed.Document.GetLocation(popFrom);
        var vp = tv.GetVisualPosition(new TextViewPosition(loc), VisualYPosition.LineBottom) - tv.ScrollOffset;
        var pt = tv.TranslatePoint(vp, popLayer) ?? new Point();
        Canvas.SetLeft(pop, Math.Max(0, Math.Min(pt.X, popLayer.Bounds.Width - 240))); Canvas.SetTop(pop, pt.Y + 2);
        pop.IsVisible = true;
    }
    static void MovePop(int d) { popIndex = (popIndex + d + popItems.Count) % popItems.Count; popPicked = true; DrawPop(); }
    static void AcceptPop() {
        if (ed == null || popIndex >= popItems.Count) { ClosePop(); return; }
        var p = popItems[popIndex]; int a = ed.CaretOffset; ClosePop();
        ed.Document.Replace(popFrom, a - popFrom, p.T); SetSel(popFrom + p.T.Length, popFrom + p.T.Length);
        ClosePop();
    }
    static void ClosePop() { if (pop != null) pop.IsVisible = false; popItems = new(); }

    /* ---------- checking on the device, executing ---------- */
    static void RemoteCheckSoon() {
        remoteTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(900), DispatcherPriority.Background, (_, _) => {
            remoteTimer!.Stop();
            var d = Picked(); if (d == null || !VerOK(d) || ed == null) return;
            Send(new { type = "check", device = d.Id, source = ed.Text, tag = "chk-" + (++checkSeq) });
        });
        remoteTimer.Stop(); remoteTimer.Start();
    }
    static void Execute() {
        if (ed == null) return;
        var d = Picked();
        if (d == null) { Toast("Link a device first (run the bridge in Roblox)"); return; }
        var errs = Diags().Where(x => x.Sev == "error").ToList();
        if (errs.Count > 0 && errs[0].From != "runtime") { panelTab = "problems"; DrawPanel(); Toast("Fix the problems first (" + errs[0].Msg + ")"); GoLine(errs[0].Line); return; }
        var tag = "run-" + (++runSeq);
        runtime = null; Redraw();
        panelTab = "output";
        // the other picked accounts run it too; their answers are logged with their name
        var others = Targets.Chosen().Skip(1).ToList();
        foreach (var o in others) {
            var t2 = "run-" + (++runSeq); extra[t2] = o.Player is { Length: > 0 } and not "?" ? "@" + o.Player : DevName(o);
            Send(new { type = "execute", device = o.Id, source = ed.Text, tag = t2 });
        }
        Log("info", $"▶ {File.Name} on {DevName(d)}" + (d.Player is { Length: > 0 } and not "?" ? $" (@{d.Player})" : "") + (others.Count > 0 ? $" and {others.Count} more" : ""));
        running?.timer.Dispose();
        bool ok = VerOK(d);
        running = (tag, d.Id, DispatcherTimer.RunOnce(() => {
            if (running?.tag == tag) { Log("error", ok ? "No answer from that device" : "No answer: run the newest bridge on that device (it can execute from the editor from version 1.13)"); running = null; }
        }, TimeSpan.FromSeconds(6)));
        Send(new { type = "execute", device = d.Id, source = ed.Text, tag });
        if (run != null) { run.Opacity = .7; DispatcherTimer.RunOnce(() => { if (run != null) run.Opacity = 1; }, TimeSpan.FromMilliseconds(250)); }
    }
    static int LineOf(string msg) { var m = Regex.Match(msg, @":(\d+):"); return m.Success ? int.Parse(m.Groups[1].Value) : 0; }
    static string CleanErr(string msg) => Regex.Replace(Regex.Replace(msg, @"^Editor:\d+:\s*", ""), @"^\[string ""[^""]*""\]:\d+:\s*", "");
    static Luau.Diag DiagAt(int line, string msg, string from) {
        var code = ed?.Text ?? File.Code; var lines = code.Split('\n'); int s = 0;
        for (int i = 0; i < line - 1 && i < lines.Length; i++) s += lines[i].Length + 1;
        var L = line - 1 < lines.Length ? lines[line - 1] : ""; int ind = Regex.Match(L, @"^[\t ]*").Length;
        return new Luau.Diag(s + ind, s + Math.Max(L.Length, ind + 1), line, msg, "error", from);
    }
    public static void OnMessage(JsonObject m) {
        var type = m.Str("type");
        if (type == "check") {
            var tag = m.Str("tag"); if (!tag.StartsWith("chk-") || tag[4..] != checkSeq.ToString()) return;
            remote = !m.Bool("ok") && m.Str("error") != "" ? DiagAt(m.Long("line") is > 0 and var l ? (int)l : Math.Max(1, LineOf(m.Str("error"))), CleanErr(m.Str("error")), "roblox") : null;
            Redraw(); return;
        }
        if (type == "exec") {
            if (m.Bool("check") || m.Str("tag").StartsWith("rhy-bg-")) return; // (the app's own background runs)
            if (extra.TryGetValue(m.Str("tag"), out var who)) { // another picked account's answer
                if (m.Bool("started")) return;
                if (m.Bool("ok") && m.Bool("done")) Log("ok", $"✓ {who}: finished in {m.Long("ms")} ms");
                else if (!m.Bool("ok")) Log("error", $"{who}: " + CleanErr(m.Str("error")));
                if (m.Bool("done") || !m.Bool("ok")) extra.Remove(m.Str("tag"));
                return;
            }
            bool ours = running?.tag == m.Str("tag");
            if (m.Bool("started")) { if (ours) running!.Value.timer.Dispose(); if (!m.Bool("captured")) Log("info", "(this executor can't send print output back; it still shows in Roblox's console)"); return; }
            if (ours) { running!.Value.timer.Dispose(); if (m.Bool("done") || !m.Bool("ok")) running = null; }
            if (m.Bool("ok") && m.Bool("done")) Log("ok", $"✓ Finished in {m.Long("ms")} ms");
            else if (!m.Bool("ok")) {
                var err = m.Str("error"); int line = m.Long("line") is > 0 and var l ? (int)l : LineOf(err);
                Log("error", (m.Bool("done") ? "Error while running: " : "Error: ") + CleanErr(err) + (line > 0 ? $" (line {line})" : ""), line);
                if (line > 0) { if (m.Bool("done")) runtime = DiagAt(line, CleanErr(err), "runtime"); else remote = DiagAt(line, CleanErr(err), "roblox"); Redraw(); }
            }
            return;
        }
        if (type == "output") Log(m.Str("kind") == "warn" ? "warn" : "print", m.Str("text"));
    }

    /// the UI Builder hands its exported code over (it replaces that UI's earlier export)
    public static void OpenScript(string name, string code) {
        name = name == "" ? "UI" : name.Length > 40 ? name[..40] : name;
        if (ed != null) File.Code = ed.Text;
        var f = st.Files.FirstOrDefault(x => x.Name == name && x.FromBuilder);
        if (f != null) f.Code = code; else { f = new FileItem { Id = st.Files.Max(x => x.Id) + 1, Name = name, Code = code, FromBuilder = true }; st.Files.Add(f); }
        st.Active = f.Id; remote = runtime = null; SaveNow();
    }

    /// opens code as a new tab (decompiled scripts, script hub scripts, remote spy calls)
    public static void OpenCode(string name, string code) {
        name = name == "" ? "Script" : name.Length > 40 ? name[..40] : name;
        if (ed != null) File.Code = ed.Text;
        var f = new FileItem { Id = st.Files.Max(x => x.Id) + 1, Name = name, Code = code };
        st.Files.Add(f); st.Active = f.Id; remote = runtime = null; SaveNow();
    }
    /// a read-only code view with the editor's colours
    public static TextEditor Viewer(string code) {
        var v = new TextEditor {
            FontFamily = Mono, FontSize = 13, Background = B("#1e1e1e"), Foreground = B("#d4d4d4"), ShowLineNumbers = true, LineNumbersForeground = B("#6e7681"), IsReadOnly = true,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(6, 8, 0, 8), WordWrap = false,
        };
        v.Options.EnableHyperlinks = false; v.Options.EnableEmailHyperlinks = false;
        v.TextArea.SelectionBrush = B("#264f78"); v.TextArea.SelectionCornerRadius = 0; v.TextArea.SelectionForeground = null;
        v.TextArea.TextView.Margin = new Thickness(10, 0, 0, 0);
        var c = new Colors(); c.Set(code);
        v.TextArea.TextView.LineTransformers.Add(c);
        v.Document = new TextDocument(code);
        return v;
    }

    /* ---------- VS Code colours ---------- */
    sealed class Colors : DocumentColorizingTransformer {
        record Span(int S, int E, IBrush Fg, bool Italic);
        List<Span> spans = new();
        static readonly IBrush Com = B("#6a9955"), Str = B("#ce9178"), Num = B("#b5cea8"), Ctl = B("#c586c0"), Kw = B("#569cd6"), Fn = B("#dcdcaa"), Prop = B("#9cdcfe"), Glob = B("#4ec9b0"), Op = B("#d4d4d4");
        public void Set(string src) {
            var toks = Luau.Lex(src); var o = new List<Span>(toks.Count);
            var sig = Enumerable.Range(0, toks.Count).Where(i => toks[i].T is not ("ws" or "com")).ToList();
            var pos = new Dictionary<int, int>(); for (int k = 0; k < sig.Count; k++) pos[sig[k]] = k;
            for (int i = 0; i < toks.Count; i++) {
                var t = toks[i]; IBrush? fg = null; bool it = false;
                switch (t.T) {
                    case "com": fg = Com; it = true; break;
                    case "str": fg = Str; break;
                    case "num": fg = Num; break;
                    case "kw": fg = Luau.KwCtrl.Contains(t.V) ? Ctl : Kw; break;
                    case "op": fg = Op; break;
                    case "name": {
                        int k = pos[i]; var prev = k > 0 ? toks[sig[k - 1]] : null; var next = k + 1 < sig.Count ? toks[sig[k + 1]] : null;
                        bool call = next != null && (next.V == "(" || next.T == "str" || next.V == "{");
                        if (prev != null && prev.V is "." or ":") fg = call ? Fn : Prop;
                        else if (Luau.KwSoft.Contains(t.V) && next is { T: "name" }) fg = Kw;
                        else if (call) fg = Fn;
                        else if (Luau.Globals.Contains(t.V) || Luau.Libs.ContainsKey(t.V)) fg = Glob;
                        else fg = Prop;
                        break;
                    }
                }
                if (fg != null) o.Add(new Span(t.S, t.E, fg, it));
            }
            spans = o;
        }
        protected override void ColorizeLine(DocumentLine line) {
            int ls = line.Offset, le = line.EndOffset;
            // first span that could touch this line
            int lo = 0, hi = spans.Count - 1;
            while (lo < hi) { int mid = (lo + hi) / 2; if (spans[mid].E <= ls) lo = mid + 1; else hi = mid; }
            for (int i = lo; i < spans.Count && spans[i].S < le; i++) {
                var s = spans[i]; int a = Math.Max(s.S, ls), b = Math.Min(s.E, le); if (b <= a) continue;
                ChangeLinePart(a, b, el => {
                    el.TextRunProperties.SetForegroundBrush(s.Fg);
                    if (s.Italic) { var tf = el.TextRunProperties.Typeface; el.TextRunProperties.SetTypeface(new Typeface(tf.FontFamily, FontStyle.Italic, tf.Weight)); }
                });
            }
        }
    }

    /// wavy underlines under problems
    sealed class Squiggles : IBackgroundRenderer {
        List<Luau.Diag> ds = new();
        public void Set(List<Luau.Diag> d) => ds = d;
        public KnownLayer Layer => KnownLayer.Selection;
        public void Draw(TextView tv, DrawingContext dc) {
            if (ds.Count == 0 || !tv.VisualLinesValid) return;
            int len = tv.Document.TextLength;
            foreach (var d in ds) {
                int s = Math.Clamp(d.S, 0, len), e = Math.Clamp(d.E, 0, len); if (e <= s) { if (s >= len) continue; e = s + 1; }
                var pen = new Pen(B(d.Sev == "error" ? "#f14c4c" : "#cca700"), 1);
                foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(tv, new TextSegment { StartOffset = s, EndOffset = e })) {
                    var g = new StreamGeometry();
                    using (var c = g.Open()) {
                        double y = r.Bottom - 1, x = r.Left; bool up = true;
                        c.BeginFigure(new Point(x, y), false);
                        while (x < r.Right) { x = Math.Min(x + 2, r.Right); c.LineTo(new Point(x, up ? y - 2 : y)); up = !up; }
                        c.EndFigure(false);
                    }
                    dc.DrawGeometry(null, pen, g);
                }
            }
        }
    }
}
