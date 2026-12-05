using System.Globalization;
using System.Text;

namespace Rhyolite.Core;

/* ======================= the rebuilt code ======================= */

sealed class Local {
    public string Own = "";
    public Local? Alias;
    public bool ByRef;
    public int Reg;
    public LocalStat? Decl;
    public string Name => Alias?.Name ?? Own;
}

abstract class Ex { }
sealed class Lit : Ex {
    public string Text = ""; public char Kind; public string? Str;
    public static readonly Lit True = new() { Text = "true", Kind = 'b' }, False = new() { Text = "false", Kind = 'b' }, Nil = new() { Text = "nil", Kind = 'n' };
}
sealed class Glob : Ex { public string Name = ""; }
sealed class Up : Ex { public string Name = ""; }
sealed class LRef : Ex { public Local L = null!; }
sealed class Idx : Ex { public Ex Obj = null!, Key = null!; }
sealed class CallE : Ex { public Ex Fn = null!; public List<Ex> Args = new(); public string? Method; public bool Multi; }
sealed class MethodRef : Ex { public Ex Obj = null!; public string Name = ""; }
sealed class Marker : Ex { public static readonly Marker Self = new(), Extra = new(); }
sealed class Bin : Ex { public string Op = ""; public Ex L = null!, R = null!; }
sealed class Un : Ex { public string Op = ""; public Ex E = null!; }
sealed class Vararg : Ex { public bool Multi; }
sealed class FuncE : Ex { public FuncResult F = null!; }
sealed class TableE : Ex {
    public List<(Ex? K, Ex V)> Items = new(); int next = 1;
    public void Field(Ex key, Ex v) => Items.Add((key, v));
    public void At(int n, Ex v) { if (n == next) { Items.Add((null, v)); next++; } else Items.Add((new Lit { Text = n.ToString(CultureInfo.InvariantCulture), Kind = 'd' }, v)); }
}

abstract class Stat { }
sealed class LocalStat : Stat { public List<Local> Names = new(); public List<Ex> Values = new(); public bool AsAssign, IsFunction; }
sealed class AssignStat : Stat { public List<Ex> Targets = new(); public List<Ex> Values = new(); }
sealed class CallStat : Stat { public CallE Call = null!; }
sealed class IfStat : Stat { public Ex Cond = null!; public List<Stat> Then = new(); public List<Stat>? Else; }
sealed class WhileStat : Stat { public Ex Cond = null!; public List<Stat> Body = new(); }
sealed class RepeatStat : Stat { public Ex Cond = null!; public List<Stat> Body = new(); }
sealed class NumForStat : Stat { public Local Var = null!; public Ex Start = null!, Limit = null!; public Ex? Step; public List<Stat> Body = new(); }
sealed class GenForStat : Stat { public List<Local> Vars = new(); public List<Ex> Exprs = new(); public List<Stat> Body = new(); }
sealed class ReturnStat : Stat { public List<Ex> Values = new(); }
sealed class BreakStat : Stat { }
sealed class ContinueStat : Stat { }
sealed class CommentStat : Stat { public string Text = ""; public bool Block; }

sealed class FuncResult { public List<Local> Params = new(); public bool Vararg; public List<Stat> Body = new(); public string? Name; }

