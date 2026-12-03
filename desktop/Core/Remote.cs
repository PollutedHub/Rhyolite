using System.Text.Json.Nodes;
using Avalonia.Threading;
using Rhyolite.UI;
namespace Rhyolite.Core;

/// The "Rhyolite Remote" phone app: the whole app on a phone on the same Wi-Fi, over the LAN pairing
/// connection devices.json already uses (Lan.cs), on its own "/control" path so it's never confused with a
/// real Roblox bridge connecting in on "/game". No Roblox or executor runs on the phone.
///
/// PC → phone
///   {"type":"shell", theme, pc, app, game, player, shown, instances[], music, note}   the frame around the pages
///   {"type":"page", id, ui}          a page as a tree of parts (UI/RemoteUi.cs, UI/RemotePages.cs)
///   {"type":"hub", m}                what the app's own window gets from Roblox (libs, layout, values, mirror...)
///   {"type":"frame", pid, w, h, jpg} a Roblox window's picture (base64 JPEG)
///   {"type":"art", key, b64}         the playing song's cover
///   {"type":"ask", id, title, sub, opts[]} / {"type":"toast", text} / {"type":"copy", text} / {"type":"open", url}
///   {"type":"lv", v[16]}             the Synthesiser theme's bar heights (0-255), ~20 a second, while it's on
///   {"type":"notify", title, text}   shown as a phone notification (launches, closes, recover, alerts)
/// phone → PC
///   {"type":"page", id} · {"type":"act", id, v} · {"type":"ask", id, i}
///   {"type":"watch", tiles[], full} · {"type":"ack"} · {"type":"input", pid, ev, x, y, dy, s}
///   {"type":"ui", m}  a loaded UI's own messages (set / press / select / mirrorInput / showInGame)
///   {"type":"music", what, v}
///   {"type":"quiet"}  this connection only wants notifications (the phone app closed, keeping watch)
public static class Remote {
    static readonly HashSet<Session> sessions = new();
    static Media.Now? music; static string artKey = "", artB64 = "";
    static CancellationTokenSource? bgStop;

    sealed class Session {
        public readonly IConn Conn;
        public readonly RemoteCtx Ctx = new();
        public volatile bool Dirty = true;
        public readonly Dictionary<int, Action<int>> Asks = new();
        public readonly Dictionary<int, Action> Cancels = new();
        public int AskN;
        public List<uint> Tiles = new(); public uint Full;
        public int InFlight; public DateTime LastAck = DateTime.UtcNow;
        public readonly System.Collections.Concurrent.ConcurrentQueue<DateTime> SentAt = new();
        public double Rtt = 150;
        public volatile bool Quiet;
        public readonly SemaphoreSlim InputGate = new(1, 1);
        /// keys the phone is holding down (walking, jumping): let go of them if the phone goes away
        public readonly HashSet<(uint pid, string key)> Held = new();
        public string LastArt = "";
        public Session(IConn conn) { Conn = conn; }
        public void Send(JsonObject o) => Conn.Send(o.ToJsonString());
    }

    public static async Task Handle(IConn conn, CancellationToken ct) {
        var s = new Session(conn);
        var c = s.Ctx;
        c.Toast = t => s.Send(new JsonObject { ["type"] = "toast", ["text"] = t });
        c.Copy = t => s.Send(new JsonObject { ["type"] = "copy", ["text"] = t });
        c.OpenUrl = u => s.Send(new JsonObject { ["type"] = "open", ["url"] = u });
        c.Dirty = () => s.Dirty = true;
        c.Ask = (title, sub, opts, pick) => c.AskOr(title, sub, opts, pick, null);
        c.AskOr = (title, sub, opts, pick, cancel) => {
            int id; lock (s.Asks) { id = ++s.AskN; s.Asks[id] = pick; if (cancel != null) s.Cancels[id] = cancel; }
            s.Send(new JsonObject { ["type"] = "ask", ["id"] = id, ["title"] = title, ["sub"] = sub, ["opts"] = new JsonArray(opts.Select(o => (JsonNode)o).ToArray()) });
        };
        lock (sessions) { sessions.Add(s); if (bgStop == null) { bgStop = new(); _ = Background(bgStop.Token); } }

        // what the app's own window is showing from Roblox, then everything new as it comes
        void FromHub(string raw) {
            if (s.Quiet) return;
            var head = raw.Length > 60 ? raw[..60] : raw;
            if (head.Contains("\"type\":\"exec\"") || head.Contains("\"type\":\"output\"") || head.Contains("\"type\":\"check\"")) return;
            conn.Send("{\"type\":\"hub\",\"m\":" + raw + "}");
        }
        Hub.Instance.ToUI += FromHub;
        try { foreach (var m in Hub.Instance.Snapshot(App.Version, App.Features())) FromHub(m); } catch { }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var push = PushLoop(s, stop.Token);
        var frames = FrameLoop(s, stop.Token);
        try {
            while (true) {
                var msg = await conn.ReadAsync(ct);
                if (msg == null) break;
                try { await Handle1(s, msg); } catch { }
            }
        } finally {
            Hub.Instance.ToUI -= FromHub;
            stop.Cancel();
            lock (sessions) { sessions.Remove(s); if (sessions.Count == 0) { bgStop?.Cancel(); bgStop = null; } }
            conn.Close();
            List<(uint pid, string key)> held; lock (s.Held) { held = s.Held.ToList(); s.Held.Clear(); }
            foreach (var (pid, key) in held) try { ScreenMirror.Input(pid, "keyup", 0, 0, 0, key); } catch { }
            try { await push; } catch { }
            try { await frames; } catch { }
        }
    }

