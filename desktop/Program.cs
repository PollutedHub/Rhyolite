using Avalonia;
using Avalonia.Headless;
namespace Rhyolite;

static class Program {
    /// RHYOLITELOADER_TEST=1: no screen; screenshots, clicks and typing come over http (TestHooks)
    public static bool Testing => Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST") == "1";

    /// what made the app stop: written to crash.log in the app's folder (get_crash_log in RhyoliteMcp reads it)
    public static void LogCrash(string where, object? e) {
        try {
            var f = Core.Paths.File("crash.log");
            if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
            File.AppendAllText(f, $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} · Rhyolite {Rhyolite.App.Version} · {where}\n{e}\n\n");
        } catch { }
    }

    [STAThread]
    public static void Main(string[] args) {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.IsTerminating ? "crash" : "error", e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash("background task", e.Exception); e.SetObserved(); };
        // the updater's second step: the new version puts itself in place, then starts
        if (args.Length >= 3 && args[0] == "--apply-update") { Core.Update.Apply(args[1], int.TryParse(args[2], out var pid) ? pid : 0); return; }
        // RhyoliteMcp over stdio, for AI apps that start their MCP servers themselves: passes messages to the running app
        if (args.Contains("--mcp")) { Core.Mcp.Bridge(); return; }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() {
        var b = AppBuilder.Configure<App>().WithInterFont().LogToTrace();
        return Testing ? b.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }) : b.UsePlatformDetect();
    }
}
