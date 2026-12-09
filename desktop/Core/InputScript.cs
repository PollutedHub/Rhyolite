using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// Input scripts for the WebClient: a small language of key, mouse, camera and gamepad input, played into WebClients
/// through their input pipe (in the background: the window doesn't need to be in front). Times are in seconds.
///
/// Input        Walk.Straight(15)  Walk.Backwards(1)  Walk.Left(1)  Walk.Right(1)    hold W / S / A / D
///              Walk.Straight(3)+Left(3)    + holds several at once (after Walk. the rest can leave Walk. off)
///              Jump()  Jump(3)  Jump(3, 0.8)          ShiftLock(true)  ShiftLock(true, 10)
///              Key(E)  Key(E, 2)  Key(Shift, 1)  Press(E)        Stall(2) / Wait(2)
/// Mouse        Click()  Click.Centre()  Click(0.5, 0.8)  Click.Px(400, 300)  RightClick(...)  MiddleClick(...)
///              Mouse.Move(0.5, 0.5)  Mouse.Down()  Mouse.Up()  Scroll(3)  Scroll(-3)
/// Camera       Camera.Rotate(90)  Camera.Rotate(-45, 10)  (degrees: right, up)   Camera.Zoom(3)  Camera.Zoom(-3)
///              Camera.Sensitivity(1)   (match Roblox's Camera Sensitivity setting if turns come out short or long)
/// Gamepad      Pad.RT(2)  Pad.R2(2)  Pad.A()  Pad.LB(1)  Pad.Start()  Pad.Up()   Pad.LeftStick(0, -1, 2)  Pad.RightStick(1, 0, 1)  Pad.Off()
/// Logic        var speed = 2      x = x + 1      if RobloxWidth < 800 { Stop() } else { ... }
///              while Time < 60 { ... }   Repeat(5) { ... }   Loop { ... }   Break   Continue   Stop()   Print("text", x)
/// Values       GetScreenSize()  GetRobloxSize()  (.X / .Y, or .Width / .Height)   ScreenWidth  ScreenHeight
///              RobloxWidth  RobloxHeight  Time (seconds since it started)  Random(1, 10)  Abs Min Max Round Floor Ceil Sqrt
/// Comments     -- or //
public static class InputScript {
    public sealed class ScriptError(int line, string msg) : Exception($"Line {line}: {msg}") { public int LineNo = line; public string Text = msg; }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /* =================== lexing =================== */
    enum T { Num, Str, Id, Op, End }
    sealed record Tok(T K, string V, double N = 0);