    static Task UI(Action a) => Dispatcher.UIThread.InvokeAsync(a).GetTask();

    static async Task Handle1(Session s, string msg) {
        var m = JsonNode.Parse(msg)?.AsObject();
        if (m == null) return;
        switch (m.Str("type")) {
            case "quiet":
                s.Quiet = true; s.Tiles = new(); s.Full = 0; break;
            case "page":
                s.Ctx.Page = m.Str("id", "instances"); s.Dirty = true; break;
            case "act": {
                var id = m.Str("id"); var v = m["v"]?.DeepClone();
                await UI(() => { if (s.Ctx.Acts.TryGetValue(id, out var f)) f(v); });
                s.Dirty = true; break;
            }
            case "ask": {
                Action<int>? f; lock (s.Asks) { s.Asks.Remove((int)m.Long("id"), out f); }
                var i = (int)m.Long("i", -1);
                Action? no; lock (s.Asks) { s.Cancels.Remove((int)m.Long("id"), out no); }
                if (f != null && i >= 0) await UI(() => f(i));
                else if (no != null) await UI(no);
                s.Dirty = true; break;
            }
            case "watch":
                s.Tiles = m.Arr("tiles").Select(x => (uint)(x?.GetValue<double>() ?? 0)).Where(x => x != 0).ToList();
                s.Full = (uint)m.Long("full"); break;
            case "ack": {
                var now = DateTime.UtcNow;
                s.InFlight = Math.Max(0, s.InFlight - 1); s.LastAck = now;
                if (s.SentAt.TryDequeue(out var at)) s.Rtt = s.Rtt * 0.75 + (now - at).TotalMilliseconds * 0.25;
                break;
            }
            case "input": {
                var pid = (uint)m.Long("pid"); var ev = m.Str("ev");
                double x = m.Num("x"), y = m.Num("y"), dy = m.Num("dy"); var text = m.Str("s");
                if (ev == "keydown") lock (s.Held) s.Held.Add((pid, text));
                else if (ev == "keyup") lock (s.Held) s.Held.Remove((pid, text));
                // in order, one at a time (a drag is down, moves, up)
                await s.InputGate.WaitAsync();
                try {
                    var why = await Task.Run(() => ScreenMirror.Input(pid, ev, x, y, dy, text));
                    if (why != "") s.Ctx.Toast(why);
                } finally { s.InputGate.Release(); }
                break;
            }
            case "ui": {
                if (m["m"] is not JsonObject u) return;
                await UI(() => {
                    var w = MainWindow.I; if (w == null) return;
                    if (u.Str("type") == "set") {
                        var k = u.Str("k"); var v = u["v"]?.DeepClone();
                        w.Set(k, v);
                        if (w.S.Updaters.TryGetValue(k, out var l)) foreach (var f in l.ToList()) f(v);
                    } else w.Send((JsonObject)u.DeepClone());
                });
                break;
            }
            case "music":
                _ = Media.Do(m.Str("what"), m.Num("v")); break;
        }
    }

