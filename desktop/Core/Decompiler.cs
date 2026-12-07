using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Rhyolite.Core;

/// Rhyolite Decomp: turns Luau bytecode (what getscriptbytecode gives, Roblox's encoded opcodes too) back into
/// readable Luau. Ifs (with elseif / and / or), while / repeat / numeric and generic for loops, break / continue,
/// table constructors, method calls and closures are rebuilt; locals get names from what they hold
/// (Players, LocalPlayer, Character...). A function it can't rebuild is shown as its bytecode instead.
public static class Decompiler {
    /// the newest Luau bytecode version this reads (Luau's LBC_VERSION_MAX when it was last updated)
    public const int MaxVersion = 14;
    public static string Decompile(byte[] data, string name = "script") {
        var sw = Stopwatch.StartNew();
        Chunk chunk;
        try { chunk = Chunk.Read(data); }
        catch (Exception e) { return $"-- Rhyolite Decomp · {name}\n-- {e.Message}\n"; }
        var ctx = new DecompContext(chunk);
        FuncResult main;
        try { main = ctx.Function(chunk.Protos[chunk.Main], Array.Empty<string>()); }
        catch (Exception e) { return $"-- Rhyolite Decomp · {name}\n-- Couldn't read this script: {e.Message}\n"; }
        var body = new Printer().Block(main.Body, 0, top: true);
        var head = new StringBuilder();
        head.Append("-- Decompiled with Rhyolite Decomp\n");
        head.Append("-- ").Append(name.Replace('\n', ' ')).Append('\n');
        head.Append($"-- Luau bytecode v{chunk.Version} · {chunk.Protos.Length} function{(chunk.Protos.Length == 1 ? "" : "s")}");
        if (ctx.Failed > 0) head.Append($" · {ctx.Failed} shown as bytecode");
        head.Append($" · {sw.ElapsedMilliseconds} ms\n\n");
        return head.Append(body).ToString().TrimEnd() + "\n";
    }

    /// the instructions, one per line (for the viewer's Bytecode view)
    public static string Disassemble(byte[] data) {
        Chunk chunk;
        try { chunk = Chunk.Read(data); } catch (Exception e) { return "-- " + e.Message; }
        var sb = new StringBuilder();
        foreach (var p in chunk.Protos) {
            sb.Append($"-- function {p.Id}{(p.Name != null ? " (" + p.Name + ")" : p.Id == chunk.Main ? " (main)" : "")} · {p.NumParams} param{(p.NumParams == 1 ? "" : "s")}{(p.Vararg ? ", ..." : "")} · {p.NumUps} upvalue{(p.NumUps == 1 ? "" : "s")}\n");
            sb.Append(Chunk.Disasm(chunk, p, "    ")).Append('\n');
        }
        return sb.ToString();
    }
}

/// scripts in Roblox calling decompile() (the bridge points it here) get Rhyolite Decomp's answer
public static class DecompService {
    static bool started;
    public static void Start() {
        if (started) return; started = true;
        Hub.Instance.FromBridge += (d, m) => {
            if (m.Str("type") != "decomp") return;
            var tag = m.Str("tag"); var b64 = m.Str("b64"); var name = m.Str("name"); int id = d.Id;
            Task.Run(() => {
                string text;
                try { text = Run(Convert.FromBase64String(b64), name == "" ? "script" : name); }
                catch (Exception e) { text = "-- Rhyolite Decomp: " + e.Message; }
                Hub.Instance.SendTo(id, J.Msg(new { type = "decompiled", tag, text }));
            });
        };
    }
    /// decompiles with a time limit (a huge script can't hang anything)
    public static string Run(byte[] bytecode, string name, int ms = 20000) {
        var t = Task.Run(() => Decompiler.Decompile(bytecode, name));
        return t.Wait(ms) ? t.Result : "-- Rhyolite Decomp took too long on " + name + " (it's very big)";
    }
}

/* ======================= reading the bytecode ======================= */

