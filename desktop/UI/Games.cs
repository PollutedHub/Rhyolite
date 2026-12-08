using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Games (its own tab, under Accounts): search Roblox, sort by players or likes, filter by genre, a game's page
/// (launch it, or set it as the game for all accounts / a group of accounts), plus the launching screen.
public static class Games {
    static MainWindow W => MainWindow.I!;
    static List<GameInfo>? games; static string? gamesError; static string query = "";
    static GameInfo? view; static bool viewLoading;
    static string sort = Prefs.Get("gamesSort", "relevance"), genre = "";
    static Panel? host;

    public static string? Viewing => view?.Name;
    public static long? ViewingPlace => view?.PlaceId;
    /// back from a game's page to the list (false: nothing to go back from)
    public static bool Back() { if (MainWindow.I?.S.View != "games" || (view == null && !viewLoading)) return false; view = null; viewLoading = false; Redraw(); return true; }
    public static string FmtNum(long n) => n >= 1_000_000 ? $"{n / 1e6:0.0}M" : n >= 1000 ? $"{n / 1e3:0.0}K" : n.ToString();
    static string Like(GameInfo g) => g.Up + g.Down > 0 ? Math.Round(g.Up * 100.0 / (g.Up + g.Down)) + "%" : "—";
    static double LikeRatio(GameInfo g) => g.Up + g.Down > 0 ? g.Up / (double)(g.Up + g.Down) : 0;

    public static Control Render() { host = new Panel(); Redraw(); if (games == null && view == null && !viewLoading) Run(); return host; }
    static ScrollViewer? listScroll; static double keepY;
    static void Redraw() {
        if (host == null) return;
        if (listScroll != null && view == null) keepY = listScroll.Offset.Y; // (the list stays where it was scrolled to)
        host.Children.Clear();
        host.Children.Add(view != null || viewLoading ? U.Scroll(Details()) : List());
    }

    // more games load by themselves as you scroll near the bottom (and while the page isn't full yet)
    static string next = ""; static bool loadingMore; static int runToken;
    static void Run() {
        games = null; gamesError = null; next = ""; loadingMore = false; keepY = 0; Redraw();
        Fetch(true);
    }
    static void Fetch(bool fresh) {
        var q = query; var tok = fresh ? "" : next; int me = fresh ? ++runToken : runToken;
        if (!fresh) { if (loadingMore || next == "") return; loadingMore = true; }
        Task.Run(async () => {
            List<GameInfo> r; string nx = ""; string? err = null;
            try {
                (r, nx) = await Launch.SearchPage(q, tok);
                // genres (and creators) for the filter, for the ones that came without
                try {
                    var need = r.Where(g => g.Genre == "" || g.Creator == "").Select(x => x.UniverseId).ToList();
                    if (need.Count > 0) {
                        var more = await RobloxWeb.GameDetails(need);
                        foreach (var g in r) if (more.TryGetValue(g.UniverseId, out var d)) { if (g.Genre == "") g.Genre = d.Genre; if (g.Creator == "") g.Creator = d.Creator; if (g.Playing == 0) g.Playing = d.Playing; }
                    }
                } catch { }
            } catch { r = new(); err = fresh ? "Couldn't reach Roblox. Search, or paste a place ID or game link." : null; }
            Dispatcher.UIThread.Post(() => {
                if (me != runToken) return;
                loadingMore = false; next = nx;
                if (fresh) { games = r; gamesError = err; genre = ""; }
                else if (games != null) { var seen = games.Select(g => g.UniverseId).ToHashSet(); games.AddRange(r.Where(g => seen.Add(g.UniverseId))); }
                if (host?.GetVisualRoot() != null) Redraw();
            });
        });
    }
    static void NearBottom(ScrollViewer sv) {
        if (games == null || loadingMore || next == "" || view != null) return;
        if (sv.Offset.Y + sv.Viewport.Height > sv.Extent.Height - 600) Fetch(false);
    }

