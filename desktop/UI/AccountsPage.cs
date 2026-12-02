using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Accounts page (own tab): sign in to Roblox accounts once, keep them in groups, and start Roblox
/// as any of them (several at once), in a chosen game or at Roblox's main menu.
public static class AccountsPage {
    static MainWindow W => MainWindow.I!;
    static Panel? host;
    static CancellationTokenSource? signing;
    static string status = ""; static TextBlock? statusText;
    static bool pasting, namingGroup; static long moveAfterNaming;
    static string group = "";                       // "" = every account
    static string customPlace = Prefs.Get("accountsCustomPlace");
    static string removeKey = ""; static DateTime removeAt;
    static DateTime checkedAt; static readonly HashSet<long> starting = new();

    public static string Activity() => "Managing accounts";

    public static Control Render() {
        host = new Panel();
        Draw();
        CheckLogins();
        return host;
    }
    static void Redraw() { if (host?.GetVisualRoot() != null) Draw(); }

    /* ---------- what is picked to join ---------- */
    sealed record Game(long Place, string Name, string Job);
    static List<Game> SavedGames() {
        var l = new List<Game>();
        if (Data.All["groups"] is JsonArray a) foreach (var g in a.OfType<JsonObject>()) if (g.Long("placeId") != 0) l.Add(new Game(g.Long("placeId"), U.Clean(g.Str("name")), g.Str("job")));
        return l;
    }
    /// 0 = Roblox's main menu, -1 = a place ID typed in
    static long Picked => long.TryParse(Prefs.Get("accountsGame", "0"), out var v) ? v : 0;
    static (long place, string job) Target() {
        var p = Picked;
        if (p == -1) return (Launch.ParsePlace(customPlace), "");
        return (p, SavedGames().FirstOrDefault(g => g.Place == p)?.Job ?? "");
    }
    static string PickedLabel() {
        var p = Picked;
        if (p == 0) return "Main menu";
        if (p == -1) return "Place ID…";
        return SavedGames().FirstOrDefault(g => g.Place == p)?.Name ?? "Place " + p;
    }

