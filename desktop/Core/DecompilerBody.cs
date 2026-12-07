using System.Text;

namespace Rhyolite.Core;

/* ======================= rebuilding each function ======================= */

sealed class DecompFail : Exception { public DecompFail(string m) : base(m) { } }

sealed class DecompContext {
    public readonly Chunk C;
    public readonly HashSet<string> Globals = new() {
        "game", "workspace", "script", "print", "warn", "error", "pairs", "ipairs", "next", "select", "type", "typeof", "tostring", "tonumber",
        "string", "table", "math", "task", "coroutine", "Instance", "Vector3", "Vector2", "CFrame", "Color3", "UDim2", "UDim", "Enum", "require",
        "getgenv", "wait", "spawn", "delay", "tick", "os", "debug", "utf8", "bit32", "buffer", "setmetatable", "getmetatable", "rawget", "rawset",
        "rawequal", "rawlen", "pcall", "xpcall", "unpack", "assert", "loadstring", "newproxy", "gcinfo", "shared", "_G", "self", "elapsedTime",
        "TweenInfo", "Ray", "Random", "BrickColor", "NumberRange", "NumberSequence", "ColorSequence", "Rect", "Region3", "DateTime",
    };
    public int Failed;
    public DecompContext(Chunk c) {
        C = c;
        foreach (var p in c.Protos) foreach (var x in p.Code) {
            if (x.IsAux) continue;
            if (x.Op is Op.GETGLOBAL or Op.SETGLOBAL && (int)x.Aux < p.K.Length && p.K[(int)x.Aux].S is { } s) Globals.Add(Encoding.UTF8.GetString(s));
            if (x.Op == Op.GETIMPORT) Globals.Add(Chunk.ImportName(c, p, x.Aux).Split('.')[0]);
        }
    }

    public FuncResult Function(Proto p, string[] upNames, int depth = 0) {
        if (depth > 60) throw new DecompFail("functions nested too deep");
        try { return new FuncDecoder(this, p, upNames, depth).Run(); }
        catch (Exception e) {
            Failed++;
            return Fallback(p, upNames, depth, e.Message);
        }
    }

    FuncResult Fallback(Proto p, string[] upNames, int depth, string why) {
        var r = new FuncResult { Vararg = p.Vararg, Name = p.Name };
        var names = new NameSet(this, upNames);
        for (int i = 0; i < p.NumParams; i++) r.Params.Add(new Local { Own = names.Take("arg" + (i + 1)), Reg = i });
        r.Body.Add(new CommentStat { Text = "Rhyolite Decomp couldn't rebuild this function (" + why + "), so here is its bytecode:" });
        r.Body.Add(new CommentStat { Text = Chunk.Disasm(C, p, ""), Block = true });
        // its inner functions are still worth reading
        for (int k = 0; k < p.Kids.Length; k++) {
            var kid = C.Protos[p.Kids[k]];
            var ups = Enumerable.Range(0, kid.NumUps).Select(u => u < kid.UpNames.Count && kid.UpNames[u] != "" ? kid.UpNames[u] : "upvalue" + (u + 1)).ToArray();
            var fr = Function(kid, ups, depth + 1);
            var l = new Local { Own = names.Take(X.IsIdent(kid.Name ?? "") ? kid.Name! : "inner" + (k + 1)) };
            r.Body.Add(new LocalStat { Names = { l }, Values = { new FuncE { F = fr } } });
        }
        return r;
    }
}

/// names that are free in one function (not a global, keyword or upvalue, not used already)
sealed class NameSet {
    readonly HashSet<string> used;
    readonly DecompContext ctx;
    public NameSet(DecompContext ctx, IEnumerable<string> ups) { this.ctx = ctx; used = new HashSet<string>(ups); }
    public string Take(string want) {
        var b = Clean(want);
        if (Free(b)) { used.Add(b); return b; }
        var sep = char.IsDigit(b[^1]) ? "_" : "";
        for (int n = 2; ; n++) { var c = b + sep + n; if (Free(c)) { used.Add(c); return c; } }
    }
    public void Release(string s) => used.Remove(s);
    bool Free(string s) => !used.Contains(s) && !ctx.Globals.Contains(s) && !Printer.Keywords.Contains(s);
    static string Clean(string s) {
        var sb = new StringBuilder();
        foreach (var ch in s) if (char.IsAsciiLetterOrDigit(ch) || ch == '_') sb.Append(ch);
        var r = sb.ToString();
        if (r.Length == 0 || char.IsDigit(r[0])) r = "v" + r;
        return r.Length > 28 ? r[..28] : r;
    }
}

sealed class Scope { public Scope? Parent; public Dictionary<int, Local> Bind = new(); public List<Stat> Stats = new(); }
sealed class Loop { public int Kind, Start, End, Exit, Cont; } // Kind 0 while, 1 repeat, 2 for
sealed class LoopDef { public int Kind, Start, End; public List<int> Backs = new(); } // Kind 0 while, 1 repeat
sealed class Pend { public Ex E = null!; public int Seq; public bool Impure; }

sealed class FuncDecoder {
    readonly DecompContext ctx; readonly Chunk C; readonly Proto P; readonly Ins[] I; readonly string[] ups; readonly int depth;
    readonly NameSet names;
    readonly List<int>[] reads, writes;
    readonly HashSet<int> labels = new();
    readonly List<LoopDef> loops = new();
    readonly List<(int s, int e)> loopRanges = new();
    readonly HashSet<LoopDef> active = new();
    Scope cur = new();
    readonly Dictionary<int, Pend> pending = new();
    readonly Dictionary<int, TableE> building = new();
    int seq, top = -1, nesting;

    public FuncDecoder(DecompContext ctx, Proto p, string[] ups, int depth) {
        this.ctx = ctx; C = ctx.C; P = p; I = p.Code; this.ups = ups; this.depth = depth;
        names = new NameSet(ctx, ups);
        reads = new List<int>[I.Length]; writes = new List<int>[I.Length];
        Analyse();
    }

    /* ---------- static facts ---------- */
    int Target(int pc) => I[pc].Op == Op.JUMPX ? pc + 1 + I[pc].E : pc + 1 + I[pc].D;
    bool IsControl(int pc) {
        var op = I[pc].Op;
        return Op.IsCond(op) || op is Op.JUMP or Op.JUMPBACK or Op.JUMPX or Op.RETURN or Op.FORNPREP or Op.FORNLOOP or Op.FORGPREP
            or Op.FORGPREP_INEXT or Op.FORGPREP_NEXT or Op.FORGLOOP || (op == Op.LOADB && I[pc].C != 0);
    }

