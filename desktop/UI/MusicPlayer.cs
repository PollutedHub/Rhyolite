using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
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
    // the song's cover as a record, spinning behind the player while it plays (like Spotify's own spinning disc)
    const double DiscSize = 190;
    static readonly RotateTransform spin = new();
    static readonly Image discArt = new() { Width = DiscSize, Height = DiscSize, Stretch = Stretch.UniformToFill };
    static readonly Panel disc = new() {
        Width = DiscSize, Height = DiscSize, IsHitTestVisible = false, Opacity = .42,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, -70, 0),
        RenderTransform = spin, RenderTransformOrigin = RelativePoint.Center,
    };
    public static readonly Border Box = U.Box(null, "Main", "Out", 12, 10);
    static string shownArt = ""; static bool dragging, dragPos, playing; static DateTime holdVolume, holdPos;
    static double duration = -1, lastKnownPos; static DateTime lastKnownAt;

    public static Control Build() {
        title.TextTrimming = sub.TextTrimming = TextTrimming.CharacterEllipsis;
        artBox.Bg("Bg"); artBox.Child = new Panel { Children = { Icons.Make("music", 18, "Acc").Margin(12, 12, 0, 0), art } };
        var info = U.V(2, title, sub); info.VerticalAlignment = VerticalAlignment.Center;
        // the arrow: folds the player down to just the song (and back)
        var foldIc = new ContentControl { Content = Icons.Make(Folded ? "chevron-up" : "chevron-down", 15, "Font") };
        var fold = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brushes.Transparent, Child = foldIc, Opacity = .7, VerticalAlignment = VerticalAlignment.Center };
        foldIc.HorizontalAlignment = HorizontalAlignment.Center; foldIc.VerticalAlignment = VerticalAlignment.Center;
        fold.PointerEntered += (_, _) => { fold.Opacity = 1; fold.Bg("MainHalf"); }; fold.PointerExited += (_, _) => { fold.Opacity = .7; fold.Background = Brushes.Transparent; };
        fold.Click(() => { Folded = !Folded; foldIc.Content = Icons.Make(Folded ? "chevron-up" : "chevron-down", 15, "Font"); ApplySmall(); }).Tip("Smaller / bigger");
        var top = U.Row(10, artBox, info.Star(), Lyrics.Button(), fold);
        Border Small(string icon, string tip, string what) {
            var b = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Brushes.Transparent, Child = Icons.Make(icon, 16, "Font"), Opacity = .8 };
            b.Child.HorizontalAlignment = HorizontalAlignment.Center;
            b.PointerEntered += (_, _) => { b.Opacity = 1; b.Bg("MainHalf"); }; b.PointerExited += (_, _) => { b.Opacity = .8; b.Background = Brushes.Transparent; };
            return b.Click(() => Act(what)).Tip(tip);
        }
        playBtn.Bg("Acc"); playBtn.Click(() => { playing = !playing; DrawPlay(); Act("toggle"); });
        // shuffle and repeat: green with a dot under them when on; repeat goes off -> the list -> this song (a 1)
        shuffleBtn = Mode("shuffle", "Shuffle", () => { shuffle = shuffle == 1 ? 0 : 1; DrawModes(); _ = Media.Do("shuffle", shuffle); holdModes = DateTime.UtcNow.AddSeconds(3); });
        repeatBtn = Mode("repeat", "Repeat", () => { repeat = repeat switch { 0 => 2, 2 => 1, _ => 0 }; DrawModes(); _ = Media.Do("repeat", repeat); holdModes = DateTime.UtcNow.AddSeconds(3); });
        var controls = U.H(10, shuffleBtn, Small("skip-back", "Previous", "prev"), playBtn, Small("skip-forward", "Next", "next"), repeatBtn);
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
        var timeRow = U.Row(6, elapsed.Star(), remaining); // (time left on the right)
        posRow = U.V(2, pos, timeRow);
        more = U.V(0, controls, posRow, volRow, Lyrics.View);
        var fg = U.V(0, top, more);
        ApplySmall();
        // the record: the cover in a circle with a dark rim and a hole in the middle; only its grooves move with the turn
        discArt.Clip = new EllipseGeometry(new Rect(0, 0, DiscSize, DiscSize));
        disc.Children.Add(new Ellipse { Width = DiscSize, Height = DiscSize, Fill = new SolidColorBrush(Color.Parse("#111111")) });
        disc.Children.Add(new Border { Width = DiscSize - 22, Height = DiscSize - 22, CornerRadius = new CornerRadius(DiscSize), ClipToBounds = true, Child = discArt, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        discArt.Width = discArt.Height = DiscSize - 22; discArt.Clip = null;
        disc.Children.Add(new Ellipse { Width = DiscSize, Height = DiscSize, Stroke = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), StrokeThickness = 1 });
        disc.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(Color.Parse("#111111")), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        disc.IsVisible = false;
        Box.Child = new Panel { Children = { bg, disc, fg } };
        // one turn every 6 seconds while playing; stops where it is when paused (and when the window's minimised)
        new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => {
            if (!playing || !disc.IsVisible || !Box.IsVisible || W.WindowState == WindowState.Minimized || (!W.IsActive && Fx.SlowWhenUnfocused)) return; // (still while Rhyolite is in the background)
            spin.Angle = (spin.Angle + 360.0 / (6000 / 33.0)) % 360;
        }).Start();
        Box.ClipToBounds = true; Box.Margin = new Thickness(6, 6, 6, 0); Box.IsVisible = false;
        DrawPlay();
        // (every 1.5 s while you're using Rhyolite, every 5 s when it's in the background, not at all when minimised)
        new DispatcherTimer(TimeSpan.FromMilliseconds(1500), DispatcherPriority.Background, (t, _) => {
            ((DispatcherTimer)t!).Interval = TimeSpan.FromMilliseconds(W.IsActive ? 1500 : 5000);
            if (W.WindowState != WindowState.Minimized) Poll();
        }).Start();
        // smooth per-second movement of the bar between the slower polls above, while actually playing
        new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick()).Start();
        Poll();
        return Box;
    }
    /// folded down to just the song (Data: musicSmall)
    static bool Folded { get => Data.Options.Bool("musicSmall"); set { Data.Options["musicSmall"] = value; Data.Save(); } }
    /// Settings > Music player: off = never shown
    public static bool Enabled { get => !Data.Options.Bool("musicOff"); set { Data.Options["musicOff"] = !value; Data.Save(); if (!value) Box.IsVisible = false; else Poll(); } }
    static StackPanel? more;
    static void ApplySmall() {
        bool s = Folded;
        if (more != null) more.IsVisible = !s;
        disc.Opacity = s ? 0 : 1; // (the record is too big for the small player)
        artBox.Width = artBox.Height = s ? 34 : 42;
    }
    static Border? shuffleBtn, repeatBtn; static int shuffle = -1, repeat = -1; static DateTime holdModes;
    static readonly IBrush green = new SolidColorBrush(Color.Parse("#1ed760"));
    static Border Mode(string icon, string tip, Action click) {
        var b = new Border { Width = 30, Height = 34, Background = Brushes.Transparent, IsVisible = false };
        b.Click(click); ToolTip.SetTip(b, tip);
        return b;
    }
    static void DrawModes() {
        void Draw(Border? b, string icon, bool on, string tip) {
            if (b == null) return;
            var i = on ? Icons.Make(icon, 17, brush: green) : Icons.Make(icon, 17, "Font"); i.HorizontalAlignment = HorizontalAlignment.Center;
            i.Opacity = on ? 1 : .55;
            var dot = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = green, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0), Opacity = on ? 1 : 0 };
            b.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { i, dot } };
            ToolTip.SetTip(b, tip);
        }
        if (shuffleBtn != null) shuffleBtn.IsVisible = shuffle >= 0;
        if (repeatBtn != null) repeatBtn.IsVisible = repeat >= 0;
        Draw(shuffleBtn, "shuffle", shuffle == 1, shuffle == 1 ? "Shuffle: on" : "Shuffle: off");
        Draw(repeatBtn, repeat == 1 ? "repeat-1" : "repeat", repeat > 0, repeat switch { 1 => "Repeat: this song (click to turn off)", 2 => "Repeat: on (click again for this song)", _ => "Repeat: off" });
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
    /// where the song is now (seconds; -1 when the app doesn't say)
    public static double Position => duration <= 0 ? -1 : Math.Min(duration, lastKnownPos + (playing ? (DateTime.UtcNow - lastKnownAt).TotalSeconds : 0));
    static void Tick() {
        Lyrics.Tick(Position);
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
        if (!Enabled) { Box.IsVisible = false; return; }
        if (polling || W.WindowState == WindowState.Minimized) return;
        polling = true;
        try {
            var now = await Media.Get();
            Box.IsVisible = now != null;
            if (now == null) return;
            if (title.Text != now.Title) { lastKnownPos = Math.Max(0, now.Position); lastKnownAt = DateTime.UtcNow; }
            title.Text = now.Title; sub.Text = string.Join(" · ", new[] { now.Artist, now.App }.Where(x => x != ""));
            ToolTip.SetTip(Box, now.Title + (now.Artist != "" ? "\n" + now.Artist : "") + "\n" + now.App);
            playing = now.Playing; DrawPlay();
            if (DateTime.UtcNow > holdModes) { shuffle = now.Shuffle; repeat = now.Repeat; DrawModes(); }
            // an ad (Spotify Free): close Spotify, open it again and carry on, if that's turned on
            if (now.Ad && Data.Options.Bool("spotifyAdRestart")) { _ = Media.RestartSpotify(); W.Toast("Ad on Spotify: restarting it"); }
            if (volRow != null) volRow.IsVisible = now.Volume >= 0;
            if (now.Volume >= 0 && !dragging && DateTime.UtcNow > holdVolume) vol.Value = now.Volume;
            duration = now.Duration;
            if (posRow != null) posRow.IsVisible = now.Duration > 0 && now.Position >= 0;
            if (now.Duration > 0 && now.Position >= 0) {
                pos.Maximum = now.Duration;
                // the bar counts on by itself between readings; a reading only resets it when it's really
                // somewhere else (a seek, a new song), not for the small back-and-forth of each reading
                double predicted = lastKnownPos + (playing ? (DateTime.UtcNow - lastKnownAt).TotalSeconds : 0);
                if (!playing || Math.Abs(now.Position - predicted) > 2) { lastKnownPos = now.Position; lastKnownAt = DateTime.UtcNow; }
                if (!dragPos && DateTime.UtcNow > holdPos) { var p = Math.Min(now.Duration, lastKnownPos + (playing ? (DateTime.UtcNow - lastKnownAt).TotalSeconds : 0)); pos.Value = p; UpdateTimeLabels(p); }
            }
            if (now.ArtKey != shownArt) {
                shownArt = now.ArtKey;
                // the last song's cover (and its blurred copy) are let go of once nothing draws them any more
                var oldArt = art.Source as Bitmap; var oldBlur = (bg.Background as ImageBrush)?.Source as Bitmap;
                try { art.Source = now.Art != null ? new Bitmap(new MemoryStream(now.Art)) : null; } catch { art.Source = null; }
                bg.Background = art.Source is Bitmap b ? new ImageBrush(Blur(b)) { Stretch = Stretch.UniformToFill } : null;
                discArt.Source = art.Source; disc.IsVisible = art.Source != null;
                Lyrics.SongChanged(now);
                DispatcherTimer.RunOnce(() => { try { oldArt?.Dispose(); oldBlur?.Dispose(); } catch { } }, TimeSpan.FromSeconds(3));
            }
        } finally { polling = false; }
    }
}
