using System.Text.Json;
using System.Text.Json.Serialization;
namespace Rhyolite.Core;

/// Settings remembered per account and set again whenever its Roblox opens (instances.json, the
/// same file the Go version used).
public sealed class InstanceSettings {
    [JsonPropertyName("ram")] public int Ram { get; set; }
    [JsonPropertyName("cpu")] public int Cpu { get; set; }
    [JsonPropertyName("mode")] public string Mode { get; set; } = "auto";
    [JsonPropertyName("cores")] public int[]? Cores { get; set; }
    [JsonPropertyName("priority")] public string Priority { get; set; } = "";
    [JsonPropertyName("every")] public int Every { get; set; }
    [JsonPropertyName("target")] public int Target { get; set; }
    [JsonPropertyName("cpuClean")] public bool CpuClean { get; set; }
    [JsonPropertyName("no3d")] public bool No3D { get; set; }
    [JsonPropertyName("ramSaver")] public int RamSaver { get; set; }
    /// limits used while it's headless (its own set: the ones above are for when it's showing)
    [JsonPropertyName("headless")] public InstanceSettings? Headless { get; set; }
    public bool HasLimits => Ram > 0 || Cpu > 0 || (Cores?.Length ?? 0) > 0 || (Priority != "" && Priority != "normal");
    public LimitRequest Request(uint pid) => new() { Pid = pid, Ram = Ram, Cpu = Cpu, Mode = Mode, Cores = Cores ?? [], Priority = Priority };
}

/// Every running Roblox and what the app does to it: limits, Auto CPU steering, auto clear RAM,
/// CPU cleaner, 3D off, RAM saver, headless.
public static class Manager {
    static readonly object mu = new();
    static readonly Dictionary<uint, (ulong cpu, long at)> samples = new();
    static readonly Dictionary<uint, (LimitRequest req, string note)> limits = new();

    public static void Start() {
        new Thread(() => { while (true) { Thread.Sleep(1000); try { StepAutoCpu(); StepAutoClear(); TickHeadless(); } catch { } } }) { IsBackground = true, Name = "manager 1s" }.Start();
        new Thread(() => { while (true) { Thread.Sleep(2000); try { WatchInstances(); } catch { } } }) { IsBackground = true, Name = "manager 2s" }.Start();
    }

