using System.Globalization;
using System.Text.RegularExpressions;
namespace Rhyolite.Core;

/// Input scripts for the WebClient: a small language of key, mouse and gamepad input, played into WebClients through
/// their input pipe (in the background: the window doesn't need to be in front).
///
///   Walk.Straight(15)            hold W for 15 s (Forward = Straight; Backwards / Back, Left, Right)
///   Walk.Straight(3)+Left(3)     at the same time: + joins actions (after Walk. the rest can leave Walk. off)
///   Jump(3)                      jump 3 times (Jump(3, 0.8): 0.8 s apart; Jump() once)
///   ShiftLock(true)              shift lock on (false: off); ShiftLock(true, 10): on for 10 s, then off
///   Stall(2)                     wait 2 s (Wait works too)
///   Key(E)  Key(E, 2)            press E, or hold it 2 s (Space, Shift, Ctrl, Alt, Enter, Tab, Escape, F1, Up, 1, ...)
///   Click()  Click(0.5, 0.8)     left click in the middle, or at 0-1 across / down; RightClick(...) too
///   Mouse.Move(0.5, 0.5)  Scroll(3)  Scroll(-3)
///   Pad.RT(2)  Pad.R2(2)  Pad.A()      gamepad buttons (A B X Y, LB RB LT RT, L1 R1 L2 R2, Cross Circle Square
///                                     Triangle, Start Back Select Options Share, LS RS L3 R3, Up Down Left Right, Home)
///   Pad.LeftStick(0, -1, 2)      left stick up for 2 s (x, y from -1 to 1); Pad.RightStick(...)
///   Repeat(5) { ... }   Loop { ... }   blocks; Loop runs until you stop it
///   Print(hello)                 shows a note in the status line
///   -- or //                     a comment
public static class InputScript {
    public abstract record Stmt(int Line);
    public sealed record Hold(string Kind, int Code, double X, double Y, double Seconds);   // key / pad / stick / mouse
    public sealed record Together(int Line, List<Hold> Holds) : Stmt(Line);
    public sealed record JumpS(int Line, int Times, double Gap) : Stmt(Line);
    public sealed record ShiftLockS(int Line, bool On, double Seconds) : Stmt(Line);
    public sealed record WaitS(int Line, double Seconds) : Stmt(Line);
    public sealed record ClickS(int Line, int Button, double X, double Y) : Stmt(Line);
    public sealed record MoveS(int Line, double X, double Y) : Stmt(Line);
    public sealed record ScrollS(int Line, double Notches) : Stmt(Line);
    public sealed record PadOffS(int Line) : Stmt(Line);
    public sealed record PrintS(int Line, string Text) : Stmt(Line);
    public sealed record RepeatS(int Line, int Times, List<Stmt> Body) : Stmt(Line); // Times 0 = forever (Loop)