    static List<Tok> Lex(string s, int line) {
        var o = new List<Tok>(); int i = 0;
        while (i < s.Length) {
            char c = s[i];
            if (char.IsWhiteSpace(c) || c == '\u0001') { i++; continue; }
            if ((c == '-' && i + 1 < s.Length && s[i + 1] == '-') || (c == '/' && i + 1 < s.Length && s[i + 1] == '/')) break; // comment
            if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))) {
                int st = i; while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                var txt = s[st..i];
                if (i < s.Length && (char.IsLetter(s[i]) || s[i] == '_')) { while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++; o.Add(new Tok(T.Id, s[st..i])); continue; }
                if (!double.TryParse(txt, NumberStyles.Float, Inv, out var v)) throw new ScriptError(line, $"\"{txt}\" isn't a number");
                o.Add(new Tok(T.Num, txt, v)); continue;
            }
            if (char.IsLetter(c) || c == '_') {
                int st = i; while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                o.Add(new Tok(T.Id, s[st..i])); continue;
            }
            if (c == '"' || c == '\'') {
                i++; var sb = new StringBuilder();
                while (i < s.Length && s[i] != c) { if (s[i] == '\\' && i + 1 < s.Length) { i++; sb.Append(s[i] == 'n' ? '\n' : s[i]); } else sb.Append(s[i]); i++; }
                if (i >= s.Length) throw new ScriptError(line, "a text in quotes isn't closed");
                i++; o.Add(new Tok(T.Str, sb.ToString())); continue;
            }
            string[] two = { "==", "!=", "<=", ">=", "&&", "||", "+=", "-=", "*=", "/=" };
            var op2 = i + 1 < s.Length ? s.Substring(i, 2) : "";
            if (two.Contains(op2)) { o.Add(new Tok(T.Op, op2)); i += 2; continue; }
            if ("+-*/%()<>,={}.!".IndexOf(c) >= 0) { o.Add(new Tok(T.Op, c.ToString())); i++; continue; }
            throw new ScriptError(line, $"unexpected \"{c}\"");
        }
        o.Add(new Tok(T.End, ""));
        return o;
    }

    /* =================== syntax tree =================== */
    abstract record Expr(int Line);
    sealed record NumE(int Line, double V) : Expr(Line);
    sealed record StrE(int Line, string V) : Expr(Line);
    sealed record VarE(int Line, string Name) : Expr(Line);
    sealed record CallE(int Line, string Name, List<Expr> Args) : Expr(Line);
    sealed record MemberE(int Line, Expr Of, string Name) : Expr(Line);
    sealed record UnE(int Line, string Op, Expr A) : Expr(Line);
    sealed record BinE(int Line, string Op, Expr A, Expr B) : Expr(Line);

    abstract record Stmt(int Line);
    sealed record CmdS(int Line, List<(string Name, List<Expr> Args, List<string> Raw)> Calls) : Stmt(Line);
    sealed record SetS(int Line, string Name, string Op, Expr Value, bool Declare) : Stmt(Line);
    sealed record IfS(int Line, List<(Expr? Cond, List<Stmt> Body)> Branches) : Stmt(Line);
    sealed record WhileS(int Line, Expr? Cond, List<Stmt> Body) : Stmt(Line);       // Cond null: Loop
    sealed record RepeatS(int Line, Expr Times, List<Stmt> Body) : Stmt(Line);
    sealed record FlowS(int Line, string What) : Stmt(Line);                       // break / continue

    /* =================== names =================== */
    static readonly Dictionary<string, int> WalkKeys = new(StringComparer.OrdinalIgnoreCase) {
        ["Straight"] = 26, ["Forward"] = 26, ["Forwards"] = 26, ["Backwards"] = 22, ["Backward"] = 22, ["Back"] = 22, ["Left"] = 4, ["Right"] = 7,
    };
    static readonly Dictionary<string, int> PadButtons = new(StringComparer.OrdinalIgnoreCase) {
        ["A"] = 0, ["Cross"] = 0, ["B"] = 1, ["Circle"] = 1, ["X"] = 2, ["Square"] = 2, ["Y"] = 3, ["Triangle"] = 3,
        ["LB"] = 4, ["L1"] = 4, ["RB"] = 5, ["R1"] = 5, ["LT"] = 6, ["L2"] = 6, ["RT"] = 7, ["R2"] = 7,
        ["Back"] = 8, ["Select"] = 8, ["Share"] = 8, ["View"] = 8, ["Start"] = 9, ["Options"] = 9, ["Menu"] = 9,
        ["LS"] = 10, ["L3"] = 10, ["RS"] = 11, ["R3"] = 11, ["Up"] = 12, ["Down"] = 13, ["Left"] = 14, ["Right"] = 15, ["Home"] = 16, ["Guide"] = 16,
    };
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
    // command -> (min args, max args, can be held / joined with +)
    static readonly Dictionary<string, (int min, int max, bool hold)> Commands = BuildCommands();
    static Dictionary<string, (int, int, bool)> BuildCommands() {
        var d = new Dictionary<string, (int, int, bool)>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in WalkKeys.Keys) d["Walk." + w] = (1, 1, true);
        d["Key"] = d["Hold"] = (1, 2, true); d["Press"] = (1, 1, false);
        d["Jump"] = (0, 2, false); d["ShiftLock"] = (1, 2, false); d["Stall"] = d["Wait"] = d["Sleep"] = (1, 1, false);
        d["Click"] = d["RightClick"] = d["MiddleClick"] = (0, 2, false); d["Click.Centre"] = d["Click.Center"] = (0, 0, false);
        d["Click.Px"] = d["RightClick.Px"] = (2, 2, false);
        d["Mouse.Move"] = (2, 2, false); d["Mouse.Down"] = d["Mouse.Up"] = (0, 1, false); d["Scroll"] = (1, 1, false);
        d["Camera.Rotate"] = d["Camera.Turn"] = (1, 2, false); d["Camera.Zoom"] = (1, 1, false); d["Camera.Sensitivity"] = (1, 1, false);
        foreach (var b in PadButtons.Keys) d["Pad." + b] = (0, 1, true);
        d["Pad.LeftStick"] = d["Pad.RightStick"] = (3, 3, true); d["Pad.Off"] = (0, 0, false);
        d["Print"] = d["Log"] = (0, 20, false); d["Stop"] = (0, 0, false);
        return d;
    }
    public static IEnumerable<string> CommandNames => Commands.Keys;
    public static IEnumerable<string> KeyNames => Keys.Keys;
    public static readonly string[] FunctionNames = { "GetScreenSize", "GetRobloxSize", "Random", "Abs", "Min", "Max", "Round", "Floor", "Ceil", "Sqrt" };
    public static readonly string[] ValueNames = { "ScreenWidth", "ScreenHeight", "RobloxWidth", "RobloxHeight", "Time", "true", "false" };
    public static readonly string[] Keywords = { "if", "else", "while", "repeat", "loop", "var", "local", "break", "continue", "and", "or", "not" };

    /* =================== parsing =================== */
    sealed class P(List<Tok> t, int line) {
        public int I; public readonly int Line = line;
        public Tok Peek(int k = 0) => t[Math.Min(I + k, t.Count - 1)];
        public Tok Next() => t[Math.Min(I++, t.Count - 1)];
        public bool Is(string op) => Peek().K == T.Op && Peek().V == op;
        public bool IsWord(string w) => Peek().K == T.Id && Peek().V.Equals(w, StringComparison.OrdinalIgnoreCase);
        public void Eat(string op) { if (!Is(op)) throw new ScriptError(Line, $"expected \"{op}\"" + (Peek().K == T.End ? " at the end of the line" : $" before \"{Peek().V}\"")); I++; }
        public bool AtEnd => Peek().K == T.End;
    }

    static List<Stmt> Parse(string text) {
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        int i = 0;
        return Block(lines, ref i, false, 0);
    }
    /// the first mistake, or null
    public static ScriptError? Check(string text) { try { Parse(text); return null; } catch (ScriptError e) { return e; } }

    // a line's tokens; a trailing { opens a block
    static (P p, bool opens) LineOf(string s, int n) {
        var toks = Lex(s, n);
        bool opens = toks.Count >= 2 && toks[^2] is { K: T.Op, V: "{" };
        if (opens) toks.RemoveAt(toks.Count - 2);
        return (new P(toks, n), opens);
    }
    static bool Blank(string s, int n) => Lex(s, n).Count == 1;

    static List<Stmt> Block(string[] lines, ref int i, bool inner, int openLine) {
        var list = new List<Stmt>();
        while (i < lines.Length) {
            int n = i + 1; var src = lines[i++];
            var (p, opens) = LineOf(src, n);
            if (p.AtEnd && !opens) continue;
            if (p.Is("}")) {
                if (!inner) throw new ScriptError(n, "} without a { before it");
                // "} else {": the rest of this line is read again by the if
                if (p.Peek(1).K != T.End) { i--; lines[i] = "\u0001" + src[(src.IndexOf('}') + 1)..]; }
                return list;
            }
            list.Add(Statement(p, opens, lines, ref i, n));
        }
        if (inner) throw new ScriptError(openLine, "this { is never closed with }");
        return list;
    }

    static List<Stmt> Body(string[] lines, ref int i, bool opens, int n, string what) {
        if (!opens) { // the { on the next line
            while (i < lines.Length && Blank(lines[i], i + 1)) i++;
            if (i >= lines.Length || lines[i].Trim().TrimStart('\u0001') != "{") throw new ScriptError(n, $"expected {{ after {what}");
            i++;
        }
        return Block(lines, ref i, true, n);
    }

    static Stmt Statement(P p, bool opens, string[] lines, ref int i, int n) {
        if (p.IsWord("if")) {
            p.Next();
            var branches = new List<(Expr?, List<Stmt>)>();
            var cond = Expression(p); End(p);
            branches.Add((cond, Body(lines, ref i, opens, n, "if")));
            // else / else if: on the line that closed the block ("} else {") or the next one
            while (true) {
                int j = i;
                while (j < lines.Length && Blank(lines[j], j + 1)) j++;
                if (j >= lines.Length) break;
                var (q, qo) = LineOf(lines[j], j + 1);
                if (!q.IsWord("else")) break;
                i = j + 1; q.Next();
                if (q.IsWord("if")) { q.Next(); var c = Expression(q); End(q); branches.Add((c, Body(lines, ref i, qo, j + 1, "else if"))); continue; }
                End(q);
                branches.Add((null, Body(lines, ref i, qo, j + 1, "else")));
                break;
            }
            return new IfS(n, branches);
        }
        if (p.IsWord("else")) throw new ScriptError(n, "else without an if before it");
        if (p.IsWord("while")) { p.Next(); var c = Expression(p); End(p); return new WhileS(n, c, Body(lines, ref i, opens, n, "while")); }
        if (p.IsWord("loop")) { p.Next(); End(p); return new WhileS(n, null, Body(lines, ref i, opens, n, "Loop")); }
        if (p.IsWord("repeat")) { p.Next(); var times = Expression(p); End(p); return new RepeatS(n, times, Body(lines, ref i, opens, n, "Repeat")); }
        if (opens) throw new ScriptError(n, "{ only follows if, else, while, Repeat or Loop");
        if (p.IsWord("break") || p.IsWord("continue")) { var w = p.Next().V.ToLowerInvariant(); if (p.Is("(")) { p.Next(); p.Eat(")"); } End(p); return new FlowS(n, w); }
        if (p.IsWord("var") || p.IsWord("local")) {
            p.Next(); var name = p.Next(); if (name.K != T.Id) throw new ScriptError(n, "var needs a name");
            CheckName(name.V, n);
            p.Eat("="); var v = Expression(p); End(p);
            return new SetS(n, name.V, "=", v, true);
        }
        if (p.Peek().K == T.Id && p.Peek(1).K == T.Op && p.Peek(1).V is "=" or "+=" or "-=" or "*=" or "/=") {
            var name = p.Next().V; CheckName(name, n); var op = p.Next().V; var v = Expression(p); End(p);
            return new SetS(n, name, op, v, false);
        }
        // commands, joined with +
        var calls = new List<(string, List<Expr>, List<string>)>(); string prefix = "";
        while (true) {
            var (name, args, raw) = CommandCall(p, prefix);
            calls.Add((name, args, raw));
            prefix = name.Contains('.') ? name[..name.LastIndexOf('.')] : "";
            if (!p.Is("+")) break;
            p.Next();
            if (!Commands[name].hold) throw new ScriptError(n, $"{name} can't be joined with + (only holds: Walk, Key, Pad)");
        }
        if (calls.Count > 1 && !Commands[calls[^1].Item1].hold) throw new ScriptError(n, $"{calls[^1].Item1} can't be joined with + (only holds: Walk, Key, Pad)");
        End(p);
        return new CmdS(n, calls);
    }
    static void CheckName(string name, int n) {
        if (ValueNames.Contains(name, StringComparer.OrdinalIgnoreCase) || Keywords.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ScriptError(n, $"\"{name}\" is built in: pick another name");
    }
    static void End(P p) { if (!p.AtEnd) throw new ScriptError(p.Line, $"unexpected \"{p.Peek().V}\""); }

    static (string, List<Expr>, List<string>) CommandCall(P p, string prefix) {
        var first = p.Next();
        if (first.K != T.Id) throw new ScriptError(p.Line, first.K == T.End ? "a command is missing" : $"unexpected \"{first.V}\"");
        var name = first.V;
        while (p.Is(".") && p.Peek(1).K == T.Id) { p.Next(); name += "." + p.Next().V; }
        if (!Commands.ContainsKey(name) && prefix != "" && Commands.ContainsKey(prefix + "." + name)) name = prefix + "." + name;
        if (!Commands.TryGetValue(name, out var spec)) {
            if (name.StartsWith("Walk.", StringComparison.OrdinalIgnoreCase)) throw new ScriptError(p.Line, $"{name}? Use Walk.Straight, Walk.Backwards, Walk.Left or Walk.Right");
            if (name.StartsWith("Pad.", StringComparison.OrdinalIgnoreCase)) throw new ScriptError(p.Line, $"unknown gamepad button \"{name[4..]}\"");
            if (FunctionNames.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new ScriptError(p.Line, $"{name}() gives a value: use it in something, e.g. var size = {name}()");
            throw new ScriptError(p.Line, $"unknown command \"{name}\"");
        }
        name = Commands.Keys.First(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)); // its own spelling
        var args = new List<Expr>(); var raw = new List<string>();
        if (p.Is("(")) {
            p.Next();
            if (!p.Is(")")) while (true) {
                // Key(E) / Key(Space): a bare key name, read as the key unless it's a variable
                raw.Add(p.Peek().K is T.Id or T.Num && p.Peek(1).K == T.Op && p.Peek(1).V is "," or ")" ? p.Peek().V : "");
                args.Add(Expression(p));
                if (p.Is(",")) { p.Next(); continue; }
                p.Eat(")"); break;
            }
            else p.Next();
        }
        if (args.Count < spec.min || args.Count > spec.max)
            throw new ScriptError(p.Line, $"{name} takes {(spec.min == spec.max ? spec.min.ToString() : spec.min + " to " + spec.max)} value{(spec.max == 1 ? "" : "s")}, not {args.Count}");
        if (name is "Key" or "Hold" or "Press") {
            var k = raw[0] != "" ? raw[0] : args[0] is StrE s ? s.V : "";
            if (k != "" && !Keys.ContainsKey(k) && args[0] is not VarE) throw new ScriptError(p.Line, $"unknown key \"{k}\"");
        }
        if (name is "Click" or "RightClick" or "MiddleClick" && args.Count == 1) throw new ScriptError(p.Line, $"{name} takes no values (the middle) or two: across, down (0 to 1)");
        return (name, args, raw);
    }

    // or < and < compare < + - < * / % < unary < member
    static Expr Expression(P p) => Or(p);
    static Expr Or(P p) { var a = And(p); while (p.IsWord("or") || p.Is("||")) { p.Next(); a = new BinE(p.Line, "or", a, And(p)); } return a; }
    static Expr And(P p) { var a = Cmp(p); while (p.IsWord("and") || p.Is("&&")) { p.Next(); a = new BinE(p.Line, "and", a, Cmp(p)); } return a; }
    static Expr Cmp(P p) {
        var a = Add(p);
        while (p.Peek().K == T.Op && p.Peek().V is "==" or "!=" or "<" or "<=" or ">" or ">=") { var op = p.Next().V; a = new BinE(p.Line, op, a, Add(p)); }
        return a;
    }
    static Expr Add(P p) {
        var a = Mul(p);
        while (p.Peek().K == T.Op && p.Peek().V is "+" or "-") { var op = p.Next().V; a = new BinE(p.Line, op, a, Mul(p)); }
        return a;
    }
    static Expr Mul(P p) { var a = Un(p); while (p.Peek().K == T.Op && p.Peek().V is "*" or "/" or "%") { var op = p.Next().V; a = new BinE(p.Line, op, a, Un(p)); } return a; }
    static Expr Un(P p) {
        if (p.Is("-")) { p.Next(); return new UnE(p.Line, "-", Un(p)); }
        if (p.Is("!") || p.IsWord("not")) { p.Next(); return new UnE(p.Line, "not", Un(p)); }
        return Post(p);
    }
    static Expr Post(P p) {
        var t = p.Next(); Expr e;
        switch (t.K) {
            case T.Num: e = new NumE(p.Line, t.N); break;
            case T.Str: e = new StrE(p.Line, t.V); break;
            case T.Id:
                if (p.Is("(")) {
                    p.Next(); var args = new List<Expr>();
                    if (!p.Is(")")) while (true) { args.Add(Expression(p)); if (p.Is(",")) { p.Next(); continue; } p.Eat(")"); break; }
                    else p.Next();
                    if (!FunctionNames.Contains(t.V, StringComparer.OrdinalIgnoreCase)) throw new ScriptError(p.Line, Commands.ContainsKey(t.V) ? $"{t.V} is a command: put it on its own line" : $"unknown function \"{t.V}\"");
                    e = new CallE(p.Line, t.V, args);
                } else e = new VarE(p.Line, t.V);
                break;
            case T.Op when t.V == "(":
                e = Expression(p); p.Eat(")"); break;
            default:
                throw new ScriptError(p.Line, t.K == T.End ? "a value is missing at the end of the line" : $"unexpected \"{t.V}\"");
        }
        while (p.Is(".") && p.Peek(1).K == T.Id) { p.Next(); e = new MemberE(p.Line, e, p.Next().V); }
        return e;
    }

    /* =================== running =================== */
    public readonly record struct Size(double Width, double Height) { public override string ToString() => $"{Width.ToString(Inv)} x {Height.ToString(Inv)}"; }

    public sealed class Run {
        public uint Pid; public string Name = ""; public int Line; public string Note = ""; public bool Done; public string Error = ""; public int ErrorLine;
        public readonly List<string> Output = new();
        internal CancellationTokenSource Cts = new();
        internal readonly HashSet<int> HeldKeys = new(); internal readonly HashSet<int> HeldPad = new(); internal readonly HashSet<int> HeldMouse = new();
        internal bool PadUsed; internal bool ShiftLock; internal double Sensitivity = 1; internal double MX = .5, MY = .5;
        internal readonly Dictionary<string, object> Vars = new(StringComparer.OrdinalIgnoreCase);
        internal readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        internal readonly Random Rng = new();
        internal long Spins;
        public void Stop() => Cts.Cancel();
    }
    sealed class StopSignal : Exception { }
    sealed class LoopSignal(bool brk) : Exception { public bool Break = brk; }

    static readonly object mu = new();
    static readonly List<Run> runs = new();
    public static event Action? Changed;
    public static event Action<Run>? Ended;
    public static event Action<Run, string>? Printed;
    static void Fire() { try { Changed?.Invoke(); } catch { } }
    public static List<Run> Running() { lock (mu) return runs.Where(r => !r.Done).ToList(); }
    public static void StopAll() { foreach (var r in Running()) r.Stop(); }

    /// Starts the script on each WebClient (each one runs it on its own). Throws ScriptError for a mistake.
    public static void Start(string text, IEnumerable<(uint pid, string name)> targets) {
        var prog = Parse(text); // mistakes are found before anything is sent
        foreach (var (pid, name) in targets) {
            var r = new Run { Pid = pid, Name = name };
            lock (mu) { runs.RemoveAll(x => x.Done); runs.Add(r); }
            _ = Task.Run(async () => {
                try { await Exec(r, prog); r.Note = "finished"; }
                catch (OperationCanceledException) { r.Note = "stopped"; }
                catch (StopSignal) { r.Note = "stopped by Stop()"; }
                catch (LoopSignal) { r.Error = $"Line {r.Line}: Break / Continue outside a loop"; r.ErrorLine = r.Line; }
                catch (ScriptError e) { r.Error = e.Message; r.ErrorLine = e.LineNo; }
                catch (Exception e) { r.Error = $"Line {r.Line}: {e.Message}"; r.ErrorLine = r.Line; }
                finally { try { Release(r); } catch { } r.Done = true; Fire(); try { Ended?.Invoke(r); } catch { } }
            });
        }
        Fire();
    }

    static void Send(Run r, params string[] lines) {
        if (!WebClient.Input(r.Pid, lines)) throw new Exception("this WebClient has no background input (update the WebClient and start it again)");
    }
    static string F(double v) => v.ToString("0.####", Inv);
    static async Task Delay(Run r, double s) {
        if (s > 0) await Task.Delay(TimeSpan.FromSeconds(s), r.Cts.Token);
        else r.Cts.Token.ThrowIfCancellationRequested();
    }

    static async Task Exec(Run r, List<Stmt> prog) {
        foreach (var st in prog) {
            r.Cts.Token.ThrowIfCancellationRequested();
            if (!WebClient.Is(r.Pid) && !Procs.IsWebClient(r.Pid)) throw new Exception("the WebClient closed");
            if (r.Line != st.Line) { r.Line = st.Line; Fire(); }
            if (++r.Spins % 2000 == 0) await Task.Delay(1, r.Cts.Token); // a loop that never waits must not lock up the PC
            switch (st) {
                case CmdS c: await Command(r, c); break;
                case SetS s: {
                    var v = Eval(r, s.Value);
                    if (s.Op != "=" && !r.Vars.ContainsKey(s.Name)) throw new ScriptError(s.Line, $"\"{s.Name}\" has no value yet");
                    r.Vars[s.Name] = s.Op == "=" ? v : Arith(s.Op[..1], r.Vars[s.Name], v, s.Line);
                    break;
                }
                case IfS i:
                    foreach (var (cond, body) in i.Branches)
                        if (cond == null || Truth(Eval(r, cond))) { await Exec(r, body); break; }
                    break;
                case WhileS w:
                    while (w.Cond == null || Truth(Eval(r, w.Cond))) {
                        try { await Exec(r, w.Body); } catch (LoopSignal ls) { if (ls.Break) break; }
                        await Task.Yield();
                    }
                    break;
                case RepeatS rep: {
                    var times = Number(Eval(r, rep.Times), rep.Line, "Repeat's count");
                    for (long k = 0; k < (long)times; k++) {
                        try { await Exec(r, rep.Body); } catch (LoopSignal ls) { if (ls.Break) break; }
                    }
                    break;
                }
                case FlowS f: throw new LoopSignal(f.What == "break");
            }
        }
    }

    /* ---------- values ---------- */
    static object Eval(Run r, Expr e) {
        switch (e) {
            case NumE n: return n.V;
            case StrE s: return s.V;
            case VarE v: {
                switch (v.Name.ToLowerInvariant()) {
                    case "true": return true;
                    case "false": return false;
                    case "time": return r.Clock.Elapsed.TotalSeconds;
                    case "screenwidth": return Screen().Width;
                    case "screenheight": return Screen().Height;
                    case "robloxwidth": return WindowSize(r.Pid).Width;
                    case "robloxheight": return WindowSize(r.Pid).Height;
                }
                if (r.Vars.TryGetValue(v.Name, out var val)) return val;
                throw new ScriptError(v.Line, $"\"{v.Name}\" has no value (set it first: var {v.Name} = ...)");
            }
            case MemberE m: {
                var of = Eval(r, m.Of);
                if (of is Size sz) return m.Name.ToLowerInvariant() switch {
                    "x" or "width" or "w" => sz.Width, "y" or "height" or "h" => sz.Height,
                    _ => throw new ScriptError(m.Line, $"a size has .X and .Y (or .Width and .Height), not .{m.Name}"),
                };
                throw new ScriptError(m.Line, $".{m.Name} only works on a size (GetScreenSize() / GetRobloxSize())");
            }
            case UnE u: { var a = Eval(r, u.A); return u.Op == "-" ? -Number(a, u.Line) : !Truth(a); }
            case BinE b: {
                if (b.Op == "and") return Truth(Eval(r, b.A)) && Truth(Eval(r, b.B));
                if (b.Op == "or") return Truth(Eval(r, b.A)) || Truth(Eval(r, b.B));
                var x = Eval(r, b.A); var y = Eval(r, b.B);
                return b.Op switch {
                    "==" => Same(x, y), "!=" => !Same(x, y),
                    "<" => Number(x, b.Line) < Number(y, b.Line), "<=" => Number(x, b.Line) <= Number(y, b.Line),
                    ">" => Number(x, b.Line) > Number(y, b.Line), ">=" => Number(x, b.Line) >= Number(y, b.Line),
                    _ => Arith(b.Op, x, y, b.Line),
                };
            }
            case CallE c: {
                var a = c.Args.Select(x => Eval(r, x)).ToList();
                double N(int k) => k < a.Count ? Number(a[k], c.Line) : throw new ScriptError(c.Line, $"{c.Name} needs {k + 1} value{(k == 0 ? "" : "s")}");
                switch (c.Name.ToLowerInvariant()) {
                    case "getscreensize": return Screen();
                    case "getrobloxsize": return WindowSize(r.Pid);
                    case "random": {
                        if (a.Count == 0) return r.Rng.NextDouble();
                        double lo = a.Count > 1 ? N(0) : 0, hi = a.Count > 1 ? N(1) : N(0); if (hi < lo) (lo, hi) = (hi, lo);
                        return lo == Math.Floor(lo) && hi == Math.Floor(hi) ? (double)r.Rng.NextInt64((long)lo, (long)hi + 1) : lo + r.Rng.NextDouble() * (hi - lo);
                    }
                    case "abs": return Math.Abs(N(0));
                    case "min": return a.Count == 0 ? 0.0 : a.Select(x => Number(x, c.Line)).Min();
                    case "max": return a.Count == 0 ? 0.0 : a.Select(x => Number(x, c.Line)).Max();
                    case "round": return Math.Round(N(0), a.Count > 1 ? (int)Math.Clamp(N(1), 0, 10) : 0, MidpointRounding.AwayFromZero);
                    case "floor": return Math.Floor(N(0));
                    case "ceil": return Math.Ceiling(N(0));
                    case "sqrt": return Math.Sqrt(N(0));
                }
                throw new ScriptError(c.Line, $"unknown function \"{c.Name}\"");
            }
        }
        throw new ScriptError(e.Line, "can't work that out");
    }
    static double Number(object v, int line, string what = "that") => v switch {
        double d => d, bool b => b ? 1 : 0,
        string s when double.TryParse(s, NumberStyles.Float, Inv, out var d) => d,
        _ => throw new ScriptError(line, $"{what} should be a number, not {Show(v)}"),
    };
    static bool Truth(object v) => v switch { bool b => b, double d => d != 0, string s => s != "", _ => true };
    static bool Same(object a, object b) => a is double x && b is double y ? Math.Abs(x - y) < 1e-9 : string.Equals(Show(a), Show(b), StringComparison.OrdinalIgnoreCase);
    static object Arith(string op, object a, object b, int line) {
        if (op == "+" && (a is string || b is string)) return Show(a) + Show(b);
        if (a is Size sa && b is Size sb) return op switch { "+" => new Size(sa.Width + sb.Width, sa.Height + sb.Height), "-" => new Size(sa.Width - sb.Width, sa.Height - sb.Height), _ => throw new ScriptError(line, $"can't {op} two sizes") };
        if (a is Size s1) { double k = Number(b, line); return op switch { "*" => new Size(s1.Width * k, s1.Height * k), "/" when k != 0 => new Size(s1.Width / k, s1.Height / k), _ => throw new ScriptError(line, $"can't {op} a size and {Show(b)}") }; }
        double x = Number(a, line), y = Number(b, line);
        return op switch {
            "+" => x + y, "-" => x - y, "*" => x * y,
            "/" => y == 0 ? throw new ScriptError(line, "dividing by 0") : x / y,
            "%" => y == 0 ? throw new ScriptError(line, "dividing by 0") : x % y,
            _ => throw new ScriptError(line, $"unknown {op}"),
        };
    }
    public static string Show(object v) => v switch { double d => d.ToString("0.###", Inv), bool b => b ? "true" : "false", string s => s, Size s => s.ToString(), _ => v?.ToString() ?? "" };

    /* ---------- sizes (Windows) ---------- */
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    static Size Screen() => OperatingSystem.IsWindows() ? new Size(GetSystemMetrics(0), GetSystemMetrics(1)) : new Size(0, 0);
    /// the WebClient's window: its picture size in pixels (a hidden headless window too)
    public static Size WindowSize(uint pid) {
        if (!OperatingSystem.IsWindows()) return new Size(0, 0);
        Rect best = default; long area = 0;
        EnumWindows((h, _) => {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid && GetWindow(h, 4 /* GW_OWNER */) == IntPtr.Zero && GetClientRect(h, out var rc)) {
                long a = (long)(rc.R - rc.L) * (rc.B - rc.T);
                if (a > area) { area = a; best = rc; }
            }
            return true;
        }, IntPtr.Zero);
        return new Size(best.R - best.L, best.B - best.T);
    }

    /* ---------- the commands ---------- */
    static async Task Command(Run r, CmdS c) {
        if (c.Calls.Count > 1 || Commands[c.Calls[0].Name].hold) {
            var holds = new List<(string kind, int code, double x, double y, double secs)>();
            foreach (var (name, args, raw) in c.Calls) holds.Add(HoldOf(r, name, args, raw, c.Line));
            await HoldAll(r, holds);
            return;
        }
        var (n, a, rw) = c.Calls[0];
        double N(int k, double def = double.NaN) => k < a.Count ? Number(Eval(r, a[k]), c.Line) : !double.IsNaN(def) ? def : throw new ScriptError(c.Line, $"{n} needs a value");
        double Secs(int k, double def) { var v = N(k, def); if (v < 0 || v > 86400) throw new ScriptError(c.Line, "the time should be 0 to 86400 seconds"); return v; }
        double Frac(int k) { var v = N(k); if (v < 0 || v > 1) throw new ScriptError(c.Line, $"{F(v)} should be from 0 to 1 (0.5 is the middle)"); return v; }
        switch (n) {
            case "Jump": {
                long times = (long)N(0, 1); double gap = Secs(1, 0.6);
                for (long k = 0; k < times; k++) { await HoldAll(r, [("key", 44, 0, 0, 0.12)]); if (k < times - 1) await Delay(r, Math.Max(0, gap - 0.12)); }
                break;
            }
            case "ShiftLock": {
                bool on = Truth(Eval(r, a[0])); double secs = Secs(1, 0);
                await SetShiftLock(r, on);
                if (secs > 0) { await Delay(r, secs); await SetShiftLock(r, !on); }
                break;
            }
            case "Stall": case "Wait": case "Sleep": await Delay(r, Secs(0, 0)); break;
            case "Press": await HoldAll(r, [HoldOf(r, "Key", a, rw, c.Line)]); break;
            case "Click": case "RightClick": case "MiddleClick": case "Click.Centre": case "Click.Center": {
                int button = n == "RightClick" ? 3 : n == "MiddleClick" ? 2 : 1;
                await Click(r, button, a.Count == 2 ? Frac(0) : .5, a.Count == 2 ? Frac(1) : .5);
                break;
            }
            case "Click.Px": case "RightClick.Px": {
                var sz = WindowSize(r.Pid); if (sz.Width <= 0) throw new ScriptError(c.Line, "couldn't find the WebClient's window size");
                double px = N(0), py = N(1), x = px / sz.Width, y = py / sz.Height;
                if (x < 0 || x > 1 || y < 0 || y > 1) throw new ScriptError(c.Line, $"{F(px)}, {F(py)} is outside the window ({sz})");
                await Click(r, n == "RightClick.Px" ? 3 : 1, x, y);
                break;
            }
            case "Mouse.Move": r.MX = Frac(0); r.MY = Frac(1); Send(r, $"mouse move {F(r.MX)} {F(r.MY)}"); break;
            case "Mouse.Down": case "Mouse.Up": {
                int b = (int)N(0, 1); if (b is < 1 or > 3) throw new ScriptError(c.Line, "the button is 1 (left), 2 (middle) or 3 (right)");
                bool down = n == "Mouse.Down";
                Send(r, $"mouse {(down ? "down" : "up")} {b} {F(r.MX)} {F(r.MY)}");
                if (down) r.HeldMouse.Add(b); else r.HeldMouse.Remove(b);
                break;
            }
            case "Scroll": Send(r, $"wheel {F(N(0))}"); break;
            case "Camera.Zoom": { // in = positive, a notch at a time so each one counts
                var notches = N(0); int steps = (int)Math.Min(100, Math.Abs(Math.Round(notches)));
                for (int k = 0; k < steps; k++) { Send(r, $"wheel {(notches > 0 ? 1 : -1)}"); await Delay(r, 0.03); }
                break;
            }
            case "Camera.Sensitivity": { var s = N(0); if (s <= 0 || s > 20) throw new ScriptError(c.Line, "sensitivity should be above 0 (Roblox's default is 1)"); r.Sensitivity = s; break; }
            case "Camera.Rotate": case "Camera.Turn": await Rotate(r, N(0), N(1, 0)); break;
            case "Pad.Off": Send(r, "pad off"); r.PadUsed = false; r.HeldPad.Clear(); break;
            case "Print": case "Log": {
                var text = string.Concat(a.Select(x => Show(Eval(r, x))));
                r.Note = text; lock (r.Output) { r.Output.Add(text); if (r.Output.Count > 200) r.Output.RemoveAt(0); }
                try { Printed?.Invoke(r, text); } catch { }
                Fire();
                break;
            }
            case "Stop": throw new StopSignal();
        }
    }

    static (string, int, double, double, double) HoldOf(Run r, string name, List<Expr> a, List<string> raw, int line) {
        double N(int k, double def = double.NaN) => k < a.Count ? Number(Eval(r, a[k]), line) : !double.IsNaN(def) ? def : throw new ScriptError(line, $"{name} needs a value");
        double Secs(int k, double def) { var v = N(k, def); if (v < 0 || v > 86400) throw new ScriptError(line, "the time should be 0 to 86400 seconds"); return v; }
        if (name.StartsWith("Walk.")) return ("key", WalkKeys[name[5..]], 0, 0, Secs(0, 0));
        if (name is "Key" or "Hold" or "Press") {
            // Key(E): the key E, unless E is one of your variables
            var k = raw.Count > 0 && raw[0] != "" && !r.Vars.ContainsKey(raw[0]) ? raw[0] : Show(Eval(r, a[0]));
            if (!Keys.TryGetValue(k, out var sc)) throw new ScriptError(line, $"unknown key \"{k}\"");
            return ("key", sc, 0, 0, Secs(1, 0.08));
        }
        if (name is "Pad.LeftStick" or "Pad.RightStick") {
            double x = N(0), y = N(1);
            if (x < -1 || x > 1 || y < -1 || y > 1) throw new ScriptError(line, "the stick goes from -1 to 1 each way");
            return ("stick", name == "Pad.LeftStick" ? 0 : 2, x, y, Secs(2, 0));
        }
        if (name.StartsWith("Pad.")) return ("pad", PadButtons[name[4..]], 0, 0, Secs(0, 0.1));
        throw new ScriptError(line, $"{name} can't be held");
    }

    static async Task Click(Run r, int button, double x, double y) {
        r.MX = x; r.MY = y;
        Send(r, $"mouse move {F(x)} {F(y)}", $"mouse down {button} {F(x)} {F(y)}");
        await Delay(r, 0.06);
        Send(r, $"mouse up {button} {F(x)} {F(y)}");
    }

    /// Turns the camera like a right-mouse drag: Roblox's camera turns 0.5° across / 0.385° up and down per pixel at
    /// sensitivity 1. Long turns go in pieces from the middle, so the pointer never leaves the picture.
    static async Task Rotate(Run r, double right, double up) {
        double px = right / (0.5 * r.Sensitivity), py = -up / (0.385 * r.Sensitivity);
        const double chunk = 120;
        while (Math.Abs(px) > 0.5 || Math.Abs(py) > 0.5) {
            double cx = Math.Clamp(px, -chunk, chunk), cy = Math.Clamp(py, -chunk, chunk);
            Send(r, "mouse warp 0.5 0.5", "mouse down 3 0.5 0.5");
            r.HeldMouse.Add(3);
            await Delay(r, 0.03);
            const int steps = 6;
            for (int k = 0; k < steps; k++) { Send(r, $"mouse rel {F(cx / steps)} {F(cy / steps)}"); await Delay(r, 0.016); }
            Send(r, "mouse up 3 0.5 0.5");
            r.HeldMouse.Remove(3);
            px -= cx; py -= cy;
            await Delay(r, 0.03);
        }
        r.MX = r.MY = .5;
    }

    // shift lock toggles with Shift (when the game allows it); pressed only when it changes
    static async Task SetShiftLock(Run r, bool on) {
        if (r.ShiftLock == on) return;
        await HoldAll(r, [("key", 225, 0, 0, 0.08)]);
        r.ShiftLock = on;
    }

    /// presses every hold together, lets each go when its own time is up
    static async Task HoldAll(Run r, List<(string kind, int code, double x, double y, double secs)> holds) {
        foreach (var h in holds) Down(r, h);
        try {
            double t0 = 0;
            foreach (var h in holds.OrderBy(h => h.secs)) { await Delay(r, h.secs - t0); t0 = h.secs; Up(r, h); }
        } catch { foreach (var h in holds) try { Up(r, h); } catch { } throw; }
    }
    static void Down(Run r, (string kind, int code, double x, double y, double secs) h) {
        switch (h.kind) {
            case "key": Send(r, $"key down {h.code}"); r.HeldKeys.Add(h.code); break;
            case "pad": Send(r, $"pad button {h.code} 1"); r.HeldPad.Add(h.code); r.PadUsed = true; break;
            case "stick": Send(r, $"pad axis {h.code} {F(h.x)}", $"pad axis {h.code + 1} {F(h.y)}"); r.PadUsed = true; break;
        }
    }
    static void Up(Run r, (string kind, int code, double x, double y, double secs) h) {
        switch (h.kind) {
            case "key": Send(r, $"key up {h.code}"); r.HeldKeys.Remove(h.code); break;
            case "pad": Send(r, $"pad button {h.code} 0"); r.HeldPad.Remove(h.code); break;
            case "stick": Send(r, $"pad axis {h.code} 0", $"pad axis {h.code + 1} 0"); break;
        }
    }
    // nothing stays held after a script ends or is stopped
    static void Release(Run r) {
        foreach (var k in r.HeldKeys.ToList()) WebClient.Input(r.Pid, $"key up {k}");
        foreach (var b in r.HeldPad.ToList()) WebClient.Input(r.Pid, $"pad button {b} 0");
        foreach (var b in r.HeldMouse.ToList()) WebClient.Input(r.Pid, $"mouse up {b} {F(r.MX)} {F(r.MY)}");
        if (r.ShiftLock) { WebClient.Input(r.Pid, "key down 225"); Thread.Sleep(80); WebClient.Input(r.Pid, "key up 225"); r.ShiftLock = false; }
        if (r.PadUsed) WebClient.Input(r.Pid, "pad axis 0 0", "pad axis 1 0", "pad axis 2 0", "pad axis 3 0");
    }

    public const string Example =
        "-- don't run on small windows\n" +
        "if RobloxWidth < 640 {\n" +
        "  Print(\"window too small: \", GetRobloxSize())\n" +
        "  Stop()\n" +
        "}\n" +
        "\n" +
        "var laps = 3\n" +
        "Repeat(laps) {\n" +
        "  Walk.Straight(2)\n" +
        "  Jump(2)\n" +
        "  Walk.Straight(1.5)+Left(1.5)\n" +
        "  Camera.Rotate(90)\n" +
        "  Stall(1)\n" +
        "}\n" +
        "Click.Centre()\n" +
        "Pad.RT(1)\n";
}
