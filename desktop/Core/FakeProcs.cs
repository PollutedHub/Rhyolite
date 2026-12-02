namespace Rhyolite.Core;

/// RHYOLITELOADER_FAKE_PROCS: pretend Robloxes, for trying the pages without Roblox
public sealed class FakeProcs : IProcs {
    sealed class F { public uint Pid; public long Started; public ulong Ram; public double CpuPct; public long User; public long Place; public ulong Cpu; }
    readonly List<F> list;
    readonly object mu = new();
    public FakeProcs() {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        list = [
            new F { Pid = 4242, Started = now - 115_000, Ram = 1800UL << 20, CpuPct = 2.2, User = 9308567322, Place = 72858262610964 },
            new F { Pid = 4343, Started = now - 600_000, Ram = 937UL << 20, CpuPct = 0.9, User = 11117216138 },
        ];
    }
    public static long UserOf(uint pid) => (Procs.Os as FakeProcs)?.list.FirstOrDefault(f => f.Pid == pid)?.User ?? 0;
    public static long PlaceOf(uint pid) => (Procs.Os as FakeProcs)?.list.FirstOrDefault(f => f.Pid == pid)?.Place ?? 0;
    public void Launched() { lock (mu) list.Add(new F { Pid = (uint)(5000 + list.Count), Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Ram = 900UL << 20, CpuPct = 12 }); }
    RawProc Raw(F f) { f.Cpu += (ulong)(f.CpuPct / 100 * Environment.ProcessorCount * 1e7); return new RawProc(f.Pid, f.Started, f.Ram, f.Cpu); }
    public List<RawProc> List() { lock (mu) return list.Select(Raw).ToList(); }
    public RawProc? Get(uint pid) { lock (mu) { var f = list.FirstOrDefault(x => x.Pid == pid); return f == null ? null : Raw(f); } }
    public bool CoresSupported => true;
    public string Apply(LimitRequest req, bool coresFixed, int smoothCores) => "";
    public void SetCoreCount(uint pid, int n) { }
    public (ulong, ulong) Trim(uint pid, int targetMB, int ramLimitMB) {
        lock (mu) {
            var f = list.First(x => x.Pid == pid); var before = f.Ram;
            f.Ram = targetMB > 0 ? Math.Min(f.Ram, (ulong)targetMB << 20) : f.Ram / 3;
            return (before, f.Ram);
        }
    }
    public void SetCpuClean(uint pid, bool on) { }
    public void SetLowPower(uint pid, bool on) { }
    public void Kill(uint pid) { lock (mu) list.RemoveAll(f => f.Pid == pid); }
    public void CloseAll() { lock (mu) list.Clear(); }
}