enum KT { Nil, Bool, Num, Str, Import, Table, Closure, Vector }
sealed class KConst { public KT T; public bool B; public double N; public byte[]? S; public uint Imp; public int Proto; public float[]? V;
    /// v7+ table templates: each key's constant and the constant it starts with (-1: filled in by code)
    public List<(int key, int val)>? Prefilled; }

struct Ins { public int Op, A, B, C, D, E, Size; public uint Aux; public bool IsAux; }

sealed class Proto {
    public int Id, MaxStack, NumParams, NumUps;
    public bool Vararg;
    public uint[] Raw = Array.Empty<uint>();
    public Ins[] Code = Array.Empty<Ins>();
    public KConst[] K = Array.Empty<KConst>();
    public int[] Kids = Array.Empty<int>();
    public int Flags;
    public string? Name;
    public List<(string name, int start, int end, int reg)> Locs = new();
    public List<string> UpNames = new();
}

static class Op {
    public const int NOP = 0, BREAK = 1, LOADNIL = 2, LOADB = 3, LOADN = 4, LOADK = 5, MOVE = 6, GETGLOBAL = 7, SETGLOBAL = 8, GETUPVAL = 9,
        SETUPVAL = 10, CLOSEUPVALS = 11, GETIMPORT = 12, GETTABLE = 13, SETTABLE = 14, GETTABLEKS = 15, SETTABLEKS = 16, GETTABLEN = 17,
        SETTABLEN = 18, NEWCLOSURE = 19, NAMECALL = 20, CALL = 21, RETURN = 22, JUMP = 23, JUMPBACK = 24, JUMPIF = 25, JUMPIFNOT = 26,
        JUMPIFEQ = 27, JUMPIFLE = 28, JUMPIFLT = 29, JUMPIFNOTEQ = 30, JUMPIFNOTLE = 31, JUMPIFNOTLT = 32, ADD = 33, SUB = 34, MUL = 35,
        DIV = 36, MOD = 37, POW = 38, ADDK = 39, SUBK = 40, MULK = 41, DIVK = 42, MODK = 43, POWK = 44, AND = 45, OR = 46, ANDK = 47,
        ORK = 48, CONCAT = 49, NOT = 50, MINUS = 51, LENGTH = 52, NEWTABLE = 53, DUPTABLE = 54, SETLIST = 55, FORNPREP = 56, FORNLOOP = 57,
        FORGLOOP = 58, FORGPREP_INEXT = 59, FASTCALL3 = 60, FORGPREP_NEXT = 61, NATIVECALL = 62, GETVARARGS = 63, DUPCLOSURE = 64,
        PREPVARARGS = 65, LOADKX = 66, JUMPX = 67, FASTCALL = 68, COVERAGE = 69, CAPTURE = 70, SUBRK = 71, DIVRK = 72, FASTCALL1 = 73,
        FASTCALL2 = 74, FASTCALL2K = 75, FORGPREP = 76, JUMPXEQKNIL = 77, JUMPXEQKB = 78, JUMPXEQKN = 79, JUMPXEQKS = 80, IDIV = 81, IDIVK = 82,
        // bytecode v9+: (83-85 are in-memory forms of GETTABLEKS / SETTABLEKS / NAMECALL; read as those)
        GETUDATAKS = 83, SETUDATAKS = 84, NAMECALLUDATA = 85, NEWCLASSMEMBER = 86, CALLFB = 87, CMPPROTO = 88, FASTPCALL = 89,
        NEWCLASS = 90, CONSTRUCT = 91, FINCONSTRUCT = 92, GETPRIVATEFIELD = 93, SETPRIVATEFIELD = 94;

