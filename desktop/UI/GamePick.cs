using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// picks a game for a running Roblox to join: saved games, groups' games, or a place ID / link typed in
public static class GamePick {
    static MainWindow W => MainWindow.I!;

    public static void Show(Control anchor, string who, Action<long, string> go) {
        var map = new Dictionary<string, long>();
        foreach (var (place, name, _) in AccountsPage.Games()) { var l = name + " · " + place; if (!map.ContainsValue(place)) map[l] = place; }
        foreach (var g in AccountsPage.Groups()) if (AccountsPage.GameOf(g) is var (gp, gn) && gp != 0 && !map.ContainsValue(gp)) map[(gn != "" ? gn : "Place " + gp) + " · " + gp] = gp;
        if (Games.ViewingPlace is { } vp && vp != 0 && !map.ContainsValue(vp)) map["Open in Games: " + (Games.Viewing ?? "") + " · " + vp] = vp;
        map["Place ID or game link…"] = -1;
        Menu.Show(anchor, map.Keys.ToList(), Array.Empty<string>(), pick => {
            var v = map[pick];
            if (v == -1) Avalonia.Threading.Dispatcher.UIThread.Post(() => Ask(who, go));
            else go(v, pick.Contains(" · ") ? pick[..pick.LastIndexOf(" · ")] : "");
            return null;
        });
    }

    static void Ask(string who, Action<long, string> go) {
        Border? o = null;
        void Close() => W.RootPanel.Children.Remove(o!);
        var box = new TextBox { Watermark = "Place ID or roblox.com game link", Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(9) };
        void Go() {
            var place = Launch.ParsePlace(box.Text ?? "");
            if (place <= 0) { W.Toast("That isn't a place ID or game link"); return; }
            Close(); go(place, "");
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); else if (e.Key == Key.Escape) Close(); };
        var card = U.Box(U.V(12, U.T("Join another game", 16, bold: true), U.T(who, 12, .6), box,
            U.Row(10, new Panel().Star(), U.Btn("Cancel", Close, height: 32), U.Btn("Join", Go, primary: true, height: 32))), "BgSolid", "Out", 16, 18);
        card.Width = 420; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = card };
        o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
        W.AddOverlay(o);
        Anim.In(card, 8, 1, 160);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => box.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// moves one running Roblox (toasts what happened)
    public static void Move(uint pid, long userId, string name, long place, string game) {
        W.Toast((Rejoin.CanTeleport(pid) ? "Teleporting " : "Moving ") + name + " to " + (game != "" ? game : "place " + place) + "…");
        Task.Run(async () => {
            try { var r = await Rejoin.Join(pid, userId, place); Avalonia.Threading.Dispatcher.UIThread.Post(() => W.Toast(name + ": " + r.ToLowerInvariant() + (r == "Teleporting" ? "" : " in the new game"))); }
            catch (Exception e) { Avalonia.Threading.Dispatcher.UIThread.Post(() => W.Toast(name + ": " + e.Message)); }
        });
    }
}
