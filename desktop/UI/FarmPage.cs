using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Farm tab: saved farm presets (accounts + game + how they join + schedule), started and stopped from here,
/// and the farming options (smart launching, keep awake, start with the computer).
public static class FarmPage {
    static MainWindow W => MainWindow.I!;
    static Panel? host;
    static FarmPreset? editing; // the preset open in the editor (a copy until saved)
    static bool hooked;

    public static string Activity() => editing != null ? "Setting up a farm" : "Looking at farms";

    public static Control Render() {
        host = new Panel();
        if (!hooked) { hooked = true; Farm.Changed += () => Dispatcher.UIThread.Post(() => { if (host?.GetVisualRoot() != null && editing == null) Draw(); }); }
        Draw();
        return host;
    }

    static Control Head(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8; x.Margin = new Thickness(2, 14, 0, 4); return x; }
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
        var r = new Border { Child = Row(title, sub, sw), Background = Avalonia.Media.Brushes.Transparent };
        return r.Click(() => { sw.On = !sw.On; set(sw.On); });
    }
    static TextBox Box(string text, string hint, double width = double.NaN) =>
        new() { Text = text, Watermark = hint, Width = width, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };

    static Control Faded(Control c) { c.Opacity = .5; c.HorizontalAlignment = HorizontalAlignment.Left; return c; }
    static string AccName(long id) => AccountStore.All().FirstOrDefault(a => a.UserId == id) is { } a ? (a.Display != "" ? a.Display : a.Name) : "Account " + id;

    static void Draw() {
        if (host == null) return;
        var keep = host.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        host.Children.Clear();
        var page = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 20) };
        if (editing != null) page.Children.Add(Editor(editing));
        else {
            var add = U.Btn("New farm", () => { editing = new FarmPreset(); Draw(); }, primary: true, icon: "plus", height: 32);
            page.Children.Add(U.Row(10, U.V(2, U.T("Farm", 20, bold: true), U.T("Save a farming setup once, then start it in one click, on a schedule, or when the computer starts.", 12, .55, wrap: true)).Star(), add));
            var presets = Farm.All();
            if (presets.Count == 0)
                page.Children.Add(U.Box(U.V(6, Faded(Icons.Make("sprout", 28, "Font")), U.T("No farms yet", 14, bold: true), U.T("Press New farm: pick the accounts and the game, and how they should join.", 12, .55, wrap: true)), "Main", "Out", 12, 22));
            foreach (var p in presets) page.Children.Add(PresetCard(p));

            page.Children.Add(Head("Farming options"));
            page.Children.Add(Card(
                Switch("Smart launching", "Waits for each Roblox to get into its game, and for the computer to calm down, before starting the next (never sooner than the launch delay in Account settings)", Farm.Smart, on => Farm.Smart = on),
                Switch("Keep awake while farming", "The computer doesn't go to sleep by itself while any Roblox is running, and can again once they're all closed", KeepAwake.WhileRoblox, on => KeepAwake.WhileRoblox = on),
                Switch("Start with the computer", "Rhyolite opens when you log in, and starts any farm set to \"Start when the computer starts\"", Autostart.On, on => Autostart.On = on)));
        }
        var sv = U.Scroll(page);
        host.Children.Add(sv);
        if (keep is { } k && editing == null) Dispatcher.UIThread.Post(() => sv.Offset = k, DispatcherPriority.Loaded);
    }

    static Control PresetCard(FarmPreset p) {
        bool on = Farm.IsRunning(p.Id);
        var what = new List<string> { p.Accounts.Count == 1 ? "1 account" : $"{p.Accounts.Count} accounts" };
        what.Add(p.Mode == "follow" ? "following " + (p.FollowName != "" ? p.FollowName : "someone") : p.Link != "" ? (p.PlaceName != "" ? p.PlaceName : "a game") + " (private server)" : p.PlaceName != "" ? p.PlaceName : "Place " + p.Place);
        if (p.Mode == "same") what.Add("same server");
        if (p.HopMinutes > 0 && p.Mode != "follow" && p.Link == "") what.Add($"new server every {p.HopMinutes} min");
        var lines = new List<Control> { U.T(p.Name, 15, bold: true), U.T(string.Join(" · ", what), 12, .6, wrap: true) };
        string when = "";
        if (on) { var since = Farm.SinceOf(p.Id); when = Farm.StatusOf(p.Id) + (since is { } s ? $" · for {Ago(DateTime.UtcNow - s)}" : ""); if (p.Scheduled && p.RunHours > 0 && since is { } s2) when += $" · closes {s2.AddHours(p.RunHours).ToLocalTime():HH:mm}"; }
        else if (Farm.NextRun(p) is { } next) when = $"Next run: {next:ddd HH:mm}" + (p.RunHours > 0 ? $" for {p.RunHours:0.#} h" : "");
        if (p.OnStartup) when += (when != "" ? " · " : "") + "starts with the computer";
        if (when != "") lines.Add(U.T(when, 11, on ? .9 : .5, fg: on ? "Acc" : "Font"));
        var start = on ? U.Btn("Stop", () => { Farm.Stop(p.Id); W.Toast(p.Name + " stopped, its Robloxes closed"); }, risky: true, icon: "square", height: 32)
                       : U.Btn("Start", () => { try { Farm.Start(p.Id); W.Toast("Starting " + p.Name); } catch (Exception e) { W.Toast(e.Message); } }, primary: true, icon: "play", height: 32);
        var edit = U.Btn("", () => { editing = Copy(p); Draw(); }, icon: "pencil", height: 32, tip: "Change this farm");
        var del = U.Btn("", () => Confirm(p), icon: "trash-2", height: 32, tip: "Delete this farm");
        var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center }.Bg(on ? "Acc" : "Out");
        return U.Box(U.Row(12, dot, U.V(3, lines.ToArray()).Star(), U.H(6, start, edit, del)), "Main", on ? "Acc" : "Out", 12, 14);
    }
    static DateTime delAsked; static string delId = "";
    static void Confirm(FarmPreset p) {
        if (delId == p.Id && DateTime.UtcNow - delAsked < TimeSpan.FromSeconds(4)) { Farm.Remove(p.Id); W.Toast(p.Name + " deleted"); delId = ""; return; }
        delId = p.Id; delAsked = DateTime.UtcNow; W.Toast("Press delete again to delete " + p.Name);
    }
    static string Ago(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(1, (int)t.TotalMinutes)} min";
    static FarmPreset Copy(FarmPreset p) => System.Text.Json.JsonSerializer.Deserialize<FarmPreset>(System.Text.Json.JsonSerializer.Serialize(p))!;

    /* ---------- the editor ---------- */
    static Control Editor(FarmPreset p) {
        var page = new StackPanel { Spacing = 8 };
        var name = Box(p.Name, "Name, e.g. Night farm");
        name.TextChanged += (_, _) => p.Name = name.Text ?? "";
        page.Children.Add(U.Row(10, U.T(Farm.Find(p.Id) == null ? "New farm" : "Change farm", 20, bold: true).Star(),
            U.Btn("Cancel", () => { editing = null; Draw(); }, height: 32), U.Btn("Save", () => SaveIt(p), primary: true, height: 32, icon: "check")));
        page.Children.Add(Card(Row("Name", "", null), name));

        // accounts: a chip each, picked or not
        page.Children.Add(Head("Accounts"));
        var accs = AccountStore.All();
        var chips = new WrapPanel();
        void Chips() {
            chips.Children.Clear();
            foreach (var a in accs) {
                bool picked = p.Accounts.Contains(a.UserId);
                var chip = U.Box(U.T((a.Display != "" ? a.Display : a.Name) + (a.Expired ? " (signed out)" : ""), 12, picked ? 1 : .7), picked ? "Acc" : "Bg", picked ? "Acc" : "Out", 999, 0);
                chip.Padding = new Thickness(10, 5); chip.Margin = new Thickness(0, 0, 6, 6); chip.Hand();
                chip.Click(() => { if (!p.Accounts.Remove(a.UserId)) p.Accounts.Add(a.UserId); Chips(); });
                chips.Children.Add(chip);
            }
        }
        Chips();
        var all = U.Btn("All", () => { p.Accounts = accs.Select(a => a.UserId).ToList(); Chips(); }, height: 28);
        var none = U.Btn("None", () => { p.Accounts.Clear(); Chips(); }, height: 28);
        page.Children.Add(Card(accs.Count == 0 ? U.T("No saved accounts yet: add some in Accounts first.", 12, .6) : chips, U.H(6, all, none)));

        // how they join
        page.Children.Add(Head("Game"));
        var modeCards = new StackPanel { Spacing = 8 };
        var gameRow = new StackPanel { Spacing = 8 };
        void DrawGame() {
            gameRow.Children.Clear();
            if (p.Mode == "follow") {
                var who = Box(p.FollowName, "Their Roblox username");
                var pickSaved = U.Btn("A saved account", () => Menu.Show(who, accs.Select(a => a.Name).ToList(), Array.Empty<string>(), pick => {
                    var a = accs.First(x => x.Name == pick); p.FollowUser = a.UserId; p.FollowName = a.Name; DrawGame(); return null; }), height: 32);
                var find = U.Btn("Find", async () => {
                    var got = await Farm.UserOf(who.Text ?? "");
                    if (got is { } g) { p.FollowUser = g.id; p.FollowName = g.name; DrawGame(); W.Toast("Following " + g.name); } else W.Toast("No Roblox user called that");
                }, height: 32);
                gameRow.Children.Add(Row("Follow", p.FollowUser != 0 ? $"Joins whatever server {p.FollowName} is in (their joins have to be open to these accounts, e.g. friends)" : "Pick who the accounts join", null));
                gameRow.Children.Add(U.Row(6, who.Star(), find, pickSaved));
                return;
            }
            var label = p.Place != 0 ? (p.PlaceName != "" ? p.PlaceName : "Place " + p.Place) : "No game picked";
            var pick = U.Btn(p.Place != 0 ? "Change" : "Pick a game", () => { }, height: 32, icon: "gamepad-2");
            pick.Click(() => GamePick.Show(pick, "The game this farm plays", (place, gname) => { p.Place = place; p.PlaceName = gname; if (gname == "") FillName(p); DrawGame(); }));
            gameRow.Children.Add(Row(label, p.Place != 0 ? "Place " + p.Place : "", pick));
            var link = Box(p.Link, "Private server link (optional)");
            link.TextChanged += (_, _) => {
                p.Link = (link.Text ?? "").Trim();
                var (lp, _, _) = Farm.ParseLink(p.Link);
                if (lp != 0 && lp != p.Place) { p.Place = lp; p.PlaceName = ""; FillName(p); }
            };
            gameRow.Children.Add(Row("Private server", "Paste the server's link (roblox.com/share?code=… or one with privateServerLinkCode=…) to farm there instead of public servers", null));
            gameRow.Children.Add(link);
        }
        void FillName(FarmPreset q) => _ = Task.Run(() => { if (RobloxWeb.PlaceInfo(q.Place) is { } gi) Dispatcher.UIThread.Post(() => { q.PlaceName = gi.Name; if (editing == q) DrawGame(); }); });
        void DrawModes() {
            modeCards.Children.Clear();
            modeCards.Children.Add(Options.CardsPublic(new List<(string, string, string)> {
                ("own", "Own servers", "Each account finds a server"),
                ("same", "Same server", "All join the first one's server"),
                ("follow", "Follow someone", "All join a person's server"),
            }, p.Mode, v => { p.Mode = v; DrawModes(); DrawGame(); DrawHop(); }));
        }
        var hopBox = new StackPanel { Spacing = 8 };
        void DrawHop() {
            hopBox.Children.Clear();
            if (p.Mode == "follow") { hopBox.Children.Add(U.T("Server hopping isn't used while following someone (they decide the server).", 11, .5, wrap: true)); return; }
            var mins = Box(p.HopMinutes > 0 ? p.HopMinutes.ToString() : "", "Off", 80);
            mins.HorizontalContentAlignment = HorizontalAlignment.Center;
            mins.TextChanged += (_, _) => p.HopMinutes = int.TryParse(mins.Text, out var m) && m > 0 ? Math.Clamp(m, 5, 1440) : 0;
            hopBox.Children.Add(Row("New server every (minutes)", "Moves the accounts to a different server on a timer (5 or more; empty = never). Not for private servers", mins));
            hopBox.Children.Add(Switch("Prefer emptier servers", "Picks servers with fewer players (never empty ones, which can be about to close)", p.HopSmall, on => p.HopSmall = on));
        }
        DrawModes(); DrawGame(); DrawHop();
        page.Children.Add(Card(modeCards, gameRow));
        page.Children.Add(Head("Server hopping"));
        page.Children.Add(Card(hopBox));

        // schedule
        page.Children.Add(Head("Schedule"));
        var sched = new StackPanel { Spacing = 8 };
        void DrawSched() {
            sched.Children.Clear();
            sched.Children.Add(Switch("Run on a schedule", "Starts by itself at a set time (Rhyolite has to be open)", p.Scheduled, on => { p.Scheduled = on; DrawSched(); }));
            if (!p.Scheduled) return;
            var at = Box(p.StartAt, "02:00", 80); at.HorizontalContentAlignment = HorizontalAlignment.Center;
            at.TextChanged += (_, _) => { if (TimeSpan.TryParse(at.Text, out var t) && t < TimeSpan.FromDays(1)) p.StartAt = t.ToString(@"hh\:mm"); };
            var hours = Box(p.RunHours > 0 ? p.RunHours.ToString("0.#") : "", "Keep going", 100); hours.HorizontalContentAlignment = HorizontalAlignment.Center;
            hours.TextChanged += (_, _) => p.RunHours = double.TryParse(hours.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0 ? Math.Min(h, 168) : 0;
            sched.Children.Add(Row("Start at", "24-hour time, this computer's clock", at));
            sched.Children.Add(Row("Run for (hours)", "Then its Robloxes are closed (empty = keep going until you stop it)", hours));
            var days = new WrapPanel();
            string[] names = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
            void Days() {
                days.Children.Clear();
                foreach (var d in new[] { 1, 2, 3, 4, 5, 6, 0 }) {
                    bool picked = p.Days.Count == 0 || p.Days.Contains(d);
                    var chip = U.Box(U.T(names[d], 12, picked ? 1 : .6), picked ? "Acc" : "Bg", picked ? "Acc" : "Out", 999, 0);
                    chip.Padding = new Thickness(10, 5); chip.Margin = new Thickness(0, 0, 6, 6); chip.Hand();
                    chip.Click(() => {
                        if (p.Days.Count == 0) p.Days = new List<int> { 0, 1, 2, 3, 4, 5, 6 };
                        if (!p.Days.Remove(d)) p.Days.Add(d);
                        if (p.Days.Count == 7 || p.Days.Count == 0) p.Days.Clear(); // every day
                        Days();
                    });
                    days.Children.Add(chip);
                }
            }
            Days();
            sched.Children.Add(Row("Days", "All picked = every day", null));
            sched.Children.Add(days);
        }
        DrawSched();
        page.Children.Add(Card(sched,
            Switch("Start when the computer starts", "With \"Start with the computer\" on (below the farm list), this farm starts once Rhyolite has opened", p.OnStartup, on => p.OnStartup = on)));
        return page;
    }

    static void SaveIt(FarmPreset p) {
        p.Name = p.Name.Trim();
        if (p.Name == "") { W.Toast("Give the farm a name"); return; }
        if (p.Accounts.Count == 0) { W.Toast("Pick at least one account"); return; }
        if (p.Mode == "follow" ? p.FollowUser == 0 : p.Place == 0 && p.Link == "") { W.Toast(p.Mode == "follow" ? "Pick who to follow" : "Pick a game"); return; }
        if (p.OnStartup && !Autostart.On) W.Toast("Saved. Turn on \"Start with the computer\" too, for it to start when you log in");
        else W.Toast("Saved " + p.Name);
        Farm.Put(p); editing = null; Draw();
    }
}
