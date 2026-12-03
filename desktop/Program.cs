using Avalonia;
using Avalonia.Headless;
namespace Rhyolite;

static class Program {
    /// RHYOLITELOADER_TEST=1: no screen; screenshots, clicks and typing come over http (TestHooks)
    public static bool Testing => Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST") == "1";

    [STAThread]
    public static void Main(string[] args) {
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
