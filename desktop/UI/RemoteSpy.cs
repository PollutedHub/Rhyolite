using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Remote Spy (a tab while a bridge is connected): RemoteEvent / RemoteFunction calls going to the server
/// (FireServer / InvokeServer) and coming from it (OnClientEvent / OnClientInvoke), with code to repeat them
public static class RemoteSpy {
    static MainWindow W => MainWindow.I!;
    sealed class Call {
        public string Dir = "", Kind = "", Method = "", Name = "", Path = "", Args = "", Script = "";
        public int Count = 1; public DateTime At = DateTime.Now; public bool Blocked;
        public string Key => Dir + "|" + Path + "|" + Args;
    }
    static readonly List<Call> calls = new();
    static readonly HashSet<string> blocked = new();
    static readonly HashSet<string> hidden = new(); // remotes hidden from the list (still called)
    static bool on, paused;
    static string filter = "all", search = "";
    static Call? selected;
    static Panel? listHost, detailHost; static TextBlock? countText;
    static DispatcherTimer? redraw;
    static bool dirty;

    public static Control Render() {
        if (!on) SetOn(true);
        var sw = new SwitchView { On = on };
        var swRow = U.Box(U.H(8, sw, U.T("Watching", 12)), "Main", "Out", 8, 0); swRow.Padding = new Thickness(10, 0); swRow.Height = 32;
        swRow.Click(() => { SetOn(!on); sw.On = on; }).Tip("Stop or start watching remotes (it changes nothing in the game while off)");
        var pause = Launched.SegButton(paused ? "Resume list" : "Pause list", paused, "Keep watching but stop the list moving", () => { paused = !paused; W.RenderAll(); });
        var clear = Launched.SegButton("Clear", false, "Empty the list", () => { calls.Clear(); selected = null; Draw(); });
        var seg = Launched.Seg([("all", "All", "Both ways"), ("out", "Outgoing", "FireServer / InvokeServer: what this game sends"), ("in", "Incoming", "OnClientEvent / OnClientInvoke: what the server sends")], filter, v => { filter = v; Draw(); });
        var box = new TextBox { Watermark = "Filter by remote name or argument", Text = search, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(8) };
        box.TextChanged += (_, _) => { search = box.Text ?? ""; Draw(); };
        countText = U.T("", 12, .5);
        var head = U.V(10, U.Row(10, U.T("Remote Spy", 20, bold: true), countText, new Panel().Star(), swRow),
            U.Row(10, seg, box.Star(), pause, clear));
        head.Margin = new Thickness(0, 0, 8, 12);
        listHost = new Panel(); detailHost = new Panel();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,12,2*") };
        var lb = U.Box(listHost, "Main", "Out", 12, 6); var db = U.Box(detailHost, "Main", "Out", 12, 12);
        Grid.SetColumn(db, 2); grid.Children.Add(lb); grid.Children.Add(db);
        grid.Margin = new Thickness(0, 0, 8, 12);
        var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(grid);
        redraw ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => { if (dirty && !paused && listHost?.GetVisualRoot() != null) { dirty = false; Draw(); } });
        redraw.Start();
        Draw(); DrawDetail();
        return dock;
    }

    static void SetOn(bool v) {
        on = v;
        W.Send(new JsonObject { ["type"] = "spy", ["on"] = v });
    }
    /// the bridge is gone or a different one is shown: it starts watching again when the tab opens
    public static void Reset() { on = false; }

    static IEnumerable<Call> Shown() => calls.Where(c => (filter == "all" || c.Dir == filter) && !hidden.Contains(c.Path)
        && (search == "" || c.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || c.Args.Contains(search, StringComparison.OrdinalIgnoreCase) || c.Path.Contains(search, StringComparison.OrdinalIgnoreCase)));

    static void Draw() {
        if (listHost == null) return;
        listHost.Children.Clear();
        var shown = Shown().Take(300).ToList();
        if (countText != null) countText.Text = calls.Count == 0 ? "" : calls.Count + " call" + (calls.Count == 1 ? "" : "s");
        var list = new StackPanel { Spacing = 2 };
        if (shown.Count == 0) list.Children.Add(U.V(6, U.T(on ? "Waiting for remotes…" : "Not watching", 14, .7), U.T(on ? "Calls show here as the game makes them. Play a bit, or press a button in game." : "Turn on Watching to see remote calls.", 12, .5, wrap: true)).Margin(8, 8, 8, 8));
        foreach (var c in shown) list.Children.Add(Row(c));
        listHost.Children.Add(U.Scroll(list));
    }

    static Control Row(Call c) {
        bool outgoing = c.Dir == "out";
        var arrow = Icons.Make(outgoing ? "arrow-up-right" : "arrow-down-left", 14, brush: new SolidColorBrush(Color.Parse(outgoing ? "#e5c07b" : "#61afef")));
        var kind = U.Box(U.T(c.Kind == "function" ? "RF" : "RE", 10, bold: true, fg: c.Kind == "function" ? "Acc" : "Font"), "Bg", "Out", 5); kind.Padding = new Thickness(5, 1);
        var name = U.T(c.Name, 13, bold: c == selected); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var args = U.T(c.Args == "" ? "(no arguments)" : c.Args.Replace('\n', ' '), 11, .5); args.TextTrimming = TextTrimming.CharacterEllipsis; args.MaxHeight = 16;
        args.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        var count = c.Count > 1 ? U.Box(U.T("×" + c.Count, 10, bold: true), "Bg", "Out", 99) : null; if (count != null) count.Padding = new Thickness(6, 1);
        var blockedMark = c.Blocked || blocked.Contains(c.Path) ? Icons.Make("ban", 13, "Risky") : null;
        var row = U.Row(8, arrow, kind, U.V(1, name, args).Star(), blockedMark, count, U.T(c.At.ToString("HH:mm:ss"), 10, .35));
        var b = new Border { Child = row, Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(7), Background = Brushes.Transparent };
        if (c == selected) b.Bg("MainHalf");
        b.PointerEntered += (_, _) => { if (c != selected) b.Bg("MainHalf"); };
        b.PointerExited += (_, _) => { if (c != selected) b.Background = Brushes.Transparent; };
        b.PointerPressed += (_, _) => { selected = c; Draw(); DrawDetail(); };
        return b;
    }

    /// Lua that does the call again (or, for incoming ones, what the server sent)
    static string Code(Call c) {
        var args = c.Args;
        if (c.Dir == "out") return c.Method.StartsWith("Invoke", StringComparison.OrdinalIgnoreCase)
            ? $"local result = {c.Path}:InvokeServer({args})\nprint(result)\n"
            : $"{c.Path}:FireServer({args})\n";
        return c.Kind == "function"
            ? $"-- the server asked this client ({c.Path}.OnClientInvoke) with:\n-- {args.Replace("\n", "\n-- ")}\n"
            : $"-- the server sent this to the client; firesignal (if your executor has it) plays it again\nfiresignal({c.Path}.OnClientEvent{(args != "" ? ", " + args : "")})\n";
    }

    static void DrawDetail() {
        if (detailHost == null) return;
        detailHost.Children.Clear();
        if (selected == null) { detailHost.Children.Add(U.V(8, U.T("Pick a call", 14, .7), U.T("Its arguments, where it came from, and code to fire it again show here.", 12, .5, wrap: true))); return; }
        var c = selected;
        var code = Code(c);
        var title = U.V(2, U.T(c.Name, 16, bold: true), U.T((c.Dir == "out" ? "Sent to the server · " : "From the server · ") + c.Method + (c.Count > 1 ? " · " + c.Count + " times" : ""), 12, .55));
        var acts = new WrapPanel();
        void Act(Control x) { x.Margin = new Thickness(0, 0, 8, 8); acts.Children.Add(x); }
        Act(U.Btn("Copy code", () => { _ = W.Clipboard?.SetTextAsync(code); W.Toast("Copied"); }, primary: true, height: 30, icon: "copy"));
        if (c.Dir == "out") Act(U.Btn("Fire again", () => Run(code), height: 30, icon: "play", tip: "Sends the same call again, from your executor"));
        Act(U.Btn("Open in Editor", () => { Editor.OpenCode(c.Name, code); W.S.View = "editor"; W.RenderAll(); }, height: 30, icon: "file-code"));
        Act(U.Btn("Copy path", () => { _ = W.Clipboard?.SetTextAsync(c.Path); W.Toast("Copied the path"); }, height: 30, icon: "link"));
        if (c.Dir == "out") {
            bool isBlocked = blocked.Contains(c.Path);
            Act(U.Btn(isBlocked ? "Unblock" : "Block", () => {
                if (isBlocked) blocked.Remove(c.Path); else blocked.Add(c.Path);
                W.Send(new JsonObject { ["type"] = "spy", ["block"] = c.Path, ["blocked"] = !isBlocked });
                W.Toast(isBlocked ? c.Name + " goes to the server again" : c.Name + " is blocked: the game's calls to it won't reach the server");
                Draw(); DrawDetail();
            }, risky: !isBlocked, height: 30, icon: "ban", tip: "Stops the game's own calls to this remote reaching the server"));
        }
        Act(U.Btn("Hide remote", () => { hidden.Add(c.Path); selected = null; Draw(); DrawDetail(); W.Toast("Hidden " + c.Name + " (clear the list to show it again)"); }, height: 30, icon: "eye-off", tip: "Leave this remote out of the list (handy for ones fired every frame)"));
        static Control Mono(string text) {
            var t = new SelectableTextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono") };
            t.Fg("Font"); return t;
        }
        var col = U.V(10, title, acts, U.T("Remote", 12, .55), Mono(c.Path));
        if (c.Script != "") { col.Children.Add(U.T("Called from", 12, .55)); col.Children.Add(Mono(c.Script)); }
        col.Children.Add(U.T("Arguments", 12, .55));
        col.Children.Add(U.Box(Mono(c.Args == "" ? "(none)" : c.Args), "Bg", "Out", 8, 10));
        col.Children.Add(U.T("Code", 12, .55));
        var view = Editor.Viewer(code); view.ShowLineNumbers = false; view.MinHeight = 60; view.MaxHeight = 260;
        col.Children.Add(new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = view });
        detailHost.Children.Add(U.Scroll(col));
    }

    static void Run(string code) {
        var targets = Targets.Chosen();
        if (targets.Count == 0) { W.Toast("Roblox isn't connected"); return; }
        foreach (var d in targets) W.Send(new JsonObject { ["type"] = "run", ["source"] = code, ["devices"] = new JsonArray(d.Id) });
        W.Toast("Fired");
    }

    public static void OnMessage(JsonObject m) {
        if (m.Str("error") is { Length: > 0 } err) { W.Toast(err); return; }
        if (m["items"] is not JsonArray items) return;
        foreach (var o in items.OfType<JsonObject>()) {
            var c = new Call { Dir = o.Str("dir"), Kind = o.Str("kind"), Method = o.Str("method"), Name = o.Str("name"), Path = o.Str("path"), Args = o.Str("args"), Script = o.Str("script"), Blocked = o.Bool("blocked") };
            // the same call again straight after: counted on the newest row
            if (calls.Count > 0 && calls[0].Key == c.Key) { calls[0].Count++; calls[0].At = DateTime.Now; continue; }
            calls.Insert(0, c);
        }
        if (calls.Count > 600) calls.RemoveRange(600, calls.Count - 600);
        dirty = true;
    }
}
