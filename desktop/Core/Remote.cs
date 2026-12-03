using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// The "Rhyolite Remote" phone companion: a thin read+launch channel over the same LAN pairing
/// connection devices.json already uses (Lan.cs), on its own "/control" path so it's never confused
/// with a real Roblox bridge connecting in on "/game". No Roblox or executor runs on the phone side —
/// it just watches the account list and what's running, and can ask this PC to launch an account.
public static class Remote {
    public static async Task Handle(IConn conn, CancellationToken ct) {
        var push = PushLoop(conn, ct);
        while (true) {
            var msg = await conn.ReadAsync(ct);
            if (msg == null) break;
            try { await Handle1(msg); } catch { }
        }
        conn.Close();
        try { await push; } catch { }
    }

    static async Task Handle1(string msg) {
        var m = JsonNode.Parse(msg)?.AsObject();
        if (m == null) return;
        if ((string?)m["type"] != "launch") return;
        var id = (long?)m["userId"];
        var acc = id == null ? null : AccountStore.All().FirstOrDefault(a => a.UserId == id);
        if (acc == null) return;
        var (place, job) = UI.AccountsPage.CurrentTarget();
        await AccountLauncher.Start(acc, place, job);
    }

    // pushes a fresh snapshot right away, then again whenever anything actually changed (checked
    // every second — accounts rarely change, instances/usage are what move, so this stays cheap)
    static async Task PushLoop(IConn conn, CancellationToken ct) {
        string last = "";
        while (!ct.IsCancellationRequested) {
            string snap;
            try { snap = Snapshot(); } catch { snap = ""; }
            if (snap != "" && snap != last) { conn.Send(snap); last = snap; }
            try { await Task.Delay(1000, ct); } catch { break; }
        }
    }

    static string Snapshot() {
        var accArr = new JsonArray();
        foreach (var a in AccountStore.All())
            accArr.Add(new JsonObject {
                ["userId"] = a.UserId,
                ["name"] = a.Display != "" ? a.Display : a.Name,
                ["lastUsed"] = new DateTimeOffset(DateTime.SpecifyKind(a.LastUsed, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                ["expired"] = a.Expired,
            });
        var insArr = new JsonArray();
        foreach (var p in Manager.List())
            insArr.Add(new JsonObject {
                ["pid"] = p.Pid,
                ["userId"] = p.UserId,
                ["name"] = p.Display != "" ? p.Display : p.Name,
                ["started"] = p.Started,
                ["ramMb"] = p.Ram / (1024 * 1024),
                ["cpu"] = Math.Round(p.Cpu, 1),
            });
        return new JsonObject { ["type"] = "state", ["accounts"] = accArr, ["instances"] = insArr }.ToJsonString();
    }
}
