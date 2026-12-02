using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Media;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The bell: notifications (kept between runs, newest first) and the update, if there is one.
public static class Notifications {
    static MainWindow W => MainWindow.I!;
    static Border? panel; static StackPanel? list;
    public static Border Badge = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0) };
    public static JsonObject? Update;          // the update message (stage 6 fills this in)
    public static Action<Control>? DrawUpdate;  // draws the update's row
    public static Control? PanelIfOpen => panel?.IsVisible == true ? panel : null;
    static JsonArray Items => Prefs.Data["notifs"] as JsonArray ?? (JsonArray)(Prefs.Data["notifs"] = new JsonArray());

    public static void Init() { Badge.Bg("Acc"); Refresh(); }

    public static void Notify(string title, string text, bool unread = true) {
        Items.Insert(0, new JsonObject { ["title"] = title, ["text"] = text, ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["unread"] = unread });
        while (Items.Count > 30) Items.RemoveAt(Items.Count - 1);
        Prefs.Save(); Refresh();
    }
    /// an "alert" from the app (over / under a limit, RAM cleared), unless switched off in App settings
    public static void Alert(JsonObject m) {
        if (Data.Options["alerts"] is JsonObject o && o[m.Str("kind")] is JsonValue v && v.TryGetValue<bool>(out var on) && !on) return;
        Notify(m.Str("title"), m.Str("text"));
        W.Toast(m.Str("title") + (m.Str("text") is { Length: > 0 } t ? " · " + t : ""));
    }

    public static void Refresh() {
        Badge.IsVisible = Items.OfType<JsonObject>().Any(n => n.Bool("unread")) || Update?.Str("state") == "available";
        if (list == null) return;
        list.Children.Clear();
        if (Update != null && DrawUpdate != null) { var u = new StackPanel(); DrawUpdate(u); if (u.Children.Count > 0) list.Children.Add(Item(u)); }
        foreach (var n in Items.OfType<JsonObject>()) {
            var t = U.H(6); if (n.Bool("unread")) { var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4) }; dot.Bg("Acc"); t.Children.Add(dot); }
            t.Children.Add(U.T(U.Clean(n.Str("title")), 13, bold: true, wrap: true));
            var col = U.V(3, t);
            if (n.Str("text") != "") col.Children.Add(U.T(U.Clean(n.Str("text")), 12, .7, wrap: true));
            col.Children.Add(U.T(DateTimeOffset.FromUnixTimeMilliseconds(n.Long("at")).ToLocalTime().ToString("g"), 11, .4));
            list.Children.Add(Item(col));
        }
        if (list.Children.Count == 0) list.Children.Add(U.T("Nothing new", 13, .5).Margin(12, 12, 12, 12));
    }
    static Control Item(Control c) { var b = new Border { Child = c, Padding = new Thickness(12, 10), BorderThickness = new Thickness(0, 0, 0, 1) }; b.Edge("Out"); return b; }

    public static void Toggle() {
        if (panel == null) {
            list = new StackPanel();
            var clear = U.Btn("Clear", () => { Items.Clear(); Prefs.Save(); Refresh(); }, height: 26);
            var head = new Border { Child = U.Row(8, U.T("Notifications", 14, bold: true).Star(), clear), Padding = new Thickness(12, 10), BorderThickness = new Thickness(0, 0, 0, 1) }; head.Edge("Out");
            var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(new ScrollViewer { Content = list });
            panel = U.Box(dock, "Bg", "Out", 14);
            panel.Width = 340; panel.MaxHeight = 520; panel.HorizontalAlignment = HorizontalAlignment.Right; panel.VerticalAlignment = VerticalAlignment.Top; panel.Margin = new Thickness(0, 52, 12, 0);
            panel.BoxShadow = BoxShadows.Parse("0 18 50 0 #99000000");
            panel.IsVisible = false;
            W.AddOverlay(panel);
            W.AddHandler(InputElement.PointerPressedEvent, (_, e) => {
                if (panel.IsVisible && e.Source is Visual v && !panel.IsVisualAncestorOf(v) && v != panel && !(BellPill?.IsVisualAncestorOf(v) ?? false)) panel.IsVisible = false;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
        panel.IsVisible = !panel.IsVisible;
        if (panel.IsVisible) {
            Refresh();
            Avalonia.Threading.DispatcherTimer.RunOnce(() => { foreach (var n in Items.OfType<JsonObject>()) n["unread"] = false; Prefs.Save(); Badge.IsVisible = Update?.Str("state") == "available"; }, TimeSpan.FromMilliseconds(1500));
        }
    }
    public static Control? BellPill;
}
