using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The MCR tab's Controls panel: walk and look buttons, the usual actions, "go to" with saved spots
/// (per server), and your own buttons: a list of commands run one after another, optionally on a loop.
/// Everything here goes to MCR itself (its /move, /look... ), not through the Server / MCR switch.
public static class McrControls {
    static MainWindow W => MainWindow.I!;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");
    static int steps = (int)Math.Clamp(Prefs.Data.Long("mcrSteps", 1), 1, 64);
    static string gx = "", gy = "", gz = "";
    /// the custom button being edited: -1 none, -2 a new one, else its index
    static int editing = -1;
    static Action? redraw;

    public static Control Render(Mcr.Session s, Action again) {
        redraw = again;
        var col = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 6, 0) };
        col.Children.Add(Section("Walk", WalkPad(s)));
        col.Children.Add(Section("Look", LookRow(s)));
        col.Children.Add(Section("Actions", Actions(s)));
        col.Children.Add(Section("Go to", GoTo(s)));
        col.Children.Add(Section("My buttons", MyButtons(s)));
        return new ScrollViewer { Content = col, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
    static Control Section(string title, Control body) {
        var t = U.T(title.ToUpperInvariant(), 11, .5, bold: true); t.LetterSpacing = .8;
        return U.Box(U.V(8, t, body), "Main", "Out", 12, 12);
    }
    static void Run(Mcr.Session s, string cmd) { if (!s.Send(cmd)) W.Toast("Not connected"); }
    static Border Key(string text, Action click, string? icon = null, string? tip = null, double w = 0, bool primary = false) {
        var b = U.Btn(text, click, primary: primary, icon: icon, height: 32, tip: tip);
        if (w > 0) b.Width = w;
        return b;
    }

    /* ---------- walk ---------- */
    /// one block: MCR's own step; more: walk there (relative), which finds a way round things
    static void Walk(Mcr.Session s, string dir) {
        if (steps <= 1 || dir is "up" or "down") { Run(s, "/move " + dir); return; }
        var (x, z) = dir switch { "north" => (0, -steps), "south" => (0, steps), "east" => (steps, 0), _ => (-steps, 0) };
        Run(s, $"/move ~{(x == 0 ? "" : x.ToString())} ~ ~{(z == 0 ? "" : z.ToString())}");
    }
    static Control WalkPad(Mcr.Session s) {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), HorizontalAlignment = HorizontalAlignment.Left };
        void Put(Control c, int r, int col) { c.Margin = new Thickness(2); Grid.SetRow(c, r); Grid.SetColumn(c, col); g.Children.Add(c); }
        Put(Key("N", () => Walk(s, "north"), tip: "North (−Z)", w: 52), 0, 1);
        Put(Key("W", () => Walk(s, "west"), tip: "West (−X)", w: 52), 1, 0);
        Put(Key("", () => Run(s, "/move center"), icon: "crosshair", tip: "Stand in the middle of this block", w: 52), 1, 1);
        Put(Key("E", () => Walk(s, "east"), tip: "East (+X)", w: 52), 1, 2);
        Put(Key("S", () => Walk(s, "south"), tip: "South (+Z)", w: 52), 2, 1);
        var count = new TextBox { Text = steps.ToString(), Width = 54, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        count.LostFocus += (_, _) => { steps = int.TryParse(count.Text, out var n) ? Math.Clamp(n, 1, 64) : 1; count.Text = steps.ToString(); Prefs.Set("mcrSteps", steps); };
        var side = U.V(4,
            Key("Up", () => Walk(s, "up"), icon: "arrow-up", tip: "Step up a block", w: 92),
            Key("Down", () => Walk(s, "down"), icon: "arrow-down", tip: "Step down a block", w: 92),
            U.H(6, U.T("Blocks", 12, .6), count));
        side.Margin = new Thickness(0, 2, 0, 0);
        return U.V(8, U.Row(12, g, side.Star()),
            U.T("North is −Z, east is +X. Over 1 block it walks there and goes round things in the way.", 11, .45, wrap: true));
    }

    /* ---------- look ---------- */
    static Control LookRow(Mcr.Session s) {
        var w = new WrapPanel();
        foreach (var (label, dir) in new[] { ("N", "north"), ("E", "east"), ("S", "south"), ("W", "west"), ("Up", "up"), ("Down", "down") }) {
            var d = dir; var b = Key(label, () => Run(s, "/look " + d), tip: "Look " + d, w: label.Length == 1 ? 40 : 0);
            b.Margin = new Thickness(0, 0, 4, 4); w.Children.Add(b);
        }
        return w;
    }

    /* ---------- actions ---------- */
    static Control Actions(Mcr.Session s) {
        var w = new WrapPanel();
        foreach (var (label, cmd, icon, tip) in new[] {
            ("Sneak", "/sneak", "chevrons-down", "Start or stop sneaking"),
            ("Swing", "/animation", "hand", "Swing your arm"),
            ("Use item", "/useitem", "mouse-pointer-click", "Use the item in your hand"),
            ("Respawn", "/respawn", "heart", "Respawn after dying"),
            ("Where am I", "/move get", "map-pin", "Your position"),
            ("Inventory", "/inventory player list", "backpack", "What you're carrying"),
            ("Nearby", "/entity", "users", "Players and mobs near you") }) {
            var c = cmd; var b = Key(label, () => Run(s, c), icon: icon, tip: tip);
            b.Margin = new Thickness(0, 0, 4, 4); w.Children.Add(b);
        }
        return w;
    }

    /* ---------- go to, and saved spots (per server) ---------- */
    static string SpotKey(Mcr.Session s) => "mcrSpots:" + s.Server.ToLowerInvariant();
    static JsonArray Spots(Mcr.Session s) { try { return JsonNode.Parse(Prefs.Get(SpotKey(s), "[]")) as JsonArray ?? new(); } catch { return new(); } }
    static Control GoTo(Mcr.Session s) {
        TextBox Coord(string v, string hint, Action<string> set) {
            var t = new TextBox { Text = v, Watermark = hint, Width = 66, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = Mono };
            t.TextChanged += (_, _) => set(t.Text ?? ""); return t;
        }
        var x = Coord(gx, "X", v => gx = v); var y = Coord(gy, "Y", v => gy = v); var z = Coord(gz, "Z", v => gz = v);
        bool Ok() => new[] { gx, gy, gz }.All(c => System.Text.RegularExpressions.Regex.IsMatch(c.Trim(), @"^~?-?\d*(\.\d+)?$") && c.Trim() != "");
        void Go() { if (!Ok()) { W.Toast("Type X, Y and Z (numbers, or ~ for where you are)"); return; } Run(s, $"/move {gx.Trim()} {gy.Trim()} {gz.Trim()}"); }
        var name = new TextBox { Watermark = "Name this spot", Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
        void Save() {
            if (!Ok()) { W.Toast("Type X, Y and Z first"); return; }
            var n = (name.Text ?? "").Trim(); if (n == "") n = $"{gx} {gy} {gz}";
            var a = Spots(s);
            a.Add(new JsonObject { ["name"] = n, ["x"] = gx.Trim(), ["y"] = gy.Trim(), ["z"] = gz.Trim() });
            Prefs.Set(SpotKey(s), a.ToJsonString()); redraw?.Invoke();
        }
        var list = new WrapPanel();
        var spots = Spots(s);
        for (int i = 0; i < spots.Count; i++) {
            if (spots[i] is not JsonObject o) continue;
            int idx = i; string sx = o.Str("x"), sy = o.Str("y"), sz = o.Str("z");
            var b = Key(o.Str("name"), () => Run(s, $"/move {sx} {sy} {sz}"), icon: "map-pin", tip: $"Walk to {sx} {sy} {sz} · right-click to remove");
            b.RightClick(() => { var a = Spots(s); if (idx < a.Count) a.RemoveAt(idx); Prefs.Set(SpotKey(s), a.ToJsonString()); redraw?.Invoke(); });
            b.Margin = new Thickness(0, 0, 4, 4); list.Children.Add(b);
        }
        return U.V(8,
            U.H(4, x, y, z, Key("Go", Go, icon: "navigation", primary: true)),
            U.Row(6, name.Star(), Key("Save", Save, icon: "bookmark", tip: "Keep it as a button (for this server)")),
            list.Children.Count > 0 ? list : U.T("Saved spots show here. Right-click one to remove it.", 11, .45, wrap: true));
    }

    /* ---------- my buttons ---------- */
    static JsonArray Macros() { try { return JsonNode.Parse(Prefs.Get("mcrMacros", "[]")) as JsonArray ?? new(); } catch { return new(); } }
    static void SaveMacros(JsonArray a) => Prefs.Set("mcrMacros", a.ToJsonString());
    static Control MyButtons(Mcr.Session s) {
        var col = new StackPanel { Spacing = 8 };
        var macros = Macros();
        if (s.Macro != "")
            col.Children.Add(U.Box(U.Row(8, U.T("Running: " + s.Macro, 12, bold: true).Star(), Key("Stop", () => s.StopMacro(), icon: "square", primary: true)), "Bg", "Acc", 10, 8));
        var wrap = new WrapPanel();
        for (int i = 0; i < macros.Count; i++) {
            if (macros[i] is not JsonObject m) continue;
            int idx = i; var name = m.Str("name");
            var lines = m.Str("lines").Split('\n'); var delay = (int)m.Long("delay", 600); var loop = m.Bool("loop");
            var b = Key(name, () => { if (!s.Running) { W.Toast("Not connected"); return; } s.RunMacro(name, lines, delay, loop); },
                icon: loop ? "repeat" : "play", tip: "Run it · right-click to change it", primary: s.Macro == name);
            b.RightClick(() => { editing = idx; redraw?.Invoke(); });
            b.Margin = new Thickness(0, 0, 4, 4); wrap.Children.Add(b);
        }
        var add = Key("New button", () => { editing = -2; redraw?.Invoke(); }, icon: "plus");
        add.Margin = new Thickness(0, 0, 4, 4); wrap.Children.Add(add);
        col.Children.Add(wrap);
        if (editing != -1) col.Children.Add(Editor(macros));
        else col.Children.Add(U.T("Make a button out of commands, like a route to walk. Right-click one to change it.", 11, .45, wrap: true));
        return col;
    }
    static Control Editor(JsonArray macros) {
        var m = editing >= 0 && editing < macros.Count ? macros[editing] as JsonObject : null;
        var name = new TextBox { Text = m?.Str("name") ?? "", Watermark = "Button name", Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
        var lines = new TextBox {
            Text = m?.Str("lines") ?? "/move ~5 ~ ~\nwait 1\n/move ~-5 ~ ~", AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            Height = 130, FontFamily = Mono, FontSize = 12,
        };
        var delay = new TextBox { Text = (m?.Long("delay", 600) ?? 600).ToString(), Width = 70, Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
        var loopSw = new SwitchView { On = m?.Bool("loop") ?? false };
        var loopRow = new Border { Child = U.H(8, loopSw, U.T("Loop until I press Stop", 12)), Background = Brushes.Transparent }.Click(() => loopSw.On = !loopSw.On);
        void Save() {
            var n = (name.Text ?? "").Trim(); if (n == "") { W.Toast("Give the button a name"); return; }
            var o = new JsonObject { ["name"] = n, ["lines"] = (lines.Text ?? "").Replace("\r", ""), ["delay"] = int.TryParse(delay.Text, out var d) ? Math.Clamp(d, 50, 600000) : 600, ["loop"] = loopSw.On };
            var a = Macros();
            if (editing >= 0 && editing < a.Count) a[editing] = o; else a.Add(o);
            SaveMacros(a); editing = -1; redraw?.Invoke();
        }
        void Delete() { var a = Macros(); if (editing >= 0 && editing < a.Count) a.RemoveAt(editing); SaveMacros(a); editing = -1; redraw?.Invoke(); }
        return U.Box(U.V(8,
            U.T(m == null ? "New button" : "Change button", 13, bold: true),
            name,
            U.T("One command per line. MCR's own commands (/move, /look...) run in MCR; others go to the server (start with // to always send to the server). wait 2 pauses 2 seconds. Lines starting with # are skipped.", 11, .5, wrap: true),
            lines,
            U.H(8, U.T("Gap between lines (ms)", 12, .6), delay),
            loopRow,
            U.H(6, Key("Save", Save, icon: "check", primary: true), Key("Cancel", () => { editing = -1; redraw?.Invoke(); }),
                m != null ? U.Btn("Delete", Delete, risky: true, icon: "trash-2", height: 32) : null)), "Bg", "Acc", 10, 10);
    }
}