    void Analyse() {
        int t = -1;
        for (int pc = 0; pc < I.Length; pc++) {
            var r = reads[pc] = new List<int>(); var w = writes[pc] = new List<int>();
            var x = I[pc]; if (x.IsAux) continue;
            int A = x.A, B = x.B, Cc = x.C;
            switch (x.Op) {
                case Op.LOADNIL: case Op.LOADB: case Op.LOADN: case Op.LOADK: case Op.LOADKX: case Op.GETGLOBAL: case Op.GETUPVAL:
                case Op.GETIMPORT: case Op.NEWCLOSURE: case Op.DUPCLOSURE: case Op.NEWTABLE: case Op.DUPTABLE: w.Add(A); break;
                case Op.MOVE: r.Add(B); w.Add(A); break;
                case Op.SETGLOBAL: case Op.SETUPVAL: r.Add(A); break;
                case Op.GETTABLE: r.Add(B); r.Add(Cc); w.Add(A); break;
                case Op.SETTABLE: r.Add(B); r.Add(Cc); r.Add(A); break;
                case Op.GETTABLEKS: case Op.GETTABLEN: r.Add(B); w.Add(A); break;
                case Op.SETTABLEKS: case Op.SETTABLEN: r.Add(B); r.Add(A); break;
                case Op.NAMECALL: r.Add(B); w.Add(A); w.Add(A + 1); break;
                case Op.CALL: {
                    int last = B == 0 ? Math.Max(t, A) : A + B - 1;
                    for (int k = A; k <= last; k++) r.Add(k);
                    if (Cc == 0) { w.Add(A); t = A; } else for (int k = A; k <= A + Cc - 2; k++) w.Add(k);
                    break;
                }
                case Op.RETURN: { int last = B == 0 ? Math.Max(t, A) : A + B - 2; for (int k = A; k <= last; k++) r.Add(k); break; }
                case Op.JUMPIF: case Op.JUMPIFNOT: case Op.JUMPXEQKNIL: case Op.JUMPXEQKB: case Op.JUMPXEQKN: case Op.JUMPXEQKS: r.Add(A); break;
                case >= Op.JUMPIFEQ and <= Op.JUMPIFNOTLT: r.Add(A); r.Add((int)x.Aux); break;
                case >= Op.ADD and <= Op.POW: case Op.AND: case Op.OR: case Op.IDIV: r.Add(B); r.Add(Cc); w.Add(A); break;
                case >= Op.ADDK and <= Op.POWK: case Op.ANDK: case Op.ORK: case Op.IDIVK: r.Add(B); w.Add(A); break;
                case Op.SUBRK: case Op.DIVRK: r.Add(Cc); w.Add(A); break;
                case Op.CONCAT: for (int k = B; k <= Cc; k++) r.Add(k); w.Add(A); break;
                case Op.NOT: case Op.MINUS: case Op.LENGTH: r.Add(B); w.Add(A); break;
                case Op.SETLIST: { r.Add(A); int last = Cc == 0 ? Math.Max(t, B) : B + Cc - 2; for (int k = B; k <= last; k++) r.Add(k); break; }
                case Op.FORNPREP: r.Add(A); r.Add(A + 1); r.Add(A + 2); break;
                case Op.FORGPREP: case Op.FORGPREP_INEXT: case Op.FORGPREP_NEXT: {
                    r.Add(A); r.Add(A + 1); r.Add(A + 2);
                    int gl = pc + 1 + x.D;
                    int nv = gl >= 0 && gl < I.Length && I[gl].Op == Op.FORGLOOP ? (int)(I[gl].Aux & 0xFF) : 2;
                    for (int k = 0; k < Math.Max(nv, 1); k++) w.Add(A + 3 + k);
                    break;
                }
                case Op.GETVARARGS: if (B == 0) { w.Add(A); t = A; } else for (int k = A; k <= A + B - 2; k++) w.Add(k); break;
                case Op.CAPTURE: if (A < 2) r.Add(B); break;
            }
            if (Op.IsCond(x.Op) || x.Op is Op.JUMP or Op.JUMPBACK or Op.JUMPX or Op.FORNPREP or Op.FORNLOOP or Op.FORGPREP or Op.FORGPREP_INEXT or Op.FORGPREP_NEXT or Op.FORGLOOP)
                labels.Add(Target(pc));
            if (x.Op == Op.LOADB && x.C != 0) labels.Add(pc + 1 + x.C);
            // loops
            if (x.Op is Op.JUMPBACK || (x.Op is Op.JUMP or Op.JUMPX && Target(pc) <= pc)) {
                int s = Target(pc);
                var ld = loops.FirstOrDefault(l => l.Kind == 0 && l.Start == s);
                if (ld == null) loops.Add(ld = new LoopDef { Kind = 0, Start = s, End = pc });
                ld.End = Math.Max(ld.End, pc);
            }
            if (Op.IsCond(x.Op) && Target(pc) <= pc) {
                int s = Target(pc);
                var ld = loops.FirstOrDefault(l => l.Kind == 1 && l.Start == s);
                if (ld == null) loops.Add(ld = new LoopDef { Kind = 1, Start = s, End = pc });
                ld.End = Math.Max(ld.End, pc); ld.Backs.Add(pc);
            }
            if (x.Op == Op.FORNPREP) loopRanges.Add((pc + 1, Target(pc) - 1));
            if (x.Op is Op.FORGPREP or Op.FORGPREP_INEXT or Op.FORGPREP_NEXT) loopRanges.Add((pc + 1, Target(pc)));
        }
        // a backward conditional jump inside a while loop to its start is a `continue`, not a repeat loop
        foreach (var rep in loops.Where(l => l.Kind == 1).ToList()) {
            var w = loops.FirstOrDefault(l => l.Kind == 0 && l.Start == rep.Start);
            if (w != null && w.End > rep.End) loops.Remove(rep);
        }
        foreach (var l in loops) loopRanges.Add((l.Start, l.End));
    }