    public sealed class ScriptError(int line, string msg) : Exception($"Line {line}: {msg}") { public int LineNo = line; }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /* ---------- names ---------- */
    static readonly Dictionary<string, int> Keys = BuildKeys();
    static Dictionary<string, int> BuildKeys() {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 26; i++) d[((char)('A' + i)).ToString()] = 4 + i;
        for (int i = 1; i <= 9; i++) d[i.ToString()] = 29 + i;
        d["0"] = 39;
        for (int i = 1; i <= 12; i++) d["F" + i] = 57 + i;
        foreach (var (k, v) in new (string, int)[] {
            ("Enter", 40), ("Return", 40), ("Escape", 41), ("Esc", 41), ("Backspace", 42), ("Tab", 43), ("Space", 44),
            ("Minus", 45), ("Equals", 46), ("LeftBracket", 47), ("RightBracket", 48), ("Backslash", 49), ("Semicolon", 51),
            ("Quote", 52), ("Backquote", 53), ("Comma", 54), ("Period", 55), ("Slash", 56), ("CapsLock", 57),
            ("Insert", 73), ("Home", 74), ("PageUp", 75), ("Delete", 76), ("End", 77), ("PageDown", 78),
            ("Right", 79), ("Left", 80), ("Down", 81), ("Up", 82),
            ("Ctrl", 224), ("Control", 224), ("LeftCtrl", 224), ("Shift", 225), ("LeftShift", 225), ("Alt", 226), ("LeftAlt", 226),
            ("RightCtrl", 228), ("RightShift", 229), ("RightAlt", 230) })
            d[k] = v;
        return d;
    }
    // the gamepad's standard layout: buttons 0-16
    static readonly Dictionary<string, int> PadButtons = new(StringComparer.OrdinalIgnoreCase) {
        ["A"] = 0, ["Cross"] = 0, ["B"] = 1, ["Circle"] = 1, ["X"] = 2, ["Square"] = 2, ["Y"] = 3, ["Triangle"] = 3,
        ["LB"] = 4, ["L1"] = 4, ["RB"] = 5, ["R1"] = 5, ["LT"] = 6, ["L2"] = 6, ["RT"] = 7, ["R2"] = 7,
        ["Back"] = 8, ["Select"] = 8, ["Share"] = 8, ["View"] = 8, ["Start"] = 9, ["Options"] = 9, ["Menu"] = 9,
        ["LS"] = 10, ["L3"] = 10, ["RS"] = 11, ["R3"] = 11, ["Up"] = 12, ["Down"] = 13, ["Left"] = 14, ["Right"] = 15, ["Home"] = 16, ["Guide"] = 16,
    };
    static readonly Dictionary<string, int> WalkKeys = new(StringComparer.OrdinalIgnoreCase) {
        ["Straight"] = 26, ["Forward"] = 26, ["Forwards"] = 26, ["Backwards"] = 22, ["Backward"] = 22, ["Back"] = 22, ["Left"] = 4, ["Right"] = 7,
    };

    /* ---------- parsing ---------- */
    public static List<Stmt> Parse(string text) {
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        int i = 0;
        var body = Block(lines, ref i, false, 0);
        return body;
    }

    static List<Stmt> Block(string[] lines, ref int i, bool inner, int openLine) {
        var list = new List<Stmt>();
        while (i < lines.Length) {
            int n = i + 1;
            var raw = lines[i++];
            var line = StripComment(raw).Trim();
            if (line == "") continue;
            if (line == "}") { if (!inner) throw new ScriptError(n, "} without a { before it"); return list; }
            var mRep = Regex.Match(line, @"^(repeat\s*\(\s*([^)]*)\)|loop)\s*\{?$", RegexOptions.IgnoreCase);
            if (mRep.Success) {
                int times = 0;
                if (mRep.Groups[2].Success) {
                    times = (int)Num(mRep.Groups[2].Value, n, "Repeat's count");
                    if (times < 1) throw new ScriptError(n, "Repeat needs 1 or more");
                }
                if (!line.EndsWith("{")) { // the { on the next line
                    while (i < lines.Length && StripComment(lines[i]).Trim() == "") i++;
                    if (i >= lines.Length || StripComment(lines[i]).Trim() != "{") throw new ScriptError(n, "expected { after " + (times == 0 ? "Loop" : "Repeat"));
                    i++;
                }
                var body = Block(lines, ref i, true, n);
                if (body.Count == 0) throw new ScriptError(n, "the block is empty");
                list.Add(new RepeatS(n, times, body));
                continue;
            }
            list.Add(Statement(line, n));
        }
        if (inner) throw new ScriptError(openLine, "this { is never closed with }");
        return list;
    }

    static string StripComment(string s) {
        int a = s.IndexOf("--", StringComparison.Ordinal), b = s.IndexOf("//", StringComparison.Ordinal);
        int c = a < 0 ? b : b < 0 ? a : Math.Min(a, b);
        return c < 0 ? s : s[..c];
    }

    static double Num(string s, int line, string what) {
        s = s.Trim();
        if (double.TryParse(s, NumberStyles.Float, Inv, out var v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
        throw new ScriptError(line, $"{what} should be a number, not \"{s}\"");
    }
    static double Secs(string s, int line) {
        var v = Num(s, line, "the time");
        if (v < 0 || v > 86400) throw new ScriptError(line, "the time should be 0 to 86400 seconds");
        return v;
    }
    static bool Bool(string s, int line) => s.Trim().ToLowerInvariant() switch {
        "true" or "on" or "yes" or "1" => true, "false" or "off" or "no" or "0" => false,
        var x => throw new ScriptError(line, $"expected true or false, not \"{x}\""),
    };
    static double Frac(string s, int line, double lo = 0, double hi = 1) {
        var v = Num(s, line, "the position");
        if (v < lo || v > hi) throw new ScriptError(line, $"{v.ToString(Inv)} should be from {lo.ToString(Inv)} to {hi.ToString(Inv)}");
        return v;
    }

    // splits "a(1)+b(2)" at top-level +, and "1, 2" at top-level commas
    static List<string> SplitTop(string s, char sep) {
        var parts = new List<string>(); int depth = 0, start = 0;
        for (int k = 0; k < s.Length; k++) {
            if (s[k] == '(') depth++; else if (s[k] == ')') depth--;
            else if (s[k] == sep && depth == 0) { parts.Add(s[start..k]); start = k + 1; }
        }
        parts.Add(s[start..]);
        return parts;
    }

    static Stmt Statement(string line, int n) {
        var parts = SplitTop(line, '+').Select(p => p.Trim()).ToList();
        if (parts.Count > 1) {
            var holds = new List<Hold>(); string prefix = "";
            foreach (var p in parts) {
                if (p == "") throw new ScriptError(n, "+ needs an action on both sides");
                var call = p;
                var (name, _) = SplitCall(call, n);
                if (!name.Contains('.') && prefix != "") call = prefix + "." + call;
                else if (name.Contains('.')) prefix = name[..name.LastIndexOf('.')];
                var st = Statement(call, n);
                if (st is not Together t) throw new ScriptError(n, $"only holds (Walk, Key, Pad) can be joined with +, not {name}");
                holds.AddRange(t.Holds);
            }
            return new Together(n, holds);
        }
        var (fn, args) = SplitCall(line, n);
        var a = args;
        string L = fn.ToLowerInvariant();
        void Need(int min, int max) { if (a.Count < min || a.Count > max) throw new ScriptError(n, $"{fn} takes {(min == max ? min.ToString() : min + " to " + max)} value{(max == 1 ? "" : "s")}"); }
        if (L.StartsWith("walk.")) {
            var dir = fn[5..];
            if (!WalkKeys.TryGetValue(dir, out var sc)) throw new ScriptError(n, $"Walk.{dir}? Use Walk.Straight, Walk.Backwards, Walk.Left or Walk.Right");
            Need(1, 1);
            return new Together(n, [new Hold("key", sc, 0, 0, Secs(a[0], n))]);
        }
        switch (L) {
            case "jump":
                Need(0, 2);
                int times = a.Count > 0 ? (int)Num(a[0], n, "Jump's count") : 1;
                if (times < 1 || times > 100000) throw new ScriptError(n, "Jump's count should be 1 or more");
                return new JumpS(n, times, a.Count > 1 ? Secs(a[1], n) : 0.6);
            case "shiftlock":
                Need(1, 2);
                return new ShiftLockS(n, Bool(a[0], n), a.Count > 1 ? Secs(a[1], n) : 0);
            case "stall": case "wait": case "sleep":
                Need(1, 1);
                return new WaitS(n, Secs(a[0], n));
            case "key": case "press": case "hold": {
                Need(1, 2);
                var k = a[0].Trim().Trim('"');
                if (!Keys.TryGetValue(k, out var sc)) throw new ScriptError(n, $"unknown key \"{k}\"");
                return new Together(n, [new Hold("key", sc, 0, 0, a.Count > 1 ? Secs(a[1], n) : 0.08)]);
            }
            case "click": case "rightclick": case "middleclick": {
                Need(0, 2);
                if (a.Count == 1) throw new ScriptError(n, $"{fn} takes no value (the middle) or two: across, down");
                int button = L == "rightclick" ? 3 : L == "middleclick" ? 2 : 1;
                return new ClickS(n, button, a.Count == 2 ? Frac(a[0], n) : .5, a.Count == 2 ? Frac(a[1], n) : .5);
            }
            case "mouse.move": case "move":
                Need(2, 2);
                return new MoveS(n, Frac(a[0], n), Frac(a[1], n));
            case "scroll": case "wheel":
                Need(1, 1);
                return new ScrollS(n, Num(a[0], n, "Scroll's notches"));
            case "pad.off":
                Need(0, 0);
                return new PadOffS(n);
            case "pad.leftstick": case "pad.rightstick": {
                Need(3, 3);
                bool left = L == "pad.leftstick";
                return new Together(n, [new Hold("stick", left ? 0 : 2, Frac(a[0], n, -1, 1), Frac(a[1], n, -1, 1), Secs(a[2], n))]);
            }
            case "print": case "log":
                return new PrintS(n, string.Join(", ", a).Trim().Trim('"'));
        }
        if (L.StartsWith("pad.")) {
            var b = fn[4..];
            if (!PadButtons.TryGetValue(b, out var idx)) throw new ScriptError(n, $"unknown gamepad button \"{b}\"");
            Need(0, 1);
            return new Together(n, [new Hold("pad", idx, 0, 0, a.Count > 0 ? Secs(a[0], n) : 0.1)]);
        }
        throw new ScriptError(n, $"unknown command \"{fn}\"");
    }

    static (string name, List<string> args) SplitCall(string s, int n) {
        var m = Regex.Match(s, @"^([A-Za-z_][\w.]*)\s*(?:\((.*)\))?\s*;?$", RegexOptions.Singleline);
        if (!m.Success) throw new ScriptError(n, $"can't read \"{s}\" (expected something like Jump(1))");
        var inner = m.Groups[2].Success ? m.Groups[2].Value : "";
        var args = inner.Trim() == "" ? new List<string>() : SplitTop(inner, ',').Select(x => x.Trim()).ToList();
        return (m.Groups[1].Value, args);
    }

    /* ---------- running ---------- */
    public sealed class Run {
        public uint Pid; public string Name = ""; public int Line; public string Note = ""; public bool Done; public string Error = "";
        internal CancellationTokenSource Cts = new();
        internal readonly HashSet<int> HeldKeys = new(); internal readonly HashSet<int> HeldPad = new(); internal bool PadUsed; internal bool ShiftLock;
        public void Stop() => Cts.Cancel();
    }
    static readonly object mu = new();
    static readonly List<Run> runs = new();
    public static event Action? Changed;
    public static event Action<Run>? Ended;
    static void Fire() { try { Changed?.Invoke(); } catch { } }
    public static List<Run> Running() { lock (mu) return runs.Where(r => !r.Done).ToList(); }
    public static void StopAll() { foreach (var r in Running()) r.Stop(); }

    /// Starts the script on each WebClient (each one runs it on its own).
    public static void Start(string text, IEnumerable<(uint pid, string name)> targets) {
        var prog = Parse(text); // errors before anything is sent
        foreach (var (pid, name) in targets) {
            var r = new Run { Pid = pid, Name = name };
            lock (mu) { runs.RemoveAll(x => x.Done); runs.Add(r); }
            _ = Task.Run(async () => {
                try { await Exec(r, prog); }
                catch (OperationCanceledException) { r.Note = "stopped"; }
                catch (Exception e) { r.Error = e.Message; }
                finally { try { Release(r); } catch { } r.Done = true; Fire(); try { Ended?.Invoke(r); } catch { } }
            });
        }
        Fire();
    }

    static void Send(Run r, params string[] lines) {
        if (!WebClient.Input(r.Pid, lines)) throw new Exception("this WebClient has no background input (update the WebClient and start it again)");
    }
    static string F(double v) => v.ToString("0.####", Inv);
    static async Task Delay(Run r, double s) { if (s > 0) await Task.Delay(TimeSpan.FromSeconds(s), r.Cts.Token); else r.Cts.Token.ThrowIfCancellationRequested(); }

    static async Task Exec(Run r, List<Stmt> prog) {
        foreach (var st in prog) {
            r.Cts.Token.ThrowIfCancellationRequested();
            if (!WebClient.Is(r.Pid) && !Procs.IsWebClient(r.Pid)) throw new Exception("the WebClient closed");
            r.Line = st.Line; Fire();
            switch (st) {
                case RepeatS rep:
                    for (int k = 0; rep.Times == 0 || k < rep.Times; k++) {
                        await Exec(r, rep.Body);
                        if (rep.Times == 0) await Task.Yield();
                    }
                    break;
                case Together t: await HoldAll(r, t.Holds); break;
                case JumpS j:
                    for (int k = 0; k < j.Times; k++) { await HoldAll(r, [new Hold("key", 44, 0, 0, 0.12)]); if (k < j.Times - 1) await Delay(r, Math.Max(0, j.Gap - 0.12)); }
                    break;
                case ShiftLockS sl:
                    await SetShiftLock(r, sl.On);
                    if (sl.Seconds > 0) { await Delay(r, sl.Seconds); await SetShiftLock(r, !sl.On); }
                    break;
                case WaitS w: await Delay(r, w.Seconds); break;
                case ClickS c:
                    Send(r, $"mouse move {F(c.X)} {F(c.Y)}", $"mouse down {c.Button} {F(c.X)} {F(c.Y)}");
                    await Delay(r, 0.06);
                    Send(r, $"mouse up {c.Button} {F(c.X)} {F(c.Y)}");
                    break;
                case MoveS m: Send(r, $"mouse move {F(m.X)} {F(m.Y)}"); break;
                case ScrollS s: Send(r, $"wheel {F(s.Notches)}"); break;
                case PadOffS: Send(r, "pad off"); r.PadUsed = false; break;
                case PrintS p: r.Note = p.Text; Fire(); break;
            }
        }
    }

    // shift lock toggles with Shift (when the game allows it); pressed only when it changes
    static async Task SetShiftLock(Run r, bool on) {
        if (r.ShiftLock == on) return;
        await HoldAll(r, [new Hold("key", 225, 0, 0, 0.08)]);
        r.ShiftLock = on;
    }

    /// presses every hold together, lets each go when its own time is up
    static async Task HoldAll(Run r, List<Hold> holds) {
        foreach (var h in holds) Down(r, h);
        try {
            double t0 = 0;
            foreach (var h in holds.OrderBy(h => h.Seconds)) {
                await Delay(r, h.Seconds - t0); t0 = h.Seconds;
                Up(r, h);
            }
        } catch { foreach (var h in holds) try { Up(r, h); } catch { } throw; }
    }
    static void Down(Run r, Hold h) {
        switch (h.Kind) {
            case "key": Send(r, $"key down {h.Code}"); r.HeldKeys.Add(h.Code); break;
            case "pad": Send(r, $"pad button {h.Code} 1"); r.HeldPad.Add(h.Code); r.PadUsed = true; break;
            case "stick": Send(r, $"pad axis {h.Code} {F(h.X)}", $"pad axis {h.Code + 1} {F(h.Y)}"); r.PadUsed = true; break;
        }
    }
    static void Up(Run r, Hold h) {
        switch (h.Kind) {
            case "key": Send(r, $"key up {h.Code}"); r.HeldKeys.Remove(h.Code); break;
            case "pad": Send(r, $"pad button {h.Code} 0"); r.HeldPad.Remove(h.Code); break;
            case "stick": Send(r, $"pad axis {h.Code} 0", $"pad axis {h.Code + 1} 0"); break;
        }
    }
    // nothing stays held after a script ends or is stopped
    static void Release(Run r) {
        foreach (var k in r.HeldKeys.ToList()) WebClient.Input(r.Pid, $"key up {k}");
        foreach (var b in r.HeldPad.ToList()) WebClient.Input(r.Pid, $"pad button {b} 0");
        if (r.ShiftLock) { WebClient.Input(r.Pid, "key down 225"); Thread.Sleep(80); WebClient.Input(r.Pid, "key up 225"); r.ShiftLock = false; }
        if (r.PadUsed) WebClient.Input(r.Pid, "pad axis 0 0", "pad axis 1 0", "pad axis 2 0", "pad axis 3 0");
    }

    public const string Example =
        "-- walks forward, jumps, strafes, then does it all again 3 times\n" +
        "Repeat(3) {\n" +
        "  Walk.Straight(2)\n" +
        "  Jump(2)\n" +
        "  Walk.Straight(1.5)+Left(1.5)\n" +
        "  Stall(1)\n" +
        "}\n" +
        "ShiftLock(true, 5)\n" +
        "Pad.RT(1)\n";
}
