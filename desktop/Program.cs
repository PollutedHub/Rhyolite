using Avalonia;
using Avalonia.Headless;
namespace Rhyolite;

static class Program {
    /// RHYOLITELOADER_TEST=1: no screen; screenshots, clicks and typing come over http (TestHooks)
    public static bool Testing => Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST") == "1";

    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() {
        var b = AppBuilder.Configure<App>().WithInterFont().LogToTrace();
        return Testing ? b.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }) : b.UsePlatformDetect();
    }
}
