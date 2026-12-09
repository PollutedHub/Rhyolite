using System.Text.Json.Serialization;
namespace Rhyolite.Core;

/// One running Roblox, as the Launched cards / Instances show it.
public sealed class Proc {
    public uint Pid { get; set; }
    public long Started { get; set; }      // unix ms
    public ulong Ram { get; set; }         // bytes
    public double Cpu { get; set; }        // % of the whole PC
    public double Gpu { get; set; }        // % of the GPU, summed across this process' engines
    public int RamLimit { get; set; }
    public int CpuLimit { get; set; }
    public string CpuMode { get; set; } = "";
    public int[] Cores { get; set; } = [];
    public string Priority { get; set; } = "";
    public int CoreCount { get; set; } = Environment.ProcessorCount;
    public string Note { get; set; } = "";
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public string Display { get; set; } = "";
    public long PlaceId { get; set; }
    public string Game { get; set; } = "";
    public string GameIcon { get; set; } = "";
    public bool Headless { get; set; }
    public int AutoEvery { get; set; }
    public int AutoTarget { get; set; }
    public bool CpuClean { get; set; }
    public string AutoNote { get; set; } = "";
    public bool No3D { get; set; }
    public bool HasWindow { get; set; }
    public bool Focused { get; set; }
    public int Fps { get; set; }
    public int AutoCores { get; set; }
    public int AutoFps { get; set; }
    public string AutoWhy { get; set; } = "";  // Auto can't steer the FPS: "bridge" / "fpscap"
    public bool AutoLean { get; set; }
    public int RamSaver { get; set; }
    public bool Bridge { get; set; }
    public bool WebClient { get; set; }       // rhyoblox.exe (the WebClient), not RobloxPlayerBeta
    public string WebState { get; set; } = ""; // the WebClient's own status: loading / in-game / left / join-failed
    public Proc Copy() => (Proc)MemberwiseClone();
}

public sealed class LimitRequest {
    public uint Pid { get; set; }
    public int Ram { get; set; }           // MB, 0 = none
    public int Cpu { get; set; }           // % of the whole PC, 0 = none
    public string Mode { get; set; } = "auto"; // auto | smooth | strict
    public int[] Cores { get; set; } = [];
    public string Priority { get; set; } = "";
}

/// What the system itself reports for a Roblox process.
public readonly record struct RawProc(uint Pid, long Started, ulong Rss, ulong CpuTime /* 100 ns units */);

/// The parts that differ per system.
public interface IProcs {
    List<RawProc> List();
    RawProc? Get(uint pid);
    bool CoresSupported { get; }
    /// applies RAM cap / cores / strict cap / priority; returns a note for the card (or throws)
    string Apply(LimitRequest req, bool coresFixed, int smoothCores);
    void SetCoreCount(uint pid, int n);
    (ulong before, ulong after) Trim(uint pid, int targetMB, int ramLimitMB);
    void SetCpuClean(uint pid, bool on);
    void SetLowPower(uint pid, bool on);
    void Kill(uint pid);
    void CloseAll();
    void ReleaseAll() { }
    void Forget(uint pid) { }
}

public static class Procs {
    public static readonly bool Fake = Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_PROCS") != null;
    public static readonly IProcs Os = Fake ? new FakeProcs() : OperatingSystem.IsWindows() ? new WinProcs() : new UnixProcs();
    public static Dictionary<uint, long> Starts() => Os.List().ToDictionary(r => r.Pid, r => r.Started);
    public static bool IsRoblox(uint pid) => Os.Get(pid) != null;
    /// rhyoblox.exe pids in the latest process snapshot (Windows)
    public static volatile HashSet<uint> WebClientPids = new();
    public static bool IsWebClient(uint pid) => WebClientPids.Contains(pid) || Core.WebClient.Is(pid);
    public static string Mb(ulong b) => b >= 1UL << 30 ? $"{b / (double)(1UL << 30):0.0} GB" : $"{b >> 20} MB";
}
