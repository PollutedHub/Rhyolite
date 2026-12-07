using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
namespace Rhyolite.Core;

/// Answers "where is rhyolite-<pc>.local?" on the local network (multicast DNS, what iPhones use to find things on
/// Wi-Fi), so a phone's bridge line can name this PC instead of an address that changes from one network to
/// another (home Wi-Fi, a phone's hotspot). Only that one name is answered; nothing else is shared.
public static class Mdns {
    static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    static UdpClient? udp;
    static bool started;
    /// this PC's name on the network, e.g. rhyolite-gaming-pc.local
    public static string Name {
        get {
            var sb = new StringBuilder();
            foreach (var ch in Environment.MachineName.ToLowerInvariant()) sb.Append(char.IsAsciiLetterOrDigit(ch) ? ch : '-');
            var n = sb.ToString().Trim('-'); if (n == "") n = "pc";
            return "rhyolite-" + (n.Length > 40 ? n[..40] : n) + ".local";
        }
    }

    public static void Start() {
        if (started) return; started = true;
        new Thread(Loop) { IsBackground = true, Name = "mdns" }.Start();
    }
    static void Loop() {
        while (true) {
            try {
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
                foreach (var (ip, _) in Locals()) try { udp.JoinMulticastGroup(Group, ip); } catch { }
                try { udp.JoinMulticastGroup(Group); } catch { }
                var name = Name;
                long joinedAt = Environment.TickCount64;
                while (true) {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data;
                    try { data = udp.Receive(ref from); } catch (SocketException) { break; }
                    // (networks change: join again on new adapters now and then)
                    if (Environment.TickCount64 - joinedAt > 30_000) { joinedAt = Environment.TickCount64; foreach (var (ip, _) in Locals()) try { udp.JoinMulticastGroup(Group, ip); } catch { } }
                    try { Answer(data, from, name); } catch { }
                }
            } catch { }
            try { udp?.Dispose(); } catch { }
            Thread.Sleep(5000);
        }
    }

    static void Answer(byte[] d, IPEndPoint from, string name) {
        if (d.Length < 12 || (d[2] & 0x80) != 0) return; // a query, not a response
        int qd = d[4] << 8 | d[5]; int p = 12;
        for (int q = 0; q < qd && p < d.Length; q++) {
            var (qname, next) = ReadName(d, p); p = next;
            if (p + 4 > d.Length) return;
            int type = d[p] << 8 | d[p + 1]; bool unicast = (d[p + 2] & 0x80) != 0; p += 4;
            if (!string.Equals(qname, name, StringComparison.OrdinalIgnoreCase) || type is not (1 or 255)) continue;
            // the address on the same network as whoever asked (a phone's hotspot, home Wi-Fi...)
            var mine = Locals();
            var ip = mine.FirstOrDefault(m => Same(m.ip, m.mask, from.Address)).ip ?? mine.FirstOrDefault().ip;
            if (ip == null) return;
            var reply = Reply(name, ip);
            if (unicast || from.Port != 5353) udp!.Send(reply, reply.Length, from);
            else udp!.Send(reply, reply.Length, new IPEndPoint(Group, 5353));
            return;
        }
    }
    static (string, int) ReadName(byte[] d, int p) {
        var parts = new List<string>(); int end = -1; int guard = 0;
        while (p < d.Length && guard++ < 64) {
            int len = d[p];
            if (len == 0) { p++; break; }
            if ((len & 0xC0) == 0xC0) { if (end < 0) end = p + 2; p = (len & 0x3F) << 8 | d[p + 1]; continue; }
            parts.Add(Encoding.UTF8.GetString(d, p + 1, Math.Min(len, d.Length - p - 1))); p += 1 + len;
        }
        return (string.Join('.', parts), end >= 0 ? end : p);
    }
    static byte[] Reply(string name, IPAddress ip) {
        var b = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0 }; // an authoritative answer, 1 record
        foreach (var label in name.Split('.')) { var lb = Encoding.UTF8.GetBytes(label); b.Add((byte)lb.Length); b.AddRange(lb); }
        b.Add(0);
        b.AddRange(new byte[] { 0, 1, 0x80, 1, 0, 0, 0, 120, 0, 4 }); // A, IN (cache flush), 120 s, 4 bytes
        b.AddRange(ip.GetAddressBytes());
        return b.ToArray();
    }
    static bool Same(IPAddress a, IPAddress mask, IPAddress b) {
        var x = a.GetAddressBytes(); var m = mask.GetAddressBytes(); var y = b.GetAddressBytes();
        if (x.Length != 4 || y.Length != 4 || m.Length != 4) return false;
        for (int i = 0; i < 4; i++) if ((x[i] & m[i]) != (y[i] & m[i])) return false;
        return true;
    }
    /// this PC's private IPv4 addresses with their network masks
    static List<(IPAddress ip, IPAddress mask)> Locals() {
        var l = new List<(IPAddress, IPAddress)>();
        bool test = Environment.GetEnvironmentVariable("RHYOLITE_MDNS_ANY") != null; // (testing on a network without private addresses)
        try {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses) {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var by = a.Address.GetAddressBytes();
                    if (by[0] == 10 || (by[0] == 172 && by[1] >= 16 && by[1] <= 31) || (by[0] == 192 && by[1] == 168) || (test && by[0] != 127)) l.Add((a.Address, a.IPv4Mask));
                }
            }
        } catch { }
        return l;
    }
}
