using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// "Open in Chrome": the account in Google Chrome, on the game's page, for Roblox's own Web Play ("Play in browser",
/// a beta Roblox is still rolling out, so it's only there for accounts that have it).
/// Each account gets its own Chrome profile (AppData/webclient/chrome/<id>), so several can be open at once and your
/// own Chrome isn't touched. The profile is signed in with the account's saved login first: Chrome is started
/// briefly without a window, the login is put in its cookie store through Chrome's local debugging connection, and
/// that Chrome is closed; then Chrome opens normally, with no debugging connection left open.
public static class ChromePlay {
    /// passed as AccountLauncher.Start's exe: open the account in Chrome
    public const string Marker = "chrome:";
    static readonly HttpClient local = new() { Timeout = TimeSpan.FromSeconds(2) };

    public static string? Exe {
        get {
            if (!OperatingSystem.IsWindows()) return null;
            var candidates = new List<string>();
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("LOCALAPPDATA") })
                if (!string.IsNullOrEmpty(root)) candidates.Add(Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe"));
            try {
                foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine }) {
                    using var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe");
                    if (k?.GetValue("") is string p && p != "") candidates.Insert(0, p.Trim('"'));
                }
            } catch { }
            return candidates.FirstOrDefault(File.Exists);
        }
    }
    public static bool Available => Exe != null;
    static string ProfileDir(long userId) => Path.Combine(WebClient.Dir, "chrome", userId.ToString());

    /// Opens the account's Chrome on the game's page. Returns once Chrome is open.
    public static async Task Open(SavedAccount acc, string cookie, long place) {
        var exe = Exe ?? throw new AccountException("E404", "Google Chrome isn't installed (Open in Chrome needs it)");
        var dir = ProfileDir(acc.UserId);
        Directory.CreateDirectory(dir);
        // already open (its profile is locked): Chrome passes the page to the open window, which is signed in already
        if (!InUse(dir)) await SignIn(exe, dir, cookie);
        var url = place > 0 ? $"https://www.roblox.com/games/{place}" : "https://www.roblox.com/home";
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in new[] { "--user-data-dir=" + dir, "--no-first-run", "--no-default-browser-check", "--new-window", url }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new AccountException("E500", "Windows didn't start Chrome");
    }

    /// Chrome holds "lockfile" in a profile it has open
    static bool InUse(string dir) {
        var lf = Path.Combine(dir, "lockfile");
        if (!File.Exists(lf)) return false;
        try { using var f = new FileStream(lf, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; } catch { return true; }
    }

    static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return port; }

    static async Task SignIn(string exe, string dir, string cookie) {
        int port = FreePort();
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "--headless=new", "--user-data-dir=" + dir, "--remote-debugging-address=127.0.0.1", "--remote-debugging-port=" + port, "--no-first-run", "--no-default-browser-check", "about:blank" })
            psi.ArgumentList.Add(a);
        using var chrome = Process.Start(psi) ?? throw new AccountException("E500", "Windows didn't start Chrome");
        try {
            string? ws = null;
            for (int i = 0; i < 60 && ws == null; i++) {
                await Task.Delay(250);
                if (chrome.HasExited) throw new AccountException("E500", "Chrome closed straight away (is this Chrome profile open somewhere else?)");
                try { ws = J.Parse(await local.GetStringAsync($"http://127.0.0.1:{port}/json/version")).Str("webSocketDebuggerUrl"); if (ws == "") ws = null; } catch { }
            }
            if (ws == null) throw new AccountException("E504", "Chrome didn't answer (signing its profile in)");
            using var sock = new ClientWebSocket();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await sock.ConnectAsync(new Uri(ws), cts.Token);
            var expires = DateTimeOffset.UtcNow.AddDays(365).ToUnixTimeSeconds();
            var set = new JsonObject {
                ["id"] = 1, ["method"] = "Storage.setCookies",
                ["params"] = new JsonObject { ["cookies"] = new JsonArray(new JsonObject {
                    ["name"] = ".ROBLOSECURITY", ["value"] = cookie, ["domain"] = ".roblox.com", ["path"] = "/",
                    ["secure"] = true, ["httpOnly"] = true, ["sameSite"] = "Lax", ["expires"] = expires,
                }) },
            };
            await Send(sock, set.ToJsonString(), cts.Token);
            var reply = await Receive(sock, 1, cts.Token);
            if (reply?["error"] != null) throw new AccountException("E500", "Chrome didn't take the login: " + reply["error"]!.Str("message"));
            await Send(sock, "{\"id\":2,\"method\":\"Browser.close\"}", cts.Token);
            try { await Receive(sock, 2, cts.Token); } catch { }
        } finally {
            // the profile is written when Chrome closes; give it a moment, then make sure it's gone
            for (int i = 0; i < 40 && !chrome.HasExited; i++) await Task.Delay(100);
            if (!chrome.HasExited) try { chrome.Kill(true); } catch { }
        }
    }

    static Task Send(ClientWebSocket s, string text, CancellationToken ct) =>
        s.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct);

    static async Task<JsonObject?> Receive(ClientWebSocket s, int id, CancellationToken ct) {
        var buf = new byte[64 * 1024];
        while (true) {
            var sb = new StringBuilder();
            WebSocketReceiveResult r;
            do { r = await s.ReceiveAsync(buf, ct); sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count)); } while (!r.EndOfMessage);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            var o = J.Parse(sb.ToString());
            if (o != null && o.Long("id") == id) return o;
        }
    }
}
