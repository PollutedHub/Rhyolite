using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Misc tab's Remote Spy panel. Streams FireServer / InvokeServer / Fire / Invoke
/// calls captured by the bridge's __namecall hook. Keeps a rolling window of the
/// last 1000 calls across every live MiscClient session.
public static class MiscSpy {
    static MainWindow W => MainWindow.I!;
    static readonly FontFamily Mono = new("avares://RhyoliteLoader/Assets#Roboto Mono");
    static Panel? host;
    static StackPanel? rows;
    static ScrollViewer? scroll;
    static TextBlock? countText;
    static readonly List<MiscBridge.SpyEvent> recent = new();
    static readonly object gate = new();
    static bool hooked;
    static string filterText = Prefs.Get("miscSpyFilter", "");
    /// "all" or a session id filter
    static int filterSession;
    static bool paused;

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            MiscBridge.SpyCall += c => Dispatcher.UIThread.Post(() => {
                if (paused) return;
                lock (gate) {
                    recent.Add(c);
                    if (recent.Count > 1000) recent.RemoveRange(0, recent.Count - 1000);
                }
                if (Here) AppendRow(c);
            });
        }
        Draw();
        return host;
    }
    static bool Here => host?.GetVisualRoot() != null && W.S.View == "misc";

    static void Draw() {
        if (host == null) return;
        host.Children.Clear();

        var filterBox = new TextBox {
            Text = filterText, Watermark = "Filter by path substring (e.g. Purchase)",
            Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center
        };
        filterBox.TextChanged += (_, _) => { filterText = filterBox.Text ?? ""; Prefs.Set("miscSpyFilter", filterText); RebuildRows(); };

        var pauseBtn = U.Btn(paused ? "Resume" : "Pause", () => { paused = !paused; Draw(); }, primary: !paused, icon: paused ? "play" : "square", height: 30);
        var clearBtn = U.Btn("Clear", () => { lock (gate) recent.Clear(); RebuildRows(); }, risky: true, icon: "trash", height: 30);

        // session filter
        var sessCombo = new ComboBox { MinWidth = 160, Height = 30, PlaceholderText = "All sessions" };
        sessCombo.Items.Add(new ComboBoxItem { Content = "All sessions", Tag = 0 });
        foreach (var s in MiscClient.All().Where(x => x.HasBridge)) {
            sessCombo.Items.Add(new ComboBoxItem { Content = $"@{s.Account} · s{s.Id}", Tag = s.Id });
        }
        for (int i = 0; i < sessCombo.Items.Count; i++) {
            if (sessCombo.Items[i] is ComboBoxItem ci && (int)(ci.Tag ?? 0) == filterSession) { sessCombo.SelectedIndex = i; break; }
        }
        sessCombo.SelectionChanged += (_, _) => {
            if (sessCombo.SelectedItem is ComboBoxItem ci) { filterSession = (int)(ci.Tag ?? 0); RebuildRows(); }
        };

        countText = U.T(Snapshot().Count + " calls", 11, .55);
        var bar = U.Row(8, U.T("Remote Spy", 16, bold: true), filterBox.Star(), sessCombo, pauseBtn, clearBtn);

        rows = new StackPanel { Spacing = 1, Margin = new Thickness(12, 8) };
        scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var box = U.Box(scroll, "Bg", "Out", 10);

        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(0, 0, 0, 12) };
        bar.Margin = new Thickness(0, 0, 0, 8); countText.Margin = new Thickness(2, 0, 0, 8);
        Grid.SetRow(bar, 0); Grid.SetRow(countText, 1); Grid.SetRow(box, 2);
        g.Children.Add(bar); g.Children.Add(countText); g.Children.Add(box);
        host.Children.Add(g);

        RebuildRows();
    }

    static List<MiscBridge.SpyEvent> Snapshot() {
        List<MiscBridge.SpyEvent> snap;
        lock (gate) snap = recent.ToList();
        return snap;
    }

    static void RebuildRows() {
        if (rows == null) return;
        rows.Children.Clear();
        var needle = filterText?.Trim() ?? "";
        foreach (var c in Snapshot()) {
            if (filterSession != 0 && c.SessionId != filterSession) continue;
            if (needle.Length > 0 && !c.Path.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
            AppendRow(c);
        }
        if (countText != null) countText.Text = rows.Children.Count + " calls";
    }

    static void AppendRow(MiscBridge.SpyEvent c) {
        try {
            if (rows == null) return;
            if (filterSession != 0 && c.SessionId != filterSession) return;
            var needle = filterText?.Trim() ?? "";
            if (needle.Length > 0 && !c.Path.Contains(needle, StringComparison.OrdinalIgnoreCase)) return;
            var kindColor = c.Kind switch {
                "FireServer" => "#9ed4ff",
                "InvokeServer" => "#ffd59e",
                "Fire" => "#a0a0ff",
                "Invoke" => "#ffb0b0",
                _ => "#cccccc",
            };
            var time = c.At.ToLocalTime().ToString("HH:mm:ss.fff");
            var timeTb = U.T(time, 11, .45, fg: "Font");
            var kindTb = U.T(c.Kind, 11, 1);
            kindTb.Margin = new Thickness(4, 0, 0, 0);
            kindTb.Foreground = new SolidColorBrush(Color.Parse(kindColor));
            var pathTb = U.T(c.Path, 12, .9, bold: true);
            var argsTb = U.T(c.Args, 11, .75, wrap: false);
            var line = U.H(10, timeTb, kindTb, pathTb, argsTb);
            var row = new Border { Padding = new Thickness(8, 4), Child = line };
            rows.Children.Add(row);
            while (rows.Children.Count > 1000) rows.Children.RemoveAt(0);
            if (countText != null) countText.Text = rows.Children.Count + " calls";
            Dispatcher.UIThread.Post(() => scroll?.ScrollToEnd(), DispatcherPriority.Background);
        } catch { /* one bad row shouldn't crash the spy */ }
    }
}