static class X {
    public static Ex Not(Ex e) {
        if (e is Un { Op: "not" } u) return u.E;
        if (ReferenceEquals(e, Lit.True)) return Lit.False;
        if (ReferenceEquals(e, Lit.False)) return Lit.True;
        if (e is Bin { Op: "==" } b1) return new Bin { Op = "~=", L = b1.L, R = b1.R };
        if (e is Bin { Op: "~=" } b2) return new Bin { Op = "==", L = b2.L, R = b2.R };
        if (e is Bin { Op: "and" or "or" } bo && Flips(bo.L) && Flips(bo.R)) return new Bin { Op = bo.Op == "and" ? "or" : "and", L = Not(bo.L), R = Not(bo.R) };
        return new Un { Op = "not", E = e };
    }
    static bool Flips(Ex e) => e is Un { Op: "not" } || e is Bin { Op: "==" or "~=" } || ReferenceEquals(e, Lit.True) || ReferenceEquals(e, Lit.False) || (e is Bin { Op: "and" or "or" } b && Flips(b.L) && Flips(b.R));
    public static Ex And(Ex a, Ex b) => new Bin { Op = "and", L = a, R = b };
    public static Ex Or(Ex a, Ex b) => new Bin { Op = "or", L = a, R = b };
    public static Lit Str(byte[] s) => new() { Text = Printer.Str(s), Kind = 's', Str = Encoding.UTF8.GetString(s) };
    public static Lit Str(string s) => Str(Encoding.UTF8.GetBytes(s));
    public static Lit Num(double d) => new() { Text = Printer.Num(d), Kind = 'd' };
    public static bool Pure(Ex e) => e is Lit or FuncE || e is Vararg { Multi: false };
    public static bool IsIdent(string s) => s.Length > 0 && (char.IsAsciiLetter(s[0]) || s[0] == '_') && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_') && !Printer.Keywords.Contains(s);
}

/* ======================= printing ======================= */

sealed class Printer {
    public static readonly HashSet<string> Keywords = new() { "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "if", "in", "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while", "continue" };
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    const string Tab = "    ";

    public static string Num(double d) {
        if (double.IsNaN(d)) return "0 / 0";
        if (double.IsPositiveInfinity(d)) return "math.huge";
        if (double.IsNegativeInfinity(d)) return "-math.huge";
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CI);
        return d.ToString("R", CI).Replace("E", "e");
    }