    public static readonly string[] Names = {
        "NOP","BREAK","LOADNIL","LOADB","LOADN","LOADK","MOVE","GETGLOBAL","SETGLOBAL","GETUPVAL","SETUPVAL","CLOSEUPVALS","GETIMPORT",
        "GETTABLE","SETTABLE","GETTABLEKS","SETTABLEKS","GETTABLEN","SETTABLEN","NEWCLOSURE","NAMECALL","CALL","RETURN","JUMP","JUMPBACK",
        "JUMPIF","JUMPIFNOT","JUMPIFEQ","JUMPIFLE","JUMPIFLT","JUMPIFNOTEQ","JUMPIFNOTLE","JUMPIFNOTLT","ADD","SUB","MUL","DIV","MOD","POW",
        "ADDK","SUBK","MULK","DIVK","MODK","POWK","AND","OR","ANDK","ORK","CONCAT","NOT","MINUS","LENGTH","NEWTABLE","DUPTABLE","SETLIST",
        "FORNPREP","FORNLOOP","FORGLOOP","FORGPREP_INEXT","FASTCALL3","FORGPREP_NEXT","NATIVECALL","GETVARARGS","DUPCLOSURE","PREPVARARGS",
        "LOADKX","JUMPX","FASTCALL","COVERAGE","CAPTURE","SUBRK","DIVRK","FASTCALL1","FASTCALL2","FASTCALL2K","FORGPREP","JUMPXEQKNIL",
        "JUMPXEQKB","JUMPXEQKN","JUMPXEQKS","IDIV","IDIVK","GETUDATAKS","SETUDATAKS","NAMECALLUDATA","NEWCLASSMEMBER","CALLFB","CMPPROTO",
        "FASTPCALL","NEWCLASS","CONSTRUCT","FINCONSTRUCT","GETPRIVATEFIELD","SETPRIVATEFIELD",
    };
    public static string Name(int op) => op >= 0 && op < Names.Length ? Names[op] : "OP_" + op;

    public static bool HasAux(int op) => op is GETGLOBAL or SETGLOBAL or GETIMPORT or GETTABLEKS or SETTABLEKS or NAMECALL
        or JUMPIFEQ or JUMPIFLE or JUMPIFLT or JUMPIFNOTEQ or JUMPIFNOTLE or JUMPIFNOTLT or NEWTABLE or SETLIST or FORGLOOP
        or LOADKX or FASTCALL2 or FASTCALL2K or FASTCALL3 or JUMPXEQKNIL or JUMPXEQKB or JUMPXEQKN or JUMPXEQKS
        or GETUDATAKS or SETUDATAKS or NAMECALLUDATA or NEWCLASSMEMBER or CALLFB or CMPPROTO or NEWCLASS or CONSTRUCT or GETPRIVATEFIELD or SETPRIVATEFIELD;
    public static bool IsCond(int op) => op is JUMPIF or JUMPIFNOT or (>= JUMPIFEQ and <= JUMPIFNOTLT) or (>= JUMPXEQKNIL and <= JUMPXEQKS);
    public static bool IsFast(int op) => op is FASTCALL or FASTCALL1 or FASTCALL2 or FASTCALL2K or FASTCALL3;
}

sealed class Chunk {
    public int Version, Main;
    public byte[][] Strings = Array.Empty<byte[]>();
    public Proto[] Protos = Array.Empty<Proto>();
    public bool Encoded;

    sealed class Rd {
        readonly byte[] b; int p;
        public Rd(byte[] b) { this.b = b; }
        void Need(int n) { if (p + n > b.Length) throw new Exception("The bytecode ends too early (is it complete?)"); }
        public byte U8() { Need(1); return b[p++]; }
        public int Pos { get => p; set { if (value < 0 || value > b.Length) throw new Exception("Bad function size in the bytecode"); p = value; } }
        public ulong Var64() { ulong r = 0; int s = 0; byte x; do { x = U8(); r |= (ulong)(x & 127) << s; s += 7; } while ((x & 128) != 0 && s < 70); return r; }
        public int Var() { int r = 0, s = 0; byte x; do { x = U8(); r |= (x & 127) << s; s += 7; } while ((x & 128) != 0 && s < 35); return r; }
        public uint U32() { Need(4); var v = BitConverter.ToUInt32(b, p); p += 4; return v; }
        public int I32() => (int)U32();
        public double F64() { Need(8); var v = BitConverter.ToDouble(b, p); p += 8; return v; }
        public float F32() { Need(4); var v = BitConverter.ToSingle(b, p); p += 4; return v; }
        public byte[] Bytes(int n) { if (n < 0) throw new Exception("Bad length in the bytecode"); Need(n); var r = b[p..(p + n)]; p += n; return r; }
        public void Skip(int n) { Need(n); p += n; }
    }

