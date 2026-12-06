using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// What comes from desktop/community.json and changelog.json on GitHub, in the app: announcement banners above the
/// page, "What's new" once after an update, the "update required" screen, and Report a bug.
public static class CommunityUi {
    static MainWindow W => MainWindow.I!;
    public static readonly StackPanel Banners = new() { Spacing = 6, Margin = new Thickness(0, 0, 0, 0) };
    static Border? blocker;

    public static void Start() {
        Community.Changed += () => Dispatcher.UIThread.Post(Draw);
        Community.Start();
        Draw();
        // What's new: once, the first time a new version opens
        var last = Prefs.Get("seenVersion");
        Prefs.Set("seenVersion", App.Version);
        if (last != "" && last != App.Version && Core.Update.Newer(App.Version, last)) _ = Task.Run(async () => { await Task.Delay(2500); await ShowWhatsNew(last, false); });
    }

    static void Draw() {
        Banners.Children.Clear();
        foreach (var n in Community.Announcements()) {
            bool warn = n.Level == "warn";
            var icon = Icons.Make(warn ? "triangle-alert" : "megaphone", 16, warn ? "Risky" : "Acc");
            var text = U.V(1, U.T(n.Title, 13, bold: true), n.Text != "" ? U.T(n.Text, 12, .7, wrap: true) : null);
            var close = U.Btn("", () => Community.Dismiss(n.Id), icon: "x", height: 26, tip: "Hide this");
            Control? open = n.Link != "" ? U.Btn("Open", () => Installation.OpenUrl(n.Link), height: 26) : null;
            var b = U.Box(U.Row(10, icon, text.Star(), open, close), "Main", warn ? "Risky" : "Acc", 10, 10);
            b.Margin = new Thickness(8, 8, 8, 0);
            Banners.Children.Add(b);
        }
        // a version too old to use: a screen over everything until it updates
        if (Community.MustUpdate && blocker == null) Block();
    }

