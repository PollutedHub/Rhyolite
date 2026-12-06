using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Global hotkeys (App settings): work from anywhere, Rhyolite in front or not.
///   Ctrl+Alt+H (Mac: Control+Option+H)  hide (Windows: minimise) / show every Roblox window
///   Ctrl+Alt+M                          mute / unmute every Roblox (Windows)
///   Ctrl+Alt+X, twice within 2 s        close every Roblox
/// Windows: RegisterHotKey on a thread of its own. Mac: Carbon's RegisterEventHotKey (needs no permission; hiding
/// windows needs Accessibility, like Unlock window size).
public static class Hotkeys {
    public static bool On { get => Data.Options.Bool("hotkeys"); set { Data.Options["hotkeys"] = value; Data.Save(); Apply(); } }
    public static string Combo(char k) => (OperatingSystem.IsMacOS() ? "Control+Option+" : "Ctrl+Alt+") + k;
    static bool hidden; static DateTime closeAsked;

    public static void Apply() {
        try {
            if (OperatingSystem.IsWindows()) WinApply();
            else if (OperatingSystem.IsMacOS()) Avalonia.Threading.Dispatcher.UIThread.Post(MacApply);
        } catch { }
    }

    static void Do(char k) {
        try {
            var procs = Manager.List().Where(p => p.HasWindow || p.Headless).ToList();
            switch (k) {
                case 'H':
                    hidden = !hidden;
                    foreach (var p in procs.Where(p => !Docking.IsDocked(p.Pid) && !p.Headless)) ShowRoblox(p.Pid, !hidden);
                    AccountServices.Notify(hidden ? "Robloxes hidden" : "Robloxes shown", $"{Combo('H')} again to {(hidden ? "show" : "hide")} them.");
                    break;
                case 'M':
                    if (!OperatingSystem.IsWindows()) break;
                    bool mute = procs.Any(p => !Mute.IsMuted(p.Pid));
                    foreach (var p in procs) if (Mute.IsMuted(p.Pid) != mute) Mute.Toggle(p.Pid, p.UserId);
                    AccountServices.Notify(mute ? "Robloxes muted" : "Robloxes unmuted", "");
                    break;
                case 'X':
                    if (DateTime.UtcNow - closeAsked > TimeSpan.FromSeconds(2)) { closeAsked = DateTime.UtcNow; AccountServices.Notify("Close every Roblox?", $"Press {Combo('X')} again within 2 seconds to close all {procs.Count}."); break; }
                    closeAsked = default;
                    foreach (var p in procs) try { Manager.Kill(p.Pid); } catch { }
                    AccountServices.Notify("Closed every Roblox", $"{procs.Count} closed.");
                    break;
            }
        } catch { }
    }
    static void ShowRoblox(uint pid, bool show) {
        // Windows: minimised, not hidden (a hidden Roblox window reads as closed to the rest of the app)
        if (OperatingSystem.IsWindows()) { foreach (var h in Win32.GameWindowsOf(pid)) Win32.ShowWindow(h, show ? 4 /* SW_SHOWNOACTIVATE */ : 7 /* SW_SHOWMINNOACTIVE */); }
        else if (OperatingSystem.IsMacOS()) MacHide((int)pid, !show);
    }