    /// the value written at `def` into reg is read exactly once, straight after (no label or jump between)
    bool CanInline(int reg, int def) => CanInline(reg, def, out _);
    bool CanInline(int reg, int def, out int reader) {
        int count = 0, seen = 0; reader = -1;
        for (int j = def + 1; j < I.Length; j++) {
            if (I[j].IsAux) continue;
            if (++seen > 4000) return false;
            if (count == 0 && labels.Contains(j)) return false;
            bool r = reads[j].Contains(reg), w = writes[j].Contains(reg);
            if (r) { if (++count > 1) return false; reader = j; if (I[j].Op is Op.FORNPREP or Op.FORGPREP or Op.FORGPREP_INEXT or Op.FORGPREP_NEXT) break; }
            if (w) break;
            if (count == 0 && IsControl(j)) return false;
            // the value also goes down a jump: it mustn't be needed there
            if (count == 1 && IsControl(j) && I[j].Op != Op.RETURN) {
                int t = I[j].Op == Op.LOADB ? j + 1 + I[j].C : Target(j);
                if (t > j && LiveAfter(reg, t)) return false;
            }
        }
        if (count != 1) return false;
        // read again around a loop?
        foreach (var (s, e) in loopRanges) {
            if (def < s || def > e) continue;
            for (int j = s; j <= def; j++) {
                if (I[j].IsAux) continue;
                if (reads[j].Contains(reg)) return false;
                if (writes[j].Contains(reg)) break;
            }
        }
        return true;
    }
    bool LiveAfter(int reg, int from) {
        int seen = 0;
        for (int j = from; j < I.Length; j++) {
            if (I[j].IsAux) continue;
            if (++seen > 6000) return true;
            if (reads[j].Contains(reg)) return true;
            if (writes[j].Contains(reg)) return false;
        }
        foreach (var (s, e) in loopRanges) {
            if (from <= s || from > e) continue;
            for (int j = s; j < from; j++) {
                if (I[j].IsAux) continue;
                if (reads[j].Contains(reg)) return true;
                if (writes[j].Contains(reg)) break;
            }
        }
        return false;
    }

    /* ---------- registers, locals and pending expressions ---------- */
    (Local? l, Scope? s) Lookup(int reg) { for (var s = cur; s != null; s = s.Parent) if (s.Bind.TryGetValue(reg, out var l)) return (l, s); return (null, null); }
    Local NewLocal(int reg, string name) => new() { Own = names.Take(name), Reg = reg };
    void Add(Stat s) { if (building.Count > 0) EndBuilds(); cur.Stats.Add(s); }
    void Emit(Stat s) { FlushImpure(); Add(s); }

    Ex Read(int reg) {
        if (building.ContainsKey(reg)) FinishBuild(reg, -1);
        if (pending.TryGetValue(reg, out var p)) {
            if (p.Impure && HasCall(p.E)) foreach (var kv in pending.Where(kv => kv.Value.Impure && kv.Value.Seq < p.Seq).OrderBy(kv => kv.Value.Seq).ToList()) Flush(kv.Key);
            pending.Remove(reg);
            return p.E;
        }
        var (l, _) = Lookup(reg);
        if (l != null) return new LRef { L = l };
        return new Glob { Name = reg < P.NumParams ? "arg" + (reg + 1) : "r" + reg };
    }
    List<Ex> ReadOrdered(params int[] regs) {
        var order = regs.OrderBy(r => pending.TryGetValue(r, out var p) ? p.Seq : -1).ToList();
        var got = new Dictionary<int, Ex>();
        foreach (var r in order) got[r] = Read(r);
        return regs.Select(r => got[r]).ToList();
    }
    void Force(int reg, Ex e) { if (pending.ContainsKey(reg)) Flush(reg); pending[reg] = new Pend { E = e, Seq = seq++, Impure = true }; }

    void Def(int reg, Ex e, int at) {
        if (pending.ContainsKey(reg)) Flush(reg);
        var (l, s) = Lookup(reg);
        if (l != null && l.ByRef) { FlushImpure(); Add(new AssignStat { Targets = { new LRef { L = l } }, Values = { e } }); return; }
        if (CanInline(reg, at, out int reader) && !(e is FuncE { F.Name: not null } && reader >= 0 && I[reader].Op is not (Op.SETTABLEKS or Op.SETGLOBAL or Op.SETTABLE or Op.SETTABLEN or Op.SETUPVAL))) {
            pending[reg] = new Pend { E = e, Seq = seq++, Impure = !X.Pure(e) }; return;
        }
        if (HasCall(e)) FlushImpure();
        Declare(reg, e);
    }
    void Declare(int reg, Ex e) {
        var (l, s) = Lookup(reg);
        if (l != null && (l.ByRef || s != cur)) { Add(new AssignStat { Targets = { new LRef { L = l } }, Values = { e } }); return; }
        var nl = NewLocal(reg, NameFor(e));
        cur.Bind[reg] = nl;
        var st = new LocalStat { Names = { nl }, Values = { e } };
        nl.Decl = st; Add(st);
    }
    void DefMulti(int a, int n, Ex e) {
        for (int r = a; r < a + n; r++) if (pending.ContainsKey(r)) Flush(r);
        FlushImpure();
        var outer = new List<Local?>();
        for (int r = a; r < a + n; r++) { var (l, s) = Lookup(r); outer.Add(l != null && (l.ByRef || s != cur) ? l : null); }
        if (outer.All(o => o != null)) { Add(new AssignStat { Targets = outer.Select(o => (Ex)new LRef { L = o! }).ToList(), Values = { e } }); return; }
        var st = new LocalStat { Values = { e } };
        for (int k = 0; k < n; k++) { var nl = NewLocal(a + k, k == 0 ? NameFor(e) : "v"); nl.Decl = st; st.Names.Add(nl); }
        Add(st);
        for (int k = 0; k < n; k++) {
            if (outer[k] is { } o) Add(new AssignStat { Targets = { new LRef { L = o } }, Values = { new LRef { L = st.Names[k] } } });
            else cur.Bind[a + k] = st.Names[k];
        }
    }
    void Flush(int reg) { if (!pending.Remove(reg, out var p)) return; if (p.E is Marker) return; Declare(reg, p.E); }
    void FlushImpure() { foreach (var kv in pending.Where(kv => kv.Value.Impure).OrderBy(kv => kv.Value.Seq).ToList()) Flush(kv.Key); }
    void FlushAll() { EndBuilds(); foreach (var kv in pending.OrderBy(kv => kv.Value.Seq).ToList()) Flush(kv.Key); top = -1; }
    string LocalName(int reg) {
        if (pending.ContainsKey(reg)) Flush(reg);
        var (l, _) = Lookup(reg);
        if (l == null) { l = NewLocal(reg, "v"); cur.Bind[reg] = l; Add(new LocalStat { Names = { l } }); l.Decl = (LocalStat)cur.Stats[^1]; }
        return l.Name;
    }

