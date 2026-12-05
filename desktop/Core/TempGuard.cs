using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// CPU temperature protection: over the limit set in Options, every Roblox's CPU limit is lowered a step at a time
/// until the temperature comes down; once it's well under, the limits go back to how they were.
public static class TempGuard {
    public static bool On { get => Data.Options.Bool("tempGuard"); set { Data.Options["tempGuard"] = value; Data.Save(); if (!value) Release(); } }
    public static int Limit { get => (int)Data.Options.Num("tempLimit", 80); set { Data.Options["tempLimit"] = value; Data.Save(); } }
    /// the last reading (°C; NaN when this PC doesn't report one)
    public static double Now { get; private set; } = double.NaN;
    public static int Level { get; private set; } // 0 = not limiting
    static readonly int[] caps = { 0, 70, 55, 40, 30, 20 }; // the CPU % each step allows a Roblox
    static readonly Dictionary<uint, (int cpu, string mode)> before = new();
    static DateTime changed, coolSince;
    static readonly object mu = new();

    public static void Start() {
        new Thread(() => {
            while (true) {
                try { Now = Read(); if (On) Step(); } catch { }
                Thread.Sleep(4000);
            }
        }) { IsBackground = true, Name = "temp guard", Priority = ThreadPriority.BelowNormal }.Start();
    }

    static void Step() {
        if (double.IsNaN(Now)) return;
        lock (mu) {
            var since = (DateTime.UtcNow - changed).TotalSeconds;
            if (Now >= Limit) {
                coolSince = default;
                if (Level < caps.Length - 1 && (Level == 0 || since > 10)) { Level++; changed = DateTime.UtcNow; Apply(); if (Level == 1) Tell($"CPU at {Now:0}°C", $"Over {Limit}°C: Robloxes are limited until it cools down"); }
                else if (since > 5) Apply(); // (new Robloxes get it too)
            } else if (Level > 0 && Now <= Limit - 5) {
                if (coolSince == default) coolSince = DateTime.UtcNow;
                if ((DateTime.UtcNow - coolSince).TotalSeconds > 30 && since > 15) {
                    Level--; changed = DateTime.UtcNow;
                    if (Level == 0) { Release(); Tell($"CPU back to {Now:0}°C", "Roblox limits are back to normal"); } else Apply();
                }
            } else coolSince = default;
        }
    }
    static void Apply() {
        int cap = caps[Level];
        foreach (var p in Manager.List().Where(p => p.HasWindow || p.Headless)) {
            if (!before.ContainsKey(p.Pid)) before[p.Pid] = (p.CpuLimit, p.CpuMode);
            var (orig, _) = before[p.Pid];
            int want = orig > 0 ? Math.Min(orig, cap) : cap; // never looser than a limit you set
            if (p.CpuLimit == want) continue;
            try { Manager.Limit(new LimitRequest { Pid = p.Pid, Ram = p.RamLimit, Cpu = want, Mode = "auto", Cores = p.Cores, Priority = p.Priority }, remember: false); } catch { }
        }
    }
    static void Release() {
        lock (mu) {
            Level = 0;
            var list = Manager.List();
            foreach (var (pid, (cpu, mode)) in before) {
                var p = list.FirstOrDefault(x => x.Pid == pid); if (p == null) continue;
                try { Manager.Limit(new LimitRequest { Pid = pid, Ram = p.RamLimit, Cpu = cpu, Mode = mode == "" ? "auto" : mode, Cores = p.Cores, Priority = p.Priority }, remember: false); } catch { }
            }
            before.Clear();
        }
    }
    static void Tell(string t, string x) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Rhyolite.UI.Notifications.Notify(t, x));

    /* ---------- reading the temperature ---------- */
    static double Read() {
        if (OperatingSystem.IsWindows()) return WinRead();
        if (OperatingSystem.IsLinux()) return LinuxRead();
        return double.NaN; // macOS doesn't tell apps without extra tools
    }
    static double LinuxRead() {
        double best = double.NaN;
        try {
            foreach (var d in Directory.GetDirectories("/sys/class/hwmon")) {
                var name = File.Exists(d + "/name") ? File.ReadAllText(d + "/name").Trim() : "";
                if (name is not ("k10temp" or "coretemp" or "zenpower" or "cpu_thermal" or "acpitz")) continue;
                foreach (var f in Directory.GetFiles(d, "temp*_input")) if (double.TryParse(File.ReadAllText(f).Trim(), out var v)) best = double.IsNaN(best) ? v / 1000 : Math.Max(best, v / 1000);
            }
        } catch { }
        return best;
    }

    // Windows: the "Thermal Zone Information" performance counters (no admin needed)
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
    static IntPtr query, counter; static bool tenths, failed;
    static double WinRead() {
        if (failed) return double.NaN;
        if (query == IntPtr.Zero) {
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { failed = true; return double.NaN; }
            if (PdhAddEnglishCounterW(query, @"\Thermal Zone Information(*)\High Precision Temperature", IntPtr.Zero, out counter) == 0) tenths = true;
            else if (PdhAddEnglishCounterW(query, @"\Thermal Zone Information(*)\Temperature", IntPtr.Zero, out counter) != 0) { failed = true; return double.NaN; }
        }
        if (PdhCollectQueryData(query) != 0) return double.NaN;
        uint size = 0;
        PdhGetFormattedCounterArrayW(counter, 0x200 /* double */, ref size, out var n, IntPtr.Zero);
        if (size == 0) return double.NaN;
        var buf = Marshal.AllocHGlobal((int)size);
        try {
            if (PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out n, buf) != 0) return double.NaN;
            double best = double.NaN;
            int item = IntPtr.Size == 8 ? 24 : 16;
            for (int i = 0; i < n; i++) {
                double k = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(buf, i * item + item - 8));
                double c = (tenths ? k / 10 : k) - 273.15;
                if (c > 5 && c < 125) best = double.IsNaN(best) ? c : Math.Max(best, c);
            }
            return best;
        } finally { Marshal.FreeHGlobal(buf); }
    }
}
