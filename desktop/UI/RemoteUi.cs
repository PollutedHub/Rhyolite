using System.Text.Json.Nodes;
namespace Rhyolite.UI;

/// The phone app's pages are built here, on the PC, as a small tree of parts (the same look as the app's
/// own U helpers: boxes, text, switches, rows of buttons...). The phone draws them in the app's theme and
/// sends back which action was pressed. Every action has a fixed name (like "kill:1234"), so a tap can't
/// land on something else if the page changed in between.
public static class N {
    static JsonObject O(string t) => new() { ["t"] = t };
    static JsonArray Kids(IEnumerable<JsonNode?> kids) { var a = new JsonArray(); foreach (var k in kids) if (k != null) a.Add(k); return a; }

    public static JsonObject Col(double gap, params JsonNode?[] kids) => Col(gap, (IEnumerable<JsonNode?>)kids);
    public static JsonObject Col(double gap, IEnumerable<JsonNode?> kids) { var o = O("col"); o["g"] = gap; o["k"] = Kids(kids); return o; }
    /// a row: children side by side, centred; one marked Fl() takes the room left
    public static JsonObject Row(double gap, params JsonNode?[] kids) { var o = O("row"); o["g"] = gap; o["k"] = Kids(kids); return o; }
    /// children that wrap onto the next line (chips, seg buttons, cards)
    public static JsonObject Wrap(double gap, IEnumerable<JsonNode?> kids) { var o = O("wrap"); o["g"] = gap; o["k"] = Kids(kids); return o; }
    public static JsonObject Wrap(double gap, params JsonNode?[] kids) => Wrap(gap, (IEnumerable<JsonNode?>)kids);
    /// cards in as many columns as fit, each at least min wide (CardGrid)
    /// cards in columns at least min wide; cols > 0: exactly that many (the phone shrinks them to fit)
    public static JsonObject Grid(double min, double gap, IEnumerable<JsonNode?> kids, int cols = 0) { var o = O("grid"); o["min"] = min; o["g"] = gap; if (cols > 0) o["n"] = cols; o["k"] = Kids(kids); return o; }

