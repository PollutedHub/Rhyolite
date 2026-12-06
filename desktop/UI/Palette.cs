using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The command palette (Ctrl+K / Cmd+K): type to jump to any page, settings page, account or farm, or to run an
/// action (close every Roblox, check accounts, updates…). Arrow keys + Enter, or click.
public static class CommandPalette {
    static MainWindow W => MainWindow.I!;
    sealed record Item(string Icon, string Title, string Sub, Action Run);
    static Border? open;

    static List<Item> Items() {
        var l = new List<Item>();
        void Go(string view) { W.S.View = view; W.RenderAll(); }
        foreach (var (v, t, i) in new[] { ("robloxes", "Instances", "layout-grid"), ("launched", "Launched", "monitor-play"), ("accounts", "Accounts", "users"), ("farm", "Farm", "sprout"), ("stats", "Stats", "chart-line"),
                     ("games", "Games", "gamepad-2"), ("install", "Installation", "download"), ("hub", "Script Hub", "scroll-text"), ("builder", "UI Builder", "layout-template"), ("guide", "Guide", "book-open"), ("editor", "Script editor", "file-code") })
            l.Add(new Item(i, t, "Page", () => Go(v)));
        foreach (var (id, label, icon) in Options.Pages) l.Add(new Item(icon, label, "Settings", () => { Options.Page = id; Settings.Open(); }));
        foreach (var a in AccountStore.All()) {
            var name = a.Display != "" ? a.Display : a.Name;
            l.Add(new Item("play", "Launch " + name, "@" + a.Name + (a.Tags.Count > 0 ? " · " + string.Join(" ", a.Tags.Select(t => "#" + t)) : ""), () => {
                W.Toast("Starting " + name + "…");
                _ = Task.Run(async () => { try { await AccountLauncher.Start(a, 0); } catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast(e.Message)); } });
            }));
        }
        foreach (var f in Farm.All()) {
            bool on = Farm.IsRunning(f.Id);
            l.Add(new Item(on ? "square" : "sprout", (on ? "Stop farm " : "Start farm ") + f.Name, $"{f.Accounts.Count} accounts", () => {
                try { if (on) Farm.Stop(f.Id); else Farm.Start(f.Id); W.Toast((on ? "Stopped " : "Starting ") + f.Name); } catch (Exception e) { W.Toast(e.Message); }
            }));
        }
        l.Add(new Item("x", "Close every Roblox", "Action", () => { foreach (var p in Manager.List()) try { Manager.Kill(p.Pid); } catch { } W.Toast("Closed every Roblox"); }));
        l.Add(new Item("refresh-cw", "Check every account", "Action", () => { W.Toast("Checking every account…"); _ = AccountApi.CheckAll(); }));
        l.Add(new Item("download", "Check for updates", "Action", () => _ = Core.Update.Check(true)));
        l.Add(new Item("bug", "Report a bug", "Action", () => CommunityUi.ReportBug()));
        l.Add(new Item("sparkles", "What's new", "Action", () => _ = CommunityUi.ShowWhatsNew("", true)));
        l.Add(new Item("palette", "Theme", "Settings", () => { Options.Page = "theme"; Settings.Open(); }));
        return l;
    }

    static int Score(Item it, string q) {
        if (q == "") return 1;
        var t = (it.Title + " " + it.Sub).ToLowerInvariant();
        if (t.StartsWith(q)) return 100; if (it.Title.ToLowerInvariant().Contains(q)) return 60; if (t.Contains(q)) return 40;
        // the letters in order (e.g. "ckac" for "Check accounts")
        int i = 0; foreach (var c in t) if (i < q.Length && c == q[i]) i++;
        return i == q.Length ? 10 : 0;
    }

    public static void Show() {
        if (open != null) { Close(); return; }
        var all = Items();
        var box = new TextBox { Watermark = "Go to a page, launch an account, start a farm…", Height = 40, MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 14 };
        var list = new StackPanel { Spacing = 2 };
        List<Item> shown = new(); int sel = 0;
        void Fill() {
            var q = (box.Text ?? "").Trim().ToLowerInvariant();
            shown = all.Select(x => (x, s: Score(x, q))).Where(x => x.s > 0).OrderByDescending(x => x.s).Take(9).Select(x => x.x).ToList();
            sel = Math.Clamp(sel, 0, Math.Max(0, shown.Count - 1));
            list.Children.Clear();
            for (int i = 0; i < shown.Count; i++) {
                var it = shown[i]; int idx = i;
                var row = U.Box(U.Row(10, Icons.Make(it.Icon, 15, i == sel ? "Acc" : "Font"), U.T(it.Title, 13).Star(), U.T(it.Sub, 11, .45)), i == sel ? "Main" : "BgSolid", i == sel ? "Acc" : "BgSolid", 8, 8);
                row.Hand(); row.Click(() => { Close(); it.Run(); });
                row.PointerEntered += (_, _) => { if (sel != idx) { sel = idx; Fill(); } };
                list.Children.Add(row);
            }
            if (shown.Count == 0) list.Children.Add(U.T("Nothing matches", 12, .5).Margin(8, 6, 0, 6));
        }
        box.TextChanged += (_, _) => { sel = 0; Fill(); };
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Down) { sel = Math.Min(sel + 1, shown.Count - 1); Fill(); e.Handled = true; }
            else if (e.Key == Key.Up) { sel = Math.Max(sel - 1, 0); Fill(); e.Handled = true; }
            else if (e.Key == Key.Enter && shown.Count > 0) { var it = shown[sel]; Close(); it.Run(); e.Handled = true; }
        };
        Fill();
        var hint = U.T((OperatingSystem.IsMacOS() ? "⌘K" : "Ctrl+K") + " opens this anywhere · ↑↓ to pick · Enter to go · Esc to close", 10, .4);
        var card = U.Box(U.V(8, box, list, hint), "BgSolid", "Out", 14, 12);
        card.Width = 560; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Top; card.Margin = new Thickness(0, 90, 0, 0);
        open = new Border { Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), Child = card };
        open.PointerPressed += (_, e) => { if (e.Source == open) Close(); };
        W.AddOverlay(open); Anim.In(card, 6, 1, 140);
        Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Loaded);
    }
    static void Close() { if (open != null) { W.RootPanel.Children.Remove(open); open = null; } }
}
