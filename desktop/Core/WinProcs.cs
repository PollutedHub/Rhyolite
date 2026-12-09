using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Windows: RobloxPlayerBeta.exe processes. RAM: a hard cap on the working set. CPU:
///   smooth: only as many cores as the % allows (the last ones, so core 0 stays free for Windows)
///   strict: an exact hard cap (a job object; Windows pauses it when it goes over)
/// Only RobloxPlayerBeta.exe processes (and rhyoblox.exe, the WebClient) are ever touched.
public sealed class WinProcs : IProcs {
    const uint QueryLimited = 0x1000, SetQuota = 0x0100, SetInfo = 0x0200, Terminate = 0x0001;
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32")] static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32")] static extern bool SetProcessWorkingSetSizeEx(IntPtr h, IntPtr min, IntPtr max, uint flags);
    [DllImport("kernel32", EntryPoint = "K32EmptyWorkingSet")] static extern bool EmptyWorkingSet(IntPtr h);
    [DllImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo")] static extern bool GetProcessMemoryInfo(IntPtr h, ref MemCounters m, uint cb);
    [DllImport("kernel32")] static extern bool SetPriorityClass(IntPtr h, uint cls);
    [DllImport("kernel32")] static extern bool SetProcessAffinityMask(IntPtr h, UIntPtr mask);
    [DllImport("kernel32")] static extern bool GetProcessAffinityMask(IntPtr h, out UIntPtr proc, out UIntPtr sys);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr attr, string? name);
    [DllImport("kernel32")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref CpuRate info, uint size);
    [DllImport("kernel32")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
    [DllImport("kernel32")] static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottling state, uint size);
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref ProcessEntry e);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref ProcessEntry e);

    [StructLayout(LayoutKind.Sequential)] struct MemCounters { public uint Cb, PageFaults; public UIntPtr PeakWorkingSet, WorkingSet, a, b, c, d, Pagefile, PeakPagefile; }
    [StructLayout(LayoutKind.Sequential)] struct CpuRate { public uint Flags, Rate; }
    [StructLayout(LayoutKind.Sequential)] struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry { public uint Size, Usage, Pid; public IntPtr HeapId; public uint ModuleId, Threads, ParentPid; public int PriBase; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile; }

    readonly Dictionary<uint, IntPtr> jobs = new();
    readonly object mu = new();

    /// RobloxPlayerBeta.exe processes that are really running. A Roblox that closed can stay in
    /// Windows' list while some program still holds on to it (an executor, a crash handler): no
    /// threads, ~1 MB, 0% CPU, and closing it does nothing. Those aren't listed.
    public static uint ParentPid(uint pid) {
        var snap = CreateToolhelp32Snapshot(0x2, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return 0;
        try {
            var e = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e)) if (e.Pid == pid) return e.ParentPid;
        } finally { CloseHandle(snap); }
        return 0;
    }
    // (a snapshot of every process on the PC is heavy, and many parts of the app ask several times a second: they
    // share one for 400 ms. A Roblox that just started or closed is seen at most that much later)
    static List<(uint pid, uint threads)>? pidsCache; static long pidsAt;
    static readonly object pidsMu = new();
    static List<(uint pid, uint threads)> Pids() {
        lock (pidsMu) {
            if (pidsCache != null && Environment.TickCount64 - pidsAt < 400) return pidsCache;
            pidsCache = PidsNow(); pidsAt = Environment.TickCount64; return pidsCache;
        }
    }
    static List<(uint pid, uint threads)> PidsNow() {
        using var _perf = Perf.Of("process snapshot");
        var outp = new List<(uint, uint)>();
        var web = new HashSet<uint>();
        var snap = CreateToolhelp32Snapshot(0x2, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return outp;
        try {
            var e = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e)) {
                if (string.Equals(e.ExeFile, "RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase)) outp.Add((e.Pid, e.Threads));
                else if (string.Equals(e.ExeFile, "rhyoblox.exe", StringComparison.OrdinalIgnoreCase)) { outp.Add((e.Pid, e.Threads)); web.Add(e.Pid); }
            }
        } finally { CloseHandle(snap); }
        Procs.WebClientPids = web;
        return outp;
    }

    static RawProc? Read(uint pid, uint threads) {
        if (threads == 0) return null;
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == IntPtr.Zero) return null;
        try {
            if (GetExitCodeProcess(h, out var code) && code != 259) return null; // STILL_ACTIVE
            if (!GetProcessTimes(h, out var created, out _, out var kernel, out var user)) return null;
            var m = new MemCounters { Cb = (uint)Marshal.SizeOf<MemCounters>() };
            ulong ram = GetProcessMemoryInfo(h, ref m, m.Cb) ? (ulong)m.WorkingSet : 0;
            return new RawProc(pid, DateTimeOffset.FromFileTime(created).ToUnixTimeMilliseconds(), ram, (ulong)(kernel + user));
        } finally { CloseHandle(h); }
    }

    public List<RawProc> List() => Pids().Select(p => Read(p.pid, p.threads)).Where(r => r != null).Select(r => r!.Value).ToList();
    public RawProc? Get(uint pid) { foreach (var p in Pids()) if (p.pid == pid) return Read(pid, p.threads); return null; }
    public bool CoresSupported => true;

    static UIntPtr SystemCores(IntPtr h) {
        if (GetProcessAffinityMask(h, out _, out var sys) && sys != UIntPtr.Zero) return sys;
        int n = Environment.ProcessorCount;
        return n >= 64 ? UIntPtr.MaxValue : (UIntPtr)((1UL << n) - 1);
    }
    static List<int> CoreList(ulong mask) { var l = new List<int>(); for (int i = 0; i < 64; i++) if ((mask & (1UL << i)) != 0) l.Add(i); return l; }

    static readonly Dictionary<string, uint> PriorityClass = new() { ["idle"] = 0x40, ["below"] = 0x4000, ["normal"] = 0x20, ["above"] = 0x8000, ["high"] = 0x80 };

    bool SetJobRate(IntPtr job, int pct) {
        var info = new CpuRate();
        if (pct > 0) { info.Flags = 0x1 | 0x4; info.Rate = (uint)(pct * 100); } // enable + hard cap
        return SetInformationJobObject(job, 15, ref info, (uint)Marshal.SizeOf<CpuRate>());
    }

    public string Apply(LimitRequest req, bool coresFixed, int smoothCores) {
        var h = OpenProcess(SetQuota | SetInfo | QueryLimited, false, req.Pid);
        if (h == IntPtr.Zero) throw new Exception("Windows didn't allow changing that process");
        string note = "";
        try {
            const uint minDisable = 0x2, maxEnable = 0x4, maxDisable = 0x8;
            if (req.Ram > 0) {
                if (!SetProcessWorkingSetSizeEx(h, (IntPtr)(16 << 20), (IntPtr)((long)req.Ram << 20), minDisable | maxEnable)) throw new Exception("couldn't limit memory");
                EmptyWorkingSet(h); // down to the cap now, not gradually
            } else SetProcessWorkingSetSizeEx(h, (IntPtr)204800, (IntPtr)1413120, minDisable | maxDisable);
            // cores
            ulong all = (ulong)SystemCores(h); var cores = CoreList(all);
            ulong chosen = 0;
            foreach (var c in req.Cores) if (c >= 0 && c < 64 && (all & (1UL << c)) != 0) chosen |= 1UL << c;
            ulong mask = all;
            if (chosen != 0) mask = chosen;
            else if (req.Cpu > 0 && req.Cpu < 100 && req.Mode == "smooth" && cores.Count > 1) {
                int n = Math.Max(1, (req.Cpu * cores.Count + 99) / 100); mask = 0;
                foreach (var c in cores.Skip(cores.Count - n)) mask |= 1UL << c;
            }
            if (!SetProcessAffinityMask(h, (UIntPtr)mask)) note = "Windows didn't allow choosing its cores";
            // strict: the exact hard cap
            lock (mu) {
                if (req.Cpu > 0 && req.Cpu < 100 && req.Mode == "strict") {
                    if (!jobs.TryGetValue(req.Pid, out var job)) {
                        var j = CreateJobObjectW(IntPtr.Zero, null);
                        if (j != IntPtr.Zero) {
                            var hp = OpenProcess(SetQuota | Terminate, false, req.Pid);
                            if (hp != IntPtr.Zero && AssignProcessToJobObject(j, hp)) jobs[req.Pid] = job = j; else CloseHandle(j);
                            if (hp != IntPtr.Zero) CloseHandle(hp);
                        }
                    }
                    if (job == IntPtr.Zero || !SetJobRate(job, req.Cpu)) note = "A strict CPU cap wasn't allowed here; use Smooth";
                } else if (jobs.TryGetValue(req.Pid, out var job)) SetJobRate(job, 0);
            }
            if (PriorityClass.TryGetValue(req.Priority, out var cls)) SetPriorityClass(h, cls);
        } finally { CloseHandle(h); }
        return note;
    }

    public void SetCoreCount(uint pid, int n) {
        var h = OpenProcess(SetInfo | QueryLimited, false, pid);
        if (h == IntPtr.Zero) return;
        try {
            var cores = CoreList((ulong)SystemCores(h));
            n = Math.Clamp(n, 1, Math.Max(1, cores.Count));
            ulong mask = 0; foreach (var c in cores.Skip(cores.Count - n)) mask |= 1UL << c;
            SetProcessAffinityMask(h, (UIntPtr)mask);
        } finally { CloseHandle(h); }
    }

    static ulong RamOf(uint pid) => Get2(pid)?.Rss ?? 0;
    static RawProc? Get2(uint pid) => Read(pid, 1);

    /// Clear RAM: Windows moves the memory out of RAM; Roblox keeps running and takes back only
    /// what it uses. With a target it's capped there for a moment, then the cap goes back.
    public (ulong, ulong) Trim(uint pid, int targetMB, int ramLimitMB) {
        ulong before = RamOf(pid);
        var h = OpenProcess(SetQuota | QueryLimited, false, pid);
        if (h == IntPtr.Zero) throw new Exception("Windows didn't allow changing that process");
        try {
            if (targetMB <= 0) {
                if (!EmptyWorkingSet(h)) throw new Exception("couldn't clear RAM");
                Thread.Sleep(150);
                return (before, RamOf(pid));
            }
            if (before <= (ulong)targetMB << 20) return (before, before);
            const uint minDisable = 0x2, maxEnable = 0x4, maxDisable = 0x8;
            long target = (long)targetMB << 20, low = Math.Min(target / 2, 16 << 20);
            if (!SetProcessWorkingSetSizeEx(h, (IntPtr)low, (IntPtr)target, minDisable | maxEnable)) throw new Exception("couldn't clear RAM");
            Thread.Sleep(300);
            var after = RamOf(pid);
            if (ramLimitMB > 0) SetProcessWorkingSetSizeEx(h, (IntPtr)(16 << 20), (IntPtr)((long)ramLimitMB << 20), minDisable | maxEnable);
            else SetProcessWorkingSetSizeEx(h, (IntPtr)204800, (IntPtr)1413120, minDisable | maxDisable);
            return (before, after);
        } finally { CloseHandle(h); }
    }

    static void Power(uint pid, uint cls, bool throttle) {
        var h = OpenProcess(SetInfo | QueryLimited, false, pid);
        if (h == IntPtr.Zero) return;
        try {
            SetPriorityClass(h, cls);
            var st = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = throttle ? 1u : 0 }; // execution speed: Windows' efficiency mode
            try { SetProcessInformation(h, 4, ref st, (uint)Marshal.SizeOf<PowerThrottling>()); } catch { }
        } finally { CloseHandle(h); }
    }
    /// CPU cleaner: efficiency mode and below-normal priority
    public void SetCpuClean(uint pid, bool on) => Power(pid, on ? 0x4000u : 0x20u, on);
    /// headless: idle priority and efficiency mode
    public void SetLowPower(uint pid, bool on) => Power(pid, on ? 0x40u : 0x20u, on);

    /// headless, Windows' own power savers on top (no executor needed):
    ///  - its 1 ms timer request is ignored (Roblox asks Windows to wake it 1000 times a second; headless it doesn't need to)
    ///  - very low memory priority: its memory is the first Windows hands to other programs when RAM is short
    ///  - very low disk priority
    ///  - lowest graphics card priority: what little it still sends the GPU waits behind the game in front
    ///  - memory a bit below normal: after a clean-up, what it freed is the first thing Windows reuses
    public static void Savers(uint pid, bool on, bool lowPriority) {
        var h = OpenProcess(SetInfo | QueryLimited, false, pid);
        if (h == IntPtr.Zero) return;
        try {
            var st = new PowerThrottling { Version = 1, ControlMask = on ? 1u | 4u : 4u, StateMask = on ? 1u | 4u : 0 }; // (off: only the timer part; efficiency mode is headless's own)
            try { SetProcessInformation(h, 4, ref st, (uint)Marshal.SizeOf<PowerThrottling>()); } catch { }
            try { D3DKMTSetProcessSchedulingPriorityClass(h, on ? 0 /* IDLE */ : 2 /* NORMAL */); } catch { }
            // (the lowest memory and disk priority stay separate and off unless asked for: on a PC short of RAM they can
            // leave a lot of Robloxes reading themselves back from disk at once, which slows the whole PC right down)
            uint mem = on && lowPriority ? 2u : on ? 4u : 5u; // MEMORY_PRIORITY_LOW / BELOW_NORMAL / NORMAL
            try { SetProcessInformationU(h, 0, ref mem, 4); } catch { }
            int io = on && lowPriority ? 1 : 2;    // low / normal
            try { NtSetInformationProcess(h, 33, ref io, 4); } catch { }
        } finally { CloseHandle(h); }
    }
    [DllImport("kernel32")] static extern bool SetProcessPriorityBoost(IntPtr h, bool disable);
    [DllImport("gdi32")] static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr h, int cls);
    [StructLayout(LayoutKind.Sequential)] struct MemStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
    /// how full the PC's RAM is, 0-100 (-1: unknown)
    public static int RamLoad() { var m = new MemStatus { Length = (uint)Marshal.SizeOf<MemStatus>() }; return GlobalMemoryStatusEx(ref m) ? (int)m.Load : -1; }
    [DllImport("kernel32", EntryPoint = "SetProcessInformation")] static extern bool SetProcessInformationU(IntPtr h, int cls, ref uint value, uint size);
    [DllImport("ntdll")] static extern int NtSetInformationProcess(IntPtr h, int cls, ref int value, int size);

    public void Kill(uint pid) {
        if (Get(pid) == null) throw new Exception("that isn't a Roblox process");
        try { using var p = Process.GetProcessById((int)pid); p.Kill(true); } catch { }
        Forget(pid);
    }
    public void Forget(uint pid) { lock (mu) if (jobs.Remove(pid, out var j)) CloseHandle(j); }
    public void CloseAll() {
        foreach (var name in new[] { "RobloxPlayerBeta", "RobloxPlayer", "rhyoblox" })
            foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(true); } catch { } p.Dispose(); }
    }
}
