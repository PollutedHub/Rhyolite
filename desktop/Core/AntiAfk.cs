using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Anti-AFK (no bridge): Roblox kicks a player who does nothing for 20 minutes. Every few minutes each running
/// Roblox gets a moment of real input (a jump, or a small camera turn): it's brought to the front for a split
/// second, the key is pressed, and whatever was in front goes back. A Roblox you're playing in is left alone.
public static class AntiAfk {
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    [DllImport("kernel32")] static extern uint GetTickCount();
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint Size, Time; }
    [DllImport("user32")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KEYBDINPUT Ki; }

    static readonly Dictionary<uint, DateTime> last = new();
    static readonly Dictionary<uint, string> lastHow = new();
    public static DateTime LastRun { get; private set; }
    public static string LastNote { get; private set; } = "";

    /// how long until this Roblox's next nudge (null: Anti-AFK is off); shown on its tile in Instances
    public static TimeSpan? Next(uint pid) {
        var s = AccountSettings.Get(); if (!s.AntiAfk) return null;
        lock (last) return last.TryGetValue(pid, out var at) ? (at + TimeSpan.FromMinutes(Math.Clamp(s.AntiAfkMinutes, 1, 19)) - DateTime.UtcNow) is var l && l > TimeSpan.Zero ? l : TimeSpan.Zero : TimeSpan.Zero;
    }
    /// what happened the last time (for the tile's tooltip)
    public static string LastFor(uint pid) { lock (last) return lastHow.GetValueOrDefault(pid, "Not yet"); }
    /// do it now (the tile's timer, clicked)
    public static void Now(uint pid) => Task.Run(() => { lock (busy) Run(pid, AccountSettings.Get()); });
    static readonly object busy = new();
    static void Run(uint pid, AccountSettings s) {
        lock (last) last[pid] = DateTime.UtcNow;
        bool ok;
        try { ok = s.AntiAfkQuiet ? Nudge(pid, s.AntiAfkAction) : Poke(pid, s.AntiAfkAction); } catch { ok = false; }
        lock (last) lastHow[pid] = (ok ? (s.AntiAfkAction == "turn" ? "Turned the camera" : s.AntiAfkAction == "both" ? "Jumped and turned" : "Jumped") : "Couldn't reach it (minimised?)") + " at " + DateTime.Now.ToString("HH:mm:ss");
    }

    public static void Start() => new Thread(Loop) { IsBackground = true, Name = "anti-afk" }.Start();

    static readonly Version InGame = new(1, 35);
    static readonly Dictionary<int, bool> told = new();
    /// bridges from 1.35 keep their own Roblox from being kicked for idling (LocalPlayer.Idled), so nothing switches windows
    static void TellBridges(bool on) {
        var devs = Hub.Instance.Devices.Where(d => !d.Remote && Version.TryParse(d.Bridge, out var v) && v >= InGame).ToList();
        foreach (var id in told.Keys.Where(k => devs.All(d => d.Id != k)).ToList()) told.Remove(id);
        foreach (var d in devs) {
            if (told.TryGetValue(d.Id, out var was) && was == on) continue;
            if (Hub.Instance.SendTo(d.Id, on ? "{\"type\":\"antiafk\",\"on\":true}" : "{\"type\":\"antiafk\",\"on\":false}")) told[d.Id] = on;
        }
    }

    /// seconds since the person last touched the mouse or keyboard (Windows)
    static double IdleSeconds() {
        if (!OperatingSystem.IsWindows()) return 999;
        var i = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref i) ? (GetTickCount() - i.Time) / 1000.0 : 999;
    }

    static void Loop() {
        while (true) {
            Thread.Sleep(3000);
            try {
                var s = AccountSettings.Get();
                TellBridges(s.AntiAfk);
                if (!s.AntiAfk) continue;
                var every = TimeSpan.FromMinutes(Math.Clamp(s.AntiAfkMinutes, 1, 19));
                var list = Manager.List().Where(p => p.HasWindow && !p.Headless).ToList();
                List<Proc> due;
                lock (last) {
                    // a Roblox seen for the first time starts its countdown now (its timer shows on its tile)
                    foreach (var p in list) if (!last.ContainsKey(p.Pid)) last[p.Pid] = DateTime.UtcNow;
                    foreach (var gone in last.Keys.Where(k => list.All(p => p.Pid != k)).ToList()) { last.Remove(gone); lastHow.Remove(gone); }
                    due = list.Where(p => DateTime.UtcNow - last[p.Pid] >= every).ToList();
                }
                if (due.Count == 0) continue;
                // bringing a Roblox up while someone is using the PC is annoying: while they're active, wait for them to
                // leave it alone for 45 seconds (up to 3 minutes), unless a Roblox is getting close to Roblox's 20 minute kick.
                // Robloxes with a bridge don't need any of this (done inside the game).
                bool NeedsWindow() => due.Any(p => !(Manager.BridgeVersion(p.Pid) is { } v && v >= InGame));
                bool Close() { lock (last) return due.Any(p => DateTime.UtcNow - last[p.Pid] >= TimeSpan.FromMinutes(18)); }
                if (!s.AntiAfkQuiet && NeedsWindow()) for (int i = 0; i < 36 && IdleSeconds() < 45 && !Close(); i++) Thread.Sleep(5000);
                for (int i = 0; i < 12 && IdleSeconds() < 2; i++) Thread.Sleep(5000);
                int done = 0;
                lock (busy) foreach (var p in due) {
                    // a bridge (1.35+) answers Roblox's idle kick inside the game: no window comes up for it
                    if (Manager.BridgeVersion(p.Pid) is { } bv && bv >= InGame) {
                        lock (last) { last[p.Pid] = DateTime.UtcNow; lastHow[p.Pid] = "Kept active inside the game (bridge) at " + DateTime.Now.ToString("HH:mm:ss"); }
                        done++; continue;
                    }
                    Run(p.Pid, s); done++; Thread.Sleep(250);
                }
                LastRun = DateTime.UtcNow; LastNote = $"{done} Roblox{(done == 1 ? "" : "es")} kept active at {DateTime.Now:HH:mm}";
            } catch { }
        }
    }

    /// the same without bringing it up: the key and a small mouse move go to its window as messages (what the phone
    /// uses for a Roblox behind other windows), so nothing on the screen changes
    static bool Nudge(uint pid, string action) {
        if (!OperatingSystem.IsWindows()) return Poke(pid, action);
        var h = Win32.RobloxWindow(pid); if (h == IntPtr.Zero) return false;
        var top = GetAncestor(h, 2);
        if (Win32.GetForegroundWindow() == top && IdleSeconds() < 60) return true; // being played
        string In(string ev, double x = .5, double y = .5, string k = "") => ScreenMirror.Input(pid, ev, x, y, 0, k);
        In("move", .5, .5); Thread.Sleep(40); In("move", .52, .5); Thread.Sleep(40); In("move", .5, .5);
        foreach (var k in action == "both" ? new[] { "Space", "Left" } : new[] { action == "turn" ? "Left" : "Space" }) {
            In("keydown", k: k); Thread.Sleep(120); In("keyup", k: k); Thread.Sleep(150);
        }
        return true;
    }

    /// one moment of input to this Roblox; false if it couldn't
    static bool Poke(uint pid, string action) {
        var key = action switch { "turn" => "Left", "both" => "Space", _ => "Space" };
        if (OperatingSystem.IsWindows()) {
            var h = Win32.RobloxWindow(pid); if (h == IntPtr.Zero) return false;
            var top = GetAncestor(h, 2);
            var before = Win32.GetForegroundWindow();
            // someone playing in it right now: it isn't AFK
            if (before == top && IdleSeconds() < 60) return true;
            if (Win32.IsIconic(top)) return false; // (a minimised Roblox can't take input; its own window would have to come up)
            if (before != top) { keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(top); Thread.Sleep(120); }
            Press(key == "Left" ? (ushort)0x4B : (ushort)0x39, key == "Left", 120);
            if (action == "both") { Thread.Sleep(150); Press(0x4B, true, 120); }
            if (before != top && before != IntPtr.Zero) { Thread.Sleep(80); keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(before); }
            return true;
        }
        if (OperatingSystem.IsMacOS()) {
            var r = ScreenMirror.Input(pid, "keydown", 0, 0, 0, key); Thread.Sleep(120); ScreenMirror.Input(pid, "keyup", 0, 0, 0, key);
            if (action == "both") { Thread.Sleep(150); ScreenMirror.Input(pid, "keydown", 0, 0, 0, "Left"); Thread.Sleep(120); ScreenMirror.Input(pid, "keyup", 0, 0, 0, "Left"); }
            return r == "";
        }
        return false;
    }
    static void Press(ushort scan, bool extended, int holdMs) {
        uint f = 8u | (extended ? 1u : 0u);
        SendInput(1, new[] { new INPUT { Type = 1, Ki = new KEYBDINPUT { Scan = scan, Flags = f } } }, Marshal.SizeOf<INPUT>());
        Thread.Sleep(holdMs);
        SendInput(1, new[] { new INPUT { Type = 1, Ki = new KEYBDINPUT { Scan = scan, Flags = f | 2 } } }, Marshal.SizeOf<INPUT>());
    }
}
