using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// A loaded Rhyolite / Obsidian UI shown in the app: its tab's groupboxes in two columns, every
/// element live (changes go to Roblox, Roblox's changes come back).
public static class LayoutView {
    static MainWindow W => MainWindow.I!;
    static State S => W.S;

    public static Control Render() {
        var layout = S.Layout!;
        var boxes = new List<(JsonObject box, string name, string key, bool right)>();
        if (S.Search != "") {
            int i = 0;
            foreach (var t in layout.Arr("tabs").OfType<JsonObject>())
                foreach (var b in t.Arr("boxes").OfType<JsonObject>()) {
                    var els = b.Arr("elements").OfType<JsonObject>().Where(e => U.Clean(e.Str("text")).Contains(S.Search, StringComparison.OrdinalIgnoreCase)
                        || (e["sub"] is JsonObject sub && U.Clean(sub.Str("text")).Contains(S.Search, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (els.Count == 0) continue;
                    var copy = (JsonObject)b.DeepClone(); copy["elements"] = new JsonArray(els.Select(x => x.DeepClone()).ToArray());
                    boxes.Add((copy, U.Clean(t.Str("name")) + " › " + U.Clean(b.Str("name")), t.Str("name") + "/" + b.Str("name"), i++ % 2 == 1));
                }
            if (boxes.Count == 0) return U.T("Nothing matches your search", 13, .5).Margin(4, 4, 0, 0);
        } else {
            var t = layout.Arr("tabs").OfType<JsonObject>().FirstOrDefault(x => x.Str("name") == S.Tab);
            if (t == null) return new Panel();
            foreach (var b in t.Arr("boxes").OfType<JsonObject>()) boxes.Add((b, U.Clean(b.Str("name")), t.Str("name") + "/" + b.Str("name"), b.Long("side") == 2));
        }
        bool one = S.Search == "" && boxes.Any(b => b.box["embed"] != null); // OffLoad tabs: one wide column, like in game
        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        if (!one) cols.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var L = new StackPanel { Spacing = 6 }; var R = new StackPanel { Spacing = 6 };
        R.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(R, 1); cols.Children.Add(L); if (!one) cols.Children.Add(R);
        foreach (var (box, name, key, right) in boxes) (right && !one ? R : L).Children.Add(Groupbox(box, name, key));
        return U.Scroll(cols);
    }

    /// a groupbox made here (Player page, graphics): name, key for remembering it closed, elements
    public static Control Box(string name, string key, params JsonObject[] elements) => Groupbox(new JsonObject { ["elements"] = new JsonArray(elements) }, name, key);

    static Control Groupbox(JsonObject b, string name, string key) {
        var closed = Prefs.Data.Obj("closed").Bool(key);
        var arrow = Icons.Make("chevron-up", 16, "Font");
        arrow.RenderTransform = closed ? new RotateTransform(180) : null;
        var head = new Border { Height = 34, Padding = new Thickness(12, 0), BorderThickness = new Thickness(0, 0, 0, closed ? 0 : 1), Background = Brushes.Transparent };
        head.Edge("Out");
        head.Child = U.Row(8, U.T(name, 15).Star(), arrow);
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(7), IsVisible = !closed };
        if (b["embed"] is { } embed) {
            var entry = embed.ToJsonString().Trim('"');
            body.Children.Add(new MirrorView(entry, "width"));
            if (!Mirrors.All.ContainsKey(entry)) body.Children.Add(U.T("Loading live view...", 12, .5));
        }
        foreach (var e in b.Arr("elements").OfType<JsonObject>()) { var n = Element(e); if (n != null) body.Children.Add(n); }
        if (b.Arr("elements").Count == 0 && b["embed"] == null) body.Children.Add(U.T("Empty", 13, .5));
        head.Click(() => {
            bool c = body.IsVisible; body.IsVisible = !c;
            head.BorderThickness = new Thickness(0, 0, 0, c ? 0 : 1); arrow.RenderTransform = c ? new RotateTransform(180) : null;
            var all = Prefs.Data.Obj("closed"); all[key] = c; Prefs.Set("closed", all.DeepClone());
        });
        return U.Box(new StackPanel { Children = { head, body } }, "Bg", "Out", AppTheme.R);
    }

    public static Control? Element(JsonObject e) {
        Control n = e.Str("t") switch {
            "toggle" => Toggle(e),
            "slider" => Slider(e),
            "input" => Input(e),
            "dropdown" => Dropdown(e),
            "button" => Button(e),
            "label" => Label(e),
            "divider" => Divider(e),
            _ => U.T(e.Str("kind") is { Length: > 0 } k ? $"({k})" : "", 13, .5),
        };
        if (e.Bool("disabled")) { n.Opacity = .45; n.IsHitTestVisible = false; }
        return n;
    }

    static string K(JsonObject e) => e.Str("k");
    static JsonNode? Val(string k) => S.Values.TryGetValue(k, out var v) ? v : null;

    static Control Toggle(JsonObject e) {
        bool check = e.Str("variant") == "checkbox";
        var sw = new SwitchView(check);
        var text = U.T(U.Clean(e.Str("text")), 13, .6, fg: e.Bool("risky") ? "Risky" : "Font").Star();
        var row = check ? U.Row(8, sw, text, Addons(e.Arr("addons"))) : U.Row(8, text, Addons(e.Arr("addons")), sw);
        row.MinHeight = 18; row.Background = Brushes.Transparent;
        void Show(JsonNode? v) { bool on = J.Truthy(v); sw.On = on; text.Opacity = on ? 1 : .6; }
        Show(Val(K(e))); S.Watch(K(e), Show);
        row.Click(() => { var v = !J.Truthy(Val(K(e))); Show(v); W.Set(K(e), v); });
        return row;
    }

    static Control Addons(JsonArray list) {
        var p = U.H(6);
        foreach (var ad in list.OfType<JsonObject>()) {
            switch (ad.Str("t")) {
                case "key": p.Children.Add(KeyPicker(ad)); break;
                case "pad": p.Children.Add(KeyPicker(ad, pad: true)); break;
                case "color": p.Children.Add(ColorPicker(ad)); break;
            }
        }
        return p;
    }

    public static readonly Dictionary<string, string> KeyShow = new() { ["Equals"] = "=", ["Minus"] = "-", ["LeftBracket"] = "[", ["RightBracket"] = "]", ["Semicolon"] = ";", ["Quote"] = "'", ["Comma"] = ",", ["Period"] = ".", ["Slash"] = "/", ["BackSlash"] = "\\", ["Backquote"] = "`", ["Return"] = "Enter", ["LeftShift"] = "LShift", ["RightShift"] = "RShift", ["LeftControl"] = "LCtrl", ["RightControl"] = "RCtrl", ["LeftAlt"] = "LAlt", ["RightAlt"] = "RAlt", ["Zero"] = "0", ["One"] = "1", ["Two"] = "2", ["Three"] = "3", ["Four"] = "4", ["Five"] = "5", ["Six"] = "6", ["Seven"] = "7", ["Eight"] = "8", ["Nine"] = "9" };
    static readonly string[] Nums = ["Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine"];
    /// Roblox's KeyCode name for a key press
    public static string? KeyName(KeyEventArgs ev) {
        var k = ev.Key;
        if (k >= Key.A && k <= Key.Z) return k.ToString();
        if (k >= Key.D0 && k <= Key.D9) return Nums[k - Key.D0];
        if (k >= Key.NumPad0 && k <= Key.NumPad9) return Nums[k - Key.NumPad0];
        if (k >= Key.F1 && k <= Key.F12) return k.ToString();
        return k switch {
            Key.Space => "Space", Key.Enter => "Return", Key.Escape => "Escape", Key.Tab => "Tab", Key.Back => "Backspace", Key.Delete => "Delete",
            Key.Insert => "Insert", Key.Home => "Home", Key.End => "End", Key.PageUp => "PageUp", Key.PageDown => "PageDown",
            Key.Up => "Up", Key.Down => "Down", Key.Left => "Left", Key.Right => "Right", Key.CapsLock => "CapsLock",
            Key.LeftCtrl => "LeftControl", Key.RightCtrl => "RightControl", Key.LeftShift => "LeftShift", Key.RightShift => "RightShift",
            Key.LeftAlt => "LeftAlt", Key.RightAlt => "RightAlt", Key.OemTilde => "Backquote", Key.OemMinus => "Minus", Key.OemPlus => "Equals",
            Key.OemOpenBrackets => "LeftBracket", Key.OemCloseBrackets => "RightBracket", Key.OemSemicolon => "Semicolon", Key.OemQuotes => "Quote",
            Key.OemComma => "Comma", Key.OemPeriod => "Period", Key.OemQuestion => "Slash", Key.OemPipe or Key.OemBackslash => "BackSlash",
            _ => null,
        };
    }
    static string Show(string? key) => key is null or "" ? "None" : key.StartsWith("Button") || key.StartsWith("DPad") ? Rhyolite.Core.Gamepad.ShowName(key) : KeyShow.TryGetValue(key, out var s) ? s : key;

    static Control KeyPicker(JsonObject ad, bool pad = false) {
        var k = ad.Str("k");
        var label = U.T("", 11, .8); label.HorizontalAlignment = HorizontalAlignment.Center;
        var b = U.Box(label, "Main", "Out", 4); b.MinWidth = 22; b.Height = 18; b.Padding = new Thickness(6, 0);
        JsonObject Cur() => Val(k) as JsonObject ?? new JsonObject();
        void ShowKey(JsonNode? x) { label.Text = Show(x.Str("key")); label.Fg("Font"); ToolTip.SetTip(b, x.Str("mode") is { Length: > 0 } m ? $"Mode: {m} (right-click to change)" : null); }
        ShowKey(Val(k)); S.Watch(k, ShowKey);
        b.Click(() => {
            if (pad) {
                // hold one button and press another for a combo; Esc clears it
                label.Text = "Press a button..."; label.Fg("Acc"); b.Edge("Acc");
                void Done(string? name) {
                    b.Edge("Out");
                    if (name == null) { ShowKey(Val(k)); return; }
                    var x = (JsonObject)Cur().DeepClone(); x["key"] = name; ShowKey(x); W.Set(k, x);
                }
                Pad.Capture(name => Done(name));
                W.ListenKey(name => { Pad.CancelCapture(); Done(name == "None" ? "None" : null); });
                return;
            }
            label.Text = "..."; label.Fg("Acc"); b.Edge("Acc");
            W.ListenKey(name => {
                b.Edge("Out");
                if (name == null) { ShowKey(Val(k)); return; }
                var x = (JsonObject)Cur().DeepClone(); x["key"] = name; ShowKey(x); W.Set(k, x);
            });
        });
        b.RightClick(() => {
            if (ad.Bool("press")) return;
            Menu.Show(b, ["Always", "Toggle", "Hold"], [Cur().Str("mode")], m => { var x = (JsonObject)Cur().DeepClone(); x["mode"] = m; ShowKey(x); W.Set(k, x); return null; });
        });
        return b;
    }

    static Control ColorPicker(JsonObject ad) {
        var k = ad.Str("k");
        var sw = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) }; sw.Edge("Out");
        Color Cur() { var hex = Val(k).Str("hex", "ffffff"); return Color.TryParse("#" + hex, out var c) ? c : Colors.White; }
        void ShowColor(JsonNode? x) { if (x == null) return; sw.Background = new SolidColorBrush(Cur()); }
        ShowColor(Val(k)); S.Watch(k, ShowColor);
        sw.Tip(U.Clean(ad.Str("title", "Colour")));
        sw.Click(() => {
            var view = new ColorView { Color = Cur(), IsAlphaVisible = false, Width = 300, Height = 330 };
            DateTime last = default;
            view.ColorChanged += (_, ev) => {
                var c = ev.NewColor; sw.Background = new SolidColorBrush(c);
                if ((DateTime.UtcNow - last).TotalMilliseconds < 60) return; last = DateTime.UtcNow;
                W.Set(k, new JsonObject { ["hex"] = $"{c.R:x2}{c.G:x2}{c.B:x2}", ["a"] = Val(k).Num("a") });
            };
            var pop = new Popup { PlacementTarget = sw, Placement = PlacementMode.Bottom, IsLightDismissEnabled = true, Child = U.Box(view, "Main", "Out", 8, 6) };
            pop.Closed += (_, _) => { var c = view.Color; W.Set(k, new JsonObject { ["hex"] = $"{c.R:x2}{c.G:x2}{c.B:x2}", ["a"] = Val(k).Num("a") }); };
            W.Overlay(pop);
        });
        return sw;
    }

