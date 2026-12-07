using System.Collections.Concurrent;
using System.Diagnostics;
namespace Rhyolite.Core;

/// How long Rhyolite's main jobs take (wall time), for the CPU report (CpuWatch). Cheap: one Stopwatch read each.
public static class Perf {
    static readonly ConcurrentDictionary<string, long[]> totals = new(); // [ticks, count, max ticks]
    public readonly struct Scope : IDisposable {
        readonly string name; readonly long start;
        public Scope(string n) { name = n; start = Stopwatch.GetTimestamp(); }
        public void Dispose() {
            long d = Stopwatch.GetTimestamp() - start;
            var t = totals.GetOrAdd(name, _ => new long[3]);
            Interlocked.Add(ref t[0], d); Interlocked.Increment(ref t[1]);
            long m; while (d > (m = Interlocked.Read(ref t[2])) && Interlocked.CompareExchange(ref t[2], d, m) != m) { }
        }
    }
    public static Scope Of(string name) => new(name);
    /// the totals since the last call (and starts again)
    public static List<(string name, double ms, long count, double maxMs)> Take() {
        var l = new List<(string, double, long, double)>();
        foreach (var k in totals.Keys.ToList()) if (totals.TryRemove(k, out var t)) l.Add((k, t[0] * 1000.0 / Stopwatch.Frequency, t[1], t[2] * 1000.0 / Stopwatch.Frequency));
        return l.OrderByDescending(x => x.Item2).ToList();
    }
}
