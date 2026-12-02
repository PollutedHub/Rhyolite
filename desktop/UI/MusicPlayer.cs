using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The small music player above Load UI: whatever's playing (Spotify, Apple Music, Deezer, a browser...),
/// with previous / play-pause / next and its volume. Hidden when nothing is playing.
public static class MusicPlayer {
    static MainWindow W => MainWindow.I!;
    static readonly Image art = new() { Width = 42, Height = 42, Stretch = Stretch.UniformToFill };
    static readonly Border artBox = new() { Width = 42, Height = 42, CornerRadius = new CornerRadius(8), ClipToBounds = true };
    static readonly TextBlock title = U.T("", 12, bold: true), sub = U.T("", 11, .6);
    static readonly Border playBtn = new() { Width = 34, Height = 34, CornerRadius = new CornerRadius(17) };
    static readonly Slider vol = new() { Minimum = 0, Maximum = 1, Margin = new Thickness(0, -10) };
    static Control? volRow;
    public static readonly Border Box = U.Box(null, "Main", "Out", 12, 10);
    static string shownArt = ""; static bool dragging, playing; static DateTime holdVolume;

    public static Control Build() {
        title.TextTrimming = sub.TextTrimming = TextTrimming.CharacterEllipsis;
        artBox.Bg("Bg"); artBox.Child = new Panel { Children = { Icons.Make("music", 18, "Acc").Margin(12, 12, 0, 0), art } };
        var info = U.V(2, title, sub); info.VerticalAlignment = VerticalAlignment.Center;
        var top = U.Row(10, artBox, info.Star());
        Border Small(string icon, string tip, string what) {
            var b = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Brushes.Transparent, Child = Icons.Make(icon, 16, "Font"), Opacity = .8 };
            b.Child.HorizontalAlignment = HorizontalAlignment.Center;
            b.PointerEntered += (_, _) => { b.Opacity = 1; b.Bg("MainHalf"); }; b.PointerExited += (_, _) => { b.Opacity = .8; b.Background = Brushes.Transparent; };
            return b.Click(() => Act(what)).Tip(tip);
        }
        playBtn.Bg("Acc"); playBtn.Click(() => { playing = !playing; DrawPlay(); Act("toggle"); });
        var controls = U.H(14, Small("skip-back", "Previous", "prev"), playBtn, Small("skip-forward", "Next", "next"));
        controls.HorizontalAlignment = HorizontalAlignment.Center; controls.Margin = new Thickness(0, 8, 0, 2);
        vol.ValueChanged += (_, e) => { if (dragging || vol.IsPointerOver) { holdVolume = DateTime.UtcNow.AddSeconds(2); Send(e.NewValue); } };
        vol.AddHandler(InputElement.PointerPressedEvent, (_, _) => dragging = true, RoutingStrategies.Tunnel, true);
        vol.AddHandler(InputElement.PointerReleasedEvent, (_, _) => { dragging = false; holdVolume = DateTime.UtcNow.AddSeconds(2); }, RoutingStrategies.Tunnel, true);
        volRow = U.Row(8, Icons.Make("volume-2", 14, "Font"), vol.Star());
        Box.Child = U.V(0, top, controls, volRow);
        Box.Margin = new Thickness(6, 6, 6, 0); Box.IsVisible = false;
        DrawPlay();
        new DispatcherTimer(TimeSpan.FromMilliseconds(1500), DispatcherPriority.Background, (_, _) => Poll()).Start();
        Poll();
        return Box;
    }
    static void DrawPlay() { playBtn.Child = Icons.Make(playing ? "pause" : "play", 16, "Font"); playBtn.Child.HorizontalAlignment = HorizontalAlignment.Center; ToolTip.SetTip(playBtn, playing ? "Pause" : "Play"); }

    static DateTime lastSend; static double pendingVol = -1; static bool polling;
    static void Send(double v) {
        pendingVol = v;
        if ((DateTime.UtcNow - lastSend).TotalMilliseconds < 120) { DispatcherTimer.RunOnce(() => { if (pendingVol >= 0) Send(pendingVol); }, TimeSpan.FromMilliseconds(130)); return; }
        lastSend = DateTime.UtcNow; var x = pendingVol; pendingVol = -1;
        _ = Media.Do("volume", x);
    }
    static void Act(string what) { _ = Media.Do(what).ContinueWith(_ => Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(Poll, TimeSpan.FromMilliseconds(400)))); }

    static async void Poll() {
        if (polling || W.WindowState == WindowState.Minimized) return;
        polling = true;
        try {
            var now = await Media.Get();
            Box.IsVisible = now != null;
            if (now == null) return;
            title.Text = now.Title; sub.Text = string.Join(" · ", new[] { now.Artist, now.App }.Where(x => x != ""));
            ToolTip.SetTip(Box, now.Title + (now.Artist != "" ? "\n" + now.Artist : "") + "\n" + now.App);
            playing = now.Playing; DrawPlay();
            if (volRow != null) volRow.IsVisible = now.Volume >= 0;
            if (now.Volume >= 0 && !dragging && DateTime.UtcNow > holdVolume) vol.Value = now.Volume;
            if (now.ArtKey != shownArt) {
                shownArt = now.ArtKey;
                try { art.Source = now.Art != null ? new Bitmap(new MemoryStream(now.Art)) : null; } catch { art.Source = null; }
            }
        } finally { polling = false; }
    }
}
