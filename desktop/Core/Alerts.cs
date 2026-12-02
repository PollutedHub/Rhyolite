namespace Rhyolite.Core;

/// Notifications for a Roblox going over (or back under) its RAM / CPU limit, and RAM cleared.
/// It has to stay over (or under) for a few seconds first, so a spike doesn't notify.
public static class Alerts {
    sealed class St { public bool OverRam, OverCpu; public DateTime RamSince, CpuSince, LastCleared; public ulong LastCpu; public DateTime LastAt; public double Cpu; }
    static readonly Dictionary<uint, St> states = new();
    static readonly object mu = new();

    static void Send(string kind, string title, string text) => Hub.Instance.Post(J.Msg(new { type = "alert", kind, title, text }));
    static string Name(Proc p) => p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox " + p.Pid;

    public static void Start() {
        Manager.Cleared += (pid, before, after) => {
            lock (mu) {
                if (!states.TryGetValue(pid, out var a)) states[pid] = a = new St();
                if (DateTime.UtcNow - a.LastCleared < TimeSpan.FromMinutes(2)) return;
                a.LastCleared = DateTime.UtcNow;
            }
            var p = Manager.List().FirstOrDefault(x => x.Pid == pid);
            Send("cleared", "RAM cleared · " + (p != null ? Name(p) : "Roblox " + pid), $"{Procs.Mb(before)} → {Procs.Mb(after)}");
        };
        new Thread(() => { while (true) { Thread.Sleep(2000); try { Watch(); } catch { } } }) { IsBackground = true, Name = "alerts" }.Start();
    }

    static void Watch() {
        var procs = Manager.List(); var alive = new HashSet<uint>();
        foreach (var p in procs) {
            alive.Add(p.Pid);
            if (p.RamLimit <= 0 && p.CpuLimit <= 0) continue;
            var raw = Procs.Os.Get(p.Pid); var now = DateTime.UtcNow;
            var msgs = new List<(string, string, string)>();
            lock (mu) {
                if (!states.TryGetValue(p.Pid, out var a)) states[p.Pid] = a = new St();
                if (raw is { } r && a.LastAt != default && r.CpuTime >= a.LastCpu) {
                    var use = (r.CpuTime - a.LastCpu) / 1e7 / (now - a.LastAt).TotalSeconds / Environment.ProcessorCount * 100;
                    a.Cpu = a.Cpu == 0 ? use : a.Cpu * .6 + use * .4;
                }
                if (raw is { } r2) { a.LastCpu = r2.CpuTime; a.LastAt = now; }
                if (p.RamLimit > 0) {
                    bool over = p.Ram > p.RamLimit * 1.05 * (1 << 20);
                    if (over != a.OverRam) {
                        if (a.RamSince == default) a.RamSince = now;
                        if (now - a.RamSince >= TimeSpan.FromSeconds(over ? 4 : 10)) {
                            a.OverRam = over; a.RamSince = default;
                            msgs.Add(over ? ("limit", "Over RAM limit · " + Name(p), $"{Procs.Mb(p.Ram)} (limit {p.RamLimit} MB)") : ("normal", "RAM back under limit · " + Name(p), $"{Procs.Mb(p.Ram)} (limit {p.RamLimit} MB)"));
                        }
                    } else a.RamSince = default;
                }
                if (p.CpuLimit > 0 && a.Cpu > 0) {
                    bool over = a.Cpu > p.CpuLimit * 1.25 + .5;
                    if (!over && a.OverCpu && a.Cpu > p.CpuLimit * 1.05) over = true; // not settled yet
                    if (over != a.OverCpu) {
                        if (a.CpuSince == default) a.CpuSince = now;
                        if (now - a.CpuSince >= TimeSpan.FromSeconds(over ? 6 : 10)) {
                            a.OverCpu = over; a.CpuSince = default;
                            msgs.Add(over ? ("limit", "Over CPU limit · " + Name(p), $"{a.Cpu:0.0}% (limit {p.CpuLimit}%)") : ("normal", "CPU settled · " + Name(p), $"{a.Cpu:0.0}% (limit {p.CpuLimit}%)"));
                        }
                    } else a.CpuSince = default;
                }
            }
            foreach (var (k, t, x) in msgs) Send(k, t, x);
        }
        lock (mu) foreach (var pid in states.Keys.Where(k => !alive.Contains(k)).ToList()) states.Remove(pid);
    }
}
