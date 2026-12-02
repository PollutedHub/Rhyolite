using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// UI Builder layouts (same JSON as the web version: {lib, win, tabs:[{boxes:[{items}]}]}) and the code exporters
/// for Rhyolite, Obsidian, LinoriaLib, Rayfield, Fluent and Kavo.
public static class UiBuild {
    public record Kind(string Name, string Icon);
    public static readonly (string Id, Kind K)[] Kinds = [
        ("toggle", new("Toggle", "toggle-right")), ("checkbox", new("Checkbox", "square-check")), ("button", new("Button", "mouse-pointer-click")),
        ("slider", new("Slider", "sliders-horizontal")), ("input", new("Input", "text-cursor-input")), ("dropdown", new("Dropdown", "chevrons-up-down")),
        ("label", new("Label", "type")), ("divider", new("Divider", "minus")), ("keybind", new("Keybind", "keyboard")), ("color", new("Colour picker", "palette")),
    ];
    public static Kind KindOf(string t) => Kinds.FirstOrDefault(k => k.Id == t).K ?? new(t, "square");
    public static readonly HashSet<string> HasFlag = new() { "toggle", "checkbox", "slider", "input", "dropdown", "keybind", "color" };
    public static readonly HashSet<string> HasTip = new() { "toggle", "checkbox", "button", "slider", "input", "dropdown" };
    public record Target(string Id, string Name, string Lang, string Ext);
    public static readonly Target[] Targets = [new("rhyolite", "Rhyolite", "Lua", "lua"), new("obsidian", "Obsidian", "Lua", "lua"), new("linoria", "LinoriaLib", "Lua", "lua"),
        new("rayfield", "Rayfield", "Lua", "lua"), new("fluent", "Fluent", "Lua", "lua"), new("kavo", "Kavo", "Lua", "lua"), new("json", "Layout", "JSON", "json")];
    public static readonly Dictionary<string, string> Notes = new() {
        ["linoria"] = "LinoriaLib has no checkboxes or tab icons: checkboxes become toggles.",
        ["rayfield"] = "Rayfield has one column: right groupboxes come after the left ones. No tooltips.",
        ["fluent"] = "Fluent has one column and no dividers: labels become paragraphs.",
        ["kavo"] = "Kavo has no default values, dividers or mouse keybinds.",
        ["json"] = "Import this in the UI Builder to keep editing.",
    };
    static readonly HashSet<string> LuaKw = new("and break do else elseif end false for function goto if in local nil not or repeat return then true until while continue".Split(' '));

