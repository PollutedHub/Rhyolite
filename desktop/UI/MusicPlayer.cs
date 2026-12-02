using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    static readonly Slider pos = new() { Minimum = 0, Maximum = 1, Margin = new Thickness(0, -10) };
    static readonly TextBlock elapsed = U.T("0:00", 10, .55), remaining = U.T("", 10, .55);
    static Control? volRow, posRow;
    // the blurred cover behind everything: a Border (a Brush never affects a Border's own layout size the
    // way an Image control sizing itself to the bitmap would — that blew the card up to the cover's pixels)
    static readonly Border bg = new() { Opacity = .25, IsHitTestVisible = false };
    public static readonly Border Box = U.Box(null, "Main", "Out", 12, 10);
    static string shownArt = ""; static bool dragging, dragPos, playing; static DateTime holdVolume, holdPos;
    static double duration = -1, lastKnownPos; static DateTime lastKnownAt;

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
        // seeking: only sent on release (scrubbing live would spam the OS/AppleScript call every pixel)
        pos.AddHandler(InputElement.PointerPressedEvent, (_, _) => { dragPos = true; holdPos = DateTime.UtcNow.AddSeconds(3); }, RoutingStrategies.Tunnel, true);
        pos.AddHandler(InputElement.PointerReleasedEvent, (_, _) => {
            dragPos = false; holdPos = DateTime.UtcNow.AddSeconds(1);
            if (duration > 0) { _ = Media.Do("seek", pos.Value); lastKnownPos = pos.Value; lastKnownAt = DateTime.UtcNow; }
        }, RoutingStrategies.Tunnel, true);
        pos.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty && (dragPos || pos.IsPointerOver)) UpdateTimeLabels(pos.Value); };
        var timeRow = U.Row(6, elapsed, remaining);
        posRow = U.V(2, pos, timeRow);
        var fg = U.V(0, top, controls, posRow, volRow);
        Box.Child = new Panel { Children = { bg, fg } };
        Box.ClipToBounds = true; Box.Margin = new Thickness(6, 6, 6, 0); Box.IsVisible = false;
        DrawPlay();
        new DispatcherTimer(TimeSpan.FromMilliseconds(1500), DispatcherPriority.Background, (_, _) => Poll()).Start();
        // smooth per-second movement of the bar between the slower polls above, while actually playing
        new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Tick()).Start();
        Poll();
        return Box;
    }
    static void DrawPlay() { playBtn.Child = Icons.Make(playing ? "pause" : "play", 16, "Font"); playBtn.Child.HorizontalAlignment = HorizontalAlignment.Center; ToolTip.SetTip(playBtn, playing ? "Pause" : "Play"); }

    /// pre-renders the blur once, off-screen, at a fixed size — so it's a plain static image by the time it
    /// becomes bg's Background brush, and never has its own layout size for the card to fight with
    static Bitmap Blur(Bitmap cover) {
        const int n = 240;
        var tmp = new Image { Source = cover, Width = n, Height = n, Stretch = Stretch.UniformToFill, Effect = new BlurEffect { Radius = 30 } };
        tmp.Measure(new Size(n, n)); tmp.Arrange(new Rect(0, 0, n, n));
        var rtb = new RenderTargetBitmap(new PixelSize(n, n));
        rtb.Render(tmp);
        return rtb;
    }

    static string Clock(double sec) { sec = Math.Max(0, sec); int m = (int)sec / 60, s = (int)sec % 60; return $"{m}:{s:00}"; }
    static void UpdateTimeLabels(double p) { elapsed.Text = Clock(p); remaining.Text = duration > 0 ? "-" + Clock(duration - p) : ""; }
    /// between polls: while playing, nudges the bar forward by real elapsed time so it doesn't sit still for 1.5s at a time
    static void Tick() {
        if (duration <= 0 || dragPos || DateTime.UtcNow < holdPos) return;
        if (!playing) return;
        var p = Math.Min(duration, lastKnownPos + (DateTime.UtcNow - lastKnownAt).TotalSeconds);
        pos.Value = p; UpdateTimeLabels(p);
    }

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
            duration = now.Duration;
            if (posRow != null) posRow.IsVisible = now.Duration > 0 && now.Position >= 0;
            if (now.Duration > 0 && now.Position >= 0) {
                pos.Maximum = now.Duration;
                lastKnownPos = now.Position; lastKnownAt = DateTime.UtcNow;
                if (!dragPos && DateTime.UtcNow > holdPos) { pos.Value = now.Position; UpdateTimeLabels(now.Position); }
            }
            if (now.ArtKey != shownArt) {
                shownArt = now.ArtKey;
                try { art.Source = now.Art != null ? new Bitmap(new MemoryStream(now.Art)) : null; } catch { art.Source = null; }
                bg.Background = art.Source is Bitmap b ? new ImageBrush(Blur(b)) { Stretch = Stretch.UniformToFill } : null;
            }
        } finally { polling = false; }
    }
}