    static Control List() {
        var input = new TextBox { Watermark = "Search games, or paste a place ID / roblox.com link", Text = query, Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10) };
        input.TextChanged += (_, _) => query = input.Text ?? "";
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Run(); };
        var go = U.Btn("Search", Run, primary: true, height: 36); go.MinWidth = 100;
        var bar = U.Row(10, input.Star(), go);
        // sort and genre
        var sortSeg = Launched.Seg([("relevance", "Best match", "Roblox's own order"), ("ccu", "Most playing", "Highest number of players right now"), ("liked", "Most liked", "Highest like rating")], sort, v => { sort = v; Prefs.Set("gamesSort", v); Redraw(); });
        var genres = games?.Select(g => g.Genre).Where(x => x != "").Distinct().OrderBy(x => x).ToList() ?? new();
        var genreText = U.T(genre == "" ? "All genres" : genre, 12);
        var genreChip = U.Box(U.H(6, Icons.Make("layers", 14, "Acc"), genreText, Icons.Make("chevron-down", 14, "Font")), "Main", "Out", 8); genreChip.Padding = new Thickness(10, 0); genreChip.Height = 28; genreChip.Hover();
        genreChip.Click(() => Menu.Show(genreChip, new[] { "All genres" }.Concat(genres).ToList(), new[] { genre == "" ? "All genres" : genre }, pick => { genre = pick == "All genres" ? "" : pick; Redraw(); return null; })).Tip("Only games of one genre");
        var filters = U.H(10, sortSeg, genreChip);
        var grid = new CardGrid(170, 12);
        if (games == null) grid.Children.Add(U.T("Loading...", 13, .5));
        else {
            IEnumerable<GameInfo> shown = games.Where(g => genre == "" || g.Genre == genre);
            shown = sort switch { "ccu" => shown.OrderByDescending(g => g.Playing), "liked" => shown.OrderByDescending(LikeRatio).ThenByDescending(g => g.Up), _ => shown };
            var list = shown.ToList();
            if (list.Count == 0) grid.Children.Add(U.T(gamesError ?? (genre != "" ? "No " + genre + " games in these results." : "No games found."), 13, .5, wrap: true));
            foreach (var g in list) grid.Children.Add(Card(g));
        }
        var page = U.V(14, U.T("Games", 20, bold: true), bar, filters, grid);
        if (loadingMore) page.Children.Add(U.T("Loading more games…", 12, .5));
        page.Margin = new Thickness(0, 0, 8, 20);
        var sv = U.Scroll(page); listScroll = sv;
        var y = keepY;
        sv.ScrollChanged += (_, _) => NearBottom(sv);
        // put it back where it was, then fill the page if it isn't full yet
        Dispatcher.UIThread.Post(() => { if (y > 0) sv.Offset = new Vector(0, y); NearBottom(sv); }, DispatcherPriority.Loaded);
        return sv;
    }

    static Control Card(GameInfo g) {
        var img = Launched.RemoteImage(g.Icon != "" ? RobloxWeb.Image(g.Icon) : Task.FromResult<byte[]?>(null), 160, 10);
        img.Width = double.NaN; img.Height = double.NaN; img.Stretch = Stretch.UniformToFill;
        var pic = new Border { Child = img, Height = 150, CornerRadius = new CornerRadius(10), ClipToBounds = true };
        img.SizeChanged += (_, _) => img.Clip = null;
        var stats = U.H(12, U.T("👍 " + Like(g), 11, .7), U.T("👤 " + FmtNum(g.Playing), 11, .7));
        var col = U.V(8, pic, U.T(U.Clean(g.Name), 13, bold: true), stats);
        if (g.Genre != "") col.Children.Add(U.T(g.Genre, 11, .45));
        var c = U.Box(col, "Main", "Out", 14, 8).Hover();
        return c.Click(() => Open(g.PlaceId));
    }

    public static void Open(long place) {
        view = null; viewLoading = true;
        if (Settings.IsOpen) Settings.Close();
        if (W.S.View != "games") { W.S.View = "games"; W.RenderAll(); } else Redraw();
        Task.Run(async () => {
            GameInfo g; try { g = await RobloxWeb.GameByPlace(place) ?? new GameInfo { PlaceId = place, Name = "Place " + place }; } catch { g = new GameInfo { PlaceId = place, Name = "Place " + place }; }
            Dispatcher.UIThread.Post(() => { view = g; viewLoading = false; if (host?.GetVisualRoot() != null) Redraw(); });
        });
    }

    static Control Details() {
        var back = U.Btn("← Back", () => { view = null; viewLoading = false; Redraw(); }, height: 32); back.HorizontalAlignment = HorizontalAlignment.Left;
        if (view == null) return U.V(14, back, U.T("Loading...", 13, .5));
        var g = view;
        var img = Launched.RemoteImage(g.Icon != "" ? RobloxWeb.Image(g.Icon) : Task.FromResult<byte[]?>(null), 150, 16);
        var info = U.V(6, U.T(U.Clean(g.Name), 22, bold: true, wrap: true));
        if (g.Creator != "") info.Children.Add(U.T("by " + U.Clean(g.Creator), 13, .6));
        info.Children.Add(U.H(16, U.T("👍 " + Like(g), 13, .8), U.T("👤 " + FmtNum(g.Playing) + " playing", 13, .8), U.T("ID " + g.PlaceId, 13, .8)));
        if (g.Genre != "") info.Children.Add(U.T(g.Genre, 12, .5));
        var top = U.Row(18, img, info.Star());
        // the game the accounts join: for every account, or for one group of them
        Border? use = null;
        use = U.Btn("Use for accounts", () => {
            var opts = new List<string> { "All accounts (the default game)" };
            opts.AddRange(AccountsPage.Groups().Select(x => "Group: " + x));
            Menu.Show(use!, opts, Array.Empty<string>(), pick => {
                var grp = pick.StartsWith("Group: ") ? pick[7..] : "";
                AccountsPage.SetGameFor(grp, g.PlaceId, U.Clean(g.Name), g.Icon);
                W.Toast((grp == "" ? "Accounts" : grp) + " now join " + U.Clean(g.Name));
                return null;
            });
        }, primary: true, height: 38, icon: "users", tip: "Accounts (or one group of them) join this game when launched from Accounts");
        var launch = U.Btn("Launch", () => Start(g.PlaceId, "", "", g), height: 38, icon: "play", tip: "Open it in Roblox as whoever is signed in there");
        var copy = U.Btn("Copy ID", () => { _ = W.Clipboard?.SetTextAsync(g.PlaceId.ToString()); W.Toast("Copied " + g.PlaceId); }, height: 38, icon: "copy");
        var move = U.Btn("Move running here", () => {
            Launched.Bg(Manager.List, l => {
                var run = l.Where(p => p.HasWindow || p.Headless).ToList();
                if (run.Count == 0) { W.Toast("No Roblox is running"); return; }
                foreach (var p in run) GamePick.Move(p.Pid, p.UserId, U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox"), g.PlaceId, U.Clean(g.Name));
            });
        }, height: 38, icon: "move-right", tip: "Every running Roblox joins this game (teleports with the bridge, otherwise starts again here)");
        var acts = U.Row(10, use.Star(), launch, move, copy);
        var page = U.V(14, back, top, acts);
        if (g.Desc != "") page.Children.Add(U.T(U.Clean(g.Desc), 13, .75, wrap: true));
        page.Margin = new Thickness(0, 0, 8, 20);
        return page;
    }

    /* ---------- launching (the screen while Roblox opens) ---------- */
    static int token;
    public static bool Busy; // the launching screen is up (docked Roblox windows step aside)
    public static void Start(long place, string job, string link, GameInfo? info = null) {
        int me = ++token;
        var name = new TextBlock(); var stat = U.T("Opening Roblox...", 13, .8); var time = U.T("0:00", 13, .8);
        var icon = new Image { Width = 110, Height = 110 }; var bg = new Image { Stretch = Stretch.UniformToFill, Opacity = .35 };
        bg.Effect = new BlurEffect { Radius = 60 };
        var logo = U.LogoBitmap;
        icon.Source = logo; bg.Source = logo;
        icon.Clip = new RectangleGeometry(new Rect(0, 0, 110, 110), 24, 24);
        void Info(GameInfo? g) {
            name.Text = U.Clean(g?.Name is { Length: > 0 } n ? n : place != 0 ? "Place " + place : "Roblox");
            if (g?.Icon is { Length: > 0 } url) RobloxWeb.Image(url).ContinueWith(t => { if (t.Result is { } b) Dispatcher.UIThread.Post(() => { var bmp = new Bitmap(new MemoryStream(b)); icon.Source = bmp; bg.Source = bmp; }); });
        }
        name.FontSize = 22; name.FontWeight = FontWeight.Bold; name.HorizontalAlignment = HorizontalAlignment.Center; name.Fg("Font");
        Info(info);
        if ((info == null || info.Icon == "") && place != 0) Task.Run(async () => { try { var g = await RobloxWeb.GameByPlace(place); Dispatcher.UIThread.Post(() => { if (token == me) Info(new GameInfo { Name = info?.Name is { Length: > 0 } n ? n : g?.Name ?? "", Icon = g?.Icon ?? "" }); }); } catch { } });
        string[] labels = ["Opening Roblox", "Starting up", "Joining", "Launched"];
        var dots = labels.Select(_ => new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2) }).ToArray();
        var steps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < labels.Length; i++) {
            if (i > 0) { var ln = U.Line(2); ln.Width = 28; ln.VerticalAlignment = VerticalAlignment.Center; steps.Children.Add(ln); }
            steps.Children.Add(U.H(6, dots[i], U.T(labels[i], 12, .8)));
        }
        var fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }; fill.Bg("Acc");
        fill.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = Layoutable.WidthProperty, Duration = TimeSpan.FromMilliseconds(400) } };
        var bar = U.Box(fill, "Main", "Out", 3, border: 0); bar.Height = 6; bar.Width = 420; bar.ClipToBounds = true;
        void Stage(int i, string? text = null) {
            for (int j = 0; j < dots.Length; j++) { dots[j].Edge(j <= i ? "Acc" : "Out"); dots[j].Bg(j < i ? "Acc" : "Bg"); }
            fill.Width = 420 * new[] { .12, .45, .78, 1 }[Math.Min(i, 3)];
            if (text != null) stat.Text = text;
        }
        Border? overlay = null;
        void End() { Busy = false; if (overlay != null) { overlay.IsVisible = false; (overlay.Parent as Panel)?.Children.Remove(overlay); } }
        var hide = U.Btn("Hide", () => { token++; End(); }, height: 30); hide.HorizontalAlignment = HorizontalAlignment.Center; hide.Padding = new Thickness(18, 0);
        var title = U.T("LAUNCHING", 12, .6); title.HorizontalAlignment = HorizontalAlignment.Center;
        var statRow = U.H(6, stat, U.T("·", 13, .6), time); statRow.HorizontalAlignment = HorizontalAlignment.Center;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var col = U.V(14, icon, title, name, steps, bar, statRow, hide); col.HorizontalAlignment = HorizontalAlignment.Center; col.VerticalAlignment = VerticalAlignment.Center;
        var layer = new Panel { Children = { bg, col } }; layer.Bg("Bg");
        overlay = new Border { Child = layer, ClipToBounds = true };
        W.AddOverlay(overlay); Busy = true;
        Stage(0);
        var started = DateTime.UtcNow;
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        clock.Tick += (_, _) => { if (token != me || !overlay.IsVisible) { clock.Stop(); return; } var s = (int)(DateTime.UtcNow - started).TotalSeconds; time.Text = $"{s / 60}:{s % 60:00}"; };
        clock.Start();
        Task.Run(async () => {
            int before; try { before = Procs.Os.List().Count; } catch { before = -1; }
            try { Launch.Start(place, job, link); }
            catch (Exception e) { Dispatcher.UIThread.Post(() => stat.Text = "Couldn't launch Roblox: " + e.Message); await Task.Delay(2500); Dispatcher.UIThread.Post(() => { if (token == me) End(); }); return; }
            while (token == me) {
                await Task.Delay(1000);
                var waited = (DateTime.UtcNow - started).TotalSeconds;
                int now; try { now = Procs.Os.List().Count; } catch { now = -1; }
                if (now > before && before >= 0) {
                    Dispatcher.UIThread.Post(() => Stage(1, "Roblox is starting up..."));
                    await Task.Delay(1800); if (token != me) return;
                    Dispatcher.UIThread.Post(() => Stage(2, "Joining the game..."));
                    await Task.Delay(2200); if (token != me) return;
                    Dispatcher.UIThread.Post(() => Stage(3, "Launched"));
                    await Task.Delay(700);
                    Dispatcher.UIThread.Post(() => { if (token == me) { End(); W.Toast("Launched " + name.Text); } });
                    return;
                }
                if (waited > 8) Dispatcher.UIThread.Post(() => stat.Text = "Waiting for Roblox to start...");
                if (waited > 45) { Dispatcher.UIThread.Post(() => { stat.Text = "Roblox didn't open. Is it installed?"; clock.Stop(); }); return; }
                if (before < 0 && waited > 6) { Dispatcher.UIThread.Post(() => { End(); W.Toast("Launching Roblox..."); }); return; }
            }
        });
    }
}