    /* ---------- the list (Launched / Instances) ---------- */
    /// many parts of the app ask for this every second or so (Instances, Accounts, Anti-AFK, Auto Limit, the bots): they
    /// share one result for a moment instead of each doing all the work again at the same time
    static List<Proc>? listCache; static long listAt; static readonly object listGate = new();
    public static List<Proc> List() {
        // never stuck behind another caller: after 2 seconds of waiting, the last result is used instead
        if (!Monitor.TryEnter(listGate, 2000)) { var last = listCache; return last != null ? new List<Proc>(last) : ListNow(); }
        try {
            if (listCache != null && Environment.TickCount64 - listAt < 700) return new List<Proc>(listCache);
            var l = ListNow();
            listCache = l; listAt = Environment.TickCount64;
            return new List<Proc>(l);
        } finally { Monitor.Exit(listGate); }
    }
    static void ForgetList() { listCache = null; }
    /// the last list if it's recent (a few seconds), without waiting for a new one: null otherwise
    public static List<Proc>? Peek() { var l = listCache; return l != null && Environment.TickCount64 - listAt < 5000 ? new List<Proc>(l) : null; } // (no waiting: whoever's working it out sets it again)
    static List<Proc> ListNow() {
        using var _perf = Perf.Of("process list");
        var raw = Procs.Os.List();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var outp = new List<Proc>(); var alive = new HashSet<uint>();
        uint fg = Win32.ForegroundPid();
        lock (mu) {
            foreach (var r in raw) {
                alive.Add(r.Pid);
                var p = new Proc { Pid = r.Pid, Started = r.Started, Ram = r.Rss };
                if (samples.TryGetValue(r.Pid, out var s) && r.CpuTime >= s.cpu && now > s.at)
                    p.Cpu = (r.CpuTime - s.cpu) / 1e7 / ((now - s.at) / 1000.0) / Environment.ProcessorCount * 100;
                samples[r.Pid] = (r.CpuTime, now);
                if (OperatingSystem.IsWindows()) p.Gpu = Gpu.For(r.Pid);
                if (limits.TryGetValue(r.Pid, out var l)) {
                    p.RamLimit = l.req.Ram; p.CpuLimit = l.req.Cpu; p.Note = l.note; p.CpuMode = l.req.Mode; p.Cores = l.req.Cores; p.Priority = l.req.Priority;
                }
                outp.Add(p);
            }
            foreach (var pid in samples.Keys.Where(k => !alive.Contains(k)).ToList()) {
                samples.Remove(pid); limits.Remove(pid); Procs.Os.Forget(pid); Accounts.Forget(pid);
            }
        }
        foreach (var p in outp) {
            p.UserId = Accounts.UserFor(p.Pid, p.Started);
            (p.Name, p.Display) = RobloxWeb.UserName(p.UserId);
            p.PlaceId = Accounts.PlaceFor(p.Pid);
            p.HasWindow = Procs.Fake || (OperatingSystem.IsWindows() ? Win32.RobloxWindow(p.Pid) != IntPtr.Zero : OperatingSystem.IsMacOS() ? MacWindows.Has(p.Pid) : true);
            p.Headless = IsHeadless(p.Pid);
            if (Procs.IsWebClient(p.Pid)) {
                p.WebClient = true;
                if (WebClient.Of(p.Pid) is { } wr) { p.WebState = wr.State; p.Fps = (int)Math.Round(wr.Fps); if (wr.Headless && !wr.Viewed) p.HasWindow = false; }
            }
        }
        if (OperatingSystem.IsMacOS()) CloseGhosts(outp);
        Accounts.MatchByBridge(outp);
        var devs = Hub.Instance.Devices;
        foreach (var p in outp) {
            p.Focused = p.Pid == fg;
            if (p.UserId != 0 && !p.WebClient) {
                var d = devs.FirstOrDefault(x => !x.Remote && x.UserId == p.UserId);
                if (d != null) {
                    p.Fps = DateTime.UtcNow - d.FpsAt < TimeSpan.FromSeconds(5) ? d.Fps : 0;
                    if (p.PlaceId == 0 && d.Place != 0 && !Accounts.LeftGame(p.Pid)) p.PlaceId = d.Place; // its log didn't say: the game the bridge is in
                    if (p.Name == "") p.Name = d.Player;
                    if (p.Display == "") p.Display = d.Display;
                }
                if (p.Name == "" && p.Display == "") (p.Name, p.Display) = RobloxWeb.UserName(p.UserId);
            }
            if (RobloxWeb.PlaceInfo(p.PlaceId) is { } g) { p.Game = g.Name; p.GameIcon = g.Icon; }
            lock (mu) {
                if (autoClear.TryGetValue(p.Pid, out var a)) { p.AutoEvery = a.Every; p.AutoTarget = a.Target; p.CpuClean = a.Cpu; p.AutoNote = a.Note; }
                p.No3D = no3d.Contains(p.Pid);
                p.RamSaver = saver.GetValueOrDefault(p.Pid);
                if (autoCpu.TryGetValue(p.Pid, out var ac)) { p.AutoCores = ac.Cores; p.AutoFps = ac.Fps; p.AutoLean = ac.Lean; }
            }
            if (p.CpuMode == "auto" && p.CpuLimit > 0) p.AutoWhy = LeverState(p.Pid);
            p.Bridge = p.UserId != 0 && HasBridge(p.Pid);
        }
        return outp.OrderBy(p => p.Started).ToList();
    }

    /// Mac: a Roblox player that has had no window for 2 minutes is closed (macOS reopening it after a restart, or
    /// one left behind, sat there using memory and showed as still running). One starting up has its window long before.
    static readonly Dictionary<uint, long> windowless = new();
    static void CloseGhosts(List<Proc> procs) {
        long now = Environment.TickCount64;
        lock (windowless) {
            foreach (var pid in windowless.Keys.Where(k => procs.All(p => p.Pid != k)).ToList()) windowless.Remove(pid);
            foreach (var p in procs) {
                if (p.HasWindow) { windowless.Remove(p.Pid); continue; }
                if (!windowless.TryGetValue(p.Pid, out var since)) { windowless[p.Pid] = now; continue; }
                if (now - since < 120_000) continue;
                windowless.Remove(p.Pid);
                try { Kill(p.Pid); } catch { } // (as one Rhyolite closed: Recover doesn't bring it back)
            }
        }
    }

    static long AccountOf(uint pid) => Procs.Os.Get(pid) is { } r ? Accounts.UserFor(pid, r.Started) : 0;

