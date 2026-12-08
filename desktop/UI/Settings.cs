using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rhyolite.Core;
using Avalonia.Threading;
namespace Rhyolite.UI;

/// The settings panel over the app: Games, Groups, Launched, Options, and Close Roblox.
public static class Settings {
    static MainWindow W => MainWindow.I!;
    public static string Tab = "options";
    static Border? overlay;
    static ContentControl? main;
    static StackPanel? nav;
    public static bool IsOpen => overlay?.IsVisible == true;

    public static void Open(string? tab = null) {
        if (tab != null) Tab = tab;
        if (overlay == null) Build();
        bool was = overlay!.IsVisible && !IsClosing;
        overlay.IsVisible = true; overlay.IsHitTestVisible = true; IsClosing = false; Fx.Paused = true;
        Render();
        if (!was) Anim.In(overlay, 0, .985);
    }
    public static void Close() {
        if (overlay == null || !overlay.IsVisible) return;
        IsClosing = true;
        overlay.IsHitTestVisible = false; // nothing in it can be clicked while it fades (or if the fade never finishes)
        Fx.Paused = false;
        Anim.Out(overlay, () => { overlay.IsVisible = false; main!.Content = null; IsClosing = false; }, 0, .985);
    }
    public static bool IsClosing { get; private set; }

    static void Build() {
        main = new ContentControl();
        nav = new StackPanel { Spacing = 3 };
        var brand = U.H(8, U.Logo(24), U.T("Settings", 16, bold: true)); brand.Margin = new Thickness(10, 6, 10, 12);
        var close = Tab2("power", "Close Roblox", false, () => Launched.Bg(() => { Manager.CloseAll(); return 0; }, _ => W.Toast("Closed Roblox")), "Risky");
        // every setting back to default (asks with a second click; accounts and private settings are kept)
        bool armed = false;
        var reset = Tab2("rotate-ccw", "Reset all settings", false, () => {
            if (!armed) { armed = true; W.Toast("Click Reset all settings again to put every setting back to default (your accounts, PIN, webhooks and Telegram bot are kept)"); DispatcherTimer.RunOnce(() => armed = false, TimeSpan.FromSeconds(4)); return; }
            armed = false;
            try { Configs.ResetAll(); W.ApplyAppTheme(); W.ApplyScale(); W.RenderAll(); Render(); W.Toast("Every setting is back to default"); }
            catch (Exception e) { W.Toast("Couldn't reset: " + e.Message); }
        }, "Risky");
        var bottom = new StackPanel { Spacing = 3, Children = { reset, close } };
        var navDock = new DockPanel { Margin = new Thickness(8, 10) };
        DockPanel.SetDock(brand, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        navDock.Children.Add(brand); navDock.Children.Add(bottom); navDock.Children.Add(nav);
        var navBox = new Border { Child = navDock, BorderThickness = new Thickness(0, 0, 1, 0) }; navBox.Edge("Out");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*") };
        var scroll = U.Scroll(new Border { Padding = new Thickness(18), Child = main });
        Grid.SetColumn(scroll, 1); grid.Children.Add(navBox); grid.Children.Add(scroll);
        var x = U.Box(Icons.Make("x", 16, "Font"), "Bg", "Bg", 8, border: 0); x.Width = 32; x.Height = 32; x.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(10); x.Click(Close).Tip("Close");
        var box = U.Box(new Panel { Children = { grid, x } }, "BgSolid", "Out", 16);
        box.MaxWidth = 1680; box.MaxHeight = 1080; box.Margin = new Thickness(24); box.ClipToBounds = true;
        overlay = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = box, IsVisible = false };
        overlay.PointerPressed += (_, e) => { if (e.Source == overlay) Close(); };
        W.AddOverlay(overlay);
    }

    static Border Tab2(string icon, string text, bool on, Action click, string fg = "Font") {
        var b = new Border { Height = 40, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(10), Opacity = on ? 1 : .6, Background = Brushes.Transparent };
        b.Child = U.H(10, Icons.Make(icon, 16, fg), U.T(text, 13, fg: fg));
        if (on) b.Bg("Main");
        b.PointerEntered += (_, _) => { if (!on) { b.Opacity = .9; b.Bg("MainHalf"); } };
        b.PointerExited += (_, _) => { if (!on) { b.Opacity = .6; b.Background = Brushes.Transparent; } };
        return b.Click(() => { if (!on) click(); }); // the page already open: nothing to do
    }

    /// (Games, Launched and the groups have their own tabs in the sidebar now: Settings is the options)
    public static void Render() {
        using var _perf = Core.Perf.Of("ui: settings");
        W.ReportActivity();
        if (nav == null || main == null) return;
        nav.Children.Clear();
        Tab = "options";
        nav.Children.Add(U.T("Options", 11, .45).Margin(12, 0, 0, 4));
        foreach (var (id, label, icon) in Options.Pages) {
            var pid = id;
            nav.Children.Add(Tab2(icon, label, Options.Page == id, () => { Options.Page = pid; Render(); }));
        }
        main.Content = Options.Render();
    }
}