    /* ---------- table constructors ---------- */
    bool FoldsInto(int pc, int t) {
        var x = I[pc];
        switch (x.Op) {
            case Op.SETTABLEKS: case Op.SETTABLEN: return x.B == t && x.A != t;
            case Op.SETTABLE: return x.B == t && x.A != t && x.C != t;
            case Op.SETLIST: return x.A == t;
            case Op.SETGLOBAL: case Op.SETUPVAL: case Op.RETURN: return false;
            case Op.CALL when x.C == 1: return false;
        }
        if (IsControl(pc)) return false;
        return !reads[pc].Contains(t) && !writes[pc].Contains(t);
    }
    void EndBuilds(int pc = -1) {
        foreach (var t in building.Keys.ToList()) if (pc < 0 || labels.Contains(pc) || !FoldsInto(pc, t)) FinishBuild(t, pc);
    }
    void FinishBuild(int t, int pc) {
        if (!building.Remove(t, out var tbl)) return;
        if (pc < 0) { FlushImpure(); Declare(t, tbl); return; }
        Def(t, tbl, pc - 1);
    }

    /* ---------- names ---------- */
    string NameFor(Ex e) {
        switch (e) {
            case CallE { Method: "GetService" or "FindService", Args: [Lit { Kind: 's', Str: { } svc }] }: return svc;
            case CallE { Method: "FindFirstChild" or "WaitForChild" or "FindFirstChildOfClass" or "FindFirstChildWhichIsA" or "FindFirstAncestor" or "FindFirstAncestorOfClass", Args: [Lit { Kind: 's', Str: { } nm }, ..] }: return nm;
            case CallE { Fn: Glob { Name: "require" }, Args: [var m] }: return m is Idx { Key: Lit { Str: { } ms } } ? ms : m is LRef mr ? mr.L.Name + "Module" : "module";
            case CallE { Fn: Idx { Obj: Glob { Name: "Instance" }, Key: Lit { Str: "new" } }, Args: [Lit { Kind: 's', Str: { } cls }, ..] }: return Lower(cls);
            case CallE { Method: { } mm } when mm.StartsWith("Get") && mm.Length > 3: return Lower(mm[3..]);
            case CallE { Fn: Glob { Name: "tostring" } }: return "str";
            case CallE { Fn: Glob { Name: "tonumber" } }: return "num";
            case CallE { Fn: Idx { Key: Lit { Str: { } fk } } }: return fk.StartsWith("Get") && fk.Length > 3 ? Lower(fk[3..]) : "result";
            case CallE: return "result";
            case Idx { Key: Lit { Kind: 's', Str: { } k } }: return k;
            case Idx: return "item";
            case Glob g: return g.Name;
            case Up u: return u.Name;
            case LRef r: return r.L.Name;
            case FuncE f: return f.F.Name is { } fn && X.IsIdent(fn) ? fn : "fn";
            case TableE: return "tbl";
            case Lit { Kind: 's' }: return "str";
            case Lit { Kind: 'd' }: return "num";
            case Lit { Kind: 'b' }: return "flag";
            case Bin { Op: ".." }: return "str";
            case Bin { Op: "==" or "~=" or "<" or "<=" or ">" or ">=" }: return "flag";
            case Bin { Op: "and" or "or" }: return "v";
            case Bin: return "num";
            case Un { Op: "not" }: return "flag";
            case Un { Op: "#" }: return "len";
            case Un: return "num";
            case Vararg: return "args";
        }
        return "v";
    }
    static bool HasCall(Ex e) => e switch {
        CallE => true, Idx i => HasCall(i.Obj) || HasCall(i.Key), Bin b => HasCall(b.L) || HasCall(b.R), Un u => HasCall(u.E), MethodRef m => HasCall(m.Obj),
        TableE t => t.Items.Any(it => (it.K != null && HasCall(it.K)) || HasCall(it.V)), _ => false,
    };
    static string Lower(string s) => s.Length == 0 ? "v" : char.ToLowerInvariant(s[0]) + s[1..];

    /* ---------- constants ---------- */
    Ex K(int i) {
        if (i < 0 || i >= P.K.Length) throw new DecompFail("bad constant " + i);
        var k = P.K[i];
        return k.T switch {
            KT.Nil => Lit.Nil, KT.Bool => k.B ? Lit.True : Lit.False, KT.Num => X.Num(k.N), KT.Str => X.Str(k.S!),
            KT.Import => Import(k.Imp), KT.Vector => new CallE { Fn = new Idx { Obj = new Glob { Name = "Vector3" }, Key = X.Str("new") }, Args = { X.Num(k.V![0]), X.Num(k.V[1]), X.Num(k.V[2]) } },
            _ => throw new DecompFail("constant kind " + k.T),
        };
    }
    string KStr(uint i) => (int)i < P.K.Length && P.K[(int)i].S is { } s ? Encoding.UTF8.GetString(s) : throw new DecompFail("bad string constant");
    Ex Import(uint id) {
        var parts = Chunk.ImportName(C, P, id).Split('.');
        Ex e = new Glob { Name = parts[0] };
        for (int n = 1; n < parts.Length; n++) e = new Idx { Obj = e, Key = X.Str(parts[n]) };
        return e;
    }

    /* ---------- the function ---------- */
    public FuncResult Run() {
        var r = new FuncResult { Vararg = P.Vararg, Name = P.Name };
        for (int i = 0; i < P.NumParams; i++) {
            var dn = P.Locs.FirstOrDefault(l => l.reg == i && l.start == 0).name;
            var l = NewLocal(i, X.IsIdent(dn ?? "") ? dn! : "arg" + (i + 1));
            cur.Bind[i] = l; r.Params.Add(l);
        }
        Walk(0, I.Length, null);
        FlushAll();
        r.Body = cur.Stats;
        return r;
    }

    List<Stat> Block(int from, int to, Loop? loop, out Scope scope, Action<Scope>? before = null) {
        FlushAll();
        var parent = cur;
        scope = new Scope { Parent = parent };
        cur = scope; nesting++;
        before?.Invoke(scope);
        try { Walk(from, to, loop); FlushAll(); }
        finally { cur = parent; nesting--; }
        return scope.Stats;
    }

    /// locals first set inside a block but read after it are declared before it instead
    void Hoist(int endPc, params Scope?[] scopes) {
        var decl = new List<Local>();
        var byReg = new Dictionary<int, Local>();
        foreach (var sc in scopes) {
            if (sc == null) continue;
            foreach (var (reg, l) in sc.Bind) {
                if (l.Decl == null || !LiveAfter(reg, endPc)) continue;
                if (byReg.TryGetValue(reg, out var first)) { if (first != l) l.Alias = first; }
                else byReg[reg] = l;
                if (!l.Decl.AsAssign) { l.Decl.AsAssign = true; foreach (var o in l.Decl.Names) if (!decl.Contains(o)) decl.Add(o); }
            }
        }
        var real = decl.Where(d => d.Alias == null).ToList();
        if (real.Count > 0) Add(new LocalStat { Names = real });
        foreach (var (reg, l) in byReg) cur.Bind[reg] = l;
    }

