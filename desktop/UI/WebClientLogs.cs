using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// A floating window per running WebClient: live game-state inspector tree
/// pulled from the game-tap sidecar rhyoblox publishes. Shows self, Players
/// (with each player's CFrame, health, team, distance), and UIs on screen.
/// One window per pid; reopening brings the existing one to the front.
public static class WebClientLogs {
    sealed class Panel {
        public uint Pid;
        public Window? Win;
        public StackPanel? Tree;
        public TextBlock? Head;
        public bool Paused;
        public Button? PauseBtn;
        public HashSet<string> Expanded = new() { "self", "players", "uis" };
        public double LastTs;
    }
    static readonly Dictionary<uint, Panel> open = new();
    static bool hooked;

    public static void Open(uint pid) {
        if (open.TryGetValue(pid, out var existing) && existing.Win != null) { existing.Win.Activate(); return; }
        var r = WebClient.Of(pid); if (r == null) return;
        var p = new Panel { Pid = pid };
        open[pid] = p;

        p.Head = new TextBlock { Text = HeadText(r, null), FontSize = 12, Opacity = .7, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
        p.Tree = new StackPanel { Spacing = 1 };
        var scroll = new ScrollViewer { Content = p.Tree, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        p.PauseBtn = new Button { Content = "Pause", Height = 28, Padding = new Thickness(10, 0) };
        p.PauseBtn.Click += (_, _) => { p.Paused = !p.Paused; p.PauseBtn.Content = p.Paused ? "Resume" : "Pause"; };
        var expandAll = new Button { Content = "Expand all", Height = 28, Padding = new Thickness(10, 0) };
        expandAll.Click += (_, _) => { p.Expanded.Add("*"); Rebuild(p, WebClient.Of(p.Pid)); };
        var collapseAll = new Button { Content = "Collapse all", Height = 28, Padding = new Thickness(10, 0) };
        collapseAll.Click += (_, _) => { p.Expanded.Clear(); Rebuild(p, WebClient.Of(p.Pid)); };
        var copyBtn = new Button { Content = "Copy snapshot", Height = 28, Padding = new Thickness(10, 0) };
        copyBtn.Click += (_, _) => { _ = MainWindow.I?.Clipboard?.SetTextAsync(DumpText(WebClient.Of(p.Pid))); };

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        bar.Children.Add(p.PauseBtn); bar.Children.Add(expandAll); bar.Children.Add(collapseAll); bar.Children.Add(copyBtn);

        var top = new StackPanel { Spacing = 4 };
        top.Children.Add(p.Head); top.Children.Add(bar);
        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
        dock.Children.Add(scroll);

        var who = r.Name != "" ? r.Name : ("Account " + r.UserId);
        p.Win = new Window {
            Title = "WebClient · Game inspector · " + who + " · pid " + pid,
            Width = 640, Height = 560,
            Content = dock,
            ShowInTaskbar = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        p.Win.Closed += (_, _) => { open.Remove(pid); };
        if (MainWindow.I != null) p.Win.Show(MainWindow.I); else p.Win.Show();

        WebClient.EnsureTapWatch();
        if (!hooked) { hooked = true; WebClient.TapChanged += OnTapChanged; }
        Rebuild(p, r);
    }

    static void OnTapChanged() {
        Dispatcher.UIThread.Post(() => {
            foreach (var p in open.Values) {
                if (p.Paused) continue;
                var r = WebClient.Of(p.Pid); if (r == null) continue;
                var ts = r.Tap?.Ts ?? 0;
                if (ts == p.LastTs) continue;
                p.LastTs = ts;
                Rebuild(p, r);
            }
        });
    }

    /* ---------- tree rendering ---------- */

    static void Rebuild(Panel p, WebClient.Run? r) {
        if (p.Tree == null || p.Head == null || r == null) return;
        var snap = r.Tap;
        p.Head.Text = HeadText(r, snap);
        p.Tree.Children.Clear();
        if (snap == null) {
            p.Tree.Children.Add(Dim("Waiting for " + r.GameTapPath));
            p.Tree.Children.Add(Dim("Sidecar appears once rhyoblox_tap.dll fills in state; next log line will say 'first sidecar write ok'."));
            return;
        }
        p.Tree.Children.Add(Section(p, "self", SelfTitle(snap), SelfRows(snap)));
        p.Tree.Children.Add(Section(p, "players", "Players (" + snap.Players.Count + ")", PlayersRows(p, snap)));
        p.Tree.Children.Add(Section(p, "uis", "UIs (" + snap.Uis.Count + ")", UisRows(p, snap)));
    }

    static Control Section(Panel p, string key, string title, List<Control> rows) {
        bool exp = p.Expanded.Contains("*") || p.Expanded.Contains(key);
        var chev = new TextBlock { Text = exp ? "▾" : "▸", Width = 14, Opacity = .55, FontSize = 12 };
        var head = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold };
        var headRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 6, 0, 2) };
        headRow.Children.Add(chev); headRow.Children.Add(head);
        var border = new Border { Child = headRow, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        border.PointerPressed += (_, _) => { if (exp) { p.Expanded.Remove("*"); p.Expanded.Remove(key); } else p.Expanded.Add(key); Rebuild(p, WebClient.Of(p.Pid)); };
        var col = new StackPanel { Spacing = 1 };
        col.Children.Add(border);
        if (exp) {
            var body = new StackPanel { Spacing = 1, Margin = new Thickness(18, 0, 0, 2) };
            foreach (var row in rows) body.Children.Add(row);
            col.Children.Add(body);
        }
        return col;
    }

    static Control Child(Panel p, string key, string title, List<Control> rows) {
        bool exp = p.Expanded.Contains("*") || p.Expanded.Contains(key);
        var chev = new TextBlock { Text = exp ? "▾" : "▸", Width = 12, Opacity = .55, FontSize = 11 };
        var head = new TextBlock { Text = title, FontSize = 12 };
        var headRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        headRow.Children.Add(chev); headRow.Children.Add(head);
        var border = new Border { Child = headRow, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Padding = new Thickness(0, 1, 0, 1) };
        border.PointerPressed += (_, _) => { if (exp) p.Expanded.Remove(key); else p.Expanded.Add(key); Rebuild(p, WebClient.Of(p.Pid)); };
        var col = new StackPanel { Spacing = 1 };
        col.Children.Add(border);
        if (exp) {
            var body = new StackPanel { Spacing = 1, Margin = new Thickness(14, 0, 0, 0) };
            foreach (var row in rows) body.Children.Add(row);
            col.Children.Add(body);
        }
        return col;
    }

    static Control Prop(string name, string value) {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 1, 0, 1) };
        sp.Children.Add(new TextBlock { Text = name, FontSize = 12, Opacity = .6, MinWidth = 90 });
        sp.Children.Add(new TextBlock { Text = value, FontSize = 12, FontFamily = Mono });
        return sp;
    }
    static Control Dim(string s) => new TextBlock { Text = s, FontSize = 12, Opacity = .55, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
    static readonly FontFamily Mono = new(System.OperatingSystem.IsWindows() ? "Consolas" : "avares://RhyoliteLoader/Assets#Roboto Mono");

    /* ---------- section bodies ---------- */

    static string SelfTitle(WebClient.TapSnapshot s) {
        var name = s.SelfName != "" ? s.SelfName : "(unknown)";
        var tag = s.SelfStale ? " [stale]" : "";
        return "self · " + name + tag;
    }

    static List<Control> SelfRows(WebClient.TapSnapshot s) {
        var rows = new List<Control>();
        rows.Add(Prop("name", s.SelfName != "" ? s.SelfName : "(unknown)"));
        rows.Add(Prop("user_id", s.SelfUserId > 0 ? s.SelfUserId.ToString() : "(none)"));
        rows.Add(Prop("health", s.SelfHealth >= 0 ? s.SelfHealth.ToString("0.00", CultureInfo.InvariantCulture) : "(none)"));
        if (s.SelfCFrame != null) {
            rows.Add(CFrameBlock("cframe", s.SelfCFrame));
        } else {
            rows.Add(Prop("cframe", "null"));
        }
        return rows;
    }

    static List<Control> PlayersRows(Panel p, WebClient.TapSnapshot s) {
        var rows = new List<Control>();
        if (s.Players.Count == 0) {
            rows.Add(Dim("No players reported yet. Needs the engine-side decoder in rhyoblox_tap.dll."));
            return rows;
        }
        for (int i = 0; i < s.Players.Count; i++) {
            var pl = s.Players[i];
            var inner = new List<Control>();
            inner.Add(Prop("name", pl.Name));
            if (pl.UserId > 0) inner.Add(Prop("user_id", pl.UserId.ToString()));
            if (pl.Team != "") inner.Add(Prop("team", pl.Team));
            if (pl.Health >= 0) inner.Add(Prop("health", pl.Health.ToString("0", CultureInfo.InvariantCulture)));
            if (pl.Distance >= 0) inner.Add(Prop("distance", pl.Distance.ToString("0.0", CultureInfo.InvariantCulture)));
            if (pl.CFrame != null) inner.Add(CFrameBlock("cframe", pl.CFrame));
            rows.Add(Child(p, "players." + i, pl.Name + (pl.UserId > 0 ? "  [" + pl.UserId + "]" : ""), inner));
        }
        return rows;
    }

    static List<Control> UisRows(Panel p, WebClient.TapSnapshot s) {
        var rows = new List<Control>();
        if (s.Uis.Count == 0) {
            rows.Add(Dim("No UIs reported yet. Needs the engine-side UI-batch tap in rhyoblox_tap.dll."));
            return rows;
        }
        for (int i = 0; i < s.Uis.Count; i++) {
            var u = s.Uis[i];
            var inner = new List<Control>();
            if (u.Class != "") inner.Add(Prop("class", u.Class));
            inner.Add(Prop("visible", u.Visible ? "true" : "false"));
            if (u.AbsW > 0 || u.AbsH > 0) {
                inner.Add(Prop("abs_pos", "(" + u.AbsX + ", " + u.AbsY + ")"));
                inner.Add(Prop("abs_size", u.AbsW + " x " + u.AbsH));
            }
            if (u.Text != "") inner.Add(Prop("text", u.Text.Length > 120 ? u.Text.Substring(0, 117) + "…" : u.Text));
            var prefix = u.Visible ? "● " : "○ ";
            rows.Add(Child(p, "uis." + i, prefix + u.Name + (u.Class != "" ? "  [" + u.Class + "]" : ""), inner));
        }
        return rows;
    }

    /* ---------- cframe decomposition ---------- */

    static Control CFrameBlock(string label, double[] m) {
        // row-major world-from-local: translation at 3,7,11; basis in columns 0..2
        var pos = new[] { m[3], m[7], m[11] };
        // local axes (columns of the 3x3 rotation): right=col0, up=col1, -look=col2 (Roblox is -Z forward)
        var right  = new[] { m[0], m[4], m[8]  };
        var up     = new[] { m[1], m[5], m[9]  };
        var look   = new[] { -m[2], -m[6], -m[10] };
        var sp = new StackPanel { Spacing = 1 };
        sp.Children.Add(Prop("position", Fmt3(pos)));
        sp.Children.Add(Prop("look", Fmt3(look)));
        sp.Children.Add(Prop("right", Fmt3(right)));
        sp.Children.Add(Prop("up", Fmt3(up)));
        sp.Children.Add(Prop("matrix", "[" + string.Join(", ", m.Select(x => x.ToString("0.000", CultureInfo.InvariantCulture))) + "]"));
        var exp = new Expander { Header = label, Content = sp, IsExpanded = true, Padding = new Thickness(0), Margin = new Thickness(0) };
        return exp;
    }
    static string Fmt3(double[] v) => "(" + v[0].ToString("0.00", CultureInfo.InvariantCulture) + ", " + v[1].ToString("0.00", CultureInfo.InvariantCulture) + ", " + v[2].ToString("0.00", CultureInfo.InvariantCulture) + ")";

    /* ---------- header + copy ---------- */

    static string HeadText(WebClient.Run r, WebClient.TapSnapshot? snap) {
        var sb = new StringBuilder();
        sb.Append("state ").Append(r.State);
        if (snap != null) {
            sb.Append("  ·  tap: ");
            sb.Append(snap.Loaded ? "loaded" : "not loaded");
            if (snap.Source != "") sb.Append(" (").Append(snap.Source).Append(')');
            if (snap.Error != "")  sb.Append("  ·  error: ").Append(snap.Error);
            sb.Append("  ·  ts ").Append(TimeFromEpoch(snap.Ts));
        } else {
            sb.Append("  ·  no sidecar yet");
        }
        return sb.ToString();
    }

    static string TimeFromEpoch(double ts) {
        if (ts <= 0) return "?";
        return System.DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000)).LocalDateTime.ToString("HH:mm:ss.fff");
    }

    static string DumpText(WebClient.Run? r) {
        if (r == null || r.Tap == null) return "(no snapshot)";
        var s = r.Tap; var sb = new StringBuilder();
        sb.AppendLine("self:");
        sb.AppendLine("  name = " + s.SelfName);
        sb.AppendLine("  user_id = " + s.SelfUserId);
        sb.AppendLine("  health = " + s.SelfHealth.ToString("0.0", CultureInfo.InvariantCulture));
        if (s.SelfCFrame != null) {
            sb.AppendLine("  cframe.position = " + Fmt3(new[] { s.SelfCFrame[3], s.SelfCFrame[7], s.SelfCFrame[11] }));
            sb.AppendLine("  cframe.matrix = [" + string.Join(", ", s.SelfCFrame.Select(x => x.ToString("0.000", CultureInfo.InvariantCulture))) + "]");
        }
        sb.AppendLine("players (" + s.Players.Count + "):");
        foreach (var p in s.Players) {
            sb.AppendLine("  " + p.Name + (p.UserId > 0 ? " [" + p.UserId + "]" : ""));
            if (p.CFrame != null) sb.AppendLine("    position = " + Fmt3(new[] { p.CFrame[3], p.CFrame[7], p.CFrame[11] }));
            if (p.Health >= 0) sb.AppendLine("    health = " + p.Health.ToString("0", CultureInfo.InvariantCulture));
            if (p.Distance >= 0) sb.AppendLine("    distance = " + p.Distance.ToString("0.0", CultureInfo.InvariantCulture));
        }
        sb.AppendLine("uis (" + s.Uis.Count + "):");
        foreach (var u in s.Uis) {
            sb.AppendLine("  " + (u.Visible ? "visible " : "hidden  ") + u.Name + "  [" + u.Class + "]  (" + u.AbsX + "," + u.AbsY + " " + u.AbsW + "x" + u.AbsH + ")" + (u.Text != "" ? "  \"" + u.Text + "\"" : ""));
        }
        return sb.ToString();
    }
}
