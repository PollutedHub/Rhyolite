using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// "Keep desktop awake" (App settings): while it's on, the computer doesn't go to sleep by itself (the screen
/// can still turn off). Windows: SetThreadExecutionState from a thread of its own. macOS: caffeinate.
public static class KeepAwake {
    public static bool On { get => Data.Options["keepAwake"]?.GetValue<bool>() ?? false; set { Data.Options["keepAwake"] = value; Data.Save(); Apply(); } }
    /// the screen stays on too (with Keep desktop awake on)
    public static bool Screen { get => Data.Options["keepScreen"]?.GetValue<bool>() ?? true; set { Data.Options["keepScreen"] = value; Data.Save(); Restart(); Apply(); } }
    /// "Keep awake while farming": only while a Roblox is running (Farm tells it every half minute)
    public static bool WhileRoblox { get => Data.Options["keepAwakeRoblox"]?.GetValue<bool>() ?? false; set { Data.Options["keepAwakeRoblox"] = value; Data.Save(); Apply(); } }
    static bool robloxRunning;
    public static void RobloxRunning(bool yes) { if (yes == robloxRunning) return; robloxRunning = yes; Apply(); }
    static bool Want => On || (WhileRoblox && robloxRunning);
    static void Restart() { if (caffeinate is { HasExited: false }) try { caffeinate.Kill(); } catch { } caffeinate = null; }

    [DllImport("kernel32")] static extern uint SetThreadExecutionState(uint flags);
    const uint Continuous = 0x80000000, SystemRequired = 0x1, DisplayRequired = 0x2;
    static Thread? thread; static readonly AutoResetEvent changed = new(false);
    static Process? caffeinate;

    public static void Start() => Apply();

    static void Apply() {
        if (OperatingSystem.IsWindows()) {
            // the request belongs to the thread that made it, so one thread keeps it for as long as the app runs
            if (thread == null) { thread = new Thread(Loop) { IsBackground = true, Name = "keep awake" }; thread.Start(); }
            changed.Set();
        } else if (OperatingSystem.IsMacOS()) {
            try {
                if (Want && (caffeinate == null || caffeinate.HasExited))
                    caffeinate = Process.Start(new ProcessStartInfo("/usr/bin/caffeinate", (Screen ? "-d " : "") + $"-i -w {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true });
                else if (!Want && caffeinate is { HasExited: false }) { caffeinate.Kill(); caffeinate = null; }
            } catch { }
        }
    }
    static void Loop() {
        while (true) {
            try { SetThreadExecutionState(Want ? Continuous | SystemRequired | (Screen ? DisplayRequired : 0) : Continuous); } catch { }
            changed.WaitOne(TimeSpan.FromMinutes(1));
        }
    }
}
