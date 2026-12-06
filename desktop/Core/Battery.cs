using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Battery mode (App settings): on a laptop running on battery, Roblox gets a lower FPS cap and graphics, and the
/// usual settings come back once it's plugged in. New Robloxes start that way; ones running with the bridge get
/// the FPS cap straight away (setfpscap).
public static class Battery {
    public static bool On { get => Data.Options.Bool("batteryMode"); set { Data.Options["batteryMode"] = value; Data.Save(); if (!value) Restore(); } }
    public static int Fps { get => (int)Data.Options.Num("batteryFps", 30); set { Data.Options["batteryFps"] = value; Data.Save(); } }
    public static int Quality { get => (int)Data.Options.Num("batteryQuality", 1); set { Data.Options["batteryQuality"] = value; Data.Save(); } }
    public static bool Active => Data.Options.Bool("batteryActive");
    /// null: no battery (a desktop), or it can't be told
    public static bool? OnBattery() {
        try {
            if (OperatingSystem.IsWindows()) { if (!GetSystemPowerStatus(out var s) || s.BatteryFlag == 128 || s.BatteryFlag == 255) return null; return s.ACLineStatus == 0; }
            if (OperatingSystem.IsMacOS()) {
                var info = IOPSCopyPowerSourcesInfo(); if (info == IntPtr.Zero) return null;
                try { var type = IOPSGetProvidingPowerSourceType(info); return type == IntPtr.Zero ? null : CfString(type) == "Battery Power"; } finally { CFRelease(info); }
            }
        } catch { }
        return null;
    }
    public static bool HasBattery => OnBattery() != null;

    static bool started;
    public static void Start() {
        if (started) return; started = true;
        _ = Task.Run(async () => { while (true) { try { await Tick(); } catch { } await Task.Delay(30_000); } });
    }
    static async Task Tick() {
        if (!On) return;
        var bat = OnBattery();
        if (bat == true && !Active) {
            var q = Launch.Load();
            Data.Options["batteryWas"] = new System.Text.Json.Nodes.JsonObject { ["fps"] = q.Fps, ["quality"] = q.Quality };
            Data.Options["batteryActive"] = true; Data.Save();
            q.Fps = Fps; q.Quality = Quality; Launch.Save(q);
            await Live(Fps);
            AccountServices.Notify("Battery mode on", $"Unplugged: Roblox capped at {Fps} FPS with lower graphics until it's plugged in again.");
        } else if (bat == false && Active) { Restore(); await Live(Data.Options["batteryWas"]?["fps"]?.GetValue<int>() ?? 0); AccountServices.Notify("Battery mode off", "Plugged in: Roblox's usual FPS and graphics are back."); }
    }
    static void Restore() {
        if (!Active) return;
        var q = Launch.Load();
        if (Data.Options["batteryWas"] is System.Text.Json.Nodes.JsonObject w) { q.Fps = w["fps"]?.GetValue<int>() ?? q.Fps; q.Quality = w["quality"]?.GetValue<int>() ?? q.Quality; Launch.Save(q); }
        Data.Options["batteryActive"] = false; Data.Save();
    }
    /// Robloxes with the bridge: the cap now (0 = Roblox's own)
    static async Task Live(int fps) {
        if (Hub.Instance.Devices.Count == 0) return;
        try { await Mcp.Call("execute_script", new System.Text.Json.Nodes.JsonObject { ["source"] = $"if setfpscap then setfpscap({(fps <= 0 ? 0 : fps)}) end", ["account"] = "all", ["wait_seconds"] = 0 }); } catch { }
    }

    [StructLayout(LayoutKind.Sequential)] struct PowerStatus { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out PowerStatus s);
    const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(IOKit)] static extern IntPtr IOPSCopyPowerSourcesInfo();
    [DllImport(IOKit)] static extern IntPtr IOPSGetProvidingPowerSourceType(IntPtr info);
    [DllImport(CF)] static extern void CFRelease(IntPtr p);
    [DllImport(CF)] static extern bool CFStringGetCString(IntPtr s, byte[] buf, int size, uint enc);
    static string CfString(IntPtr s) { var b = new byte[128]; return CFStringGetCString(s, b, b.Length, 0x08000100) ? System.Text.Encoding.UTF8.GetString(b).TrimEnd('\0') : ""; }
}
