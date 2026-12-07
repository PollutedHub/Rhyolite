using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace Rhyolite.Core;

/// When Rhyolite itself (not the Robloxes) keeps using a lot of CPU, which of its threads are busy is written to
/// crash-logs ("cpu_….txt"), so the cause can be found. At most once every 10 minutes; Windows only.
public static class CpuWatch {
    static bool started;
    public static void Start() {
        if (started || !(OperatingSystem.IsWindows() || Program.Testing)) return;
        started = true;
        new Thread(Loop) { IsBackground = true, Name = "cpu watch", Priority = ThreadPriority.BelowNormal }.Start();
    }
    static void Loop() {
        var me = Process.GetCurrentProcess();
        TimeSpan last = me.TotalProcessorTime; long at = Environment.TickCount64; int high = 0; long wrote = -600_000;
        var start = me.TotalProcessorTime; long startAt = Environment.TickCount64; bool startup = false;
        while (true) {
            Thread.Sleep(2000);
            try {
                me.Refresh();
                var now = me.TotalProcessorTime; long t = Environment.TickCount64;
                double pct = (now - last).TotalMilliseconds / Math.Max(1, t - at) / Environment.ProcessorCount * 100;
                last = now; at = t;
                // the first 45 seconds (opening, with the Robloxes being picked up): always written down once
                if (!startup && t - startAt > 45_000) {
                    startup = true;
                    double avg = (now - start).TotalMilliseconds / Math.Max(1, t - startAt) / Environment.ProcessorCount * 100;
                    Report(me, avg, "first 45 seconds after opening"); wrote = t; high = 0; continue;
                }
                high = pct > 15 ? high + 1 : 0;
                if (high >= 3 && t - wrote > 600_000) { wrote = t; Report(me, pct, "busy for 6 seconds"); high = 0; }
            } catch { }
        }
    }
    static void Report(Process me, double pct, string why) {
        // each thread's CPU over 2 seconds
        Dictionary<int, TimeSpan> Snap() { var d = new Dictionary<int, TimeSpan>(); me.Refresh(); foreach (ProcessThread th in me.Threads) try { d[th.Id] = th.TotalProcessorTime; } catch { } return d; }
        var a = Snap(); Thread.Sleep(2000); var b = Snap();
        var rows = b.Select(kv => (id: kv.Key, ms: (kv.Value - a.GetValueOrDefault(kv.Key)).TotalMilliseconds)).OrderByDescending(x => x.ms).Take(12).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"Rhyolite {App.Version} · {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {why} · Rhyolite's own CPU {pct:0.0}% ({Environment.ProcessorCount} threads)");
        sb.AppendLine($"Up {(DateTime.Now - me.StartTime).TotalMinutes:0} min · threads {me.Threads.Count} · RAM {me.WorkingSet64 >> 20} MB");
        try { var l = Manager.Peek(); if (l != null) sb.AppendLine($"Robloxes {l.Count} · headless {l.Count(p => p.Headless)} · bridges {Hub.Instance.Devices.Count}"); } catch { }
        sb.AppendLine().AppendLine("Busiest threads over 2 seconds (ms of CPU):");
        foreach (var (id, ms) in rows) sb.AppendLine($"  {ms,7:0}  #{id}  {Name(id)}");
        sb.AppendLine().AppendLine("Each job since the last report (CPU in million cycles · ms total · times · longest ms):");
        foreach (var r in Perf.Take().Take(30)) sb.AppendLine($"  {r.MCycles,9:0}  {r.Ms,9:0}  ×{r.Count,-6}  {r.MaxMs,7:0}  {r.Name}");
        try { Directory.CreateDirectory(Errors.LogDir); File.WriteAllText(Path.Combine(Errors.LogDir, $"cpu_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt"), sb.ToString()); } catch { }
    }
    static string Name(int tid) {
        if (!OperatingSystem.IsWindows()) return "";
        var h = OpenThread(0x1000 /* THREAD_QUERY_LIMITED_INFORMATION */, false, (uint)tid);
        if (h == IntPtr.Zero) return "?";
        try { return GetThreadDescription(h, out var p) >= 0 && p != IntPtr.Zero ? Take(p) : "(no name)"; } finally { CloseHandle(h); }
        static string Take(IntPtr p) { try { var s = Marshal.PtrToStringUni(p) ?? ""; return s == "" ? "(no name)" : s; } finally { LocalFree(p); } }
    }
    [DllImport("kernel32")] static extern IntPtr OpenThread(uint access, bool inherit, uint tid);
    [DllImport("kernel32")] static extern int GetThreadDescription(IntPtr h, out IntPtr desc);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr p);
}