    void Walk(int from, int to, Loop? loop) {
        int i = from;
        while (i < to) {
            if (I[i].IsAux) { i++; continue; }
            var ld = loops.Where(l => l.Start == i && !active.Contains(l) && l.End < to).OrderByDescending(l => l.End).FirstOrDefault();
            if (ld != null) { i = DoLoop(ld); continue; }
            if (building.Count > 0) EndBuilds(i);
            var x = I[i];
            int A = x.A, B = x.B, Cc = x.C;
            switch (x.Op) {
                case Op.NOP: case Op.BREAK: case Op.COVERAGE: case Op.PREPVARARGS: case Op.CLOSEUPVALS: case Op.NATIVECALL: case Op.CAPTURE:
                case Op.FASTCALL: case Op.FASTCALL1: case Op.FASTCALL2: case Op.FASTCALL2K: case Op.FASTCALL3: break;
                case Op.LOADNIL: Def(A, Lit.Nil, i); break;
                case Op.LOADB:
                    if (Cc != 0 && i + x.Size != to) throw new DecompFail("a boolean jump");
                    Def(A, B != 0 ? Lit.True : Lit.False, i); break;
                case Op.LOADN: Def(A, X.Num(x.D), i); break;
                case Op.LOADK: Def(A, K(x.D), i); break;
                case Op.LOADKX: Def(A, K((int)x.Aux), i); break;
                case Op.MOVE: Def(A, Read(B), i); break;
                case Op.GETGLOBAL: Def(A, new Glob { Name = KStr(x.Aux) }, i); break;
                case Op.SETGLOBAL: { var v = Read(A); Emit(new AssignStat { Targets = { new Glob { Name = KStr(x.Aux) } }, Values = { v } }); break; }
                case Op.GETUPVAL: Def(A, new Up { Name = UpName(B) }, i); break;
                case Op.SETUPVAL: { var v = Read(A); Emit(new AssignStat { Targets = { new Up { Name = UpName(B) } }, Values = { v } }); break; }
                case Op.GETIMPORT: Def(A, Import(x.Aux), i); break;
                case Op.GETTABLE: { var o = Read(B); var k = B == Cc ? o : Read(Cc); Def(A, new Idx { Obj = o, Key = k }, i); break; }
                case Op.SETTABLE: {
                    if (building.TryGetValue(B, out var tb)) { var k = Read(Cc); var v = Read(A); tb.Field(k, v); break; }
                    var o = Read(B); var kk = Read(Cc); var vv = Read(A);
                    Emit(new AssignStat { Targets = { new Idx { Obj = o, Key = kk } }, Values = { vv } }); break;
                }
                case Op.GETTABLEKS: Def(A, new Idx { Obj = Read(B), Key = X.Str(KStr(x.Aux)) }, i); break;
                case Op.SETTABLEKS: {
                    var key = X.Str(KStr(x.Aux));
                    if (building.TryGetValue(B, out var tb)) { tb.Field(key, Read(A)); break; }
                    var o = Read(B); var v = Read(A);
                    Emit(new AssignStat { Targets = { new Idx { Obj = o, Key = key } }, Values = { v } }); break;
                }
                case Op.GETTABLEN: Def(A, new Idx { Obj = Read(B), Key = X.Num(Cc + 1) }, i); break;
                case Op.SETTABLEN: {
                    if (building.TryGetValue(B, out var tb)) { tb.At(Cc + 1, Read(A)); break; }
                    var o = Read(B); var v = Read(A);
                    Emit(new AssignStat { Targets = { new Idx { Obj = o, Key = X.Num(Cc + 1) } }, Values = { v } }); break;
                }
                case Op.NEWCLOSURE: case Op.DUPCLOSURE: Closure(i); break;
                case Op.NAMECALL: { var o = Read(B); Force(A, new MethodRef { Obj = o, Name = KStr(x.Aux) }); Force(A + 1, Marker.Self); break; }
                case Op.CALL: DoCall(i); break;
                case Op.RETURN: DoReturn(i, to); break;
                case Op.JUMP: case Op.JUMPX: case Op.JUMPBACK: DoJump(i, to, loop); break;
                case Op.JUMPIF: case Op.JUMPIFNOT: case >= Op.JUMPIFEQ and <= Op.JUMPIFNOTLT: case >= Op.JUMPXEQKNIL and <= Op.JUMPXEQKS:
                    i = DoCond(i, to, loop); continue;
                case >= Op.ADD and <= Op.POW: case Op.IDIV: { var l = Read(B); var rr = B == Cc ? l : Read(Cc); Def(A, new Bin { Op = Arith(x.Op), L = l, R = rr }, i); break; }
                case >= Op.ADDK and <= Op.POWK: case Op.IDIVK: Def(A, new Bin { Op = Arith(x.Op), L = Read(B), R = K(Cc) }, i); break;
                case Op.SUBRK: Def(A, new Bin { Op = "-", L = K(B), R = Read(Cc) }, i); break;
                case Op.DIVRK: Def(A, new Bin { Op = "/", L = K(B), R = Read(Cc) }, i); break;
                case Op.AND: case Op.OR: { var l = Read(B); var rr = B == Cc ? l : Read(Cc); Def(A, new Bin { Op = x.Op == Op.AND ? "and" : "or", L = l, R = rr }, i); break; }
                case Op.ANDK: case Op.ORK: Def(A, new Bin { Op = x.Op == Op.ANDK ? "and" : "or", L = Read(B), R = K(Cc) }, i); break;
                case Op.CONCAT: {
                    var parts = new List<Ex>(); for (int k = B; k <= Cc; k++) parts.Add(Read(k));
                    Ex e = parts[^1]; for (int k = parts.Count - 2; k >= 0; k--) e = new Bin { Op = "..", L = parts[k], R = e };
                    Def(A, e, i); break;
                }
                case Op.NOT: Def(A, X.Not(Read(B)), i); break;
                case Op.MINUS: Def(A, new Un { Op = "-", E = Read(B) }, i); break;
                case Op.LENGTH: Def(A, new Un { Op = "#", E = Read(B) }, i); break;
                case Op.NEWTABLE: case Op.DUPTABLE: {
                    if (pending.ContainsKey(A)) Flush(A);
                    var tb = new TableE(); building[A] = tb;
                    // v7+: a template's fields that start with a constant value (no code sets them)
                    if (x.Op == Op.DUPTABLE && x.D >= 0 && x.D < P.K.Length && P.K[x.D].Prefilled is { } pre)
                        foreach (var (key, val) in pre)
                            if (val >= 0 && val < P.K.Length && P.K[val].T != KT.Nil && key >= 0 && key < P.K.Length && P.K[key].T == KT.Str)
                                tb.Field(X.Str(System.Text.Encoding.UTF8.GetString(P.K[key].S!)), K(val));
                    break;
                }
                case Op.SETLIST: {
                    var vals = new List<Ex>();
                    int last = Cc == 0 ? top : B + Cc - 2;
                    for (int k = B; k <= last; k++) vals.Add(Read(k));
                    if (building.TryGetValue(A, out var tb)) { for (int k = 0; k < vals.Count; k++) tb.At((int)x.Aux + k, vals[k]); break; }
                    var t = Read(A);
                    for (int k = 0; k < vals.Count; k++) Emit(new AssignStat { Targets = { new Idx { Obj = t, Key = X.Num(x.Aux + k) } }, Values = { vals[k] } });
                    break;
                }
                case Op.FORNPREP: i = NumFor(i); continue;
                case Op.FORGPREP: case Op.FORGPREP_INEXT: case Op.FORGPREP_NEXT: i = GenFor(i); continue;
                case Op.GETVARARGS:
                    if (B == 0) { Force(A, new Vararg { Multi = true }); top = A; }
                    else if (B == 2) Def(A, new Vararg(), i);
                    else DefMulti(A, B - 1, new Vararg { Multi = true });
                    break;
                default: throw new DecompFail(Op.Name(x.Op) + " at " + i);
            }
            i += x.Size;
        }
    }

