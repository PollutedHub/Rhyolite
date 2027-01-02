using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// Live bridge between Rhyolite and a running rove MiscClient session. The
/// session's --script is MiscBridge.luau, which opens a websocket to
/// ws://127.0.0.1:47821/misc and stays alive for the full session. The Misc
/// tab's Editor sends script submissions through that socket rather than
/// rejoining each time.
public static class MiscBridge {
    public class Connection {
        public int SessionId;
        public WebSocket Socket = null!;
        public JsonObject Identity = new();
        public CancellationTokenSource Cts = new();
        public int NextSubmit;
        public readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> Pending = new();
        public double LastCpuMs;
        public DateTime LastCpuAt;
    }

    static readonly ConcurrentDictionary<int, Connection> conns = new();

    /// Rhyolite's in-session log hook (session id -> line). Editor listens for output
    /// lines tagged with its submit id; everything else gets mirrored into the session log.
    public static event Action<int, string>? LinePosted;
    public static event Action<int, bool>? Connected; // sessionId, now-connected
    public static event Action<MiscClient.Session>? StatsChanged;

    public static Connection? Get(int sessionId) => conns.TryGetValue(sessionId, out var c) ? c : null;
    public static bool IsLive(int sessionId) => conns.ContainsKey(sessionId) && conns[sessionId].Socket.State == WebSocketState.Open;

    /// Called from Server.cs when a rove session opens a ws to /misc.
    public static async Task Accept(WebSocket ws, int sessionId) {
        var conn = new Connection { SessionId = sessionId, Socket = ws };
        conns[sessionId] = conn;
        Connected?.Invoke(sessionId, true);
        var buf = new byte[64 * 1024];
        var sb = new StringBuilder();
        try {
            while (!conn.Cts.IsCancellationRequested && ws.State == WebSocketState.Open) {
                sb.Clear();
                WebSocketReceiveResult result;
                do {
                    result = await ws.ReceiveAsync(buf, conn.Cts.Token);
                    if (result.MessageType == WebSocketMessageType.Close) {
                        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                        break;
                    }
                    sb.Append(Encoding.UTF8.GetString(buf, 0, result.Count));
                } while (!result.EndOfMessage);
                if (sb.Length == 0) continue;
                HandleFrame(conn, sb.ToString());
            }
        } catch { /* client disconnected */ } finally {
            conns.TryRemove(sessionId, out _);
            Connected?.Invoke(sessionId, false);
            foreach (var p in conn.Pending.Values) p.TrySetCanceled();
        }
    }

    static int SafeInt(JsonNode? node) {
        if (node == null) return 0;
        try { return node.GetValue<int>(); } catch { }
        try { return (int)node.GetValue<long>(); } catch { }
        try { return (int)node.GetValue<double>(); } catch { }
        if (int.TryParse(node.ToString(), out var v)) return v;
        return 0;
    }
    static bool SafeBool(JsonNode? node) {
        if (node == null) return false;
        try { return node.GetValue<bool>(); } catch { }
        var s = node.ToString();
        return s == "true" || s == "1";
    }