    /* ---------- the layout ---------- */
    public static int Uid = 1;
    public static int Nid() => Uid++;
    public static JsonObject Defaults(string t) => t switch {
        "toggle" or "checkbox" => new() { ["text"] = KindOf(t).Name, ["def"] = false },
        "button" => new() { ["text"] = "Button" },
        "slider" => new() { ["text"] = "Slider", ["def"] = 50, ["min"] = 0, ["max"] = 100, ["round"] = 0, ["suffix"] = "" },
        "input" => new() { ["text"] = "Input", ["def"] = "", ["ph"] = "Type here" },
        "dropdown" => new() { ["text"] = "Dropdown", ["values"] = new JsonArray("Option 1", "Option 2", "Option 3"), ["def"] = "Option 1", ["multi"] = false },
        "label" => new() { ["text"] = "Label" },
        "keybind" => new() { ["text"] = "Keybind", ["key"] = "F", ["mode"] = "Toggle" },
        "color" => new() { ["text"] = "Colour", ["color"] = "#7d55ff" },
        _ => new(),
    };
    public static JsonObject NewItem(string t, JsonObject st) {
        var it = new JsonObject { ["id"] = Nid(), ["t"] = t };
        foreach (var (k, v) in Defaults(t)) it[k] = v?.DeepClone();
        if (HasFlag.Contains(t)) it["flag"] = UniqueFlag(Ident(it.Str("text")), st);
        return it;
    }
    public static JsonObject NewBox(string side) => new() { ["id"] = Nid(), ["name"] = "Groupbox", ["icon"] = "boxes", ["side"] = side, ["items"] = new JsonArray() };
    public static JsonObject Fresh() {
        Uid = 1;
        var tab = new JsonObject { ["id"] = Nid(), ["name"] = "Main", ["icon"] = "house", ["boxes"] = new JsonArray() };
        var box = NewBox("left"); var box2 = NewBox("right");
        tab.Arr("boxes").Add(box); tab.Arr("boxes").Add(box2);
        var s = new JsonObject { ["lib"] = "rhyolite", ["win"] = new JsonObject { ["title"] = "My Script", ["footer"] = "version 1.0", ["icon"] = "", ["settings"] = true, ["folder"] = "MyScriptHub" },
            ["tabs"] = new JsonArray(tab), ["tab"] = tab.Long("id"), ["sel"] = null };
        foreach (var t in new[] { "toggle", "slider", "button" }) box.Arr("items").Add(NewItem(t, s));
        foreach (var t in new[] { "dropdown", "keybind" }) box2.Arr("items").Add(NewItem(t, s));
        return s;
    }
    public static bool Valid(JsonObject? j) => j != null && j["tabs"] is JsonArray { Count: > 0 } tabs && j["win"] is JsonObject
        && tabs.All(t => t is JsonObject to && to["boxes"] is JsonArray bs && bs.All(b => b is JsonObject bo && bo["items"] is JsonArray));
    public static int MaxId(JsonObject j) {
        long m = 0;
        foreach (var t in Tabs(j)) { m = Math.Max(m, t.Long("id")); foreach (var b in Boxes(t)) { m = Math.Max(m, b.Long("id")); foreach (var i in Items(b)) m = Math.Max(m, i.Long("id")); } }
        return (int)m;
    }
    public static IEnumerable<JsonObject> Tabs(JsonObject st) => st.Arr("tabs").OfType<JsonObject>();
    public static IEnumerable<JsonObject> Boxes(JsonObject t) => t.Arr("boxes").OfType<JsonObject>();
    public static IEnumerable<JsonObject> Items(JsonObject b) => b.Arr("items").OfType<JsonObject>();
    public static IEnumerable<JsonObject> AllItems(JsonObject st) => Tabs(st).SelectMany(Boxes).SelectMany(Items);
    public static bool Right(JsonObject b) => b.Str("side") == "right";