    /* ---------- the shell and the page, pushed when they change ---------- */
    static async Task PushLoop(Session s, CancellationToken ct) {
        string lastShell = "", lastPage = "", lastPageId = "";
        var lastAt = DateTime.MinValue;
        while (!ct.IsCancellationRequested) {
            if (s.Quiet) { try { await Task.Delay(500, ct); } catch { break; } continue; }
            if (s.Dirty || (DateTime.UtcNow - lastAt).TotalMilliseconds >= 1000) {
                s.Dirty = false; lastAt = DateTime.UtcNow;
                string shell = "", page = "", pageId = "";
                try {
                    await UI(() => {
                        shell = Shell().ToJsonString();
                        pageId = s.Ctx.Page;
                        page = new JsonObject { ["type"] = "page", ["id"] = pageId, ["ui"] = RemotePages.Build(s.Ctx) }.ToJsonString();
                    });
                } catch { }
                if (shell != "" && shell != lastShell) { s.Conn.Send(shell); lastShell = shell; }
                if (page != "" && (page != lastPage || pageId != lastPageId)) { s.Conn.Send(page); lastPage = page; lastPageId = pageId; }
                var key = artKey;
                if (key != s.LastArt && artB64 != "") { s.LastArt = key; s.Send(new JsonObject { ["type"] = "art", ["key"] = key, ["b64"] = artB64 }); }
            }
            try { await Task.Delay(200, ct); } catch { break; }
        }
    }

    static string Hex(string css) { var c = AppTheme.Parse(css); return $"#{c.A:x2}{c.R:x2}{c.G:x2}{c.B:x2}"; }

    static JsonObject Shell() {
        var w = MainWindow.I!;
        var p = AppTheme.Current;
        var inst = new JsonArray();
        foreach (var q in RemotePages.Procs.Where(q => q.HasWindow || q.Headless))
            inst.Add(new JsonObject { ["pid"] = q.Pid, ["name"] = U.Clean(q.Display != "" ? q.Display : q.Name != "" ? q.Name : "Roblox " + q.Pid), ["userId"] = q.UserId });
        JsonObject? mus = null;
        if (music is { } n && n.Title != "")
            mus = new JsonObject { ["app"] = n.App, ["title"] = n.Title, ["artist"] = n.Artist, ["playing"] = n.Playing, ["pos"] = n.Position, ["dur"] = n.Duration,
                ["shuffle"] = n.Shuffle, ["repeat"] = n.Repeat, ["volume"] = n.Volume, ["art"] = artKey };
        return new JsonObject {
            ["type"] = "shell",
            ["pc"] = Environment.MachineName,
            ["app"] = App.Version,
            ["theme"] = new JsonObject { ["id"] = Data.Options.Str("theme", "christmas"), ["bg"] = Hex(p.Bg), ["main"] = Hex(p.Main), ["acc"] = Hex(p.Acc), ["out"] = Hex(p.Out), ["font"] = Hex(p.Font), ["fx"] = p.Fx ?? "" },
            ["game"] = w.S.Game, ["player"] = w.S.Player ?? "", ["shown"] = w.S.Shown, ["runText"] = w.S.RunText,
            ["instances"] = inst,
            ["music"] = mus,
            ["locked"] = AccountSettings.Get().LockOn,
            ["os"] = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux",
        };
    }

    /* ---------- notifications on the phones ---------- */
    public static void Notify(string title, string text) {
        Session[] all; lock (sessions) all = sessions.ToArray();
        foreach (var x in all) try { x.Send(new JsonObject { ["type"] = "notify", ["title"] = title, ["text"] = text }); } catch { }
    }

    /// Roblox windows opening and closing, as notifications: once it knows whose it is (or after a while)
    static readonly Dictionary<uint, (DateTime seen, string? told)> known = new();
    static bool knownSeeded;
    static void Diff(List<Proc> list) {
        var now = DateTime.UtcNow;
        if (!knownSeeded) { knownSeeded = true; foreach (var p in list) known[p.Pid] = (now, ""); return; }
        foreach (var p in list) {
            if (!known.TryGetValue(p.Pid, out var k)) known[p.Pid] = k = (now, null);
            if (k.told != null) continue;
            var name = U.Clean(p.Display != "" ? p.Display : p.Name);
            if (name == "" && (now - k.seen).TotalSeconds < 25) continue;
            if (name != "" && p.Game == "" && (now - k.seen).TotalSeconds < 12) continue; // give it a moment to join
            var who = name != "" ? name : "Roblox " + p.Pid;
            known[p.Pid] = (k.seen, who);
            Notify("Roblox started", p.Game != "" ? $"{who} joined {U.Clean(p.Game)}" : $"{who}'s Roblox is open");
        }
        foreach (var pid in known.Keys.Where(x => list.All(p => p.Pid != x)).ToList()) {
            var told = known[pid].told; known.Remove(pid);
            if (!string.IsNullOrEmpty(told)) Notify("Roblox closed", $"{told}'s Roblox closed");
        }
    }

