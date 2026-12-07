using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
namespace Rhyolite.Core;

/// A connected bridge: a real WebSocket, or the web-request fallback (HttpPipe).
public interface IConn {
    void Send(string text);
    Task<string?> ReadAsync(CancellationToken ct);
    void Close();
}

public sealed class WsConn : IConn {
    readonly WebSocket ws;
    readonly Channel<string> outbox = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    public WsConn(WebSocket ws) { this.ws = ws; _ = Pump(); }
    async Task Pump() {
        try {
            await foreach (var m in outbox.Reader.ReadAllAsync())
                await ws.SendAsync(Encoding.UTF8.GetBytes(m), WebSocketMessageType.Text, true, CancellationToken.None);
        } catch { }
    }
    public void Send(string text) => outbox.Writer.TryWrite(text);
    public async Task<string?> ReadAsync(CancellationToken ct) {
        var buf = new byte[64 << 10]; using var ms = new MemoryStream();
        while (true) {
            WebSocketReceiveResult r;
            try { r = await ws.ReceiveAsync(buf, ct); } catch { return null; }
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
            if (ms.Length > 32 << 20) return null;
            if (r.EndOfMessage) return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
    public void Close() {
        outbox.Writer.TryComplete();
        try { _ = ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
    }
}

/// Bridges that can't open a WebSocket talk with plain web requests: /bridge/send posts batches,
/// /bridge/poll waits (up to 15 s) for the app's messages.
public sealed class HttpPipe : IConn {
    public readonly Channel<string> Inbox = Channel.CreateBounded<string>(256);
    readonly object mu = new();
    readonly List<string> outbox = new(); int size;
    TaskCompletionSource wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Closed; public DateTime LastSeen = DateTime.UtcNow;
    public void Send(string text) {
        lock (mu) {
            if (Closed) return;
            outbox.Add(text); size += text.Length;
            while (size > 16 << 20 && outbox.Count > 1) { size -= outbox[0].Length; outbox.RemoveAt(0); }
            wake.TrySetResult();
        }
    }
    public async Task<string?> ReadAsync(CancellationToken ct) {
        try { return await Inbox.Reader.ReadAsync(ct); } catch { return null; }
    }
    public void Close() { lock (mu) { if (Closed) return; Closed = true; Inbox.Writer.TryComplete(); wake.TrySetResult(); } }
    /// waits for messages for the bridge (one per line), or "" after 15 s; null when closed
    public async Task<string?> Poll(CancellationToken ct) {
        var deadline = Task.Delay(15000, ct);
        while (true) {
            Task w;
            lock (mu) {
                LastSeen = DateTime.UtcNow;
                if (Closed) return null;
                if (outbox.Count > 0) { var s = string.Join("\n", outbox) + "\n"; outbox.Clear(); size = 0; return s; }
                if (wake.Task.IsCompleted) wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
                w = wake.Task;
            }
            if (await Task.WhenAny(w, deadline) == deadline) return "";
        }
    }
}

public sealed class Device {
    public int Id { get; set; }
    public string Player { get; set; } = "";
    public string Display { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Executor { get; set; } = "";
    public string Bridge { get; set; } = "";
    public string Address { get; set; } = "";
    public long UserId { get; set; }
    public long Place { get; set; }
    public bool Touch { get; set; }
    public bool Keyboard { get; set; }
    public bool Console { get; set; }
    public bool Remote { get; set; }
    public long Since { get; set; }
    public bool Active { get; set; }
    public bool Loaded { get; set; }
    public bool FpsCap { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int Fps;
    [System.Text.Json.Serialization.JsonIgnore] public DateTime FpsAt;
    [System.Text.Json.Serialization.JsonIgnore] public string? Hello;
    public Device Copy(bool active) { var c = (Device)MemberwiseClone(); c.Active = active; return c; }
    public void FromHello(JsonObject h, string raw) {
        Player = h.Str("player"); Display = h.Str("display"); UserId = h.Long("userId"); Place = h.Long("place"); Bridge = h.Str("bridge");
        Platform = h.Str("platform"); Executor = h.Str("executor"); Touch = h.Bool("touch"); Keyboard = h.Bool("keyboard"); Console = h.Bool("console");
        Loaded = h.Bool("loaded"); FpsCap = h.Bool("fpscap"); Hello = raw;
    }
}

/// Passes messages between Roblox (the bridges) and the app window. The newest bridge is the one
/// the app shows and controls; the others stay connected (Devices, the script editor, Instances).
public sealed class Hub {
    public static Hub Instance { get; } = new();
    readonly object mu = new();
    IConn? game;
    readonly Dictionary<IConn, Device> devices = new();
    string? hello, libs, layout;
    public string? Update; // the latest "update" message (kept for windows that open later)
    readonly Dictionary<string, string> mirrors = new();
    readonly Dictionary<string, JsonNode?> values = new();
    int nextId;
    public bool LanOn;
    /// every few seconds each bridge hears from the app; one that stops hearing it (the app closed or
    /// updated, and its connection didn't notice) reconnects by itself and sends its UIs again
    readonly Timer pinger;
    public Hub() {
        pinger = new Timer(_ => {
            List<IConn> all; lock (mu) all = devices.Keys.ToList();
            foreach (var c in all) try { c.Send("{\"type\":\"ping\"}"); } catch { }
        }, null, 3000, 3000);
    }

    /// messages for the window (raw JSON); raised on a background thread
    public event Action<string>? ToUI;
    /// raised for every message from any bridge (other parts of the app listen: CPU limiter, Instances, ...)
    public event Action<Device, JsonObject>? FromBridge;
    public event Action? DevicesChanged;

    void Broadcast(string msg) => ToUI?.Invoke(msg);
    static string Status(bool on) => J.Msg(new { type = "game", connected = on });

    public bool GameConnected { get { lock (mu) return game != null; } }
    public List<Device> Devices { get { lock (mu) return devices.Select(kv => Clone(kv.Value, kv.Key == game)).OrderBy(d => d.Id).ToList(); } }
    static Device Clone(Device d, bool active) => d.Copy(active);

    string DevicesMessage() => J.Msg(new { type = "devices", devices = devices.Select(kv => Clone(kv.Value, kv.Key == game)).OrderBy(d => d.Id).ToList(), lan = LanOn });
    void BroadcastDevices() { Broadcast(DevicesMessage()); DevicesChanged?.Invoke(); }

    void Activate(IConn conn) {
        game = conn;
        devices.TryGetValue(conn, out var dev);
        hello = libs = layout = null; values.Clear(); mirrors.Clear();
        Broadcast(Status(true));
        if (dev?.Hello != null) { hello = dev.Hello; Broadcast(dev.Hello); }
        conn.Send("{\"type\":\"activate\"}");
        conn.Send("{\"type\":\"refresh\"}");
        BroadcastDevices();
    }

    public async Task HandleGame(IConn conn, bool remote, string addr, CancellationToken ct) {
        Device dev;
        lock (mu) {
            dev = new Device { Id = ++nextId, Remote = remote, Address = addr, Since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            devices[conn] = dev;
            game = conn;
            hello = libs = layout = null; values.Clear(); mirrors.Clear();
            Broadcast(Status(true));
            BroadcastDevices();
        }
        while (true) {
            var raw = await conn.ReadAsync(ct);
            if (raw == null) break;
            var m = J.Parse(raw);
            if (m == null) continue;
            var type = m.Str("type");
            try { FromBridge?.Invoke(dev, m); } catch { }
            lock (mu) {
                if (type == "hello") { dev.FromHello(m, raw); BroadcastDevices(); }
                if (type == "loaded") { dev.Loaded = true; var p = m.Long("place"); if (p != 0) dev.Place = p; }
                if (type == "stats") { dev.Fps = (int)m.Num("fps"); dev.FpsAt = DateTime.UtcNow; continue; }
                if (type is "exec" or "check" or "output") { m["device"] = dev.Id; Broadcast(m.ToJsonString()); continue; }
                if (game != conn) continue; // not the one shown: only its details are kept
                switch (type) {
                    case "hello": hello = raw; break;
                    case "libs": libs = raw; break;
                    case "layout": layout = raw; values.Clear(); break;
                    case "mirror": {
                        var head = raw.Length > 200 ? raw[..200] : raw;
                        if (head.Contains("\"full\":true") || !head.Contains("\"full\":")) mirrors[m["id"]?.ToJsonString() ?? ""] = raw;
                        break;
                    }
                    case "values":
                        foreach (var kv in m.Obj("values")) values[kv.Key] = kv.Value?.DeepClone();
                        break;
                }
                Broadcast(raw);
            }
        }
        lock (mu) {
            devices.Remove(conn);
            if (game == conn) {
                game = null;
                var next = devices.OrderByDescending(kv => kv.Value.Id).Select(kv => kv.Key).FirstOrDefault();
                if (next != null) Activate(next); else Broadcast(Status(false));
            }
            BroadcastDevices();
        }
        conn.Close();
    }

    /// everything a window needs when it opens (same order as the web version sent it)
    public List<string> Snapshot(string version, object features) {
        lock (mu) {
            var list = new List<string> { Status(game != null), J.Msg(new { type = "version", version, features }) };
            foreach (var m in new[] { hello, libs, layout, Update }) if (m != null) list.Add(m);
            if (values.Count > 0) { var o = new JsonObject { ["type"] = "values", ["values"] = new JsonObject(values.Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone()))) }; list.Add(o.ToJsonString()); }
            list.AddRange(mirrors.Values);
            game?.Send("{\"type\":\"refresh\"}");
            list.Add(DevicesMessage());
            return list;
        }
    }

    /// a message from the window (what the web version sent over /ui)
    public void FromUI(JsonObject m) {
        var type = m.Str("type");
        if (type is "execute" or "check") {
            IConn? target = null; int want = (int)m.Long("device");
            lock (mu) foreach (var (c, d) in devices) if (d.Id == want || (want == 0 && c == game)) target = c;
            if (target == null) { Broadcast(J.Msg(new { type = "exec", tag = m.Str("tag"), ok = false, error = "That device isn't connected any more", device = want, check = type == "check" })); return; }
            target.Send(J.Msg(new { type = type == "check" ? "check" : "exec", source = m.Str("source"), tag = m.Str("tag") }));
            return;
        }
        // to particular accounts (the app's account picker): {"devices":[ids]}
        if (m["devices"] is JsonArray ids && ids.Count > 0) {
            var want = ids.Select(x => int.TryParse(x?.ToJsonString(), out var n) ? n : 0).ToHashSet(); // (numbers made in code or parsed)
            var copy = (JsonObject)m.DeepClone(); copy.Remove("devices"); var text = copy.ToJsonString();
            List<IConn> to; lock (mu) to = devices.Where(kv => want.Contains(kv.Value.Id)).Select(kv => kv.Key).ToList();
            foreach (var c in to) c.Send(text);
            return;
        }
        if (type == "useDevice") {
            lock (mu) foreach (var (c, d) in devices.ToList()) if (d.Id == (int)m.Long("id") && c != game) Activate(c);
            return;
        }
        IConn? g; lock (mu) g = game;
        if (g == null) { Broadcast(J.Msg(new { type = "error", text = "Roblox isn't connected. Run the bridge line in your executor first." })); return; }
        g.Send(m.ToJsonString());
    }

    /// sends to every bridge on this PC whose account is userId (0: every one on this PC)
    public int SendToUser(long userId, string msg) {
        int n = 0;
        lock (mu) foreach (var (c, d) in devices) if (!d.Remote && (userId == 0 || d.UserId == userId)) { c.Send(msg); n++; }
        return n;
    }
    public void Post(string msg) => Broadcast(msg);
    /// to one bridge by its device id (false: it's gone)
    public bool SendTo(int deviceId, string msg) {
        IConn? c = null;
        lock (mu) foreach (var (k, d) in devices) if (d.Id == deviceId) c = k;
        if (c == null) return false;
        try { c.Send(msg); return true; } catch { return false; }
    }
    /// every bridge on this PC whose account is `user` (its connection, so callers can remember what each was sent)
    public void EachLocal(long user, Action<IConn> f) {
        List<IConn> list; lock (mu) list = devices.Where(kv => !kv.Value.Remote && kv.Value.UserId == user).Select(kv => kv.Key).ToList();
        foreach (var c in list) f(c);
    }
    /// the bridge version of one connection ("" if unknown)
    public string BridgeOf(IConn c) { lock (mu) return devices.TryGetValue(c, out var d) ? d.Bridge : ""; }
    public void SetLan(bool on) { lock (mu) { LanOn = on; BroadcastDevices(); } }
}
