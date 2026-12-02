using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Rhyolite.Core;
using Rhyolite.UI;
namespace Rhyolite;

public class App : Application {
    public const string Version = "2.0.0";

    /// what this system can do (the window hides what isn't supported)
    public static object Features() {
        var os = Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_PROCS") != null ? "windows" : Paths.Platform;
        return os switch {
            "windows" => new { platform = "windows", client = "Roblox", dock = true, cover = true, headless = true, ramLimit = true, cores = true, strict = true, smooth = true, audio = true, renderMode = true, tray = true, exclusive = true },
            "darwin" => new { platform = "darwin", client = "Roblox", strict = true, smooth = true, ramSaver = true },
            _ => (object)new { platform = "linux", client = "Sober", cores = true, strict = true, smooth = true, ramSaver = true, audio = true },
        };
    }

    public override void Initialize() {
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://RhyoliteLoader/")) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        Styles.Add(new StyleInclude(new Uri("avares://RhyoliteLoader/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        // pop-ups (tooltips, menus) are their own windows: give them the app's font too
        var mono = new Avalonia.Media.FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ToolTip>()) { Setters = { new Avalonia.Styling.Setter(TemplatedControl.FontFamilyProperty, mono), new Avalonia.Styling.Setter(TemplatedControl.FontSizeProperty, 12.0) } });
        AppTheme.Apply(AppTheme.All["auto"]);
    }

    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) {
            if (!Core.Server.Start()) {
                // another RhyoliteLoader is already running
                d.MainWindow = new Window { Title = "RhyoliteLoader", Width = 420, Height = 140, Content = new TextBlock { Text = "RhyoliteLoader is already running.", Margin = new Thickness(20) } };
            } else {
                Core.Manager.Start();
                Core.Lan.StartFromSaved();
                Core.Alerts.Start();
                Core.Loading.Start(); LoadingWindow.Hook();
                Docking.Restore(Environment.GetCommandLineArgs().Contains("--keep-docked"));
                d.MainWindow = new MainWindow();
                d.Exit += (_, _) => { Docking.UndockAll(); Core.Procs.Os.ReleaseAll(); Core.Server.Stop(); };
                d.MainWindow.Opened += (_, _) => { if (d.MainWindow.TryGetPlatformHandle() is { } h) Docking.AppWindow = h.Handle; };
            }
            if (Program.Testing) TestHooks.Attach((MainWindow?)(d.MainWindow as MainWindow));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
