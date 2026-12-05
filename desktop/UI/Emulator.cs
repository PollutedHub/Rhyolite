using System.Diagnostics;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Emulator tab: manage the ROB RUN EOS/EasyAntiCheat emulator.
/// Runs SETUPONCE.bat (first-time install) and PLAY.bat (start the server + game).
/// Shows live session health: whether EACServer.exe is up and listening on port 7777.
public static class Emulator {
    static MainWindow W => MainWindow.I!;

    // the emulator scripts ship next to this exe (or beside it in dev)
    static string ScriptDir {
        get {
            // 1. next to the running exe
            var exe = Environment.ProcessPath ?? "";
            if (exe != "") {
                var d = Path.GetDirectoryName(exe) ?? "";
                if (File.Exists(Path.Combine(d, "PLAY.bat"))) return d;
            }
            // 2. user told us where it is last session
            var saved = Prefs.Get("emulatorDir");
            if (saved != "" && File.Exists(Path.Combine(saved, "PLAY.bat"))) return saved;
            return "";
        }
    }

    /* ---- health poll ---- */
    static DispatcherTimer? healthTimer;
    static bool serverUp;
    static DateTime lastCheck = DateTime.MinValue;

    /// Call once: starts the background health check that updates the page.
    public static void StartHealthWatch() {
        if (healthTimer != null) return;
        healthTimer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => PollHealth());
        healthTimer.Start();
    }

    static void PollHealth() {
        Task.Run(() => {
            bool up;
            try {
                using var c = new TcpClient();
                // 500 ms timeout — EACServer is local, latency is nil
                var ar = c.BeginConnect("127.0.0.1", 7777, null, null);
                up = ar.AsyncWaitHandle.WaitOne(500) && c.Connected;
            } catch { up = false; }
            bool changed = up != serverUp;
            serverUp = up; lastCheck = DateTime.UtcNow;
            if (changed) Dispatcher.UIThread.Post(Redraw);
        });
    }

    /* ---- UI ---- */
    static Panel? host;

    public static Control Render() {
        host = new Panel();
        Draw();
        StartHealthWatch();
        return host;
    }

    static void Redraw() { if (host?.IsVisible == true) Draw(); }

    static void Draw() {
        if (host == null) return;
        host.Children.Clear();

        // ── header ───────────────────────────────────────────────────────
        var head = U.Row(10,
            Icons.Make("cpu", 20),
            U.T("Rob Run Emulator", 18, bold: true).Star());
        head.Margin = new Thickness(0, 0, 0, 14);

        // ── session health card ───────────────────────────────────────────
        var dotColor = serverUp ? "#3ad46a" : "#e05050";
        var dot = new Border {
            Width = 10, Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(Color.Parse(dotColor)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var statusText = serverUp ? "EACServer running · port 7777 open" : "EACServer not running";
        var statusDetail = serverUp
            ? "The local EOS emulator server is healthy. ROB RUN can connect."
            : "The server is not detected on 127.0.0.1:7777. Run Setup first, then Play.";
        var age = lastCheck == DateTime.MinValue ? "" : " · checked " + (int)(DateTime.UtcNow - lastCheck).TotalSeconds + "s ago";
        var statusLabel = U.T(statusText, 13, bold: true, fg: serverUp ? "Font" : "Font");
        var statusSub = U.T(statusDetail + age, 12, .6, wrap: true);
        var healthCard = HealthCard(dot, statusLabel, statusSub);

        // ── action buttons ────────────────────────────────────────────────
        var setupBtn = ActionBtn(
            icon: "wrench",
            label: "Setup",
            sub: "First-time install · backs up the original EOS SDK and places the proxy. Run before Play.",
            primary: false,
            onClick: RunSetup);

        var playBtn = ActionBtn(
            icon: "play",
            label: "Play",
            sub: "Start EACServer, wait for port 7777, then launch ROB RUN. Run Setup first if this is a fresh install.",
            primary: true,
            onClick: RunPlay);

        // ── pick folder row ──────────────────────────────────────────────
        var dirRow = FolderRow();

        // ── stitch together ───────────────────────────────────────────────
        var body = U.V(10, healthCard, setupBtn, playBtn, dirRow);
        body.MaxWidth = 640;
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.Margin = new Thickness(0, 0, 0, 20);

        var col = new StackPanel { Spacing = 0, Margin = new Thickness(14, 10) };
        col.Children.Add(head);
        col.Children.Add(body);
        host.Children.Add(U.Scroll(col));
    }

    // ── card wrappers ─────────────────────────────────────────────────────
    static Border HealthCard(Border dot, TextBlock label, TextBlock sub) {
        var inner = U.V(4, U.H(8, dot, label), sub);
        var b = U.Box(inner, "Main", "Out", 12, 14);
        return b;
    }

    static Border ActionBtn(string icon, string label, string sub, bool primary, Action onClick) {
        var title = U.T(label, 15, bold: true);
        var subT = U.T(sub, 12, .65, wrap: true);
        var btn = U.Btn(label, onClick, primary: primary, height: 36, icon: icon);
        btn.HorizontalAlignment = HorizontalAlignment.Right;
        btn.VerticalAlignment = VerticalAlignment.Center;
        btn.MinWidth = 90;
        var row = new Grid { VerticalAlignment = VerticalAlignment.Top };
        row.ColumnDefinitions = new ColumnDefinitions("*,Auto");
        var text = U.V(3, title, subT); text.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(btn, 1);
        row.Children.Add(text);
        row.Children.Add(btn);
        return U.Box(row, "Main", "Out", 12, 14);
    }

    static Control FolderRow() {
        var saved = Prefs.Get("emulatorDir");
        var display = saved != "" ? saved : "(same folder as this app — or pick one below)";
        var label = U.T("Script folder: " + display, 11, .55, wrap: true);
        var pick = U.Btn("Browse…", PickFolder, height: 28, icon: "folder-open");
        pick.HorizontalAlignment = HorizontalAlignment.Left;
        pick.Margin = new Thickness(0, 4, 0, 0);
        var inner = U.V(4, label, pick);
        return U.Box(inner, "Main", "Out", 10, 12);
    }

    // ── actions ────────────────────────────────────────────────────────────
    static void RunSetup() {
        var dir = ScriptDir;
        if (dir == "") { W.Toast("Can't find SETUPONCE.bat — use Browse… to point at the emulator folder."); return; }
        var bat = Path.Combine(dir, "SETUPONCE.bat");
        if (!File.Exists(bat)) { W.Toast("SETUPONCE.bat not found in " + dir); return; }
        LaunchBat(bat, dir, "Setup started — follow the console window.");
    }

    static void RunPlay() {
        var dir = ScriptDir;
        if (dir == "") { W.Toast("Can't find PLAY.bat — use Browse… to point at the emulator folder."); return; }
        var bat = Path.Combine(dir, "PLAY.bat");
        if (!File.Exists(bat)) { W.Toast("PLAY.bat not found in " + dir + ". Run Setup first."); return; }
        LaunchBat(bat, dir, "Launching — EACServer starting, then ROB RUN.");
    }

    static void LaunchBat(string bat, string dir, string toast) {
        try {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{bat}\"") {
                WorkingDirectory = dir,
                UseShellExecute = true   // opens a visible console window
            })?.Dispose();
            W.Toast(toast);
        } catch (Exception e) {
            W.Toast("Couldn't launch: " + e.Message);
        }
    }

    static async void PickFolder() {
        var sp = MainWindow.I?.StorageProvider; if (sp == null) return;
        var results = await sp.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions {
            Title = "Select the emulator script folder (the one with PLAY.bat)",
            AllowMultiple = false
        });
        if (results.Count > 0) {
            var uri = results[0].Path;
            var path = uri.IsAbsoluteUri && uri.IsFile ? uri.LocalPath : null;
            if (path is { Length: > 0 }) {
                Prefs.Set("emulatorDir", path);
                W.Toast("Folder saved.");
                Draw();
            }
        }
    }
}