    /// the account whose bridges steer this Roblox; with one bridge on this PC, that one (a Mac's
    /// log may not name the account)
    static long LeverUser(uint pid) {
        var u = AccountOf(pid);
        if (u != 0) return u;
        long only = 0;
        foreach (var d in Hub.Instance.Devices) {
            if (d.Remote || d.UserId == 0) continue;
            if (only != 0 && only != d.UserId) return 0;
            only = d.UserId;
        }
        return only;
    }
    /// "" = the FPS can be steered, "bridge" = no bridge in it, "fpscap" = its executor can't cap FPS
    static string LeverState(uint pid) {
        var user = LeverUser(pid);
        if (user == 0) return "bridge";
        var mine = Hub.Instance.Devices.Where(d => d.UserId == user && !d.Remote).ToList();
        return mine.Count == 0 ? "bridge" : mine.Any(d => d.FpsCap) ? "" : "fpscap";
    }
    /// the bridge connection in this Roblox (null: none)
    public static Device? DeviceFor(uint pid) {
        var u = LeverUser(pid); if (u == 0) return null;
        return Hub.Instance.Devices.FirstOrDefault(d => d.UserId == u && !d.Remote);
    }
    /// the bridge version running in this Roblox (null: no bridge)
    public static Version? BridgeVersion(uint pid) {
        var u = LeverUser(pid); if (u == 0) return null;
        var d = Hub.Instance.Devices.FirstOrDefault(d => d.UserId == u && !d.Remote);
        return d != null && Version.TryParse(d.Bridge, out var v) ? v : null;
    }
    public static bool HasBridge(uint pid) { var u = LeverUser(pid); return u != 0 && Hub.Instance.Devices.Any(d => d.UserId == u && !d.Remote); }

    /* ---------- limits ---------- */
    /// remember: kept for the account and set again next time (Auto Limit's own limits aren't)
    public static string Limit(LimitRequest req, bool remember = true) {
        if (req.Ram != 0 && req.Ram < 256) req.Ram = 256;
        if (req.Cpu < 0 || req.Cpu > 100) req.Cpu = 0;
        if (req.Mode is not ("strict" or "smooth")) req.Mode = "auto";
        if (req.Priority is not ("" or "idle" or "below" or "normal" or "above" or "high")) req.Priority = "";
        if (!Procs.IsRoblox(req.Pid)) throw new Exception("that isn't a Roblox process");
        bool fixedCores = req.Cores.Length > 0 && Procs.Os.CoresSupported;
        var note = Procs.Os.Apply(req, fixedCores, 0);
        int cores = Environment.ProcessorCount;
        if (req.Mode == "auto" && req.Cpu > 0 && req.Cpu < 100) SetAutoCpu(req.Pid, req.Cpu, fixedCores ? req.Cores.Length : cores, fixedCores || !Procs.Os.CoresSupported);
        else SetAutoCpu(req.Pid, 0, 0, false);
        lock (mu) limits[req.Pid] = (new LimitRequest { Pid = req.Pid, Ram = req.Ram, Cpu = req.Cpu, Mode = req.Mode, Cores = fixedCores ? req.Cores : [], Priority = req.Priority }, note);
        ForgetList();
        // headless Robloxes keep their own limits, apart from the ones used while showing
        if (remember) { bool hl = IsHeadless(req.Pid); Remember(req.Pid, s => { var t = hl ? (s.Headless ??= new InstanceSettings()) : s; t.Ram = req.Ram; t.Cpu = req.Cpu; t.Mode = req.Mode; t.Cores = req.Cores; t.Priority = req.Priority; }); }
        return note;
    }

    public static (ulong before, ulong after) Trim(uint pid, int targetMB = 0) {
        if (!Procs.IsRoblox(pid)) throw new Exception("that isn't a Roblox process");
        int lim; lock (mu) lim = limits.TryGetValue(pid, out var l) ? l.req.Ram : 0;
        return Procs.Os.Trim(pid, targetMB, lim);
    }

    /// a Roblox was closed by the app (Accounts shows that account again straight away)
    public static event Action<uint>? Killed;
    public static void Kill(uint pid) { WebClient.MarkStopping(pid); Procs.Os.Kill(pid); lock (mu) limits.Remove(pid); ForgetList(); try { Killed?.Invoke(pid); } catch { } }
    public static void CloseAll() => Procs.Os.CloseAll();

    /* ---------- Auto CPU: steered every second (FPS through the bridge, then cores, then 3D off) ---------- */
    sealed class AutoCpu {
        public double Target; public int CoresMax, Cores, Fps, Over, Under; public bool Fixed, Lean;
        public ulong LastCpu; public DateTime LastAt; public double Smooth;
        public readonly Dictionary<IConn, string> Told = new();
    }
    static readonly Dictionary<uint, AutoCpu> autoCpu = new();

