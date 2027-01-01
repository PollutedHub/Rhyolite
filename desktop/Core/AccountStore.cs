using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// One Roblox account saved in the account launcher. The login (the .ROBLOSECURITY cookie) is stored
/// encrypted: with Windows' own DPAPI on Windows, with a key file only this user can read elsewhere.
public sealed class SavedAccount {
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public string Display { get; set; } = "";
    public string Secret { get; set; } = "";
    public DateTime Added { get; set; }
    public DateTime LastUsed { get; set; }
    public string Group { get; set; } = "";
    /// Roblox ended this login (cookie expired): the account has to be signed in again
    public bool Expired { get; set; }
    /// Roblox locked it for suspicious activity: someone has to confirm they're human on roblox.com before it can launch
    public bool Locked { get; set; }
    public DateTime Refreshed { get; set; }
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = new();
}

/// Why starting Roblox as an account failed. The code is shown with the message.
public sealed class AccountException(string code, string message) : Exception(message) {
    public string Code { get; } = code;
    public bool Expired => Code == "E401";
}

/// Saved accounts for the launcher (launcher_accounts.json in Rhyolite's own folder).
public static class AccountStore {
    static readonly object mu = new();
    static List<SavedAccount>? list;
    static string FilePath => Paths.File("launcher_accounts.json");

    public static List<SavedAccount> All() {
        lock (mu) {
            if (list == null) {
                try { list = JsonSerializer.Deserialize<List<SavedAccount>>(File.ReadAllText(FilePath)); } catch { }
                list ??= new();
            }
            return list.OrderBy(a => a.Added).ToList();
        }
    }
    public static string File_ => FilePath;
    /// raised after the accounts were written to disk (the backups listen)
    public static event Action? Saved;
    static void Save() { try { File.WriteAllText(FilePath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true })); } catch { } try { Saved?.Invoke(); } catch { } }
    /// read the file again (after a backup was restored)
    public static void Reload() { lock (mu) list = null; }

    /// adds the account, or refreshes the login of one that is already saved
    public static SavedAccount Put(long id, string name, string display, string cookie) {
        lock (mu) {
            All();
            var a = list!.FirstOrDefault(x => x.UserId == id);
            if (a == null) { a = new SavedAccount { UserId = id, Added = DateTime.UtcNow }; list!.Add(a); }
            a.Name = name; a.Display = display; a.Secret = Vault.Protect(cookie); a.Expired = false; a.Refreshed = DateTime.UtcNow;
            Save(); return a;
        }
    }
    public static void Remove(long id) { lock (mu) { All(); list!.RemoveAll(x => x.UserId == id); Save(); } Keychain.Remove(id); }
    public static void SetNotes(long id, string notes, List<string> tags) {
        lock (mu) { All(); var a = list!.FirstOrDefault(x => x.UserId == id); if (a == null) return; a.Notes = notes.Trim(); a.Tags = tags.Select(t => t.Trim()).Where(t => t != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList(); Save(); }
    }
    public static List<string> AllTags() => All().SelectMany(a => a.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    /// an account's login just stopped working (for "Sign in again by itself")
    public static event Action<long>? ExpiredNow;
    public static void Used(long id) { lock (mu) { All(); var a = list!.FirstOrDefault(x => x.UserId == id); if (a != null) { a.LastUsed = DateTime.UtcNow; Save(); } } }
    public static void SetGroup(long id, string group) { lock (mu) { All(); var a = list!.FirstOrDefault(x => x.UserId == id); if (a != null) { a.Group = group; Save(); } } }
    public static void SetExpired(long id, bool expired) {
        bool now = false;
        lock (mu) { All(); var a = list!.FirstOrDefault(x => x.UserId == id); if (a != null && a.Expired != expired) { a.Expired = expired; Save(); now = expired; } }
        if (now) try { ExpiredNow?.Invoke(id); } catch { }
    }
    public static void SetLocked(long id, bool locked) { lock (mu) { All(); var a = list!.FirstOrDefault(x => x.UserId == id); if (a != null && a.Locked != locked) { a.Locked = locked; Save(); } } }
    public static string? Cookie(SavedAccount a) => Vault.Unprotect(a.Secret);
}

/// Keeps a login secret safe on disk.
static class Vault {
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);

    static byte[] Dpapi(byte[] data, bool protect) {
        var inp = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
        try {
            Marshal.Copy(data, 0, inp.Data, data.Length);
            bool ok = protect ? CryptProtectData(ref inp, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var o) : CryptUnprotectData(ref inp, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out o);
            if (!ok) throw new CryptographicException("DPAPI failed");
            try { var outp = new byte[o.Size]; Marshal.Copy(o.Data, outp, 0, o.Size); return outp; } finally { LocalFree(o.Data); }
        } finally { Marshal.FreeHGlobal(inp.Data); }
    }

    static byte[] Key() {
        var path = Paths.File("launcher.key");
        try { var k = File.ReadAllBytes(path); if (k.Length == 32) return k; } catch { }
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, key);
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        return key;
    }

    public static string Protect(string secret) {
        var data = Encoding.UTF8.GetBytes(secret);
        if (OperatingSystem.IsWindows()) return "w" + Convert.ToBase64String(Dpapi(data, true));
        var nonce = RandomNumberGenerator.GetBytes(12); var tag = new byte[16]; var cipher = new byte[data.Length];
        using (var g = new AesGcm(Key(), 16)) g.Encrypt(nonce, data, cipher, tag);
        return "k" + Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }
    public static string? Unprotect(string text) {
        try {
            if (text.Length < 2) return null;
            var raw = Convert.FromBase64String(text[1..]);
            if (text[0] == 'w' && OperatingSystem.IsWindows()) return Encoding.UTF8.GetString(Dpapi(raw, false));
            if (text[0] == 'k') {
                var cipher = raw[28..]; var plain = new byte[cipher.Length];
                using var g = new AesGcm(Key(), 16); g.Decrypt(raw[..12], cipher, raw[12..28], plain);
                return Encoding.UTF8.GetString(plain);
            }
        } catch { }
        return null;
    }
}

/// macOS: Roblox refuses a second copy for two separate reasons — a named semaphore it holds itself, and
/// an "LSMultipleInstancesProhibited" flag in its own Info.plist that LaunchServices checks. Clearing either
/// alone isn't enough. For each launch while "Multi Roblox" is on, this runs a private copy of the app with
/// that flag cleared, and releases Roblox's own semaphore right before opening it.
static class MacMulti {
    [DllImport("libc", SetLastError = true)] static extern int sem_unlink(string name);
    public static void BreakLock() { try { sem_unlink("/RobloxPlayerUniq"); } catch { } }

    const string App = "/Applications/Roblox.app";