    public static string Str(byte[] b) {
        string? text = null;
        try { text = new UTF8Encoding(false, true).GetString(b); } catch { }
        if (text != null && text.Length > 40 && text.Contains('\n') && !text.Any(ch => ch < 32 && ch != '\n' && ch != '\t')) {
            int level = 0; while (text.Contains("]" + new string('=', level) + "]")) level++;
            var eq = new string('=', level);
            return "[" + eq + "[" + (text.StartsWith('\n') ? "\n" : "") + text + "]" + eq + "]";
        }
        var sb = new StringBuilder("\"");
        if (text != null) {
            foreach (var ch in text) {
                switch (ch) {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32 || ch == 127) sb.Append('\\').Append(((int)ch).ToString("000", CI)); else sb.Append(ch);
                        break;
                }
            }
        } else {
            foreach (var by in b) {
                if (by == '\\') sb.Append("\\\\"); else if (by == '"') sb.Append("\\\""); else if (by == '\n') sb.Append("\\n");
                else if (by >= 32 && by < 127) sb.Append((char)by); else sb.Append('\\').Append(by.ToString("000", CI));
            }
        }
        return sb.Append('"').ToString();
    }

    static int Prec(string op) => op switch {
        "or" => 1, "and" => 2, "<" or ">" or "<=" or ">=" or "~=" or "==" => 3, ".." => 4, "+" or "-" => 5, "*" or "/" or "//" or "%" => 6, "^" => 8, _ => 9,
    };
    static string Ind(int n) => string.Concat(Enumerable.Repeat(Tab, n));

    public string E(Ex e, int ind, int prec = 0) {
        switch (e) {
            case Lit l: return l.Kind == 'd' && l.Text.StartsWith('-') && prec > 7 ? "(" + l.Text + ")" : l.Text;
            case Glob g: return g.Name;
            case Up u: return u.Name;
            case LRef r: return r.L.Name;
            case Vararg: return "...";
            case Marker: return "nil --[[ ? ]]";
            case Idx ix: {
                if (ix.Key is Lit { Kind: 's', Str: { } s } && X.IsIdent(s)) return Prefix(ix.Obj, ind) + "." + s;
                return Prefix(ix.Obj, ind) + "[" + E(ix.Key, ind) + "]";
            }
            case MethodRef m: return Prefix(m.Obj, ind) + "." + m.Name;
            case CallE c: {
                var args = List(c.Args, ind, multLast: true);
                if (c.Method != null && c.Fn is MethodRef mr) return Prefix(mr.Obj, ind) + ":" + c.Method + "(" + args + ")";
                return Prefix(c.Fn, ind) + "(" + args + ")";
            }
            case Bin b: {
                int p = Prec(b.Op); bool right = b.Op is ".." or "^";
                var s = E(b.L, ind, right ? p + 1 : p) + " " + b.Op + " " + E(b.R, ind, right ? p : p + 1);
                return p < prec ? "(" + s + ")" : s;
            }
            case Un u: {
                var inner = E(u.E, ind, 7);
                var s = u.Op == "not" ? "not " + inner : u.Op == "-" && inner.StartsWith('-') ? "- " + inner : u.Op + inner;
                return 7 < prec ? "(" + s + ")" : s;
            }
            case FuncE f: return "function" + Head(f.F) + "\n" + Block(f.F.Body, ind + 1) + Ind(ind) + "end";
            case TableE t: return Table(t, ind);
        }
        return "nil";
    }
    string Prefix(Ex e, int ind) => e is Glob or Up or LRef or Idx or CallE or MethodRef ? E(e, ind) : "(" + E(e, ind) + ")";

    static bool Single(Ex e) => e is CallE { Multi: false } || e is Vararg { Multi: false };
    public string List(List<Ex> l, int ind, bool multLast) {
        var parts = new List<string>();
        for (int i = 0; i < l.Count; i++) {
            var s = E(l[i], ind);
            if (multLast && i == l.Count - 1 && Single(l[i])) s = "(" + s + ")";
            parts.Add(s);
        }
        return string.Join(", ", parts);
    }

    string Table(TableE t, int ind) {
        if (t.Items.Count == 0) return "{}";
        var items = new List<string>();
        for (int i = 0; i < t.Items.Count; i++) {
            var (k, v) = t.Items[i];
            string vs = E(v, ind + 1);
            if (k == null) { if (i == t.Items.Count - 1 && Single(v)) vs = "(" + vs + ")"; items.Add(vs); }
            else if (k is Lit { Kind: 's', Str: { } s } && X.IsIdent(s)) items.Add(s + " = " + vs);
            else items.Add("[" + E(k, ind + 1) + "] = " + vs);
        }
        var one = "{ " + string.Join(", ", items) + " }";
        if (one.Length <= 90 && !one.Contains('\n') && items.Count <= 8) return one;
        var sb = new StringBuilder("{\n");
        foreach (var it in items) sb.Append(Ind(ind + 1)).Append(it).Append(",\n");
        return sb.Append(Ind(ind)).Append('}').ToString();
    }

    static string Head(FuncResult f) {
        var ps = f.Params.Select(p => p.Name).ToList();
        if (f.Vararg) ps.Add("...");
        return "(" + string.Join(", ", ps) + ")";
    }

    public string Block(List<Stat> stats, int ind, bool top = false) {
        var outs = new List<string>();
        for (int i = 0; i < stats.Count; i++) outs.Add(S(stats[i], ind, i == stats.Count - 1));
        var sb = new StringBuilder();
        for (int i = 0; i < outs.Count; i++) {
            if (outs[i] == "") continue;
            if (i > 0 && sb.Length > 0 && (outs[i].TrimEnd().Contains('\n') || outs[i - 1].TrimEnd().Contains('\n'))) sb.Append('\n');
            sb.Append(outs[i]);
        }
        return sb.ToString();
    }

    static bool FuncName(Ex t, out string name) {
        name = "";
        if (t is Glob g && X.IsIdent(g.Name)) { name = g.Name; return true; }
        if (t is LRef r) { name = r.L.Name; return true; }
        if (t is Idx { Key: Lit { Kind: 's', Str: { } s } } ix && X.IsIdent(s) && FuncName(ix.Obj, out var o)) { name = o + "." + s; return true; }
        return false;
    }

    string S(Stat s, int ind, bool last) {
        var I = Ind(ind);
        switch (s) {
            case LocalStat l: {
                var names = string.Join(", ", l.Names.Select(n => n.Name));
                if (l.AsAssign) {
                    if (l.Values.Count == 0) return "";
                    if (l.Names.Count == 1 && l.Values[0] is FuncE af) return I + "function " + names + Head(af.F) + "\n" + Block(af.F.Body, ind + 1) + I + "end\n";
                    return I + names + " = " + List(l.Values, ind, l.Names.Count > l.Values.Count) + "\n";
                }
                if (l.Names.Count == 1 && l.Values.Count == 1 && l.Values[0] is FuncE f)
                    return I + "local function " + names + Head(f.F) + "\n" + Block(f.F.Body, ind + 1) + I + "end\n";
                if (l.Values.Count == 0 || (l.Values.Count == 1 && ReferenceEquals(l.Values[0], Lit.Nil))) return I + "local " + names + "\n";
                return I + "local " + names + " = " + List(l.Values, ind, l.Names.Count > l.Values.Count) + "\n";
            }
            case AssignStat a: {
                if (a.Targets.Count == 1 && a.Values.Count == 1 && a.Values[0] is FuncE f && FuncName(a.Targets[0], out var fn))
                    return I + "function " + fn + Head(f.F) + "\n" + Block(f.F.Body, ind + 1) + I + "end\n";
                return I + string.Join(", ", a.Targets.Select(t => E(t, ind))) + " = " + List(a.Values, ind, a.Targets.Count > a.Values.Count) + "\n";
            }
            case CallStat c: { var t = E(c.Call, ind); return I + (t.StartsWith('(') ? ";" : "") + t + "\n"; }
            case IfStat f: {
                var sb = new StringBuilder();
                sb.Append(I).Append("if ").Append(E(f.Cond, ind)).Append(" then\n").Append(Block(f.Then, ind + 1));
                var els = f.Else;
                while (els != null && els.Count == 1 && els[0] is IfStat ei) {
                    sb.Append(I).Append("elseif ").Append(E(ei.Cond, ind)).Append(" then\n").Append(Block(ei.Then, ind + 1));
                    els = ei.Else;
                }
                if (els != null && els.Count > 0) sb.Append(I).Append("else\n").Append(Block(els, ind + 1));
                return sb.Append(I).Append("end\n").ToString();
            }
            case WhileStat w: return I + "while " + E(w.Cond, ind) + " do\n" + Block(w.Body, ind + 1) + I + "end\n";
            case RepeatStat r: return I + "repeat\n" + Block(r.Body, ind + 1) + I + "until " + E(r.Cond, ind) + "\n";
            case NumForStat n: return I + "for " + n.Var.Name + " = " + E(n.Start, ind) + ", " + E(n.Limit, ind) + (n.Step != null ? ", " + E(n.Step, ind) : "") + " do\n" + Block(n.Body, ind + 1) + I + "end\n";
            case GenForStat g: return I + "for " + string.Join(", ", g.Vars.Select(v => v.Name)) + " in " + List(g.Exprs, ind, false) + " do\n" + Block(g.Body, ind + 1) + I + "end\n";
            case ReturnStat r: { var t = "return" + (r.Values.Count > 0 ? " " + List(r.Values, ind, true) : ""); return I + (last ? t : "do " + t + " end") + "\n"; }
            case BreakStat: return I + (last ? "break" : "do break end") + "\n";
            case ContinueStat: return I + (last ? "continue" : "do continue end") + "\n";
            case CommentStat c: {
                if (!c.Block) return string.Concat(c.Text.Split('\n').Select(l => I + "-- " + l + "\n"));
                int level = 1; while (c.Text.Contains("]" + new string('=', level) + "]")) level++;
                var eq = new string('=', level);
                return I + "--[" + eq + "[\n" + c.Text + "\n" + I + "]" + eq + "]\n";
            }
        }
        return "";
    }
}
