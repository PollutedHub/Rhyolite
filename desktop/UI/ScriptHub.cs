using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Script Hub (its own tab): find scripts on ScriptBlox and Rscripts, then run one on the linked accounts,
/// copy it, or open it in the editor
public static class ScriptHub {
    static MainWindow W => MainWindow.I!;
    static string query = "", sort = Prefs.Get("hubSort", "new"), source = Prefs.Get("hubSource", "both");
    static bool noKey = Prefs.Get("hubNoKey", "0") == "1";
    static readonly List<HubScript> list = new();
    static int page = 1; static bool more, loading; static string? error;
    static int token;
    static HubScript? view; static string viewDesc = "";
    static Panel? host;

    public static Control Render() { host = new Panel(); Redraw(); if (list.Count == 0 && !loading) Load(true); return host; }
    static ScrollViewer? listScroll; static double keepY;
    static void Redraw() {
        if (host == null) return;
        if (listScroll != null && view == null) keepY = listScroll.Offset.Y; // (the list stays where it was scrolled to)
        host.Children.Clear(); host.Children.Add(view != null ? U.Scroll(Details(view)) : Page());
    }
    // more scripts load by themselves as you scroll near the bottom (and while the page isn't full yet)
    static void NearBottom(ScrollViewer sv) {
        if (loading || !more || view != null || list.Count == 0) return;
        if (sv.Offset.Y + sv.Viewport.Height > sv.Extent.Height - 600) { page++; Load(false); }
    }
    public static bool Back() { if (view == null || MainWindow.I?.S.View != "hub") return false; view = null; Redraw(); return true; }

    static void Load(bool fresh) {
        if (fresh) { list.Clear(); page = 1; more = false; keepY = 0; }
        loading = true; error = null; Redraw();
        int me = ++token; var q = query; var so = sort; var src = source; var nk = noKey; int pg = page;
        Task.Run(async () => {
            var got = new List<HubScript>(); bool m = false; var errs = new List<string>();
            var tasks = new List<Task<(List<HubScript>, bool)>>();
            if (src is "both" or "scriptblox") tasks.Add(Safe(() => ScriptSources.ScriptBlox(q, so, pg, nk), "ScriptBlox", errs));
            if (src is "both" or "rscripts") tasks.Add(Safe(() => ScriptSources.Rscripts(q, so, pg, nk), "Rscripts", errs));
            var results = await Task.WhenAll(tasks);
            // both sources: take turns, so neither fills the page
            int longest = results.Max(r => r.Item1.Count);
            for (int i = 0; i < longest; i++) foreach (var r in results) if (i < r.Item1.Count) got.Add(r.Item1[i]);
            m = results.Any(r => r.Item2);
            Dispatcher.UIThread.Post(() => {
                if (me != token) return;
                loading = false; more = m;
                var seen = list.Select(x => x.Source + x.Id).ToHashSet();
                list.AddRange(got.Where(x => seen.Add(x.Source + x.Id)));
                error = list.Count == 0 && errs.Count > 0 ? "Couldn't reach " + string.Join(" or ", errs) + ". Check your internet and try again." : null;
                if (host?.GetVisualRoot() != null) Redraw();
            });
        });
    }
    static async Task<(List<HubScript>, bool)> Safe(Func<Task<(List<HubScript>, bool)>> f, string name, List<string> errs) {
        try { return await f(); } catch { lock (errs) errs.Add(name); return (new List<HubScript>(), false); }
    }

