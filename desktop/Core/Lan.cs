using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
namespace Rhyolite.Core;

/// Phones, tablets and other PCs on the same Wi-Fi: their bridge connects to this PC on port 47822
/// with a 6-character pairing code (devices.json, the same file the Go version used).
public static class Lan {
    sealed class Saved { [JsonPropertyName("enabled")] public bool Enabled { get; set; } [JsonPropertyName("code")] public string Code { get; set; } = ""; }
    static Saved? saved;
    static WebApplication? app;
    static string error = "";
    static readonly object mu = new();
    static string FilePath => Paths.File("devices.json");

    static Saved Load() {
        if (saved != null) return saved;
        try { saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)); } catch { }
        saved ??= new Saved();
        if (saved.Code.Length != 6) { saved.Code = NewCode(); Save(); }
        return saved;
    }
    static void Save() { try { File.WriteAllText(FilePath, JsonSerializer.Serialize(saved)); } catch { } }
    static string NewCode() {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I
        return new string(RandomNumberGenerator.GetBytes(6).Select(b => letters[b % letters.Length]).ToArray());
    }

    public sealed record Status(bool Enabled, string Code, int Port, List<string> Addresses, string Error);
    public static Status Get() { lock (mu) { var s = Load(); return new(app != null, s.Code, Paths.LanPort, Addresses(), error); } }

    public static Status Set(bool enabled, bool newCode = false) {
        lock (mu) {
            var s = Load();
            if (newCode) s.Code = NewCode();
            s.Enabled = enabled;
            if (enabled) Start(); else Stop();
            Save();
        }
        Hub.Instance.SetLan(app != null);
        return Get();
    }
    public static void StartFromSaved() { lock (mu) if (Load().Enabled) Start(); Hub.Instance.SetLan(app != null); }

    static List<string> Addresses() {
        var l = new List<string>();
        try {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses) {
                    var ip = a.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                    var b = ip.GetAddressBytes();
                    if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)) l.Add(ip.ToString());
                }
            }
        } catch { }
        return l.Distinct().ToList();
    }

    static void Start() {
        if (app != null) return;
        try {
            var b = WebApplication.CreateSlimBuilder();
            b.Logging.ClearProviders();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<Microsoft.Extensions.Hosting.IHostLifetime, QuietLifetime>(b.Services);
            b.WebHost.UseKestrel(o => o.ListenAnyIP(Paths.LanPort));
            var a = b.Build();
            a.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
            a.Map("/game", (Func<HttpContext, Task>)Game);
            a.Map("/control", (Func<HttpContext, Task>)Control);
            a.StartAsync().GetAwaiter().GetResult();
            app = a; error = "";
        } catch (Exception e) { error = $"Couldn't open port {Paths.LanPort}: {e.Message}"; app = null; }
    }
    static void Stop() { var a = app; app = null; try { a?.StopAsync().Wait(2000); } catch { } }

    static async Task Game(HttpContext c) {
        string code; lock (mu) code = Load().Code;
        var given = c.Request.Query["code"].ToString().Trim().ToUpperInvariant();
        if (c.Request.Headers.Origin.Count > 0 || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(code))) {
            await Task.Delay(700); // slows down guessing
            c.Response.StatusCode = 403; await c.Response.WriteAsync("wrong pairing code"); return;
        }
        if (!c.WebSockets.IsWebSocketRequest) { c.Response.StatusCode = 400; return; }
        var ws = await c.WebSockets.AcceptWebSocketAsync();
        await Hub.Instance.HandleGame(new WsConn(ws), true, c.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "", CancellationToken.None);
    }

    // same pairing code and port as /game, but for the Remote app (phone) rather than a Roblox bridge:
    // no executor involved, just a read+launch channel onto the account launcher — see Remote.cs
    static async Task Control(HttpContext c) {
        string code; lock (mu) code = Load().Code;
        var given = c.Request.Query["code"].ToString().Trim().ToUpperInvariant();
        if (c.Request.Headers.Origin.Count > 0 || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(code))) {
            await Task.Delay(700);
            c.Response.StatusCode = 403; await c.Response.WriteAsync("wrong pairing code"); return;
        }
        if (!c.WebSockets.IsWebSocketRequest) { c.Response.StatusCode = 400; return; }
        var ws = await c.WebSockets.AcceptWebSocketAsync();
        await Remote.Handle(new WsConn(ws), CancellationToken.None);
    }
}
