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
    public static DateTime LastRun { get; private set; }
    public static string LastNote { get; private set; } = "";

    public static void Start() => new Thread(Loop) { IsBackground = true, Name = "anti-afk" }.Start();

    /// seconds since the person last touched the mouse or keyboard (Windows)
    static double IdleSeconds() {
        if (!OperatingSystem.IsWindows()) return 999;
        var i = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref i) ? (GetTickCount() - i.Time) / 1000.0 : 999;
    }

    static void Loop() {
        while (true) {
            Thread.Sleep(15000);
            try {
                var s = AccountSettings.Get();
                if (!s.AntiAfk) continue;
                var every = TimeSpan.FromMinutes(Math.Clamp(s.AntiAfkMinutes, 1, 19));
                var due = Manager.List().Where(p => p.HasWindow && !p.Headless && (!last.TryGetValue(p.Pid, out var at) || DateTime.UtcNow - at >= every)).ToList();
                foreach (var gone in last.Keys.Where(k => due.All(p => p.Pid != k) && !Procs.IsRoblox(k)).ToList()) last.Remove(gone);
                if (due.Count == 0) continue;
                // not in the middle of the person typing or clicking: wait (up to a minute) for a pause
                for (int i = 0; i < 12 && IdleSeconds() < 2; i++) Thread.Sleep(5000);
                int done = 0;
                foreach (var p in due) {
                    last[p.Pid] = DateTime.UtcNow;
                    if (s.AntiAfkBackground ? Nudge(p.Pid, s.AntiAfkAction) : Poke(p.Pid, s.AntiAfkAction)) done++;
                    Thread.Sleep(250);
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
