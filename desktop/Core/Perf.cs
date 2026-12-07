using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// How long Rhyolite's main jobs take (wall time, and on Windows the CPU they really used), for the CPU and app FPS
/// reports (CpuWatch, AppFps). Cheap: a clock read each.
public static class Perf {
    static readonly ConcurrentDictionary<string, long[]> totals = new(); // [ticks, count, max ticks, cpu cycles]
    /// the window's job running right now (for the app FPS report: what the window was busy with when it stalled)
    public static volatile string CurrentUi = "";
    public readonly struct Scope : IDisposable {
        readonly string name; readonly long start; readonly ulong cyc; readonly string? prevUi;
        public Scope(string n) {
            name = n; start = Stopwatch.GetTimestamp(); cyc = Cycles();
            prevUi = n.StartsWith("ui: ") ? CurrentUi : null; if (prevUi != null) CurrentUi = n;
        }
        public void Dispose() {
            long d = Stopwatch.GetTimestamp() - start; ulong c = Cycles() - cyc;
            if (prevUi != null) CurrentUi = prevUi;
            var t = totals.GetOrAdd(name, _ => new long[4]);
            Interlocked.Add(ref t[0], d); Interlocked.Increment(ref t[1]); Interlocked.Add(ref t[3], (long)c);
            long m; while (d > (m = Interlocked.Read(ref t[2])) && Interlocked.CompareExchange(ref t[2], d, m) != m) { }
        }
    }
    public static Scope Of(string name) => new(name);
    public record Row(string Name, double Ms, long Count, double MaxMs, double MCycles);
    static Row ToRow(string k, long[] t) => new(k, t[0] * 1000.0 / Stopwatch.Frequency, t[1], t[2] * 1000.0 / Stopwatch.Frequency, t[3] / 1e6);
    /// the totals since the last call (and starts again)
    public static List<Row> Take() {
        var l = new List<Row>();
        foreach (var k in totals.Keys.ToList()) if (totals.TryRemove(k, out var t)) l.Add(ToRow(k, t));
        return l.OrderByDescending(x => x.MCycles > 0 ? x.MCycles : x.Ms).ToList();
    }
    /// the totals so far, without starting again
    public static List<Row> Peek(string prefix) => totals.Where(kv => kv.Key.StartsWith(prefix)).Select(kv => ToRow(kv.Key, kv.Value)).OrderByDescending(x => x.Ms).ToList();

    static ulong Cycles() {
        if (!OperatingSystem.IsWindows()) return 0;
        try { return QueryThreadCycleTime(GetCurrentThread(), out var c) ? c : 0; } catch { return 0; }
    }
    [DllImport("kernel32")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
    [DllImport("kernel32")] static extern IntPtr GetCurrentThread();
}