    static void SetAutoCpu(uint pid, int target, int coresMax, bool fixedCores) {
        AutoCpu? a;
        lock (mu) {
            autoCpu.TryGetValue(pid, out a);
            if (target <= 0 || target >= 100) {
                autoCpu.Remove(pid);
                if (a == null) return;
                a.Lean = false;
            } else {
                if (a == null) { a = new AutoCpu { Cores = (int)Math.Ceiling(target * coresMax / 100.0) + 1 }; autoCpu[pid] = a; }
                if (a.Target != target) a.Lean = false; // a new limit: start again from the FPS
                a.Target = target; a.CoresMax = coresMax; a.Fixed = fixedCores;
                if (a.Cores > coresMax || fixedCores) a.Cores = coresMax;
                a.Cores = Math.Max(1, a.Cores); a.Over = a.Under = 0;
            }
        }
        if (target <= 0 || target >= 100) { SendFps(pid, a!, 0); return; } // FPS (and 3D) back to normal
        if (!fixedCores) Procs.Os.SetCoreCount(pid, a!.Cores);
    }

    static void SendFps(uint pid, AutoCpu a, int fps) {
        var user = LeverUser(pid);
        if (user == 0) return;
        bool lean; lock (mu) lean = a.Lean && fps != 0;
        var msg = $"{{\"type\":\"cpulimit\",\"fps\":{fps},\"lean\":{(lean ? "true" : "false")}}}";
        Hub.Instance.EachLocal(user, c => {
            bool send; lock (mu) { send = !a.Told.TryGetValue(c, out var last) || last != msg; if (send) a.Told[c] = msg; }
            if (send) c.Send(msg);
        });
    }

    static void StepAutoCpu() {
        List<uint> pids; lock (mu) pids = autoCpu.Keys.ToList();
        foreach (var pid in pids) {
            var r = Procs.Os.Get(pid);
            AutoCpu? a; lock (mu) {
                if (!autoCpu.TryGetValue(pid, out a)) continue;
                if (r == null) { autoCpu.Remove(pid); continue; } // it closed
            }
            var now = DateTime.UtcNow; ulong total = r.Value.CpuTime;
            int fps, cores, coresMax, over, under; bool fixedC; double use, target;
            lock (mu) {
                if (a.LastAt == default || total < a.LastCpu) { a.LastCpu = total; a.LastAt = now; continue; }
                double usage = (total - a.LastCpu) / 1e7 / (now - a.LastAt).TotalSeconds / Environment.ProcessorCount * 100;
                a.LastCpu = total; a.LastAt = now;
                a.Smooth = a.Smooth == 0 ? usage : a.Smooth * .5 + usage * .5;
                use = a.Smooth; target = a.Target;
                if (use > target * 1.08) { a.Over++; a.Under = 0; } else if (use < target * .8) { a.Under++; a.Over = 0; } else a.Over = a.Under = 0;
                fps = a.Fps; cores = a.Cores; fixedC = a.Fixed; coresMax = a.CoresMax; over = a.Over; under = a.Under;
            }
            bool lever = LeverState(pid) == "";
            int newFps = fps, newCores = cores;
            if (lever) {
                double b = fps == 0 ? 60 : fps;
                double ratio = Math.Clamp(target / Math.Max(use, .1), .55, 1.35);
                if (over > 0) newFps = (int)Math.Round(b * ratio);
                else if (under >= 2 && fps != 0) { newFps = (int)Math.Round(b * ratio); if (newFps >= 60) newFps = 0; } // back to normal
                if (newFps != 0 && newFps < 5) newFps = 5;
            }
            if (!fixedC) {
                if (over >= 2 && (!lever || newFps == 5) && cores > 1) newCores = cores - 1;
                if (under >= 3 && cores < coresMax && (!lever || newFps == 0)) newCores = cores + 1;
            }
            lock (mu) {
                if (autoCpu.GetValueOrDefault(pid) == a) {
                    if (lever) { a.Fps = newFps; if (newFps == 5 && over >= 4 && newCores == cores) a.Lean = true; }
                    if (newCores != cores) { a.Cores = newCores; a.Over = a.Under = 0; }
                }
            }
            if (newCores != cores) Procs.Os.SetCoreCount(pid, newCores);
            if (lever) SendFps(pid, a, newFps); // only sent when it changed (and once to a bridge that connects)
        }
    }

    /* ---------- auto clear RAM, CPU cleaner ---------- */
    sealed class AutoClearSet { public int Every, Target; public bool Cpu; public DateTime Last; public string Note = ""; }
    static readonly Dictionary<uint, AutoClearSet> autoClear = new();
    public static event Action<uint, ulong, ulong>? Cleared; // pid, before, after (a real drop: the alert)

