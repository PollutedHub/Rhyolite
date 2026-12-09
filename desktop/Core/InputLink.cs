using System.Collections.Concurrent;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Linked instances (Windows): Shift+click two or more Robloxes in Instances and whatever you do in the one in front
/// (keys, clicks, the mouse, the wheel) also goes to the others, so they can be played together. The keyboard and
/// mouse are watched (low-level hooks, only while two or more are linked) and each event is handed to the other
/// windows as their own window messages, in the same place on their picture (nothing is brought to the front).
public static class InputLink {
    [DllImport("user32")] static extern IntPtr SetWindowsHookExW(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern int GetMessageW(out Msg m, IntPtr h, uint min, uint max);
    [DllImport("user32")] static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern bool ScreenToClient(IntPtr h, ref Pt p);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Pt p);
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W, L; public uint Time; public Pt P; }
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct KbdLL { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct MouseLL { public Pt P; public uint Data, Flags, Time; public IntPtr Extra; }

    static readonly HashSet<uint> linked = new();
    public static event Action? Changed;
    public static bool IsLinked(uint pid) { lock (linked) return linked.Contains(pid); }
    public static int Count { get { lock (linked) return linked.Count; } }
    public static bool Supported => OperatingSystem.IsWindows();

    /// Shift+click: in or out of the linked group
    public static void Toggle(uint pid) {
        if (!Supported) return;
        lock (linked) { if (!linked.Add(pid)) linked.Remove(pid); }
        Sync(); Changed?.Invoke();
    }
    public static void Clear() { lock (linked) linked.Clear(); Sync(); Changed?.Invoke(); }
    /// Robloxes that closed drop out
    public static void Keep(IEnumerable<uint> alive) {
        var set = alive.ToHashSet(); bool changed;
        lock (linked) changed = linked.RemoveWhere(p => !set.Contains(p)) > 0;
        if (changed) { Sync(); Changed?.Invoke(); }
    }

    /* ---------- the hooks: on their own thread with a message loop (only while 2+ are linked) ---------- */
    static Thread? hookThread; static uint hookThreadId;
    static HookProc? kbProc, msProc; // (kept, so the delegates aren't collected while Windows calls them)
    static readonly BlockingCollection<(int kind, uint a, uint b, uint flags, int x, int y)> events = new(new ConcurrentQueue<(int, uint, uint, uint, int, int)>(), 4096);
    static Thread? worker;

    /* ---------- through the bridge (1.36+): Roblox ignores keys sent to a window that isn't in front, so the one
       you play reports how its character moves and the others move the same way; other keys and clicks are
       pressed inside each game ---------- */
    static readonly Version LinkBridge = new(1, 36);
    static readonly object rmu = new();
    static readonly Dictionary<int, string> roles = new(); // device id -> lead / follow
    static readonly Dictionary<uint, int> bridged = new();  // linked pid -> its device id (bridge new enough)
    static uint leader;
    static Thread? roleThread;
    static bool relayHooked;

    static void StartRoles() {
        if (!relayHooked) {
            relayHooked = true;
            Hub.Instance.FromBridge += (d, m) => {
                if (m.Str("type") != "linkmove") return;
                List<int> to;
                lock (rmu) { if (!roles.TryGetValue(d.Id, out var r) || r != "lead") return; to = roles.Where(kv => kv.Value == "follow").Select(kv => kv.Key).ToList(); }
                if (to.Count == 0) return;
                var raw = m.ToJsonString();
                foreach (var id in to) Hub.Instance.SendTo(id, raw);
            };
        }
        if (roleThread != null) return;
        roleThread = new Thread(() => { while (true) { Thread.Sleep(300); try { UpdateRoles(); } catch { } } }) { IsBackground = true, Name = "input link roles" };
        roleThread.Start();
    }
    static void UpdateRoles() {
        var want = new Dictionary<int, string>();
        var map = new Dictionary<uint, int>();
        if (Count >= 2) {
            uint fg = Win32.ForegroundPid();
            List<uint> l; lock (linked) l = linked.ToList();
            if (l.Contains(fg)) leader = fg; else if (!l.Contains(leader)) leader = 0;
            foreach (var pid in l) {
                var d = Manager.DeviceFor(pid);
                if (d == null || !Version.TryParse(d.Bridge, out var v) || v < LinkBridge) continue;
                map[pid] = d.Id;
                want[d.Id] = leader == 0 ? "off" : pid == leader ? "lead" : "follow";
            }
        }
        List<(int id, string role)> send = new();
        lock (rmu) {
            bridged.Clear(); foreach (var kv in map) bridged[kv.Key] = kv.Value;
            foreach (var (id, r) in want) if (!roles.TryGetValue(id, out var was) || was != r) send.Add((id, r));
            foreach (var id in roles.Keys.Where(k => !want.ContainsKey(k)).ToList()) { send.Add((id, "off")); roles.Remove(id); }
        }
        foreach (var (id, r) in send) {
            bool ok = Hub.Instance.SendTo(id, "{\"type\":\"link\",\"role\":\"" + r + "\"}");
            lock (rmu) { if (ok && r != "off") roles[id] = r; else roles.Remove(id); }
        }
    }
    static int? BridgeOf(uint pid) { lock (rmu) return bridged.TryGetValue(pid, out var id) ? id : null; }

    /// Windows key code -> Roblox KeyCode name
    static string? KeyName(uint vk) {
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x30 && vk <= 0x39) return new[] { "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine" }[vk - 0x30];
        if (vk >= 0x70 && vk <= 0x7B) return "F" + (vk - 0x6F);
        if (vk >= 0x60 && vk <= 0x69) return "KeypadZero,KeypadOne,KeypadTwo,KeypadThree,KeypadFour,KeypadFive,KeypadSix,KeypadSeven,KeypadEight,KeypadNine".Split(',')[vk - 0x60];
        return vk switch {
            0x20 => "Space", 0x0D => "Return", 0x09 => "Tab", 0x1B => "Escape", 0x08 => "Backspace",
            0x10 or 0xA0 => "LeftShift", 0xA1 => "RightShift", 0x11 or 0xA2 => "LeftControl", 0xA3 => "RightControl", 0x12 or 0xA4 => "LeftAlt", 0xA5 => "RightAlt",
            0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0x2E => "Delete", 0x2D => "Insert", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
            0xBA => "Semicolon", 0xBB => "Equals", 0xBC => "Comma", 0xBD => "Minus", 0xBE => "Period", 0xBF => "Slash", 0xC0 => "Backquote", 0xDB => "LeftBracket", 0xDC => "BackSlash", 0xDD => "RightBracket", 0xDE => "Quote",
            0x14 => "CapsLock", _ => null,
        };
    }
    // moving and jumping are copied as movement (so they aren't pressed twice)
    static bool MoveKey(uint vk) => vk is 0x57 or 0x41 or 0x53 or 0x44 or 0x20 or 0x25 or 0x26 or 0x27 or 0x28;

    static void Sync() {
        bool want = Count >= 2;
        if (want) StartRoles();
        if (want && hookThread == null) {
            hookThread = new Thread(HookLoop) { IsBackground = true, Name = "input link hooks" };
            hookThread.Start();
            worker ??= new Thread(Work) { IsBackground = true, Name = "input link" };
            if (!worker.IsAlive) worker.Start();
        } else if (!want && hookThread != null) {
            if (hookThreadId != 0) PostThreadMessageW(hookThreadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
            hookThread = null; hookThreadId = 0;
        }
    }

    static void HookLoop() {
        hookThreadId = GetCurrentThreadId();
        var mod = GetModuleHandleW(null);
        // the hooks only note what happened and return straight away (Windows drops a hook that takes too long)
        kbProc = (code, w, l) => {
            if (code >= 0) {
                var k = Marshal.PtrToStructure<KbdLL>(l);
                if ((k.Flags & 0x10) == 0) events.TryAdd((0, (uint)w, k.Vk, k.Flags, (int)k.Scan, 0)); // (not ones made by software)
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        };
        msProc = (code, w, l) => {
            if (code >= 0) {
                var m = Marshal.PtrToStructure<MouseLL>(l);
                if ((m.Flags & 1) == 0) events.TryAdd((1, (uint)w, m.Data, m.Flags, m.P.X, m.P.Y));
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        };
        var kb = SetWindowsHookExW(13 /* WH_KEYBOARD_LL */, kbProc, mod, 0);
        var ms = SetWindowsHookExW(14 /* WH_MOUSE_LL */, msProc, mod, 0);
        try { while (GetMessageW(out _, IntPtr.Zero, 0, 0) > 0) { } }
        finally { if (kb != IntPtr.Zero) UnhookWindowsHookEx(kb); if (ms != IntPtr.Zero) UnhookWindowsHookEx(ms); }
    }

    static void Bridge((int kind, uint a, uint b, uint flags, int x, int y) e, IntPtr src, List<int> devices, bool leadBridged) {
        string? msg = null;
        if (e.kind == 0) {
            if (leadBridged && MoveKey(e.b)) return; // its movement is copied already
            var name = KeyName(e.b); if (name == null) return;
            bool down = e.a is 0x0100 or 0x0104;
            msg = "{\"type\":\"linkkey\",\"key\":\"" + name + "\",\"down\":" + (down ? "true" : "false") + "}";
        } else {
            int button = e.a is 0x0201 or 0x0202 ? 0 : e.a is 0x0204 or 0x0205 ? 1 : -1;
            if (button < 0) return; // clicks only (moving the mouse isn't copied)
            var p = new Pt { X = e.x, Y = e.y };
            if (!ScreenToClient(src, ref p) || !GetClientRect(src, out var sr)) return;
            double fx = p.X / Math.Max(1.0, sr.R - sr.L), fy = p.Y / Math.Max(1.0, sr.B - sr.T);
            if (fx < 0 || fy < 0 || fx > 1 || fy > 1) return;
            bool down = e.a is 0x0201 or 0x0204;
            msg = System.FormattableString.Invariant($"{{\"type\":\"linkclick\",\"x\":{fx:0.0000},\"y\":{fy:0.0000},\"button\":{button},\"down\":{(down ? "true" : "false")}}}");
        }
        foreach (var id in devices) Hub.Instance.SendTo(id, msg);
    }

    static void ToWebClients((int kind, uint a, uint b, uint flags, int x, int y) e, IntPtr src, List<uint> pids) {
        string? line = null;
        if (e.kind == 0) {
            int sc = WebClient.Scancode(e.b); if (sc == 0) return;
            bool down = e.a is 0x0100 or 0x0104;
            line = $"key {(down ? "down" : "up")} {sc}";
        } else {
            var p = new Pt { X = e.x, Y = e.y };
            if (!ScreenToClient(src, ref p) || !GetClientRect(src, out var sr)) return;
            double fx = p.X / Math.Max(1.0, sr.R - sr.L), fy = p.Y / Math.Max(1.0, sr.B - sr.T);
            if (fx < 0 || fy < 0 || fx > 1 || fy > 1) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string xy = fx.ToString("0.0000", inv) + " " + fy.ToString("0.0000", inv);
            line = e.a switch {
                0x0200 => "mouse move " + xy,
                0x0201 => "mouse down 1 " + xy, 0x0202 => "mouse up 1 " + xy,
                0x0204 => "mouse down 3 " + xy, 0x0205 => "mouse up 3 " + xy,
                0x0207 => "mouse down 2 " + xy, 0x0208 => "mouse up 2 " + xy,
                0x020A => "wheel " + ((short)(e.b >> 16) / 120.0).ToString("0.##", inv),
                _ => null,
            };
        }
        if (line == null) return;
        foreach (var pid in pids) WebClient.Input(pid, line);
    }

    static IntPtr Lp(int x, int y) => (IntPtr)((y << 16) | (x & 0xFFFF));
    static uint buttons; // which buttons are held (the moves in between carry them)
    static DateTime activatedAt;

    static void Work() {
        foreach (var e in events.GetConsumingEnumerable()) {
            try { Handle(e); } catch { }
        }
    }

    static void Handle((int kind, uint a, uint b, uint flags, int x, int y) e) {
        if (Count < 2) return;
        // only while one of the linked Robloxes is the window in front: everything else on the PC is left alone
        uint fg = Win32.ForegroundPid();
        List<uint> others; lock (linked) { if (!linked.Contains(fg)) return; others = linked.Where(p => p != fg).ToList(); }
        var src = Win32.RobloxWindow(fg); if (src == IntPtr.Zero) return;
        var viaBridge = others.Select(BridgeOf).Where(x => x != null).Select(x => x!.Value).ToList();
        bool leadBridged = BridgeOf(fg) != null;
        // WebClients take input through their pipe: delivered whether or not they're in front, exactly as typed
        var web = others.Where(p => Procs.IsWebClient(p)).ToList();
        var targets = others.Where(p => BridgeOf(p) == null && !web.Contains(p)).Select(Win32.RobloxWindow).Where(h => h != IntPtr.Zero).ToList();
        if (viaBridge.Count > 0) Bridge(e, src, viaBridge, leadBridged);
        if (web.Count > 0) ToWebClients(e, src, web);
        if (targets.Count == 0) return;
        // they take input as if each were the active window (games ignore input while they think they're behind)
        if ((DateTime.UtcNow - activatedAt).TotalSeconds > 2) {
            activatedAt = DateTime.UtcNow;
            foreach (var h in targets) { PostMessageW(GetAncestor(h, 2), 0x0006, (IntPtr)1, IntPtr.Zero); PostMessageW(h, 0x0007, IntPtr.Zero, IntPtr.Zero); }
        }
        if (e.kind == 0) {
            // a key: WM_KEYDOWN / UP (system keys too), with its scan code and extended flag
            uint msg = e.a; bool up = msg is 0x0101 or 0x0105;
            uint lp = 1u | ((uint)e.x << 16) | ((e.flags & 1) != 0 ? 1u << 24 : 0) | (up ? 3u << 30 : 0);
            foreach (var h in targets) PostMessageW(h, msg, (IntPtr)e.b, (IntPtr)(long)lp);
            return;
        }
        // the mouse: the same spot on each window's picture (0-1 across and down the one in front)
        var p = new Pt { X = e.x, Y = e.y };
        if (!ScreenToClient(src, ref p) || !GetClientRect(src, out var sr)) return;
        double sw = Math.Max(1, sr.R - sr.L), sh = Math.Max(1, sr.B - sr.T);
        double fx = p.X / sw, fy = p.Y / sh;
        if (fx < 0 || fy < 0 || fx > 1 || fy > 1) return; // outside its picture
        uint m = e.a;
        if (m == 0x0201) buttons |= 1; else if (m == 0x0202) buttons &= ~1u;
        else if (m == 0x0204) buttons |= 2; else if (m == 0x0205) buttons &= ~2u;
        else if (m == 0x0207) buttons |= 0x10; else if (m == 0x0208) buttons &= ~0x10u;
        foreach (var h in targets) {
            if (!GetClientRect(h, out var r)) continue;
            int cx = (int)Math.Round(fx * (r.R - r.L - 1)), cy = (int)Math.Round(fy * (r.B - r.T - 1));
            if (m == 0x020A) { // wheel: screen position, the turn in the high word
                var sp = new Pt { X = cx, Y = cy }; ClientToScreen(h, ref sp);
                PostMessageW(h, m, (IntPtr)(int)((e.b & 0xFFFF0000) | buttons), Lp(sp.X, sp.Y));
            } else PostMessageW(h, m, (IntPtr)buttons, Lp(cx, cy));
        }
    }
}
