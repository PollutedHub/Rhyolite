using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Installation > Accounts: the account launcher. Sign in once, then start Roblox as any saved account.
public static class AccountsTab {
    static MainWindow W => MainWindow.I!;
    static CancellationTokenSource? signing;
    static string status = "";
    static bool pasting;
    static string removeKey = ""; static DateTime removeAt;
    static string place = Prefs.Get("accountsPlace");

    public static void Fill(StackPanel p, Action redraw) {
        p.Children.Add(AddCard(redraw));
        p.Children.Add(PlaceCard());
        var list = AccountStore.All();
        var label = U.T("SAVED ACCOUNTS", 11, .5, bold: true); label.LetterSpacing = .8; label.Margin = new Thickness(2, 12, 0, 4);
        p.Children.Add(label);
        if (list.Count == 0) { p.Children.Add(U.T("No accounts yet. Press Add account, sign in, and it's saved here.", 13, .5, wrap: true)); return; }
        var grid = new CardGrid(320, 10);
        foreach (var a in list) grid.Children.Add(AccountCard(a, redraw));
        p.Children.Add(grid);
    }

    static Border AddCard(Action redraw) {
        var col = new StackPanel { Spacing = 10 };
        if (signing != null) {
            col.Children.Add(U.Row(10, Icons.Make("log-in", 18, "Acc"), U.T(status, 13, wrap: true).Star(), U.Btn("Cancel", () => signing?.Cancel(), height: 30)));
        } else {
            var add = U.Btn("Add account", () => {
                if (!AccountLauncher.HasBrowser) { W.Toast("No Chrome, Edge or Brave found. Use Paste cookie"); return; }
                signing = new CancellationTokenSource(); status = "Opening the sign-in window…"; var cts = signing; redraw();
                Task.Run(async () => {
                    try {
                        var acc = await AccountLauncher.SignIn(s => Dispatcher.UIThread.Post(() => status = s), cts.Token);
                        Dispatcher.UIThread.Post(() => W.Toast("Saved " + (acc.Display != "" ? acc.Display : acc.Name)));
                    } catch (OperationCanceledException) { }
                    catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast(e.Message)); }
                    Dispatcher.UIThread.Post(() => { signing = null; redraw(); });
                });
            }, primary: true, height: 34, icon: "user-plus", tip: "Opens Roblox's login page in a clean window. Sign in there and the account is saved");
            var paste = U.Btn("Paste cookie", () => { pasting = !pasting; redraw(); }, height: 34, icon: "key-round", tip: "Add an account from its .ROBLOSECURITY cookie");
            col.Children.Add(U.H(8, add, paste));
            if (pasting) {
                var box = new TextBox { PasswordChar = '•', Watermark = "Paste the .ROBLOSECURITY cookie", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
                var save = U.Btn("Save", () => {
                    var text = box.Text ?? ""; if (text.Trim() == "") return;
                    Task.Run(async () => {
                        try { var acc = await AccountLauncher.AddCookie(text); Dispatcher.UIThread.Post(() => { pasting = false; W.Toast("Saved " + (acc.Display != "" ? acc.Display : acc.Name)); redraw(); }); }
                        catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast(e.Message)); }
                    });
                }, primary: true, height: 34);
                col.Children.Add(U.Row(8, box.Star(), save));
            }
        }
        col.Children.Add(U.T("Logins are saved encrypted on this computer, and never leave it except to sign in to Roblox.", 11, .45, wrap: true));
        return U.Box(col, "Main", "Out", 12, 14);
    }

    static Border PlaceCard() {
        var box = new TextBox { Text = place, Watermark = "Place ID or game link to join (empty: your Groups launch target)", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
        box.TextChanged += (_, _) => { place = box.Text ?? ""; Prefs.Set("accountsPlace", place); };
        return U.Box(U.V(8, U.T("Join", 13, .7, bold: true), box), "Main", "Out", 12, 14);
    }

    static long PlaceId() {
        var id = Launch.ParsePlace(place);
        if (id == 0 && Data.All["target"] is JsonObject t) id = Launch.ParsePlace(t.Str("place"));
        return id;
    }

    static Control AccountCard(SavedAccount a, Action redraw) {
        var name = a.Display != "" ? a.Display : a.Name;
        var sub = "@" + a.Name + (a.LastUsed > a.Added ? " · used " + Ago(a.LastUsed) : "");
        var av = Launched.RemoteImage(RobloxWeb.Avatar(a.UserId), 44, 22);
        var del = U.Box(Icons.Make("trash-2", 15, "Font"), "Bg", "Out", 8); del.Width = del.Height = 30; del.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        del.PointerEntered += (_, _) => del.Edge("Risky"); del.PointerExited += (_, _) => del.Edge("Out");
        del.Click(() => {
            var key = "rm" + a.UserId;
            if (removeKey == key && (DateTime.UtcNow - removeAt).TotalSeconds < 3) { removeKey = ""; AccountStore.Remove(a.UserId); redraw(); return; }
            removeKey = key; removeAt = DateTime.UtcNow; W.Toast("Click the bin again to remove " + name);
        }).Tip("Remove this account");
        var go = U.Btn("Launch", () => {
            var id = PlaceId(); if (id == 0) { W.Toast("Enter a place ID above first"); return; }
            W.Toast("Starting Roblox as " + name + "…");
            Task.Run(async () => {
                try { await AccountLauncher.Start(a, id); Dispatcher.UIThread.Post(redraw); }
                catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast(e.Message)); }
            });
        }, primary: true, height: 32, icon: "play", tip: "Start Roblox signed in as this account");
        var head = U.Row(10, av, U.V(1, U.T(U.Clean(name), 14, bold: true), U.T(U.Clean(sub), 11, .5)).Star(), del);
        return U.Box(U.V(12, head, go), "Main", "Out", 12, 12);
    }

    static string Ago(DateTime t) {
        var d = DateTime.UtcNow - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? (int)d.TotalMinutes + " min ago" : d.TotalDays < 1 ? (int)d.TotalHours + " h ago" : (int)d.TotalDays + " d ago";
    }
}