    static string Arith(int op) => op switch {
        Op.ADD or Op.ADDK => "+", Op.SUB or Op.SUBK => "-", Op.MUL or Op.MULK => "*", Op.DIV or Op.DIVK => "/",
        Op.MOD or Op.MODK => "%", Op.POW or Op.POWK => "^", Op.IDIV or Op.IDIVK => "//", _ => "?",
    };
    string UpName(int i) => i < ups.Length ? ups[i] : "upvalue" + (i + 1);

    void Closure(int i) {
        var x = I[i];
        int protoId = x.Op == Op.NEWCLOSURE ? (x.D >= 0 && x.D < P.Kids.Length ? P.Kids[x.D] : throw new DecompFail("bad closure"))
            : (x.D >= 0 && x.D < P.K.Length && P.K[x.D].T == KT.Closure ? P.K[x.D].Proto : throw new DecompFail("bad closure constant"));
        var kid = C.Protos[protoId];
        var upn = new List<string>();
        bool self = false;
        Local? selfLocal = null;
        for (int j = i + x.Size; j < I.Length && !I[j].IsAux && I[j].Op == Op.CAPTURE; j++) {
            var cp = I[j];
            if (cp.A == 2) { upn.Add(UpName(cp.B)); continue; }
            if (cp.B == x.A && Lookup(x.A).l == null) {
                // `local function f` that calls itself
                self = true;
                selfLocal ??= NewLocal(x.A, X.IsIdent(kid.Name ?? "") ? kid.Name! : "fn");
                if (cp.A == 1) selfLocal.ByRef = true;
                upn.Add(selfLocal.Name); continue;
            }
            var nm = LocalName(cp.B);
            if (cp.A == 1) { var (l, _) = Lookup(cp.B); if (l != null) l.ByRef = true; }
            upn.Add(nm);
        }
        var fr = ctx.Function(kid, upn.ToArray(), depth + 1);
        var fe = new FuncE { F = fr };
        if (self && selfLocal != null) {
            if (pending.ContainsKey(x.A)) Flush(x.A);
            FlushImpure();
            cur.Bind[x.A] = selfLocal;
            var st = new LocalStat { Names = { selfLocal }, Values = { fe }, IsFunction = true };
            selfLocal.Decl = st; Add(st);
            return;
        }
        Def(x.A, fe, i);
    }

    void DoCall(int i) {
        var x = I[i]; int A = x.A, B = x.B, Cc = x.C;
        var fn = Read(A);
        var call = new CallE { Fn = fn };
        int first = A + 1;
        if (fn is MethodRef mr) { call.Method = mr.Name; Read(A + 1); first = A + 2; }
        if (B == 0) { for (int r = first; r < top; r++) call.Args.Add(Read(r)); if (top >= first) call.Args.Add(Read(top)); top = -1; }
        else for (int r = first; r <= A + B - 1; r++) call.Args.Add(Read(r));
        if (Cc == 1) { Emit(new CallStat { Call = call }); return; }
        if (Cc == 2) { Def(A, call, i); return; }
        call.Multi = true;
        if (Cc == 0) { Force(A, call); top = A; return; }
        int n = Cc - 1;
        int next = i + x.Size;
        if (n == 3 && next < I.Length && I[next].Op is Op.FORGPREP or Op.FORGPREP_INEXT or Op.FORGPREP_NEXT && I[next].A == A) {
            Force(A, call); Force(A + 1, Marker.Extra); Force(A + 2, Marker.Extra); return;
        }
        DefMulti(A, n, call);
    }

    void DoReturn(int i, int to) {
        var x = I[i]; int A = x.A, B = x.B;
        var vals = new List<Ex>();
        if (B == 0) { for (int r = A; r < top; r++) vals.Add(Read(r)); if (top >= A) vals.Add(Read(top)); top = -1; }
        else for (int r = A; r <= A + B - 2; r++) vals.Add(Read(r));
        FlushAll();
        if (vals.Count == 0 && nesting == 0 && i + x.Size >= I.Length) return; // the function's own last line
        Add(new ReturnStat { Values = vals });
    }

    void DoJump(int i, int to, Loop? loop) {
        int t = Target(i);
        FlushAll();
        if (loop != null && t == loop.Exit) { Add(new BreakStat()); return; }
        if (loop != null && t == loop.Cont && loop.Kind != 1) { Add(new ContinueStat()); return; }
        if (t == to && i + I[i].Size == to) return;
        if (t == i + I[i].Size) return;
        throw new DecompFail("a jump that doesn't fit an if or loop (" + i + " to " + t + ")");
    }