    /* ---------- Windows ---------- */
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] static extern int GetMessageW(out Msg m, IntPtr h, uint min, uint max);
    [DllImport("user32")] static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; }
    static Thread? winThread; static uint winThreadId;
    static void WinApply() {
        if (!On) { if (winThreadId != 0) PostThreadMessageW(winThreadId, 0x0012 /* WM_QUIT */, 0, 0); return; }
        if (winThread is { IsAlive: true }) return;
        winThread = new Thread(() => {
            winThreadId = GetCurrentThreadId();
            const uint Ctrl = 0x2, Alt = 0x1, NoRepeat = 0x4000;
            var keys = new[] { 'H', 'M', 'X' };
            for (int i = 0; i < keys.Length; i++) RegisterHotKey(IntPtr.Zero, i + 1, Ctrl | Alt | NoRepeat, keys[i]);
            while (GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0)
                if (m.Message == 0x0312 /* WM_HOTKEY */ && (int)m.W is int id && id >= 1 && id <= keys.Length) { var k = keys[id - 1]; Task.Run(() => Do(k)); }
            for (int i = 0; i < keys.Length; i++) UnregisterHotKey(IntPtr.Zero, i + 1);
            winThreadId = 0;
        }) { IsBackground = true, Name = "hotkeys" };
        winThread.Start();
    }

    /* ---------- macOS (Carbon hotkeys, on the main thread) ---------- */
    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    [StructLayout(LayoutKind.Sequential)] struct EventTypeSpec { public uint Class, Kind; }
    [StructLayout(LayoutKind.Sequential)] struct HotKeyId { public uint Signature, Id; }
    delegate int EventHandlerProc(IntPtr next, IntPtr evt, IntPtr data);
    [DllImport(Carbon)] static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] static extern int InstallEventHandler(IntPtr target, EventHandlerProc handler, uint count, EventTypeSpec[] types, IntPtr data, out IntPtr handlerRef);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint keyCode, uint mods, HotKeyId id, IntPtr target, uint options, out IntPtr hotKey);
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(IntPtr hotKey);
    [DllImport(Carbon)] static extern int GetEventParameter(IntPtr evt, uint name, uint type, IntPtr outType, uint size, IntPtr outSize, out HotKeyId data);
    static EventHandlerProc? macHandler; static readonly List<IntPtr> macKeys = new();
    static readonly (char k, uint code)[] MacCodes = { ('H', 4), ('M', 46), ('X', 7) };
    static void MacApply() {
        foreach (var h in macKeys) UnregisterEventHotKey(h);
        macKeys.Clear();
        if (!On) return;
        if (macHandler == null) {
            macHandler = (next, evt, data) => {
                if (GetEventParameter(evt, 0x2D2D2D2D /* '----' */, 0x686B6964 /* 'hkid' */, IntPtr.Zero, (uint)Marshal.SizeOf<HotKeyId>(), IntPtr.Zero, out var id) == 0 && id.Id >= 1 && id.Id <= MacCodes.Length) {
                    var k = MacCodes[id.Id - 1].k; Task.Run(() => Do(k));
                }
                return 0;
            };
            InstallEventHandler(GetApplicationEventTarget(), macHandler, 1, new[] { new EventTypeSpec { Class = 0x6B657962 /* 'keyb' */, Kind = 5 /* hot key pressed */ } }, IntPtr.Zero, out _);
        }
        const uint ControlKey = 4096, OptionKey = 2048;
        for (int i = 0; i < MacCodes.Length; i++)
            if (RegisterEventHotKey(MacCodes[i].code, ControlKey | OptionKey, new HotKeyId { Signature = 0x52485959 /* 'RHYY' */, Id = (uint)(i + 1) }, GetApplicationEventTarget(), 0, out var hk) == 0) macKeys.Add(hk);
    }
    const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    [DllImport(AS)] static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(AS)] static extern int AXUIElementSetAttributeValue(IntPtr el, IntPtr attr, IntPtr value);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern IntPtr CFStringCreateWithCString(IntPtr a, string s, uint enc);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(IntPtr p);
    [DllImport("/usr/lib/libSystem.B.dylib")] static extern IntPtr dlopen(string path, int mode);
    [DllImport("/usr/lib/libSystem.B.dylib")] static extern IntPtr dlsym(IntPtr h, string name);
    static void MacHide(int pid, bool hide) {
        var app = AXUIElementCreateApplication(pid); if (app == IntPtr.Zero) return;
        var key = CFStringCreateWithCString(IntPtr.Zero, "AXHidden", 0x08000100);
        try {
            var cf = dlopen("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", 1);
            var b = Marshal.ReadIntPtr(dlsym(cf, hide ? "kCFBooleanTrue" : "kCFBooleanFalse"));
            AXUIElementSetAttributeValue(app, key, b);
        } finally { CFRelease(key); CFRelease(app); }
    }
}