    public string Str(int oneBased) => oneBased <= 0 || oneBased > Strings.Length ? "" : Encoding.UTF8.GetString(Strings[oneBased - 1]);

    public static Chunk Read(byte[] data) {
        if (data.Length == 0) throw new Exception("The script is empty (no bytecode).");
        var r = new Rd(data);
        var c = new Chunk { Version = r.U8() };
        if (c.Version == 0) throw new Exception("This bytecode is a compile error: " + Encoding.UTF8.GetString(data, 1, data.Length - 1));
        if (c.Version < 3 || c.Version > Decompiler.MaxVersion) throw new Exception(c.Version > Decompiler.MaxVersion && c.Version < 64
            ? $"This script uses Luau bytecode version {c.Version}, newer than Rhyolite Decomp reads (3 to {Decompiler.MaxVersion}). Update Rhyolite"
            : $"Luau bytecode version {c.Version} isn't one Rhyolite Decomp knows (3 to {Decompiler.MaxVersion}). Is this bytecode?");
        int typesVersion = c.Version >= 4 ? r.U8() : 0;
        c.Strings = new byte[r.Var()][];
        for (int i = 0; i < c.Strings.Length; i++) c.Strings[i] = r.Bytes(r.Var());
        if (typesVersion == 3) while (true) { int idx = r.U8(); if (idx == 0) break; r.Var(); }
        c.Protos = new Proto[r.Var()];
        for (int pi = 0; pi < c.Protos.Length; pi++) {
            // v12+: each function starts with its size, so whatever comes after its known parts can be skipped
            int size = c.Version >= 12 ? r.Var() : -1, start = r.Pos;
            var p = new Proto { Id = pi, MaxStack = r.U8(), NumParams = r.U8(), NumUps = r.U8(), Vararg = r.U8() != 0 };
            if (c.Version >= 4) { p.Flags = r.U8(); r.Skip(r.Var()); }
            p.Raw = new uint[r.Var()];
            for (int i = 0; i < p.Raw.Length; i++) p.Raw[i] = r.U32();
            p.K = new KConst[r.Var()];
            for (int i = 0; i < p.K.Length; i++) {
                var k = new KConst(); int t = r.U8();
                switch (t) {
                    case 0: k.T = KT.Nil; break;
                    case 1: k.T = KT.Bool; k.B = r.U8() != 0; break;
                    case 2: k.T = KT.Num; k.N = r.F64(); break;
                    case 3: { k.T = KT.Str; int s = r.Var(); k.S = s == 0 || s > c.Strings.Length ? Array.Empty<byte>() : c.Strings[s - 1]; break; }
                    case 4: k.T = KT.Import; k.Imp = r.U32(); break;
                    case 5: { k.T = KT.Table; int n = r.Var(); for (int j = 0; j < n; j++) r.Var(); break; }
                    case 6: k.T = KT.Closure; k.Proto = r.Var(); break;
                    case 7: k.T = KT.Vector; k.V = new[] { r.F32(), r.F32(), r.F32(), r.F32() }; break;
                    case 8: { k.T = KT.Table; int n = r.Var(); k.Prefilled = new(); for (int j = 0; j < n; j++) { int key = r.Var(); int val = r.I32(); k.Prefilled.Add((key, val)); } break; }
                    case 9: k.T = KT.Num; k.N = (double)(long)r.Var64(); break; // (v8's integer constants, no longer made)
                    case 10: { // a class shape (Luau classes): skipped, shown as nil
                        k.T = KT.Nil; r.Var(); int privF = r.U8(), privM = r.U8(); int props = r.Var(), meths = r.Var();
                        int n = (props - privF) + (meths - privM); for (int j = 0; j < n; j++) r.Var(); break;
                    }
                    case 11: k.T = KT.Vector; k.V = new[] { (float)r.F64(), (float)r.F64(), (float)r.F64(), (float)r.F64() }; break; // v13: a double-precision vector
                    default: throw new Exception($"Unknown constant type {t} (newer bytecode than this decompiler knows)");
                }
                p.K[i] = k;
            }
            p.Kids = new int[r.Var()];
            for (int i = 0; i < p.Kids.Length; i++) p.Kids[i] = r.Var();
            r.Var(); // line defined
            int dn = r.Var(); p.Name = dn == 0 ? null : c.Str(dn);
            if (r.U8() != 0) {
                int gap = r.U8();
                int intervals = p.Raw.Length == 0 ? 0 : ((p.Raw.Length - 1) >> gap) + 1;
                r.Skip(p.Raw.Length); r.Skip(intervals * 4);
            }
            if (r.U8() != 0) {
                int n = r.Var();
                for (int i = 0; i < n; i++) { var nm = c.Str(r.Var()); int s = r.Var(), e = r.Var(); int reg = r.U8(); p.Locs.Add((nm, s, e, reg)); }
                int nu = r.Var();
                for (int i = 0; i < nu; i++) p.UpNames.Add(c.Str(r.Var()));
            }
            if (size >= 0) r.Pos = start + size; // v12+: the feedback vector, cost and anything newer, skipped
            else if (c.Version >= 11) { int fb = r.Var(); for (int i = 0; i < fb; i++) { r.U8(); r.Var(); } }
            c.Protos[pi] = p;
        }
        c.Main = r.Var();
        if (c.Main < 0 || c.Main >= c.Protos.Length) throw new Exception("Bad main function in the bytecode");
        // Roblox's client encodes the opcode byte (op * 227); every function ends with RETURN, so whichever reading gives that wins
        int plain = 0, enc = 0;
        foreach (var p in c.Protos) if (p.Raw.Length > 0) {
            int last = (int)(p.Raw[^1] & 0xFF);
            if (last == Op.RETURN) plain++;
            if (((last * 203) & 0xFF) == Op.RETURN) enc++;
        }
        c.Encoded = enc > plain;
        foreach (var p in c.Protos) p.Code = Decode(p.Raw, c.Encoded);
        return c;
    }

