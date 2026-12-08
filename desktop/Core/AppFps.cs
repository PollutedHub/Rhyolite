using System.Text;
using Avalonia.Threading;
namespace Rhyolite.Core;

/// The app's own smoothness (not the Robloxes'): five times a second it checks how long the window takes to get to a
/// tiny job. A window that's slow to get to it can't draw either (low FPS, stutter). When it stalls badly, or keeps
/// stuttering, what it was busy with goes to crash-logs ("fps_….txt"). At most every 5 minutes.
public static class AppFps {
    static bool started;
    record Stall(DateTime At, double Ms, string Busy);
    static readonly List<Stall> stalls = new();
    public static void Start() {
        if (started) return; started = true;
        // (same priority as the window: at a lower one, a PC busy with Robloxes held up this watch itself, and that read as the window freezing)
        new Thread(Loop) { IsBackground = true, Name = "app fps watch" }.Start();
    }
    static void Loop() {
        long wrote = -300_000;
        while (true) {
            Thread.Sleep(200);
            try {
                long t0 = Environment.TickCount64; var done = new ManualResetEventSlim();
                var gc0 = GC.GetTotalPauseDuration(); int gen2 = GC.CollectionCount(2);
                long last = t0, gap = 0;
                Dispatcher.UIThread.Post(() => done.Set(), DispatcherPriority.Normal);
                // while waiting: what the window is doing (sampled), so a stall can say what it was
                var busy = new Dictionary<string, int>();
                while (true) {
                    bool ok = done.Wait(40); long n = Environment.TickCount64; gap = Math.Max(gap, n - last); last = n;
                    if (ok) break;
                    var cur = Perf.CurrentUi; var k = cur == "" ? "(something not measured yet)" : cur; busy[k] = busy.GetValueOrDefault(k) + 1; if (n - t0 > 30_000) break;
                }
                double ms = Environment.TickCount64 - t0;
                if (ms < 150) continue;
                double gcMs = (GC.GetTotalPauseDuration() - gc0).TotalMilliseconds; int gcs = GC.CollectionCount(2) - gen2;
                var what = busy.Count == 0 ? "" : string.Join(", ", busy.OrderByDescending(kv => kv.Value).Take(3).Select(kv => kv.Key));
                // the whole app was held up, not just the window (this watch couldn't run either): memory clean-up, or the PC's CPU was full
                if (gcMs >= ms * 0.5) what = $"memory clean-up ({gcMs:0} ms" + (gcs > 0 ? ", full" : "") + ")" + (what == "" ? "" : "; " + what);
                else if (gap >= ms * 0.6) what = $"the whole app was held up (PC's CPU full or Windows busy, {gap:0} ms)" + (what == "" ? "" : "; " + what);
                lock (stalls) { stalls.Add(new Stall(DateTime.Now, ms, what)); if (stalls.Count > 200) stalls.RemoveAt(0); }
                long now = Environment.TickCount64;
                int recent; lock (stalls) recent = stalls.Count(s => (DateTime.Now - s.At).TotalSeconds < 10);
                if ((ms >= 700 || recent >= 5) && now - wrote > 300_000) { wrote = now; Report(ms >= 700 ? $"the window froze for {ms:0} ms" : $"{recent} stutters in 10 seconds"); }
            } catch { }
        }
    }
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    /// the whole PC's CPU use over a quarter second (Windows)
    static double? PcCpu() {
        if (!OperatingSystem.IsWindows() || !GetSystemTimes(out var i0, out var k0, out var u0)) return null;
        Thread.Sleep(250);
        if (!GetSystemTimes(out var i1, out var k1, out var u1)) return null;
        double total = (k1 - k0) + (u1 - u0); return total <= 0 ? null : 100 * (1 - (i1 - i0) / total);
    }
    static void Report(string why) {
        var sb = new StringBuilder();
        sb.AppendLine($"Rhyolite {App.Version} · {DateTime.Now:yyyy-MM-dd HH:mm:ss} · app FPS: {why}");
        try { var l = Manager.Peek(); if (l != null) sb.AppendLine($"Robloxes {l.Count} · headless {l.Count(p => p.Headless)} · bridges {Hub.Instance.Devices.Count} · page {UI.MainWindow.I?.S.View}"); } catch { }
        try { if (PcCpu() is { } pc) sb.AppendLine($"PC's CPU right now: {pc:0}% · memory clean-ups so far: {GC.CollectionCount(2)} full, {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms paused in all"); } catch { }
        sb.AppendLine().AppendLine("Stalls (window too busy to draw), newest last:");
        lock (stalls) foreach (var s in stalls.TakeLast(25)) sb.AppendLine($"  {s.At:HH:mm:ss}  {s.Ms,6:0} ms  busy with: {s.Busy}");
        sb.AppendLine().AppendLine("The window's jobs so far (ms total · times · longest ms):");
        foreach (var r in Perf.Peek("ui: ").Take(25)) sb.AppendLine($"  {r.Ms,9:0}  ×{r.Count,-6}  {r.MaxMs,7:0}  {r.Name}");
        try { Directory.CreateDirectory(Errors.LogDir); File.WriteAllText(Path.Combine(Errors.LogDir, $"fps_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt"), sb.ToString()); } catch { }
    }
}
