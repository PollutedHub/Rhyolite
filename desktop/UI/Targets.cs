using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Which connected accounts (bridges) Load UI and the script editor go to: one, several (Ctrl+click
/// adds or removes one), or all. The first one picked is the one the app shows (its UIs and OffLoads).
public static class Targets {
    static MainWindow W => MainWindow.I!;
    public static bool All;
    static readonly List<int> picked = new();
    public static event Action? Changed;

    static List<Device> Devs => W.S.Devices.OrderBy(d => d.Id).ToList();
    /// the accounts things go to (at least the one shown, when any is connected)
    public static List<Device> Chosen() {
        var all = Devs;
        if (All) return all;
        var l = all.Where(d => picked.Contains(d.Id)).OrderBy(d => picked.IndexOf(d.Id)).ToList();
        if (l.Count == 0 && all.FirstOrDefault(d => d.Active) is { } a) l.Add(a);
        return l;
    }
    static string Who(Device d) => d.Player is { Length: > 0 } and not "?" ? "@" + d.Player : "Device " + d.Id;
    public static string Label() {
        var c = Chosen();
        return All && c.Count > 1 ? "All accounts" : c.Count == 0 ? "No account" : c.Count == 1 ? Who(c[0]) : c.Count + " accounts";
    }

    /// the pill that opens the list (put one wherever a choice is needed; they all share it)
    public static Border Pill(double height = 34) {
        var text = U.T(Label(), 13);
        var pill = U.Pill(U.H(7, Icons.Make("users", 15, "Font"), text, Icons.Make("chevron-down", 13, "Font")), null, "Which account Load UI and the editor go to · Ctrl+click picks more than one");
        pill.Height = height;
        void Refresh() => text.Text = Label();
        Changed += Refresh;
        pill.DetachedFromVisualTree += (_, _) => Changed -= Refresh;
        pill.Click(() => Open(pill));
        return pill;
    }

    static Popup? open;
    static void Open(Control anchor) {
        open?.Close();
        var list = new StackPanel { Spacing = 2 };
        void Draw() {
            list.Children.Clear();
            var devs = Devs; var chosen = Chosen().Select(d => d.Id).ToHashSet();
            if (devs.Count == 0) { list.Children.Add(U.T("No account connected (run the bridge in Roblox)", 12, .6).Margin(8, 6, 8, 6)); return; }
            list.Children.Add(Row("All accounts", All, null, "users"));
            foreach (var d in devs) list.Children.Add(Row(Who(d) + (d.Executor != "" ? "  ·  " + d.Executor : ""), !All && chosen.Contains(d.Id), d, "user"));
            list.Children.Add(U.T("Ctrl+click to pick more than one", 11, .45).Margin(8, 6, 8, 2));
        }
        Border Row(string text, bool on, Device? d, string icon) {
            var check = Icons.Make("check", 14, "Acc"); check.Opacity = on ? 1 : 0;
            var r = new Border { Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
                Child = U.Row(8, Icons.Make(icon, 14, on ? "Acc" : "Font"), U.T(text, 13, on ? 1 : .8, fg: on ? "Acc" : "Font").Star(), check) };
            r.PointerEntered += (_, _) => r.Bg("MainHalf"); r.PointerExited += (_, _) => r.Background = Brushes.Transparent;
            r.PointerReleased += (_, e) => {
                e.Handled = true;
                bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
                if (d == null) { All = true; picked.Clear(); Done(close: true); return; }
                if (ctrl) {
                    if (All) { All = false; picked.Clear(); picked.AddRange(Chosen().Select(x => x.Id)); }
                    var cur = Chosen().Select(x => x.Id).ToList();
                    picked.Clear(); picked.AddRange(cur);
                    if (picked.Contains(d.Id)) { if (picked.Count > 1) picked.Remove(d.Id); } else picked.Add(d.Id);
                    Done(close: false); Draw(); return;
                }
                All = false; picked.Clear(); picked.Add(d.Id); Done(close: true);
            };
            return r;
        }
        Draw();
        var box = U.Box(new ScrollViewer { Content = list, MaxHeight = 320 }, "BgSolid", "Out", 10, 4);
        box.MinWidth = Math.Max(anchor.Bounds.Width, 240);
        box.BoxShadow = BoxShadows.Parse("0 12 30 0 #80000000");
        var pop = new Popup { PlacementTarget = anchor, Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 4, IsLightDismissEnabled = true, Child = box };
        pop.Closed += (_, _) => { W.RootPanel.Children.Remove(pop); if (open == pop) open = null; };
        W.RootPanel.Children.Add(pop);
        open = pop; pop.IsOpen = true;
        Anim.In(box, -4, 1, 120);
    }
    static void Done(bool close) {
        // the first one picked is the one shown in the app (its UIs, its OffLoads)
        var first = Chosen().FirstOrDefault();
        if (first != null && !first.Active) W.Send(new System.Text.Json.Nodes.JsonObject { ["type"] = "useDevice", ["id"] = first.Id });
        Changed?.Invoke();
        if (close) open?.Close();
    }
    public static void DevicesChanged() {
        var ids = Devs.Select(d => d.Id).ToHashSet();
        picked.RemoveAll(i => !ids.Contains(i));
        Changed?.Invoke();
    }
}