    static string Fmt(double n, int r) {
        r = Math.Clamp(r, 0, 6);
        var s = n.ToString("F" + r, CultureInfo.InvariantCulture);
        return s;
    }

    static Control Slider(JsonObject e) {
        string k = K(e); double min = e.Num("min"), max = e.Num("max"); int round = (int)e.Num("rounding"); string suffix = U.Clean(e.Str("suffix"));
        var val = U.T("", 13, .8);
        // "typable": a box to type any number (up to typedMax, which can be past the slider's end)
        TextBox? typed = null;
        if (e.Bool("typable")) {
            double typedMax = e["typedMax"] != null ? e.Num("typedMax") : max;
            typed = new TextBox { Width = 72, Height = 24, MinHeight = 24, Padding = new Thickness(6, 2), FontSize = 12, CornerRadius = new CornerRadius(6), HorizontalContentAlignment = HorizontalAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
            typed.Tip("Type a number (up to " + Fmt(typedMax, round) + ") and press Enter");
            void Commit() {
                if (!double.TryParse(typed.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tv)) return;
                tv = Math.Round(Math.Clamp(tv, min, typedMax), round);
                S.Values[k] = tv; W.SendSet(k, tv); Avalonia.Threading.Dispatcher.UIThread.Post(() => typed.Text = Fmt(tv, round));
            }
            typed.KeyDown += (_, ev) => { if (ev.Key == Key.Enter) { ev.Handled = true; Commit(); } };
            typed.LostFocus += (_, _) => Commit();
        }
        var top = U.Row(8, U.T(U.Clean(e.Str("text")), 13, .8).Star(), typed != null ? typed : val);
        var fill = new Border { CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Left }; fill.Bg("Acc");
        var bar = U.Box(fill, "Main", "Out", 7); bar.Height = 14; bar.ClipToBounds = true; bar.Hand();
        bool dragging = false;
        void Draw(double v) {
            var p = max > min ? Math.Clamp((v - min) / (max - min), 0, 1) : 0;
            fill.Width = Math.Max(0, (bar.Bounds.Width - 2) * p);
            val.Text = Fmt(v, round) + "/" + Fmt(max, round) + suffix;
            if (typed != null && !typed.IsFocused) typed.Text = Fmt(v, round);
        }
        double Cur() => Val(k) is JsonValue jv && jv.TryGetValue<double>(out var d) ? d : min;
        bar.SizeChanged += (_, _) => Draw(Cur());
        void ShowV(JsonNode? v) { if (!dragging) Draw(v is JsonValue jv && jv.TryGetValue<double>(out var d) ? d : min); }
        ShowV(Val(k)); S.Watch(k, ShowV);
        double step = Math.Pow(10, -round);
        DateTime last = default; CancellationTokenSource? pending = null;
        void From(double x) {
            var p = Math.Clamp(x / Math.Max(1, bar.Bounds.Width), 0, 1);
            var v = Math.Round((min + p * (max - min)) / step) * step; v = Math.Round(v, round);
            S.Values[k] = v; Draw(v);
            pending?.Cancel();
            if ((DateTime.UtcNow - last).TotalMilliseconds > 50) { last = DateTime.UtcNow; W.SendSet(k, v); }
            else { var cts = pending = new(); _ = Task.Delay(60, cts.Token).ContinueWith(t => { if (!t.IsCanceled) Avalonia.Threading.Dispatcher.UIThread.Post(() => W.SendSet(k, v)); }); }
        }
        bar.PointerPressed += (_, ev) => { dragging = true; ev.Pointer.Capture(bar); From(ev.GetPosition(bar).X); ev.Handled = true; };
        bar.PointerMoved += (_, ev) => { if (dragging) From(ev.GetPosition(bar).X); };
        bar.PointerReleased += (_, _) => dragging = false;
        bar.PointerCaptureLost += (_, _) => dragging = false;
        bar.Focusable = true; bar.Classes.Add("padbar");
        bar.KeyDown += (_, ev) => {
            int d = ev.Key == Key.Right ? 1 : ev.Key == Key.Left ? -1 : 0; if (d == 0) return; ev.Handled = true;
            var v = Math.Clamp(Math.Round(Cur() + d * step, round), min, max); Draw(v); W.Set(k, v);
        };
        return U.V(5, top, bar);
    }

    static Control Input(JsonObject e) {
        string k = K(e);
        var box = new TextBox { Watermark = U.Clean(e.Str("placeholder")), Height = 28, MinHeight = 28, Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(8), VerticalContentAlignment = VerticalAlignment.Center };
        void ShowV(JsonNode? v) { if (!box.IsFocused) box.Text = v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v?.ToJsonString().Trim('"') ?? ""; }
        ShowV(Val(k)); S.Watch(k, ShowV);
        void Commit() { var cur = Val(k) is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : ""; if ((box.Text ?? "") != cur) W.Set(k, box.Text ?? ""); }
        box.KeyDown += (_, ev) => { if (ev.Key == Key.Enter) { Commit(); W.Focus(); } };
        box.LostFocus += (_, _) => Commit();
        return e.Str("text") is { Length: > 0 } t ? U.V(5, U.T(U.Clean(t), 13, .8), box) : box;
    }

    static List<string> Strings(JsonNode? n) => n is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : x?.ToJsonString() ?? "").ToList() : new();

