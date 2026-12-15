using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The Add-ons tab: extra programs Rhyolite can install and run for you. Each one is a card:
/// Install / Update / Open / Uninstall. Opening MCR Client adds its own tab (MCR) to the side panel.
public static class AddonsPage {
    static MainWindow W => MainWindow.I!;
    static Panel? host;
    static StackPanel? mcrBox;
    static bool hooked;
    static string latest = ""; static DateTime latestAt;
    static double progress = -1; static string progressText = "";
    static CancellationTokenSource? cancel;
    static bool moving;

    public static string Activity() => Mcr.Busy ? "Installing an add-on" : "Browsing Add-ons";

    public static Control Render() {
        host = new Panel();
        if (!hooked) {
            hooked = true;
            Mcr.Changed += () => Dispatcher.UIThread.Post(() => { if (host?.GetVisualRoot() != null) DrawMcr(); });
        }
        Draw();
        CheckLatest(false);
        return host;
    }

    static Control Head(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8; x.Margin = new Thickness(2, 14, 0, 4); return x; }

    static void Draw() {
        if (host == null) return;
        host.Children.Clear();
        var page = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 20) };
        page.Children.Add(U.Row(10, U.Logo(34), U.V(2, U.T("Add-ons", 20, bold: true),
            U.T("Extra programs Rhyolite can install and run for you. Each one stays in its own folder and can be removed again.", 12, .55, wrap: true)).Star()));
        page.Children.Add(Head("Available"));
        mcrBox = new StackPanel();
        page.Children.Add(mcrBox);
        DrawMcr();
        page.Children.Add(Head("Install folder"));
        page.Children.Add(FolderCard());
        host.Children.Add(U.Scroll(page));
    }

    /* ---------- MCR Client ---------- */
    static void CheckLatest(bool force) {
        if (!Mcr.Supported || (!force && (DateTime.UtcNow - latestAt).TotalMinutes < 10)) return;
        latestAt = DateTime.UtcNow;
        Task.Run(async () => {
            try { var b = await Mcr.LatestBuild(); Dispatcher.UIThread.Post(() => { latest = b; DrawMcr(); if (force) W.Toast(b == Mcr.InstalledBuild ? "MCR is up to date" : "A new MCR build is out"); }); }
            catch { Dispatcher.UIThread.Post(() => { if (force) W.Toast("Couldn't check for an MCR update"); }); }
        });
    }
    static void DrawMcr() {
        if (mcrBox == null) return;
        mcrBox.Children.Clear();
        bool inst = Mcr.Installed; var have = Mcr.InstalledBuild;
        bool update = inst && latest != "" && have != "" && latest != have;
        var icon = U.Box(Icons.Make("pickaxe", 22), "Bg", "Out", 10); icon.Width = icon.Height = 44;
        icon.Child!.HorizontalAlignment = HorizontalAlignment.Center; icon.Child.VerticalAlignment = VerticalAlignment.Center;
        var about = U.V(2,
            U.H(8, U.T("MCR Client", 15, bold: true), U.T("MineCraft Reborn", 11, .5)),
            U.T("Join Minecraft Java servers from inside Rhyolite with no game window: chat, run commands and stay online. "
              + "Microsoft or offline accounts. Built on Minecraft Console Client (MIT).", 12, .6, wrap: true));
        Control action;
        string status;
        if (!Mcr.Supported) { action = U.T("Not available for this system yet", 12, .5); status = ""; }
        else if (Mcr.Busy || progress >= 0) {
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = Math.Max(0, progress), Height = 6, IsIndeterminate = progress < 0 };
            action = U.Btn("Cancel", () => cancel?.Cancel(), height: 30);
            status = progressText == "" ? "Installing..." : progressText;
            mcrBox.Children.Add(Card(icon, about, action, U.V(6, U.T(status, 12, .7), bar)));
            return;
        } else if (!inst) {
            action = U.Btn("Install", Install, primary: true, icon: "download", height: 32);
            status = "About 60 MB download, from Rhyolite's GitHub releases.";
        } else {
            action = U.H(6,
                U.Btn("Open", Open, primary: true, icon: "play", height: 32),
                update ? U.Btn("Update", Install, icon: "download", height: 32) : U.Btn("", () => CheckLatest(true), icon: "refresh-cw", height: 32, tip: "Check for a newer build"),
                U.Btn("", () => Reveal(Mcr.Dir), icon: "folder-open", height: 32, tip: "Open its folder"),
                U.Btn("", Uninstall, risky: true, icon: "trash-2", height: 32, tip: "Uninstall (your servers and sign-ins stay)"));
            var n = Mcr.Running().Count;
            status = (update ? $"Update available: {Mcr.Short(have)} → {Mcr.Short(latest)}" : have != "" ? $"Installed · build {Mcr.Short(have)}" + (latest == have ? " (latest)" : "") : "Installed")
                   + (n > 0 ? $" · {n} connected" : "");
        }
        mcrBox.Children.Add(Card(icon, about, action, status == "" ? null : U.T(status, 11, .5, wrap: true), update ? "Acc" : "Out"));
    }
    static Border Card(Control icon, Control about, Control action, Control? foot, string edge = "Out") {
        var top = U.Row(12, icon, about.Star(), action);
        action.VerticalAlignment = VerticalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Top;
        var col = U.V(10, top, foot);
        return U.Box(col, "Main", edge, 12, 14);
    }
    static void Install() {
        if (Mcr.Busy) return;
        if (Mcr.Running().Count > 0) { W.Toast("Disconnect your MCR sessions first"); return; }
        cancel = new CancellationTokenSource(); var ct = cancel.Token;
        progress = 0; progressText = "Starting..."; DrawMcr();
        Task.Run(async () => {
            try {
                await Mcr.Install((p, t) => Dispatcher.UIThread.Post(() => { progress = p; progressText = t; DrawMcr(); }), ct);
                Dispatcher.UIThread.Post(() => { progress = -1; latest = Mcr.InstalledBuild; W.Toast("MCR Client installed"); W.RenderSide(); DrawMcr(); });
            } catch (Exception e) {
                Dispatcher.UIThread.Post(() => { progress = -1; W.Toast(e is OperationCanceledException ? "Install cancelled" : "MCR install failed: " + e.Message); DrawMcr(); });
            }
        });
    }
    static void Uninstall() {
        try { Mcr.Uninstall(); W.Toast("MCR removed (your servers and sign-ins stay)"); } catch (Exception e) { W.Toast(e.Message); }
        W.RenderSide(); DrawMcr();
    }
    /// Open: the MCR tab, on a new connection
    static void Open() { McrPage.NewConnection(); W.S.View = "mcr"; W.RenderAll(); }

    /* ---------- where add-ons are kept ---------- */
    static Control FolderCard() {
        var path = U.T(Addons.Root, 12, .7); path.FontFamily = new Avalonia.Media.FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        var buttons = U.H(6,
            U.Btn(moving ? "Moving..." : "Change", () => _ = Pick(), icon: "folder-open", height: 30),
            Addons.Root != Addons.DefaultRoot ? U.Btn("Default", () => _ = MoveTo(Addons.DefaultRoot), height: 30, tip: "Back to Rhyolite's own folder") : null);
        return U.Box(U.V(8,
            U.Row(12, U.V(2, U.T("Where add-ons are installed", 13), path).Star(), buttons),
            U.T("Pick a folder on a bigger drive if you like. What's already installed (and its settings) moves with it.", 11, .5, wrap: true)), "Main", "Out", 12, 14);
    }
    static async Task Pick() {
        if (moving) return;
        try {
            var sp = W.StorageProvider;
            var got = await sp.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Where should add-ons go?", AllowMultiple = false });
            var dir = got.FirstOrDefault()?.Path is { IsAbsoluteUri: true, IsFile: true } u ? u.LocalPath : null;
            if (string.IsNullOrEmpty(dir)) return;
            await MoveTo(dir);
        } catch (Exception e) { W.Toast("Couldn't pick that folder: " + e.Message); }
    }
    static async Task MoveTo(string dir) {
        if (moving) return;
        moving = true; Draw();
        try { await Mcr.Move(dir); W.Toast("Add-ons are now in " + Addons.Root); }
        catch (Exception e) { W.Toast("Couldn't move them: " + e.Message); }
        finally { moving = false; Draw(); }
    }
    internal static void Reveal(string path) {
        try {
            Directory.CreateDirectory(path);
            var (exe, arg) = OperatingSystem.IsWindows() ? ("explorer.exe", "\"" + path + "\"") : OperatingSystem.IsMacOS() ? ("open", "\"" + path + "\"") : ("xdg-open", "\"" + path + "\"");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, arg) { UseShellExecute = !OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux() });
        } catch { }
    }
}
