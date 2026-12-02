using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Settings > Games (search, a game's page, launch) and Groups (saved games, the launch target),
/// plus the launching screen.
public static class Games {
    static MainWindow W => MainWindow.I!;
    static List<GameInfo>? games; static string? gamesError; static string query = "";
    static GameInfo? view; static bool viewLoading;

    public static string? Viewing => view?.Name;
    /// back from a game's page to the list (false: nothing to go back from)
    public static bool Back() { if (Settings.Tab != "games" || (view == null && !viewLoading)) return false; view = null; viewLoading = false; Settings.Render(); return true; }
    public static string FmtNum(long n) => n >= 1_000_000 ? $"{n / 1e6:0.0}M" : n >= 1000 ? $"{n / 1e3:0.0}K" : n.ToString();
    static string Like(GameInfo g) => g.Up + g.Down > 0 ? Math.Round(g.Up * 100.0 / (g.Up + g.Down)) + "%" : "—";

    public static Control Render() {
        if (view != null || viewLoading) return Details();
        var input = new TextBox { Watermark = "Search games, or paste a place ID / roblox.com link", Text = query, Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10) };
        var grid = new CardGrid(170, 12);
        void Draw() {
            grid.Children.Clear();
            if (games == null) { grid.Children.Add(U.T("Loading...", 13, .5)); return; }
            if (games.Count == 0) { grid.Children.Add(U.T(gamesError ?? "No games found.", 13, .5, wrap: true)); return; }
            foreach (var g in games) grid.Children.Add(Card(g));
        }
        void Run() {
            query = input.Text ?? ""; games = null; Draw();
            var q = query;
            Task.Run(async () => {
                List<GameInfo> r; string? err = null;
                try { r = await Launch.Search(q); } catch { r = new(); err = "Couldn't reach Roblox. Search, or paste a place ID or game link."; }
                Dispatcher.UIThread.Post(() => { games = r; gamesError = err; if (grid.IsVisible) Draw(); });
            });
        }
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Run(); };
        var go = U.Btn("Search", Run, primary: true, height: 36); go.MinWidth = 100;
        var bar = U.Row(10, input.Star(), go);
        if (games == null) Run(); else Draw();
        return U.V(14, U.T("Games", 20, bold: true), bar, grid);
    }

    static Control Card(GameInfo g) {
        var img = Launched.RemoteImage(g.Icon != "" ? RobloxWeb.Image(g.Icon) : Task.FromResult<byte[]?>(null), 160, 10);
        img.Width = double.NaN; img.Height = double.NaN; img.Stretch = Stretch.UniformToFill;
        var pic = new Border { Child = img, Height = 150, CornerRadius = new CornerRadius(10), ClipToBounds = true };
        img.SizeChanged += (_, _) => img.Clip = null;
        var stats = U.H(12, U.T("👍 " + Like(g), 11, .7), U.T("👤 " + FmtNum(g.Playing), 11, .7));
        var c = U.Box(U.V(8, pic, U.T(U.Clean(g.Name), 13, bold: true), stats), "Main", "Out", 14, 8).Hover();
        return c.Click(() => Open(g.PlaceId));
    }

    public static void Open(long place) {
        view = null; viewLoading = true; Settings.Tab = "games"; Settings.Render();
        Task.Run(async () => {
            GameInfo g; try { g = await RobloxWeb.GameByPlace(place) ?? new GameInfo { PlaceId = place, Name = "Place " + place }; } catch { g = new GameInfo { PlaceId = place, Name = "Place " + place }; }
            Dispatcher.UIThread.Post(() => { view = g; viewLoading = false; if (Settings.IsOpen && Settings.Tab == "games") Settings.Render(); });
        });
    }

    static Control Details() {
        var back = U.Btn("← Back", () => { view = null; viewLoading = false; Settings.Render(); }, height: 32); back.HorizontalAlignment = HorizontalAlignment.Left;
        if (view == null) return U.V(14, back, U.T("Loading...", 13, .5));
        var g = view;
        var img = Launched.RemoteImage(g.Icon != "" ? RobloxWeb.Image(g.Icon) : Task.FromResult<byte[]?>(null), 150, 16);
        var info = U.V(6, U.T(U.Clean(g.Name), 22, bold: true, wrap: true));
        if (g.Creator != "") info.Children.Add(U.T("by " + U.Clean(g.Creator), 13, .6));
        info.Children.Add(U.H(16, U.T("👍 " + Like(g), 13, .8), U.T("👤 " + FmtNum(g.Playing) + " playing", 13, .8), U.T("ID " + g.PlaceId, 13, .8)));
        var top = U.Row(18, img, info.Star());
        var copy = U.Btn("Copy place ID → Groups", () => {
            _ = W.Clipboard?.SetTextAsync(g.PlaceId.ToString());
            Data.All["target"] = new JsonObject { ["place"] = g.PlaceId.ToString(), ["job"] = "" }; Data.Save();
            W.Toast("Copied " + g.PlaceId + " to Groups"); view = null; Settings.Tab = "groups"; Settings.Render();
        }, primary: true, height: 38, icon: "copy");
        var launch = U.Btn("Launch", () => Start(g.PlaceId, "", "", g), height: 38, icon: "play");
        var acts = U.Row(10, copy.Star(), launch);
        var page = U.V(14, back, top, acts);
        if (g.Desc != "") page.Children.Add(U.T(U.Clean(g.Desc), 13, .75, wrap: true));
        return page;
    }

    /* ---------- Groups ---------- */
    public static Control RenderGroups() {
        var target = Data.All["target"] as JsonObject ?? new JsonObject { ["place"] = "", ["job"] = "" };
        var place = new TextBox { Watermark = "Place ID or game link", Text = target.Str("place"), Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
        var job = new TextBox { Watermark = "Job ID / private server link (optional)", Text = target.Str("job"), Height = 36, MinHeight = 36, Width = 300, VerticalContentAlignment = VerticalAlignment.Center };
        void SaveTarget() { Data.All["target"] = new JsonObject { ["place"] = place.Text ?? "", ["job"] = job.Text ?? "" }; Data.Save(); }
        place.TextChanged += (_, _) => SaveTarget(); job.TextChanged += (_, _) => SaveTarget();
        long Id() { var m = System.Text.RegularExpressions.Regex.Match(place.Text ?? "", @"\d{4,}"); return m.Success ? long.Parse(m.Value) : 0; }
        var launch = U.Btn("Launch target", () => {
            var link = (place.Text ?? "").Contains("roblox") ? (place.Text ?? "").Trim() : "";
            if (Id() == 0 && link == "") { W.Toast("Enter a place ID or link"); return; }
            Start(Id(), job.Text ?? "", link);
        }, primary: true, height: 36);
        var save = U.Btn("Save to groups", () => {
            var id = Id(); if (id == 0) { W.Toast("Enter a place ID first"); return; }
            var jobText = job.Text ?? "";
            Task.Run(async () => {
                GameInfo? info = null; try { info = await RobloxWeb.GameByPlace(id); } catch { }
                Dispatcher.UIThread.Post(() => {
                    var groups = Data.All["groups"] as JsonArray ?? new JsonArray(); Data.All["groups"] = groups;
                    groups.Add(new JsonObject { ["placeId"] = id, ["name"] = info?.Name ?? "Place " + id, ["icon"] = info?.Icon ?? "", ["job"] = jobText });
                    Data.Save(); W.Toast("Saved"); Settings.Render();
                });
            });
        }, height: 36);
        var t = U.Box(U.V(10, U.T("Launch target", 13, .7, bold: true), U.Row(8, place.Star(), job), U.H(8, launch, save)), "Main", "Out", 14, 14);
        var page = U.V(14, U.T("Groups", 20, bold: true), t);
        var list = Data.All["groups"] as JsonArray;
        if (list == null || list.Count == 0) { page.Children.Add(U.T("No saved games yet. Find one in Games and press Copy place ID, or save the target above.", 13, .5, wrap: true)); return page; }
        var grid = new CardGrid(300, 12);
        foreach (var g in list.OfType<JsonObject>().ToList()) {
            var icon = g.Str("icon") != "" ? Launched.RemoteImage(RobloxWeb.Image(g.Str("icon")), 34, 8) : null;
            var del = U.Box(Icons.Make("trash-2", 15, "Font"), "Bg", "Out", 8); del.Width = 30; del.Height = 30; del.Child!.HorizontalAlignment = HorizontalAlignment.Center;
            del.PointerEntered += (_, _) => del.Edge("Risky"); del.PointerExited += (_, _) => del.Edge("Out");
            del.Click(() => { list.Remove(g); Data.Save(); Settings.Render(); }).Tip("Remove");
            var hd = U.Row(10, icon, U.V(1, U.T(U.Clean(g.Str("name")), 14, bold: true), U.T("ID " + g.Long("placeId") + (g.Str("job") != "" ? " · server" : ""), 11, .5)).Star(), del);
            var go = U.Btn("Launch", () => Start(g.Long("placeId"), g.Str("job"), "", new GameInfo { Name = g.Str("name"), Icon = g.Str("icon"), PlaceId = g.Long("placeId") }), primary: true, height: 34, icon: "play");
            grid.Children.Add(U.Box(U.V(12, hd, go), "Main", "Out", 14, 12));
        }
        page.Children.Add(grid);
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
        var logo = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/logo.png")));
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
                    Dispatcher.UIThread.Post(() => { if (token == me) { End(); W.Toast("Launched " + name.Text); if (Settings.IsOpen && Settings.Tab == "launched") Settings.Render(); } });
                    return;
                }
                if (waited > 8) Dispatcher.UIThread.Post(() => stat.Text = "Waiting for Roblox to start...");
                if (waited > 45) { Dispatcher.UIThread.Post(() => { stat.Text = "Roblox didn't open. Is it installed?"; clock.Stop(); }); return; }
                if (before < 0 && waited > 6) { Dispatcher.UIThread.Post(() => { End(); W.Toast("Launching Roblox..."); }); return; }
            }
        });
    }
}
