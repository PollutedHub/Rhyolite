using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// While an update downloads, the app shows this over everything (instead of just closing): the new version,
/// how far it's got, about how long is left, then "Restarting" as the new version takes over.
public static class UpdateScreen {
    static Border? root; static Border? fill; static TextBlock? pct, left, title, step;
    static DateTime started; static string forVersion = "";
    public static bool Showing => root != null;

    public static void Init() => Update.Changed += m => Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(m));

    static void Show(JsonObject m) {
        var st = m.Str("state");
        if (st is not ("downloading" or "restarting")) { Close(); return; }
        var w = MainWindow.I; if (w == null) return;
        if (root == null || forVersion != m.Str("version")) { Close(); Build(w, m.Str("version")); started = DateTime.UtcNow; forVersion = m.Str("version"); }
        if (st == "restarting") {
            pct!.Text = "100%"; Set(1); step!.Text = "Restarting into the new version…"; left!.Text = "The Robloxes stay open";
            return;
        }
        var p = Math.Clamp(m.Long("progress"), 0, 100);
        pct!.Text = p + "%"; Set(p / 100.0);
        step!.Text = "Downloading";
        var secs = (DateTime.UtcNow - started).TotalSeconds;
        left!.Text = p < 3 || secs < 1 ? "Working out the time left…" : Left(secs / p * (100 - p));
    }
    static string Left(double s) => s < 1.5 ? "Almost done" : s < 60 ? $"About {Math.Ceiling(s)} seconds left" : $"About {Math.Ceiling(s / 60)} minute{(s >= 120 ? "s" : "")} left";
    static void Set(double f) { if (fill?.Parent is Border track && track.Bounds.Width > 0) fill.Width = Math.Max(8, track.Bounds.Width * f); else if (fill != null) fill.Tag = f; }

    static void Build(MainWindow w, string version) {
        Bitmap? logo = null; try { logo = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png"))); } catch { }
        title = U.T("Updating Rhyolite" + (version != "" ? " to " + version : ""), 18, bold: true); title.HorizontalAlignment = HorizontalAlignment.Center;
        step = U.T("Downloading", 13, .7); step.HorizontalAlignment = HorizontalAlignment.Center;
        pct = U.T("0%", 30, bold: true, fg: "Acc"); pct.HorizontalAlignment = HorizontalAlignment.Center;
        left = U.T("Working out the time left…", 12, .6); left.HorizontalAlignment = HorizontalAlignment.Center;
        fill = new Border { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Width = 8 }.Bg("Acc");
        var track = new Border { Height = 12, CornerRadius = new CornerRadius(6), Child = fill, Width = 340, ClipToBounds = true }.Bg("Main");
        track.SizeChanged += (_, _) => { if (fill.Tag is double f) Set(f); };
        var card = U.Box(U.V(12,
            logo != null ? new Image { Source = logo, Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center } : null,
            title, step, pct, track, left,
            U.T("Don't close Rhyolite: it opens again by itself when it's done.", 11, .45)), "BgSolid", "Out", 16, 28);
        card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        root = new Border { Background = new SolidColorBrush(Color.FromArgb(215, 0, 0, 0)), Child = card, ZIndex = 1000 };
        w.AddOverlay(root);
    }
    static void Close() {
        if (root?.Parent is Panel p) p.Children.Remove(root);
        root = null; fill = null;
    }
}