    public static string Ident(string? s, string fallback = "Element") {
        var words = Regex.Replace(s ?? "", "[^A-Za-z0-9 _]", " ").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var v = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        if (v == "") v = fallback;
        if (char.IsAsciiDigit(v[0])) v = "_" + v;
        return LuaKw.Contains(v) ? v + "_" : v;
    }
    public static string UniqueFlag(string b, JsonObject st, JsonObject? skip = null) {
        var used = AllItems(st).Where(i => i != skip && i.Str("flag") != "").Select(i => i.Str("flag")).ToHashSet();
        string f = b; int n = 2; while (used.Contains(f)) f = b + n++;
        return f;
    }
    public static List<string> Strings(JsonNode? n) => n is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : x?.ToJsonString() ?? "").ToList()
        : n is JsonValue jv && jv.TryGetValue<string>(out var one) && one != "" ? [one] : [];
    public static string DefaultCb(JsonObject it) => it.Str("t") == "button" ? $"print({Q(it.Str("text") + " pressed")})" : $"print({Q((it.Str("text") is { Length: > 0 } t ? t : KindOf(it.Str("t")).Name) + ":")}, Value)";

    /* ---------- export ---------- */
    public static string Q(string? s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"";
    static bool Plain(string s) => Regex.IsMatch(s, "^[A-Za-z_][A-Za-z0-9_]*$") && !LuaKw.Contains(s);
    static string KeyOf(string s) => Plain(s) ? s : "[" + Q(s) + "]";
    static string Index(string tbl, string s) => Plain(s) ? tbl + "." + s : tbl + "[" + Q(s) + "]";
    static string N(JsonNode? v) => N(new JsonObject { ["v"] = v?.DeepClone() }.Num("v"));
    static string N(double x) => double.IsFinite(x) ? x.ToString("R", CultureInfo.InvariantCulture) : "0";
    static string Rgb(string? hex) { int v = 0; try { v = Convert.ToInt32((hex ?? "#ffffff").TrimStart('#'), 16); } catch { } return $"Color3.fromRGB({v >> 16 & 255}, {v >> 8 & 255}, {v & 255})"; }
    static string LuaList(IEnumerable<string> arr) => "{ " + string.Join(", ", arr.Select(Q)) + " }";
    static string CbBody(JsonObject it) => (it["cb"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : DefaultCb(it)).TrimEnd();
    static string Fn(JsonObject it, string args, string ind) {
        var body = CbBody(it);
        if (body.Trim() == "") return $"function({args}) end";
        return $"function({args})\n" + string.Join("\n", body.Split('\n').Select(l => ind + "\t" + l)) + $"\n{ind}end";
    }
    static (string, string?)? P(string k, string? v) => (k, v);
    /// a Lua table literal spread over lines (null values are skipped)
    static string Tbl(string ind, params (string k, string? v)?[] pairs) {
        var ps = pairs.Where(p => p != null && p.Value.v != null).Select(p => p!.Value);
        return "{\n" + string.Join("\n", ps.Select(p => $"{ind}\t{p.k} = {p.v},")) + $"\n{ind}}}";
    }
    static (Dictionary<long, string> tab, Dictionary<long, string> box) Names(JsonObject st) {
        // unique Lua variable names for tabs and groupboxes
        var used = new HashSet<string> { "Library", "Window", "Tabs", "Options", "Toggles", "ThemeManager", "SaveManager", "InterfaceManager", "Rayfield", "Fluent", "MenuGroup" };
        string Pick(string b) { string v = b; int i = 2; while (used.Contains(v)) v = b + i++; used.Add(v); return v; }
        var tab = new Dictionary<long, string>(); var box = new Dictionary<long, string>();
        foreach (var t in Tabs(st)) {
            tab[t.Long("id")] = Pick(Ident(t.Str("name"), "Tab") + "Tab");
            int l = 0, r = 0;
            foreach (var b in Boxes(t)) box[b.Long("id")] = Pick(Ident(t.Str("name"), "Tab") + (Right(b) ? "Right" + ++r : "Left" + ++l));
        }
        return (tab, box);
    }
    static IEnumerable<JsonObject> Ordered(JsonObject t) => Boxes(t).Where(b => !Right(b)).Concat(Boxes(t).Where(Right));
    static string SettingsKey(JsonObject st) { string k = "UI Settings"; int i = 2; while (Tabs(st).Any(t => t.Str("name") == k)) k = "UI Settings " + i++; return k; }
    static string Folder(JsonObject st) { var f = st.Obj("win").Str("folder", "MyScriptHub").Trim(); return f == "" ? "MyScriptHub" : f; }
    static string B(bool v) => v ? "true" : "false";

    static string ExportObsidian(JsonObject st, string lib) {
        bool lin = lib == "linoria"; var w = st.Obj("win");
        var repo = lib switch { "rhyolite" => "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/", "obsidian" => "https://raw.githubusercontent.com/deividcomsono/Obsidian/main/", _ => "https://raw.githubusercontent.com/mstudio45/LinoriaLib/main/" };
        var o = new List<string> { $"local repo = {Q(repo)}", "local Library = loadstring(game:HttpGet(repo .. \"Library.lua\"))()" };
        bool settings = w.Bool("settings");
        if (settings) o.AddRange(["local ThemeManager = loadstring(game:HttpGet(repo .. \"addons/ThemeManager.lua\"))()", "local SaveManager = loadstring(game:HttpGet(repo .. \"addons/SaveManager.lua\"))()"]);
        o.AddRange(["", "local Options = Library.Options", "local Toggles = Library.Toggles", ""]);
        var win = lin
            ? Tbl("", P("Title", Q(w.Str("title"))), P("Center", "true"), P("AutoShow", "true"), P("Resizable", "true"), P("ShowCustomCursor", "true"), P("NotifySide", "\"Right\""))
            : Tbl("", P("Title", Q(w.Str("title"))), P("Footer", Q(w.Str("footer"))), w.Str("icon") != "" ? P("Icon", N(w["icon"])) : null, P("NotifySide", "\"Right\""), P("ShowCustomCursor", "true"));
        o.Add("local Window = Library:CreateWindow(" + win + ")"); o.Add("");
        var nm = Names(st); var sk = SettingsKey(st);
        o.Add("local Tabs = {");
        foreach (var t in Tabs(st)) o.Add($"\t{KeyOf(t.Str("name"))} = Window:AddTab({Q(t.Str("name"))}{(!lin && t.Str("icon") != "" ? ", " + Q(t.Str("icon")) : "")}),");
        if (settings) o.Add($"\t{KeyOf(sk)} = Window:AddTab({Q(sk)}{(lin ? "" : ", \"settings\"")}),");
        o.Add("}");
        foreach (var t in Tabs(st)) {
            var T = Index("Tabs", t.Str("name"));
            foreach (var b in Ordered(t)) {
                var Bx = nm.box[b.Long("id")];
                o.Add(""); o.Add($"local {Bx} = {T}:Add{(Right(b) ? "Right" : "Left")}Groupbox({Q(b.Str("name"))}{(!lin && b.Str("icon") != "" ? ", " + Q(b.Str("icon")) : "")})");
                foreach (var it in Items(b)) o.Add(ObsItem(it, Bx, lin));
            }
        }
        if (settings) {
            var S = Index("Tabs", sk);
            o.AddRange(["", $"local MenuGroup = {S}:AddLeftGroupbox(\"Menu\"{(lin ? "" : ", \"wrench\"")})",
                "MenuGroup:AddToggle(\"KeybindMenuOpen\", {", "\tDefault = Library.KeybindFrame.Visible,", "\tText = \"Open Keybind Menu\",", "\tCallback = function(Value)", "\t\tLibrary.KeybindFrame.Visible = Value", "\tend,", "})",
                "MenuGroup:AddLabel(\"Menu bind\"):AddKeyPicker(\"MenuKeybind\", { Default = \"RightShift\", NoUI = true, Text = \"Menu keybind\" })",
                "MenuGroup:AddButton(\"Unload\", function()", "\tLibrary:Unload()", "end)", "",
                "Library.ToggleKeybind = Options.MenuKeybind", "",
                "ThemeManager:SetLibrary(Library)", "SaveManager:SetLibrary(Library)", "SaveManager:IgnoreThemeSettings()", "SaveManager:SetIgnoreIndexes({ \"MenuKeybind\" })",
                $"ThemeManager:SetFolder({Q(Folder(st))})", $"SaveManager:SetFolder({Q(Folder(st) + "/game")})",
                $"SaveManager:BuildConfigSection({S})", $"ThemeManager:ApplyToTab({S})", "SaveManager:LoadAutoloadConfig()"]);
        }
        return string.Join("\n", o) + "\n";
    }
    static string ObsItem(JsonObject it, string Bx, bool lin) {
        string? tip = it.Str("tip") != "" ? Q(it.Str("tip")) : null; var t = it.Str("t");
        switch (t) {
            case "toggle": case "checkbox":
                return $"{Bx}:Add{(t == "checkbox" && !lin ? "Checkbox" : "Toggle")}({Q(it.Str("flag"))}, " + Tbl("", P("Text", Q(it.Str("text"))), P("Default", B(it.Bool("def"))), P("Tooltip", tip), it.Bool("risky") ? P("Risky", "true") : null, P("Callback", Fn(it, "Value", "\t"))) + ")";
            case "button":
                return $"{Bx}:AddButton(" + Tbl("", P("Text", Q(it.Str("text"))), P("Func", Fn(it, "", "\t")), P("DoubleClick", B(it.Bool("dbl"))), P("Tooltip", tip), it.Bool("risky") && !lin ? P("Risky", "true") : null) + ")";
            case "slider":
                return $"{Bx}:AddSlider({Q(it.Str("flag"))}, " + Tbl("", P("Text", Q(it.Str("text"))), P("Default", N(it["def"])), P("Min", N(it["min"])), P("Max", N(it["max"])), P("Rounding", N(it["round"])), P("Compact", "false"),
                    it.Str("suffix") != "" ? P("Suffix", Q(it.Str("suffix"))) : null, P("Tooltip", tip), P("Callback", Fn(it, "Value", "\t"))) + ")";
            case "input":
                return $"{Bx}:AddInput({Q(it.Str("flag"))}, " + Tbl("", P("Text", Q(it.Str("text"))), P("Default", Q(it.Str("def"))), P("Numeric", B(it.Bool("num"))), P("Finished", B(it.Bool("fin"))), P("ClearTextOnFocus", "false"), P("Placeholder", Q(it.Str("ph"))), P("Tooltip", tip), P("Callback", Fn(it, "Value", "\t"))) + ")";
            case "dropdown": {
                bool multi = it.Bool("multi"); var def = Strings(it["def"]);
                var s = $"{Bx}:AddDropdown({Q(it.Str("flag"))}, " + Tbl("", P("Values", LuaList(Strings(it["values"]))), !multi && def.Count > 0 ? P("Default", Q(def[0])) : null, P("Multi", B(multi)), P("Text", Q(it.Str("text"))), P("Tooltip", tip), P("Callback", Fn(it, "Value", "\t"))) + ")";
                if (multi && def.Count > 0) s += $"\n{Index("Options", it.Str("flag"))}:SetValue({{ {string.Join(", ", def.Select(v => "[" + Q(v) + "] = true"))} }})";
                return s;
            }
            case "label": return $"{Bx}:AddLabel({Q(it.Str("text"))}{(it.Bool("wrap") ? ", true" : "")})";
            case "divider": return $"{Bx}:AddDivider()";
            case "keybind":
                return $"{Bx}:AddLabel({Q(it.Str("text"))}):AddKeyPicker({Q(it.Str("flag"))}, " + Tbl("", P("Default", Q(it.Str("key", "None") is { Length: > 0 } k ? k : "None")), P("Mode", Q(it.Str("mode", "Toggle") is { Length: > 0 } m ? m : "Toggle")), P("Text", Q(it.Str("text"))), P("NoUI", "false"), P("Callback", Fn(it, "Value", "\t"))) + ")";
            case "color":
                return $"{Bx}:AddLabel({Q(it.Str("text"))}):AddColorPicker({Q(it.Str("flag"))}, " + Tbl("", P("Default", Rgb(it.Str("color"))), P("Title", Q(it.Str("text"))), P("Callback", Fn(it, "Value", "\t"))) + ")";
        }
        return "";
    }

    static string ExportRayfield(JsonObject st) {
        var w = st.Obj("win"); bool settings = w.Bool("settings");
        var o = new List<string> { "local Rayfield = loadstring(game:HttpGet(\"https://sirius.menu/rayfield\"))()", "" };
        o.Add("local Window = Rayfield:CreateWindow(" + Tbl("", P("Name", Q(w.Str("title"))), P("Icon", "0"), P("LoadingTitle", Q(w.Str("title"))), P("LoadingSubtitle", Q(w.Str("footer"))), P("Theme", "\"Default\""), P("ToggleUIKeybind", "\"K\""),
            P("ConfigurationSaving", $"{{ Enabled = {B(settings)}, FolderName = {Q(Folder(st))}, FileName = \"Config\" }}"), P("KeySystem", "false")) + ")");
        var nm = Names(st);
        static string Key(string k) => k == "" || k == "None" || k.StartsWith("MB") ? "Q" : k;
        foreach (var t in Tabs(st)) {
            var T = nm.tab[t.Long("id")];
            o.Add(""); o.Add($"local {T} = Window:CreateTab({Q(t.Str("name"))}, {(t.Str("icon") != "" ? Q(t.Str("icon")) : "0")})");
            foreach (var b in Ordered(t)) {
                o.Add(""); o.Add($"{T}:CreateSection({Q(b.Str("name"))})");
                foreach (var it in Items(b)) {
                    var flag = it.Str("flag") != "" ? P("Flag", Q(it.Str("flag"))) : null;
                    switch (it.Str("t")) {
                        case "toggle": case "checkbox": o.Add($"{T}:CreateToggle(" + Tbl("", P("Name", Q(it.Str("text"))), P("CurrentValue", B(it.Bool("def"))), flag, P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "button": o.Add($"{T}:CreateButton(" + Tbl("", P("Name", Q(it.Str("text"))), P("Callback", Fn(it, "", "\t"))) + ")"); break;
                        case "slider": o.Add($"{T}:CreateSlider(" + Tbl("", P("Name", Q(it.Str("text"))), P("Range", $"{{ {N(it["min"])}, {N(it["max"])} }}"), P("Increment", N(Math.Pow(10, -it.Num("round")))), P("Suffix", Q(it.Str("suffix"))), P("CurrentValue", N(it["def"])), flag, P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "input": o.Add($"{T}:CreateInput(" + Tbl("", P("Name", Q(it.Str("text"))), P("CurrentValue", Q(it.Str("def"))), P("PlaceholderText", Q(it.Str("ph"))), P("RemoveTextAfterFocusLost", "false"), flag, P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "dropdown": o.Add($"{T}:CreateDropdown(" + Tbl("", P("Name", Q(it.Str("text"))), P("Options", LuaList(Strings(it["values"]))), P("CurrentOption", LuaList(Strings(it["def"]))), P("MultipleOptions", B(it.Bool("multi"))), flag, P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "label": o.Add($"{T}:CreateLabel({Q(it.Str("text"))})"); break;
                        case "divider": o.Add($"{T}:CreateDivider()"); break;
                        case "keybind": o.Add($"{T}:CreateKeybind(" + Tbl("", P("Name", Q(it.Str("text"))), P("CurrentKeybind", Q(Key(it.Str("key")))), P("HoldToInteract", B(it.Str("mode") == "Hold")), flag, P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "color": o.Add($"{T}:CreateColorPicker(" + Tbl("", P("Name", Q(it.Str("text"))), P("Color", Rgb(it.Str("color"))), flag, P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                    }
                }
            }
        }
        if (settings) { o.Add(""); o.Add("Rayfield:LoadConfiguration()"); }
        return string.Join("\n", o) + "\n";
    }

    static string ExportFluent(JsonObject st) {
        var w = st.Obj("win"); bool settings = w.Bool("settings");
        var o = new List<string> { "local Fluent = loadstring(game:HttpGet(\"https://github.com/dawid-scripts/Fluent/releases/latest/download/main.lua\"))()" };
        if (settings) o.AddRange(["local SaveManager = loadstring(game:HttpGet(\"https://raw.githubusercontent.com/dawid-scripts/Fluent/master/Addons/SaveManager.lua\"))()", "local InterfaceManager = loadstring(game:HttpGet(\"https://raw.githubusercontent.com/dawid-scripts/Fluent/master/Addons/InterfaceManager.lua\"))()"]);
        o.AddRange(["", "local Window = Fluent:CreateWindow(" + Tbl("", P("Title", Q(w.Str("title"))), P("SubTitle", Q(w.Str("footer"))), P("TabWidth", "160"), P("Size", "UDim2.fromOffset(580, 460)"), P("Acrylic", "true"), P("Theme", "\"Dark\""), P("MinimizeKey", "Enum.KeyCode.LeftControl")) + ")", "", "local Options = Fluent.Options"]);
        var nm = Names(st); var sk = SettingsKey(st);
        o.AddRange(["", "local Tabs = {"]);
        foreach (var t in Tabs(st)) o.Add($"\t{KeyOf(t.Str("name"))} = Window:AddTab({{ Title = {Q(t.Str("name"))}, Icon = {Q(t.Str("icon"))} }}),");
        if (settings) o.Add($"\t{KeyOf(sk)} = Window:AddTab({{ Title = {Q(sk)}, Icon = \"settings\" }}),");
        o.Add("}");
        foreach (var t in Tabs(st)) {
            foreach (var b in Ordered(t)) {
                var Bx = nm.box[b.Long("id")];
                o.Add(""); o.Add($"local {Bx} = {Index("Tabs", t.Str("name"))}:AddSection({Q(b.Str("name"))})");
                foreach (var it in Items(b)) {
                    var desc = it.Str("tip") != "" ? P("Description", Q(it.Str("tip"))) : null;
                    switch (it.Str("t")) {
                        case "toggle": case "checkbox": o.Add($"{Bx}:AddToggle({Q(it.Str("flag"))}, " + Tbl("", P("Title", Q(it.Str("text"))), desc, P("Default", B(it.Bool("def"))), P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "button": o.Add($"{Bx}:AddButton(" + Tbl("", P("Title", Q(it.Str("text"))), desc, P("Callback", Fn(it, "", "\t"))) + ")"); break;
                        case "slider": o.Add($"{Bx}:AddSlider({Q(it.Str("flag"))}, " + Tbl("", P("Title", Q(it.Str("text"))), desc, P("Default", N(it["def"])), P("Min", N(it["min"])), P("Max", N(it["max"])), P("Rounding", N(it["round"])), P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "input": o.Add($"{Bx}:AddInput({Q(it.Str("flag"))}, " + Tbl("", P("Title", Q(it.Str("text"))), desc, P("Default", Q(it.Str("def"))), P("Placeholder", Q(it.Str("ph"))), P("Numeric", B(it.Bool("num"))), P("Finished", B(it.Bool("fin"))), P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "dropdown": {
                            var def = Strings(it["def"]); bool multi = it.Bool("multi");
                            o.Add($"{Bx}:AddDropdown({Q(it.Str("flag"))}, " + Tbl("", P("Title", Q(it.Str("text"))), desc, P("Values", LuaList(Strings(it["values"]))), P("Multi", B(multi)), P("Default", multi ? LuaList(def) : def.Count > 0 ? Q(def[0]) : null), P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        }
                        case "label": o.Add($"{Bx}:AddParagraph({{ Title = {Q(it.Str("text"))}, Content = \"\" }})"); break;
                        case "divider": break;
                        case "keybind": o.Add($"{Bx}:AddKeybind({Q(it.Str("flag"))}, " + Tbl("", P("Title", Q(it.Str("text"))), P("Mode", Q(it.Str("mode") is { Length: > 0 } m ? m : "Toggle")), P("Default", Q(it.Str("key") is { Length: > 0 } k && k != "None" ? k : "LeftControl")), P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                        case "color": o.Add($"{Bx}:AddColorpicker({Q(it.Str("flag"))}, " + Tbl("", P("Title", Q(it.Str("text"))), P("Default", Rgb(it.Str("color"))), P("Callback", Fn(it, "Value", "\t"))) + ")"); break;
                    }
                }
            }
        }
        if (settings) {
            var S = Index("Tabs", sk);
            o.AddRange(["", "SaveManager:SetLibrary(Fluent)", "InterfaceManager:SetLibrary(Fluent)", "SaveManager:IgnoreThemeSettings()", "SaveManager:SetIgnoreIndexes({})",
                $"InterfaceManager:SetFolder({Q(Folder(st))})", $"SaveManager:SetFolder({Q(Folder(st) + "/game")})", $"InterfaceManager:BuildInterfaceSection({S})", $"SaveManager:BuildConfigSection({S})"]);
        }
        o.AddRange(["", "Window:SelectTab(1)"]);
        if (settings) o.Add("SaveManager:LoadAutoloadConfig()");
        return string.Join("\n", o) + "\n";
    }

    static string ExportKavo(JsonObject st) {
        var o = new List<string> { "local Library = loadstring(game:HttpGet(\"https://raw.githubusercontent.com/xHeptc/Kavo-UI-Library/main/source.lua\"))()", $"local Window = Library.CreateLib({Q(st.Obj("win").Str("title"))}, \"DarkTheme\")" };
        var nm = Names(st);
        static string Key(string k) => k == "" || k == "None" || k.StartsWith("MB") ? "F" : k;
        foreach (var t in Tabs(st)) {
            var T = nm.tab[t.Long("id")];
            o.Add(""); o.Add($"local {T} = Window:NewTab({Q(t.Str("name"))})");
            foreach (var b in Ordered(t)) {
                var Bx = nm.box[b.Long("id")];
                o.Add($"local {Bx} = {T}:NewSection({Q(b.Str("name"))})");
                foreach (var it in Items(b)) {
                    var tip = Q(it.Str("tip"));
                    switch (it.Str("t")) {
                        case "toggle": case "checkbox": o.Add($"{Bx}:NewToggle({Q(it.Str("text"))}, {tip}, {Fn(it, "Value", "")})"); break;
                        case "button": o.Add($"{Bx}:NewButton({Q(it.Str("text"))}, {tip}, {Fn(it, "", "")})"); break;
                        case "slider": o.Add($"{Bx}:NewSlider({Q(it.Str("text"))}, {tip}, {N(it["max"])}, {N(it["min"])}, {Fn(it, "Value", "")})"); break;
                        case "input": o.Add($"{Bx}:NewTextBox({Q(it.Str("text"))}, {tip}, {Fn(it, "Value", "")})"); break;
                        case "dropdown": o.Add($"{Bx}:NewDropdown({Q(it.Str("text"))}, {tip}, {LuaList(Strings(it["values"]))}, {Fn(it, "Value", "")})"); break;
                        case "label": o.Add($"{Bx}:NewLabel({Q(it.Str("text"))})"); break;
                        case "divider": break;
                        case "keybind": o.Add($"{Bx}:NewKeybind({Q(it.Str("text"))}, {tip}, Enum.KeyCode.{Key(it.Str("key"))}, {Fn(it, "", "")})"); break;
                        case "color": o.Add($"{Bx}:NewColorPicker({Q(it.Str("text"))}, {tip}, {Rgb(it.Str("color"))}, {Fn(it, "Value", "")})"); break;
                    }
                }
            }
        }
        return string.Join("\n", o) + "\n";
    }

    public static string Export(JsonObject st, string target) => target switch {
        "rhyolite" or "obsidian" or "linoria" => ExportObsidian(st, target),
        "rayfield" => ExportRayfield(st),
        "fluent" => ExportFluent(st),
        "kavo" => ExportKavo(st),
        "json" => JsonSerializer.Serialize(new JsonObject { ["format"] = "rhyolite-ui-builder", ["version"] = 1, ["layout"] = new JsonObject { ["lib"] = st.Str("lib", "rhyolite"), ["win"] = st.Obj("win").DeepClone(), ["tabs"] = st.Arr("tabs").DeepClone() } },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n",
        _ => "",
    };
}