    public static JsonObject Box(JsonNode? kid, string bg = "Main", string edge = "Out", double r = 12, double pad = 0, string? act = null, double border = 1) {
        var o = O("box"); o["bg"] = bg; o["ed"] = edge; o["r"] = r; o["p"] = pad; o["bw"] = border; if (kid != null) o["k"] = kid; if (act != null) o["a"] = act; return o;
    }
    public static JsonObject Txt(string? s, double size = 13, double op = 1, bool bold = false, string fg = "Font", bool wrap = false) {
        var o = O("txt"); o["s"] = U.Clean(s); o["z"] = size; if (op != 1) o["o"] = op; if (bold) o["b"] = true; if (fg != "Font") o["c"] = fg; if (wrap) o["w"] = true; return o;
    }
    /// a section heading in capitals, like the app's ("LAUNCHING")
    public static JsonObject Head(string s) { var o = Txt(s.ToUpperInvariant(), 11, .5, true); o["ls"] = .08; return o.M(2, 12, 0, 4); }
    public static JsonObject H(string s) => Txt(s, 14, 1, true).M(0, 10, 0, 2);
    public static JsonObject Ic(string name, double size = 16, string fg = "Acc") { var o = O("ic"); o["n"] = name; o["z"] = size; o["c"] = fg; return o; }
    public static JsonObject Btn(string text, string? act, bool primary = false, bool risky = false, double h = 34, string? icon = null, bool disabled = false) {
        var o = O("btn"); o["s"] = text; if (act != null) o["a"] = act; if (primary) o["pr"] = true; if (risky) o["rk"] = true; o["h"] = h; if (icon != null) o["ic"] = icon; if (disabled) o["dis"] = true; return o;
    }
    /// a small square icon button (the app's IconBtn)
    public static JsonObject IcBtn(string icon, string act, bool risky = false, bool on = false) { var o = O("icb"); o["ic"] = icon; o["a"] = act; if (risky) o["rk"] = true; if (on) o["on"] = true; return o; }
    public static JsonObject Sw(string text, string sub, bool on, string act, bool locked = false) {
        var o = O("sw"); o["s"] = text; if (sub != "") o["sub"] = sub; o["on"] = on; o["a"] = act; if (locked) o["lk"] = true; return o;
    }
    public static JsonObject Seg(IEnumerable<(string id, string label)> opts, string cur, string act) {
        var o = O("seg"); var a = new JsonArray(); foreach (var (id, l) in opts) a.Add(new JsonArray(id, l)); o["o"] = a; o["v"] = cur; o["a"] = act; return o;
    }
    public static JsonObject Num(double v, double min, double max, string act, double w = 80) { var o = O("num"); o["v"] = v; o["min"] = min; o["max"] = max; o["a"] = act; o["w"] = w; return o; }
    /// a text box: act fires as it's typed (and on Enter, with "enter": true)
    public static JsonObject Inp(string v, string hint, string act, bool password = false, bool multi = false, bool mono = false) {
        var o = O("inp"); o["v"] = v; o["h"] = hint; o["a"] = act; if (password) o["pw"] = true; if (multi) o["ml"] = true; if (mono) o["mono"] = true; return o;
    }
    /// a slider that reports when let go; labels (optional) name each step
    public static JsonObject Sl(double v, double min, double max, double step, string act, IEnumerable<string>? labels = null) {
        var o = O("sl"); o["v"] = v; o["min"] = min; o["max"] = max; o["st"] = step; o["a"] = act;
        if (labels != null) { var a = new JsonArray(); foreach (var l in labels) a.Add(l); o["lb"] = a; }
        return o;
    }
    public static JsonObject Av(long userId, double size, double r) { var o = O("av"); o["u"] = userId; o["z"] = size; o["r"] = r; return o; }
    public static JsonObject Img(string url, double size, double r) { var o = O("img"); o["u"] = url; o["z"] = size; o["r"] = r; return o; }
    public static JsonObject Line() => O("line");
    public static JsonObject Space() => O("sp").Fl();
    public static JsonObject Chip(string text, string fg = "Font", string bg = "Main", string edge = "Out") { var o = O("chip"); o["s"] = text; o["c"] = fg; o["bg"] = bg; o["ed"] = edge; return o; }
    /// a dropdown: the phone lists opts, act gets the label picked
    public static JsonObject Menu(string label, string? icon, IEnumerable<string> opts, IEnumerable<string> cur, string act) {
        var o = O("menu"); o["s"] = label; if (icon != null) o["ic"] = icon; o["o"] = new JsonArray(opts.Select(x => (JsonNode)x).ToArray()); o["v"] = new JsonArray(cur.Select(x => (JsonNode)x).ToArray()); o["a"] = act; return o;
    }
    public static JsonObject Prog(double v) { var o = O("prog"); o["v"] = Math.Clamp(v, 0, 1); return o; }
    /// a Roblox window's live picture (tap to open it big with controls)
    public static JsonObject Live(uint pid, double aspect = 16 / 9.0) { var o = O("live"); o["pid"] = pid; o["ar"] = aspect; return o; }
    public static JsonObject ThemeCard(string id, string name, string[] cols, bool on, string act) {
        var o = O("theme"); o["id"] = id; o["s"] = name; o["cols"] = new JsonArray(cols.Select(c => (JsonNode)c).ToArray()); o["on"] = on; o["a"] = act; return o;
    }
    public static JsonObject Swatch(string hex, string label, string act) { var o = O("swatch"); o["hex"] = hex; o["s"] = label; o["a"] = act; return o; }

    public static JsonObject Fl(this JsonObject o) { o["fl"] = 1; return o; }
    public static JsonObject M(this JsonObject o, double l, double t, double r, double b) { o["m"] = new JsonArray(l, t, r, b); return o; }
    public static JsonObject Op(this JsonObject o, double v) { o["op"] = v; return o; }
    public static JsonObject Mono(this JsonObject o) { o["mono"] = true; return o; }
    public static JsonObject Center(this JsonObject o) { o["al"] = "c"; return o; }
    public static JsonObject W(this JsonObject o, double w) { o["wd"] = w; return o; }
    public static JsonObject Hgt(this JsonObject o, double h) { o["ht"] = h; return o; }
}
