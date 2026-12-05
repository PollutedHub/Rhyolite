using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// CPU temperature protection: over the limit set in Options, every Roblox's CPU limit is lowered a step at a time
/// until the temperature comes down; once it's well under, the limits go back to how they were.
public static class TempGuard {
    public static bool On { get => Data.Options.Bool("tempGuard"); set { Data.Options["tempGuard"] = value; Data.Save(); if (!value) Release(); } }
    public static int Limit { get => (int)Data.Options.Num("tempLimit", 80); set { Data.Options["tempLimit"] = value; Data.Save(); } }
    /// the last reading (°C; NaN when this PC doesn't report one)
    public static double Now { get; private set; } = double.NaN;
    /// where the reading came from ("Core Temp", "HWiNFO", "Windows' thermal sensors", "")
    public static string Source { get; private set; } = "";
    public static int Level { get; private set; } // 0 = not limiting
    static readonly int[] caps = { 0, 70, 55, 40, 30, 20 }; // the CPU % each step allows a Roblox
    static readonly Dictionary<uint, (int cpu, string mode)> before = new();
    static DateTime changed, coolSince;
    static readonly object mu = new();

    public static void Start() {
        new Thread(() => {
            while (true) {
                try { (Now, Source) = ReadAny(); if (On) Step(); } catch { }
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
    /// Core Temp and HWiNFO read the CPU's own sensors with a driver of their own and share the numbers with other
    /// apps; Rhyolite reads them from there while they're open (it doesn't install a driver itself). Windows' own
    /// thermal sensors are the fallback.
    static (double, string) ReadAny() {
        if (OperatingSystem.IsWindows()) {
            var ct = CoreTemp(); if (!double.IsNaN(ct)) return (ct, "Core Temp");
            var hw = HwInfo(); if (!double.IsNaN(hw)) return (hw, "HWiNFO");
        }
        var r = Read();
        return (r, double.IsNaN(r) ? "" : OperatingSystem.IsWindows() ? "Windows' thermal sensors" : "the system's sensors");
    }

    // Core Temp's shared memory (documented by Core Temp; there while Core Temp is running)
    static double CoreTemp() {
        try {
            using var mm = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting("CoreTempMappingObject", System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
            using var v = mm.CreateViewAccessor(0, 2686, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
            uint cores = v.ReadUInt32(1536), cpus = Math.Max(1, v.ReadUInt32(1540));
            bool fahrenheit = v.ReadByte(2684) != 0, delta = v.ReadByte(2685) != 0;
            int n = (int)Math.Min(256, cores * cpus);
            double best = double.NaN;
            for (int i = 0; i < n; i++) {
                double t = v.ReadSingle(1544 + i * 4);
                if (delta) t = v.ReadUInt32(1024 + (int)(i / Math.Max(1, cores)) * 4) - t; // (shown as distance from the maximum)
                if (fahrenheit) t = (t - 32) * 5 / 9;
                if (t > 5 && t < 125) best = double.IsNaN(best) ? t : Math.Max(best, t);
            }
            return best;
        } catch { return double.NaN; }
    }

    // HWiNFO's shared memory (Settings > "Shared Memory Support" in HWiNFO)
    static double HwInfo() {
        try {
            using var mm = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting("Global\\HWiNFO_SENS_SM2", System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
            using var v = mm.CreateViewAccessor(0, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
            uint off = v.ReadUInt32(32), size = v.ReadUInt32(36), count = v.ReadUInt32(40);
            if (size < 292 || count == 0 || count > 20000) return double.NaN;
            string Text(long at, int len) { var b = new byte[len]; v.ReadArray(at, b, 0, len); int z = Array.IndexOf(b, (byte)0); return System.Text.Encoding.UTF8.GetString(b, 0, z < 0 ? len : z); }
            // the best CPU reading there is, in this order
            string[] prefer = { "CPU Package", "CPU (Tctl/Tdie)", "CPU Die (average)", "Core Max", "CPU (Tctl)", "CPU" };
            double best = double.NaN; int rank = int.MaxValue;
            for (uint i = 0; i < count; i++) {
                long at = off + (long)i * size;
                if (v.ReadUInt32(at) != 1) continue; // temperatures only
                var label = Text(at + 12, 128);
                int r = Array.FindIndex(prefer, p => label.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                if (r < 0 || r > rank) continue;
                double t = v.ReadDouble(at + 284);
                if (Text(at + 268, 16).Contains('F')) t = (t - 32) * 5 / 9;
                if (t > 5 && t < 125 && (r < rank || t > best)) { best = t; rank = r; }
            }
            return best;
        } catch { return double.NaN; }
    }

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