    static Control Page() {
        var box = new TextBox { Watermark = "Search scripts (a game, or what it does)", Text = query, Height = 36, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10) };
        box.TextChanged += (_, _) => query = box.Text ?? "";
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Load(true); };
        var go = U.Btn("Search", () => Load(true), primary: true, height: 36); go.MinWidth = 100;
        var srcSeg = Launched.Seg([("both", "Both", "ScriptBlox and Rscripts together"), ("scriptblox", "ScriptBlox", "scriptblox.com"), ("rscripts", "Rscripts", "rscripts.net")], source, v => { source = v; Prefs.Set("hubSource", v); Load(true); });
        var sortSeg = Launched.Seg([("new", "Newest", "Recently updated first"), ("views", "Most viewed", "Most views first"), ("likes", "Most liked", "Most likes first")], sort, v => { sort = v; Prefs.Set("hubSort", v); Load(true); });
        var keyBtn = Launched.SegButton("No key", noKey, "Only scripts without a key system", () => { noKey = !noKey; Prefs.Set("hubNoKey", noKey ? "1" : "0"); Load(true); });
        var filters = new WrapPanel();
        foreach (var c in new Control[] { srcSeg, sortSeg, keyBtn }) { c.Margin = new Thickness(0, 0, 10, 8); filters.Children.Add(c); }
        var grid = new CardGrid(220, 12);
        foreach (var s in list) grid.Children.Add(Card(s));
        var col = U.V(14, U.Row(10, U.T("Script Hub", 20, bold: true), new Panel().Star(), Targets.Pill(32)), U.Row(10, box.Star(), go), filters, grid);
        if (loading) col.Children.Add(U.T(list.Count > 0 ? "Loading more scripts…" : "Loading…", 13, .5));
        else if (error != null) col.Children.Add(U.T(error, 13, .6, wrap: true));
        else if (list.Count == 0) col.Children.Add(U.T("No scripts found.", 13, .5));
        col.Children.Add(U.T("Scripts come from ScriptBlox and Rscripts, written by their users. Only run what you trust.", 11, .4, wrap: true));
        col.Margin = new Thickness(0, 0, 8, 20);
        var sv = U.Scroll(col); listScroll = sv;
        var y = keepY;
        sv.ScrollChanged += (_, _) => NearBottom(sv);
        Dispatcher.UIThread.Post(() => { if (y > 0) sv.Offset = new Vector(0, y); NearBottom(sv); }, DispatcherPriority.Loaded);
        return sv;
    }

    static Control Badge(string text, string fg) { var b = U.Box(U.T(text, 10, bold: true, fg: fg), "Bg", "Out", 6); b.Padding = new Thickness(6, 1); return b; }
    static string Num(long n) => Games.FmtNum(n);

    // every card is the same height (title always two lines, one row of badges) so the grid has no gaps
    static Control Card(HubScript s) {
        var img = Launched.RemoteImage(s.Image != "" ? RobloxWeb.Image(s.Image) : Task.FromResult<byte[]?>(null), 200, 10);
        img.Width = double.NaN; img.Height = double.NaN; img.Stretch = Stretch.UniformToFill;
        var pic = new Border { Child = img, Height = 118, CornerRadius = new CornerRadius(10), ClipToBounds = true };
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Height = 20, ClipToBounds = true };
        badges.Children.Add(Badge(s.Key ? "KEY" : "KEYLESS", s.Key ? "Risky" : "Acc"));
        if (s.Patched) badges.Children.Add(Badge("PATCHED", "Risky"));
        if (s.Verified) badges.Children.Add(Badge("VERIFIED", "Acc"));
        if (s.Universal) badges.Children.Add(Badge("UNIVERSAL", "Font"));
        var title = U.T(U.Clean(s.Title), 13, bold: true); title.TextTrimming = TextTrimming.CharacterEllipsis; title.MaxLines = 2; title.TextWrapping = TextWrapping.Wrap;
        title.Height = 36; title.Tip(U.Clean(s.Title));
        var game = U.T(s.Game == "" ? "Any game" : U.Clean(s.Game), 11, .55); game.TextTrimming = TextTrimming.CharacterEllipsis; game.Height = 16;
        var stats = U.Row(10, U.T("👁 " + Num(s.Views), 11, .6), U.T("👍 " + Num(s.Likes), 11, .6), new Panel().Star(), U.T(s.Source, 10, .4));
        var col = U.V(7, pic, title, game, badges, stats);
        var c = U.Box(col, "Main", "Out", 14, 8).Hover();
        return c.Click(() => Open(s));
    }

    static void Open(HubScript s) {
        view = s; viewDesc = s.Description; Redraw();
        if (s.Description == "") Task.Run(async () => { var d = await ScriptSources.Details(s); Dispatcher.UIThread.Post(() => { if (view == s) { viewDesc = d; Redraw(); } }); });
    }

    static Control Details(HubScript s) {
        var back = U.Btn("← Back", () => { view = null; Redraw(); }, height: 32); back.HorizontalAlignment = HorizontalAlignment.Left;
        var img = Launched.RemoteImage(s.Image != "" ? RobloxWeb.Image(s.Image) : Task.FromResult<byte[]?>(null), 220, 14);
        img.Width = 220; img.Height = 124; img.Stretch = Stretch.UniformToFill;
        var info = U.V(6, U.T(U.Clean(s.Title), 20, bold: true, wrap: true), U.T((s.Game == "" ? "Any game" : U.Clean(s.Game)) + (s.Author != "" ? " · by " + s.Author : "") + " · " + s.Source, 12, .6, wrap: true),
            U.H(14, U.T("👁 " + Num(s.Views), 12, .75), U.T("👍 " + Num(s.Likes), 12, .75), U.T("👎 " + Num(s.Dislikes), 12, .75), s.Updated != default ? U.T("Updated " + s.Updated.ToLocalTime().ToString("d MMM yyyy"), 12, .5) : null));
        var badges = U.H(6, Badge(s.Key ? "KEY SYSTEM" : "KEYLESS", s.Key ? "Risky" : "Acc"), s.Patched ? Badge("PATCHED", "Risky") : null, s.Verified ? Badge("VERIFIED", "Acc") : null, s.Mobile ? Badge("MOBILE", "Font") : null, s.Paid ? Badge("PAID", "Risky") : null);
        info.Children.Add(badges);
        var top = U.Row(16, new Border { Child = img, CornerRadius = new CornerRadius(14), ClipToBounds = true }, info.Star());
        var run = U.Btn("Run", () => Run(s), primary: true, height: 38, icon: "play", tip: "Runs it on the accounts picked at the top right (through your executor)");
        var copy = U.Btn("Copy loadstring", () => { _ = W.Clipboard?.SetTextAsync(s.Loadstring); W.Toast("Copied"); }, height: 38, icon: "copy");
        var edit = U.Btn("Open in Editor", () => {
            W.Toast("Getting the script…");
            Task.Run(async () => {
                string code; try { code = await ScriptSources.Code(s); } catch { code = s.Loadstring; }
                Dispatcher.UIThread.Post(() => { Editor.OpenCode(U.Clean(s.Title), code); W.S.View = "editor"; W.RenderAll(); });
            });
        }, height: 38, icon: "file-code");
        var web = U.Btn("Open page", () => Installation.OpenUrl(s.Page), height: 38, icon: "external-link");
        var acts = new WrapPanel();
        foreach (var c in new Control[] { run, copy, edit, web }) { c.Margin = new Thickness(0, 0, 10, 10); acts.Children.Add(c); }
        var page = U.V(14, U.Row(10, back, new Panel().Star(), Targets.Pill(32)), top, acts);
        if (s.Patched) page.Children.Add(U.T("Marked as patched: it may not work any more.", 12, .7, fg: "Risky", wrap: true));
        if (viewDesc != "") page.Children.Add(U.Box(U.T(U.Clean(viewDesc), 13, .8, wrap: true), "Main", "Out", 12, 14));
        var ls = new SelectableTextBlock { Text = s.Loadstring, FontSize = 12, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono") };
        ls.Fg("Font");
        page.Children.Add(U.V(6, U.T("Loadstring", 12, .55), U.Box(ls, "Bg", "Out", 8, 10)));
        page.Margin = new Thickness(0, 0, 8, 20);
        return page;
    }

    static void Run(HubScript s) {
        if (!W.S.Game) { W.Toast("Roblox isn't connected: run the bridge in your executor first"); return; }
        var targets = Targets.Chosen();
        if (targets.Count == 0) { W.Toast("No account picked"); return; }
        foreach (var d in targets) {
            bool offload = Version.TryParse(d.Bridge ?? "", out var bv) && bv >= new Version(1, 32);
            W.Send(new JsonObject { ["type"] = offload ? "offload" : "run", ["source"] = s.Loadstring, ["devices"] = new JsonArray(d.Id) });
        }
        W.Toast("Running " + U.Clean(s.Title) + (targets.Count > 1 ? $" on {targets.Count} accounts" : ""));
    }
}
