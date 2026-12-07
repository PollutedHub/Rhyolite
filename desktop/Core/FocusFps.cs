using System.Runtime.InteropServices;
using System.Text.Json;
namespace Rhyolite.Core;

/// Focus FPS (Game settings, needs the executor's bridge): Robloxes you're not looking at are capped to a low FPS,
/// and the one you click into (or view) goes back to a steady FPS straight away, so the cap never needs changing by hand.
/// Works for docked Robloxes too (the focused child window counts) and on Mac (the frontmost app).
public static class FocusFps {
    public static bool On { get => Data.Options.Bool("focusFps"); set { Data.Options["focusFps"] = value; Data.Save(); if (!value) Restore(); } }
    /// FPS for Robloxes in the background
    public static int Background { get => (int)Data.Options.Num("focusFpsBg", 15); set { Data.Options["focusFpsBg"] = value; Data.Save(); sent.Clear(); } }
    /// FPS for the one in front (0 = no cap)
    public static int Focused { get => (int)Data.Options.Num("focusFpsFg", 60); set { Data.Options["focusFpsFg"] = value; Data.Save(); sent.Clear(); } }

    static readonly Dictionary<uint, int> sent = new(); // pid -> the cap last sent
    static bool started;
    public static void Start() {
        if (started) return; started = true;
        _ = Task.Run(async () => { while (true) { try { if (On) Tick(); } catch { } await Task.Delay(300); } });
    }
    static void Tick() {
        var procs = Manager.Peek() ?? Manager.List();
        uint front = FrontPid();
        var alive = new HashSet<uint>();
        foreach (var p in procs) {
            if (!p.Bridge || p.UserId == 0) continue; // without the bridge there's nothing to send it to
            alive.Add(p.Pid);
            int fps = p.Pid == front ? Focused : Background;
            if (sent.TryGetValue(p.Pid, out var was) && was == fps) continue;
            if (Hub.Instance.SendToUser(p.UserId, JsonSerializer.Serialize(new { type = "fpscap", fps })) > 0) sent[p.Pid] = fps;
        }
        // gone, or lost the bridge: send again when it's back
        foreach (var pid in sent.Keys.Where(k => !alive.Contains(k)).ToList()) sent.Remove(pid);
    }
    /// turned off: every Roblox back to the usual cap from Game settings
    static void Restore() {
        var fps = Launch.Load().Fps;
        try { foreach (var p in Manager.Peek() ?? Manager.List()) if (p.Bridge && p.UserId != 0) Hub.Instance.SendToUser(p.UserId, JsonSerializer.Serialize(new { type = "fpscap", fps })); } catch { }
        sent.Clear();
    }

    /// the process whose window has the keyboard: a docked Roblox inside Rhyolite counts as itself
    static uint FrontPid() {
        if (OperatingSystem.IsWindows()) {
            var fg = Win32.GetForegroundWindow(); if (fg == IntPtr.Zero) return 0;
            uint tid = Win32.GetWindowThreadProcessId(fg, out var pid);
            var gi = new GuiThreadInfo { cbSize = Marshal.SizeOf<GuiThreadInfo>() };
            if (GetGUIThreadInfo(tid, ref gi) && gi.hwndFocus != IntPtr.Zero) { var fp = Win32.Pid(gi.hwndFocus); if (fp != 0) return fp; }
            return pid;
        }
        if (OperatingSystem.IsMacOS()) {
            try {
                var ws = Msg(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
                var app = ws == IntPtr.Zero ? IntPtr.Zero : Msg(ws, sel_registerName("frontmostApplication"));
                return app == IntPtr.Zero ? 0 : (uint)MsgInt(app, sel_registerName("processIdentifier"));
            } catch { }
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo { public int cbSize; public uint flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public Rect rcCaret; }
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint tid, ref GuiThreadInfo info);
    const string OBJC = "/usr/lib/libobjc.A.dylib";
    [DllImport(OBJC)] static extern IntPtr objc_getClass(string name);
    [DllImport(OBJC)] static extern IntPtr sel_registerName(string name);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr o, IntPtr sel);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] static extern int MsgInt(IntPtr o, IntPtr sel);
}
