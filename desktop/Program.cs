using Avalonia;
using Avalonia.Headless;
namespace Rhyolite;

static class Program {
    /// RHYOLITELOADER_TEST=1: no screen; screenshots, clicks and typing come over http (TestHooks)
    public static bool Testing => Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST") == "1";

    /// a crash or error: its own log file (crash-logs, named with the date and time) and an error code; a crash shows
    /// a window with the code before the app closes. where: 1 crash, 2 window error (kept running), 3 background error
    public static string LogCrash(int where, string what, object? o) {
        var e = o as Exception ?? new Exception(o?.ToString() ?? "unknown");
        var (code, file) = Core.Errors.Log(e, where, what);
        if (where == 1) Core.Errors.ShowCrash(code, file, e);
        return code;
    }

    [STAThread]
    public static void Main(string[] args) {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.IsTerminating ? 1 : 3, "crash", e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash(3, "background task", e.Exception); e.SetObserved(); };
        // the updater's second step: the new version puts itself in place, then starts
        if (args.Length >= 3 && args[0] == "--apply-update") { Core.Update.Apply(args[1], int.TryParse(args[2], out var pid) ? pid : 0); return; }
        // a Roblox link (Play on the website) while Rhyolite handles them: opened in the right Roblox version, no window
        if (args.Length >= 1 && args[0] == Core.Installer.LinkArg) { Core.WebLinks.Open(args.Length > 1 ? args[1] : ""); return; }
        // RhyoliteMcp over stdio, for AI apps that start their MCP servers themselves: passes messages to the running app
        if (args.Contains("--mcp")) { Core.Mcp.Bridge(); return; }
        // plenty of threads ready from the start: lots of the app waits on Robloxes, files and Windows on background
        // threads, and .NET only adds about one more every half second once they're all busy, so with many Robloxes
        // open anything else (the Telegram bot's replies most of all) queued behind them for seconds at a time
        ThreadPool.GetMinThreads(out var w0, out var io0);
        ThreadPool.SetMinThreads(Math.Max(w0, Math.Max(64, Environment.ProcessorCount * 8)), Math.Max(io0, 64));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() {
        var b = AppBuilder.Configure<App>().WithInterFont().LogToTrace();
        if (Testing) return b.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        b = b.UsePlatformDetect();
        // Software rendering (App settings, or switched on after the graphics driver crashed Rhyolite): drawn by the CPU
        bool soft = false; try { soft = Core.CloseWatch.SoftwareRender; } catch { }
        if (soft) b = b.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
                       .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
        return b;
    }
}