    static Control Dropdown(JsonObject e) {
        string k = K(e); bool multi = e.Bool("multi"); var values = Strings(e["values"]);
        var span = U.T("", 13).Star();
        var box = U.Box(U.Row(8, span, Icons.Make("chevron-down", 16, "Font")), "Main", "Out", 8); box.Height = 28; box.Padding = new Thickness(8, 0); box.Hover();
        void ShowV(JsonNode? v) {
            if (multi) { var l = Strings(v); span.Text = l.Count > 0 ? string.Join(", ", l) : "---"; }
            else span.Text = v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : "---";
        }
        ShowV(Val(k)); S.Watch(k, ShowV);
        box.Click(() => {
            var cur = Val(k);
            var sel = multi ? Strings(cur) : (cur is JsonValue jv && jv.TryGetValue<string>(out var s) ? new List<string> { s } : new());
            Menu.Show(box, values, sel, name => {
                JsonNode? v;
                if (multi) { var set = new HashSet<string>(Strings(Val(k))); if (!set.Add(name)) set.Remove(name); v = new JsonArray(values.Where(set.Contains).Select(x => (JsonNode)x).ToArray()); }
                else v = (Val(k) is JsonValue c && c.TryGetValue<string>(out var cs) && cs == name && e.Bool("allowNull")) ? null : JsonValue.Create(name);
                ShowV(v); W.Set(k, v);
                return multi ? Strings(v) : null;
            }, multi);
        });
        return e.Str("text") is { Length: > 0 } t ? U.V(5, U.T(U.Clean(t), 13, .8), box) : box;
    }

