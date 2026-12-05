using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
namespace Rhyolite.Core;

/// Discord Rich Presence: shows on your Discord profile what you're doing in Roblox (the game) or Roblox
/// Studio (the place, the script you're viewing, what you're editing). It talks to the Discord app on this
/// computer over its local IPC pipe (no Discord login or token). Studio details come from the Rhyolite
/// Presence plugin, which posts them to this app (/studio).
public static class Discord {
    public sealed class Settings {
        public bool Enabled { get; set; }
        public string AppId { get; set; } = "";
        public bool ShowGame { get; set; } = true;
        public bool ShowStudio { get; set; } = true;
        public bool ShowScripts { get; set; } = true;
        public bool ShowInstances { get; set; } = true;
        public bool ShowButton { get; set; } = true;
        public bool ShowApp { get; set; } = true;
        public bool ShowExecutor { get; set; } = true;
        public bool ShowCount { get; set; } = true; // "5 Robloxes running"
    }
    static readonly JsonSerializerOptions JO = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static string SettingsPath => Paths.File("discord.json");
    public static Settings Load() { try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath), JO) ?? new(); } catch { return new(); } }
    public static void Save(Settings s) { try { File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, JO)); } catch { } lock (gate) { retryAt = default; last = ""; } }

    // RhyoliteLoader's own Discord application (the update manifest can change it without a new build)
    const string BuiltInId = "1577298871292403802";
    static string? defaultId;
    static bool IdOK(string s) => s.Length is >= 15 and <= 22 && s.All(char.IsAsciiDigit);
    public static string AppId { get {
        if (defaultId == null) { defaultId = BuiltInId; try { var t = File.ReadAllText(Paths.File("discord-app.txt")).Trim(); if (IdOK(t)) defaultId = t; } catch { } }
        return defaultId;
    } }
    public static void SetDefaultId(string id) { id = id.Trim(); if (!IdOK(id) || id == AppId) return; defaultId = id; try { File.WriteAllText(Paths.File("discord-app.txt"), id); } catch { } }

    /* ---------- what you're doing in the app (the window reports it) ---------- */
    static string appText = "", appDetail = ""; static DateTime appAt, appSince;
    public static void SetApp(string activity, string detail) {
        lock (gate) {
            if (activity != appText || appSince == default) appSince = DateTime.UtcNow;
            appText = Cut(activity, 80); appDetail = Cut(detail, 60); appAt = DateTime.UtcNow;
        }
    }
    static (string text, DateTime since) App() {
        lock (gate) {
            if (appText == "" || (DateTime.UtcNow - appAt).TotalSeconds > 70) return ("", default);
            return (appText + (appDetail != "" ? " (" + appDetail + ")" : ""), appSince);
        }
    }

    /* ---------- Studio, reported by the plugin ---------- */
    sealed class StudioState { public string Place = "", Script = "", ScriptClass = "", Selected = "", SelectedClass = ""; public long PlaceId; public int SelectedCount; public bool Playing; public DateTime At, Since; }
    static StudioState studio = new(); static string studioPlace = ""; static DateTime playingAt;
    public static async Task ServeStudio(HttpContext c) {
        if (!Guard(c)) return;
        JsonObject? m; using (var r = new StreamReader(c.Request.Body)) m = J.Parse(await r.ReadToEndAsync());
        if (m == null) { c.Response.StatusCode = 400; return; }
        lock (gate) {
            var now = DateTime.UtcNow;
            if (m.Bool("playing")) { playingAt = now; studio.Playing = true; studio.At = now; }  // from the plugin inside a play test: the rest comes from the editing copy
            else {
                var s = new StudioState { Place = m.Str("place"), PlaceId = m.Long("placeId"), Script = m.Str("script"), ScriptClass = m.Str("scriptClass"), Selected = m.Str("selected"), SelectedClass = m.Str("selectedClass"), SelectedCount = (int)m.Long("selectedCount"),
                    Playing = (now - playingAt).TotalSeconds < 8, At = now, Since = studio.Since };
                if (studioPlace != s.Place || (now - studio.At).TotalMinutes > 2) s.Since = now; // a new Studio session
                studioPlace = s.Place; studio = s;
            }
        }
        c.Response.StatusCode = 204;
    }
    static bool Guard(HttpContext c) {
        var origin = c.Request.Headers.Origin.ToString().Trim().ToLowerInvariant();
        bool ok = c.Request.Method == "POST" && c.Request.Headers["X-Rhyolite"] == "1" && !(origin == "null" || origin.StartsWith("http://") || origin.StartsWith("https://"));
        if (!ok) c.Response.StatusCode = 403;
        return ok;
    }
    public static string StudioText { get { lock (gate) return studio.At != default && (DateTime.UtcNow - studio.At).TotalSeconds < 25 ? "Studio plugin connected (" + studio.Place + ")" : ""; } }
    static bool StudioRunning() {
        if (Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_STUDIO") is { Length: > 0 }) return true;
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) return false;
        // (each process object holds a handle until it's disposed: this ran every 3 seconds)
        try {
            bool any = false;
            foreach (var p in System.Diagnostics.Process.GetProcesses()) { using (p) any |= p.ProcessName.Equals("RobloxStudioBeta", StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals("RobloxStudio", StringComparison.OrdinalIgnoreCase); }
            return any;
        } catch { return false; }
    }

    /// the Studio plugin (installed only when asked to in the app)
    public static string PluginPath {
        get {
            if (OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_ROBLOX") is not { Length: > 0 })
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "Roblox", "Plugins", "RhyolitePresence.lua");
            var local = Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_ROBLOX") is { Length: > 0 } t ? t : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Roblox", "Plugins", "RhyolitePresence.lua");
        }
    }
    public static bool PluginInstalled => File.Exists(PluginPath);
    public static string? InstallPlugin(bool remove) {
        try {
            if (remove) { if (File.Exists(PluginPath)) File.Delete(PluginPath); return null; }
            Directory.CreateDirectory(Path.GetDirectoryName(PluginPath)!);
            using var s = typeof(Discord).Assembly.GetManifestResourceStream("RhyolitePresence.lua")!;
            using var f = File.Create(PluginPath); s.CopyTo(f);
            return null;
        } catch (Exception e) { return e.Message; }
    }

    /* ---------- the Discord IPC connection ---------- */
    sealed class Conn : IDisposable {
        public Stream S = null!; public string AppId = "", User = ""; public bool Alive = true;
        public Me? Who;
        public void Dispose() { Alive = false; try { S.Dispose(); } catch { } }
    }
    /// the Discord account signed in on this PC (from Discord's own hello, READY): for the card in the sidebar
    public sealed record Me(string Id, string Name, string Username, string Avatar) {
        public string AvatarUrl => Avatar != "" ? $"https://cdn.discordapp.com/avatars/{Id}/{Avatar}.png?size=64"
            : $"https://cdn.discordapp.com/embed/avatars/{(ulong.TryParse(Id, out var n) ? (n >> 22) % 6 : 0)}.png";
    }
    static Me? me; static DateTime peekAt;
    /// null until Discord's been reached once (it's open on this PC)
    public static Me? User { get { lock (gate) return me; } }
    public static event Action? UserChanged;
    static void SetMe(Me? m) { bool ch; lock (gate) { ch = m != me; me = m; } if (ch) try { UserChanged?.Invoke(); } catch { } }
    sealed class Refused(string msg) : Exception("Discord said: " + msg) { }
    static readonly object gate = new();
    static Conn? conn; static string last = "", note = ""; static DateTime retryAt;
    public static string Status { get; private set; } = "Off";
    static readonly Dictionary<uint, (long place, long since)> games = new();

    static void WriteFrame(Stream s, int op, object payload) {
        var body = JsonSerializer.SerializeToUtf8Bytes(payload);
        var buf = new byte[8 + body.Length];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 4), op); BitConverter.TryWriteBytes(buf.AsSpan(4, 4), body.Length); body.CopyTo(buf, 8);
        s.Write(buf); s.Flush();
    }
    static (int op, JsonObject? body) ReadFrame(Stream s) {
        var head = new byte[8]; s.ReadExactly(head);
        int op = BitConverter.ToInt32(head, 0), n = BitConverter.ToInt32(head, 4);
        if (n < 0 || n > 1 << 20) throw new IOException("frame too big");
        var body = new byte[n]; s.ReadExactly(body);
        return (op, J.Parse(Encoding.UTF8.GetString(body)));
    }
    static Stream? OpenPipe(int i) {
        var name = "discord-ipc-" + i;
        if (OperatingSystem.IsWindows()) {
            var p = new NamedPipeClientStream(".", name, PipeDirection.InOut);
            try { p.Connect(300); return p; } catch { p.Dispose(); return null; }
        }
        // Linux / macOS: a unix socket (Discord installed normally, as a Flatpak or as a Snap each use a different folder)
        var dirs = new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" }.Select(Environment.GetEnvironmentVariable).Where(d => !string.IsNullOrEmpty(d)).Append("/tmp");
        foreach (var d in dirs.SelectMany(d => new[] { d!, Path.Combine(d!, "app", "com.discordapp.Discord"), Path.Combine(d!, "app", "dev.vencord.Vesktop"), Path.Combine(d!, "snap.discord") })) {
            var path = Path.Combine(d, name); if (!File.Exists(path)) continue;
            var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try { sock.Connect(new UnixDomainSocketEndPoint(path)); return new NetworkStream(sock, true); } catch { sock.Dispose(); }
        }
        return null;
    }
    /// connects and says hello with the Application ID (gives up if Discord doesn't answer)
    static Conn Dial(string appId) {
        var t = Task.Run(() => {
            Stream? s = null;
            for (int i = 0; i < 10 && s == null; i++) s = OpenPipe(i);
            if (s == null) throw new Exception("Discord isn't open on this PC");
            try {
                WriteFrame(s, 0, new { v = 1, client_id = appId });
                var (op, ready) = ReadFrame(s);
                if (op == 2 || ready.Str("evt") != "READY") {
                    var msg = ready.Str("message"); if (msg == "") msg = ready.Obj("data").Str("message");
                    throw new Exception((msg == "" ? "Discord didn't accept it" : msg) + " (check the Application ID)");
                }
                var user = ready.Obj("data").Obj("user");
                var name = user.Str("global_name") is { Length: > 0 } g ? g : user.Str("username");
                return new Conn { S = s, AppId = appId, User = name, Who = new Me(user.Str("id"), name, user.Str("username"), user.Str("avatar")) };
            } catch (IOException) { s.Dispose(); throw new Exception("Discord closed the connection (check the Application ID)"); }
            catch { s.Dispose(); throw; }
        });
        if (!t.Wait(TimeSpan.FromSeconds(8))) { _ = t.ContinueWith(x => { if (x.IsCompletedSuccessfully) x.Result.Dispose(); }); throw new Exception("Discord didn't answer (is it fully open?)"); }
        return t.Result;
    }
    /// sends the activity and reads Discord's answer to it (one at a time: a Windows pipe can't read and write at once)
    static void SetActivity(Conn c, JsonObject? activity) {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var t = Task.Run(() => {
            WriteFrame(c.S, 1, new JsonObject { ["cmd"] = "SET_ACTIVITY", ["args"] = new JsonObject { ["pid"] = Environment.ProcessId, ["activity"] = activity?.DeepClone() }, ["nonce"] = nonce });
            for (int i = 0; i < 8; i++) {
                var (op, reply) = ReadFrame(c.S);
                if (op == 2) throw new IOException("Discord closed the connection");
                if (reply.Str("nonce") != nonce) continue; // something else Discord sent
                if (reply.Str("evt") == "ERROR") throw new Refused(reply.Obj("data").Str("message"));
                return;
            }
        });
        try {
            if (!t.Wait(TimeSpan.FromSeconds(8))) { c.Dispose(); throw new Exception("Discord didn't answer"); }
        } catch (AggregateException e) {
            var inner = e.InnerException!;
            if (inner is not Refused) c.Dispose();
            throw inner;
        }
    }

    static string Cut(string s, int n) => s.Length > n ? s[..(n - 1)] + "…" : s;
    const string Logo = "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/web/logo.png";

    /// what to show right now (null: nothing)
    static JsonObject? Build(Settings s) {
        var now = DateTimeOffset.UtcNow;
        if (s.ShowStudio) {
            StudioState st; lock (gate) st = studio;
            if (st.At != default && (DateTime.UtcNow - st.At).TotalSeconds < 25 && StudioRunning()) {
                var place = st.Place == "" ? "a place" : st.Place;
                var state = "Working on the place";
                if (st.Playing) state = "Play testing";
                else if (st.Script != "") state = s.ShowScripts ? "Viewing script " + st.Script : "Viewing a script";
                else if (st.SelectedCount > 1) state = $"Editing {st.SelectedCount} instances";
                else if (st.Selected != "") state = s.ShowInstances ? "Editing " + st.Selected + (st.SelectedClass != "" && st.SelectedClass != st.Selected ? " (" + st.SelectedClass + ")" : "") : "Editing instances";
                var act = new JsonObject { ["type"] = 0, ["details"] = Cut("Editing " + place + " in Roblox Studio", 128), ["state"] = Cut(state, 128),
                    ["timestamps"] = new JsonObject { ["start"] = new DateTimeOffset(st.Since).ToUnixTimeSeconds() },
                    ["assets"] = new JsonObject { ["large_image"] = Logo, ["large_text"] = "Roblox Studio", ["small_image"] = Logo, ["small_text"] = "Rhyolite" } };
                if (st.PlaceId > 0 && RobloxWeb.PlaceInfo(st.PlaceId) is { Icon.Length: > 0 } gi)
                    act["assets"] = new JsonObject { ["large_image"] = gi.Icon, ["large_text"] = Cut(place, 128), ["small_image"] = Logo, ["small_text"] = "Roblox Studio · Rhyolite" };
                return act;
            }
        }
        var (appText, appSince) = s.ShowApp ? App() : ("", default);
        var dev = Hub.Instance.Devices.FirstOrDefault(d => d.Active);
        var executor = s.ShowExecutor && dev != null && dev.Executor is { Length: > 0 } and not "nil" ? dev.Executor : "";

        // a Roblox game: the one the bridge is in, else the newest Roblox window's
        if (s.ShowGame) {
            uint bestPid = 0; (long place, long since) best = default;
            var procs = Manager.List();
            lock (gate) {
                foreach (var p in procs) {
                    if (p.PlaceId == 0) continue;
                    if (!games.TryGetValue(p.Pid, out var g) || g.place != p.PlaceId) games[p.Pid] = g = (p.PlaceId, now.ToUnixTimeSeconds());
                    if (best.place == 0 || g.since > best.since) { bestPid = p.Pid; best = g; }
                }
                foreach (var pid in games.Keys.Where(k => procs.All(p => p.Pid != k)).ToList()) games.Remove(pid);
                if (dev != null && dev.Place != 0 && (best.place == 0 || dev.Place != best.place)) {
                    // the bridge knows exactly which game (also for a phone / another PC)
                    bestPid = 0; best = (dev.Place, dev.Since / 1000);
                    foreach (var g in games.Values) if (g.place == dev.Place) best.since = g.since;
                }
            }
            int running = procs.Count(p => p.HasWindow || p.Headless);
            string count = s.ShowCount && running > 1 ? running + " Robloxes running" : "";
            if (best.place != 0) {
                string name = $"Place {best.place}", creator = "", icon = "";
                if (RobloxWeb.PlaceInfo(best.place) is { } gi) { name = gi.Name; creator = gi.Creator; icon = gi.Icon; }
                var details = "Playing " + name;
                var state = string.Join(" · ", new[] { count, appText, executor }.Where(x => x != ""));
                if (state == "") state = creator != "" ? "by " + creator : "In game";
                var (ld, _) = Loading.Current;
                if (ld != null && bestPid != 0 && ld.Pid == bestPid && ld.Loaded == 0) { details = "Joining " + name; state = "Loading..."; }
                var act = new JsonObject { ["type"] = 0, ["details"] = Cut(details, 128), ["state"] = Cut(state, 128), ["timestamps"] = new JsonObject { ["start"] = best.since },
                    ["assets"] = new JsonObject { ["large_image"] = icon != "" ? icon : Logo, ["large_text"] = Cut(name + (creator != "" ? " by " + creator : ""), 128), ["small_image"] = Logo, ["small_text"] = Cut("Rhyolite" + (executor != "" ? " · " + executor : ""), 128) } };
                if (s.ShowButton) act["buttons"] = new JsonArray(new JsonObject { ["label"] = "View game", ["url"] = $"https://www.roblox.com/games/{best.place}" });
                return act;
            }
        }
        // Robloxes open but no game known right now (between games, reconnecting): say they're running
        if (s.ShowGame) {
            int open = Manager.List().Count(p => p.HasWindow || p.Headless);
            if (open > 0) return new JsonObject { ["type"] = 0, ["details"] = open == 1 ? "Playing Roblox" : $"Playing Roblox · {open} running", ["state"] = Cut(appText != "" ? appText : "Rhyolite", 128),
                ["assets"] = new JsonObject { ["large_image"] = Logo, ["large_text"] = "Rhyolite" } };
        }
        // not in a game: what you're doing in the app
        if (appText != "") return new JsonObject { ["type"] = 0, ["details"] = Cut(appText, 128), ["state"] = "Rhyolite",
            ["timestamps"] = new JsonObject { ["start"] = new DateTimeOffset(appSince).ToUnixTimeSeconds() }, ["assets"] = new JsonObject { ["large_image"] = Logo, ["large_text"] = "Rhyolite" } };
        return null;
    }

    public static void Start() => new Thread(Watch) { IsBackground = true, Name = "discord" }.Start();
    static void Drop() { lock (gate) { conn?.Dispose(); conn = null; last = ""; } }
    static void Watch() {
        while (true) {
            Thread.Sleep(3000);
            try { Step(); } catch (Exception e) { Status = "Couldn't update Discord: " + e.Message; Drop(); }
        }
    }
    static void Step() {
        var s = Load(); var appId = AppId;
        Conn? c; lock (gate) c = conn;
        if (!s.Enabled) {
            if (c != null) { try { SetActivity(c, null); } catch { } Drop(); }
            Status = "Off";
            // Rich Presence off: still says hello now and then (shows nothing on your profile) just to know who's
            // signed in, for the sidebar card
            if (DateTime.UtcNow >= peekAt) {
                peekAt = DateTime.UtcNow.AddSeconds(me == null ? 20 : 120);
                try { using var p = Dial(appId); SetMe(p.Who); } catch { SetMe(null); }
            }
            return;
        }
        if (c != null && (!c.Alive || c.AppId != appId)) { Drop(); c = null; }
        if (c == null) {
            lock (gate) if (DateTime.UtcNow < retryAt) return;
            try { c = Dial(appId); SetMe(c.Who); }
            catch (Exception e) { Status = e.Message; SetMe(null); lock (gate) retryAt = DateTime.UtcNow.AddSeconds(15); return; }
            lock (gate) { conn = c; last = ""; }
        }
        var act = Build(s); var key = act?.ToJsonString() ?? "null";
        bool changed; lock (gate) changed = key != last;
        if (changed) {
            string refusedNote = "";
            try {
                try { SetActivity(c, act); }
                catch (Refused r) when (act != null) {
                    // try again plainer: no pictures or button (in case those were what it didn't like)
                    var plain = (JsonObject)act.DeepClone(); plain.Remove("assets"); plain.Remove("buttons");
                    SetActivity(c, plain); refusedNote = " (" + r.Message + "; showing it without pictures)";
                }
            } catch (Exception e) { Status = "Couldn't update Discord: " + e.Message; Drop(); SetMe(null); lock (gate) retryAt = DateTime.UtcNow.AddSeconds(10); return; }
            lock (gate) { last = key; note = refusedNote; }
        }
        var status = "Connected to Discord" + (c.User != "" ? " as " + c.User : "");
        status += act == null ? " · nothing to show right now" : " · showing \"" + act.Str("details") + "\"";
        lock (gate) status += note;
        Status = status;
    }
}