    static Ins[] Decode(uint[] raw, bool encoded) {
        var code = new Ins[raw.Length];
        for (int pc = 0; pc < raw.Length; pc++) {
            uint w = raw[pc];
            int op = (int)(w & 0xFF); if (encoded) op = (op * 203) & 0xFF;
            bool aux = Op.HasAux(op);
            // newer opcodes that mean an older one for decompiling: the userdata forms, a call that records stats, and
            // pcall's fast path / a proto check (both only shortcuts: skipped like the other fast calls)
            int as_ = op switch { Op.GETUDATAKS => Op.GETTABLEKS, Op.SETUDATAKS => Op.SETTABLEKS, Op.NAMECALLUDATA => Op.NAMECALL, Op.CALLFB => Op.CALL, Op.FASTPCALL => Op.FASTCALL, Op.CMPPROTO => Op.NOP, _ => op };
            var x = new Ins { Op = as_, A = (int)((w >> 8) & 0xFF), B = (int)((w >> 16) & 0xFF), C = (int)((w >> 24) & 0xFF), D = (int)w >> 16, E = (int)w >> 8, Size = 1 };
            if (op is >= Op.NEWCLASSMEMBER and <= Op.SETPRIVATEFIELD && op is not (Op.CALLFB or Op.CMPPROTO or Op.FASTPCALL))
                throw new Exception("This script uses Luau classes (" + Op.Name(op) + "), which Rhyolite Decomp can't rebuild yet");
            if (aux && pc + 1 < raw.Length) {
                x.Aux = raw[pc + 1];
                if (op is Op.GETUDATAKS or Op.SETUDATAKS or Op.NAMECALLUDATA) x.Aux &= 0xFFFF; // (the top half is an atom id)
                x.Size = 2; code[pc] = x; pc++; code[pc] = new Ins { IsAux = true, Op = -1, Size = 1 }; continue;
            }
            code[pc] = x;
        }
        return code;
    }

