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

    /// this PC's addresses on the local network, the likely right one first: the Wi-Fi / Ethernet adapter with a
    /// router (gateway), not virtual adapters (Hyper-V / WSL, VirtualBox, VMware, VPNs) that phones can't reach
    static List<string> Addresses() {
        var l = new List<(string ip, int score)>();
        try {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var name = (ni.Name + " " + ni.Description).ToLowerInvariant();
                bool isVirtual = new[] { "vethernet", "hyper-v", "wsl", "virtualbox", "vmware", "vmnet", "docker", "tailscale", "zerotier", "hamachi", "radmin", "tap-", "tap ", "wireguard", "openvpn", "nordlynx", "loopback", "bluetooth", "npcap", "virtual", "utun", "bridge100", "awdl", "llw" }.Any(name.Contains);
                var props = ni.GetIPProperties();
                bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var a in props.UnicastAddresses) {
                    var ip = a.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                    var bytes = ip.GetAddressBytes();
                    if (!(bytes[0] == 10 || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) || (bytes[0] == 192 && bytes[1] == 168))) continue;
                    int score = (gateway ? 100 : 0) + (isVirtual ? -200 : 0) + (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 30 : ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet ? 20 : 0)
                        + (bytes[0] == 192 && bytes[1] == 168 ? 5 : 0);
                    l.Add((ip.ToString(), score));
                }
            }
        } catch { }
        return l.OrderByDescending(x => x.score).Select(x => x.ip).Distinct().ToList();
    }

    public const string FirewallRule = "Rhyolite LAN (47822)";
    /// Windows: is there a firewall rule letting phones in on port 47822? (null: can't tell / not Windows)
    public static bool? FirewallOpen() {
        if (!OperatingSystem.IsWindows()) return null;
        try {
            var psi = new System.Diagnostics.ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{FirewallRule}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.StandardOutput.ReadToEnd(); p.WaitForExit(4000);
            return p.ExitCode == 0;
        } catch { return null; }
    }
    /// Windows: adds the firewall rule (asks for admin once); works on Public networks too, which is what most home Wi-Fi is set to
    public static bool FixFirewall() {
        if (!OperatingSystem.IsWindows()) return false;
        try {
            var exe = Environment.ProcessPath ?? "";
            var args = $"/c netsh advfirewall firewall delete rule name=\"{FirewallRule}\" >nul 2>&1 & netsh advfirewall firewall add rule name=\"{FirewallRule}\" dir=in action=allow protocol=TCP localport={Paths.LanPort} profile=any"
                + (exe != "" ? $" & netsh advfirewall firewall add rule name=\"{FirewallRule}\" dir=in action=allow program=\"{exe}\" profile=any" : "")
                + $" & netsh advfirewall firewall add rule name=\"{FirewallRule}\" dir=in action=allow protocol=UDP localport=5353 profile=any"; // phones finding this PC by name
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", args) { UseShellExecute = true, Verb = "runas", WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden };
            using var p = System.Diagnostics.Process.Start(psi);
            p?.WaitForExit(15000);
            return FirewallOpen() == true;
        } catch { return false; } // said no to the admin prompt
    }

    /// the line a phone's executor runs: this PC's address on this network, and its name, which also finds it on another
    /// network (a phone's hotspot, another Wi-Fi) without copying the line again
    public static string PhoneLine(string addr, Status st) =>
        $"getgenv().RhyoliteLoaderURL = \"ws://{addr}:{st.Port}/game?code={st.Code}\"; getgenv().RhyoliteLoaderAlt = {{\"ws://{Mdns.Name}:{st.Port}/game?code={st.Code}\"}}; " + UI.MainWindow.BridgeLine;

    static void Start() {
        if (app != null) return;
        Mdns.Start();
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
