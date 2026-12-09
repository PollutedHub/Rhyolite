using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Where you click (or point) in a WebClient's window, as 0-1 across and down its picture and in pixels: the input
/// script editor's "Pick a spot" and "Record clicks". Watches the mouse with a low-level hook while it's on; clicks
/// still go through to the game as normal. Windows only.
public static class ClickPicker {
    /// Button: 1 left, 2 middle (wheel click), 3 right, 0 a move; Wheel: notches turned (+ up), 0 when not a scroll
    public readonly record struct Spot(uint Pid, double X, double Y, int Px, int Py, int Button, double Wheel = 0);
    /// a click in a WebClient (button 1 left, 2 middle, 3 right)
    public static event Action<Spot>? Clicked;
    /// the mouse wheel turned over a WebClient
    public static event Action<Spot>? Scrolled;
    /// the pointer moving over a WebClient (at most ~20 a second)
    public static event Action<Spot>? Moved;
    public static bool Supported => OperatingSystem.IsWindows();
    public static bool On => thread != null;

    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MouseLL { public Pt P; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [DllImport("user32")] static extern IntPtr SetWindowsHookExW(int id, HookProc f, IntPtr mod, uint thread);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern int GetMessageW(out Msg m, IntPtr h, uint a, uint b);
    [DllImport("user32")] static extern bool PostThreadMessageW(uint t, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? n);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Pt p);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool ScreenToClient(IntPtr h, ref Pt p);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Rect r);
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr H; public uint M; public IntPtr W, L; public uint T; public Pt P; }

    static Thread? thread; static uint threadId; static HookProc? proc;
    static long lastMove;

    public static void Start() {
        if (!Supported || thread != null) return;
        thread = new Thread(Loop) { IsBackground = true, Name = "click picker" };
        thread.Start();
    }
    public static void Stop() {
        if (thread == null) return;
        if (threadId != 0) PostThreadMessageW(threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        thread = null; threadId = 0;
    }

    static void Loop() {
        threadId = GetCurrentThreadId();
        proc = (code, w, l) => {
            if (code >= 0) {
                var m = Marshal.PtrToStructure<MouseLL>(l);
                uint msg = (uint)w;
                int button = msg switch { 0x0201 => 1, 0x0207 => 2, 0x0204 => 3, _ => 0 };
                double wheel = msg == 0x020A ? (short)(m.Data >> 16) / 120.0 : 0;
                if (button != 0 || wheel != 0 || (msg == 0x0200 && Environment.TickCount64 - lastMove > 50)) {
                    if (msg == 0x0200) lastMove = Environment.TickCount64;
                    var p = m.P; // work it out off the hook (Windows drops a hook that takes long)
                    ThreadPool.QueueUserWorkItem(_ => Report(p, button, wheel));
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        };
        var hook = SetWindowsHookExW(14 /* WH_MOUSE_LL */, proc, GetModuleHandleW(null), 0);
        try { while (GetMessageW(out _, IntPtr.Zero, 0, 0) > 0) { } }
        finally { if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); }
    }

    static void Report(Pt screen, int button, double wheel) {
        try {
            var h = WindowFromPoint(screen); if (h == IntPtr.Zero) return;
            var top = GetAncestor(h, 2 /* GA_ROOT */);
            GetWindowThreadProcessId(top, out var pid);
            if (!Procs.IsWebClient(pid)) return;
            var c = screen;
            if (!ScreenToClient(top, ref c) || !GetClientRect(top, out var rc)) return;
            int w = rc.R - rc.L, ht = rc.B - rc.T; if (w <= 0 || ht <= 0) return;
            if (c.X < 0 || c.Y < 0 || c.X >= w || c.Y >= ht) return; // the title bar or border
            var spot = new Spot(pid, Math.Round(c.X / (double)w, 3), Math.Round(c.Y / (double)ht, 3), c.X, c.Y, button, wheel);
            if (wheel != 0) Scrolled?.Invoke(spot); else if (button != 0) Clicked?.Invoke(spot); else Moved?.Invoke(spot);
        } catch { }
    }
}