    public static void SetAutoClear(uint pid, int every, int target, bool cpu, bool remember = true) {
        if (!Procs.IsRoblox(pid)) throw new Exception("that isn't a Roblox process");
        if (every < 0 || every > 3600 || target < 0 || target > 64000) throw new Exception("out of range");
        if (every > 0 && every < 5) every = 5;
        bool cpuChanged;
        lock (mu) {
            if (!autoClear.TryGetValue(pid, out var a)) autoClear[pid] = a = new AutoClearSet();
            cpuChanged = a.Cpu != cpu;
            a.Every = every; a.Target = target; a.Cpu = cpu;
            if (every == 0) a.Note = ""; else a.Last = default; // clear now, then on the interval
        }
        if (cpuChanged && !IsHeadless(pid)) Procs.Os.SetCpuClean(pid, cpu);
        if (remember) Remember(pid, s => { s.Every = every; s.Target = target; s.CpuClean = cpu; });
    }

    static void StepAutoClear() {
        var alive = Procs.Os.List().Select(r => r.Pid).ToHashSet();
        var jobs = new List<(uint pid, int target)>();
        lock (mu) {
            foreach (var (pid, a) in autoClear.ToList()) {
                if (!alive.Contains(pid)) { autoClear.Remove(pid); continue; }
                if (a.Every > 0 && DateTime.UtcNow - a.Last >= TimeSpan.FromSeconds(a.Every)) { a.Last = DateTime.UtcNow; jobs.Add((pid, a.Target)); }
            }
        }
        foreach (var (pid, target) in jobs) {
            string note;
            try {
                var (before, after) = Trim(pid, target);
                var t = DateTime.Now.ToString("HH:mm:ss");
                if (before > after) { note = $"Cleared {Procs.Mb(before)} → {Procs.Mb(after)} at {t}"; if (before - after >= 20UL << 20) Cleared?.Invoke(pid, before, after); }
                else note = $"Already at {Procs.Mb(after)} ({t})";
            } catch (Exception e) { note = e.Message; }
            lock (mu) if (autoClear.TryGetValue(pid, out var a)) a.Note = note;
        }
    }

    /* ---------- 3D off, RAM saver (through the bridge in that Roblox) ---------- */
    static readonly HashSet<uint> no3d = new();
    static readonly Dictionary<uint, HashSet<IConn>> told3d = new();
    static readonly Dictionary<uint, int> saver = new();
    static readonly Dictionary<uint, Dictionary<IConn, int>> toldSaver = new();

    public static bool SetNo3D(uint pid, bool on) {
        if (!Procs.IsRoblox(pid)) throw new Exception("that isn't a Roblox process");
        lock (mu) { if (on) no3d.Add(pid); else no3d.Remove(pid); told3d.Remove(pid); }
        Tell3D(pid, on);
        Remember(pid, s => s.No3D = on);
        return HasBridge(pid);
    }
    static void Tell3D(uint pid, bool on) {
        var user = LeverUser(pid); if (user == 0) return;
        var msg = on ? "{\"type\":\"no3d\",\"on\":true}" : "{\"type\":\"no3d\",\"on\":false}";
        Hub.Instance.EachLocal(user, c => {
            bool done; lock (mu) { if (!told3d.TryGetValue(pid, out var s)) told3d[pid] = s = new(); done = !s.Add(c); }
            if (!on || !done) c.Send(msg);
        });
    }

    public static bool SetRamSaver(uint pid, int level) {
        if (!Procs.IsRoblox(pid)) throw new Exception("that isn't a Roblox process");
        level = Math.Clamp(level, 0, 4);
        lock (mu) { if (level > 0) saver[pid] = level; else saver.Remove(pid); }
        TellSaver(pid, level);
        Remember(pid, s => s.RamSaver = level);
        return HasBridge(pid);
    }
    static void TellSaver(uint pid, int level) {
        var user = LeverUser(pid); if (user == 0) return;
        var msg = $"{{\"type\":\"ramsaver\",\"level\":{level}}}";
        Hub.Instance.EachLocal(user, c => {
            bool send; lock (mu) { if (!toldSaver.TryGetValue(pid, out var d)) toldSaver[pid] = d = new(); send = d.GetValueOrDefault(c) != level + 1; d[c] = level + 1; }
            if (send) c.Send(msg);
        });
    }