    /* ---------- what's running and what's playing, while a phone is connected ---------- */
    /// the Synthesiser bars on the phones move with the PC's sound too: what's playing on the PC, as 16 heights
    static async Task SynthLevels(CancellationToken ct) {
        bool listening = false;
        try {
            while (!ct.IsCancellationRequested) {
                bool want = AppTheme.Current.Fx == "synth";
                if (want != listening) { if (want) Audio.Start(); else Audio.Stop(); listening = want; }
                if (want && (DateTime.UtcNow - Audio.LatestAt).TotalMilliseconds < 400) {
                    var b = Audio.Latest; var v = new int[16];
                    for (int i = 0; i < 16; i++) { int sum = 0; for (int k = 0; k < 3; k++) sum = Math.Max(sum, b[Math.Min(b.Length - 1, i * 3 + k)]); v[i] = sum; }
                    var msg = "{\"type\":\"lv\",\"v\":[" + string.Join(",", v) + "]}";
                    Session[] all; lock (sessions) all = sessions.Where(x => !x.Quiet).ToArray();
                    foreach (var x in all) try { x.Conn.Send(msg); } catch { }
                }
                try { await Task.Delay(50, ct); } catch { break; }
            }
        } finally { if (listening) Audio.Stop(); }
    }

    static async Task Background(CancellationToken ct) {
        _ = SynthLevels(ct);
        var nextMusic = DateTime.MinValue;
        knownSeeded = false; known.Clear();
        while (!ct.IsCancellationRequested) {
            try { var l = await Task.Run(Manager.List); RemotePages.Procs = l; Diff(l.Where(q => q.HasWindow || q.Headless).ToList()); } catch { }
            if (DateTime.UtcNow >= nextMusic) {
                nextMusic = DateTime.UtcNow.AddSeconds(1.5);
                try {
                    var n = await Media.Get(); music = n;
                    if (n != null && n.ArtKey != artKey) {
                        artKey = n.ArtKey; artB64 = n.Art is { Length: > 0 } a ? Convert.ToBase64String(a) : "";
                    }
                } catch { }
            }
            try { await Task.Delay(1000, ct); } catch { break; }
        }
    }

    /* ---------- Roblox windows' pictures ---------- */
    /// sizes / qualities for the big view, best first: it steps down while the phone is slow to take them, back up when it keeps up
    static readonly (int w, int q)[] Levels = { (1280, 64), (1120, 60), (960, 56), (800, 52), (640, 48) };

    static async Task FrameLoop(Session s, CancellationToken ct) {
        DateTime lastFull = default, lastTile = default, lastAdapt = DateTime.UtcNow; int next = 0, level = 1;
        var noneSent = new Dictionary<uint, DateTime>();
        while (!ct.IsCancellationRequested) {
            try { await Task.Delay(8, ct); } catch { break; }
            if (s.Quiet) continue;
            var now = DateTime.UtcNow;
            // up to 3 pictures on their way at once, so the Wi-Fi's delay doesn't cap the rate
            if (s.InFlight >= 3) {
                if ((now - s.LastAck).TotalSeconds > 3) { s.InFlight = 0; s.SentAt.Clear(); level = Math.Min(Levels.Length - 1, level + 1); }
                else continue;
            }
            if ((now - lastAdapt).TotalMilliseconds > 1200) {
                lastAdapt = now;
                if (s.Rtt > 320 && level < Levels.Length - 1) level++;
                else if (s.Rtt < 130 && level > 0) level--;
            }
            uint pid = 0; int maxW = 0, q = 0;
            if (s.Full != 0 && (now - lastFull).TotalMilliseconds >= 33) { pid = s.Full; (maxW, q) = Levels[level]; lastFull = now; }
            else if (s.Tiles.Count > 0 && (now - lastTile).TotalMilliseconds >= (s.Full != 0 ? 1500 : 200)) {
                var tiles = s.Tiles; pid = tiles[next++ % tiles.Count]; maxW = 480; q = 55; lastTile = now;
            }
            if (pid == 0) continue;
            var f = await Task.Run(() => ScreenMirror.Capture(pid, maxW, q));
            if (f == null) {
                if (!noneSent.TryGetValue(pid, out var at) || (now - at).TotalSeconds > 3) { noneSent[pid] = now; s.Send(new JsonObject { ["type"] = "frame", ["pid"] = pid, ["none"] = true, ["why"] = ScreenMirror.MacPermissionNote() }); }
                continue;
            }
            s.InFlight++; s.SentAt.Enqueue(DateTime.UtcNow);
            s.Conn.Send($"{{\"type\":\"frame\",\"pid\":{pid},\"w\":{f.W},\"h\":{f.H},\"jpg\":\"{Convert.ToBase64String(f.Jpeg)}\"}}");
        }
    }
}
