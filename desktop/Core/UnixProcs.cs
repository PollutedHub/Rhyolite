using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// macOS and Linux. Linux: Sober (its main process is "sober") or Roblox's Windows player under
/// Wine, read from /proc. macOS: the Roblox app's player, read with ps.
///   strict: an exact cap by pausing / resuming Roblox for part of every 50 ms (always resumed)
///   smooth: Linux: fewer cores; macOS: the efficiency cores (it doesn't let apps pin cores)
public sealed class UnixProcs : IProcs {
    [DllImport("libc", SetLastError = true)] static extern int kill(int pid, int sig);
    [DllImport("libc", SetLastError = true)] static extern int setpriority(int which, int who, int prio);
    [DllImport("libc", SetLastError = true)] static extern int sched_setaffinity(int pid, IntPtr size, ulong[] mask);

    static readonly bool Mac = OperatingSystem.IsMacOS();
    static int SIGSTOP => Mac ? 17 : 19;
    static int SIGCONT => Mac ? 19 : 18;
    const int SIGTERM = 15, SIGKILL = 9;

    readonly Dictionary<uint, CancellationTokenSource> throttles = new();
    readonly object mu = new();

    public UnixProcs() {
        // a Roblox left paused by a cap (the app was killed mid-pause) runs again
        Task.Run(() => { foreach (var r in List()) kill((int)r.Pid, SIGCONT); });
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ReleaseAll();
        foreach (var sig in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP })
            PosixSignalRegistration.Create(sig, _ => { ReleaseAll(); Environment.Exit(0); }); // Roblox runs again, then the app quits
    }

    /* ---------- listing ---------- */
    static readonly long BootTime = ReadBoot();
    static long ReadBoot() {
        try { foreach (var l in File.ReadAllLines("/proc/stat")) if (l.StartsWith("btime ")) return long.Parse(l[6..].Trim()); } catch { }
        return 0;
    }
    static bool IsLinuxRoblox(string pid) {
        try {
            var name = File.ReadAllText($"/proc/{pid}/comm").Trim();
            if (name == "sober" || name.StartsWith("RobloxPlayerBet")) return true;
            var first = File.ReadAllText($"/proc/{pid}/cmdline").Split('\0')[0].Replace('\\', '/');
            return Path.GetFileName(first).EndsWith("robloxplayerbeta.exe", StringComparison.OrdinalIgnoreCase);
        } catch { return false; }
    }
    static RawProc? ReadLinux(string name) {
        try {
            var s = File.ReadAllText($"/proc/{name}/stat");
            int i = s.LastIndexOf(')'); if (i < 0) return null;
            var f = s[(i + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 20) return null;
            ulong utime = ulong.Parse(f[11]), stime = ulong.Parse(f[12]); long start = long.Parse(f[19]);
            ulong rss = 0;
            try { var p = File.ReadAllText($"/proc/{name}/statm").Split(' '); rss = ulong.Parse(p[1]) * (ulong)Environment.SystemPageSize; } catch { }
            return new RawProc(uint.Parse(name), BootTime * 1000 + start * 1000 / 100, rss, (utime + stime) * (10_000_000 / 100));
        } catch { return null; }
    }

    /// a Mac Roblox player (not the installer, crash handler, Studio or updater).
    /// Only "RobloxPlayer" is a game: "Roblox" is Roblox's own app (sign-in / home screen, and the menu
    /// bar helper keeps reopening it), which was showing up as an instance that never went away.
    public static bool IsMacRoblox(string path) {
        var b = Path.GetFileName(path);
        if (b != "RobloxPlayer") return false;
        var lower = path.ToLowerInvariant();
        foreach (var skip in new[] { "menubar", "installer", "crash", "studio", "updater" })
            if (b.ToLowerInvariant().Contains(skip) || lower.Contains(skip + ".app")) return false;
        return true;
    }
    static double PsDuration(string s) {
        double days = 0; int i = s.IndexOf('-');
        if (i >= 0) { days = double.Parse(s[..i]); s = s[(i + 1)..]; }
        double total = 0; foreach (var p in s.Split(':')) total = total * 60 + double.Parse(p, System.Globalization.CultureInfo.InvariantCulture);
        return days * 86400 + total;
    }
    // a real running game session, not Roblox's own tiny launcher/bootstrapper stub (it's also just
    // called "Roblox", sits around to relaunch fast, and on some versions respawns itself if killed
    // — exactly like Windows' own "closed but still held onto" zombie, so it gets the same treatment:
    // not listed at all. An actual client, even idle at the home screen, uses well over this much RAM.
    const ulong MinRealRss = 25UL << 20;
    static List<RawProc> MacList() {
        var list = new List<RawProc>();
        // straight from the system (no `ps` started every second); `ps` only if that's not available
        if (MacProc.Works) {
            try {
                foreach (var pid in MacProc.Pids()) {
                    var path = MacProc.Path(pid);
                    if (path == "" || !IsMacRoblox(path)) continue;
                    if (MacProc.Info(pid) is not { } i || i.rss < MinRealRss) continue;
                    list.Add(new RawProc((uint)pid, i.started, i.rss, i.cpu));
                }
                return list;
            } catch { list.Clear(); }
        }
        try {
            var psi = new ProcessStartInfo("ps", "-axo pid=,etime=,rss=,time=,comm=") { RedirectStandardOutput = true, UseShellExecute = false };
            using var p = Process.Start(psi)!; var output = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var line in output.Split('\n')) {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 5) continue;
                var comm = string.Join(' ', f.Skip(4));
                if (!IsMacRoblox(comm)) continue;
                var rss = ulong.Parse(f[2]) * 1024;
                if (rss < MinRealRss) continue;
                list.Add(new RawProc(uint.Parse(f[0]), now - (long)(PsDuration(f[1]) * 1000), rss, (ulong)(PsDuration(f[3]) * 10_000_000)));
            }
        } catch { }
        return list;
    }

    public List<RawProc> List() {
        if (Mac) return MacList();
        var outp = new List<RawProc>(); var self = Environment.ProcessId.ToString();
        string[] dirs; try { dirs = Directory.GetDirectories("/proc"); } catch { return outp; }
        foreach (var d in dirs) {
            var name = Path.GetFileName(d);
            if (name.Length == 0 || !char.IsDigit(name[0]) || name == self || !IsLinuxRoblox(name)) continue;
            if (ReadLinux(name) is { } r) outp.Add(r);
        }
        return outp;
    }
    public RawProc? Get(uint pid) {
        if (Mac) { foreach (var r in MacList()) if (r.Pid == pid) return r; return null; }
        var n = pid.ToString(); return IsLinuxRoblox(n) ? ReadLinux(n) : null;
    }
    public bool CoresSupported => !Mac;

    /* ---------- limits ---------- */
    static readonly Dictionary<string, int> Nice = new() { ["idle"] = 19, ["below"] = 10, ["normal"] = 0, ["above"] = -5, ["high"] = -10 };

    static void SetCores(uint pid, IEnumerable<int> cores) {
        if (Mac) return;
        var mask = new ulong[16]; bool any = false;
        foreach (var c in cores) if (c >= 0 && c < 1024) { mask[c / 64] |= 1UL << (c % 64); any = true; }
        if (any) sched_setaffinity((int)pid, (IntPtr)(mask.Length * 8), mask);
    }
    public void SetCoreCount(uint pid, int n) {
        int total = Environment.ProcessorCount; n = Math.Clamp(n, 1, total);
        SetCores(pid, Enumerable.Range(total - n, n));
    }
    /// macOS: the efficiency cores (PRIO_DARWIN_PROCESS, PRIO_DARWIN_BG)
    static void SetBackground(uint pid, bool on) { if (Mac) setpriority(4, (int)pid, on ? 0x1000 : 0); }

    public string Apply(LimitRequest req, bool coresFixed, int smoothCores) {
        string note = req.Ram > 0 ? "RAM limits are Windows-only" : "";
        int cores = Environment.ProcessorCount;
        bool fixedCores = req.Cores.Length > 0 && CoresSupported;
        if (fixedCores) SetCores(req.Pid, req.Cores);
        bool limited = req.Cpu > 0 && req.Cpu < 100;
        SetStrict(req.Pid, limited && req.Mode == "strict" ? req.Cpu : 0);
        SetBackground(req.Pid, limited && req.Mode == "smooth" && !CoresSupported);
        if (!(limited && req.Mode == "auto") && !fixedCores && CoresSupported)
            SetCoreCount(req.Pid, limited && req.Mode == "smooth" ? (req.Cpu * cores + 99) / 100 : cores);
        if (Nice.TryGetValue(req.Priority, out var nice) && setpriority(0, (int)req.Pid, nice) != 0 && nice < 0) note = "Higher priority needs admin rights";
        return note;
    }

    public (ulong, ulong) Trim(uint pid, int targetMB, int ramLimitMB) => throw new Exception(OperatingSystem.IsMacOS() ? "Clearing RAM only works on Windows: macOS doesn't let apps free another app's memory" : "Clearing RAM only works on Windows");
    public void SetCpuClean(uint pid, bool on) { setpriority(0, (int)pid, on ? 10 : 0); if (!CoresSupported) SetBackground(pid, on); }
    public void SetLowPower(uint pid, bool on) { setpriority(0, (int)pid, on ? 19 : 0); SetBackground(pid, on); }

    public void Kill(uint pid) {
        if (Get(pid) == null) throw new Exception("that isn't a Roblox process");
        SetStrict(pid, 0);
        if (kill((int)pid, SIGTERM) != 0) throw new Exception("couldn't end it");
        Task.Run(async () => { await Task.Delay(3000); if (Get(pid) != null) kill((int)pid, SIGKILL); });
    }
    public void CloseAll() { foreach (var r in List()) try { Kill(r.Pid); } catch { } }

    /* ---------- strict: pause / resume ---------- */
    public void SetStrict(uint pid, int pct) {
        lock (mu) {
            if (throttles.Remove(pid, out var old)) old.Cancel();
            if (pct <= 0 || pct >= 100) { kill((int)pid, SIGCONT); return; }
            var cts = new CancellationTokenSource(); throttles[pid] = cts;
            var t = new Thread(() => Throttle(pid, pct / 100.0, cts.Token)) { IsBackground = true, Name = "strict " + pid, Priority = ThreadPriority.AboveNormal };
            t.Start();
        }
    }
    public void ReleaseAll() {
        lock (mu) { foreach (var (pid, c) in throttles) { c.Cancel(); kill((int)pid, SIGCONT); } throttles.Clear(); }
    }

    /// Runs Roblox for `share` of every 50 ms and pauses it for the rest; every half second the share
    /// is steered by how much CPU it really used, so it lands on the target.
    void Throttle(uint pid, double target, CancellationToken stop) {
        const int period = 50;
        double cpus = Environment.ProcessorCount, share = 1, running = 0;
        try {
            if (Get(pid) is not { } first) return;
            ulong lastCpu = first.CpuTime; var lastCheck = Stopwatch.StartNew();
            while (!stop.IsCancellationRequested) {
                int run = (int)Math.Round(period * share);
                kill((int)pid, SIGCONT);
                if (stop.WaitHandle.WaitOne(run)) return;
                if (share < 1) {
                    if (kill((int)pid, SIGSTOP) != 0) return; // it closed
                    if (stop.WaitHandle.WaitOne(period - run)) return;
                }
                if (lastCheck.ElapsedMilliseconds >= 500) {
                    if (Get(pid) is not { } now) return;
                    double since = lastCheck.Elapsed.TotalSeconds;
                    if (now.CpuTime >= lastCpu) {
                        double used = (now.CpuTime - lastCpu) / 1e7 / since / cpus;
                        running = running == 0 ? used : running * .5 + used * .5;
                        if (running > .001) share *= Math.Pow(target / running, .7); else if (share < 1) share *= 1.2;
                        share = Math.Clamp(share, .04, 1); // always a little time to run (network, sound)
                    }
                    lastCpu = now.CpuTime; lastCheck.Restart();
                }
            }
        } finally { kill((int)pid, SIGCONT); }
    }
}