    /* ---------- groups ---------- */
    static List<string> Groups() {
        var l = (Prefs.Data["accountGroups"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x != "").ToList() ?? new();
        foreach (var a in AccountStore.All()) if (a.Group != "" && !l.Contains(a.Group)) l.Add(a.Group);
        return l;
    }
    static void AddGroup(string name) {
        name = name.Trim(); if (name == "" || Groups().Contains(name)) return;
        var arr = Prefs.Data["accountGroups"] as JsonArray ?? new JsonArray();
        arr.Add(name); Prefs.Set("accountGroups", arr);
    }
    static void DropGroup(string name) {
        var arr = new JsonArray(); foreach (var g in Groups().Where(g => g != name)) arr.Add(g);
        Prefs.Set("accountGroups", arr);
        foreach (var a in AccountStore.All().Where(a => a.Group == name)) AccountStore.SetGroup(a.UserId, "");
    }

    /* ---------- drawing ---------- */
    static void Draw() {
        if (host == null) return;
        var keep = (host.Children.FirstOrDefault() as DockPanel)?.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        var all = AccountStore.All();
        if (group != "" && !Groups().Contains(group)) group = "";
        var shown = all.Where(a => group == "" || a.Group == group).ToList();

        // top row: title, which game, launch them all
        var gameText = U.T(PickedLabel(), 12); gameText.MaxWidth = 220;
        var gameChip = U.Box(U.H(6, Icons.Make("gamepad-2", 14, "Acc"), gameText, Icons.Make("chevron-down", 14, "Font")), "Main", "Out", 8); gameChip.Padding = new Thickness(10, 0); gameChip.Height = 30; gameChip.Hover();
        gameChip.Click(() => PickGame(gameChip)).Tip("Which game the accounts join. Main menu opens Roblox without a game");
        var launchAll = U.Btn(group == "" ? "Launch all" : "Launch group", () => LaunchMany(shown), primary: true, height: 30, icon: "play", tip: "Start every account shown here, one after another");
        var head = U.Row(10, U.T("Accounts", 18, bold: true), new Panel().Star(), gameChip, shown.Count > 1 ? launchAll : null);
        head.Margin = new Thickness(0, 0, 0, 10);

        // groups
        var opts = new List<(string id, string label, string tip)> { ("", "All", "Every account") };
        foreach (var g in Groups()) opts.Add((g, g, "Only the accounts in " + g));
        var seg = Launched.Seg(opts, group, v => { group = v; Draw(); });
        var groupRow = U.H(8, seg);
        groupRow.Children.Add(Launched.SegButton("+ Group", false, "Make a group of accounts", () => { namingGroup = !namingGroup; moveAfterNaming = 0; Draw(); }));
        if (group != "") groupRow.Children.Add(Launched.SegButton("Delete group", false, "Removes this group; its accounts stay (in no group)", () => {
            if (Confirm("dg" + group, "Click again to delete the group " + group)) { DropGroup(group); group = ""; Draw(); }
        }));

        var body = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 8, 20) };
        body.Children.Add(groupRow);
        if (namingGroup) {
            var box = new TextBox { Watermark = "Group name", Height = 34, MinHeight = 34, MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
            void Make() {
                var n = (box.Text ?? "").Trim(); if (n == "") return;
                AddGroup(n); if (moveAfterNaming != 0) AccountStore.SetGroup(moveAfterNaming, n);
                namingGroup = false; moveAfterNaming = 0; group = group == "" ? "" : n; Draw();
            }
            box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Make(); };
            body.Children.Add(U.H(8, box, U.Btn("Create", Make, primary: true, height: 34)));
            Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Loaded);
        }
        if (Picked == -1) {
            var box = new TextBox { Text = customPlace, Watermark = "Place ID or game link", Height = 34, MinHeight = 34, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
            box.TextChanged += (_, _) => { customPlace = box.Text ?? ""; Prefs.Set("accountsCustomPlace", customPlace); };
            body.Children.Add(box);
        }
        if (pasting) {
            var box = new TextBox { PasswordChar = '•', Watermark = "Paste the .ROBLOSECURITY cookie", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
            var save = U.Btn("Save", () => {
                var text = box.Text ?? ""; if (text.Trim() == "") return;
                Task.Run(async () => {
                    try { var acc = await AccountLauncher.AddCookie(text); if (group != "") AccountStore.SetGroup(acc.UserId, group); Dispatcher.UIThread.Post(() => { pasting = false; W.Toast("Saved " + Name(acc)); Draw(); }); }
                    catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast(e.Message)); }
                });
            }, primary: true, height: 34);
            body.Children.Add(U.Box(U.Row(8, box.Star(), save), "Main", "Out", 12, 10));
        }

        var grid = new CardGrid(190, 12);
        foreach (var a in shown) grid.Children.Add(AccountCard(a));
        grid.Children.Add(AddTile());
        body.Children.Add(grid);
        var note = U.T("Logins are saved encrypted on this computer and only used to sign in to Roblox. Running several at once needs Roblox to be closed before the first launch.", 11, .4, wrap: true);
        body.Children.Add(note);

        var scroll = U.Scroll(body);
        var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(scroll);
        host.Children.Clear(); host.Children.Add(dock);
        if (keep is { } k) Dispatcher.UIThread.Post(() => scroll.Offset = k, DispatcherPriority.Loaded);
    }

    static string Name(SavedAccount a) => a.Display != "" ? a.Display : a.Name;
    static bool Confirm(string key, string ask) {
        if (removeKey == key && (DateTime.UtcNow - removeAt).TotalSeconds < 3) { removeKey = ""; return true; }
        removeKey = key; removeAt = DateTime.UtcNow; W.Toast(ask); return false;
    }

    static void PickGame(Control anchor) {
        var map = new Dictionary<string, long> { ["Main menu (no game)"] = 0 };
        foreach (var g in SavedGames()) { var label = g.Name + " · " + g.Place; if (!map.ContainsKey(label)) map[label] = g.Place; }
        if (Data.All["target"] is JsonObject t && Launch.ParsePlace(t.Str("place")) is var tp and not 0 && !map.ContainsValue(tp)) map["Launch target · " + tp] = tp;
        map["Other place ID…"] = -1;
        var cur = map.Where(kv => kv.Value == Picked).Select(kv => kv.Key).Take(1).ToList();
        Menu.Show(anchor, map.Keys.ToList(), cur, pick => { Prefs.Set("accountsGame", map[pick].ToString()); Draw(); return null; });
    }

    /* ---------- cards ---------- */
    static Border IconBtn(string icon, string tip, Action click, bool risky = false) {
        var b = U.Box(Icons.Make(icon, 15, risky ? "Risky" : "Font"), "Bg", "Out", 10); b.Height = 34; b.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerEntered += (_, _) => b.Edge(risky ? "Risky" : "Acc"); b.PointerExited += (_, _) => b.Edge("Out");
        return b.Click(click).Tip(tip);
    }

    static Control AccountCard(SavedAccount a) {
        var av = Launched.RemoteImage(RobloxWeb.Avatar(a.UserId), 76, 38); av.HorizontalAlignment = HorizontalAlignment.Center;
        var name = U.T(U.Clean(Name(a)), 14, bold: true); name.HorizontalAlignment = HorizontalAlignment.Center; name.TextAlignment = TextAlignment.Center;
        var id = U.T("ID " + a.UserId, 11, .5); id.HorizontalAlignment = HorizontalAlignment.Center;

        Border? info = null, cog = null, bin = null;
        info = IconBtn("info", "Details", () => Menu.Show(info!, new[] { "Copy user ID", "Copy username", "Open profile", "Added " + a.Added.ToLocalTime().ToString("d MMM yyyy") + (a.LastUsed > a.Added ? " · used " + Ago(a.LastUsed) : "") + (a.Group != "" ? " · " + a.Group : "") }, Array.Empty<string>(), pick => {
            if (pick == "Copy user ID") Copy(info!, a.UserId.ToString());
            else if (pick == "Copy username") Copy(info!, a.Name);
            else if (pick == "Open profile") Installation.OpenUrl("https://www.roblox.com/users/" + a.UserId + "/profile");
            return null;
        }));
        cog = IconBtn("user-cog", "Sign in again, or move to a group", () => Menu.Show(cog!, new[] { "Sign in again", "Move to group…" }, Array.Empty<string>(), pick => {
            if (pick == "Sign in again") SignIn();
            else MoveMenu(cog!, a);
            return null;
        }));
        bin = IconBtn("trash-2", "Remove this account", () => {
            if (Confirm("rm" + a.UserId, "Click the bin again to remove " + Name(a))) { AccountStore.Remove(a.UserId); Draw(); }
        }, risky: true);
        var tools = new Grid();
        for (int i = 0; i < 3; i++) tools.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        Grid.SetColumn(cog, 1); Grid.SetColumn(bin, 2); cog.Margin = new Thickness(6, 0, 0, 0); bin.Margin = new Thickness(6, 0, 0, 0);
        tools.Children.Add(info); tools.Children.Add(cog); tools.Children.Add(bin);

        Border go;
        if (a.Expired) go = U.Btn("Sign in again", SignIn, risky: true, height: 36, icon: "log-in", tip: "Roblox ended this login (E401). Sign in once more to fix it");
        else if (starting.Contains(a.UserId)) go = U.Btn("Starting…", () => { }, primary: true, height: 36);
        else go = U.Btn("Launch", () => LaunchOne(a), primary: true, height: 36, icon: "play", tip: "Start Roblox as this account");
        go.HorizontalAlignment = HorizontalAlignment.Stretch;

        var col = U.V(8, av, name, id);
        if (a.Expired) { var chip = U.Box(U.T("Login expired", 11, fg: "Risky"), "Bg", "Risky", 6); chip.Padding = new Thickness(8, 2); chip.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(chip); }
        col.Children.Add(tools); col.Children.Add(go);
        return U.Box(col, "Main", "Out", 14, 14);
    }

    static Control AddTile() {
        var dash = new Rectangle { RadiusX = 14, RadiusY = 14, StrokeThickness = 1.5, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 4 }, Fill = Brushes.Transparent };
        dash.Bind(Shape.StrokeProperty, U.Res("Out"));
        var inner = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (signing != null) {
            statusText = U.T(status, 12, .8, wrap: true); statusText.TextAlignment = TextAlignment.Center; statusText.MaxWidth = 160;
            inner.Children.Add(Icons.Make("log-in", 24, "Acc")); inner.Children.Add(statusText);
            inner.Children.Add(U.Btn("Cancel", () => signing?.Cancel(), height: 28));
        } else {
            var plus = Icons.Make("plus", 26, "Font"); plus.Opacity = .6; plus.HorizontalAlignment = HorizontalAlignment.Center;
            var t = U.T("Add account", 13, .6, bold: true); t.HorizontalAlignment = HorizontalAlignment.Center;
            var paste = U.T("or paste a cookie", 11, .45); paste.HorizontalAlignment = HorizontalAlignment.Center; paste.Hand(); paste.Click(() => { pasting = !pasting; Draw(); });
            inner.Children.Add(plus); inner.Children.Add(t); inner.Children.Add(paste);
        }
        var tile = new Panel { Height = 214, Background = Brushes.Transparent };
        tile.Children.Add(dash); tile.Children.Add(inner);
        if (signing == null) { tile.Click(SignIn); tile.Tip("Opens Roblox's login page in a clean window. Sign in there and the account is saved"); }
        return tile;
    }

    static void MoveMenu(Control anchor, SavedAccount a) {
        var gs = Groups(); var items = new List<string> { "No group" }; items.AddRange(gs); items.Add("New group…");
        Menu.Show(anchor, items, new[] { a.Group == "" ? "No group" : a.Group }, pick => {
            if (pick == "New group…") { namingGroup = true; moveAfterNaming = a.UserId; Draw(); return null; }
            AccountStore.SetGroup(a.UserId, pick == "No group" ? "" : pick); Draw(); return null;
        });
    }
    static void Copy(Control from, string text) {
        try { _ = TopLevel.GetTopLevel(from)?.Clipboard?.SetTextAsync(text); W.Toast("Copied"); } catch { }
    }
    static string Ago(DateTime t) {
        var d = DateTime.UtcNow - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? (int)d.TotalMinutes + " min ago" : d.TotalDays < 1 ? (int)d.TotalHours + " h ago" : (int)d.TotalDays + " d ago";
    }

    /* ---------- sign in ---------- */
    static void SignIn() {
        if (signing != null) return;
        if (!AccountLauncher.HasBrowser) { W.Toast("No Chrome, Edge or Brave found. Use \"or paste a cookie\""); return; }
        signing = new CancellationTokenSource(); status = "Opening the sign-in window…"; var cts = signing; Draw();
        Task.Run(async () => {
            try {
                var acc = await AccountLauncher.SignIn(s => Dispatcher.UIThread.Post(() => { status = s; if (statusText != null) statusText.Text = s; }), cts.Token);
                if (group != "" && acc.Group == "") AccountStore.SetGroup(acc.UserId, group);
                Dispatcher.UIThread.Post(() => W.Toast("Saved " + Name(acc)));
            } catch (OperationCanceledException) { }
            catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast(e.Message)); }
            Dispatcher.UIThread.Post(() => { signing = null; Redraw(); });
        });
    }

    /* ---------- launching ---------- */
    static async Task<bool> Run(SavedAccount a) {
        var (place, job) = Target();
        if (Picked == -1 && place == 0) { Dispatcher.UIThread.Post(() => W.Toast("Enter a place ID first")); return false; }
        Dispatcher.UIThread.Post(() => { starting.Add(a.UserId); Redraw(); });
        try { await AccountLauncher.Start(a, place, job); return true; }
        catch (AccountException e) when (e.Expired) {
            Dispatcher.UIThread.Post(() => {
                W.Toast($"{Name(a)}: login expired (E401). Sign in again");
                Notifications.Notify("Login expired (E401)", $"{Name(a)}'s Roblox login ended. Open Accounts and press Sign in again.");
            });
            return false;
        }
        catch (AccountException e) { Dispatcher.UIThread.Post(() => W.Toast($"{Name(a)}: {e.Message} ({e.Code})")); return false; }
        catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast($"{Name(a)}: {e.Message}")); return false; }
        finally { Dispatcher.UIThread.Post(() => { starting.Remove(a.UserId); Redraw(); }); }
    }
    static void LaunchOne(SavedAccount a) {
        if (starting.Contains(a.UserId)) return;
        W.Toast("Starting Roblox as " + Name(a) + "…");
        Task.Run(() => Run(a));
    }
    /// one after another with a pause, so each Roblox gets going before the next starts
    static void LaunchMany(List<SavedAccount> list) {
        var todo = list.Where(a => !a.Expired && !starting.Contains(a.UserId)).ToList();
        if (todo.Count == 0) { W.Toast(list.Count > 0 ? "Those accounts need signing in again" : "No accounts to start"); return; }
        W.Toast($"Starting {todo.Count} account{(todo.Count == 1 ? "" : "s")}…");
        Task.Run(async () => { foreach (var a in todo) { await Run(a); await Task.Delay(3500); } });
    }

    /// finds logins Roblox has ended, so the account shows it before a launch fails
    static void CheckLogins() {
        if ((DateTime.UtcNow - checkedAt).TotalMinutes < 5) return;
        checkedAt = DateTime.UtcNow;
        var list = AccountStore.All();
        Task.Run(async () => {
            bool changed = false;
            foreach (var a in list) {
                var cookie = AccountStore.Cookie(a);
                if (cookie == null) { if (!a.Expired) { AccountStore.SetExpired(a.UserId, true); changed = true; } continue; }
                var (st, _) = await AccountLauncher.Check(cookie);
                if (st == 401 && !a.Expired) { AccountStore.SetExpired(a.UserId, true); changed = true; }
                else if (st == 200 && a.Expired) { AccountStore.SetExpired(a.UserId, false); changed = true; }
                await Task.Delay(400);
            }
            if (changed) Dispatcher.UIThread.Post(Redraw);
        });
    }
}
