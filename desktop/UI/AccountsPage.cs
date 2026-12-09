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
    static bool pasting, loggingIn, creating, namingGroup; static long moveAfterNaming;
    static string loginUser = ""; // filled in when "Sign in again" opens the form
    static string group = "";                       // "" = every account
    static string customPlace = Prefs.Get("accountsCustomPlace");
    static string removeKey = ""; static DateTime removeAt;
    static DateTime checkedAt; static readonly HashSet<long> starting = new();
    static bool inSettings;
    /// the password was entered this time the app has been open
    public static bool Unlocked;
    static (string title, Func<string, bool> check, Action done)? asking;

    public static string Activity() => "Managing accounts";

    public static Control Render() {
        host = new Panel();
        drawnOnce = false; prevShown.Clear();
        Draw();
        CheckLogins();
        return host;
    }
    static void Redraw() { if (host?.GetVisualRoot() != null) Draw(); }
    static string tagFilter = "";
    /// "Hide identity": names and user IDs on the cards show as stars (for streaming / screenshots); holding the mouse
    /// button down on one shows it until it's let go
    public static bool HideIdentity { get => Data.Options.Bool("hideIdentity"); set { Data.Options["hideIdentity"] = value; Data.Save(); } }
    public const string Stars = "********";
    /// a label whose text changes (Instances): shows stars while Hide identity is on, the real text (kept in Tag) while
    /// the mouse button is held on it
    public static void HoldToSee(TextBlock t) {
        t.PointerPressed += (_, e) => { if (!HideIdentity || t.Tag is not string real) return; t.Text = real; e.Pointer.Capture(t); e.Handled = true; };
        void Back() { if (HideIdentity && t.Tag is string) t.Text = Stars; }
        t.PointerReleased += (_, e) => { Back(); e.Pointer.Capture(null); };
        t.PointerCaptureLost += (_, _) => Back();
    }
    /// the eye button that turns Hide identity on and off (Accounts and Instances share it)
    public static Border EyeButton(Action redraw) {
        var eye = U.Box(new Border(), "Main", "Out", 8); eye.Width = eye.Height = 30; eye.Hover();
        void Look() {
            var ic = Icons.Make(HideIdentity ? "eye-off" : "eye", 15, HideIdentity ? "Acc" : "Font"); ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center;
            eye.Child = ic; eye.Edge(HideIdentity ? "Acc" : "Out");
            ToolTip.SetTip(eye, HideIdentity ? "Hide identity is on: names and IDs show as stars. Click to show them" : "Hide identity: show names and IDs as stars (hold the mouse button on one to see it)");
        }
        Look();
        eye.Click(() => { HideIdentity = !HideIdentity; W.Toast(HideIdentity ? "Identity hidden: hold the mouse button on a name or ID to see it" : "Names and IDs shown"); Look(); redraw(); W.RenderSide(); });
        return eye;
    }
    public static TextBlock Masked(string real, double size, double op, bool bold = false) {
        var t = U.T(HideIdentity ? Stars /* always 8: the length would be a clue */ : real, size, op, bold);
        if (!HideIdentity) return t;
        var stars = t.Text; t.Background = Brushes.Transparent; t.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        ToolTip.SetTip(t, "Hidden: hold the mouse button down on it to see it");
        t.PointerPressed += (_, e) => { t.Text = real; e.Pointer.Capture(t); e.Handled = true; };
        t.PointerReleased += (_, e) => { t.Text = stars; e.Pointer.Capture(null); };
        t.PointerCaptureLost += (_, _) => t.Text = stars;
        return t;
    }
    static bool infoHooked;

    /* ---------- what is picked to join ---------- */
    sealed record Game(long Place, string Name, string Job);
    static List<Game> SavedGames() {
        var l = new List<Game>();
        if (Data.All["groups"] is JsonArray a) foreach (var g in a.OfType<JsonObject>()) if (g.Long("placeId") != 0) l.Add(new Game(g.Long("placeId"), U.Clean(g.Str("name")), g.Str("job")));
        return l;
    }
    /// 0 = Roblox's main menu, -1 = a place ID typed in
    public static long Picked => long.TryParse(Prefs.Get("accountsGame", "0"), out var v) ? v : 0;
    /// whatever place/job the Accounts tab is currently set to launch into — used by phone/remote launches too
    public static (long place, string job) CurrentTarget() => Target();
    /// the games the Accounts tab can launch into (saved groups with a place), for the phone app's game picker
    public static List<(long place, string name, string job)> Games() => SavedGames().Select(g => (g.Place, g.Name, g.Job)).ToList();
    public static string CurrentLabel() => PickedLabel();
    public static string CustomPlace => customPlace;
    public static void SetCustomPlace(string s) { customPlace = s; Prefs.Set("accountsCustomPlace", s); Redraw(); }
    /// the game the accounts join (0 main menu, -1 a place ID typed in), from the phone app too
    public static void SetPicked(long v) { Prefs.Set("accountsGame", v.ToString()); Redraw(); }
    /// something changed elsewhere (the phone app): draw the tab again if it's showing
    public static void Refresh() => Dispatcher.UIThread.Post(Redraw);
    static (long place, string job) Target() {
        var p = Picked;
        if (p == -1) return (Launch.ParsePlace(customPlace), "");
        return (p, SavedGames().FirstOrDefault(g => g.Place == p)?.Job ?? "");
    }
    /* ---------- a game per group ---------- */
    static JsonObject GroupGames() => Prefs.Data["groupGames"] as JsonObject ?? new JsonObject();
    /// the game a group joins (place 0 = none set, so it uses the default)
    public static (long place, string name) GameOf(string grp) {
        if (grp != "" && GroupGames()[grp] is JsonObject o && o.Long("place") != 0) return (o.Long("place"), o.Str("name"));
        return (0, "");
    }
    /// set the game for one group ("" = the default for all accounts); place 0 clears a group's own game
    public static void SetGameFor(string grp, long place, string name, string icon = "") {
        if (grp == "") {
            if (place != 0 && !SavedGames().Any(g => g.Place == place)) {
                // remember the game so it shows in the default picker too
                Prefs.Set("accountsExtraGame", new JsonObject { ["place"] = place, ["name"] = name });
            }
            SetPicked(place); return;
        }
        var all = GroupGames().DeepClone().AsObject();
        if (place == 0) all.Remove(grp); else all[grp] = new JsonObject { ["place"] = place, ["name"] = name, ["icon"] = icon };
        Prefs.Set("groupGames", all); Redraw();
    }
    /// where one account goes: its group's game if the group has one, otherwise the default
    public static (long place, string job) TargetFor(SavedAccount a) {
        var (gp, _) = GameOf(a.Group);
        return gp != 0 ? (gp, "") : Target();
    }
    static string PickedLabel() {
        if (group != "" && GameOf(group) is var (gp, gn) && gp != 0) return group + ": " + (gn != "" ? gn : "Place " + gp);
        var p = Picked;
        if (p == 0) return "Main menu";
        if (p == -1) return "Place ID…";
        return SavedGames().FirstOrDefault(g => g.Place == p)?.Name ?? (Prefs.Data["accountsExtraGame"] is JsonObject x && x.Long("place") == p ? x.Str("name") : "Place " + p);
    }

    /* ---------- groups ---------- */
    public static List<string> Groups() {
        var l = (Prefs.Data["accountGroups"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x != "").ToList() ?? new();
        foreach (var a in AccountStore.All()) if (a.Group != "" && !l.Contains(a.Group)) l.Add(a.Group);
        return l;
    }
    public static void AddGroup(string name) {
        name = name.Trim(); if (name == "" || Groups().Contains(name)) return;
        var arr = Prefs.Data["accountGroups"] as JsonArray ?? new JsonArray();
        arr.Add(name); Prefs.Set("accountGroups", arr);
    }
    public static void DropGroup(string name) {
        var arr = new JsonArray(); foreach (var g in Groups().Where(g => g != name)) arr.Add(g);
        Prefs.Set("accountGroups", arr);
        foreach (var a in AccountStore.All().Where(a => a.Group == name)) AccountStore.SetGroup(a.UserId, "");
    }

    /* ---------- running accounts (hidden from the list while their Roblox is open) ---------- */
    static HashSet<long> running = new();
    // launched but not seen running yet: hidden straight away (until it shows up, the launch fails, or 40 seconds)
    static readonly Dictionary<long, DateTime> launching = new();
    /// a Roblox being started right now (an update waits for it)
    public static bool Busy => starting.Count > 0 || launching.Count > 0;
    static DispatcherTimer? runTimer;
    static bool checking, killHooked;
    // not known yet which are running (just opened, e.g. after Rhyolite restarted with Robloxes still open): no cards
    // until it is, instead of showing the running ones for a second and then hiding them
    static bool checkedOnce;
    // the cards on screen by account, and which were shown last time (for their fade in / out)
    static readonly Dictionary<long, Control> cardsById = new();
    static readonly HashSet<long> prevShown = new();
    static bool drawnOnce;
    /// fades these accounts' cards out, then redraws without them (launched, or seen running)
    static void HideThen(IEnumerable<long> ids) {
        var cs = ids.Select(id => cardsById.TryGetValue(id, out var c) && c.GetVisualRoot() != null ? c : null).OfType<Control>().ToList();
        if (cs.Count == 0) { Redraw(); return; }
        int left = cs.Count;
        foreach (var c in cs) { c.IsHitTestVisible = false; Anim.Out(c, () => { if (--left == 0) Redraw(); }, 0, .9, 200); }
    }
    public static bool IsRunning(long id) => running.Contains(id);
    static bool Hidden(long id) => running.Contains(id) || (launching.TryGetValue(id, out var at) && (DateTime.UtcNow - at).TotalSeconds < 40);
    static void Check() {
        if (checking || host?.GetVisualRoot() == null) return;
        checking = true;
        Launched.Bg(Manager.List, l => {
            checking = false;
            var s = l.Where(p => p.UserId != 0 && (p.HasWindow || p.Headless)).Select(p => p.UserId).ToHashSet();
            bool changed = !s.SetEquals(running) || !checkedOnce;
            var newlyHidden = s.Where(id => !Hidden(id)).ToList(); // (opened some other way: faded out too)
            foreach (var id in s) if (launching.Remove(id)) changed = true;
            foreach (var id in launching.Where(kv => (DateTime.UtcNow - kv.Value).TotalSeconds >= 40).Select(kv => kv.Key).ToList()) { launching.Remove(id); changed = true; }
            bool first = !checkedOnce; checkedOnce = true;
            if (changed) { running = s; if (!first && newlyHidden.Count > 0) HideThen(newlyHidden); else Redraw(); }
        }, _ => checking = false);
    }
    static void WatchRunning() {
        // a Roblox closed from Instances (or anywhere in the app) shows its account again straight away
        if (!killHooked) { killHooked = true; Manager.Killed += pid => Dispatcher.UIThread.Post(() => { checking = false; Check(); DispatcherTimer.RunOnce(() => { checking = false; Check(); }, TimeSpan.FromMilliseconds(350)); }); }
        runTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(800), DispatcherPriority.Background, (_, _) => Check());
        runTimer.Start();
    }

    /* ---------- drawing ---------- */
    static void Draw() {
        if (host == null) return;
        if (AccountSettings.Get().LockOn && !Unlocked) { host.Children.Clear(); host.Children.Add(LockScreen("Accounts are locked", p => { if (!AccountSettings.Get().CheckPin(p)) return false; Unlocked = true; Draw(); CheckLogins(); return true; })); return; }
        if (inSettings) { DrawSettings(); return; }
        var keep = (host.Children.FirstOrDefault() as DockPanel)?.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        var all = AccountStore.All();
        if (group != "" && !Groups().Contains(group)) group = "";
        WatchRunning();
        if (!checkedOnce && Manager.Peek() is { } known) { running = known.Where(p => p.UserId != 0 && (p.HasWindow || p.Headless)).Select(p => p.UserId).ToHashSet(); checkedOnce = true; }
        if (!checkedOnce) Check();
        if (!infoHooked) { infoHooked = true; AccountApi.Changed += () => Dispatcher.UIThread.Post(() => { if (TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement() is not TextBox) Redraw(); }); }
        if (tagFilter != "" && !AccountStore.AllTags().Contains(tagFilter, StringComparer.OrdinalIgnoreCase)) tagFilter = "";
        var inGroup = all.Where(a => (group == "" || a.Group == group) && (tagFilter == "" || a.Tags.Contains(tagFilter, StringComparer.OrdinalIgnoreCase))).ToList();
        var shown = checkedOnce ? inGroup.Where(a => !Hidden(a.UserId)).ToList() : new List<SavedAccount>();
        int hiddenRunning = inGroup.Count - shown.Count;

        // top row: title, which game, launch them all
        var gameText = U.T(PickedLabel(), 12); gameText.MaxWidth = 220;
        var gameChip = U.Box(U.H(6, Icons.Make("gamepad-2", 14, "Acc"), gameText, Icons.Make("chevron-down", 14, "Font")), "Main", "Out", 8); gameChip.Padding = new Thickness(10, 0); gameChip.Height = 30; gameChip.Hover();
        gameChip.Click(() => PickGame(gameChip)).Tip(group == "" ? "Which game the accounts join (groups can have their own). Main menu opens Roblox without a game" : "Which game the accounts in " + group + " join");
        var launchAll = U.Btn(group == "" ? "Launch all" : "Launch group", () => LaunchMany(shown), primary: true, height: 30, icon: "play", tip: "Start every account shown here, one after another");
        var gear = U.Box(Icons.Make("settings", 16, "Font"), "Main", "Out", 8); gear.Width = gear.Height = 30; gear.Child!.HorizontalAlignment = HorizontalAlignment.Center; gear.Hover();
        gear.Click(() => { inSettings = true; Draw(); }).Tip("Account settings");
        Border? lockBtn = null;
        if (AccountSettings.Get().LockOn) { lockBtn = U.Box(Icons.Make("lock", 15, "Font"), "Main", "Out", 8); lockBtn.Width = lockBtn.Height = 30; lockBtn.Child!.HorizontalAlignment = HorizontalAlignment.Center; lockBtn.Hover(); lockBtn.Click(() => { Unlocked = false; Draw(); }).Tip("Lock the Accounts tab"); }
        var check = U.Box(Icons.Make(AccountApi.CheckingAll ? "loader" : "refresh-cw", 15, "Font"), "Main", "Out", 8); check.Width = check.Height = 30; check.Child!.HorizontalAlignment = HorizontalAlignment.Center; check.Hover();
        check.Click(() => { if (AccountApi.CheckingAll) return; W.Toast("Checking every account…"); _ = Task.Run(async () => { await AccountApi.CheckAll(); Dispatcher.UIThread.Post(() => W.Toast("Checked every account")); }); })
             .Tip("Check every account now: login still working, banned, Robux, Premium, last online (also done every 30 minutes)");
        Border? bulk = null;
        bulk = U.Box(Icons.Make("users-round", 15, "Font"), "Main", "Out", 8); bulk.Width = bulk.Height = 30; bulk.Child!.HorizontalAlignment = HorizontalAlignment.Center; bulk.Hover();
        bulk.Click(() => BulkMenu(bulk!, shown.Where(a => !a.Expired).ToList())).Tip("Do something to every account shown: copy an avatar onto them, or friend them with each other");
        var eye = EyeButton(Draw);
        var head = U.Row(10, U.T("Accounts", 18, bold: true), new Panel().Star(), eye, gameChip, shown.Count > 1 ? launchAll : null, check, shown.Count > 1 ? bulk : null, lockBtn, gear);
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
        var tags = AccountStore.AllTags();
        if (tags.Count > 0) {
            var topts = new List<(string id, string label, string tip)> { ("", "Any tag", "Accounts with any tag (or none)") };
            foreach (var t in tags) topts.Add((t, "#" + t, "Only accounts tagged " + t));
            body.Children.Add(Launched.Seg(topts, tagFilter, v => { tagFilter = v; Draw(); }));
        }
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

        if (loggingIn && signing == null) body.Children.Add(LoginForm());
        if (creating && signing == null) body.Children.Add(CreateForm());

        var grid = new CardGrid(190, 12);
        foreach (var a in shown) {
            var card = AccountCard(a); cardsById[a.UserId] = card;
            // back (its Roblox closed) or newly added: fades in instead of popping up
            if (drawnOnce && !prevShown.Contains(a.UserId)) Anim.In(card, 10, .94, 220);
            grid.Children.Add(card);
        }
        if (checkedOnce) { prevShown.Clear(); prevShown.UnionWith(shown.Select(a => a.UserId)); drawnOnce = true; }
        grid.Children.Add(AddTile());
        body.Children.Add(grid);
        if (checkedOnce && hiddenRunning > 0) body.Children.Add(U.T(hiddenRunning == 1 ? "1 account is running, so it's hidden here (it comes back when its Roblox closes). See it in Instances." : hiddenRunning + " accounts are running, so they're hidden here (they come back when their Roblox closes). See them in Instances.", 12, .55, wrap: true));
        var note = U.T("Logins are saved encrypted on this computer and only used to sign in to Roblox.", 11, .4, wrap: true);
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
        var map = new Dictionary<string, long>();
        if (group != "") map["Same as all accounts"] = 0; else map["Main menu (no game)"] = 0;
        foreach (var g in SavedGames()) { var label = g.Name + " · " + g.Place; if (!map.ContainsKey(label)) map[label] = g.Place; }
        if (Prefs.Data["accountsExtraGame"] is JsonObject x && x.Long("place") is var xp and not 0 && !map.ContainsValue(xp)) map[x.Str("name") + " · " + xp] = xp;
        foreach (var gg in Groups()) if (GameOf(gg) is var (gp, gn) && gp != 0 && !map.ContainsValue(gp)) map[gn + " · " + gp] = gp;
        if (Data.All["target"] is JsonObject t && Launch.ParsePlace(t.Str("place")) is var tp and not 0 && !map.ContainsValue(tp)) map["Launch target · " + tp] = tp;
        if (group == "") map["Other place ID…"] = -1;
        map["Find a game…"] = -2;
        long curPlace = group != "" ? GameOf(group).place : Picked;
        var cur = map.Where(kv => kv.Value == curPlace).Select(kv => kv.Key).Take(1).ToList();
        Menu.Show(anchor, map.Keys.ToList(), cur, pick => {
            var v = map[pick];
            if (v == -2) { W.S.View = "games"; W.RenderAll(); W.Toast("Open a game and press Use for accounts"); return null; }
            if (group != "") { var name = pick.Contains(" · ") ? pick[..pick.LastIndexOf(" · ")] : ""; SetGameFor(group, v, name); }
            else Prefs.Set("accountsGame", v.ToString());
            Draw(); return null;
        });
    }

    /* ---------- cards ---------- */
    static Border IconBtn(string icon, string tip, Action click, bool risky = false) {
        var b = U.Box(Icons.Make(icon, 15, risky ? "Risky" : "Font"), "Bg", "Out", 10); b.Height = 34; b.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerEntered += (_, _) => b.Edge(risky ? "Risky" : "Acc"); b.PointerExited += (_, _) => b.Edge("Out");
        return b.Click(click).Tip(tip);
    }

    static Control AccountCard(SavedAccount a) {
        var av = Launched.RemoteImage(RobloxWeb.Avatar(a.UserId), 76, 38); av.HorizontalAlignment = HorizontalAlignment.Center;
        var name = Masked(U.Clean(Name(a)), 14, 1, bold: true); name.HorizontalAlignment = HorizontalAlignment.Center; name.TextAlignment = TextAlignment.Center;
        var id = HideIdentity ? Masked(a.UserId.ToString(), 11, .5) : U.T("ID " + a.UserId, 11, .5); id.HorizontalAlignment = HorizontalAlignment.Center;

        Border? info = null, cog = null, bin = null;
        info = IconBtn("info", "Details, notes and tags", () => Menu.Show(info!, new[] { "Notes and tags…", "Copy user ID", "Copy username", "Open profile", "Added " + a.Added.ToLocalTime().ToString("d MMM yyyy") + (a.LastUsed > a.Added ? " · used " + Ago(a.LastUsed) : "") + (a.Group != "" ? " · " + a.Group : "") }, Array.Empty<string>(), pick => {
            if (pick == "Notes and tags…") Dispatcher.UIThread.Post(() => EditNotes(a), DispatcherPriority.Background);
            else if (pick == "Copy user ID") Copy(info!, a.UserId.ToString());
            else if (pick == "Copy username") Copy(info!, a.Name);
            else if (pick == "Open profile") Installation.OpenUrl("https://www.roblox.com/users/" + a.UserId + "/profile");
            return null;
        }));
        cog = IconBtn("user-cog", "Sign in again, or move to a group", () => Menu.Show(cog!, new[] { "Sign in again", "Move to group…" }, Array.Empty<string>(), pick => {
            if (pick == "Sign in again") OpenLogin(a.Name);
            else Dispatcher.UIThread.Post(() => MoveMenu(cog!, a), DispatcherPriority.Background);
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
        if (a.Locked && !a.Expired) go = U.Btn("Take me there", () => Unlock(a), primary: true, height: 36, icon: "external-link", tip: "Opens Roblox.com signed in as this account, so you can confirm you're human");
        else if (a.Expired) go = U.Btn("Sign in again", () => OpenLogin(a.Name), risky: true, height: 36, icon: "log-in", tip: "Roblox ended this login (E401). Sign in once more to fix it");
        else if (starting.Contains(a.UserId)) go = U.Btn("Starting…", () => { }, primary: true, height: 36);
        else go = U.Btn("Launch", () => LaunchOne(a), primary: true, height: 36, icon: "play", tip: "Start Roblox as this account");
        go.HorizontalAlignment = HorizontalAlignment.Stretch;

        var col = U.V(8, av, name, id);
        if (a.Notes != "") ToolTip.SetTip(name, a.Notes);
        var facts = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        void Fact(string icon, string text, string fg = "Font", string? tip = null) {
            var ic = Icons.Make(icon, 11, fg); ic.Opacity = fg == "Font" ? .6 : 1;
            var f = U.H(3, ic, U.T(text, 11, fg == "Font" ? .7 : 1, fg: fg)); f.Margin = new Thickness(4, 0); if (tip != null) ToolTip.SetTip(f, tip); facts.Children.Add(f);
        }
        if (AccountApi.Of(a.UserId) is { } inf) {
            if (inf.Health == "banned") Fact("shield-alert", "Banned", "Risky", "Roblox shows this account as banned");
            else if (inf.Health == "error" && !a.Expired) Fact("triangle-alert", "Couldn't check", "Font", "Roblox didn't answer the last check");
            if (inf.Robux is { } rb) Fact("coins", "R$ " + History.Short(rb), tip: rb.ToString("N0") + " Robux");
            if (inf.Premium == true) Fact("crown", "Premium", tip: "Has Roblox Premium");
            if (inf.LastOnline is { } lo) Fact("clock", Ago(lo), tip: "Last online on Roblox " + lo.ToLocalTime().ToString("g"));
        }
        if (facts.Children.Count > 0) col.Children.Add(facts);
        if (a.Tags.Count > 0) {
            var tw = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var t in a.Tags) { var chip = U.Box(U.T("#" + t, 10, .8), "Bg", "Out", 999); chip.Padding = new Thickness(7, 1); chip.Margin = new Thickness(2); chip.Hand(); chip.Click(() => { tagFilter = t; Draw(); }); tw.Children.Add(chip); }
            col.Children.Add(tw);
        }
        if (a.Locked && !a.Expired) {
            var why = U.T("This account has been flagged for suspicious activity. Go to Roblox.com and confirm you're human to launch with it.", 11, .85, wrap: true, fg: "Risky");
            why.TextAlignment = TextAlignment.Center; why.MaxWidth = 230; why.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(why);
        }
        if (a.Expired) { var chip = U.Box(U.T("Login expired", 11, fg: "Risky"), "Bg", "Risky", 6); chip.Padding = new Thickness(8, 2); chip.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(chip); }
        col.Children.Add(tools); col.Children.Add(go);
        return U.Box(col, "Main", "Out", 14, 14);
    }

    /// a locked account: Roblox.com signed in as it, to confirm you're human
    static void Unlock(SavedAccount a) {
        W.Toast("Opening Roblox.com as " + Name(a) + "…");
        Launched.Bg(() => { AccountLauncher.OpenSignedIn(a, msg => Dispatcher.UIThread.Post(() => {
            if (msg == "unlocked") { W.Toast(Name(a) + " is unlocked: you can launch it again"); Redraw(); }
            else W.Toast(msg);
        })).GetAwaiter().GetResult(); return 0; }, _ => { }, e => W.Toast("Couldn't open Roblox.com: " + e.Message));
    }

    /// the notes and tags of one account, in a box over the page
    static void EditNotes(SavedAccount a) {
        Border? o = null;
        void Close() => W.RootPanel.Children.Remove(o!);
        var notes = new TextBox { Text = a.Notes, Watermark = "Notes (only on this computer)", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90 };
        var tags = new TextBox { Text = string.Join(", ", a.Tags), Watermark = "Tags, with commas: main, trader, afk farm", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
        var known = new WrapPanel();
        foreach (var t in AccountStore.AllTags()) {
            var chip = U.Box(U.T("#" + t, 11, .8), "Bg", "Out", 999); chip.Padding = new Thickness(8, 2); chip.Margin = new Thickness(0, 0, 6, 6); chip.Hand();
            chip.Click(() => { var cur = (tags.Text ?? "").Split(',').Select(x => x.Trim()).Where(x => x != "").ToList(); if (!cur.Contains(t, StringComparer.OrdinalIgnoreCase)) cur.Add(t); tags.Text = string.Join(", ", cur); });
            known.Children.Add(chip);
        }
        void Save() { AccountStore.SetNotes(a.UserId, notes.Text ?? "", (tags.Text ?? "").Split(',').ToList()); Close(); Draw(); W.Toast("Saved"); }
        var card = U.Box(U.V(10, U.T("Notes and tags · " + Name(a), 16, bold: true), notes, tags, known.Children.Count > 0 ? known : null,
            U.Row(10, new Panel().Star(), U.Btn("Cancel", Close, height: 32), U.Btn("Save", Save, primary: true, height: 32))), "BgSolid", "Out", 16, 18);
        card.Width = 440; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = card };
        o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
        W.AddOverlay(o); Anim.In(card, 8, 1, 160);
        Dispatcher.UIThread.Post(() => notes.Focus(), DispatcherPriority.Loaded);
    }

    /// bulk actions on the accounts shown (the group / tag picked)
    static void BulkMenu(Control anchor, List<SavedAccount> accs) {
        if (accs.Count < 2) { W.Toast("Show at least two signed-in accounts (pick a group or tag)"); return; }
        Menu.Show(anchor, new[] { $"Copy an avatar onto these {accs.Count} accounts…", $"Friend these {accs.Count} accounts with each other" }, Array.Empty<string>(), pick => {
            if (pick.StartsWith("Copy")) Dispatcher.UIThread.Post(() => {
                var names = AccountStore.All().ToDictionary(x => Name(x) + " (saved)", x => x.UserId);
                names["Someone else (a Roblox username)…"] = -1;
                Menu.Show(anchor, names.Keys.ToList(), Array.Empty<string>(), src => {
                    var id = names[src];
                    if (id == -1) Dispatcher.UIThread.Post(() => AskUser("Whose avatar?", "Their Roblox username", async name => { var u = await Farm.UserOf(name); if (u == null) { W.Toast("No Roblox user called that"); return; } RunCopy(u.Value.id, u.Value.name, accs); }));
                    else RunCopy(id, src.Replace(" (saved)", ""), accs);
                    return null;
                });
            }, DispatcherPriority.Background);
            else {
                if (!Confirm("friendall", $"Click again: each of these {accs.Count} accounts sends / accepts friend requests with the others ({accs.Count * (accs.Count - 1) / 2} pairs)")) return null;
                W.Toast("Friending the accounts… (a notification says when it's done)");
                _ = Task.Run(async () => {
                    try {
                        var (made, already, problems) = await AccountApi.FriendAll(accs);
                        AccountServices.Notify("Friending done", $"{made} new friendship{(made == 1 ? "" : "s")}, {already} already friends" + (problems.Count > 0 ? "\n" + string.Join("\n", problems.Take(8)) + (problems.Count > 8 ? $"\n…and {problems.Count - 8} more" : "") : ""));
                    } catch (Exception e) { AccountServices.Notify("Friending stopped", e.Message); }
                });
            }
            return null;
        });
    }
    static void RunCopy(long source, string name, List<SavedAccount> accs) {
        var targets = accs.Where(x => x.UserId != source).ToList();
        if (targets.Count == 0) { W.Toast("No other accounts to dress"); return; }
        W.Toast($"Copying {name}'s avatar onto {targets.Count} account{(targets.Count == 1 ? "" : "s")}…");
        _ = Task.Run(async () => {
            try { var lines = await AccountApi.CopyAvatar(source, targets); AccountServices.Notify("Avatar copied", $"From {name}:\n" + string.Join("\n", lines)); }
            catch (Exception e) { AccountServices.Notify("Couldn't copy the avatar", e.Message); }
        });
    }
    static void AskUser(string title, string hint, Action<string> go) {
        Border? o = null;
        void Close() => W.RootPanel.Children.Remove(o!);
        var box = new TextBox { Watermark = hint, Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
        void Go() { var v = (box.Text ?? "").Trim(); if (v == "") return; Close(); go(v); }
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Go(); else if (e.Key == Avalonia.Input.Key.Escape) Close(); };
        var card = U.Box(U.V(12, U.T(title, 16, bold: true), box, U.Row(10, new Panel().Star(), U.Btn("Cancel", Close, height: 32), U.Btn("OK", Go, primary: true, height: 32))), "BgSolid", "Out", 16, 18);
        card.Width = 400; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = card };
        o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
        W.AddOverlay(o); Anim.In(card, 8, 1, 160);
        Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Loaded);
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
            var paste = U.T("or paste a cookie", 11, .45); paste.HorizontalAlignment = HorizontalAlignment.Center; paste.Hand(); paste.Click(() => { pasting = !pasting; loggingIn = creating = false; Draw(); });
            var create = U.T("or create one", 11, .45); create.HorizontalAlignment = HorizontalAlignment.Center; create.Hand(); create.Click(() => { creating = !creating; loggingIn = pasting = false; Draw(); });
            inner.Children.Add(plus); inner.Children.Add(t); inner.Children.Add(paste); inner.Children.Add(create);
        }
        var tile = new Panel { Height = 214, Background = Brushes.Transparent };
        tile.Children.Add(dash); tile.Children.Add(inner);
        if (signing == null) { tile.Click(() => OpenLogin("")); tile.Tip("Type the account's username and password: Rhyolite signs in to Roblox for you in a clean browser window, then closes it"); }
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
    static void SignIn() { _ = DoSignIn(""); }
    static void OpenLogin(string user) { loginUser = user; loggingIn = true; pasting = creating = false; Draw(); }

    /// username and password, typed here: the browser window opens, they're filled in and sent, and the window closes
    /// once Roblox has signed in. They're only handed to that window, never saved.
    static Control LoginForm() {
        var userBox = new TextBox { Text = loginUser, Watermark = "Username, email or phone", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
        var passBox = new TextBox { PasswordChar = '•', Watermark = "Password", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, RevealPassword = false };
        var eye = Icons.Make("eye", 15, "Font"); eye.Opacity = .6;
        var eyeBtn = new Border { Child = eye, Padding = new Thickness(8), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        eyeBtn.Hand(); eyeBtn.Tip("Show / hide the password");
        eyeBtn.Click(() => passBox.RevealPassword = !passBox.RevealPassword);
        void Go() {
            var u = (userBox.Text ?? "").Trim(); var p = passBox.Text ?? "";
            if (u == "") { W.Toast("Type the username"); userBox.Focus(); return; }
            if (p == "") { W.Toast("Type the password"); passBox.Focus(); return; }
            passBox.Text = ""; loggingIn = false; loginUser = "";
            _ = DoSignIn("", u, p);
        }
        userBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) passBox.Focus(); };
        passBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Go(); };
        var add = U.Btn("Add", Go, primary: true, height: 34, icon: "log-in");
        var cancel = U.Btn("Cancel", () => { loggingIn = false; loginUser = ""; Draw(); }, height: 34);
        var manual = U.T("Sign in in the browser myself instead", 11, .5); manual.Hand();
        var makeNew = U.T("Create a new account", 11, .5); makeNew.Hand();
        makeNew.Click(() => { loggingIn = false; creating = true; Draw(); });
        manual.Click(() => { loggingIn = false; loginUser = ""; SignIn(); });
        var passRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        passRow.Children.Add(passBox); Grid.SetColumn(eyeBtn, 1); passRow.Children.Add(eyeBtn);
        var col = U.V(8,
            U.T("Add account", 14, bold: true),
            U.T("Rhyolite opens the browser, fills these in and presses Log In for you, then closes it once you're signed in. If Roblox asks for a check (captcha or 2-step code), finish it in that window. The password isn't saved.", 11, .55, wrap: true),
            userBox, passRow,
            U.Row(8, add, cancel, new Panel().Star(), makeNew, manual));
        col.MaxWidth = 560; col.HorizontalAlignment = HorizontalAlignment.Left;
        Dispatcher.UIThread.Post(() => { if (userBox.Text is { Length: > 0 }) passBox.Focus(); else userBox.Focus(); }, DispatcherPriority.Loaded);
        return U.Box(col, "Main", "Out", 12, 14);
    }

    static string newGender = "";
    /// Create account: what Roblox's sign-up page asks for, typed here. Rhyolite opens Roblox's own page, fills it in and
    /// presses Sign Up; Roblox creates the account (and shows its check, done in that window). Nothing here is saved
    static Control CreateForm() {
        TextBox Box(string hint, bool secret = false) => new() { Watermark = hint, Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, PasswordChar = secret ? '•' : '\0' };
        var userBox = Box("Username"); var contactBox = Box("Email or phone (if Roblox asks)"); var passBox = Box("Password", true);
        var eye = Icons.Make("eye", 15, "Font"); eye.Opacity = .6;
        var eyeBtn = new Border { Child = eye, Padding = new Thickness(8), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        eyeBtn.Hand(); eyeBtn.Tip("Show / hide the password"); eyeBtn.Click(() => passBox.RevealPassword = !passBox.RevealPassword);
        var passRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        passRow.Children.Add(passBox); Grid.SetColumn(eyeBtn, 1); passRow.Children.Add(eyeBtn);
        ComboBox Pick(string hint, IEnumerable<string> items, double w) {
            var c = new ComboBox { PlaceholderText = hint, Width = w, Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
            foreach (var i in items) c.Items.Add(i);
            return c;
        }
        var months = System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToList();
        var month = Pick("Month", months, 140); var day = Pick("Day", Enumerable.Range(1, 31).Select(i => i.ToString()), 80);
        var year = Pick("Year", Enumerable.Range(DateTime.Now.Year - 100, 101).Reverse().Select(i => i.ToString()), 96);
        // gender: icons, pressed again to leave it unset (Roblox doesn't need it)
        var genders = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        void DrawGenders() {
            genders.Children.Clear();
            foreach (var (id, icon, tip) in new[] { ("male", "mars", "Male"), ("female", "venus", "Female") }) {
                bool on = newGender == id;
                var b = U.Box(Icons.Make(icon, 16, on ? "Acc" : "Font"), on ? "Hover" : "Main", on ? "Acc" : "Out", 8, 8);
                b.Width = 34; b.Height = 34; b.Hand(); b.Tip(tip + (on ? " (press again to leave it unset)" : ""));
                b.Click(() => { newGender = newGender == id ? "" : id; DrawGenders(); });
                genders.Children.Add(b);
            }
        }
        DrawGenders();
        void Go() {
            var u = (userBox.Text ?? "").Trim(); var p = passBox.Text ?? ""; var c = (contactBox.Text ?? "").Trim();
            if (u.Length < 3 || u.Length > 20 || !System.Text.RegularExpressions.Regex.IsMatch(u, "^[A-Za-z0-9_]+$")) { W.Toast("Usernames are 3 to 20 letters, numbers or _"); userBox.Focus(); return; }
            if (p.Length < 8) { W.Toast("The password needs at least 8 characters"); passBox.Focus(); return; }
            if (month.SelectedIndex < 0 || day.SelectedIndex < 0 || year.SelectedIndex < 0) { W.Toast("Pick the date of birth"); return; }
            int y = int.Parse((string)year.SelectedItem!), m = month.SelectedIndex + 1, d = Math.Min(day.SelectedIndex + 1, DateTime.DaysInMonth(y, m));
            var info = new AccountLauncher.NewAccount(u, c, p, new DateTime(y, m, d), newGender);
            passBox.Text = ""; creating = false;
            _ = DoCreate(info, p);
        }
        passBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Go(); };
        var go = U.Btn("Create", Go, primary: true, height: 34, icon: "user-plus");
        var cancel = U.Btn("Cancel", () => { creating = false; Draw(); }, height: 34);
        var label = (string s) => { var t = U.T(s, 11, .55); t.VerticalAlignment = VerticalAlignment.Center; return t; };
        var col = U.V(8,
            U.T("Create account", 14, bold: true),
            U.T("Rhyolite opens Roblox's sign-up page, fills this in and presses Sign Up for you. Roblox creates the account; if it shows a check, finish it in that window. Once it's made, it's added here. Nothing you type is saved.", 11, .55, wrap: true),
            userBox, contactBox, passRow,
            U.Row(8, label("Date of birth"), month, day, year),
            U.Row(8, label("Gender"), genders),
            U.Row(8, go, cancel));
        col.MaxWidth = 560; col.HorizontalAlignment = HorizontalAlignment.Left;
        Dispatcher.UIThread.Post(() => userBox.Focus(), DispatcherPriority.Loaded);
        return U.Box(col, "Main", "Out", 12, 14);
    }
    static async Task DoCreate(AccountLauncher.NewAccount info, string pass) {
        if (signing != null) return;
        if (!AccountLauncher.HasBrowser) { W.Toast("No Chrome, Edge or Brave found"); return; }
        var cts = signing = new CancellationTokenSource(); status = "Opening Roblox's sign-up page…"; Redraw();
        try {
            var acc = await Task.Run(() => AccountLauncher.SignUp(info, x => Dispatcher.UIThread.Post(() => { status = x; if (statusText != null) statusText.Text = status; }), cts.Token));
            if (AccountSettings.Get().RememberPasswords) Keychain.Set(acc.UserId, pass);
            _ = AccountApi.Check(acc);
            if (group != "" && acc.Group == "") AccountStore.SetGroup(acc.UserId, group);
            W.Toast("Created and saved " + Name(acc));
        } catch (OperationCanceledException) { }
        catch (Exception e) { W.Toast(e.Message); }
        signing = null; Redraw();
    }

    /// opens the sign-in window; label is shown while waiting (used by import). With a username and password they're filled in for you.
    static async Task<SavedAccount?> DoSignIn(string label, string user = "", string pass = "") {
        if (signing != null) return null;
        if (!AccountLauncher.HasBrowser) { W.Toast("No Chrome, Edge, Brave or Safari found. Use \"or paste a cookie\""); return null; }
        var cts = signing = new CancellationTokenSource(); status = label != "" ? label : "Opening the sign-in window…"; Redraw();
        SavedAccount? acc = null;
        try {
            acc = await Task.Run(() => AccountLauncher.SignIn(x => Dispatcher.UIThread.Post(() => { status = label != "" ? label + " · " + x : x; if (statusText != null) statusText.Text = status; }), cts.Token, user, pass));
            if (pass != "" && AccountSettings.Get().RememberPasswords) Keychain.Set(acc.UserId, pass); // the system's password store, for signing in again by itself
            pass = "";
            _ = AccountApi.Check(acc);
            if (group != "" && acc.Group == "") AccountStore.SetGroup(acc.UserId, group);
            W.Toast("Saved " + Name(acc));
        } catch (OperationCanceledException) { acc = null; }
        catch (Exception e) { W.Toast(e.Message); acc = null; }
        signing = null; Redraw();
        return acc;
    }

    /* ---------- import ---------- */
    /// accounts with a cookie are saved straight away; the others are signed in one by one in the sign-in window
    public static async void Import(List<AccountServices.Entry> entries) {
        int ok = 0; var manual = new List<AccountServices.Entry>();
        foreach (var e in entries) {
            if (e.Cookie != "") {
                try { var acc = await AccountLauncher.AddCookie(e.Cookie); if (e.Group != "") AccountStore.SetGroup(acc.UserId, e.Group); ok++; continue; } catch { }
            }
            if (e.Username != "" || e.Password != "") manual.Add(e);
        }
        W.Toast($"Imported {ok} account{(ok == 1 ? "" : "s")}" + (manual.Count > 0 ? $", {manual.Count} need signing in" : ""));
        Redraw();
        for (int i = 0; i < manual.Count; i++) {
            var e = manual[i];
            bool auto = e.Username != "" && e.Password != "";
            if (!auto && e.Password != "") { try { await (TopLevel.GetTopLevel(host)?.Clipboard?.SetTextAsync(e.Password) ?? Task.CompletedTask); } catch { } }
            W.Toast(auto ? $"Signing in as {e.Username}…" : $"Sign in as {e.Username} in the window that opened" + (e.Password != "" ? " (password copied)" : ""));
            var acc = await DoSignIn($"{e.Username} ({i + 1} of {manual.Count})", auto ? e.Username : "", auto ? e.Password : "");
            if (acc == null) break; // cancelled
            if (e.Group != "") AccountStore.SetGroup(acc.UserId, e.Group);
            if (e.Username != "" && !acc.Name.Equals(e.Username, StringComparison.OrdinalIgnoreCase)) W.Toast($"Signed in as {acc.Name}, not {e.Username}. Saved anyway");
        }
        try { await (TopLevel.GetTopLevel(host)?.Clipboard?.ClearAsync() ?? Task.CompletedTask); } catch { }
        Redraw();
    }

    /* ---------- password ---------- */
    static Control LockScreen(string title, Func<string, bool> check, bool forgot = true) {
        var box = new TextBox { PasswordChar = '•', Watermark = "Password", Width = 240, Height = 38, MinHeight = 38, MaxLength = 32, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        void Try() { if (!check(box.Text ?? "")) { box.Text = ""; W.Toast("Wrong password"); } }
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Try(); };
        var col = U.V(12, Icons.Make("lock", 30, "Acc"), U.T(title, 16, bold: true), box, U.Btn("Unlock", Try, primary: true, height: 34));
        foreach (var c in col.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
        if (forgot) { var f = U.T("Forgot the password?", 11, .55); f.Hand(); f.HorizontalAlignment = HorizontalAlignment.Center; f.Click(() => ForgotPassword(Redraw)); col.Children.Add(f); }
        col.HorizontalAlignment = HorizontalAlignment.Center; col.VerticalAlignment = VerticalAlignment.Center;
        Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Loaded);
        return col;
    }
    /// shows a password box on the settings page (used to turn the lock off)
    public static void AskPassword(string title, Func<string, bool> check, Action done) { asking = (title, check, done); Draw(); }

    /// Signing in to one of the saved accounts on Roblox proves it's the owner: the lock is removed and a new one can be set.
    public static async void ForgotPassword(Action after) {
        var had = AccountStore.All().Select(a => a.UserId).ToHashSet();
        if (had.Count == 0) { AccountSettings.Get().ClearPin(); Unlocked = true; W.Toast("Lock removed. Set a new password in settings"); Draw(); return; }
        W.Toast("Sign in to one of your saved accounts to reset the password");
        bool wasLocked = true; Unlocked = true; // the sign-in tile has to be on screen
        var acc = await DoSignIn("Sign in to a saved account to reset the password");
        if (acc != null && had.Contains(acc.UserId)) { AccountSettings.Get().ClearPin(); W.Toast("Confirmed. The lock is off: set a new password in settings"); }
        else { Unlocked = !wasLocked; W.Toast(acc == null ? "Reset cancelled" : "That account isn't saved here, so the password stays"); }
        Draw(); after();
    }

    static void DrawSettings() {
        var back = U.Btn("Back", () => { inSettings = false; asking = null; Draw(); }, height: 30, icon: "chevron-left");
        var head = U.Row(10, back, U.T("Account settings", 18, bold: true));
        head.Margin = new Thickness(0, 0, 0, 10);
        var body = new StackPanel { Spacing = 8 };
        if (asking is { } a) {
            body.Children.Add(U.Box(LockScreen(a.title, p => { if (!a.check(p)) return false; asking = null; a.done(); return true; }, false), "Main", "Out", 12, 16));
        }
        body.Children.Add(AccountsSettings.Render(() => { inSettings = false; Draw(); }, () => Draw()));
        var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(U.Scroll(body));
        host!.Children.Clear(); host.Children.Add(dock);
    }

    /* ---------- launching ---------- */
    static async Task<bool> Run(SavedAccount a, string? exe = null) {
        var (place, job) = TargetFor(a);
        if (Picked == -1 && place == 0 && GameOf(a.Group).place == 0) { Dispatcher.UIThread.Post(() => W.Toast("Enter a place ID first")); return false; }
        Dispatcher.UIThread.Post(() => { starting.Add(a.UserId); launching[a.UserId] = DateTime.UtcNow; HideThen([a.UserId]); });
        try { await AccountLauncher.Start(a, place, job, exe); return true; }
        catch (AccountException e) when (e.Expired) {
            Dispatcher.UIThread.Post(() => {
                launching.Remove(a.UserId);
                W.Toast($"{Name(a)}: login expired (E401). Sign in again");
                Notifications.Notify("Login expired (E401)", $"{Name(a)}'s Roblox login ended. Open Accounts and press Sign in again.");
            });
            return false;
        }
        catch (AccountException e) when (e.Code == "E423") {
            Dispatcher.UIThread.Post(() => {
                launching.Remove(a.UserId);
                W.Toast($"{Name(a)} is locked by Roblox: press Take me there and confirm you're human");
                Notifications.Notify("Account locked", $"Roblox flagged {Name(a)} for suspicious activity. Open Accounts and press Take me there to confirm you're human.");
                Redraw();
            });
            return false;
        }
        catch (AccountException e) { Dispatcher.UIThread.Post(() => { launching.Remove(a.UserId); W.Toast($"{Name(a)}: {e.Message} ({e.Code})"); }); return false; }
        catch (Exception e) { Dispatcher.UIThread.Post(() => { launching.Remove(a.UserId); W.Toast($"{Name(a)}: {e.Message}"); }); return false; }
        finally { Dispatcher.UIThread.Post(() => { starting.Remove(a.UserId); Redraw(); }); }
    }
    static void LaunchOne(SavedAccount a) {
        if (starting.Contains(a.UserId)) return;
        PickVersion("Launch " + Name(a), exe => { W.Toast((exe == WebClient.Marker ? "Starting the WebClient as " : "Starting Roblox as ") + Name(a) + "…"); Task.Run(() => Run(a, exe)); });
    }

    /// two or more different Roblox versions installed: asks which one (newest marked Latest, the others Old);
    /// otherwise goes straight on with the usual one
    static void PickVersion(string title, Action<string?> go) {
        List<Installer.Installed> players;
        try { players = Installer.Find().Where(i => i.Kind == "Player").ToList(); } catch { players = new(); }
        string Key(Installer.Installed i) => i.Version != "" ? i.Version : i.Number;
        var distinct = players.GroupBy(Key).Select(g => g.First()).ToList();
        bool web = WebClient.Installed && WebClient.Get().InPicker;
        bool chrome = WebClient.Get().InPicker && ChromePlay.Available;
        if (distinct.Count < 2 && !web && !chrome) { go(null); return; }
        System.Version Num(Installer.Installed i) => System.Version.TryParse(i.Number, out var v) ? v : new System.Version(0, 0);
        var newest = distinct.OrderByDescending(Num).First();
        Border? o = null;
        void Close() => W.RootPanel.Children.Remove(o!);
        var list = new StackPanel { Spacing = 8 };
        foreach (var i in distinct.OrderByDescending(Num)) {
            bool latest = i == newest;
            var chip = U.Box(U.T(latest ? "LATEST" : "OLD", 10, bold: true, fg: latest ? "Acc" : "Risky"), "Bg", latest ? "Acc" : "Risky", 999); chip.Padding = new Thickness(7, 1);
            var src = i.Source != "Roblox" ? U.T(i.Source, 11, .5) : null;
            var head = U.H(8, U.T("Roblox", 14, bold: true), chip); if (src != null) head.Children.Add(src);
            var ver = U.T(Key(i), 11, .55); ver.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
            var exe = i.Exe;
            var row = U.Box(U.Row(10, Installation.ProgIcon(i.Exe, "gamepad-2", 30, "Player"), U.V(3, head, ver).Star(),
                U.Btn("Launch", () => { Close(); go(exe); }, primary: latest, height: 30, icon: "play")), "Main", latest ? "Acc" : "Out", 12, 10);
            list.Children.Add(row);
        }
        if (distinct.Count == 0 && (web || chrome)) // no Roblox installed: the usual launch still offers to install it
            list.Children.Add(U.Box(U.Row(10, Icons.Make("gamepad-2", 26, "Font"), U.V(3, U.T("Roblox", 14, bold: true), U.T("Not installed here", 11, .55)).Star(),
                U.Btn("Launch", () => { Close(); go(null); }, height: 30, icon: "play")), "Main", "Out", 12, 10));
        if (web) {
            var chip = U.Box(U.T("WEBCLIENT", 10, bold: true, fg: "Acc"), "Bg", "Acc", 999); chip.Padding = new Thickness(7, 1);
            var s = WebClient.Get();
            var how = s.Headless ? "Headless" : $"{s.Width}×{s.Height}";
            if (s.FpsCap > 0) how += $" · {s.FpsCap} FPS cap";
            var row = U.Box(U.Row(10, U.Logo(30), U.V(3, U.H(8, U.T("WebClient", 14, bold: true), chip), U.T($"Roblox's web player · {how} · joins a game directly", 11, .55)).Star(),
                U.Btn("Launch", () => { Close(); go(WebClient.Marker); }, height: 30, icon: "play")), "Main", "Out", 12, 10);
            list.Children.Add(row);
        }
        if (chrome) {
            var row = U.Box(U.Row(10, Icons.Make("globe", 26, "Font"), U.V(3, U.T("Chrome", 14, bold: true), U.T("Roblox's own Web Play: opens the game page in this account's own Chrome profile (press Play in browser if the account has it)", 11, .55, wrap: true)).Star(),
                U.Btn("Open", () => { Close(); go(ChromePlay.Marker); }, height: 30, icon: "globe")), "Main", "Out", 12, 10);
            list.Children.Add(row);
        }
        var box = U.Box(U.V(12, U.Row(10, U.V(2, U.T(title, 16, bold: true), U.T("Pick which Roblox to start", 12, .6)).Star(), U.Btn("Cancel", Close, height: 30)), list), "BgSolid", "Out", 16, 18);
        box.Width = 460; box.HorizontalAlignment = HorizontalAlignment.Center; box.VerticalAlignment = VerticalAlignment.Center;
        o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = box };
        o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
        W.AddOverlay(o);
        Anim.In(box, 8, 1, 160);
    }
    /// one after another with a pause, so each Roblox gets going before the next starts
    static void LaunchMany(List<SavedAccount> list) {
        var todo = list.Where(a => !a.Expired && !starting.Contains(a.UserId)).ToList();
        if (todo.Count == 0) { W.Toast(list.Count > 0 ? "Those accounts need signing in again" : "No accounts to start"); return; }
        PickVersion($"Launch {todo.Count} account{(todo.Count == 1 ? "" : "s")}", exe => {
        W.Toast($"Starting {todo.Count} account{(todo.Count == 1 ? "" : "s")}…");
        Task.Run(async () => { foreach (var a in todo) { await Run(a, exe); if (a != todo[^1]) await Task.Delay((int)(AccountSettings.Get().LaunchDelay * 1000)); } });
        });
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
                if (st == 403 && !a.Locked) { AccountStore.SetLocked(a.UserId, true); changed = true; }
                else if (st == 200 && a.Locked) { AccountStore.SetLocked(a.UserId, false); changed = true; }
                await Task.Delay(400);
            }
            if (changed) Dispatcher.UIThread.Post(Redraw);
        });
    }
}