    public static string KText(Chunk c, Proto p, int i) {
        if (i < 0 || i >= p.K.Length) return "K" + i;
        var k = p.K[i];
        return k.T switch {
            KT.Nil => "nil", KT.Bool => k.B ? "true" : "false", KT.Num => Printer.Num(k.N), KT.Str => Printer.Str(k.S!),
            KT.Import => ImportName(c, p, k.Imp), KT.Closure => "function " + k.Proto, KT.Vector => $"Vector3.new({Printer.Num(k.V![0])}, {Printer.Num(k.V[1])}, {Printer.Num(k.V[2])})",
            _ => "{...}",
        };
    }
    public static string ImportName(Chunk c, Proto p, uint id) {
        int count = (int)(id >> 30);
        var parts = new List<string>();
        for (int n = 0; n < count; n++) {
            int ki = (int)((id >> (20 - 10 * n)) & 1023);
            parts.Add(ki < p.K.Length && p.K[ki].S is { } s ? Encoding.UTF8.GetString(s) : "?");
        }
        return string.Join(".", parts);
    }

    public static string Disasm(Chunk c, Proto p, string pad) {
        var sb = new StringBuilder();
        for (int pc = 0; pc < p.Code.Length; pc++) {
            var x = p.Code[pc]; if (x.IsAux) continue;
            string args = x.Op switch {
                Op.LOADN or Op.JUMP or Op.JUMPBACK or Op.JUMPIF or Op.JUMPIFNOT or Op.FORNPREP or Op.FORNLOOP or Op.FORGPREP or Op.FORGPREP_INEXT
                    or Op.FORGPREP_NEXT or Op.NEWCLOSURE or Op.DUPCLOSURE or Op.LOADK or Op.DUPTABLE => $"R{x.A} {x.D}",
                Op.JUMPX => $"{x.E}",
                _ => $"R{x.A} {x.B} {x.C}",
            };
            string note = x.Op switch {
                Op.LOADK or Op.DUPCLOSURE => KText(c, p, x.D),
                Op.LOADKX => KText(c, p, (int)x.Aux),
                Op.GETGLOBAL or Op.SETGLOBAL or Op.GETTABLEKS or Op.SETTABLEKS or Op.NAMECALL => KText(c, p, (int)x.Aux),
                Op.GETIMPORT => ImportName(c, p, x.Aux),
                Op.JUMP or Op.JUMPBACK or Op.JUMPIF or Op.JUMPIFNOT or Op.FORNPREP or Op.FORNLOOP or Op.FORGPREP or Op.FORGPREP_INEXT or Op.FORGPREP_NEXT
                    or (>= Op.JUMPIFEQ and <= Op.JUMPIFNOTLT) or (>= Op.JUMPXEQKNIL and <= Op.JUMPXEQKS) => "to " + (pc + 1 + x.D),
                Op.JUMPX => "to " + (pc + 1 + x.E),
                _ => "",
            };
            if (x.Size == 2) args += $" aux={x.Aux}";
            var line = $"{pad}{pc,5}  {Op.Name(x.Op),-15}{args}";
            if (note != "") line = line.PadRight(pad.Length + 44) + "; " + note.Replace("\n", "\\n");
            sb.Append(line).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }
}
