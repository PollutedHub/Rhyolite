using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The settings panel over the app: Games, Groups, Launched, Options, and Close Roblox.
public static class Settings {
    static MainWindow W => MainWindow.I!;
    public static string Tab = "launched";
    static Border? overlay;
    static ContentControl? main;
    static StackPanel? nav;
    public static bool IsOpen => overlay?.IsVisible == true;

    public static void Open(string? tab = null) {
        if (tab != null) Tab = tab;
        if (overlay == null) Build();
        bool was = overlay!.IsVisible;
        overlay.IsVisible = true;
        Render();
        if (!was) Anim.In(overlay, 0, .985);
    }
    public static void Close() {
        if (overlay == null || !overlay.IsVisible) return;
        IsClosing = true;
        Anim.Out(overlay, () => { overlay.IsVisible = false; main!.Content = null; IsClosing = false; }, 0, .985);
    }
    public static bool IsClosing { get; private set; }

    static void Build() {
        main = new ContentControl();
        nav = new StackPanel { Spacing = 3 };
        var brand = U.H(8, U.Logo(24), U.T("Settings", 16, bold: true)); brand.Margin = new Thickness(10, 6, 10, 12);
        var close = Tab2("power", "Close Roblox", false, () => Launched.Bg(() => { Manager.CloseAll(); return 0; }, _ => W.Toast("Closed Roblox")), "Risky");
        var navDock = new DockPanel { Margin = new Thickness(8, 10) };
        DockPanel.SetDock(brand, Dock.Top); DockPanel.SetDock(close, Dock.Bottom);
        navDock.Children.Add(brand); navDock.Children.Add(close); navDock.Children.Add(nav);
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
        return b.Click(click);
    }

    public static void Render() {
        if (nav == null || main == null) return;
        nav.Children.Clear();
        foreach (var (id, icon, name) in new[] { ("games", "gamepad-2", "Games"), ("groups", "users", "Groups"), ("launched", "monitor-play", "Launched"), ("options", "sliders-horizontal", "Options") })
            nav.Children.Add(Tab2(icon, name, Tab == id, () => { Tab = id; Render(); }));
        main.Content = Tab switch {
            "launched" => Launched.Render(),
            "games" => Games.Render(),
            "groups" => Games.RenderGroups(),
            _ => Options.Render(),
        };
    }
    static Control Placeholder() {
        var p = U.V(10, Icons.Make("hammer", 36), U.T(Tab == "games" ? "Games" : Tab == "groups" ? "Groups" : "Options", 18, bold: true), U.T("Comes in stage 3 of the new app.", 13, .6));
        p.Margin = new Thickness(0, 80, 0, 0); foreach (var c in p.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
        return p;
    }
}
