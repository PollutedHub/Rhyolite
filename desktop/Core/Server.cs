using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
namespace Rhyolite.Core;

sealed class QuietLifetime : Microsoft.Extensions.Hosting.IHostLifetime {
    public Task WaitForStartAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

/// The local server Roblox's bridge connects to (ws://127.0.0.1:47821/game, or the web-request
/// fallback under /bridge/). Same addresses and rules as the Go version, so the bridge line is unchanged.
public static class Server {
    static WebApplication? app;
    static readonly ConcurrentDictionary<string, HttpPipe> pipes = new();
    static DateTime refusedAt;
    public static event Action<string, string>? Refused; // title, why (the app shows it once a minute)
    public static Func<string, CancellationToken, Task<(byte[] data, string type)?>>? Asset; // /asset/<id> (icons)

    public static int Port => int.TryParse(Environment.GetEnvironmentVariable("RHYOLITELOADER_PORT"), out var p) ? p : Paths.Port;

    /// false if another copy of the app already has the port
    public static bool Start() {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        // the window decides when the app quits (the web server's own Ctrl+C / quit handling would swallow it)
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<Microsoft.Extensions.Hosting.IHostLifetime, QuietLifetime>(b.Services);
        b.WebHost.UseKestrel(o => { o.ListenLocalhost(Port); o.Limits.MaxRequestBodySize = 32 << 20; });
        app = b.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.Map("/game", (Func<HttpContext, Task>)Game);
        app.Map("/misc", (Func<HttpContext, Task>)MiscBridgeSocket);
        app.MapPost("/bridge/open", (Func<HttpContext, Task>)Open);
        app.MapPost("/bridge/send", (Func<HttpContext, Task>)SendBatch);
        app.MapMethods("/bridge/poll", new[] { "GET", "POST" }, (Func<HttpContext, Task>)Poll); // the bridge polls with POST (some executors cache GETs)
        app.MapGet("/asset/{id}", (Func<HttpContext, Task>)ServeAsset);
        app.MapPost("/studio", (Func<HttpContext, Task>)Discord.ServeStudio); // the Rhyolite Presence plugin in Roblox Studio
        app.Map("/mcp", (Func<HttpContext, Task>)Mcp.Serve); // RhyoliteMcp: AI apps controlling the app
        Mcp.Prepare();
        // opening the app again while it's running: look for an update too, and show the window that's open
        app.MapPost("/check-update", (HttpContext c) => { if (Guard(c)) { _ = Update.Check(true); c.Response.StatusCode = 204; } });
        app.MapPost("/show", (HttpContext c) => { if (Guard(c)) { ShowRequested?.Invoke(); c.Response.StatusCode = 204; } });
        try { app.StartAsync().GetAwaiter().GetResult(); return true; }
        catch { return false; }
    }
    public static void Stop() { try { app?.StopAsync().Wait(2000); } catch { } }

    public static event Action? ShowRequested;
    /// actions need the header, which browsers can't add to a cross-site request (a web page can't fire them)
    static bool Guard(HttpContext c) { bool ok = c.Request.Headers["X-Rhyolite"] == "1" && OriginOK(c); if (!ok) c.Response.StatusCode = 403; return ok; }
    static bool OriginOK(HttpContext c) {
        var origin = c.Request.Headers.Origin.ToString().Trim().ToLowerInvariant();
        // executors' WebSockets send no Origin (some send their own); web pages always send an http(s) one or "null"
        if (origin == "") return true;
        return !(origin == "null" || origin.StartsWith("http://") || origin.StartsWith("https://"));
    }
    static void Refuse(string why) {
        if (DateTime.UtcNow - refusedAt < TimeSpan.FromMinutes(1)) return;
        refusedAt = DateTime.UtcNow;
        Refused?.Invoke("A bridge couldn't connect", why);
    }

    static async Task Game(HttpContext c) {
        if (!OriginOK(c)) { c.Response.StatusCode = 403; Refuse("it looked like a web page (Origin: " + c.Request.Headers.Origin + ")"); return; }
        if (!c.WebSockets.IsWebSocketRequest) { c.Response.StatusCode = 400; await c.Response.WriteAsync("websocket only"); return; }
        var ws = await c.WebSockets.AcceptWebSocketAsync();
        await Hub.Instance.HandleGame(new WsConn(ws), false, "this PC", CancellationToken.None);
    }

    /// MiscClient bridge: rove sessions launched with --script MiscBridge.luau connect here.
    /// The session id is in the ?session=N query string.
    static async Task MiscBridgeSocket(HttpContext c) {
        if (!OriginOK(c)) { c.Response.StatusCode = 403; return; }
        if (!c.WebSockets.IsWebSocketRequest) { c.Response.StatusCode = 400; await c.Response.WriteAsync("websocket only"); return; }
        int sessionId = 0;
        if (c.Request.Query.TryGetValue("session", out var sv)) int.TryParse(sv, out sessionId);
        var ws = await c.WebSockets.AcceptWebSocketAsync();
        await MiscBridge.Accept(ws, sessionId);
    }

    static async Task Open(HttpContext c) {
        if (!OriginOK(c)) { c.Response.StatusCode = 403; return; }
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var pipe = new HttpPipe();
        pipes[id] = pipe;
        _ = Task.Run(async () => { await Hub.Instance.HandleGame(pipe, false, "this PC", CancellationToken.None); pipes.TryRemove(id, out _); });
        _ = Task.Run(async () => {
            while (!pipe.Closed) { await Task.Delay(5000); if (DateTime.UtcNow - pipe.LastSeen > TimeSpan.FromSeconds(40)) { pipe.Close(); return; } }
        });
        c.Response.ContentType = "application/json";
        await c.Response.WriteAsync("{\"id\":\"" + id + "\"}");
    }

    static async Task SendBatch(HttpContext c) {
        if (!pipes.TryGetValue(c.Request.Query["id"].ToString(), out var p) || p.Closed) { c.Response.StatusCode = 410; return; }
        using var r = new StreamReader(c.Request.Body, Encoding.UTF8);
        var body = await r.ReadToEndAsync();
        System.Text.Json.Nodes.JsonArray? list;
        try { list = System.Text.Json.Nodes.JsonNode.Parse(body) as System.Text.Json.Nodes.JsonArray; } catch { list = null; }
        if (list == null) { c.Response.StatusCode = 400; return; }
        p.LastSeen = DateTime.UtcNow;
        foreach (var m in list) {
            if (m == null) continue;
            using var cts = new CancellationTokenSource(10000);
            try { await p.Inbox.Writer.WriteAsync(m.ToJsonString(), cts.Token); } catch { c.Response.StatusCode = 503; return; }
        }
        c.Response.StatusCode = 204;
    }

    static async Task Poll(HttpContext c) {
        if (!pipes.TryGetValue(c.Request.Query["id"].ToString(), out var p)) { c.Response.StatusCode = 410; return; }
        var s = await p.Poll(c.RequestAborted);
        if (s == null) { c.Response.StatusCode = 410; return; }
        c.Response.ContentType = "text/plain";
        if (s.Length > 0) await c.Response.WriteAsync(s);
    }

    static async Task ServeAsset(HttpContext c) {
        var id = c.Request.RouteValues["id"]?.ToString() ?? "";
        var r = Asset == null ? null : await Asset(id, c.RequestAborted);
        if (r == null) { c.Response.StatusCode = 404; return; }
        c.Response.ContentType = r.Value.type;
        c.Response.Headers.CacheControl = "max-age=86400";
        await c.Response.Body.WriteAsync(r.Value.data);
    }
}