    /// Makes a fresh copy of Roblox.app with multi-instance allowed, or null if that failed
    /// (missing install, no disk space, sandboxing) — callers fall back to the normal single-instance open.
    public static string? NewCopy() {
        try {
            if (!Directory.Exists(App)) return null;
            var root = Path.Combine(Path.GetTempPath(), "rhyolite-multiroblox");
            Directory.CreateDirectory(root);
            CleanOld(root);
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, "Roblox.app");
            if (Run("cp", "-a", App, dest) != 0) { try { Directory.Delete(dir, true); } catch { } return null; }
            Run("plutil", "-replace", "LSMultipleInstancesProhibited", "-bool", "NO", Path.Combine(dest, "Contents", "Info.plist"));
            return dest;
        } catch { return null; }
    }

    /// Each launch gets its own copy under the temp folder; old ones (Roblox has since quit) are swept up here
    /// rather than deleted immediately, since the copy has to outlive the `open` call that launches it.
    static void CleanOld(string root) {
        try { foreach (var d in Directory.GetDirectories(root)) if (Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddHours(-6)) Directory.Delete(d, true); } catch { }
    }

    static int Run(string exe, params string[] args) {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p == null) return -1;
        p.WaitForExit();
        return p.ExitCode;
    }
}

/// Signing in to Roblox and starting it as a saved account.
public static class AccountLauncher {
    static readonly HttpClient Api = new(new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15) };
    const string CookieName = ".ROBLOSECURITY";

    static HttpRequestMessage Req(HttpMethod m, string url, string cookie) {
        var r = new HttpRequestMessage(m, url);
        r.Headers.TryAddWithoutValidation("Cookie", CookieName + "=" + cookie);
        r.Headers.UserAgent.ParseAdd("RhyoliteLoader/" + App.Version);
        return r;
    }
    /// the cookie on its own, whether it was pasted with its name or not
    public static string CleanCookie(string text) {
        text = (text ?? "").Trim().Trim('"');
        int i = text.IndexOf(CookieName + "=", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) { text = text[(i + CookieName.Length + 1)..]; int e = text.IndexOf(';'); if (e >= 0) text = text[..e]; }
        return text.Trim();
    }

    /// who a login belongs to; null when Roblox doesn't accept it
    public static async Task<(long id, string name, string display)?> Who(string cookie, CancellationToken ct = default) => (await Check(cookie, ct)).who;

    /// status: 200 fine, 401 Roblox ended the login, 0 couldn't ask, anything else is Roblox's answer
    public static async Task<(int status, (long id, string name, string display)? who)> Check(string cookie, CancellationToken ct = default) {
        if (cookie.Length < 20) return (401, null);
        try {
            using var res = await Api.SendAsync(Req(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated", cookie), ct);
            if (!res.IsSuccessStatusCode) return ((int)res.StatusCode, null);
            var b = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
            long id = b.Long("id"); return id == 0 ? (401, null) : (200, (id, b.Str("name"), b.Str("displayName")));
        } catch { return (0, null); }
    }

    /// Saves an account from a cookie that was pasted in
    public static async Task<SavedAccount> AddCookie(string text) {
        var cookie = CleanCookie(text);
        var who = await Who(cookie) ?? throw new Exception("Roblox didn't accept that cookie");
        return AccountStore.Put(who.id, who.name, who.display, cookie);
    }

    /* ---------- sign in: a clean browser window opens on Roblox's own login page ---------- */
    static string? FindBrowser() {
        var found = new List<string>();
        if (OperatingSystem.IsWindows()) {
            // Chrome first (wherever it's installed), then Brave, then Edge (every Windows PC has Edge)
            var roots = new[] { "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" }.Select(Environment.GetEnvironmentVariable).Where(b => !string.IsNullOrEmpty(b)).ToList();
            foreach (var b in roots) found.Add(Path.Combine(b!, "Google", "Chrome", "Application", "chrome.exe"));
            foreach (var b in roots) found.Add(Path.Combine(b!, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));
            foreach (var b in roots) found.Add(Path.Combine(b!, "Microsoft", "Edge", "Application", "msedge.exe"));
        } else if (OperatingSystem.IsMacOS()) {
            foreach (var d in new[] { "/Applications", Path.Combine(Paths.Home, "Applications") }) {
                found.Add(Path.Combine(d, "Google Chrome.app", "Contents", "MacOS", "Google Chrome"));
                found.Add(Path.Combine(d, "Microsoft Edge.app", "Contents", "MacOS", "Microsoft Edge"));
                found.Add(Path.Combine(d, "Brave Browser.app", "Contents", "MacOS", "Brave Browser"));
                found.Add(Path.Combine(d, "Chromium.app", "Contents", "MacOS", "Chromium"));
            }
            // last resort: Safari has no "--user-data-dir" of its own, so unlike the ones above this
            // reuses the person's actual Safari session rather than a disposable one — see SignInSafari
            found.Add("/Applications/Safari.app/Contents/MacOS/Safari");
        } else {
            foreach (var n in new[] { "google-chrome", "google-chrome-stable", "microsoft-edge", "brave-browser", "chromium", "chromium-browser" })
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) found.Add(Path.Combine(dir, n));
        }
        return found.FirstOrDefault(File.Exists);
    }
    public static bool HasBrowser => FindBrowser() != null;

    static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

    /// asks the browser for its cookies over its debugging port
    static async Task<string?> RobloxCookie(int port, CancellationToken ct) {
        var ver = JsonNode.Parse(await Api.GetStringAsync($"http://127.0.0.1:{port}/json/version", ct));
        var url = ver.Str("webSocketDebuggerUrl"); if (url == "") return null;
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(url), ct);
        await ws.SendAsync(Encoding.UTF8.GetBytes("{\"id\":1,\"method\":\"Storage.getCookies\"}"), WebSocketMessageType.Text, true, ct);
        var buf = new byte[1 << 16];
        while (true) {
            using var ms = new MemoryStream(); WebSocketReceiveResult r;
            do { r = await ws.ReceiveAsync(buf, ct); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            if (JsonNode.Parse(ms.ToArray()) is not JsonObject o || o.Long("id") != 1) continue;
            foreach (var c in o.Obj("result").Arr("cookies").OfType<JsonObject>())
                if (c.Str("name") == CookieName && c.Str("domain").Contains("roblox.com")) return c.Str("value");
            return null;
        }
    }

    /// Opens Roblox.com already signed in as this account, in a clean browser window (its own empty profile), so a
    /// locked account can be unlocked there ("confirm you're human"). The window stays open for the person; Rhyolite
    /// checks every 10 seconds (for 15 minutes) and says when the account works again.
    public static async Task OpenSignedIn(SavedAccount acc, Action<string> status) {
        var cookie = AccountStore.Cookie(acc) ?? throw new Exception("Couldn't read this account's saved login");
        var exe = FindBrowser() ?? throw new Exception("No Chrome, Edge or Brave found");
        if (exe.EndsWith("/Safari", StringComparison.Ordinal)) {
            // Safari can't be handed a login: Roblox's page, to sign in by hand
            Process.Start(new ProcessStartInfo("https://www.roblox.com/login") { UseShellExecute = true });
            status("Sign in as " + acc.Name + " on Roblox.com and confirm you're human");
        } else {
            int port = FreePort();
            var dir = Path.Combine(Path.GetTempPath(), "rhyolite-unlock-" + Guid.NewGuid().ToString("N")[..8]);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in new[] { "--remote-debugging-port=" + port, "--user-data-dir=" + dir, "--no-first-run", "--no-default-browser-check", "--disable-sync", "--new-window", "about:blank" }) psi.ArgumentList.Add(a);
            Process.Start(psi);
            // the login goes into that window's own profile, then it opens Roblox's home page (where Roblox asks)
            string url = "";
            for (int i = 0; i < 40 && url == ""; i++) { await Task.Delay(250); try { url = JsonNode.Parse(await Api.GetStringAsync($"http://127.0.0.1:{port}/json/version")).Str("webSocketDebuggerUrl"); } catch { } }
            if (url == "") throw new Exception("Couldn't control the browser window");
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(url), CancellationToken.None);
            async Task Send(string json) { await ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None); await Task.Delay(300); }
            var set = new JsonObject { ["id"] = 1, ["method"] = "Storage.setCookies", ["params"] = new JsonObject { ["cookies"] = new JsonArray(new JsonObject {
                ["name"] = CookieName, ["value"] = cookie, ["domain"] = ".roblox.com", ["path"] = "/", ["secure"] = true, ["httpOnly"] = true, ["sameSite"] = "Lax",
                ["expires"] = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds() }) } };
            await Send(set.ToJsonString());
            await Send(new JsonObject { ["id"] = 2, ["method"] = "Target.createTarget", ["params"] = new JsonObject { ["url"] = "https://www.roblox.com/home" } }.ToJsonString());
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
            status("Press Continue on Roblox.com and confirm you're human");
        }
        // when it works again: unlocked
        _ = Task.Run(async () => {
            for (int i = 0; i < 90; i++) {
                await Task.Delay(10_000);
                var (st, who) = await Check(cookie);
                if (who != null) { AccountStore.SetLocked(acc.UserId, false); status("unlocked"); return; }
                if (st == 401) return;
            }
        });
    }

    /// Opens a clean browser window (its own empty profile) on Roblox's login page, waits until the
    /// person has signed in there (password, 2-step, captcha: all done by Roblox itself), saves the
    /// account and closes the window again.
    /// With a username and password (typed into Rhyolite), they're filled in on Roblox's page and sent for you;
    /// only a check Roblox asks for (captcha, 2-step) is left to do in the window. They're never saved.
    public static async Task<SavedAccount> SignIn(Action<string> status, CancellationToken ct, string user = "", string pass = "") {
        var exe = FindBrowser() ?? throw new Exception("No Chrome, Edge, Brave or Safari found. Use \"Paste cookie\" instead");
        bool auto = user.Trim() != "" && pass != "";
        if (exe.EndsWith("/Safari", StringComparison.Ordinal)) return await SignInSafari(status, ct, auto ? user.Trim() : "", auto ? pass : "");
        return await OpenAndWait(exe, "https://www.roblox.com/login", auto ? "Signing in as " + user.Trim() + "…" : "Sign in to Roblox in the window that opened",
            !auto ? null : async (port, tok) => {
                var r = await AutoFill(port, user.Trim(), pass, tok);
                status(r ? "Signing in as " + user.Trim() + "… If Roblox shows a check, finish it in the window" : "Couldn't fill the login in. Sign in in the window that opened");
            }, status, ct);
    }

    /// what's typed into Rhyolite for a new account (only handed to Roblox's own sign-up page, never saved)
    public sealed record NewAccount(string Username, string Contact, string Password, DateTime Birthday, string Gender);

    /// Create account: opens Roblox's own sign-up page in a clean browser window, fills the form in and presses its
    /// Sign Up button, once. Roblox creates the account itself; any check it shows (captcha) is done by the person in
    /// that window. Once Roblox has signed the new account in, it's saved like any other and the window closes.
    public static async Task<SavedAccount> SignUp(NewAccount info, Action<string> status, CancellationToken ct) {
        var exe = FindBrowser() ?? throw new Exception("No Chrome, Edge or Brave found");
        if (exe.EndsWith("/Safari", StringComparison.Ordinal)) throw new Exception("Creating an account needs Chrome, Edge or Brave installed");
        return await OpenAndWait(exe, "https://www.roblox.com/", "Creating " + info.Username + "…", async (port, tok) => {
            var r = await AutoSignUp(port, info, tok);
            status(r == "" ? "Creating " + info.Username + "… Finish Roblox's check in the window if it shows one" : r);
        }, status, ct);
    }

    /// a clean browser window (its own empty profile) on url, with fill run against it; waits until Roblox has signed
    /// someone in there, saves that account and closes the window
    static async Task<SavedAccount> OpenAndWait(string exe, string url, string first, Func<int, CancellationToken, Task>? fill, Action<string> status, CancellationToken ct) {
        int port = FreePort();
        var dir = Path.Combine(Path.GetTempPath(), "rhyolite-signin-" + Guid.NewGuid().ToString("N")[..8]);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in new[] { "--remote-debugging-port=" + port, "--user-data-dir=" + dir, "--no-first-run", "--no-default-browser-check", "--disable-sync", "--new-window", url }) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new Exception("Couldn't open the browser");
        using var fillCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try {
            status(first);
            if (fill != null) _ = Task.Run(async () => { try { await fill(port, fillCts.Token); } catch { } });
            var until = DateTime.UtcNow.AddMinutes(10); int fails = 0;
            while (DateTime.UtcNow < until) {
                ct.ThrowIfCancellationRequested();
                string? cookie = null;
                try { cookie = await RobloxCookie(port, ct); fails = 0; }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { if (proc.HasExited && ++fails >= 3) throw new Exception("The sign-in window was closed"); }
                if (cookie != null && await Who(cookie, ct) is { } who) {
                    status("Saving…");
                    return AccountStore.Put(who.id, who.name, who.display, cookie);
                }
                await Task.Delay(1500, ct);
            }
            throw new Exception("Sign-in timed out");
        } finally {
            try { fillCts.Cancel(); } catch { }
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            _ = Task.Run(async () => { for (int i = 0; i < 5; i++) { await Task.Delay(1500); try { Directory.Delete(dir, true); return; } catch { } } });
        }
    }

    /// finds the login fields and the button that sends them (by its words, in the same form as the password: never
    /// the search bar's button at the top of the page), and turns down a cookie banner first. Shared by both browsers.
    const string FindLogin = """
            (() => {
              if (!/(^|\.)roblox\.com$/.test(location.hostname)) return JSON.stringify({ wait: 1 });
              const vis = el => { if (!el) return false; const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden'; };
              const pick = sels => { for (const s of sels) for (const el of document.querySelectorAll(s)) if (vis(el)) return el; return null; };
              const u = pick(['#login-username', 'input[name="username"]', 'input[autocomplete~="username"]', 'input[type="email"]']);
              const p = pick(['#login-password', 'input[name="password"]', 'input[type="password"]']);
              const words = /^\s*(sign\s*in|log\s*in|login|continue|next)\s*$/i;
              const scope = (p || u)?.closest('form') || (p || u)?.closest('[class*="login"], [class*="Login"], [class*="sign"], [class*="Sign"]') || document;
              let b = pick(['#login-button']);
              if (!b) b = [...scope.querySelectorAll('button, [role="button"], input[type="submit"]')].find(el => vis(el) && words.test(el.innerText || el.value || el.getAttribute('aria-label') || '')) || null;
              if (!b) b = [...document.querySelectorAll('button, [role="button"]')].find(el => vis(el) && words.test(el.innerText || el.getAttribute('aria-label') || '')) || null;
              const box = el => { if (!el) return null; el.scrollIntoView({ block: 'center' }); const r = el.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; };
              // a cookie banner (UK / EU) lays a see-through layer over the whole page: turn it down first (only in
              // this throwaway window), or a click meant for the button lands on that layer
              const nope = [...document.querySelectorAll('button, [role="button"]')].find(el => vis(el) && /^\s*(decline all|reject all|decline|reject)\s*$/i.test(el.innerText || ''));
              if (nope && !window.__rhyCookie) { window.__rhyCookie = 1; nope.click(); return JSON.stringify({ wait: 1 }); }
              window.__rhyU = u; window.__rhyP = p; window.__rhyB = b;
              const at = b && !b.disabled && b.getAttribute('aria-disabled') !== 'true' ? box(b) : null;
              const hit = at ? document.elementFromPoint(at.x, at.y) : null;
              return JSON.stringify({ u: !!u, p: !!p, uv: u ? u.value : '', pv: p ? p.value.length : 0, b: at, covered: !!at && !(hit === b || b.contains(hit)), bOff: !!b && (b.disabled || b.getAttribute('aria-disabled') === 'true') });
            })()
            """;

    /// Fills the username and password in on Roblox's login page (over the browser's debugging port) and presses
    /// its sign-in button, once: typed and clicked the way a person would (real key and mouse input), so it works
    /// on both of Roblox's login pages ("Log In" and the newer "Sign in"). A wrong password isn't tried again
    /// (Roblox would lock the account out), so the window stays open for the person to fix it. true: it was sent.
    static async Task<bool> AutoFill(int port, string user, string pass, CancellationToken ct) {

        var until = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < until) {
            ct.ThrowIfCancellationRequested();
            try {
                var targets = JsonNode.Parse(await Api.GetStringAsync($"http://127.0.0.1:{port}/json/list", ct)) as JsonArray;
                var page = targets?.OfType<JsonObject>().FirstOrDefault(t => t.Str("type") == "page" && t.Str("url").Contains("roblox.com"));
                var url = page?.Str("webSocketDebuggerUrl") ?? "";
                if (url == "") { await Task.Delay(500, ct); continue; }
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri(url), ct);
                var cdp = new Cdp(ws);
                await cdp.Call("Page.bringToFront", null, ct);
                int usernameTicks = 0, typedU = 0, typedP = 0;
                while (DateTime.UtcNow < until) {
                    var st = JsonNode.Parse(await cdp.Eval(FindLogin, ct)) as JsonObject;
                    if (st == null || st.Bool("wait") || (!st.Bool("u") && !st.Bool("p"))) { await Task.Delay(500, ct); continue; }
                    // type into a field: focus it, clear it, then real text input
                    async Task Type(string field, string text) {
                        await cdp.Eval($"(() => {{ const el = window.{field}; el.focus(); el.select && el.select(); return 1; }})()", ct);
                        await cdp.Call("Input.dispatchKeyEvent", new JsonObject { ["type"] = "rawKeyDown", ["key"] = "Backspace", ["code"] = "Backspace", ["windowsVirtualKeyCode"] = 8 }, ct);
                        await cdp.Call("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyUp", ["key"] = "Backspace", ["code"] = "Backspace", ["windowsVirtualKeyCode"] = 8 }, ct);
                        await cdp.Call("Input.insertText", new JsonObject { ["text"] = text }, ct);
                        await Task.Delay(150, ct);
                    }
                    if (st.Bool("u") && st.Str("uv") != user && typedU < 3) { await Type("__rhyU", user); typedU++; continue; }
                    if (st.Bool("p") && st.Long("pv") != pass.Length && typedP < 3) { await Type("__rhyP", pass); typedP++; continue; }
                    // a page asking for the username first: wait a moment for the password box, then press on
                    if (!st.Bool("p") && ++usernameTicks < 4) { await Task.Delay(500, ct); continue; }
                    if (st["b"] is JsonObject && st.Bool("covered")) {
                        // something is still on top of the button: press it directly instead of clicking where it is
                        await Task.Delay(250, ct);
                        await cdp.Eval("(() => { const b = window.__rhyB; const f = b.closest('form'); if (f && f.requestSubmit && b.type === 'submit') f.requestSubmit(b); else b.click(); return 1; })()", ct);
                    } else if (st["b"] is JsonObject at) {
                        await Task.Delay(250, ct);
                        double x = at["x"]?.GetValue<double>() ?? 0, y = at["y"]?.GetValue<double>() ?? 0;
                        await cdp.Call("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseMoved", ["x"] = x, ["y"] = y }, ct);
                        await cdp.Call("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mousePressed", ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = 1 }, ct);
                        await cdp.Call("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseReleased", ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = 1 }, ct);
                    } else if (st.Bool("bOff")) { await Task.Delay(400, ct); continue; } // still greyed out: once more
                    else {
                        // no button found: Enter in the last box, like pressing Enter yourself
                        await cdp.Eval($"(() => {{ (window.__rhyP || window.__rhyU).focus(); return 1; }})()", ct);
                        foreach (var t in new[] { "rawKeyDown", "char", "keyUp" }) {
                            var k = new JsonObject { ["type"] = t, ["key"] = "Enter", ["code"] = "Enter", ["windowsVirtualKeyCode"] = 13 };
                            if (t == "char") k["text"] = "\r";
                            await cdp.Call("Input.dispatchKeyEvent", k, ct);
                        }
                    }
                    if (st.Bool("p")) return true;
                    usernameTicks = -100; await Task.Delay(800, ct); // username-only page: went on to the password page
                }
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { await Task.Delay(700, ct); } // the page was still loading / navigating: once more
        }
        return false;
    }

    /// Safari: the same as AutoFill, through WebDriver (safaridriver): typed with real key input and the button
    /// pressed with a real click, once.
    static async Task<bool> AutoFillSafari(string baseUrl, string sid, string user, string pass, CancellationToken ct) {
        const string El = "element-6066-11e4-a52f-4f735466cecf";
        async Task<JsonNode?> Wd(HttpMethod m, string path, JsonObject? body = null) {
            using var req = new HttpRequestMessage(m, $"{baseUrl}/session/{sid}{path}");
            if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var res = await Api.SendAsync(req, ct);
            var o = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
            if (!res.IsSuccessStatusCode) throw new Exception(o?["value"]?["error"]?.ToString() ?? "webdriver");
            return o?["value"];
        }
        Task<JsonNode?> Run(string js) => Wd(HttpMethod.Post, "/execute/sync", new JsonObject { ["script"] = js, ["args"] = new JsonArray() });
        async Task<string> ElOf(string name) => (await Run("return window." + name + ";"))?[El]?.ToString() ?? throw new Exception("no element");
        async Task Type(string name, string text) {
            var id = await ElOf(name);
            await Wd(HttpMethod.Post, $"/element/{id}/clear", new JsonObject());
            await Wd(HttpMethod.Post, $"/element/{id}/value", new JsonObject { ["text"] = text });
            await Task.Delay(150, ct);
        }
        var until = DateTime.UtcNow.AddSeconds(60); int typedU = 0, typedP = 0, usernameTicks = 0;
        while (DateTime.UtcNow < until) {
            ct.ThrowIfCancellationRequested();
            try {
                var st = JsonNode.Parse((await Run("return " + FindLogin.Trim() + ";"))?.ToString() ?? "") as JsonObject;
                if (st == null || st.Bool("wait") || (!st.Bool("u") && !st.Bool("p"))) { await Task.Delay(500, ct); continue; }
                if (st.Bool("u") && st.Str("uv") != user && typedU < 3) { await Type("__rhyU", user); typedU++; continue; }
                if (st.Bool("p") && st.Long("pv") != pass.Length && typedP < 3) { await Type("__rhyP", pass); typedP++; continue; }
                if (!st.Bool("p") && ++usernameTicks < 4) { await Task.Delay(500, ct); continue; }
                if (st["b"] is JsonObject) {
                    await Task.Delay(250, ct);
                    try { if (st.Bool("covered")) throw new Exception("covered"); await Wd(HttpMethod.Post, $"/element/{await ElOf("__rhyB")}/click", new JsonObject()); }
                    catch (Exception e) when (e is not OperationCanceledException) {
                        await Run("const b = window.__rhyB; const f = b.closest('form'); if (f && f.requestSubmit && b.type === 'submit') f.requestSubmit(b); else b.click(); return 1;");
                    }
                } else if (st.Bool("bOff")) { await Task.Delay(400, ct); continue; }
                else {
                    await Wd(HttpMethod.Post, $"/element/{await ElOf(st.Bool("p") ? "__rhyP" : "__rhyU")}/value", new JsonObject { ["text"] = "\uE007" }); // Enter
                }
                if (st.Bool("p")) return true;
                usernameTicks = -100; await Task.Delay(800, ct);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { await Task.Delay(700, ct); }
        }
        return false;
    }

    /// Roblox's sign-up form: birthday boxes, username, password, email / phone (when the page asks), gender, and the
    /// Sign Up button. The selects are set the way React notices (its own value setter, then a change event)
    const string FindSignUp = """
            ((m, d, y, gender) => {
              if (!/(^|\.)roblox\.com$/.test(location.hostname)) return JSON.stringify({ wait: 1 });
              const vis = el => { if (!el) return false; const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden'; };
              const pick = sels => { for (const s of sels) for (const el of document.querySelectorAll(s)) if (vis(el)) return el; return null; };
              const nope = [...document.querySelectorAll('button, [role="button"]')].find(el => vis(el) && /^\s*(decline all|reject all|decline|reject)\s*$/i.test(el.innerText || ''));
              if (nope && !window.__rhyCookie) { window.__rhyCookie = 1; nope.click(); return JSON.stringify({ wait: 1 }); }
              const u = pick(['#signup-username', 'input[name="signupUsername"]', 'input[placeholder*="sername" i]']);
              const p = pick(['#signup-password', 'input[name="signupPassword"]', 'input[type="password"]']);
              if (!u || !p) return JSON.stringify({ wait: 1 });
              const setSel = (sel, test) => {
                if (!sel) return false;
                const o = [...sel.options].find(test); if (!o) return false;
                if (sel.value === o.value) return true;
                Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(sel, o.value);
                sel.dispatchEvent(new Event('input', { bubbles: true })); sel.dispatchEvent(new Event('change', { bubbles: true }));
                return true;
              };
              const months = ['jan','feb','mar','apr','may','jun','jul','aug','sep','oct','nov','dec'];
              const ms = pick(['#MonthDropdown', 'select[name*="month" i]', 'select[id*="month" i]']);
              const ds = pick(['#DayDropdown', 'select[name*="day" i]', 'select[id*="day" i]']);
              const ys = pick(['#YearDropdown', 'select[name*="year" i]', 'select[id*="year" i]']);
              const bm = setSel(ms, o => o.text.trim().toLowerCase().startsWith(months[m - 1]) || o.value.toLowerCase() === months[m - 1] || (o.value === String(m) && o.index > 0));
              const bd = setSel(ds, o => o.text.trim() === String(d) || o.text.trim() === String(d).padStart(2, '0'));
              const by = setSel(ys, o => o.text.trim() === String(y));
              const e = pick(['#signup-email', 'input[name="signupEmail"]', 'input[type="email"]']);
              const t = pick(['#signup-phone', 'input[name="signupPhone"]', 'input[type="tel"]']);
              let g = null;
              if (gender) g = pick(gender === 'f' ? ['#FemaleButton', 'button[aria-label="Female" i]', '[title="Female" i]'] : ['#MaleButton', 'button[aria-label="Male" i]', '[title="Male" i]']);
              if (g && !window.__rhyG) { window.__rhyG = 1; g.click(); }
              let b = pick(['#signup-button']);
              if (!b) b = [...document.querySelectorAll('button, [role="button"], input[type="submit"]')].find(el => vis(el) && /^\s*(sign\s*up|create( account)?|continue)\s*$/i.test(el.innerText || el.value || '')) || null;
              window.__rhyU = u; window.__rhyP = p; window.__rhyE = e; window.__rhyT = t; window.__rhyB = b;
              const box = el => { if (!el) return null; el.scrollIntoView({ block: 'center' }); const r = el.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; };
              const at = b && !b.disabled ? box(b) : null;
              const hit = at ? document.elementFromPoint(at.x, at.y) : null;
              return JSON.stringify({ uv: u.value, pv: p.value.length, e: !!e, ev: e ? e.value : '', t: !!t, tv: t ? t.value : '', birthday: bm && bd && by, b: at, covered: !!at && !(hit === b || b.contains(hit)) });
            })
            """;

    /// fills Roblox's sign-up form in and presses Sign Up once. "": sent; otherwise what's left for the person to do
    static async Task<string> AutoSignUp(int port, NewAccount info, CancellationToken ct) {
        var until = DateTime.UtcNow.AddSeconds(60);
        bool phone = !info.Contact.Contains('@') && info.Contact.Any(char.IsDigit);
        string g = info.Gender switch { "female" => "f", "male" => "m", _ => "" };
        string call = $"{FindSignUp}({info.Birthday.Month},{info.Birthday.Day},{info.Birthday.Year},{JsonValue.Create(g).ToJsonString()})";
        while (DateTime.UtcNow < until) {
            ct.ThrowIfCancellationRequested();
            try {
                var targets = JsonNode.Parse(await Api.GetStringAsync($"http://127.0.0.1:{port}/json/list", ct)) as JsonArray;
                var page = targets?.OfType<JsonObject>().FirstOrDefault(t => t.Str("type") == "page" && t.Str("url").Contains("roblox.com"));
                var url = page?.Str("webSocketDebuggerUrl") ?? "";
                if (url == "") { await Task.Delay(500, ct); continue; }
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri(url), ct);
                var cdp = new Cdp(ws);
                await cdp.Call("Page.bringToFront", null, ct);
                int tu = 0, tp = 0, tc = 0, waits = 0;
                bool contactAsked = false;
                while (DateTime.UtcNow < until) {
                    var st = JsonNode.Parse(await cdp.Eval(call, ct)) as JsonObject;
                    if (st == null || st.Bool("wait")) { await Task.Delay(500, ct); continue; }
                    async Task Type(string field, string text) {
                        await cdp.Eval($"(() => {{ const el = window.{field}; el.focus(); el.select && el.select(); return 1; }})()", ct);
                        await cdp.Call("Input.dispatchKeyEvent", new JsonObject { ["type"] = "rawKeyDown", ["key"] = "Backspace", ["code"] = "Backspace", ["windowsVirtualKeyCode"] = 8 }, ct);
                        await cdp.Call("Input.dispatchKeyEvent", new JsonObject { ["type"] = "keyUp", ["key"] = "Backspace", ["code"] = "Backspace", ["windowsVirtualKeyCode"] = 8 }, ct);
                        await cdp.Call("Input.insertText", new JsonObject { ["text"] = text }, ct);
                        await Task.Delay(150, ct);
                    }
                    if (!st.Bool("birthday") && ++waits < 6) { await Task.Delay(400, ct); continue; } // (the boxes fill in a moment after the page)
                    if (st.Str("uv") != info.Username && tu < 3) { await Type("__rhyU", info.Username); tu++; continue; }
                    if (st.Long("pv") != info.Password.Length && tp < 3) { await Type("__rhyP", info.Password); tp++; continue; }
                    if (info.Contact != "") {
                        string field = phone ? (st.Bool("t") ? "__rhyT" : st.Bool("e") ? "__rhyE" : "") : (st.Bool("e") ? "__rhyE" : "");
                        string have = field == "__rhyT" ? st.Str("tv") : st.Str("ev");
                        if (field != "") { contactAsked = true; if (have != info.Contact && tc < 3) { await Type(field, info.Contact); tc++; continue; } }
                    }
                    if (st["b"] is not JsonObject at) { await Task.Delay(500, ct); continue; }
                    await Task.Delay(300, ct);
                    if (st.Bool("covered")) await cdp.Eval("(() => { window.__rhyB.click(); return 1; })()", ct);
                    else {
                        double x = at["x"]?.GetValue<double>() ?? 0, y = at["y"]?.GetValue<double>() ?? 0;
                        await cdp.Call("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseMoved", ["x"] = x, ["y"] = y }, ct);
                        await cdp.Call("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mousePressed", ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = 1 }, ct);
                        await cdp.Call("Input.dispatchMouseEvent", new JsonObject { ["type"] = "mouseReleased", ["x"] = x, ["y"] = y, ["button"] = "left", ["clickCount"] = 1 }, ct);
                    }
                    var note = !st.Bool("birthday") ? "Couldn't pick the birthday: set it in the window, then press Sign Up" : "";
                    if (note == "" && info.Contact != "" && !contactAsked) note = "Creating " + info.Username + "… Roblox didn't ask for the " + (phone ? "phone" : "email") + " here: add it in Roblox's settings afterwards";
                    return note;
                }
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { await Task.Delay(700, ct); }
        }
        return "Couldn't fill the form in. Fill it in in the window and press Sign Up";
    }

    /// a small Chrome DevTools Protocol connection to one page: calls and their answers (events are skipped)
    sealed class Cdp(ClientWebSocket ws) {
        int id; readonly byte[] buf = new byte[1 << 16];
        public async Task<JsonObject> Call(string method, JsonObject? args, CancellationToken ct) {
            var mine = ++id;
            var msg = new JsonObject { ["id"] = mine, ["method"] = method };
            if (args != null) msg["params"] = args;
            await ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, ct);
            while (true) {
                using var ms = new MemoryStream(); WebSocketReceiveResult r;
                do { r = await ws.ReceiveAsync(buf, ct); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) throw new Exception("closed");
                if (JsonNode.Parse(ms.ToArray()) is JsonObject o && o.Long("id") == mine) {
                    if (o["exceptionDetails"] != null || o.Obj("result")["exceptionDetails"] != null) throw new Exception("script failed");
                    return o.Obj("result");
                }
            }
        }
        public async Task<string> Eval(string js, CancellationToken ct) =>
            (await Call("Runtime.evaluate", new JsonObject { ["expression"] = js, ["returnByValue"] = true }, ct)).Obj("result").Str("value");
    }

    /// Safari has no CDP and no "--user-data-dir" of its own, so it's driven through Apple's own
    /// automation bridge (WebDriver, via safaridriver) instead, and reuses the real Safari window/session
    /// rather than a disposable one — if the person's already signed in to Roblox in Safari this picks
    /// that cookie up immediately, and whatever cookie Roblox sets stays in their real Safari afterward.
    static async Task<SavedAccount> SignInSafari(Action<string> status, CancellationToken ct, string user = "", string pass = "") {
        int port = FreePort();
        var psi = new ProcessStartInfo("/usr/bin/safaridriver") { UseShellExecute = false };
        psi.ArgumentList.Add("--port"); psi.ArgumentList.Add(port.ToString());
        using var proc = Process.Start(psi) ?? throw new Exception("Couldn't start safaridriver");
        var baseUrl = $"http://127.0.0.1:{port}";
        string? sid = null;
        try {
            await Task.Delay(400, ct); // give safaridriver a moment to start listening
            try {
                using var res = await Api.PostAsync($"{baseUrl}/session",
                    new StringContent("{\"capabilities\":{\"alwaysMatch\":{\"browserName\":\"safari\"}}}", Encoding.UTF8, "application/json"), ct);
                var body = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
                if (!res.IsSuccessStatusCode || body?["value"]?["sessionId"] is not { } sidNode)
                    throw new Exception("Safari refused the automation session");
                sid = sidNode.GetValue<string>();
            } catch (Exception e) when (e is not OperationCanceledException) {
                throw new Exception("Safari needs \"Allow Remote Automation\" turned on once — run \"safaridriver --enable\" in Terminal (it'll ask for your Mac password), " +
                    "or in Safari go to Settings → Advanced → turn on the Develop menu, then Develop → Allow Remote Automation. Then try again.");
            }
            await Api.PostAsync($"{baseUrl}/session/{sid}/url",
                new StringContent("{\"url\":\"https://www.roblox.com/login\"}", Encoding.UTF8, "application/json"), ct);
            if (user != "") {
                status("Signing in as " + user + "…");
                var who = sid;
                _ = Task.Run(async () => {
                    try {
                        var r = await AutoFillSafari(baseUrl, who, user, pass, ct);
                        status(r ? "Signing in as " + user + "… If Roblox shows a check, finish it in the window" : "Couldn't fill the login in. Sign in in the Safari window that opened");
                    } catch { }
                });
            } else status("Sign in to Roblox in the Safari window that opened");
            var until = DateTime.UtcNow.AddMinutes(10);
            while (DateTime.UtcNow < until) {
                ct.ThrowIfCancellationRequested();
                try {
                    using var cr = await Api.GetAsync($"{baseUrl}/session/{sid}/cookie/{CookieName}", ct);
                    if (cr.IsSuccessStatusCode) {
                        var c = JsonNode.Parse(await cr.Content.ReadAsStringAsync(ct));
                        if (c?["value"]?["value"]?.GetValue<string>() is { Length: > 0 } cookie && await Who(cookie, ct) is { } who) {
                            status("Saving…");
                            return AccountStore.Put(who.id, who.name, who.display, cookie);
                        }
                    }
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { }
                await Task.Delay(1500, ct);
            }
            throw new Exception("Sign-in timed out");
        } finally {
            if (sid != null) try { await Api.DeleteAsync($"{baseUrl}/session/{sid}", CancellationToken.None); } catch { }
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
        }
    }

    /* ---------- start Roblox as a saved account ---------- */
    /// Roblox only lets one copy run because of a named mutex. Holding it here lets several accounts run at once (Windows).
    /// (works with Roblox already open too: its hold on the mutex is closed first, see MultiRoblox)
    public static void AllowMultiple() {
        if (!OperatingSystem.IsWindows()) return;
        if (!AccountSettings.Get().Multi) { MultiRoblox.Release(); return; }
        MultiRoblox.Ensure();
    }
    static void BeforeLaunch() { if (OperatingSystem.IsWindows() && AccountSettings.Get().Multi) MultiRoblox.BeforeLaunch(); }

    /// Starts Roblox signed in as this account: in `place`, or at Roblox's main menu when place is 0.
    /// Throws AccountException (E401 = the login expired and the account has to be signed in again).
    /// exe: a particular installed Roblox to start (null: whichever Roblox links open)
    /// linkCode: a private server's link code (with its place); followUser: join whatever server that user is in
    public static async Task Start(SavedAccount acc, long place, string job = "", string? exe = null, string linkCode = "", long followUser = 0) {
        await Task.Run(Optimise.MakeRoom); // Auto Limit: room for one more first
        var cookie = AccountStore.Cookie(acc) ?? throw new AccountException("E401", "Couldn't read this account's saved login");
        // True headless: route straight to the native C++ client and skip the
        // entire Roblox launch flow (no ticket, no roblox-player URI, no GPU).
        if (Launch.Cached().TrueHeadless && place != 0) {
            string diag = $"{DateTime.Now:HH:mm:ss.fff} account-launcher: TrueHeadless=on place={place} account={acc.UserId}; ";
            try {
                var ok = await NativeHeadless.EnsureAsync();
                diag += ok ? "ensure=ok; " : "ensure=NOT_OK; ";
                if (ok) {
                    var pid = NativeHeadless.Spawn(place, cookie);
                    AccountStore.Used(acc.UserId);
                    AccountServices.Launched(acc, place, job);
                    try { File.AppendAllText(Paths.File("native_headless.log"), diag + $"SPAWNED pid {pid}\n"); } catch { }
                    return;
                }
            } catch (Exception ex) { diag += "exception: " + ex.GetType().Name + ": " + ex.Message + "; "; }
            try { File.AppendAllText(Paths.File("native_headless.log"), diag + "FALLBACK\n"); } catch { }
        }
        var (st, who) = await Check(cookie);
        if (who == null) {
            if (st == 401) { AccountStore.SetExpired(acc.UserId, true); throw new AccountException("E401", "Login expired"); }
            // a signed-in account Roblox refuses (403): locked for suspicious activity until someone confirms they're human
            if (st == 403) { AccountStore.SetLocked(acc.UserId, true); throw new AccountException("E423", "Locked by Roblox: confirm you're human on Roblox.com"); }
            throw new AccountException(st == 429 ? "E429" : "E503", st == 429 ? "Roblox says too many tries, wait a minute" : "Couldn't reach Roblox" + (st != 0 ? " (" + st + ")" : ""));
        }
        AccountStore.SetExpired(acc.UserId, false); AccountStore.SetLocked(acc.UserId, false);
        if (exe == ChromePlay.Marker) { // Google Chrome, signed in as this account, on the game's page (Roblox's Web Play)
            await ChromePlay.Open(acc, cookie, place);
            return;
        }
        if (exe == WebClient.Marker) { // the WebClient signs in with the login itself: no ticket, no roblox-player link
            if (followUser != 0 || linkCode != "") throw new AccountException("E400", "The WebClient can't follow a player or open a private server link yet: pick a game");
            WebClient.Start(acc, cookie, place, job);
            return;
        }
        // the ticket needs a CSRF token: Roblox hands one out with its first refusal
        string csrf;
        using (var first = await Api.SendAsync(Req(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie))) {
            if ((int)first.StatusCode == 401) { AccountStore.SetExpired(acc.UserId, true); throw new AccountException("E401", "Login expired"); }
            csrf = first.Headers.TryGetValues("x-csrf-token", out var v) ? v.First() : throw new AccountException("E403", "Roblox didn't answer the sign-in request");
        }
        var req = Req(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie);
        req.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf);
        req.Headers.TryAddWithoutValidation("Referer", place != 0 ? "https://www.roblox.com/games/" + place : "https://www.roblox.com/home");
        req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        string ticket;
        using (var res = await Api.SendAsync(req)) {
            if (!res.Headers.TryGetValues("rbx-authentication-ticket", out var t)) {
                int c = (int)res.StatusCode;
                if (c == 401) { AccountStore.SetExpired(acc.UserId, true); throw new AccountException("E401", "Login expired"); }
                throw new AccountException(c == 429 ? "E429" : "E403", c == 429 ? "Roblox says too many tries, wait a minute" : "Roblox wouldn't give a sign-in ticket (" + c + ")");
            }
            ticket = t.First();
        }

        long tracker = Random.Shared.NextInt64(100000000000, 130000000000);
        string uri;
        var common = $"+browsertrackerid:{tracker}+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
        if (place == 0 && followUser == 0) uri = $"roblox-player:1+launchmode:app+gameinfo:{ticket}+launchtime:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}" + common;
        else {
            var launcher = followUser != 0
                ? $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestFollowUser&userId={followUser}&browserTrackerId={tracker}&isPlayTogetherGame=false&joinAttemptId={Guid.NewGuid()}&joinAttemptOrigin=JoinUser"
                : linkCode != ""
                ? $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestPrivateGame&placeId={place}&linkCode={Uri.EscapeDataString(linkCode)}&browserTrackerId={tracker}&isPlayTogetherGame=false&joinAttemptId={Guid.NewGuid()}&joinAttemptOrigin=PlayButton"
                : "https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestGame" + (job != "" ? "Job&gameId=" + Uri.EscapeDataString(job) : "") +
                $"&browserTrackerId={tracker}&placeId={place}&isPlayTogetherGame=false&joinAttemptId={Guid.NewGuid()}&joinAttemptOrigin=PlayButton";
            uri = $"roblox-player:1+launchmode:play+gameinfo:{ticket}+launchtime:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}+placelauncherurl:{Uri.EscapeDataString(launcher)}" + common;
        }

        AllowMultiple(); BeforeLaunch();
        Launch.Apply();
        // Windows: started with Explorer as its parent, so Task Manager doesn't add the Roblox's CPU and RAM to Rhyolite's
        if (OperatingSystem.IsWindows() && (exe != null ? Detached.Start(exe, uri.Contains(' ') ? "\"" + uri + "\"" : uri, Path.GetDirectoryName(exe))
                : Detached.HandlerLine("roblox-player", uri) is { } h && Detached.StartLine(h.cmd, h.dir))) {
            AccountStore.Used(acc.UserId);
            AccountServices.Launched(acc, place, job);
            return;
        }
        ProcessStartInfo psi;
        bool multi = AccountSettings.Get().Multi;
        if (exe != null && OperatingSystem.IsWindows()) psi = new ProcessStartInfo(exe, [uri]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
        else if (exe != null && OperatingSystem.IsMacOS() && !multi) psi = new ProcessStartInfo("open", ["-a", exe, uri]);
        else if (OperatingSystem.IsWindows()) psi = new ProcessStartInfo(uri) { UseShellExecute = true };
        else if (OperatingSystem.IsMacOS()) {
            string? copy = multi ? MacMulti.NewCopy() : null;
            if (copy != null) { MacMulti.BreakLock(); psi = new ProcessStartInfo("open", ["-a", copy, uri]); }
            else psi = new ProcessStartInfo("open", [uri]);
        } else if (Launch.SoberInstalled) psi = new ProcessStartInfo("flatpak", ["run", Launch.SoberId, "--", uri]);
        else psi = new ProcessStartInfo("xdg-open", [uri]);
        Process.Start(psi)?.Dispose();
        if (OperatingSystem.IsMacOS() && multi) _ = Task.Run(async () => { await Task.Delay(3000); MacMulti.BreakLock(); });
        AccountStore.Used(acc.UserId);
        AccountServices.Launched(acc, place, job);
    }

    /// A Roblox share link for a private server (roblox.com/share?code=…&type=Server) -> its place and link code,
    /// asked as this account (Roblox only tells signed-in users). null: not a server link, or it didn't work.
    public static async Task<(long place, string linkCode)?> ResolveShareLink(SavedAccount acc, string code) {
        try {
            var cookie = AccountStore.Cookie(acc); if (cookie == null) return null;
            const string url = "https://apis.roblox.com/sharelinks/v1/resolve-link";
            var body = new JsonObject { ["linkId"] = code, ["linkType"] = "Server" }.ToJsonString();
            string csrf;
            using (var first = await Api.SendAsync(new Func<HttpRequestMessage>(() => { var r = Req(HttpMethod.Post, url, cookie); r.Content = new StringContent(body, Encoding.UTF8, "application/json"); return r; })()))
                csrf = first.Headers.TryGetValues("x-csrf-token", out var v) ? v.First() : "";
            var req = Req(HttpMethod.Post, url, cookie);
            req.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf);
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await Api.SendAsync(req);
            var o = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject;
            var d = o?.Obj("privateServerInviteData");
            if (d == null || d.Long("placeId") == 0 || d.Str("linkCode") == "") return null;
            return (d.Long("placeId"), d.Str("linkCode"));
        } catch { return null; }
    }

    /// A fresh sign-in ticket for the account (a one-time key for Roblox to start with)
    static async Task<string> Ticket(string cookie, string referer) {
        string csrf;
        using (var first = await Api.SendAsync(Req(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie)))
            csrf = first.Headers.TryGetValues("x-csrf-token", out var v) ? v.First() : throw new Exception("no token");
        var req = Req(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie);
        req.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf); req.Headers.TryAddWithoutValidation("Referer", referer);
        req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var res = await Api.SendAsync(req);
        return res.Headers.TryGetValues("rbx-authentication-ticket", out var t) ? t.First() : throw new Exception("no ticket");
    }

    /// Gets the account a new login cookie from Roblox and saves it, so the saved login keeps being fresh.
    /// Only replaces the old one when the new one is checked to be the same account. Returns false when it didn't work.
    public static async Task<bool> Refresh(SavedAccount a) {
        try {
            var cookie = AccountStore.Cookie(a); if (cookie == null) return false;
            var (st, who) = await Check(cookie);
            if (who == null) { if (st == 401) AccountStore.SetExpired(a.UserId, true); return false; }
            var ticket = await Ticket(cookie, "https://www.roblox.com/home");
            string csrf;
            using (var r0 = await Api.SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket/redeem") { Content = new StringContent("{}", Encoding.UTF8, "application/json") }))
                csrf = r0.Headers.TryGetValues("x-csrf-token", out var v) ? v.First() : "";
            var req = new HttpRequestMessage(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket/redeem");
            req.Headers.UserAgent.ParseAdd("RhyoliteLoader/" + App.Version);
            req.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf); req.Headers.TryAddWithoutValidation("RBXAuthenticationNegotiation", "1");
            req.Content = new StringContent(new JsonObject { ["authenticationTicket"] = ticket }.ToJsonString(), Encoding.UTF8, "application/json");
            using var res = await Api.SendAsync(req);
            if (!res.Headers.TryGetValues("Set-Cookie", out var set)) return false;
            foreach (var line in set) {
                int i = line.IndexOf(CookieName + "=", StringComparison.Ordinal); if (i < 0) continue;
                var fresh = CleanCookie(line[i..]); if (fresh.Length < 100 || fresh == cookie) continue;
                var (st2, who2) = await Check(fresh);
                if (who2 is { } w && w.id == a.UserId) { AccountStore.Put(w.id, w.name, w.display, fresh); return true; }
            }
        } catch { }
        return false;
    }
}
