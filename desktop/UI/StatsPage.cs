using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Stats tab: time in game, kicks / rejoins / crashes, per-account numbers, leaderstats progress, CPU / RAM /
/// temperature over the last day, the kick history, and the Discord webhook + daily summary settings.
public static class StatsPage {
    static MainWindow W => MainWindow.I!;
    static Panel? host;
    static string range = "7";
    static bool hooked;
    static DateTime drawnAt;

    public static string Activity() => "Looking at stats";

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            // redrawn with new numbers at most once a minute (never while typing in it)
            History.Changed += () => Dispatcher.UIThread.Post(() => {
                if (host?.GetVisualRoot() == null || DateTime.UtcNow - drawnAt < TimeSpan.FromSeconds(55)) return;
                if (TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement() is TextBox) return;
                Draw();
            });
        }
        Draw();
        return host;
    }

    static Control Head(string t, string sub = "") {
        var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8;
        var c = sub == "" ? (Control)x : U.V(1, x, U.T(sub, 11, .45, wrap: true));
        c.Margin = new Thickness(2, 14, 0, 4); return c;
    }
    static Border Card(params Control[] rows) {
        var col = new StackPanel { Spacing = 0 };
        for (int i = 0; i < rows.Length; i++) { if (i > 0) col.Children.Add(U.Line().Margin(0, 8, 0, 8)); col.Children.Add(rows[i]); }
        return U.Box(col, "Main", "Out", 12, 14);
    }
    static Control Row(string title, string sub, Control? input) {
        var t = sub != "" ? U.V(1, U.T(title, 13), U.T(sub, 11, .5, wrap: true)) : (Control)U.T(title, 13);
        return input == null ? t : U.Row(12, t.Star(), input);
    }
    static Control Switch(string title, string sub, bool on, Action<bool> set) {
        var sw = new SwitchView { On = on };
        var r = new Border { Child = Row(title, sub, sw), Background = Brushes.Transparent };
        return r.Click(() => { sw.On = !sw.On; set(sw.On); });
    }
    static IBrush Acc => (Application.Current!.FindResource("Acc") as IBrush) ?? Brushes.IndianRed;
    static IBrush Out => (Application.Current!.FindResource("Out") as IBrush) ?? Brushes.Gray;

    static void Draw() {
        if (host == null) return;
        drawnAt = DateTime.UtcNow;
        var keep = host.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        host.Children.Clear();
        int days = range == "1" ? 1 : range == "7" ? 7 : 30;
        var page = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 20) };
        var seg = Launched.Seg(new() { ("1", "Today", ""), ("7", "7 days", ""), ("30", "30 days", "") }, range, v => { range = v; Draw(); });
        page.Children.Add(U.Row(10, U.V(2, U.T("Stats", 20, bold: true), U.T("What your Robloxes got up to: time in game, kicks, crashes and progress.", 12, .55, wrap: true)).Star(), seg));

        var perDay = History.Days(days);
        var ev = History.Events(days);
        var users = perDay.SelectMany(d => d.users.Keys).Union(ev.Select(e => e.User)).Distinct().ToList();
        int game = perDay.Sum(d => d.users.Values.Sum(x => x.Game));
        int kicks = ev.Count(e => e.Kind == "kick"), rejoins = ev.Count(e => e.Kind == "rejoin"), crashes = ev.Count(e => e.Kind is "crash" or "frozen");
        var backs = ev.Where(e => e.BackAfter >= 0).Select(e => e.BackAfter).ToList();

        // the headline numbers
        var tiles = new UniformGrid { Columns = 4 };
        void Tile(string label, string value, string sub) {
            var b = U.Box(U.V(2, U.T(label, 11, .55), U.T(value, 22, bold: true), U.T(sub, 11, .45)), "Main", "Out", 12, 14);
            b.Margin = new Thickness(0, 0, tiles.Children.Count < 3 ? 8 : 0, 0); tiles.Children.Add(b);
        }
        Tile("Time in game", History.Hours(game), $"{users.Count} account{(users.Count == 1 ? "" : "s")}");
        Tile("Kicks", kicks.ToString(), backs.Count > 0 ? $"back in {Secs((int)backs.Average())} avg" : "");
        Tile("Rejoins", rejoins.ToString(), "by Recover");
        Tile("Crashes / freezes", crashes.ToString(), "");
        page.Children.Add(tiles);

        // time in game per day
        if (days > 1) {
            page.Children.Add(Head("Time in game per day"));
            page.Children.Add(U.Box(Bars(perDay.Select(d => (d.day.ToString(days > 7 ? "d/M" : "ddd"), d.users.Values.Sum(x => x.Game) / 60.0, d.day.ToString("dddd d MMM") + ": " + History.Hours(d.users.Values.Sum(x => x.Game)))).ToList(), "h"), "Main", "Out", 12, 14));
        }

        // per account
        page.Children.Add(Head("Accounts"));
        if (users.Count == 0) page.Children.Add(Card(U.T("Nothing yet: numbers start coming in once a Roblox has been running for a minute.", 12, .6, wrap: true)));
        else {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,*,*,*,*,2*") };
            void Cell(int r, int c, string text, double op = 1, bool bold = false) { var t = U.T(text, 12, op, bold); t.Margin = new Thickness(0, 4); t.TextTrimming = TextTrimming.CharacterEllipsis; Grid.SetRow(t, r); Grid.SetColumn(t, c); grid.Children.Add(t); }
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            string[] heads = { "Account", "In game", "Running", "Kicks", "Crashes", "Progress" };
            for (int c = 0; c < heads.Length; c++) Cell(0, c, heads[c], .5, true);
            int row = 1;
            foreach (var u in users.OrderByDescending(u => perDay.Sum(d => d.users.GetValueOrDefault(u)?.Game ?? 0))) {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                int g = perDay.Sum(d => d.users.GetValueOrDefault(u)?.Game ?? 0), run = perDay.Sum(d => d.users.GetValueOrDefault(u)?.Run ?? 0);
                var gains = History.Gains(u, days).Where(x => x.change != 0).Take(2).Select(x => $"{x.stat} {(x.change > 0 ? "+" : "")}{History.Short(x.change)}");
                Cell(row, 0, History.Name(u)); Cell(row, 1, History.Hours(g)); Cell(row, 2, History.Hours(run), .7);
                Cell(row, 3, ev.Count(e => e.User == u && e.Kind == "kick").ToString(), .8); Cell(row, 4, ev.Count(e => e.User == u && e.Kind is "crash" or "frozen").ToString(), .8);
                Cell(row, 5, string.Join(", ", gains) is { Length: > 0 } gs ? gs : "–", .8);
                row++;
            }
            page.Children.Add(U.Box(grid, "Main", "Out", 12, 14));
        }

        // progress
        page.Children.Add(Head("Progress", "Leaderstats (coins, level…) read through the bridge every 5 minutes, for accounts with the bridge running"));
        var prog = History.Progress();
        var progRows = new List<Control> { Switch("Track progress", "Reads each linked Roblox's leaderstats every 5 minutes (runs a tiny read-only script through the bridge)", History.TrackProgress, on => { History.TrackProgress = on; Draw(); }) };
        long cut = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeMilliseconds();
        foreach (var (u, stats) in prog) {
            foreach (var (stat, pts) in stats) {
                var inRange = pts.Where(p => p.T >= cut).ToList();
                if (inRange.Count < 2) continue;
                var change = inRange[^1].V - inRange[0].V;
                var title = U.V(1, U.T($"{History.Name(u)} · {stat}", 13), U.T($"{History.Short(inRange[^1].V)} now · {(change >= 0 ? "+" : "")}{History.Short(change)} in {(days == 1 ? "the last day" : $"{days} days")}", 11, .55));
                progRows.Add(U.Row(12, title.Star(), Line(inRange.Select(p => (p.T, p.V)).ToList(), v => History.Short(v), 260, 44)));
            }
        }
        if (progRows.Count == 1 && History.TrackProgress) progRows.Add(U.T("Nothing read yet: it needs the bridge running in a Roblox that's in a game with leaderstats.", 12, .55, wrap: true));
        page.Children.Add(Card(progRows.ToArray()));

        // resources (the last 24 hours): one measure per chart
        page.Children.Add(Head("Computer, last 24 hours", "All Robloxes together, every minute"));
        var samples = History.Samples();
        var byMinute = samples.Values.SelectMany(x => x).GroupBy(x => x.T / 60000).OrderBy(g => g.Key).Select(g => (t: g.Key * 60000, cpu: (double)g.Sum(x => x.Cpu), ram: g.Sum(x => x.RamMb) / 1024.0)).ToList();
        if (byMinute.Count < 2) page.Children.Add(Card(U.T("Charts show up after a few minutes of Robloxes running.", 12, .6)));
        else {
            var res = new List<Control> {
                U.V(4, U.T("CPU used by Roblox (% of the computer)", 12, .7), Line(byMinute.Select(x => (x.t, x.cpu)).ToList(), v => v.ToString("0") + "%", 0, 110, fromZero: true)),
                U.V(4, U.T("RAM used by Roblox (GB)", 12, .7), Line(byMinute.Select(x => (x.t, x.ram)).ToList(), v => v.ToString("0.0") + " GB", 0, 110)),
            };
            var temps = History.Temps();
            if (temps.Count >= 2) res.Add(U.V(4, U.T("CPU temperature (°C)", 12, .7), Line(temps.Select(x => (x.T, x.V)).ToList(), v => v.ToString("0") + "°C", 0, 110)));
            // the heaviest accounts (their average over the day)
            var heavy = samples.Where(kv => kv.Value.Count > 0).Select(kv => (u: kv.Key, cpu: kv.Value.Average(x => x.Cpu), ram: kv.Value.Average(x => x.RamMb))).OrderByDescending(x => x.cpu + x.ram / 200).Take(5).ToList();
            if (heavy.Count > 0) res.Add(U.V(4, new Control[] { U.T("Heaviest accounts (average)", 12, .7) }.Concat(heavy.Select(h => (Control)U.Row(8, U.T(History.Name(h.u), 12).Star(), U.T($"{h.cpu:0.#}% CPU", 12, .7), U.T($"{h.ram / 1024:0.0} GB RAM", 12, .7)))).ToArray()));
            page.Children.Add(Card(res.ToArray()));
        }

        // kick history
        page.Children.Add(Head("Kick and crash history"));
        var shown = ev.Take(40).ToList();
        if (shown.Count == 0) page.Children.Add(Card(U.T(days == 1 ? "No kicks or crashes today." : $"No kicks or crashes in the last {days} days.", 12, .6)));
        else page.Children.Add(Card(shown.Select(e => {
            var icon = Icons.Make(e.Kind switch { "kick" => "log-out", "rejoin" => "refresh-cw", _ => "triangle-alert" }, 14, "Font"); icon.Opacity = .6;
            var what = e.Kind switch { "kick" => "Kicked", "rejoin" => "Rejoined", "crash" => "Crashed", "frozen" => "Froze", _ => e.Kind };
            var sub = e.Why + (e.BackAfter >= 0 ? $" · back in {Secs(e.BackAfter)}" : "");
            var when = DateTimeOffset.FromUnixTimeMilliseconds(e.At).ToLocalTime();
            return (Control)U.Row(10, icon, U.V(1, U.T($"{what} · {e.Name}", 13), U.T(sub, 11, .55, wrap: true)).Star(), U.T(when.ToString(when.Date == DateTime.Today ? "HH:mm" : "ddd HH:mm"), 11, .45));
        }).ToArray()));

        // alerts & the daily summary
        page.Children.Add(Head("Discord alerts and daily summary"));
        page.Children.Add(AlertSettings());

        var sv = U.Scroll(page);
        host.Children.Add(sv);
        if (keep is { } k) Dispatcher.UIThread.Post(() => sv.Offset = k, DispatcherPriority.Loaded);
    }

    static string Secs(int s) => s >= 3600 ? $"{s / 3600} h {s % 3600 / 60} min" : s >= 60 ? $"{s / 60} min {s % 60} s" : $"{s} s";

    static Control AlertSettings() {
        var url = new TextBox { Text = Webhook.Url, Watermark = "https://discord.com/api/webhooks/…", Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, PasswordChar = Webhook.Url != "" ? '•' : '\0' };
        url.GotFocus += (_, _) => url.PasswordChar = '\0';
        url.LostFocus += (_, _) => {
            var v = (url.Text ?? "").Trim();
            if (v != "" && !Webhook.Valid(v)) { W.Toast("That isn't a Discord webhook link"); return; }
            if (v != Webhook.Url) { Webhook.Url = v; W.Toast(v == "" ? "Webhook removed" : "Webhook saved"); }
            if (v != "") url.PasswordChar = '•';
        };
        var test = U.Btn("Send a test", async () => {
            var v = (url.Text ?? "").Trim(); if (v != Webhook.Url && Webhook.Valid(v)) Webhook.Url = v;
            var err = await Webhook.Send("Test from Rhyolite", "Alerts will show up here.", "other", force: true);
            W.Toast(err == null ? "Sent: check the channel" : "Didn't send: " + err);
        }, height: 32);
        var rows = new List<Control> {
            Row("Discord webhook", "Posts alerts to a channel in your server. In Discord: Server Settings > Integrations > Webhooks > New Webhook > Copy Webhook URL, then paste it here (kept on this computer only)", null),
            U.Row(8, url.Star(), test),
        };
        foreach (var (id, label, sub) in Webhook.Kinds) rows.Add(Switch(label, sub, Webhook.Wants(id), on => Webhook.Set(id, on)));
        var at = new TextBox { Text = History.SummaryAt, Width = 80, Height = 32, MinHeight = 32, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        at.TextChanged += (_, _) => { if (TimeSpan.TryParse(at.Text, out var t) && t < TimeSpan.FromDays(1)) History.SummaryAt = t.ToString(@"hh\:mm"); };
        rows.Add(Switch("Send a daily summary", "Each day: time in game, kicks, crashes and progress per account, to your linked Telegram chats and the webhook", History.Summary, on => History.Summary = on));
        rows.Add(Row("Send it at", "24-hour time, this computer's clock (Rhyolite has to be open)", U.H(8, at, U.Btn("Send now", async () => { await History.SendSummary(); W.Toast("Summary sent"); }, height: 32))));
        return Card(rows.ToArray());
    }

    /* ---------- charts ---------- */
    /// a bar per item (one measure, the theme's accent colour, rounded tops, a tooltip each)
    static Control Bars(List<(string label, double value, string tip)> items, string unit) {
        double max = Math.Max(items.Count == 0 ? 1 : items.Max(i => i.value), .1);
        const double H = 120;
        var grid = new Grid { Height = H + 22 };
        for (int i = 0; i < items.Count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        // recessive guide lines: top and middle
        foreach (var f in new[] { 0.0, .5 }) {
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, H * f, 0, 0), Opacity = .35 }; line.Bg("Out");
            Grid.SetColumnSpan(line, Math.Max(1, items.Count)); grid.Children.Add(line);
            var lab = U.T((max * (1 - f)).ToString(max < 10 ? "0.#" : "0") + " " + unit, 10, .4); lab.VerticalAlignment = VerticalAlignment.Top; lab.Margin = new Thickness(2, H * f + 2, 0, 0);
            Grid.SetColumnSpan(lab, Math.Max(1, items.Count)); grid.Children.Add(lab);
        }
        for (int i = 0; i < items.Count; i++) {
            var (label, value, tip) = items[i];
            var col = new Grid { Background = Brushes.Transparent, Margin = new Thickness(2, 0) };
            var h = value <= 0 ? 0 : Math.Max(3, H * value / max);
            var bar = new Border { Height = h, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(4, 4, 0, 0), Margin = new Thickness(0, 0, 0, 22), MaxWidth = 34, Background = Acc };
            var name = U.T(label, 10, .5); name.HorizontalAlignment = HorizontalAlignment.Center; name.VerticalAlignment = VerticalAlignment.Bottom;
            col.Children.Add(bar); col.Children.Add(name);
            ToolTip.SetTip(col, tip); // the whole column answers hover, not just the bar
            col.PointerEntered += (_, _) => bar.Opacity = .8; col.PointerExited += (_, _) => bar.Opacity = 1;
            Grid.SetColumn(col, i); grid.Children.Add(col);
        }
        return grid;
    }

    /// a line over time (one measure), with a crosshair + value on hover
    static Control Line(List<(long t, double v)> pts, Func<double, string> fmt, double width, double height, bool fromZero = false) {
        var canvas = new Canvas { Height = height, Background = Brushes.Transparent, ClipToBounds = true };
        if (width > 0) canvas.Width = width;
        var poly = new Polyline { StrokeThickness = 2, Stroke = Acc, StrokeJoin = PenLineJoin.Round };
        var cross = new Line { Stroke = Out, StrokeThickness = 1, IsVisible = false };
        var dot = new Ellipse { Width = 8, Height = 8, Fill = Acc, IsVisible = false };
        var tip = U.Box(U.T("", 11), "BgSolid", "Out", 6, 4); tip.IsVisible = false; tip.IsHitTestVisible = false;
        canvas.Children.Add(poly); canvas.Children.Add(cross); canvas.Children.Add(dot); canvas.Children.Add(tip);
        // a share (CPU %) starts at zero; amounts that never get near zero (RAM, temperature, coins) use their own range
        double min = pts.Min(p => p.v), max = pts.Max(p => p.v);
        double lo = fromZero ? Math.Min(0, min) : min - (max - min) * .1, hi = Math.Max(max + (fromZero ? 0 : (max - min) * .1), lo + 1e-9);
        long t0 = pts[0].t, t1 = Math.Max(pts[^1].t, t0 + 1);
        Point P(int i, double w) => new((pts[i].t - t0) / (double)(t1 - t0) * (w - 4) + 2, height - 3 - (pts[i].v - lo) / (hi - lo) * (height - 8));
        void Layout(double w) { if (w <= 0) return; poly.Points = Enumerable.Range(0, pts.Count).Select(i => P(i, w)).ToList(); }
        canvas.SizeChanged += (_, e) => Layout(e.NewSize.Width);
        if (width > 0) Layout(width);
        canvas.PointerMoved += (_, e) => {
            var w = canvas.Bounds.Width; var x = e.GetPosition(canvas).X;
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < pts.Count; i++) { var d = Math.Abs(P(i, w).X - x); if (d < bd) { bd = d; best = i; } }
            var p = P(best, w);
            cross.StartPoint = new Point(p.X, 0); cross.EndPoint = new Point(p.X, height); cross.IsVisible = true;
            Canvas.SetLeft(dot, p.X - 4); Canvas.SetTop(dot, p.Y - 4); dot.IsVisible = true;
            ((TextBlock)tip.Child!).Text = fmt(pts[best].v) + " · " + DateTimeOffset.FromUnixTimeMilliseconds(pts[best].t).ToLocalTime().ToString("ddd HH:mm");
            tip.IsVisible = true; tip.Measure(Size.Infinity);
            Canvas.SetLeft(tip, Math.Clamp(p.X + 8, 0, Math.Max(0, w - tip.DesiredSize.Width))); Canvas.SetTop(tip, 0);
        };
        canvas.PointerExited += (_, _) => { cross.IsVisible = dot.IsVisible = tip.IsVisible = false; };
        // the range, quietly, under it
        var axis = U.Row(0, U.T(fmt(lo) + " – " + fmt(hi), 10, .4).Star(), U.T(DateTimeOffset.FromUnixTimeMilliseconds(t0).ToLocalTime().ToString("HH:mm") + " → " + DateTimeOffset.FromUnixTimeMilliseconds(t1).ToLocalTime().ToString("HH:mm"), 10, .4));
        return U.V(2, canvas, axis);
    }
}