    /// "What's new": the changelog entries since `since` (all recent ones when asked from the palette)
    public static async Task ShowWhatsNew(string since, bool asked) {
        var entries = await Community.WhatsNew(asked ? "" : since);
        if (asked) entries = entries.Take(5).ToList();
        if (entries.Count == 0) { if (asked) Dispatcher.UIThread.Post(() => W.Toast("Couldn't read what's new right now")); return; }
        Dispatcher.UIThread.Post(() => {
            Border? o = null;
            void Close() => W.RootPanel.Children.Remove(o!);
            var col = new StackPanel { Spacing = 12 };
            foreach (var (v, date, items) in entries) {
                var list = U.V(4, items.Select(i => (Control)U.Row(8, U.T("•", 13, .5), U.T(i, 13, .85, wrap: true).Star())).ToArray());
                col.Children.Add(U.V(6, U.Row(8, U.T("Rhyolite " + v, 14, bold: true), U.T(date, 11, .45)), list));
            }
            var card = U.Box(U.V(14, U.Row(10, Icons.Make("sparkles", 20, "Acc"), U.T(asked ? "What's new" : "What's new in " + App.Version, 18, bold: true).Star()),
                new ScrollViewer { Content = col, MaxHeight = 420 }, U.Row(10, new Panel().Star(), U.Btn("Nice", Close, primary: true, height: 32))), "BgSolid", "Out", 16, 20);
            card.Width = 500; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
            o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = card };
            o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
            W.AddOverlay(o); Anim.In(card, 8, 1, 180);
        });
    }

    static void Block() {
        var status = U.T("", 12, .6, wrap: true);
        var go = U.Btn("Update now", () => { }, primary: true, height: 36, icon: "download");
        go.Click(async () => {
            status.Text = "Getting the update…";
            await Core.Update.Check(true);
            if (Core.Update.Last?.Str("state") == "available") { status.Text = "Installing… Rhyolite restarts by itself."; _ = Core.Update.Install(); }
            else status.Text = "Couldn't get the update right now. Check your internet and try again.";
        });
        var card = U.Box(U.V(12, Icons.Make("shield-alert", 34, "Risky"), U.T("This version needs updating", 18, bold: true),
            U.T(Community.MinReason != "" ? Community.MinReason : $"Rhyolite {App.Version} has a problem that's been fixed. Update to keep using it (version {Community.MinVersion} or newer).", 13, .75, wrap: true),
            go, status), "BgSolid", "Risky", 16, 22);
        card.Width = 440; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        blocker = new Border { Background = new SolidColorBrush(Color.FromArgb(220, 0, 0, 0)), Child = card };
        W.AddOverlay(blocker);
    }

    /// Report a bug: what happened (+ the app's logs, if allowed) to the team's Discord webhook from community.json,
    /// or a GitHub issue when there isn't one
    public static void ReportBug() {
        Border? o = null;
        void Close() => W.RootPanel.Children.Remove(o!);
        var what = new TextBox { Watermark = "What went wrong? What were you doing when it happened?", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 120 };
        var contact = new TextBox { Watermark = "Your Discord name (optional, so we can ask about it)", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
        var logs = new CheckBox { Content = "Include Rhyolite's logs (the bot log and recent notifications; no passwords or cookies)", IsChecked = true };
        var sendBtn = U.Btn("Send", () => { }, primary: true, height: 32, icon: "send");
        sendBtn.Click(async () => {
            var text = (what.Text ?? "").Trim();
            if (text.Length < 5) { W.Toast("Say a little about what went wrong"); return; }
            var info = $"Rhyolite {App.Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}";
            var hook = Community.BugWebhook;
            if (hook == "") {
                var body = $"{text}\n\n---\n{info}" + ((contact.Text ?? "").Trim() is { Length: > 0 } c ? $"\nContact: {c}" : "");
                Installation.OpenUrl("https://github.com/PollutedHub/Rhyolite/issues/new?title=" + Uri.EscapeDataString("Bug: " + (text.Length > 60 ? text[..60] + "…" : text)) + "&body=" + Uri.EscapeDataString(body));
                Close(); W.Toast("Opened a GitHub issue to send"); return;
            }
            W.Toast("Sending…");
            var err = await Send(hook, text, (contact.Text ?? "").Trim(), info, logs.IsChecked == true);
            if (err == null) { Close(); W.Toast("Sent. Thanks for reporting it!"); } else W.Toast("Couldn't send: " + err);
        });
        var card = U.Box(U.V(10, U.Row(10, Icons.Make("bug", 20, "Acc"), U.T("Report a bug", 18, bold: true).Star()), what, contact, logs,
            U.Row(10, new Panel().Star(), U.Btn("Cancel", Close, height: 32), sendBtn)), "BgSolid", "Out", 16, 18);
        card.Width = 500; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        o = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Child = card };
        o.PointerPressed += (_, e) => { if (e.Source == o) Close(); };
        W.AddOverlay(o); Anim.In(card, 8, 1, 160);
        Dispatcher.UIThread.Post(() => what.Focus(), DispatcherPriority.Loaded);
    }

    static async Task<string?> Send(string hook, string text, string contact, string info, bool withLogs) {
        try {
            var payload = new JsonObject {
                ["username"] = "Rhyolite bug report",
                ["embeds"] = new JsonArray(new JsonObject {
                    ["title"] = "🐞 Bug report", ["description"] = text.Length > 3900 ? text[..3900] + "…" : text, ["color"] = 0xEF4444,
                    ["fields"] = new JsonArray(new JsonObject { ["name"] = "App", ["value"] = info }, new JsonObject { ["name"] = "From", ["value"] = contact != "" ? contact : "(not given)" }),
                    ["timestamp"] = DateTime.UtcNow.ToString("o") }),
            };
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"), "payload_json");
            if (withLogs) {
                var sb = new StringBuilder();
                sb.AppendLine(info).AppendLine();
                sb.AppendLine("== Recent notifications ==");
                foreach (var n in Notifications.Items.OfType<JsonObject>().Take(30)) sb.AppendLine($"{DateTimeOffset.FromUnixTimeMilliseconds(n.Long("at")).ToLocalTime():g}  {n.Str("title")}: {n.Str("text").Replace('\n', ' ')}");
                sb.AppendLine().AppendLine("== Telegram bot log (last 150 lines) ==").AppendLine(Telegram.LogTail(150));
                var file = new ByteArrayContent(Encoding.UTF8.GetBytes(sb.ToString()));
                file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
                form.Add(file, "files[0]", "rhyolite-log.txt");
            }
            using var res = await RobloxWeb.Http.PostAsync(hook, form);
            return res.IsSuccessStatusCode ? null : $"Discord said {(int)res.StatusCode}";
        } catch (Exception e) { return e.Message; }
    }
}
