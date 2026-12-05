using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Optimisation: what this PC has (memory, CPU, graphics), "Choose best settings for PC", and Auto Limit, which
/// shares the RAM between running Robloxes and, when another one is starting and memory is short, limits the
/// ones already running so the new one has room. Robloxes with a limit someone set themselves are left alone.
public static class Optimise {
    public sealed record PcSpecs(long TotalMB, long FreeMB, int Cores, string Cpu, string Gpu);

    public static bool AutoLimit {
        get => Data.Options.Bool("autoLimit");
        set { Data.Options["autoLimit"] = value; Data.Save(); if (!value) Release(); }
    }
    static readonly object mu = new();
    static readonly Dictionary<uint, int> managed = new(); // pid -> the limit Auto Limit gave it (MB)
    static DateTime lastBalance;

    public static void Start() {
        new Thread(() => {
            while (true) {
                Thread.Sleep(6000);
                try { if (AutoLimit) Balance(0); } catch { }
            }
        }) { IsBackground = true, Name = "auto limit", Priority = ThreadPriority.BelowNormal }.Start();
    }

    /* ---------- what this PC has ---------- */
    public static long TotalMB() {
        if (OperatingSystem.IsWindows() && Mem(out var ms)) return (long)(ms.ullTotalPhys >> 20);
        try { return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20; } catch { return 8192; }
    }
    public static long FreeMB() {
        try {
            if (OperatingSystem.IsWindows() && Mem(out var ms)) return (long)(ms.ullAvailPhys >> 20);
            if (OperatingSystem.IsLinux()) {
                foreach (var l in File.ReadLines("/proc/meminfo"))
                    if (l.StartsWith("MemAvailable:")) return long.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) / 1024;
            }
            if (OperatingSystem.IsMacOS()) {
                var psi = new ProcessStartInfo("vm_stat") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(psi)!;
                var text = p.StandardOutput.ReadToEnd(); p.WaitForExit(2000);
                long page = 4096; long pages = 0;
                var m = System.Text.RegularExpressions.Regex.Match(text, @"page size of (\d+)"); if (m.Success) page = long.Parse(m.Groups[1].Value);
                foreach (var key in new[] { "Pages free", "Pages inactive", "Pages speculative", "Pages purgeable" }) {
                    var km = System.Text.RegularExpressions.Regex.Match(text, key + @":\s+(\d+)");
                    if (km.Success) pages += long.Parse(km.Groups[1].Value);
                }
                return pages * page >> 20;
            }
        } catch { }
        return Math.Max(0, TotalMB() - (GC.GetTotalMemory(false) >> 20) - 4096);
    }

    public static PcSpecs Specs() {
        string cpu = "", gpu = "";
        try {
            if (OperatingSystem.IsWindows()) {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                cpu = (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
                using var g = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000");
                gpu = (g?.GetValue("DriverDesc") as string ?? "").Trim();
            } else if (OperatingSystem.IsLinux()) {
                cpu = File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name"))?.Split(':', 2)[1].Trim() ?? "";
            } else if (OperatingSystem.IsMacOS()) {
                var psi = new ProcessStartInfo("sysctl", "-n machdep.cpu.brand_string") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(psi)!; cpu = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(2000);
                gpu = cpu.Contains("Apple") ? "Apple GPU" : "";
            }
        } catch { }
        return new PcSpecs(TotalMB(), FreeMB(), Environment.ProcessorCount, cpu, gpu);
    }

    /* ---------- Choose best settings for PC ---------- */
    /// sets Roblox's launch graphics and FPS for this PC, turns Auto Limit on, and says what it did
    public static string ChooseBest() {
        var s = Specs();
        var st = Launch.Load();
        double gb = s.TotalMB / 1024.0;
        bool weakGpu = s.Gpu.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !s.Gpu.Contains("Arc", StringComparison.OrdinalIgnoreCase);
        string tier;
        if (gb <= 8.5 || s.Cores <= 4) {
            tier = "light"; st.Fps = 30; st.Quality = 1; st.Textures = 1; st.Msaa = 1; st.NoGrass = true; st.LowMesh = true; st.GraySky = true; st.StillGrass = true; st.PauseVoxels = true;
        } else if (gb <= 16.5 || s.Cores <= 8 || weakGpu) {
            tier = "balanced"; st.Fps = 60; st.Quality = weakGpu ? 1 : 5; st.Textures = 2; st.Msaa = 1; st.NoGrass = true; st.LowMesh = true; st.GraySky = false; st.StillGrass = true; st.PauseVoxels = false;
        } else {
            tier = "strong"; st.Fps = 60; st.Quality = 10; st.Textures = 3; st.Msaa = 0; st.NoGrass = false; st.LowMesh = false; st.GraySky = false; st.StillGrass = false; st.PauseVoxels = false;
        }
        Launch.Save(st);
        AutoLimit = true;
        long reserve = Reserve(s.TotalMB);
        int per = 1400;
        long comfy = Math.Max(1, (s.TotalMB - reserve) / per);
        return $"{gb:0} GB RAM, {s.Cores} CPU threads{(s.Gpu != "" ? ", " + s.Gpu : "")}. Set {st.Fps} FPS and {(st.Quality == 1 ? "lowest" : st.Quality == 5 ? "low" : "medium")} graphics ({tier}), and Auto Limit is on: about {comfy} Robloxes fit comfortably.";
    }

    /* ---------- Auto Limit ---------- */
    static long Reserve(long total) => Math.Max(2048, (long)(total * 0.22)); // Windows, the app and everything else

    /// before a launch: make room for one more Roblox if memory is short
    public static void MakeRoom() {
        if (!AutoLimit) return;
        try { Balance(1); } catch { }
    }

    static void Balance(int starting) {
        lock (mu) {
            if (starting == 0 && (DateTime.UtcNow - lastBalance).TotalSeconds < 5) return;
            lastBalance = DateTime.UtcNow;
            var running = Manager.List().Where(p => p.HasWindow || p.Headless).ToList();
            foreach (var pid in managed.Keys.Where(k => running.All(p => p.Pid != k)).ToList()) managed.Remove(pid);
            // limits someone set themselves (not ours) stay as they are
            var mine = running.Where(p => p.RamLimit == 0 || (managed.TryGetValue(p.Pid, out var ml) && ml == p.RamLimit)).ToList();
            var theirs = running.Except(mine).ToList();
            long total = TotalMB(), free = FreeMB(), reserve = Reserve(total);
            long theirsUse = theirs.Sum(p => (long)Math.Max(p.RamLimit, (int)(p.Ram >> 20)));
            int n = mine.Count + starting;
            if (n == 0) return;
            long budget = total - reserve - theirsUse;
            int per = (int)Math.Clamp(budget / n, 600, 4096);
            long used = mine.Sum(p => (long)(p.Ram >> 20));
            long need = starting * Math.Min(per, 1200L) + 400;
            bool tight = free < need || used > budget || free < total * 0.10;
            bool roomy = free > total * 0.35 && starting == 0;
            foreach (var p in mine) {
                bool ours = managed.ContainsKey(p.Pid);
                if (tight) {
                    // only lower it when it's really over (or set it the first time)
                    if (!ours || Math.Abs(managed[p.Pid] - per) > 150) Apply(p, per);
                } else if (roomy && ours) {
                    // plenty free again: our limits come off
                    Apply(p, 0);
                }
            }
        }
    }
    static void Apply(Proc p, int ram) {
        try {
            Manager.Limit(new LimitRequest { Pid = p.Pid, Ram = ram, Cpu = p.CpuLimit, Mode = p.CpuMode == "" ? "auto" : p.CpuMode, Cores = p.Cores, Priority = p.Priority }, remember: false);
            if (ram > 0) { managed[p.Pid] = ram; if ((p.Ram >> 20) > (ulong)ram) Manager.Trim(p.Pid, ram); }
            else managed.Remove(p.Pid);
        } catch { }
    }
    /// Auto Limit turned off: the limits it gave are taken off
    static void Release() {
        Task.Run(() => {
            lock (mu) {
                try {
                    var running = Manager.List();
                    foreach (var p in running) if (managed.TryGetValue(p.Pid, out var ml) && p.RamLimit == ml) Apply(p, 0);
                } catch { }
                managed.Clear();
            }
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    static bool Mem(out MEMORYSTATUSEX m) { m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() }; try { return GlobalMemoryStatusEx(ref m); } catch { return false; } }
}