    /* ---------- saved per account ---------- */
    static Dictionary<string, InstanceSettings>? saved;
    static readonly HashSet<uint> applied = new();
    static string SavedPath => Paths.File("instances.json");
    static Dictionary<string, InstanceSettings> Saved() {
        if (saved != null) return saved;
        try { saved = JsonSerializer.Deserialize<Dictionary<string, InstanceSettings>>(File.ReadAllText(SavedPath)); } catch { }
        return saved ??= new();
    }
    static void Remember(uint pid, Action<InstanceSettings> change) {
        if (Procs.IsWebClient(pid)) return; // the WebClient has its own settings (WebClient tab): an account's Roblox ones stay as they are
        var user = AccountOf(pid);
        if (user == 0) return;
        lock (mu) {
            var all = Saved();
            if (!all.TryGetValue(user.ToString(), out var s)) all[user.ToString()] = s = new InstanceSettings();
            change(s);
            applied.Add(pid); // it already has them
            try { File.WriteAllText(SavedPath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true })); } catch { }
        }
    }

    /// a Roblox that just opened gets its account's saved settings (once its account is known)
    static void WatchInstances() {
        using var _perf = Perf.Of("saved settings");
        var starts = Procs.Starts();
        List<uint> todo; List<uint> on3d;
        lock (mu) {
            foreach (var pid in applied.Where(p => !starts.ContainsKey(p)).ToList()) { applied.Remove(pid); no3d.Remove(pid); told3d.Remove(pid); saver.Remove(pid); toldSaver.Remove(pid); }
            todo = starts.Keys.Where(p => !applied.Contains(p)).ToList();
            on3d = no3d.ToList();
        }
        foreach (var pid in todo) {
            if (Procs.IsWebClient(pid)) { lock (mu) applied.Add(pid); continue; } // gets the WebClient tab's helpers instead
            var user = Accounts.UserFor(pid, starts[pid]);
            if (user == 0) continue; // not known yet (Roblox writes it to its log shortly)
            InstanceSettings? s;
            lock (mu) { applied.Add(pid); Saved().TryGetValue(user.ToString(), out s); }
            if (s == null) continue;
            bool isHl; lock (mu) { isHl = Headless().TryGetValue(pid, out var hp); if (hp != null) hp.Speed = ""; } // headless: its headless limits go on (next tick)
            if (!isHl && s.HasLimits)
                try { Limit(s.Request(pid), remember: false); } catch { }
            if (s.Every > 0 || s.CpuClean) {
                lock (mu) autoClear[pid] = new AutoClearSet { Every = s.Every, Target = s.Target, Cpu = s.CpuClean };
                if (s.CpuClean) Procs.Os.SetCpuClean(pid, true);
            }
            if (s.No3D) { lock (mu) no3d.Add(pid); on3d.Add(pid); }
            if (s.RamSaver > 0) lock (mu) saver[pid] = s.RamSaver;
        }
        foreach (var pid in on3d.Distinct()) Tell3D(pid, true);
        List<(uint, int)> savers; lock (mu) savers = saver.Select(kv => (kv.Key, kv.Value)).ToList();
        foreach (var (pid, lv) in savers) TellSaver(pid, lv);
    }

    /* ---------- headless (Windows): its window hidden, nothing drawn, low power ---------- */
    sealed class HeadlessProc { public DateTime Since, Trimmed; public long User; public bool LowPower; public List<long> Hidden = new(); public readonly HashSet<IConn> Told = new(); public string Speed = ""; public LimitRequest? Before; public readonly Dictionary<IConn, int> FxSent = new(); public bool? Savers; public bool LowPrio; public long Rerun = -200_000; }

    /// Headless game speed (Game settings), a hard CPU cap from Windows (no bridge):
    ///   full:    no cap, physics and scripts at their normal speed (only drawing stops)
    ///   light:   about half a CPU core: the game runs, slower
    ///   minimal: about a tenth of a core: stays in the server, barely updating (can lose connection in heavy games)
    public static string HeadlessSpeed { get => Data.Options.Str("headlessSpeed", "full"); set { Data.Options["headlessSpeed"] = value; Data.Save(); lock (mu) foreach (var p in Headless().Values) p.Speed = ""; } }
    static int SpeedCap(string speed) {
        double coreShare = speed switch { "light" => 50, "minimal" => 10, _ => 0 };
        if (coreShare == 0) return 0;
        return Math.Max(1, (int)Math.Round(coreShare / Environment.ProcessorCount)); // % of the whole PC
    }
    sealed class SavedHeadless { [JsonPropertyName("started")] public long Started { get; set; } [JsonPropertyName("user")] public long User { get; set; } [JsonPropertyName("hidden")] public List<long> Hidden { get; set; } = new(); }
    static Dictionary<uint, HeadlessProc>? headless;
    static string HeadlessPath => Paths.File("headless.json");
    static Dictionary<uint, HeadlessProc> Headless() {
        if (headless != null) return headless;
        headless = new();
        try {
            var s = JsonSerializer.Deserialize<Dictionary<string, SavedHeadless>>(File.ReadAllText(HeadlessPath)) ?? new();
            var starts = Procs.Starts();
            foreach (var (k, v) in s)
                if (uint.TryParse(k, out var pid) && starts.TryGetValue(pid, out var st) && (v.Started == 0 || Math.Abs(st - v.Started) < 2000))
                    headless[pid] = new HeadlessProc { Since = DateTime.UtcNow.AddMinutes(-1), User = v.User, Hidden = v.Hidden, Trimmed = DateTime.UtcNow };
        } catch { }
        return headless;
    }
    static void SaveHeadless() {
        var starts = Procs.Starts();
        var o = Headless().ToDictionary(kv => kv.Key.ToString(), kv => new SavedHeadless { Started = starts.GetValueOrDefault(kv.Key), User = kv.Value.User, Hidden = kv.Value.Hidden });
        try { File.WriteAllText(HeadlessPath, JsonSerializer.Serialize(o)); } catch { }
    }
    static InstanceSettings? SavedFor(long user) { if (user == 0) return null; lock (mu) return Saved().GetValueOrDefault(user.ToString()); }
    static LimitRequest? HeadlessLimits(uint pid, long user) { var h = SavedFor(user)?.Headless; return h != null && h.HasLimits ? h.Request(pid) : null; }
    static LimitRequest? ShowingLimits(uint pid, long user) { var s = SavedFor(user != 0 ? user : AccountOf(pid)); return s == null ? null : s.HasLimits ? s.Request(pid) : new LimitRequest { Pid = pid, Mode = "smooth", Priority = "normal" }; }
    /// (a WebClient started headless counts too, until its window is shown: it was missing from Instances)
    public static bool IsHeadless(uint pid) { if (WebClient.IsHidden(pid)) return true; lock (mu) return Headless().ContainsKey(pid); }

    /// headless works on Windows only for now (hiding and minimising Roblox's window the Windows way)
    public static bool HeadlessSupported => OperatingSystem.IsWindows();
    public static void SetHeadless(uint pid, bool on) {
        if (on && !HeadlessSupported) throw new Exception("Headless is only on Windows for now");
        if (Silent.On) Silent.Shown(pid, !on); // headless launching on: shown = being viewed (left alone)
        if (!Procs.IsRoblox(pid)) throw new Exception("that isn't a Roblox process");
        if (WebClient.Show(pid, !on)) { ForgetList(); return; } // a WebClient started headless: only its window is shown / hidden
        HeadlessProc? p;
        lock (mu) {
            Headless().TryGetValue(pid, out p);
            if (on && p == null) Headless()[pid] = new HeadlessProc { Since = DateTime.UtcNow, Before = limits.TryGetValue(pid, out var lim) ? lim.req : null };
            if (!on) Headless().Remove(pid);
            if ((p == null) == on) SaveHeadless(); // (only when it changed)
        }
        ForgetList();
        if (on) return;
        if (OperatingSystem.IsWindows()) Win32.RevealAllOf(pid);
        if (p != null) Win32.Show(p.Hidden.Select(h => (IntPtr)h));
        Win32.Show(Win32.GameWindowsOf(pid));
        Procs.Os.SetLowPower(pid, false);
        // the CPU cap headless set goes; a limit it had before comes back
        if (p != null && p.Speed != "") try { Limit(ShowingLimits(pid, p.User) ?? p.Before ?? new LimitRequest { Pid = pid, Mode = "smooth", Priority = "normal" }, remember: false); } catch { }
        // (a Roblox made headless by an older version through the bridge gets its graphics back)
        var user = p?.User is > 0 ? p.User : AccountOf(pid);
        if (user != 0) TellHeadless(p ?? new HeadlessProc(), user, false);
        // its normal graphics back (Headless settings), and Windows' power savers off
        if (user != 0) { var off = HeadlessFx.Message(false); Hub.Instance.EachLocal(user, c => c.Send(off)); }
        if (OperatingSystem.IsWindows() && p?.Savers != null) WinProcs.Savers(pid, false, false);
    }
    static void TellHeadless(HeadlessProc p, long user, bool on) {
        var msg = on ? "{\"type\":\"headless\",\"on\":true}" : "{\"type\":\"headless\",\"on\":false}";
        Hub.Instance.EachLocal(user, c => {
            bool done; lock (mu) done = on && !p.Told.Add(c);
            if (!done) c.Send(msg);
        });
    }
    static readonly Version MinFxBridge = new(1, 38);
    static long lastRerun = -10_000;
    static void TickHeadless() {
        using var _perf = Perf.Of("headless tick");
        List<(uint pid, HeadlessProc p, long started)> jobs;
        var starts = Procs.Starts();
        lock (mu) {
            var all = Headless(); int before = all.Count;
            foreach (var pid in all.Keys.Where(k => !starts.ContainsKey(k)).ToList()) all.Remove(pid);
            if (all.Count != before) SaveHeadless();
            jobs = all.Select(kv => (kv.Key, kv.Value, starts[kv.Key])).ToList();
        }
        foreach (var (pid, p, started) in jobs) {
            var hidden = OperatingSystem.IsWindows() ? Win32.MinimiseHide(pid) : new();
            bool changed = false, first, trim; long user;
            lock (mu) {
                foreach (var h in hidden) if (!p.Hidden.Contains((long)h)) { p.Hidden.Add((long)h); changed = true; }
                first = !p.LowPower; p.LowPower = true;
                // RAM clean-up: once, 20 seconds in (what drawing used goes), then only while the PC is short of RAM and at most
                // once a minute. (Every 30 seconds whatever the RAM made each Roblox take its memory straight back, over and
                // over: CPU spent for nothing, and a stutter each time on a weak PC)
                bool due = p.Trimmed == default ? DateTime.UtcNow - p.Since > TimeSpan.FromSeconds(20)
                         : DateTime.UtcNow - p.Trimmed > TimeSpan.FromSeconds(60) && OperatingSystem.IsWindows() && WinProcs.RamLoad() >= 80;
                trim = due; if (trim) p.Trimmed = DateTime.UtcNow;
                if (p.User == 0) { p.User = Accounts.UserFor(pid, started); changed |= p.User != 0; }
                user = p.User;
                if (changed) SaveHeadless();
            }
            if (first) Procs.Os.SetLowPower(pid, true);
            // Windows' own power savers (Headless settings), set again if the setting changes
            if (OperatingSystem.IsWindows() && (p.Savers != HeadlessFx.WinSavers || p.LowPrio != HeadlessFx.LowPriority)) { p.Savers = HeadlessFx.WinSavers; p.LowPrio = HeadlessFx.LowPriority; WinProcs.Savers(pid, p.Savers == true, p.LowPrio); }
            // the Headless graphics, to each bridge in it (again when the settings change or the bridge reconnects)
            if (user != 0) {
                int ver = HeadlessFx.Version; string? msg = null;
                Hub.Instance.EachLocal(user, c => {
                    // a bridge from before Headless settings (started before the update): it's run again, newest version,
                    // and the new one (a new connection) gets the settings. At most every 2 minutes per Roblox
                    if (!Version.TryParse(Hub.Instance.BridgeOf(c), out var bv) || bv < MinFxBridge) {
                        // (one Roblox every 4 seconds: all of them reloading at once, right as Rhyolite starts, was a CPU spike)
                        bool again; lock (mu) { again = Environment.TickCount64 - p.Rerun > 120_000 && Environment.TickCount64 - lastRerun > 4000; if (again) p.Rerun = lastRerun = Environment.TickCount64; }
                        if (again) c.Send(new System.Text.Json.Nodes.JsonObject { ["type"] = "exec", ["tag"] = "rhy-bg-update", ["source"] = UI.MainWindow.BridgeLine.Replace("RemoteBridge.lua\")", "RemoteBridge.lua?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "\")") }.ToJsonString());
                        return;
                    }
                    bool send; lock (mu) { send = p.FxSent.GetValueOrDefault(c) != ver; p.FxSent[c] = ver; }
                    if (send) c.Send(msg ??= HeadlessFx.Message(true));
                });
            }
            if (trim && OperatingSystem.IsWindows()) try { Procs.Os.Trim(pid, 0, 0); } catch { }
            // the game speed: a hard CPU cap from Windows, set again whenever the setting changes
            // its headless limits (kept apart from the showing ones), with the game speed's CPU cap when they set no CPU
            var speed = HeadlessSpeed + "|" + user;
            if (p.Speed != speed) {
                p.Speed = speed;
                try {
                    var req = HeadlessLimits(pid, user) ?? new LimitRequest { Pid = pid, Mode = "smooth", Priority = "normal" };
                    var cap = OperatingSystem.IsWindows() ? SpeedCap(HeadlessSpeed) : 0;
                    if (req.Cpu == 0 && cap > 0) { req.Cpu = cap; req.Mode = "strict"; }
                    Limit(req, remember: false);
                } catch { }
            }
            // (no bridge needed: the minimised window is what stops the drawing)
        }
    }
}