    static void HandleFrame(Connection conn, string text) {
        JsonObject? frame;
        try { frame = JsonNode.Parse(text) as JsonObject; } catch { return; }
        if (frame == null) return;
        try {
            var op = frame["op"]?.ToString() ?? "";
            switch (op) {
                case "hello":
                    var idObj = frame["identity"] as JsonObject;
                    if (idObj != null) conn.Identity = idObj;
                    LinePosted?.Invoke(conn.SessionId, "» bridge connected · " + (idObj?["userName"]?.ToString() ?? "?"));
                    // Auto-load the OffLoad helper (RemoteBridge). If it errors inside the VM
                    // it's isolated to that chunk — MiscBridge stays up either way.
                    _ = Task.Run(async () => {
                        try {
                            using var rs = typeof(MiscBridge).Assembly.GetManifestResourceStream("RemoteBridge.lua");
                            if (rs == null) return;
                            using var sr = new StreamReader(rs);
                            var body = await sr.ReadToEndAsync();
                            await SendHelperSource(conn.SessionId, "RemoteBridge", body);
                        } catch (Exception e) {
                            LinePosted?.Invoke(conn.SessionId, "! [offload helper] " + e.Message);
                        }
                    });
                    break;
                case "print":
                    LinePosted?.Invoke(conn.SessionId, frame["line"]?.ToString() ?? "");
                    break;
                case "prints":
                    if (frame["lines"] is JsonArray arr) {
                        foreach (var n in arr) {
                            LinePosted?.Invoke(conn.SessionId, n?.ToString() ?? "");
                        }
                    }
                    break;
                case "done":
                    // Combined prints + result, one frame — fewer scheduler yields on rove's side.
                    if (frame["lines"] is JsonArray doneArr) {
                        foreach (var n in doneArr) LinePosted?.Invoke(conn.SessionId, n?.ToString() ?? "");
                    }
                    var doneId = SafeInt(frame["id"]);
                    var doneOk = SafeBool(frame["ok"]);
                    var doneErr = frame["error"]?.ToString() ?? "";
                    if (!doneOk && doneErr.Length > 0) LinePosted?.Invoke(conn.SessionId, "! " + doneErr);
                    if (doneId > 0 && conn.Pending.TryRemove(doneId, out var dp)) dp.TrySetResult(frame);
                    break;
                case "result":
                    var id2 = SafeInt(frame["id"]);
                    var ok = SafeBool(frame["ok"]);
                    var err = frame["error"]?.ToString() ?? "";
                    if (!ok && err.Length > 0) LinePosted?.Invoke(conn.SessionId, "! " + err);
                    if (id2 > 0 && conn.Pending.TryRemove(id2, out var p2))
                        p2.TrySetResult(frame);
                    break;
                case "pong":
                    break;
                case "stats":
                    var s = MiscClient.Get(conn.SessionId);
                    if (s != null) {
                        try { s.Fps = frame["fps"]?.GetValue<double>() ?? 0; } catch { }
                        var jid = frame["jobId"]?.ToString() ?? "";
                        if (jid.Length > 0) s.LiveJobId = jid;
                        // process RAM from C# side
                        try { s.Proc?.Refresh(); s.RamBytes = s.Proc?.WorkingSet64 ?? 0; } catch { }
                        // CPU rolling average across the 2s window
                        try {
                            if (s.Proc != null) {
                                var now = DateTime.UtcNow;
                                var cpuNow = s.Proc.TotalProcessorTime.TotalMilliseconds;
                                var prev = conn.LastCpuMs;
                                var prevAt = conn.LastCpuAt;
                                if (prevAt != default) {
                                    var wall = (now - prevAt).TotalMilliseconds;
                                    if (wall > 0) s.CpuPercent = (cpuNow - prev) / wall * 100.0 / Environment.ProcessorCount;
                                }
                                conn.LastCpuMs = cpuNow;
                                conn.LastCpuAt = now;
                            }
                        } catch { }
                        s.StatsAt = DateTime.UtcNow;
                        StatsChanged?.Invoke(s);
                    }
                    break;
            }
        } catch (Exception e) {
            // Never let one bad frame drop the whole connection.
            LinePosted?.Invoke(conn.SessionId, "! [bridge frame error] " + e.Message + " in: " + text);
        }
    }

    /// Submit a script to the session's live VM. Returns the "result" frame.
    /// Fire a helper-source load (non-user-script). The bridge loadstring+pcalls it, so
    /// failures are contained and don't break the session.
    public static async Task SendHelperSource(int sessionId, string name, string source) {
        if (!conns.TryGetValue(sessionId, out var conn)) return;
        var frame = new JsonObject {
            ["op"] = "load_source",
            ["name"] = name,
            ["source"] = source,
        };
        var bytes = Encoding.UTF8.GetBytes(frame.ToJsonString());
        await conn.Socket.SendAsync(bytes, WebSocketMessageType.Text, true, conn.Cts.Token);
    }

    /// Fire-and-forget: push an execute frame and return immediately. Output streams back
    /// through LinePosted as prints arrive; there's no blocking wait for a result frame.
    public static async Task SendSubmission(int sessionId, string source) {
        if (!conns.TryGetValue(sessionId, out var conn))
            throw new InvalidOperationException("No bridge connected for that session.");
        var submitId = Interlocked.Increment(ref conn.NextSubmit);
        var frame = new JsonObject {
            ["op"] = "execute",
            ["id"] = submitId,
            ["source"] = source,
            ["timeout_ms"] = 120000,
        };
        var bytes = Encoding.UTF8.GetBytes(frame.ToJsonString());
        await conn.Socket.SendAsync(bytes, WebSocketMessageType.Text, true, conn.Cts.Token);
    }

    public static async Task<JsonObject> Submit(int sessionId, string source, int timeoutMs = 30000) {
        if (!conns.TryGetValue(sessionId, out var conn))
            throw new InvalidOperationException("No bridge connected for that session. Has it finished joining?");
        var submitId = Interlocked.Increment(ref conn.NextSubmit);
        var frame = new JsonObject {
            ["op"] = "execute",
            ["id"] = submitId,
            ["source"] = source,
            ["timeout_ms"] = timeoutMs,
        };
        var bytes = Encoding.UTF8.GetBytes(frame.ToJsonString());
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        conn.Pending[submitId] = tcs;
        await conn.Socket.SendAsync(bytes, WebSocketMessageType.Text, true, conn.Cts.Token);
        using var cts = new CancellationTokenSource(timeoutMs + 5000);
        using var reg = cts.Token.Register(() => tcs.TrySetCanceled());
        try { return await tcs.Task; }
        finally { conn.Pending.TryRemove(submitId, out _); }
    }

    public static void Disconnect(int sessionId) {
        if (conns.TryGetValue(sessionId, out var conn)) {
            try { conn.Cts.Cancel(); } catch { }
            try { conn.Socket.Abort(); } catch { }
        }
    }
}
