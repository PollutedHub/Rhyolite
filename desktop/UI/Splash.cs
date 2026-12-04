using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
namespace Rhyolite.UI;

/// The loading screen while the app opens: up straight away, gone once the main window is showing.
public sealed class Splash : Window {
    readonly TextBlock status;
    public Splash() {
        SystemDecorations = SystemDecorations.None; CanResize = false; ShowInTaskbar = true;
        Width = 380; Height = 240; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "Rhyolite";
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png"))); } catch { }
        Bitmap? logo = null; try { logo = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png"))); } catch { }
        var name = U.T("Rhyolite", 22, bold: true); name.HorizontalAlignment = HorizontalAlignment.Center;
        var ver = U.T("v" + App.Version, 11, .5); ver.HorizontalAlignment = HorizontalAlignment.Center;
        status = U.T("Starting…", 12, .7); status.HorizontalAlignment = HorizontalAlignment.Center;
        var bar = new ProgressBar { IsIndeterminate = true, Height = 4, MinHeight = 4, Width = 220, HorizontalAlignment = HorizontalAlignment.Center };
        bar.Bind(ProgressBar.ForegroundProperty, U.Res("Acc"));
        bar.Bind(ProgressBar.BackgroundProperty, U.Res("Main"));
        var col = U.V(8, logo != null ? new Image { Source = logo, Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center } : null, name, ver, bar, status);
        col.VerticalAlignment = VerticalAlignment.Center;
        var box = new Border { Child = col, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14) }.Bg("BgSolid").Edge("Out");
        Content = box;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
    }
    public void Status(string s) => status.Text = s;
}