    /* ---------- conditions ---------- */
    Ex JCond(int pc) {
        var x = I[pc];
        switch (x.Op) {
            case Op.JUMPIF: return Read(x.A);
            case Op.JUMPIFNOT: return X.Not(Read(x.A));
            case >= Op.JUMPIFEQ and <= Op.JUMPIFNOTLT: {
                var both = ReadOrdered(x.A, (int)x.Aux);
                var op = x.Op switch { Op.JUMPIFEQ => "==", Op.JUMPIFLE => "<=", Op.JUMPIFLT => "<", Op.JUMPIFNOTEQ => "~=", Op.JUMPIFNOTLE => "<=", _ => "<" };
                Ex e = op is "<" or "<=" && both[0] is Lit && both[1] is not Lit ? new Bin { Op = op == "<" ? ">" : ">=", L = both[1], R = both[0] } : new Bin { Op = op, L = both[0], R = both[1] };
                return x.Op is Op.JUMPIFNOTLE or Op.JUMPIFNOTLT ? new Un { Op = "not", E = e } : e;
            }
            case Op.JUMPXEQKNIL: case Op.JUMPXEQKB: case Op.JUMPXEQKN: case Op.JUMPXEQKS: {
                bool not = (x.Aux >> 31) != 0;
                var v = Read(x.A);
                Ex k = x.Op switch { Op.JUMPXEQKNIL => Lit.Nil, Op.JUMPXEQKB => (x.Aux & 1) != 0 ? Lit.True : Lit.False, _ => K((int)(x.Aux & 0xFFFFFF)) };
                return new Bin { Op = not ? "~=" : "==", L = v, R = k };
            }
        }
        throw new DecompFail("not a condition");
    }

    static bool ChainExprOp(Ins x) => x.Op is Op.LOADNIL or Op.LOADN or Op.LOADK or Op.LOADKX or Op.MOVE or Op.GETGLOBAL or Op.GETUPVAL or Op.GETIMPORT
        or Op.GETTABLE or Op.GETTABLEKS or Op.GETTABLEN or (>= Op.ADD and <= Op.ORK) or Op.CONCAT or Op.NOT or Op.MINUS or Op.LENGTH
        or Op.NAMECALL or Op.SUBRK or Op.DIVRK or Op.IDIV or Op.IDIVK || Op.IsFast(x.Op) || (x.Op == Op.CALL && x.C == 2 && x.B != 0) || (x.Op == Op.LOADB && x.C == 0);

    bool SegmentOk(int p, int q) {
        for (int m = p; m < q; m++) {
            if (I[m].IsAux) continue;
            if (m > p && labels.Contains(m)) return false;
            foreach (var w in writes[m]) {
                if (!CanInline(w, m)) return false;
                int r = -1;
                for (int j = m + 1; j <= q; j++) if (!I[j].IsAux && reads[j].Contains(w)) { r = j; break; }
                if (r < 0) return false;
            }
        }
        return true;
    }

    bool ChainValid(List<int> nodes, out int b, out int e) {
        b = nodes[^1] + I[nodes[^1]].Size; e = b;
        var starts = new HashSet<int>();
        for (int k = 1; k < nodes.Count; k++) starts.Add(nodes[k - 1] + I[nodes[k - 1]].Size);
        var ext = new HashSet<int>();
        foreach (var n in nodes) {
            int t = Target(n);
            if (t <= n) return false;
            if (t == b || starts.Contains(t)) continue;
            ext.Add(t);
        }
        if (ext.Count > 1) return false;
        if (ext.Count == 1) e = ext.First();
        return e >= b;
    }

    List<int> Chain(int i, int to) {
        var best = new List<int> { i };
        var cur2 = new List<int> { i };
        int p = i + I[i].Size;
        for (int guard = 0; guard < 24; guard++) {
            int q = p;
            while (q < to && !I[q].IsAux && ChainExprOp(I[q])) q += I[q].Size;
            if (q >= to || I[q].IsAux || !Op.IsCond(I[q].Op) || Target(q) <= q) break;
            if (!SegmentOk(p, q)) break;
            if (loops.Any(l => l.Start > i && l.Start <= q)) break;
            cur2.Add(q); p = q + I[q].Size;
            if (ChainValid(cur2, out _, out _)) best = new List<int>(cur2);
        }
        return best;
    }

    int DoCond(int i, int to, Loop? loop) {
        var x = I[i];
        int t = Target(i);
        if (t <= i) {
            if (loop != null && loop.Kind == 0 && t == loop.Cont) {
                var c = JCond(i); FlushAll();
                Add(new IfStat { Cond = c, Then = { new ContinueStat() } });
                return i + x.Size;
            }
            throw new DecompFail("a backward jump that isn't a loop (" + i + ")");
        }
        var nodes = Chain(i, to);
        if (!ChainValid(nodes, out int B, out int E)) { nodes = new List<int> { i }; ChainValid(nodes, out B, out E); }
        // the conditions, in order (anything between them is folded in)
        var conds = new Ex[nodes.Count];
        int p = i;
        for (int k = 0; k < nodes.Count; k++) {
            if (nodes[k] > p) Walk(p, nodes[k], loop);
            conds[k] = JCond(nodes[k]);
            p = nodes[k] + I[nodes[k]].Size;
        }
        var startVal = new Dictionary<int, Ex>();
        Ex Val(int target) => target == B ? Lit.True : target == E ? Lit.False : startVal.TryGetValue(target, out var v) ? v : throw new DecompFail("condition order");
        for (int k = nodes.Count - 1; k >= 0; k--) {
            int next = k == nodes.Count - 1 ? B : nodes[k] + I[nodes[k]].Size;
            var v = Combine(conds[k], Val(Target(nodes[k])), Val(next));
            startVal[k == 0 ? i : nodes[k - 1] + I[nodes[k - 1]].Size] = v;
        }
        var cond = startVal[i];

        // `local x = a == b` (a condition turned into true / false)
        if (E == B + 1 && B + 1 < to && I[B].Op == Op.LOADB && I[B].C == 1 && I[B + 1].Op == Op.LOADB && I[B + 1].C == 0 && I[B].A == I[B + 1].A) {
            bool onB = I[B].B != 0, onE = I[B + 1].B != 0;
            if (onB != onE) { Def(I[B].A, onB ? cond : X.Not(cond), B + 1); return B + 2; }
        }

        FlushAll();
        if (E > to) {
            if (loop != null && E == loop.Exit) { Add(new IfStat { Cond = X.Not(cond), Then = { new BreakStat() } }); return B; }
            if (loop != null && E == loop.Cont && loop.Kind != 1) { Add(new IfStat { Cond = X.Not(cond), Then = { new ContinueStat() } }); return B; }
            throw new DecompFail("an if that jumps out of its block (" + i + " to " + E + ")");
        }
        int thenEnd = E, elseEnd = -1;
        if (E - 1 >= B && !I[E - 1].IsAux) {
            var j = I[E - 1];
            if (j.Op is Op.JUMP or Op.JUMPX) {
                int f = Target(E - 1);
                if (f > E && f <= to && !(loop != null && (f == loop.Exit || (f == loop.Cont && f > to)))) { thenEnd = E - 1; elseEnd = f; }
            } else if (j.Op == Op.LOADB && j.C != 0) {
                int f = E + j.C;
                if (f > E && f <= to) { thenEnd = E; elseEnd = f; }
            }
        }
        var then = Block(B, thenEnd, loop, out var ts);
        List<Stat>? els = null; Scope? es = null;
        if (elseEnd > 0) els = Block(E, elseEnd, loop, out es);
        int end = elseEnd > 0 ? elseEnd : E;
        Hoist(end, ts, es);
        Add(new IfStat { Cond = cond, Then = then, Else = els });
        return end;
    }

