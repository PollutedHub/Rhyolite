using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// the song's lyrics under the music card (from LRCLIB), following along with the song; a toggle on the card
public static class Lyrics {
    static bool On => Prefs.Get("lyrics", "0") == "1";
    public static readonly StackPanel View = new() { Spacing = 3, Margin = new Thickness(2, 10, 2, 2), IsVisible = false };
    static readonly TextBlock prev = Line(11, .4), cur = Line(13, 1, true), next = Line(11, .45);
    static readonly TextBlock note = Line(11, .5);
    static List<(double t, string text)> lines = new();
    static string plain = "", key = "";
    static int token, shownIndex = -2;
    static Border? btn;

    static TextBlock Line(double size, double op, bool bold = false) {
        var t = U.T("", size, op, bold: bold, wrap: true); t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Stretch;
        t.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) } };
        return t;
    }

    public static Control Button() {
        btn = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        Draw();
        btn.PointerEntered += (_, _) => btn.Bg("MainHalf"); btn.PointerExited += (_, _) => btn.Background = Brushes.Transparent;
        btn.Click(() => { Prefs.Set("lyrics", On ? "0" : "1"); Draw(); if (On && key != "" && lines.Count == 0 && plain == "") Fetch(lastSong); Show(); });
        if (View.Children.Count == 0) { View.Children.Add(prev); View.Children.Add(cur); View.Children.Add(next); View.Children.Add(note); }
        return btn;
    }
    static void Draw() {
        if (btn == null) return;
        var i = Icons.Make("mic-vocal", 15, On ? "Acc" : "Font"); i.HorizontalAlignment = HorizontalAlignment.Center; i.Opacity = On ? 1 : .6;
        btn.Child = i; ToolTip.SetTip(btn, On ? "Hide lyrics" : "Show lyrics under the card");
    }

    static Media.Now? lastSong;
    /// a new song: its lyrics are looked up (only while lyrics are on)
    public static void SongChanged(Media.Now now) {
        var k = now.Artist + "|" + now.Title;
        if (k == key) return;
        key = k; lastSong = now; lines = new(); plain = ""; shownIndex = -2;
        prev.Text = cur.Text = next.Text = ""; note.Text = "";
        if (On) Fetch(now);
        Show();
    }

    static void Fetch(Media.Now? now) {
        if (now == null || now.Title == "") return;
        int me = ++token;
        note.Text = "Finding lyrics…";
        Task.Run(async () => {
            List<(double, string)> got = new(); string pl = "";
            try {
                var artist = Regex.Replace(now.Artist, @"\s*(,|&| feat\.? | ft\.? ).*$", "", RegexOptions.IgnoreCase);
                var title = Regex.Replace(now.Title, @"\s*[\(\[](feat|ft|with|prod)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase).Trim();
                var url = $"https://lrclib.net/api/get?artist_name={Uri.EscapeDataString(artist)}&track_name={Uri.EscapeDataString(title)}";
                if (now.Duration > 0) url += "&duration=" + Math.Round(now.Duration);
                JsonObject? o = null;
                using (var req = new HttpRequestMessage(HttpMethod.Get, url)) {
                    req.Headers.TryAddWithoutValidation("User-Agent", "Rhyolite (https://github.com/PollutedHub/Rhyolite)");
                    using var res = await RobloxWeb.Http.SendAsync(req);
                    if (res.IsSuccessStatusCode) o = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject;
                }
                if (o == null) {
                    using var req = new HttpRequestMessage(HttpMethod.Get, $"https://lrclib.net/api/search?q={Uri.EscapeDataString(artist + " " + title)}");
                    req.Headers.TryAddWithoutValidation("User-Agent", "Rhyolite (https://github.com/PollutedHub/Rhyolite)");
                    using var res = await RobloxWeb.Http.SendAsync(req);
                    if (res.IsSuccessStatusCode && JsonNode.Parse(await res.Content.ReadAsStringAsync()) is JsonArray arr) o = arr.OfType<JsonObject>().FirstOrDefault(x => x.Str("syncedLyrics") != "") ?? arr.OfType<JsonObject>().FirstOrDefault();
                }
                if (o != null) {
                    foreach (var raw in o.Str("syncedLyrics").Split('\n')) {
                        var m = Regex.Match(raw, @"^\[(\d+):(\d+(?:\.\d+)?)\]\s*(.*)$");
                        if (m.Success) got.Add((int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups[3].Value.Trim()));
                    }
                    pl = o.Str("plainLyrics");
                }
            } catch { }
            Dispatcher.UIThread.Post(() => {
                if (me != token) return;
                lines = got; plain = pl; shownIndex = -2;
                note.Text = got.Count > 0 ? "" : pl != "" ? "These lyrics don't follow along" : "No lyrics found for this song";
                if (got.Count == 0 && pl != "") { cur.Text = string.Join("\n", pl.Split('\n').Take(4)); }
                Show();
            });
        });
    }

    static void Show() => View.IsVisible = On && key != "";

    /// moves the lines along with the song
    public static void Tick(double position) {
        if (!View.IsVisible || lines.Count == 0 || position < 0) return;
        int i = -1;
        for (int k = 0; k < lines.Count; k++) { if (lines[k].t <= position + 0.25) i = k; else break; }
        if (i == shownIndex) return;
        shownIndex = i;
        string At(int k) => k >= 0 && k < lines.Count ? (lines[k].text == "" ? "♪" : lines[k].text) : "";
        prev.Text = At(i - 1); cur.Text = i < 0 ? "♪" : At(i); next.Text = At(i + 1);
        cur.Opacity = 0; DispatcherTimer.RunOnce(() => cur.Opacity = 1, TimeSpan.FromMilliseconds(30));
    }
}
