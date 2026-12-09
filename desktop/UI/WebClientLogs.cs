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

/// A floating window per running WebClient: live log of the game-tap sidecar
/// (self CFrame, players, UIs on screen). One window per pid; reopening while
/// it's already open just brings it to the front.
public static class WebClientLogs {
    sealed class Panel {
        public uint Pid;
        public Window? Win;
        public TextBox? View;
        public Button? PauseBtn;
        public TextBlock? Head;
        public StringBuilder Buf = new();
        public bool Paused;
        public double LastTs;
        public string LastSelfSig = "", LastPlayersSig = "", LastUisSig = "";
        public int LineCount;
    }
    static readonly Dictionary<uint, Panel> open = new();
    static bool hooked;

    public static void Open(uint pid) {
        if (open.TryGetValue(pid, out var existing) && existing.Win != null) {
            existing.Win.Activate();
            return;
        }
        var r = WebClient.Of(pid); if (r == null) return;
        var p = new Panel { Pid = pid };
        open[pid] = p;
        p.Head = new TextBlock { Text = HeadText(r, null), FontSize = 12, Opacity = .7, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
        p.View = new TextBox {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily(System.OperatingSystem.IsWindows() ? "Consolas" : "avares://RhyoliteLoader/Assets#Roboto Mono"),
            FontSize = 12, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
        };
        var scroll = new ScrollViewer { Content = p.View, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        p.PauseBtn = new Button { Content = "Pause", Height = 28, Padding = new Thickness(10, 0) };
        p.PauseBtn.Click += (_, _) => { p.Paused = !p.Paused; p.PauseBtn.Content = p.Paused ? "Resume" : "Pause"; };
        var clearBtn = new Button { Content = "Clear", Height = 28, Padding = new Thickness(10, 0) };
        clearBtn.Click += (_, _) => { p.Buf.Clear(); p.LineCount = 0; p.View.Text = ""; };
        var copyBtn = new Button { Content = "Copy all", Height = 28, Padding = new Thickness(10, 0) };
        copyBtn.Click += (_, _) => { _ = MainWindow.I?.Clipboard?.SetTextAsync(p.Buf.ToString()); };
        var bar = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        bar.Children.Add(p.PauseBtn); bar.Children.Add(clearBtn); bar.Children.Add(copyBtn);

        var dock = new DockPanel();
        var top = new StackPanel { Spacing = 4 };
        top.Children.Add(p.Head); top.Children.Add(bar);
        DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
        dock.Children.Add(scroll);
        dock.Margin = new Thickness(12);

        var who = r.Name != "" ? r.Name : ("Account " + r.UserId);
        p.Win = new Window {
            Title = "WebClient · Game logs · " + who + " · pid " + pid,
            Width = 760, Height = 460,
            Content = dock,
            ShowInTaskbar = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        p.Win.Closed += (_, _) => { open.Remove(pid); };
        if (MainWindow.I != null) p.Win.Show(MainWindow.I); else p.Win.Show();

        // Start the tap watcher, subscribe once.
        WebClient.EnsureTapWatch();
        if (!hooked) { hooked = true; WebClient.TapChanged += OnTapChanged; }

        // First paint: whatever's already cached.
        AppendFrom(p, WebClient.Of(pid));
    }

    static void OnTapChanged() {
        Dispatcher.UIThread.Post(() => {
            foreach (var p in open.Values) {
                if (p.Paused) continue;
                var r = WebClient.Of(p.Pid); if (r == null) continue;
                AppendFrom(p, r);
            }
        });
    }

    static void AppendFrom(Panel p, WebClient.Run? r) {
        if (r == null || p.View == null || p.Head == null) return;
        var snap = r.Tap;
        p.Head.Text = HeadText(r, snap);
        if (snap == null) {
            if (p.LineCount == 0) {
                Line(p, "waiting for " + r.GameTapPath);
                Line(p, "sidecar appears when rhyoblox has a tap library loaded");
                Line(p, "drop rhyoblox_tap.dll next to rhyoblox.exe to see this fill up");
            }
            return;
        }
        if (snap.Ts <= p.LastTs) return;
        p.LastTs = snap.Ts;
        var ts = TimeFromEpoch(snap.Ts);

        // self: log on identity change OR on significant CFrame move (> 1 stud)
        string selfSig = snap.SelfName + "|" + snap.SelfUserId + "|" + snap.SelfHealth.ToString("0.0");
        if (snap.SelfCFrame != null) {
            selfSig += "|" + ((int)snap.SelfCFrame[3]) + "," + ((int)snap.SelfCFrame[7]) + "," + ((int)snap.SelfCFrame[11]);
        }
        if (selfSig != p.LastSelfSig) {
            p.LastSelfSig = selfSig;
            var sb = new StringBuilder();
            sb.Append("[").Append(ts).Append("] self: ");
            sb.Append(snap.SelfName != "" ? snap.SelfName : "(unknown)");
            if (snap.SelfUserId > 0) sb.Append(" (userId ").Append(snap.SelfUserId).Append(")");
            if (snap.SelfCFrame != null)
                sb.Append(" @ (").Append(snap.SelfCFrame[3].ToString("0.0")).Append(", ")
                  .Append(snap.SelfCFrame[7].ToString("0.0")).Append(", ")
                  .Append(snap.SelfCFrame[11].ToString("0.0")).Append(")");
            if (snap.SelfHealth >= 0) sb.Append(" hp ").Append(snap.SelfHealth.ToString("0"));
            if (snap.SelfStale) sb.Append(" [stale]");
            Line(p, sb.ToString());
        }

        // players: log when the roster changes or anyone moves > 2 studs
        var pSig = new StringBuilder();
        foreach (var pl in snap.Players) {
            pSig.Append(pl.Name).Append('|');
            if (pl.CFrame != null) pSig.Append((int)(pl.CFrame[3] / 2)).Append(',').Append((int)(pl.CFrame[11] / 2));
            pSig.Append(';');
        }
        if (pSig.ToString() != p.LastPlayersSig) {
            p.LastPlayersSig = pSig.ToString();
            Line(p, "[" + ts + "] players: " + snap.Players.Count);
            foreach (var pl in snap.Players) {
                var sb = new StringBuilder();
                sb.Append("           ").Append(pl.Name);
                if (pl.UserId > 0) sb.Append(" (").Append(pl.UserId).Append(")");
                if (pl.CFrame != null)
                    sb.Append(" @ (").Append(pl.CFrame[3].ToString("0.0")).Append(", ")
                      .Append(pl.CFrame[7].ToString("0.0")).Append(", ")
                      .Append(pl.CFrame[11].ToString("0.0")).Append(")");
                if (pl.Distance >= 0) sb.Append(" d=").Append(pl.Distance.ToString("0.0"));
                if (pl.Health >= 0)   sb.Append(" hp=").Append(pl.Health.ToString("0"));
                if (pl.Team != "")    sb.Append(" team=").Append(pl.Team);
                Line(p, sb.ToString());
            }
        }

        // uis: log on visibility set changes
        var uSig = new StringBuilder();
        foreach (var u in snap.Uis) uSig.Append(u.Name).Append('/').Append(u.Visible ? '1' : '0').Append(';');
        if (uSig.ToString() != p.LastUisSig) {
            p.LastUisSig = uSig.ToString();
            int vis = 0; foreach (var u in snap.Uis) if (u.Visible) vis++;
            Line(p, "[" + ts + "] uis: " + vis + " visible of " + snap.Uis.Count);
            foreach (var u in snap.Uis) {
                var sb = new StringBuilder();
                sb.Append("           ").Append(u.Visible ? "● " : "○ ").Append(u.Name);
                if (u.Class != "") sb.Append(" [").Append(u.Class).Append(']');
                if (u.AbsW > 0 || u.AbsH > 0)
                    sb.Append(" (").Append(u.AbsX).Append(',').Append(u.AbsY).Append(' ')
                      .Append(u.AbsW).Append('x').Append(u.AbsH).Append(')');
                if (u.Text != "") {
                    var t = u.Text; if (t.Length > 60) t = t.Substring(0, 57) + "…";
                    sb.Append(" \"").Append(t).Append('"');
                }
                Line(p, sb.ToString());
            }
        }
    }

    static void Line(Panel p, string s) {
        p.Buf.Append(s).Append('\n');
        p.LineCount++;
        // cap in-memory buffer
        if (p.LineCount > 5000) {
            var text = p.Buf.ToString();
            int cut = text.IndexOf('\n', text.Length / 2);
            if (cut > 0) { p.Buf.Clear(); p.Buf.Append(text.AsSpan(cut + 1)); p.LineCount = p.Buf.ToString().Split('\n').Length; }
        }
        if (p.View != null) {
            p.View.Text = p.Buf.ToString();
            p.View.CaretIndex = p.View.Text.Length;
        }
    }

    static string HeadText(WebClient.Run r, WebClient.TapSnapshot? snap) {
        var sb = new StringBuilder();
        sb.Append("state ").Append(r.State);
        if (snap != null) {
            sb.Append("  ·  tap: ");
            sb.Append(snap.Loaded ? "loaded" : "not loaded");
            if (snap.Source != "") sb.Append(" (").Append(snap.Source).Append(')');
            if (snap.Error != "")  sb.Append("  ·  error: ").Append(snap.Error);
        } else {
            sb.Append("  ·  no sidecar yet");
        }
        return sb.ToString();
    }

    static string TimeFromEpoch(double ts) {
        if (ts <= 0) return System.DateTime.Now.ToString("HH:mm:ss.fff");
        var dt = System.DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000)).LocalDateTime;
        return dt.ToString("HH:mm:ss.fff");
    }
}