    static Ex Combine(Ex jc, Ex vt, Ex vn) {
        bool tT = ReferenceEquals(vt, Lit.True), tF = ReferenceEquals(vt, Lit.False), nT = ReferenceEquals(vn, Lit.True), nF = ReferenceEquals(vn, Lit.False);
        if (tT && nF) return jc;
        if (tF && nT) return X.Not(jc);
        if (tT) return X.Or(jc, vn);
        if (tF) return X.And(X.Not(jc), vn);
        if (nT) return X.Or(X.Not(jc), vt);
        if (nF) return X.And(jc, vt);
        if (vn is Bin { Op: "and" } a && ReferenceEquals(a.R, vt)) return X.And(X.Or(jc, a.L), vt);
        if (vn is Bin { Op: "or" } o && ReferenceEquals(o.R, vt)) return X.Or(X.And(X.Not(jc), o.L), vt);
        return X.Or(X.And(jc, vt), X.And(X.Not(jc), vn));
    }

    /* ---------- loops ---------- */
    int DoLoop(LoopDef ld) {
        FlushAll();
        active.Add(ld);
        try {
            int s = ld.Start, j = ld.End;
            if (ld.Kind == 0) {
                var lp = new Loop { Kind = 0, Start = s, End = j, Exit = j + I[j].Size, Cont = s };
                var body = Block(s, j, lp, out var sc);
                Ex cond = Lit.True;
                if (body.Count > 0 && body[0] is IfStat { Else: null, Then: [BreakStat] } f) { cond = X.Not(f.Cond); body.RemoveAt(0); }
                Hoist(lp.Exit, sc);
                Add(new WhileStat { Cond = cond, Body = body });
                return lp.Exit;
            }
            int exit = j + I[j].Size;
            if (ld.Backs.Count == 1) {
                var lp = new Loop { Kind = 1, Start = s, End = j, Exit = exit, Cont = -1 };
                var parent = cur; var sc = new Scope { Parent = parent }; cur = sc; nesting++;
                Ex cond;
                try { Walk(s, j, lp); cond = JCond(j); FlushAll(); }
                finally { cur = parent; nesting--; }
                Hoist(exit, sc);
                Add(new RepeatStat { Body = sc.Stats, Cond = X.Not(cond) });
                return exit;
            } else {
                // jumps back to the start from several places: a while loop that says when to go round again
                var lp = new Loop { Kind = 0, Start = s, End = j, Exit = exit, Cont = s };
                var parent = cur; var sc = new Scope { Parent = parent }; cur = sc; nesting++;
                try { Walk(s, j, lp); var c = JCond(j); FlushAll(); Add(new IfStat { Cond = c, Then = { new ContinueStat() } }); Add(new BreakStat()); }
                finally { cur = parent; nesting--; }
                Hoist(exit, sc);
                Add(new WhileStat { Cond = Lit.True, Body = sc.Stats });
                return exit;
            }
        } finally { active.Remove(ld); }
    }

    int NumFor(int i) {
        var x = I[i]; int A = x.A;
        int exit = Target(i), j = exit - 1;
        if (j <= i || I[j].Op != Op.FORNLOOP) throw new DecompFail("numeric for without its end");
        var v = ReadOrdered(A, A + 1, A + 2); // limit, step, start
        FlushAll();
        var lp = new Loop { Kind = 2, Start = i, End = j, Exit = exit, Cont = j };
        Local? var = null;
        var body = Block(i + 1, j, lp, out var sc, s => { var = NewLocal(A + 2, "i"); s.Bind[A + 2] = var; });
        Hoist(exit, sc);
        names.Release(var!.Own);
        Add(new NumForStat { Var = var!, Start = v[2], Limit = v[0], Step = v[1] is Lit { Text: "1" } ? null : v[1], Body = body });
        return exit;
    }

    int GenFor(int i) {
        var x = I[i]; int A = x.A;
        int j = Target(i);
        if (j <= i || j >= I.Length || I[j].Op != Op.FORGLOOP) throw new DecompFail("generic for without its end");
        int nvars = (int)(I[j].Aux & 0xFF); if (nvars < 1) nvars = 1;
        int exit = j + I[j].Size;
        var es = ReadOrdered(A, A + 1, A + 2);
        var exprs = new List<Ex>();
        if (es[1] is Marker) exprs.Add(es[0]);
        else { exprs.AddRange(es); while (exprs.Count > 1 && ReferenceEquals(exprs[^1], Lit.Nil)) exprs.RemoveAt(exprs.Count - 1); }
        FlushAll();
        string[] want;
        var src = exprs[0];
        string? method = src is CallE { Method: { } mm } ? mm : null;
        bool ipairs = x.Op == Op.FORGPREP_INEXT || src is CallE { Fn: Glob { Name: "ipairs" } };
        string valName = method switch { "GetChildren" => "child", "GetDescendants" => "descendant", "GetPlayers" => "player", "GetTags" => "tag", _ => "v" };
        want = nvars == 1 ? new[] { method != null ? valName : "v" } : nvars == 2 ? new[] { ipairs || method != null ? "i" : "k", valName } : Enumerable.Range(1, nvars).Select(n => "v" + n).ToArray();
        var lp = new Loop { Kind = 2, Start = i, End = j, Exit = exit, Cont = j };
        var vars = new List<Local>();
        var body = Block(i + 1, j, lp, out var sc, s => { for (int k = 0; k < nvars; k++) { var l = NewLocal(A + 3 + k, want[k]); s.Bind[A + 3 + k] = l; vars.Add(l); } });
        Hoist(exit, sc);
        foreach (var l in vars) names.Release(l.Own);
        Add(new GenForStat { Vars = vars, Exprs = exprs, Body = body });
        return exit;
    }
}
