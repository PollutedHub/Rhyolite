using System.Diagnostics;
using System.Text;
namespace Rhyolite.Core;

/// Notices when Rhyolite closed without getting to say so: a crash deep inside Windows, a graphics driver or the
/// drawing engine (those never reach Rhyolite's own crash log), or Windows ending it after it stopped responding.
/// On the next start it writes what Windows recorded about it to crash-logs ("closed_….txt"). When the graphics
/// side was to blame, Rhyolite switches to drawing without the graphics card (Software rendering, App settings).
public static class CloseWatch {
    static string Flag => Paths.File("running.flag");
    /// App settings: draw with the CPU instead of the graphics card (for PCs where the graphics driver crashes it)
    public static bool SoftwareRender { get => Data.Options.Bool("softwareRender"); set { Data.Options["softwareRender"] = value; Data.Save(); } }
    static readonly string[] GpuBits = { "d3d", "dxgi", "nvwgf", "nvd3d", "nvoglv", "atio", "atidx", "amdxx", "igd", "intelocl", "ig9", "ig11", "libskia", "libegl", "libglesv2", "opengl32", "vulkan", "dcomp", "gdi32full" };

    public static void Start() {
        DateTime? lastStart = null;
        try {
            if (File.Exists(Flag)) {
                var parts = File.ReadAllText(Flag).Split('|');
                // (the same Rhyolite still running = not a crash: a second copy being opened)
                bool alive = parts.Length > 0 && int.TryParse(parts[0], out var pid) && pid != Environment.ProcessId && Alive(pid);
                if (!alive && parts.Length > 1 && long.TryParse(parts[1], out var t)) lastStart = DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime;
            }
            File.WriteAllText(Flag, Environment.ProcessId + "|" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "|" + App.Version);
        } catch { }
        if (lastStart is { } since && OperatingSystem.IsWindows()) _ = Task.Run(() => Report(since));
    }
    /// a normal close: nothing to report next time
    public static void Clean() { try { if (File.Exists(Flag) && File.ReadAllText(Flag).StartsWith(Environment.ProcessId + "|")) File.Delete(Flag); } catch { } }

    static bool Alive(int pid) { try { using var p = Process.GetProcessById(pid); return p.ProcessName.Contains("Rhyolite", StringComparison.OrdinalIgnoreCase); } catch { return false; } }

    static void Report(DateTime since) {
        try {
            var psi = new ProcessStartInfo("wevtutil", "qe Application /q:\"*[System[(Provider[@Name='Application Error'] or Provider[@Name='.NET Runtime'] or Provider[@Name='Windows Error Reporting'] or Provider[@Name='Application Hang'])]]\" /c:40 /rd:true /f:text")
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd(); p.WaitForExit(10_000);
            // the events about Rhyolite since it last started
            var events = text.Split("Event[", StringSplitOptions.RemoveEmptyEntries)
                .Where(e => e.Contains("RhyoliteLoader", StringComparison.OrdinalIgnoreCase))
                .Where(e => { var m = System.Text.RegularExpressions.Regex.Match(e, @"Date: (\S+)"); return !m.Success || !DateTime.TryParse(m.Groups[1].Value, out var d) || d.ToLocalTime() >= since.AddMinutes(-1); })
                .Take(6).ToList();
            var sb = new StringBuilder();
            sb.AppendLine($"Rhyolite {App.Version} · {DateTime.Now:yyyy-MM-dd HH:mm:ss} · the last run (started {since:yyyy-MM-dd HH:mm:ss}) closed without saying why");
            bool hang = events.Any(e => e.Contains("AppHang", StringComparison.OrdinalIgnoreCase) || e.Contains("Application Hang"));
            string module = "";
            foreach (var e in events) { var m = System.Text.RegularExpressions.Regex.Match(e, @"Faulting module name: ([^,\r\n]+)"); if (m.Success) { module = m.Groups[1].Value.Trim(); break; } }
            bool gpu = module != "" && GpuBits.Any(b => module.Contains(b, StringComparison.OrdinalIgnoreCase));
            if (events.Count == 0) sb.AppendLine("Windows didn't record a crash: it was most likely closed from outside (Task Manager, shutting down, or another program).");
            else if (hang) sb.AppendLine("Windows recorded it as not responding (it froze, then was closed).");
            else sb.AppendLine("Windows recorded a crash" + (module != "" ? " in " + module : "") + (gpu ? " (part of the graphics driver / drawing)" : "") + ".");
            if (gpu && !SoftwareRender) { SoftwareRender = true; sb.AppendLine("Rhyolite has switched to Software rendering (App settings) so the graphics driver isn't used for its window. It takes effect next start."); }
            foreach (var e in events) sb.AppendLine().AppendLine("Event[" + e.Trim());
            Directory.CreateDirectory(Errors.LogDir);
            File.WriteAllText(Path.Combine(Errors.LogDir, $"closed_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt"), sb.ToString());
        } catch { }
    }
}