    static Control Button(JsonObject e) {
        string k = K(e);
        void Press(bool sub) {
            if (k.StartsWith("p:")) W.Send(new JsonObject { ["type"] = "player", ["key"] = k[2..] });
            else { var m = new JsonObject { ["type"] = "press", ["k"] = k }; if (sub) m["sub"] = true; W.Send(m); }
        }
        var g = new Grid();
        var a = U.Btn(U.Clean(e.Str("text")), () => Press(false), e.Bool("risky"));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); g.Children.Add(a);
        if (e["sub"] is JsonObject sub) {
            var b = U.Btn(U.Clean(sub.Str("text")), () => Press(true), sub.Bool("risky"));
            b.Margin = new Thickness(8, 0, 0, 0); g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); Grid.SetColumn(b, 1); g.Children.Add(b);
        }
        return g;
    }

    static Control Label(JsonObject e) {
        var t = U.T(U.Clean(e.Str("text")), 13, .8, wrap: e.Bool("wrap")).Star();
        t.VerticalAlignment = VerticalAlignment.Top;
        return U.Row(8, t, Addons(e.Arr("addons")));
    }

    static Control Divider(JsonObject e) {
        var text = U.Clean(e.Str("text"));
        if (text == "") return U.Line().Margin(0, 2, 0, 2);
        var l1 = U.Line(); var l2 = U.Line(); l1.VerticalAlignment = l2.VerticalAlignment = VerticalAlignment.Center;
        var g = U.Row(8, l1.Star(), U.T(text, 12, .6), l2.Star());
        return g;
    }
}
