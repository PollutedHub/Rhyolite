using System.Text.Json.Nodes;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// One phone's view of the app: which page it's on, what's been typed, the actions on screen.
public sealed class RemoteCtx {
    public readonly Dictionary<string, Action<JsonNode?>> Acts = new();
    public readonly Dictionary<string, string> Draft = new();   // text typed on the phone, small page states
    public string Page = "instances";
    public bool Unlocked;
    public Action<string> Toast = _ => { };
    public Action<string> Copy = _ => { };
    public Action<string> OpenUrl = _ => { };
    /// a list to pick from on the phone (title, options) -> the index picked
    public Action<string, string, List<string>, Action<int>> Ask = (_, _, _, _) => { };
    /// the same, with what to do when it's closed without picking
    public Action<string, string, List<string>, Action<int>, Action?> AskOr = (_, _, _, _, _) => { };
    public Action Dirty = () => { };
    public string A(string key, Action<JsonNode?> f) { Acts[key] = f; return key; }
    public string A(string key, Action f) { Acts[key] = _ => f(); return key; }
    public string D(string key, string def = "") => Draft.TryGetValue(key, out var v) ? v : def;
    public void Go(string page) { Page = page; Dirty(); }
    public void Confirm(string title, string sub, string yes, Action go) => Ask(title, sub, new() { yes, "Cancel" }, i => { if (i == 0) go(); });
}

public static class RemotePages {
    static MainWindow W => MainWindow.I!;
    static State S => W.S;
    /// what's running (refreshed off the window's thread by Remote)
    public static volatile List<Proc> Procs = new();
    public static readonly HashSet<long> Starting = new();

    public static JsonObject Build(RemoteCtx c) {
        c.Acts.Clear();
        try {
            var p = c.Page;
            if (p.StartsWith("limits:") && uint.TryParse(p[7..], out var pid)) return Limits(c, pid);
            return p switch {
                "accounts" => Accounts(c),
                "accountSettings" => AccountSettingsPage(c),
                "install" => Install(c),
                "options" => Options(c),
                "load" => Load(c),
                "local" => N.Col(0),
                _ => Instances(c),
            };
        } catch (Exception e) { return N.Col(8, N.Txt("This page couldn't be built: " + e.Message, 13, .6, wrap: true)); }
    }

    static string Name(Proc p) => U.Clean(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox " + p.Pid);
    static string Name(SavedAccount a) => U.Clean(a.Display != "" ? a.Display : a.Name);
    static JsonObject Title(string t, params JsonNode?[] right) {
        var kids = new List<JsonNode?> { N.Txt(t, 18, bold: true), N.Space() }; kids.AddRange(right);
        return N.Row(8, kids.ToArray()).M(0, 0, 0, 10);
    }
    static JsonObject Back(RemoteCtx c, string to, string title) =>
        N.Row(10, N.Btn("Back", c.A("back:" + to, () => c.Go(to)), h: 30, icon: "chevron-left"), N.Txt(title, 18, bold: true).Fl()).M(0, 0, 0, 10);
    static void Bg(Action work, RemoteCtx c, string? ok = null) => Task.Run(() => {
        try { work(); if (ok != null) c.Toast(ok); } catch (Exception e) { c.Toast(e.Message); }
        c.Dirty();
    });

    /* ===================== Instances ===================== */
    static JsonObject Instances(RemoteCtx c) {
        var list = Procs.Where(p => p.HasWindow || p.Headless).ToList();
        var cols = c.D("cols", "1");
        var head = Title("Instances", N.Txt(list.Count == 1 ? "1 open" : list.Count + " open", 12, .5),
            N.Seg([("1", "1 per row"), ("2", "2 per row")], cols, c.A("cols", v => { c.Draft["cols"] = v.Str(); c.Dirty(); })));
        if (list.Count == 0)
            return N.Col(0, head, N.Box(N.Txt("No Roblox windows open. Launch accounts from Accounts and each one shows up here.", 13, .5, wrap: true), "Main", "Out", 12, 16));
        var note = ScreenMirror.MacPermissionNote();
        var tiles = list.Select(p => (JsonNode?)Tile(c, p, list.Count)).ToList();
        return N.Col(0, head, note != "" ? N.Txt(note, 12, fg: "#ffb347", wrap: true).M(0, 0, 0, 8) : null, N.Grid(150, 10, tiles, cols == "2" ? 2 : 1));
    }

    static JsonObject Tile(RemoteCtx c, Proc p, int count) {
        var pid = p.Pid;
        var status = p.Headless ? "Headless" : p.Focused ? "Active" : "Idle";
        var sub = string.Join(" · ", new[] { p.Name != "" ? "@" + U.Clean(p.Name) : "", U.Clean(p.Game) }.Where(x => x != ""));
        var head = N.Row(8, N.Av(p.UserId, 30, 15), N.Col(1, N.Txt(p.Display != "" || p.Name != "" ? Name(p) : "Finding account…", 13, bold: true), N.Txt(sub != "" ? sub : "Roblox", 11, .5)).Fl(),
            N.Chip(status, p.Focused ? "Acc" : "Font", "Bg", p.Focused ? "Acc" : "Out"));
        var stats = string.Join(" · ", new[] { p.Fps > 0 ? p.Fps + " FPS" : "", $"{p.Cpu:0.0}% CPU", OperatingSystem.IsWindows() ? Launched.FmtGpu(p.Gpu) + " GPU" : "" }.Where(x => x != ""));
        JsonObject pic = p.Headless
            ? N.Box(N.Col(8, N.Txt("Headless (hidden)", 13, .6).Center(), N.Btn("Show it", c.A("show:" + pid, () => Bg(() => Manager.SetHeadless(pid, false), c, "Showing its window again")))), "Bg", "Out", 8, 16)
            : N.Live(pid);
        var muted = Mute.IsMuted(pid);
        var tools = N.Row(6,
            N.IcBtn(muted ? "volume-x" : "volume-2", c.A("mute:" + pid, () => Bg(() => Mute.Toggle(pid, p.UserId), c)), on: muted),
            N.IcBtn("memory-stick", c.A("limits:" + pid, () => c.Go("limits:" + pid))),
            S.F("headless") && Manager.HeadlessSupported ? N.IcBtn(p.Headless ? "eye-off" : "eye", c.A("headless:" + pid, () => Bg(() => Manager.SetHeadless(pid, !p.Headless), c, p.Headless ? "Showing its window again" : "Headless: hidden and not drawing")), on: p.Headless) : null,
            N.Space(),
            N.IcBtn("power", c.A("kill:" + pid, () => c.Confirm("End " + Name(p) + "?", "Closes this Roblox on the PC", "End it", () => Bg(() => Manager.Kill(pid), c, "Ended Roblox (PID " + pid + ")"))), risky: true));
        return N.Box(N.Col(8, head, pic, N.Txt(stats, 11, .8), N.Txt(Launched.FmtRam(p.Ram) + " · up " + Launched.FmtUp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - p.Started), 11, .6), tools),
            "Main", p.Focused ? "Acc" : "Out", 12, 8);
    }

    /* ===================== Limits for one Roblox ===================== */
    static JsonObject Limits(RemoteCtx c, uint pid) {
        var p = Procs.FirstOrDefault(q => q.Pid == pid);
        if (p == null) { c.Page = "instances"; return Instances(c); }
        var col = new List<JsonNode?> { Back(c, "instances", "Limits · " + Name(p)) };

        // live FPS cap through the bridge
        int[] STEPS = [0, 5, 10, 15, 20, 30, 45, 60, 75, 90, 120, 144, 165, 240];
        int cap = int.TryParse(c.D("fps:" + pid, "0"), out var fc) ? fc : 0;
        var fpsBox = new List<JsonNode?> { N.Txt("FPS cap", 13, bold: true),
            N.Sl(Math.Max(0, Array.IndexOf(STEPS, cap)), 0, STEPS.Length - 1, 1, c.A("fps:" + pid, v => {
                int fps = STEPS[(int)Math.Clamp(v.Num(), 0, STEPS.Length - 1)]; c.Draft["fps:" + pid] = fps.ToString();
                if (p.UserId == 0 || Hub.Instance.SendToUser(p.UserId, System.Text.Json.JsonSerializer.Serialize(new { type = "fpscap", fps })) == 0) c.Toast("Run the bridge in that Roblox to cap its FPS");
                else c.Toast(fps == 0 ? "FPS cap off" : "Capped at " + fps + " FPS");
            }), STEPS.Select(v => v == 0 ? "No cap" : v + " FPS")) };
        if (!Manager.HasBridge(pid)) fpsBox.Add(N.Txt("Needs the bridge in that Roblox", 11, .55)); else if (p.Fps > 0) fpsBox.Add(N.Txt("Now " + p.Fps + " FPS", 11, .55));
        col.Add(N.Box(N.Col(10, fpsBox), "Main", "Out", 12, 12));

        // auto clear, CPU cleaner, 3D off
        int every = p.AutoEvery, target = p.AutoTarget; bool cpu = p.CpuClean;
        void SaveAuto(int e, int t, bool cl, string? msg) => Bg(() => Manager.SetAutoClear(pid, e, t, cl), c, msg);
        var auto = new List<JsonNode?>();
        if (S.F("ramLimit")) {
            int[] EVERY = [0, 5, 10, 15, 30, 45, 60, 90, 120, 180, 300, 600];
            string EveryText(int v) => v == 0 ? "Off" : v >= 60 ? (v / 60.0).ToString("0.#") + " min" : v + " s";
            auto.Add(N.Txt("Auto clear RAM", 12, .85, true));
            auto.Add(N.Txt("Every", 12));
            auto.Add(N.Sl(Math.Max(0, Array.IndexOf(EVERY, every)), 0, EVERY.Length - 1, 1, c.A("every:" + pid, v => { var e = EVERY[(int)v.Num()]; SaveAuto(e, target, cpu, e > 0 ? "Clearing this Roblox's RAM every " + EveryText(e) : "Auto clear off"); }), EVERY.Select(EveryText)));
            auto.Add(N.Txt("Clear to", 12));
            auto.Add(N.Sl(target, 0, 4000, 50, c.A("target:" + pid, v => SaveAuto(every, (int)v.Num(), cpu, null))));
            if (p.AutoNote != "") auto.Add(N.Txt(p.AutoNote, 11, .55, wrap: true));
            auto.Add(N.Btn("Clear RAM now", c.A("trim:" + pid, () => Task.Run(() => {
                try { var r = Manager.Trim(pid); c.Toast($"Cleared {Launched.FmtRam(r.before > r.after ? r.before - r.after : 0)} ({Launched.FmtRam(r.before)} → {Launched.FmtRam(r.after)})"); } catch (Exception e) { c.Toast(e.Message); }
                c.Dirty();
            })), h: 30));
            auto.Add(N.Line());
        }
        auto.Add(N.Sw("CPU cleaner", p.Headless ? "Headless already runs it at the lowest CPU" : "Power-saving, lower priority", cpu, c.A("cpuclean:" + pid, () => SaveAuto(every, target, !cpu, !cpu ? "CPU cleaner on" : "CPU cleaner off")), p.Headless));
        auto.Add(N.Line());
        auto.Add(N.Sw("Turn off 3D rendering", p.Bridge || p.Headless ? "Black screen, saves GPU" : "Needs the bridge in that Roblox", p.No3D, c.A("no3d:" + pid, () => Task.Run(() => {
            try { var bridge = Manager.SetNo3D(pid, !p.No3D); c.Toast(!p.No3D ? (bridge ? "3D rendering off" : "Saved: turns off when the bridge runs in that Roblox") : "3D rendering on"); } catch (Exception e) { c.Toast(e.Message); }
            c.Dirty();
        }))));
        col.Add(N.Box(N.Col(8, auto), "Bg", "Out", 12, 10));

        // the limiter
        var st = new LimitRequest { Pid = pid, Ram = p.RamLimit, Cpu = p.CpuLimit, Mode = p.CpuMode == "" ? "auto" : p.CpuMode, Cores = p.Cores, Priority = p.Priority == "" ? "normal" : p.Priority };
        void Apply(Action<LimitRequest> change, string msg) {
            var r = new LimitRequest { Pid = st.Pid, Ram = st.Ram, Cpu = st.Cpu, Mode = st.Mode, Cores = st.Cores.ToArray(), Priority = st.Priority };
            change(r);
            Task.Run(() => { try { var note = Manager.Limit(r); c.Toast(note != "" ? note : msg); } catch (Exception e) { c.Toast(e.Message); } c.Dirty(); });
        }
        var lim = new List<JsonNode?>();
        if (S.F("ramLimit")) {
            lim.Add(N.Row(8, N.Txt("RAM limit", 12, .8).Fl(), N.Txt(st.Ram > 0 ? Launched.FmtRam((ulong)st.Ram << 20) : "None", 12, .8)));
            lim.Add(N.Sl(st.Ram, 0, 8192, 128, c.A("ram:" + pid, v => Apply(r => r.Ram = (int)v.Num(), (int)v.Num() > 0 ? "RAM limit set" : "RAM limit off"))));
        } else if (S.F("ramSaver")) {
            string[] LV = ["Off", "Low", "Lower", "Lowest", "Minimum (3D off)"];
            lim.Add(N.Txt("RAM saver", 12, .8));
            lim.Add(N.Sl(Math.Clamp(p.RamSaver, 0, 4), 0, 4, 1, c.A("saver:" + pid, v => Task.Run(() => {
                var lv = (int)v.Num(); var bridge = Manager.SetRamSaver(pid, lv);
                c.Toast(lv > 0 ? (bridge ? "RAM saver: " + LV[lv] : "Saved: applies when the bridge runs in this Roblox") : "RAM saver off"); c.Dirty();
            })), LV));
        }
        lim.Add(N.Row(8, N.Txt("CPU limit", 12, .8).Fl(), N.Txt(st.Cpu > 0 ? st.Cpu + "%" : "None", 12, .8)));
        lim.Add(N.Sl(st.Cpu, 0, 99, 1, c.A("cpu:" + pid, v => Apply(r => r.Cpu = (int)v.Num(), (int)v.Num() > 0 ? "CPU limit set" : "CPU limit off"))));
        bool mac = S.Features.Str("platform") == "darwin";
        var modes = new List<(string, string)> { ("auto", "Auto") };
        if (S.F("smooth")) modes.Add(("smooth", mac ? "Efficiency" : "Smooth"));
        if (S.F("strict")) modes.Add(("strict", "Strict"));
        lim.Add(N.Txt("LIMIT STYLE", 11, .5, true).M(0, 4, 0, 0));
        lim.Add(N.Seg(modes, st.Mode, c.A("mode:" + pid, v => Apply(r => r.Mode = v.Str(), "Limit style: " + v.Str()))));
        if (S.F("cores")) {
            int cores = p.CoreCount > 0 ? p.CoreCount : 8;
            lim.Add(N.Txt("CORES", 11, .5, true).M(0, 4, 0, 0));
            var opts = new List<(string, string)> { ("all", "All") }; for (int i = 0; i < cores; i++) opts.Add((i.ToString(), i.ToString()));
            var coreSeg = N.Seg(opts, st.Cores.Length == 0 ? "all" : "", c.A("cores:" + pid, v => {
                var s = v.Str();
                if (s == "all") Apply(r => r.Cores = [], "All cores");
                else if (int.TryParse(s, out var ci)) Apply(r => r.Cores = r.Cores.Contains(ci) ? r.Cores.Where(x => x != ci).ToArray() : r.Cores.Append(ci).OrderBy(x => x).ToArray(), "Cores changed");
            }));
            coreSeg["multi"] = new JsonArray(st.Cores.Select(x => (JsonNode)x.ToString()).ToArray());
            lim.Add(coreSeg);
        }
        lim.Add(N.Txt("PRIORITY", 11, .5, true).M(0, 4, 0, 0));
        lim.Add(N.Seg([("idle", "Low"), ("below", "Below"), ("normal", "Normal"), ("above", "Above"), ("high", "High")], st.Priority, c.A("prio:" + pid, v => Apply(r => r.Priority = v.Str(), "Priority: " + v.Str()))));
        lim.Add(N.Btn("Remove limits", c.A("nolimits:" + pid, () => Apply(r => { r.Ram = 0; r.Cpu = 0; r.Mode = "smooth"; r.Cores = []; r.Priority = "normal"; }, "Limits removed")), h: 32));
        col.Add(N.Box(N.Col(8, lim), "Main", "Out", 12, 12));
        return N.Col(10, col);
    }

    /* ===================== Accounts ===================== */
    static JsonObject? LockGate(RemoteCtx c) {
        if (!AccountSettings.Get().LockOn || c.Unlocked) return null;
        return N.Col(12, N.Ic("lock", 30).M(0, 40, 0, 0), N.Txt("Accounts are locked", 16, bold: true).Center(), N.Txt("Enter the password set on the PC", 12, .6).Center(),
            N.Inp(c.D("pin"), "Password", c.A("pin", v => {
                c.Draft["pin"] = v.Str("v");
                if (v.Bool("enter")) TryPin(c);
            }), password: true),
            N.Btn("Unlock", c.A("unlock", () => TryPin(c)), primary: true));
    }
    static void TryPin(RemoteCtx c) {
        var pin = c.D("pin"); c.Draft["pin"] = "";
        if (AccountSettings.Get().CheckPin(pin)) { c.Unlocked = true; c.Dirty(); return; }
        Task.Run(async () => { await Task.Delay(700); c.Toast("Wrong password"); c.Dirty(); });
    }

    static List<(long place, string label)> GameChoices() {
        var map = new List<(long, string)> { (0, "Main menu (no game)") };
        foreach (var g in AccountsPage.Games()) if (map.All(m => m.Item2 != g.name + " · " + g.place)) map.Add((g.place, g.name + " · " + g.place));
        if (Data.All["target"] is JsonObject t && Launch.ParsePlace(t.Str("place")) is var tp and not 0 && map.All(m => m.Item1 != tp)) map.Add((tp, "Launch target · " + tp));
        map.Add((-1, "Other place ID…"));
        return map;
    }

    static JsonObject Accounts(RemoteCtx c) {
        if (LockGate(c) is { } gate) return gate;
        var all = AccountStore.All();
        var group = c.D("group");
        var groups = AccountsPage.Groups();
        if (group != "" && !groups.Contains(group)) group = c.Draft["group"] = "";
        var inGroup = all.Where(a => group == "" || a.Group == group).ToList();
        // running accounts are hidden (they come back when their Roblox closes)
        var runningIds = Procs.Where(p => p.UserId != 0 && (p.HasWindow || p.Headless)).Select(p => p.UserId).ToHashSet();
        var shown = inGroup.Where(a => !runningIds.Contains(a.UserId)).ToList();
        int hiddenRunning = inGroup.Count - shown.Count;

        var choices = GameChoices();
        var cur = choices.Where(x => x.place == AccountsPage.Picked).Select(x => x.label).Take(1).ToList();
        var gameMenu = N.Menu(AccountsPage.CurrentLabel(), "gamepad-2", choices.Select(x => x.label), cur, c.A("game", v => {
            var pick = choices.FirstOrDefault(x => x.label == v.Str()); AccountsPage.SetPicked(pick.place); c.Dirty();
        }));
        var head = Title("Accounts",
            AccountSettings.Get().LockOn ? N.IcBtn("lock", c.A("lock", () => { c.Unlocked = false; c.Dirty(); })) : null,
            N.IcBtn("settings", c.A("acctSettings", () => c.Go("accountSettings"))));
        var col = new List<JsonNode?> { head, gameMenu };
        if (shown.Count > 1) col.Add(N.Btn(group == "" ? "Launch all" : "Launch group", c.A("launchAll", () => LaunchMany(c, shown)), primary: true, icon: "play"));
        if (AccountsPage.Picked == -1)
            col.Add(N.Inp(AccountsPage.CustomPlace, "Place ID or game link", c.A("place", v => AccountsPage.SetCustomPlace(v.Str("v")))));

        // groups
        var segs = new List<(string, string)> { ("", "All") }; segs.AddRange(groups.Select(g => (g, g)));
        var groupRow = new List<JsonNode?> { N.Seg(segs, group, c.A("group", v => { c.Draft["group"] = v.Str(); c.Dirty(); })),
            N.Btn("+ Group", c.A("newGroup", () => { c.Draft["naming"] = c.D("naming") == "1" ? "" : "1"; c.Dirty(); }), h: 28) };
        if (group != "") groupRow.Add(N.Btn("Delete group", c.A("dropGroup", () => c.Confirm("Delete the group " + group + "?", "Its accounts stay, in no group", "Delete", () => { AccountsPage.DropGroup(group); c.Draft["group"] = ""; AccountsPage.Refresh(); c.Dirty(); })), h: 28));
        col.Add(N.Wrap(6, groupRow));
        if (c.D("naming") == "1") {
            void Make() { var n = c.D("groupName").Trim(); if (n == "") return; AccountsPage.AddGroup(n); var mv = c.D("moveAfter"); if (long.TryParse(mv, out var id)) AccountStore.SetGroup(id, n); c.Draft["naming"] = ""; c.Draft["groupName"] = ""; c.Draft["moveAfter"] = ""; AccountsPage.Refresh(); c.Dirty(); }
            col.Add(N.Row(8, N.Inp(c.D("groupName"), "Group name", c.A("groupName", v => { c.Draft["groupName"] = v.Str("v"); if (v.Bool("enter")) Make(); })).Fl(), N.Btn("Create", c.A("makeGroup", Make), primary: true)));
        }

        var cards = shown.Select(a => (JsonNode?)Card(c, a)).ToList();
        cards.Add(AddTile(c, group));
        col.Add(N.Grid(150, 10, cards));
        if (hiddenRunning > 0) col.Add(N.Txt(hiddenRunning == 1 ? "1 account is running, so it's hidden here. It comes back when its Roblox closes." : hiddenRunning + " accounts are running, so they're hidden here. They come back when their Roblox closes.", 12, .55, wrap: true));
        col.Add(N.Txt("Logins are saved encrypted on the PC and only used to sign in to Roblox.", 11, .4, wrap: true));
        return N.Col(10, col);
    }

    static JsonObject Card(RemoteCtx c, SavedAccount a) {
        var id = a.UserId;
        bool running = Procs.Any(p => p.UserId == id);
        var tools = N.Row(6,
            N.IcBtn("info", c.A("info:" + id, () => c.Ask(Name(a), "Added " + a.Added.ToLocalTime().ToString("d MMM yyyy") + (a.Group != "" ? " · " + a.Group : ""),
                new() { "Copy user ID", "Copy username", "Copy profile link" }, i => c.Copy(i == 0 ? id.ToString() : i == 1 ? a.Name : $"https://www.roblox.com/users/{id}/profile")))).Fl(),
            N.IcBtn("user-cog", c.A("move:" + id, () => {
                var opts = new List<string> { "No group" }; opts.AddRange(AccountsPage.Groups()); opts.Add("New group…");
                c.Ask("Move " + Name(a) + " to", "", opts, i => {
                    if (opts[i] == "New group…") { c.Draft["naming"] = "1"; c.Draft["moveAfter"] = id.ToString(); c.Dirty(); return; }
                    AccountStore.SetGroup(id, opts[i] == "No group" ? "" : opts[i]); AccountsPage.Refresh(); c.Dirty();
                });
            })).Fl(),
            N.IcBtn("trash-2", c.A("rm:" + id, () => c.Confirm("Remove " + Name(a) + "?", "Its saved login is deleted from the PC", "Remove", () => { AccountStore.Remove(id); AccountsPage.Refresh(); c.Dirty(); })), risky: true).Fl());
        JsonObject go;
        bool starting; lock (Starting) starting = Starting.Contains(id);
        if (a.Expired) go = N.Btn("Sign in on the PC", null, risky: true, icon: "log-in", disabled: true);
        else if (starting) go = N.Btn("Starting…", null, primary: true, disabled: true);
        else go = N.Btn("Launch", c.A("launch:" + id, () => LaunchOne(c, a)), primary: true, icon: "play");
        var kids = new List<JsonNode?> { N.Av(id, 64, 32).Center(), N.Txt(Name(a), 14, bold: true).Center(), N.Txt("ID " + id, 11, .5).Center() };
        if (a.Expired) kids.Add(N.Chip("Login expired", "Risky", "Bg", "Risky").Center());
        else if (starting && !running) kids.Add(N.Chip("Starting…", "Acc", "Bg", "Acc").Center());
        else if (running) kids.Add(N.Chip("Running", "#3ad46a", "Bg", "Out").Center());
        kids.Add(tools); kids.Add(go);
        return N.Box(N.Col(8, kids), "Main", "Out", 14, 12);
    }

    static JsonObject AddTile(RemoteCtx c, string group) {
        var save = c.A("cookieSave", () => {
            var text = c.D("cookie"); if (text.Trim() == "") return;
            Task.Run(async () => {
                try { var acc = await AccountLauncher.AddCookie(text); if (group != "") AccountStore.SetGroup(acc.UserId, group); c.Draft["cookie"] = ""; c.Toast("Saved " + Name(acc)); AccountsPage.Refresh(); }
                catch (Exception e) { c.Toast(e.Message); }
                c.Dirty();
            });
        });
        return N.Box(N.Col(8, N.Ic("plus", 22, "Font").Center().Op(.6), N.Txt("Add account", 13, .6, true).Center(),
            N.Txt("Signing in opens a browser, so do that on the PC. Or paste a cookie:", 11, .45, wrap: true).Center(),
            N.Inp(c.D("cookie"), ".ROBLOSECURITY cookie", c.A("cookie", v => c.Draft["cookie"] = v.Str("v")), password: true),
            N.Btn("Save", save, h: 30)), "Bg", "Out", 14, 12);
    }

    /// two or more Robloxes installed: asks which (newest first); otherwise goes straight on
    static void PickVersion(RemoteCtx c, string title, Action<string?> go, Action? cancelled = null) {
        Task.Run(() => {
            List<Installer.Installed> players; try { players = Installer.Find().Where(i => i.Kind == "Player").ToList(); } catch { players = new(); }
            string Key(Installer.Installed i) => i.Version != "" ? i.Version : i.Number;
            System.Version Num(Installer.Installed i) => System.Version.TryParse(i.Number, out var v) ? v : new System.Version(0, 0);
            var distinct = players.GroupBy(Key).Select(g => g.First()).OrderByDescending(Num).ToList();
            if (distinct.Count < 2) { go(null); return; }
            var opts = distinct.Select((i, n) => (n == 0 ? "Latest · " : "Old · ") + (i.Source != "Roblox" ? i.Source + " · " : "") + Key(i)).ToList();
            c.AskOr(title, "Pick which Roblox to start", opts, k => go(distinct[k].Exe), cancelled);
        });
    }
    static async Task Run(RemoteCtx c, SavedAccount a, string? exe) {
        var (place, job) = AccountsPage.TargetFor(a);
        if (AccountsPage.Picked == -1 && place == 0) { c.Toast("Enter a place ID first"); return; }
        lock (Starting) Starting.Add(a.UserId); c.Dirty(); AccountsPage.Refresh();
        Remote.Notify("Launching Roblox", Name(a) + (AccountsPage.CurrentLabel() is { Length: > 0 } g ? " → " + g : ""));
        try { await AccountLauncher.Start(a, place, job, exe); }
        catch (AccountException e) when (e.Expired) { c.Toast($"{Name(a)}: login expired (E401). Sign in again on the PC"); }
        catch (AccountException e) { c.Toast($"{Name(a)}: {e.Message} ({e.Code})"); }
        catch (Exception e) { c.Toast($"{Name(a)}: {e.Message}"); }
        finally { lock (Starting) Starting.Remove(a.UserId); c.Dirty(); AccountsPage.Refresh(); }
    }
    /// shows "Starting…" straight away (so it's clear the press worked) and ignores more presses until it's done
    static void LaunchOne(RemoteCtx c, SavedAccount a) {
        lock (Starting) { if (!Starting.Add(a.UserId)) { c.Toast(Name(a) + " is already starting"); return; } }
        c.Toast("Starting Roblox as " + Name(a) + "…"); c.Dirty(); AccountsPage.Refresh();
        void Undo() { lock (Starting) Starting.Remove(a.UserId); c.Dirty(); AccountsPage.Refresh(); }
        PickVersion(c, "Launch " + Name(a), exe => { lock (Starting) Starting.Remove(a.UserId); _ = Run(c, a, exe); }, Undo);
    }
    static void LaunchMany(RemoteCtx c, List<SavedAccount> list) {
        List<SavedAccount> todo; lock (Starting) todo = list.Where(a => !a.Expired && !Starting.Contains(a.UserId)).ToList();
        if (todo.Count == 0) { c.Toast(list.Count > 0 ? "Those accounts need signing in again" : "No accounts to start"); return; }
        lock (Starting) foreach (var a in todo) Starting.Add(a.UserId);
        c.Toast($"Starting {todo.Count} account{(todo.Count == 1 ? "" : "s")}…"); c.Dirty(); AccountsPage.Refresh();
        void Undo() { lock (Starting) foreach (var a in todo) Starting.Remove(a.UserId); c.Dirty(); AccountsPage.Refresh(); }
        PickVersion(c, $"Launch {todo.Count} account{(todo.Count == 1 ? "" : "s")}", exe => {
            // each stays "Starting…" until its turn has gone
            Task.Run(async () => { foreach (var a in todo) { lock (Starting) Starting.Remove(a.UserId); await Run(c, a, exe); if (a != todo[^1]) await Task.Delay((int)(AccountSettings.Get().LaunchDelay * 1000)); } });
        }, Undo);
    }

    /* ===================== Account settings ===================== */
    static JsonObject Card(params JsonNode?[] rows) {
        var list = new List<JsonNode?>(); bool first = true;
        foreach (var r in rows) { if (r == null) continue; if (!first) list.Add(N.Line().M(0, 8, 0, 8)); list.Add(r); first = false; }
        return N.Box(N.Col(0, list), "Main", "Out", 12, 14);
    }
    static JsonObject SetRow(string title, string sub, JsonNode? input) {
        var t = sub != "" ? N.Col(1, N.Txt(title, 13), N.Txt(sub, 11, .5, wrap: true)) : N.Txt(title, 13);
        return input == null ? t : N.Row(12, t.Fl(), input);
    }

    static JsonObject AccountSettingsPage(RemoteCtx c) {
        if (LockGate(c) is { } gate) return gate;
        var s = AccountSettings.Get();
        void Save() { AccountSettings.Save(); c.Dirty(); }
        var col = new List<JsonNode?> { Back(c, "accounts", "Account settings") };

        col.Add(N.Head("Launching"));
        var rows = new List<JsonNode?> {
            SetRow("Delay between launches", "How long to wait after starting an account before the next one, when starting several (seconds)", N.Num(s.LaunchDelay, 0, 120, c.A("delay", v => { s.LaunchDelay = v.Num(); Save(); }))),
            N.Sw("Multi Roblox", "Lets Roblox open more than once, so accounts can run at the same time (also with Roblox already open).", s.Multi, c.A("multi", () => { s.Multi = !s.Multi; Save(); Task.Run(AccountLauncher.AllowMultiple); })),
        };
        rows.Add(N.Sw("Recover Roblox", OperatingSystem.IsWindows()
            ? "If Roblox is disconnected or kicked (lost connection, Error Code 277, 264, 273...), crashes, or stops responding: gets it back into the same game — through the bridge in that Roblox if it's still there, closing and starting it again otherwise. On by default"
            : "If Roblox is disconnected or kicked (lost connection, Error Code 277, 264, 273...): gets it back into the same game — through the bridge in that Roblox if it's still there, closing and starting it again otherwise. On by default",
            s.Recover, c.A("recover", () => { s.Recover = !s.Recover; Save(); })));
        if (s.Recover && OperatingSystem.IsWindows()) rows.Add(SetRow("Not responding for (seconds)", "How long before a frozen Roblox is closed and relaunched", N.Num(s.RecoverAfter, 10, 600, c.A("recoverAfter", v => { s.RecoverAfter = (int)v.Num(); Save(); }))));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            rows.Add(N.Sw("Unlock window size", OperatingSystem.IsMacOS() ? "Drag Roblox's window as small as you like. Needs Rhyolite allowed in Accessibility on the Mac" : "Drag Roblox's window as small as you like: Roblox's own minimum size no longer stops it",
                s.UnlockSize, c.A("unlockSize", () => { s.UnlockSize = !s.UnlockSize; Save(); })));
        col.Add(Card(rows.ToArray()));

        col.Add(N.Head("Roblox quality"));
        var q = Launch.Load();
        void SaveQ() { var cp = q.Copy(); Task.Run(() => Launch.Save(cp)); c.Toast("Saved. Applies the next time Roblox starts."); c.Dirty(); }
        col.Add(Card(
            SetRow("Graphics quality", "1 to 21. 0 leaves it to Roblox", N.Num(q.Quality, 0, 21, c.A("q.quality", v => { q.Quality = (int)v.Num(); SaveQ(); }))),
            N.Col(6, N.Txt("Texture quality", 13), N.Seg([("0", "Normal"), ("1", "Lowest"), ("2", "Low"), ("3", "Medium"), ("4", "High")], q.Textures.ToString(), c.A("q.tex", v => { q.Textures = int.Parse(v.Str()); SaveQ(); }))),
            SetRow("FPS cap", "0 leaves it to Roblox", N.Num(q.Fps, 0, 1000, c.A("q.fps", v => { q.Fps = (int)v.Num(); SaveQ(); }))),
            N.Sw("Remove grass", "Less to draw: good for running many accounts", q.NoGrass, c.A("q.grass", () => { q.NoGrass = !q.NoGrass; SaveQ(); })),
            N.Sw("Low mesh detail", "", q.LowMesh, c.A("q.mesh", () => { q.LowMesh = !q.LowMesh; SaveQ(); }))));

        col.Add(N.Head("Password protection"));
        col.Add(Security(c, s));

        col.Add(N.Head("Cookies"));
        var cr = new List<JsonNode?> { N.Sw("Auto cookie refresh", "Gets each saved account a new login now and then, so it doesn't run out", s.AutoRefresh, c.A("autoRefresh", () => { s.AutoRefresh = !s.AutoRefresh; Save(); })) };
        if (s.AutoRefresh) cr.Add(SetRow("Refresh every (hours)", "", N.Num(s.RefreshHours, 1, 720, c.A("refreshHours", v => { s.RefreshHours = (int)v.Num(); Save(); }))));
        col.Add(Card(cr.ToArray()));

        col.Add(N.Head("Backup"));
        var bk = new List<JsonNode?> { N.Sw("Auto backup", "Keeps a copy of the saved accounts, in case logins stop saving. Only the newest 3 copies are kept.", s.AutoBackup, c.A("autoBackup", () => { s.AutoBackup = !s.AutoBackup; Save(); })) };
        if (s.AutoBackup) bk.Add(N.Seg([("timer", "Every 10 minutes"), ("change", "Every time something changes")], s.BackupMode, c.A("backupMode", v => { s.BackupMode = v.Str(); Save(); })));
        var backups = AccountServices.Backups(); var last = backups.FirstOrDefault();
        bk.Add(N.Txt(last == null ? "No backups yet" : "Latest backup: " + last.LastWriteTime.ToString("d MMM, HH:mm") + " · " + backups.Count + " kept", 11, .5));
        bk.Add(N.Wrap(8, N.Btn("Back up now", c.A("backupNow", () => { c.Toast(AccountServices.Backup() ? "Backed up" : "Nothing new to back up"); c.Dirty(); }), primary: true, h: 32, icon: "save"),
            N.Btn("Restore…", c.A("restore", () => {
                var list = AccountServices.Backups(); if (list.Count == 0) { c.Toast("No backups yet"); return; }
                c.Ask("Restore a backup", "Replaces the saved accounts", list.Select(f => f.LastWriteTime.ToString("d MMM yyyy, HH:mm:ss")).ToList(), i =>
                    c.Confirm("Replace the saved accounts?", "With the backup from " + list[i].LastWriteTime.ToString("d MMM, HH:mm"), "Restore", () => { c.Toast(AccountServices.Restore(list[i]) ? "Restored" : "Couldn't restore"); AccountsPage.Refresh(); c.Dirty(); }));
            }), h: 32, icon: "rotate-ccw")));
        col.Add(N.Box(N.Col(10, bk), "Main", "Out", 12, 14));

        col.Add(N.Head("Import and export"));
        col.Add(N.Box(N.Txt("Exporting and importing use files, so they're on the PC: Accounts > settings > Import and export.", 11, .55, wrap: true), "Main", "Out", 12, 14));
        return N.Col(8, col);
    }

    static JsonObject Security(RemoteCtx c, AccountSettings s) {
        var col = new List<JsonNode?>();
        JsonObject Pin(string key, string hint) => N.Inp(c.D(key), hint, c.A(key, v => c.Draft[key] = v.Str("v")), password: true);
        if (!s.LockOn) {
            bool up = c.D("settingUp") == "1";
            col.Add(N.Sw("Lock the Accounts tab", "Asks for a password to open it. A PIN of 4 digits, or a longer number.", up, c.A("settingUp", () => { c.Draft["settingUp"] = up ? "" : "1"; c.Dirty(); })));
            if (up) {
                col.Add(Pin("pinA", "New password (4+ digits)")); col.Add(Pin("pinB", "Type it again"));
                col.Add(N.Row(8, N.Btn("Save password", c.A("savePin", () => {
                    var a = c.D("pinA"); var b = c.D("pinB");
                    if (!AccountSettings.ValidPin(a)) { c.Toast("Use digits only, at least 4"); return; }
                    if (a != b) { c.Toast("The two don't match"); return; }
                    s.SetPin(a); c.Draft["settingUp"] = c.Draft["pinA"] = c.Draft["pinB"] = ""; c.Unlocked = true; AccountsPage.Unlocked = true; c.Toast("Password set"); c.Dirty();
                }), primary: true, h: 32), N.Btn("Cancel", c.A("cancelPin", () => { c.Draft["settingUp"] = ""; c.Dirty(); }), h: 32)));
            }
        } else {
            col.Add(SetRow("The Accounts tab is locked with a password", "It's kept on the PC only, scrambled so it can't be read back", null));
            bool changing = c.D("changing") == "1", off = c.D("turningOff") == "1";
            col.Add(N.Wrap(8, N.Btn("Change password", c.A("changePin", () => { c.Draft["changing"] = changing ? "" : "1"; c.Draft["turningOff"] = ""; c.Dirty(); }), h: 32, icon: "key-round"),
                N.Btn("Turn off", c.A("pinOff", () => { c.Draft["turningOff"] = off ? "" : "1"; c.Draft["changing"] = ""; c.Dirty(); }), risky: true, h: 32)));
            if (changing) {
                col.Add(Pin("pinCur", "Current password")); col.Add(Pin("pinN1", "New password (4+ digits)")); col.Add(Pin("pinN2", "New password again"));
                col.Add(N.Btn("Change", c.A("doChange", () => {
                    if (!s.CheckPin(c.D("pinCur"))) { c.Toast("That's not the current password"); return; }
                    if (!AccountSettings.ValidPin(c.D("pinN1"))) { c.Toast("Use digits only, at least 4"); return; }
                    if (c.D("pinN1") != c.D("pinN2")) { c.Toast("The two don't match"); return; }
                    s.SetPin(c.D("pinN1")); c.Draft["changing"] = c.Draft["pinCur"] = c.Draft["pinN1"] = c.Draft["pinN2"] = ""; c.Toast("Password changed"); c.Dirty();
                }), primary: true, h: 32));
            }
            if (off) {
                col.Add(Pin("pinOffPw", "Password"));
                col.Add(N.Btn("Turn the lock off", c.A("doOff", () => {
                    if (!s.CheckPin(c.D("pinOffPw"))) { c.Toast("Wrong password"); return; }
                    s.ClearPin(); c.Draft["turningOff"] = c.Draft["pinOffPw"] = ""; c.Toast("Lock turned off"); c.Dirty();
                }), risky: true, h: 32));
            }
        }
        return N.Box(N.Col(10, col), "Main", "Out", 12, 14);
    }

    /* ===================== Installation ===================== */
    static JsonObject Good(string t) => N.Chip(t, "#3ad46a");
    static JsonObject Warn(string t) => N.Chip(t, "#ffb347");
    static JsonObject ChipOf((string text, string kind) x) => x.kind == "good" ? Good(x.text) : x.kind == "warn" ? Warn(x.text) : N.Chip(x.text);

    static JsonObject Install(RemoteCtx c) {
        Installation.EnsureLoaded();
        var tab = c.D("instTab", "install");
        var head = Title("Installation", N.IcBtn("refresh-cw", c.A("instRefresh", () => { Installation.Reload(); c.Toast("Refreshing…"); })));
        var col = new List<JsonNode?> { head, N.Seg([("install", "Roblox"), ("executors", "Executors")], tab, c.A("instTab", v => { c.Draft["instTab"] = v.Str(); c.Dirty(); })) };
        if (tab == "executors") Executors(c, col); else Installs(c, col);
        return N.Col(8, col);
    }

    static void Installs(RemoteCtx c, List<JsonNode?> p) {
        var versions = Installation.Versions;
        if (versions == null && Installation.Loading) p.Add(N.Txt("Loading versions…", 13, .5));
        if (!Installation.CanInstallHere) p.Add(N.Box(N.Txt("On Linux, Roblox runs through Sober (install it from Flathub). Installed versions and the executors list still show here.", 13, .8, wrap: true), "Main", "Out", 12, 14));
        p.Add(N.Head("Download"));
        if (Installation.CanInstallHere) { p.Add(DownloadCard(c, "Player")); p.Add(DownloadCard(c, "Studio")); }
        p.Add(N.Head("Installed versions"));
        var installed = Installation.InstalledList;
        if (installed.Count == 0) p.Add(N.Txt(Installation.Loading ? "Looking…" : "None found", 13, .5));
        var def = Installer.DefaultExe();
        foreach (var g in installed.GroupBy(i => i.Source)) {
            var rows = new List<JsonNode?> { N.Txt(g.Key.ToUpperInvariant(), 11, .5, true).M(0, 0, 0, 6) };
            bool first = true;
            foreach (var i in g) { if (!first) rows.Add(N.Line().M(0, 6, 0, 6)); first = false; rows.Add(InstalledRow(c, i, def)); }
            p.Add(N.Box(N.Col(0, rows), "Main", "Out", 12, 12));
        }
        p.Add(N.Head("Applications"));
        var apps = Installation.AppList;
        if (apps.Count == 0) p.Add(N.Txt(Installation.Loading ? "Looking…" : "None found", 13, .5));
        else {
            var list = new List<JsonNode?>(); bool first = true;
            foreach (var a in apps) {
                if (!first) list.Add(N.Line().M(0, 6, 0, 6)); first = false;
                var app = a;
                list.Add(N.Row(10, N.Ic(a.Name.Contains("strap", StringComparison.OrdinalIgnoreCase) ? "package" : "gamepad-2", 22),
                    N.Col(1, N.Txt(a.Name, 13, bold: true), N.Txt(string.Join(" · ", new[] { a.Publisher, a.Version }.Where(x => x != "")), 11, .5)).Fl(),
                    a.Uninstall != "" ? N.IcBtn("trash-2", c.A("unapp:" + a.Name, () => c.Confirm("Uninstall " + app.Name + "?", "Its uninstaller opens on the PC", "Uninstall", () => {
                        try { Installer.Uninstall(app); c.Toast(app.Name + "'s uninstaller opened on the PC"); } catch (Exception e) { c.Toast("Couldn't: " + e.Message); }
                    })), risky: true) : null));
            }
            p.Add(N.Box(N.Col(0, list), "Main", "Out", 12, 12));
        }
    }

    static JsonObject InstalledRow(RemoteCtx c, Installer.Installed i, string def) {
        bool isDefault = def != "" && def.Equals(i.Exe, StringComparison.OrdinalIgnoreCase);
        var chips = new List<JsonNode?> { N.Txt(i.Kind == "Studio" ? "Roblox Studio" : "Roblox", 14, bold: true) };
        foreach (var x in Installation.ChipsFor(i.Kind, i.Version, i.Number)) chips.Add(ChipOf(x));
        bool auto = Installer.LinksAuto;
        if (isDefault) chips.Add(N.Chip(auto ? "Opens Roblox links (auto)" : "Opens Roblox links", "Acc"));
        var job = Installation.JobOf(i.Kind);
        if (Installation.Outdated(i) && Installation.CanInstallHere) chips.Add(job != null ? N.Chip("Updating…", "Acc") : N.Btn("Update", c.A("upd:" + i.Folder + i.Kind, () => { Installation.UpdateFrom(i); c.Dirty(); }), primary: true, h: 26, icon: "refresh-cw"));
        var key = i.Folder + i.Kind;
        var more = N.IcBtn("ellipsis-vertical", c.A("more:" + key, () => {
            var items = new List<string>();
            if (OperatingSystem.IsWindows() && i.Kind == "Player" && (!isDefault || auto)) items.Add("Use for Roblox links");
            if (OperatingSystem.IsWindows() && i.Kind == "Player" && isDefault && !auto) items.Add("Pick the version automatically");
            items.Add("Uninstall");
            c.Ask((i.Kind == "Studio" ? "Roblox Studio " : "Roblox ") + (i.Version != "" ? i.Version : i.Number), "", items, k => {
                if (items[k] == "Use for Roblox links") { try { Installer.MakeDefault(i); c.Toast("Roblox links now always open " + i.Version); } catch (Exception e) { c.Toast("Couldn't: " + e.Message); } Installation.Changed(); c.Dirty(); }
                else if (items[k] == "Pick the version automatically") { try { Installer.MakeAuto(); c.Toast("Roblox links now open the current Roblox version"); } catch (Exception e) { c.Toast("Couldn't: " + e.Message); } Installation.Changed(); c.Dirty(); }
                else c.Confirm("Uninstall it?", "Removes this version from the PC", "Uninstall", () => Task.Run(() => {
                    try { c.Toast(Installer.UninstallInstalled(i)); } catch (Exception e) { c.Toast("Couldn't uninstall it (close it first if it's open): " + e.Message); }
                    Installation.Reload(); c.Dirty();
                }));
            });
        }));
        return N.Col(6, N.Wrap(6, chips), N.Txt(i.Version != "" ? i.Version : i.Number, 11, .55).Mono(),
            N.Row(8, N.Btn("Launch", c.A("launchInst:" + key, () => { try { Installer.Launch(i); c.Toast("Starting " + (i.Kind == "Studio" ? "Roblox Studio" : "Roblox")); } catch (Exception e) { c.Toast("Couldn't start it: " + e.Message); } }), primary: true, h: 32, icon: "play").Fl(), more));
    }

    static JsonObject DownloadCard(RemoteCtx c, string kind) {
        bool studio = kind == "Studio";
        var versions = Installation.Versions; var studioLatest = Installation.StudioLatestVersion;
        var opts = new List<(string label, string version)>();
        if (studio) { if (studioLatest != "") opts.Add(("Latest · " + studioLatest, studioLatest)); }
        else if (versions != null) {
            if (versions.Current != "") opts.Add(("Latest · " + versions.Current, versions.Current));
            if (versions.Past != "" && versions.Past != versions.Current) opts.Add(("Previous · " + versions.Past, versions.Past));
            if (versions.Future != "" && versions.Future != versions.Current && versions.Future != versions.Past) opts.Add(("Next · " + versions.Future, versions.Future));
            foreach (var g in Installation.ExploitList.Where(e => Weao.PlatformOf(e) == Installation.ExecPlatform && e.Str("rbxversion").StartsWith("version-")).GroupBy(e => e.Str("rbxversion")))
                if (opts.All(o => o.version != g.Key)) opts.Add((g.Key + " · " + string.Join(", ", g.Take(3).Select(e => e.Str("title"))), g.Key));
        }
        if (!Installation.Chosen.TryGetValue(kind, out var version) || version == "") version = opts.FirstOrDefault().version ?? "";
        Installation.Chosen[kind] = version;
        var verMenu = N.Menu(version == "" ? "Pick a version" : version, null, opts.Select(o => o.label).Append("Type a version…"), opts.Where(o => o.version == version).Select(o => o.label), c.A("ver:" + kind, v => {
            var pick = v.Str();
            if (pick == "Type a version…") { Installation.CustomVersion[kind] = true; c.Dirty(); return; }
            var o = opts.FirstOrDefault(x => x.label == pick); if (o.version != null) Installation.Chosen[kind] = o.version; Installation.CustomVersion[kind] = false; Installation.Changed(); c.Dirty();
        }));
        var info = new List<JsonNode?> { N.Col(1, N.Txt(studio ? "Roblox Studio" : "Roblox", 17, bold: true), N.Txt(studio ? "Build games" : "Play games", 12, .55)), verMenu };
        var chipRow = Installation.ChipsFor(kind, version).Select(x => (JsonNode?)ChipOf(x)).ToList();
        if (chipRow.Count > 0) info.Add(N.Wrap(6, chipRow));
        if (Installation.CustomVersion.GetValueOrDefault(kind))
            info.Add(N.Inp(version, "version-0123456789abcdef", c.A("verText:" + kind, v => { Installation.Chosen[kind] = v.Str("v").Trim(); if (v.Bool("enter")) { Installation.CustomVersion[kind] = false; c.Dirty(); } }), mono: true));
        var drives = Installer.Drives();
        Installation.DriveRoot ??= drives.FirstOrDefault()?.Root;
        var d = drives.FirstOrDefault(x => x.Root == Installation.DriveRoot) ?? drives.FirstOrDefault();
        info.Add(N.Menu(d == null ? "Choose a drive" : Installation.DriveLabel(d), "hard-drive", drives.Select(Installation.DriveLabel), d == null ? Array.Empty<string>() : [Installation.DriveLabel(d)], c.A("drive:" + kind, v => {
            var pick = drives.FirstOrDefault(x => Installation.DriveLabel(x) == v.Str()); if (pick != null) Installation.DriveRoot = pick.Root; c.Dirty();
        })));
        if (Installation.JobOf(kind) is { } job) {
            info.Add(N.Prog(job.pct)); info.Add(N.Txt(job.text, 11, .7));
            info.Add(N.Btn("Cancel", c.A("cancel:" + kind, () => Installation.Cancel(kind)), h: 30));
        } else {
            bool already = Installation.InstalledList.Any(i => i.Kind == kind && i.Version == version);
            info.Add(N.Btn(already ? "Reinstall" : "Install", c.A("install:" + kind, () => { Installation.StartInstall(kind, Installation.Chosen[kind], d); c.Dirty(); }), primary: !already, h: 36, icon: "download"));
        }
        return N.Box(N.Row(12, N.Box(N.Ic(studio ? "hammer" : "gamepad-2", 26), "Bg", "Out", 12, 12), N.Col(8, info).Fl()), "Main", "Out", 12, 14);
    }

    static void Executors(RemoteCtx c, List<JsonNode?> p) {
        var plat = c.D("exPlat", OperatingSystem.IsMacOS() ? "Mac" : "Windows"); var price = c.D("exPrice", "all"); var type = c.D("exType", "all"); bool updated = c.D("exUpd") == "1";
        string Set(string k, JsonNode? v) { c.Draft[k] = v.Str(); c.Dirty(); return ""; }
        p.Add(N.Inp(c.D("exSearch"), "Search executors (Real, Wave, Volt…)", c.A("exSearch", v => { c.Draft["exSearch"] = v.Str("v"); c.Dirty(); })));
        p.Add(N.Seg([("all", "All"), ("Windows", "Windows"), ("Mac", "Mac"), ("Android", "Android"), ("iOS", "iOS")], plat, c.A("exPlat", v => Set("exPlat", v))));
        p.Add(N.Seg([("all", "Any price"), ("free", "Free"), ("key", "Free with key"), ("paid", "Paid")], price, c.A("exPrice", v => Set("exPrice", v))));
        p.Add(N.Seg([("all", "Any type"), ("internal", "Internal"), ("external", "External")], type, c.A("exType", v => Set("exType", v))));
        p.Add(N.Seg([("all", "Updated or not"), ("updated", "Updated only")], updated ? "updated" : "all", c.A("exUpd", v => { c.Draft["exUpd"] = v.Str() == "updated" ? "1" : ""; c.Dirty(); })));
        var exploits = Installation.ExploitList;
        if (exploits.Count == 0) { p.Add(N.Txt(Installation.Loading ? "Loading executors…" : "Couldn't load the list (WEAO). Try Refresh.", 13, .5)); return; }
        var q = c.D("exSearch").Trim();
        var list = exploits.Where(e => plat == "all" || Weao.PlatformOf(e) == plat)
            .Where(e => q == "" || e.Str("title").Contains(q, StringComparison.OrdinalIgnoreCase))
            .Where(e => price switch { "free" => e.Bool("free") && !e.Bool("keysystem"), "key" => e.Bool("free") && e.Bool("keysystem"), "paid" => !e.Bool("free"), _ => true })
            .Where(e => type switch { "internal" => !Weao.External(e), "external" => Weao.External(e), _ => true })
            .Where(e => !updated || e.Bool("updateStatus"))
            .OrderByDescending(e => e.Bool("updateStatus")).ThenBy(e => e.Long("index", 999)).ToList();
        var versions = Installation.Versions;
        p.Add(N.Txt($"{list.Count} executor{(list.Count == 1 ? "" : "s")}" + (versions != null && plat == Installation.ExecPlatform ? $" · newest Roblox: {versions.Current}" : ""), 12, .5));
        var cards = new List<JsonNode?>();
        foreach (var e in list.Take(60)) {
            var chips = new List<JsonNode?> { e.Bool("updateStatus") ? Good("Updated") : Warn("Not updated"),
                e.Bool("free") ? (e.Bool("keysystem") ? N.Chip("Free · key system") : Good("Free")) : N.Chip(e.Str("cost") != "" ? e.Str("cost") : "Paid") };
            if (e.Bool("detected") && Prefs.Get("hideDetected") != "1") chips.Add(Warn("Detected"));
            if (e["suncPercentage"] != null) chips.Add(N.Chip($"sUNC {e.Long("suncPercentage")}%"));
            if (e["uncPercentage"] != null) chips.Add(N.Chip($"UNC {e.Long("uncPercentage")}%"));
            if (e.Bool("decompiler")) chips.Add(N.Chip("Decompiler"));
            if (e.Bool("multiInject")) chips.Add(N.Chip("Multi-instance"));
            var rv = e.Str("rbxversion");
            var support = rv == "" ? "" : versions != null && Weao.PlatformOf(e) == Installation.ExecPlatform ? (rv == versions.Current ? "Works on the newest Roblox" : $"Needs Roblox {rv} (downgrade)") : "For Roblox " + rv;
            var logo = e.Obj("slug").Str("logo");
            var title = N.Col(1, N.Txt(e.Str("title"), 15, bold: true), N.Txt(string.Join(" · ", new[] { e.Str("version"), e.Str("platform"), Weao.External(e) ? "External" : "Internal" }.Where(x => x != "")), 11, .55));
            var links = new List<JsonNode?>();
            var name = e.Str("title");
            foreach (var (label, url, icon) in new[] { ("Website", e.Str("websitelink"), "globe"), ("Discord", e.Str("discordlink"), "message-circle") })
                if (url.StartsWith("http")) links.Add(N.Btn(label, c.A("open:" + name + label, () => c.OpenUrl(url)), h: 28, icon: icon));
            if (rv.StartsWith("version-") && Weao.PlatformOf(e) == Installation.ExecPlatform && versions != null && rv != versions.Current)
                links.Add(N.Btn("Get this Roblox", c.A("getver:" + name, () => { Installation.Chosen["Player"] = rv; c.Draft["instTab"] = "install"; c.Dirty(); }), h: 28, icon: "download"));
            cards.Add(N.Box(N.Col(8, N.Row(10, logo != "" ? N.Img(logo, 40, 10) : N.Ic("terminal", 24), title.Fl()), N.Wrap(5, chips),
                support != "" ? N.Txt(support, 12, .75, wrap: true) : null, e.Str("updatedDate") != "" ? N.Txt("Updated " + e.Str("updatedDate"), 11, .45) : null, links.Count > 0 ? N.Wrap(6, links) : null), "Main", "Out", 12, 14));
        }
        p.Add(N.Grid(270, 10, cards));
    }

    /* ===================== Options ===================== */
    static JsonObject Options(RemoteCtx c) {
        var page = c.D("optPage", "game");
        var tabs = N.Wrap(8, new[] { ("game", "Game settings", "gamepad-2"), ("account", "Accounts", "circle-user"), ("devices", "Device linking", "monitor-smartphone"), ("app", "App settings", "settings") }.Select(t =>
            (JsonNode?)N.Box(N.Row(8, N.Ic(t.Item3, 16, page == t.Item1 ? "Acc" : "Font"), N.Txt(t.Item2, 13)), page == t.Item1 ? "Main" : "Bg", page == t.Item1 ? "Acc" : "Out", 10, 10, c.A("opt:" + t.Item1, () => { c.Draft["optPage"] = t.Item1; c.Dirty(); }))));
        var body = page switch { "account" => OptAccounts(c), "devices" => OptDevices(c), "app" => OptApp(c), _ => OptGame(c) };
        return N.Col(12, Title("Options"), tabs, body);
    }

    static JsonObject Cards(RemoteCtx c, string key, List<(string id, string label, string desc)> items, string cur, Action<string> pick) =>
        N.Wrap(8, items.Select(it => (JsonNode?)N.Box(it.desc == "" ? N.Txt(it.label, 13, bold: true) : N.Col(2, N.Txt(it.label, 13, bold: true), N.Txt(it.desc, 11, .5, wrap: true)),
            "Main", it.id == cur ? "Acc" : "Out", 12, 12, c.A(key + ":" + it.id, () => pick(it.id))).W(150)));

    static JsonObject OptGame(RemoteCtx c) {
        var st = Launch.Load();
        var box = new List<JsonNode?>();
        void Save(string? msg = null) { var s = st.Copy(); Task.Run(() => { try { Launch.Save(s); c.Toast(msg ?? "Saved. Applies the next time Roblox starts."); } catch { c.Toast("Couldn't save"); } c.Dirty(); }); }
        JsonObject Toggle(string key, string text, string sub, bool on, Action<bool> set, string? msg = null) => N.Sw(text, sub, on, c.A("g." + key, () => { set(!on); Save(msg); }));
        box.Add(N.H("Launch settings"));
        if (S.F("renderMode")) { box.Add(N.Txt("Render mode", 13, .8)); box.Add(Cards(c, "render", [("auto", "Automatic", ""), ("d3d11", "DirectX 11", ""), ("vulkan", "Vulkan", ""), ("opengl", "OpenGL", "")], st.Render, v => { st.Render = v; Save(); })); }
        if (OperatingSystem.IsWindows()) {
            box.Add(N.Txt("Graphics card", 13, .8).M(0, 10, 0, 0));
            box.Add(Cards(c, "gpu", [("", "System default", "Windows decides"), ("power", "Power saving", "Prefers the integrated GPU"), ("perf", "High performance", "Prefers the discrete GPU")], st.GpuPref, v => { st.GpuPref = v; Save(); }));
        }
        box.Add(Toggle("fullscreen", "Launch in fullscreen", "", st.Fullscreen, v => st.Fullscreen = v));
        if (S.F("exclusive")) box.Add(Toggle("exclusive", "Exclusive fullscreen with Alt+Enter", "", st.Exclusive, v => st.Exclusive = v));
        box.Add(N.H("Graphics")); box.Add(N.Txt("Set when Roblox starts, no executor needed", 12, .5));
        JsonObject SegRow(string key, string label, int cur, (int v, string t)[] opts, Action<int> pick) =>
            N.Col(6, N.Txt(label, 13), N.Seg(opts.Select(o => (o.v.ToString(), o.t)), cur.ToString(), c.A("g." + key, v => { pick(int.Parse(v.Str())); Save(); })));
        box.Add(SegRow("fps", "FPS cap", st.Fps, [(0, "Roblox"), (15, "15"), (30, "30"), (60, "60"), (120, "120"), (240, "240")], v => st.Fps = v));
        box.Add(SegRow("quality", "Graphics quality", st.Quality, [(0, "Roblox"), (1, "Lowest"), (5, "Low"), (10, "Medium"), (15, "High"), (21, "Max")], v => st.Quality = v));
        box.Add(SegRow("textures", "Textures", st.Textures, [(0, "Normal"), (1, "Lowest"), (2, "Low"), (3, "Medium"), (4, "High")], v => st.Textures = v));
        box.Add(SegRow("msaa", "Anti-aliasing", st.Msaa, [(0, "Auto"), (1, "Off"), (2, "2x"), (4, "4x"), (8, "8x")], v => st.Msaa = v));
        box.Add(Toggle("grass", "No grass", "", st.NoGrass, v => st.NoGrass = v));
        box.Add(Toggle("mesh", "Low detail models", "", st.LowMesh, v => st.LowMesh = v));
        box.Add(Toggle("sky", "Plain grey sky", "", st.GraySky, v => st.GraySky = v));
        box.Add(N.H("Fast flags")); box.Add(N.Txt("Only flags on Roblox's allowed list (the graphics options above are too). Roblox ignores any others.", 12, .5, wrap: true));
        box.Add(Toggle("still", "Grass doesn't move", "FIntGrassMovementReducedMotionFactor", st.StillGrass, v => st.StillGrass = v));
        box.Add(Toggle("voxels", "Freeze lighting updates (less CPU)", "DFFlagDebugPauseVoxelizer", st.PauseVoxels, v => st.PauseVoxels = v));
        box.Add(Toggle("dpi", "Ignore display scaling (sharper)", "DFFlagDisableDPIScale", st.NoDpiScale, v => st.NoDpiScale = v));
        if (S.F("headless") && Manager.HeadlessSupported) { box.Add(N.H("Headless client")); box.Add(Toggle("headless", "Launch Roblox headless", "Hidden, nothing drawn, low CPU / RAM", st.Headless, v => st.Headless = v, !st.Headless ? "Games you launch now run headless" : "Saved")); }
        if (S.F("tray")) { box.Add(N.H("System tray")); box.Add(Toggle("tray", "Close Roblox fully when its window is closed", "No system tray", st.NoTray, v => st.NoTray = v)); }
        box.Add(N.H("Loading screen"));
        if (S.F("cover")) box.Add(Toggle("cover", "Replace Roblox's loading screen", "The background picture is picked on the PC", st.Cover, v => { st.Cover = v; st.CoverSet = true; }));
        bool loading = !S.Values.ContainsKey("g:loading") || J.Truthy(S.Values["g:loading"]);
        box.Add(N.Sw("In-game loading screen", "Needs the bridge in autoexec", loading, c.A("g.ingameLoading", () => {
            S.Values["g:loading"] = !loading;
            if (S.Game) W.Send(new JsonObject { ["type"] = "gfx", ["key"] = "loading", ["value"] = !loading }); else c.Toast("Connect Roblox (run the bridge) to change this");
            c.Dirty();
        })));
        return N.Col(4, box);
    }

    static JsonObject OptAccounts(RemoteCtx c) {
        var seen = new Dictionary<long, (string name, string display, HashSet<string> where)>();
        void Add(long id, string name, string display, string where) {
            if (id == 0) return;
            if (!seen.TryGetValue(id, out var a)) a = ("", "", new());
            if (a.name == "") a.name = name; if (a.display == "") a.display = display; a.where.Add(where); seen[id] = a;
        }
        if (S.Game && S.UserId != 0) Add(S.UserId, S.Player ?? "", "", "Connected through the bridge");
        foreach (var d in Hub.Instance.Devices) Add(d.UserId, d.Player, d.Display, global::Rhyolite.UI.Options.Kind(d).name);
        foreach (var p in Procs) Add(p.UserId, p.Name, p.Display, "Roblox open on this PC");
        if (seen.Count == 0) return N.Txt("No accounts found", 13, .5);
        return N.Grid(300, 10, seen.Select(kv => {
            var (id, a) = (kv.Key, kv.Value);
            return (JsonNode?)N.Box(N.Col(10, N.Row(12, N.Av(id, 46, 23), N.Col(2, N.Txt(U.Clean(a.display != "" ? a.display : a.name != "" ? a.name : "User " + id), 15, bold: true), N.Txt((a.name != "" ? "@" + U.Clean(a.name) + " · " : "") + "ID " + id, 12, .5)).Fl()),
                N.Wrap(6, a.where.Select(w => (JsonNode?)N.Chip(w))),
                N.Wrap(8, N.Btn("Copy user ID", c.A("cpid:" + id, () => c.Copy(id.ToString())), h: 32), N.Btn("Copy profile link", c.A("cplink:" + id, () => c.Copy($"https://www.roblox.com/users/{id}/profile")), h: 32))), "Main", "Out", 14, 14);
        }));
    }

    static JsonObject OptDevices(RemoteCtx c) {
        var col = new List<JsonNode?>();
        var list = Hub.Instance.Devices;
        if (list.Count == 0) col.Add(N.Txt("Nothing connected", 13, .5));
        foreach (var d in list) {
            var k = global::Rhyolite.UI.Options.Kind(d);
            var tags = new List<JsonNode?> { N.Chip(d.Active ? "Shown in the app" : "Connected", d.Active ? "Acc" : "Font", d.Active ? "AccSoft" : "Bg"), N.Chip(d.Remote ? "Wi-Fi · " + d.Address : "This PC") };
            if (d.Executor != "") tags.Add(N.Chip(U.Clean(d.Executor)));
            tags.Add(N.Chip("for " + Launched.FmtUp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - d.Since)));
            var kids = new List<JsonNode?> { N.Row(12, N.Ic(k.icon, 26), N.Col(2, N.Txt(k.name, 15, bold: true), N.Txt((d.Player is { Length: > 0 } and not "?" ? "@" + U.Clean(d.Player) : "Roblox") + (d.Place != 0 ? " · place " + d.Place : ""), 12, .5)).Fl(), d.UserId != 0 ? N.Av(d.UserId, 34, 17) : null), N.Wrap(6, tags) };
            var id = d.Id;
            if (!d.Active) kids.Add(N.Btn("Show this one", c.A("useDevice:" + id, () => { W.Send(new JsonObject { ["type"] = "useDevice", ["id"] = id }); c.Dirty(); }), h: 32));
            col.Add(N.Box(N.Col(10, kids), "Main", d.Active ? "Acc" : "Out", 14, 14));
        }
        col.Add(N.H("Phones and other computers"));
        var st = Lan.Get();
        col.Add(N.Sw("Let devices on my Wi-Fi connect", "Turning this off disconnects this phone too", st.Enabled, c.A("lan", () => c.Confirm(st.Enabled ? "Turn off Wi-Fi linking?" : "Turn on Wi-Fi linking?", st.Enabled ? "This phone will be disconnected" : "", st.Enabled ? "Turn off" : "Turn on", () => Bg(() => Lan.Set(!st.Enabled), c)))));
        if (st.Error != "") col.Add(N.Txt(st.Error, 12, fg: "#ffb347", wrap: true));
        if (st.Enabled) {
            col.Add(N.Row(12, N.Txt(st.Code, 22, bold: true, fg: "Acc"), N.Btn("New code", c.A("newCode", () => c.Confirm("Make a new code?", "This phone (and anything else linked) has to enter the new one", "New code", () => Bg(() => Lan.Set(true, true), c))), h: 32)));
            var addr = st.Addresses.FirstOrDefault();
            if (addr != null) {
                var line = Lan.PhoneLine(addr, st);
                col.Add(N.Txt("Run this in the executor on your phone (or other computer):", 13, wrap: true));
                col.Add(N.Box(N.Row(10, N.Txt(line, 12, wrap: true).Fl(), N.Btn("Copy", c.A("copyLine", () => c.Copy(line)), h: 30)), "Main", "Out", 8, 10));
            }
        }
        return N.Col(10, col);
    }

    static JsonObject OptApp(RemoteCtx c) {
        var m = new List<JsonNode?>();
        // Discord
        m.Add(N.H("Discord Rich Presence"));
        var ds = Discord.Load();
        void DSave(Action<Discord.Settings> f) { f(ds); Discord.Save(ds); c.Dirty(); }
        m.Add(N.Sw("Show what I'm doing on Discord", "", ds.Enabled, c.A("d.on", () => DSave(s => s.Enabled = !s.Enabled))));
        if (ds.Enabled) {
            m.Add(N.Box(N.Txt(Discord.Status == "Off" ? "Starting..." : Discord.Status, 12, fg: Discord.Status.StartsWith("Connected") ? "#3ad46a" : "#ffb347", wrap: true), "Main", "Out", 10, 8));
            m.Add(N.Sw("Roblox games", "", ds.ShowGame, c.A("d.game", () => DSave(s => s.ShowGame = !s.ShowGame))));
            m.Add(N.Sw("\"View game\" button", "", ds.ShowButton, c.A("d.button", () => DSave(s => s.ShowButton = !s.ShowButton))));
            m.Add(N.Sw("Roblox Studio", "", ds.ShowStudio, c.A("d.studio", () => DSave(s => s.ShowStudio = !s.ShowStudio))));
            m.Add(N.Sw("Script names", "", ds.ShowScripts, c.A("d.scripts", () => DSave(s => s.ShowScripts = !s.ShowScripts))));
            m.Add(N.Sw("Instance names", "", ds.ShowInstances, c.A("d.instances", () => DSave(s => s.ShowInstances = !s.ShowInstances))));
            m.Add(N.Sw("What I'm doing in Rhyolite", "", ds.ShowApp, c.A("d.app", () => DSave(s => s.ShowApp = !s.ShowApp))));
            m.Add(N.Sw("Executor", "", ds.ShowExecutor, c.A("d.exec", () => DSave(s => s.ShowExecutor = !s.ShowExecutor))));
        }
        // notifications
        m.Add(N.H("Notifications"));
        JsonObject Al() { if (Data.Options["alerts"] is not JsonObject a) Data.Options["alerts"] = a = new JsonObject(); return a; }
        bool AlOn(string k) => Al()[k] is not JsonValue v || v.GetValue<bool>();
        void SetAl(string k) { Al()[k] = !AlOn(k); Data.Save(); c.Dirty(); }
        m.Add(N.Sw("Over RAM / CPU limit", "", AlOn("limit"), c.A("al.limit", () => SetAl("limit"))));
        m.Add(N.Sw("Back under the limit", "", AlOn("normal"), c.A("al.normal", () => SetAl("normal"))));
        m.Add(N.Sw("RAM cleared", "Auto clear, at most every 2 minutes", AlOn("cleared"), c.A("al.cleared", () => SetAl("cleared"))));
        m.Add(N.H("Music player"));
        m.Add(N.Sw("Spotify: close when an ad plays", "Closes Spotify, opens it again straight away and carries on with the song", Data.Options.Bool("spotifyAdRestart"), c.A("spotifyAd", () => { Data.Options["spotifyAdRestart"] = !Data.Options.Bool("spotifyAdRestart"); Data.Save(); c.Dirty(); })));
        // theme (the phone follows it)
        m.Add(N.H("Theme"));
        var choice = Data.Options.Str("theme", "christmas");
        void Pick(string id) { Data.Options["theme"] = id; Data.Save(); W.ApplyAppTheme(); if (Settings.IsOpen) Settings.Render(); c.Dirty(); }
        var cards = AppTheme.All.Select(kv => (JsonNode?)N.ThemeCard(kv.Key, kv.Value.Name, [kv.Value.Bg, kv.Value.Main, kv.Value.Acc, kv.Value.Out], choice == kv.Key, c.A("theme:" + kv.Key, () => Pick(kv.Key)))).ToList();
        var cc = global::Rhyolite.UI.Options.Custom();
        cards.Add(N.ThemeCard("custom", "Custom", [cc["bg"], cc["main"], cc["acc"], cc["out"]], choice == "custom", c.A("theme:custom", () => Pick("custom"))));
        m.Add(N.Wrap(8, cards));
        m.Add(N.H("Custom colours"));
        m.Add(N.Wrap(8, new[] { ("bg", "Background"), ("main", "Boxes"), ("acc", "Accent"), ("out", "Outline"), ("font", "Text") }.Select(x => (JsonNode?)N.Swatch(cc[x.Item1], x.Item2, c.A("col:" + x.Item1, v => {
            var hex = v.Str().Trim().TrimStart('#');
            if (hex.Length != 6 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out _)) { c.Toast("Use a colour like #7d55ff"); return; }
            var colors = global::Rhyolite.UI.Options.Custom(); colors[x.Item1] = "#" + hex.ToLowerInvariant();
            Data.Options["colors"] = new JsonObject(colors.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
            Pick("custom");
        })))));
        m.Add(N.H("Updates"));
        m.Add(N.Row(10, N.Txt("Rhyolite v" + global::Rhyolite.App.Version, 13, .8).Fl(), N.Btn("Check for updates", c.A("checkUpdates", () => { _ = Rhyolite.Core.Update.Check(true); c.Toast("Checking on the PC… (the bell there shows updates)"); }), h: 32)));
        return N.Col(4, m);
    }

    /* ===================== Load UI ===================== */
    static JsonObject Load(RemoteCtx c) {
        var col = new List<JsonNode?> { Title("Load a UI") };
        col.Add(N.Txt("Paste any UI's loadstring. It runs in Roblox through your executor and shows up here and in the app; in Roblox it stays hidden until you turn on In game.", 13, wrap: true));
        col.Add(N.Inp(c.D("source", Prefs.Get("lastSource")), "loadstring(game:HttpGet(\"...\"))()", c.A("source", v => c.Draft["source"] = v.Str("v")), multi: true, mono: true));
        col.Add(N.Btn("Load", c.A("loadUi", () => {
            var src = c.D("source", Prefs.Get("lastSource")).Trim();
            if (src == "") { c.Toast("Paste a loadstring first"); return; }
            if (!S.Game) { c.Toast("Roblox isn't connected yet: run the bridge line in your executor"); return; }
            Prefs.Set("lastSource", src);
            S.RunKind = "busy"; S.RunText = "Sending to Roblox...";
            foreach (var d in Targets.Chosen()) {
                bool offload = Version.TryParse(d.Bridge ?? "", out var bv) && bv >= new Version(1, 32);
                W.Send(new JsonObject { ["type"] = offload ? "offload" : "run", ["source"] = src, ["devices"] = new JsonArray(d.Id) });
            }
            W.RenderContent(); c.Toast("Sent to Roblox"); c.Dirty();
        }), primary: true, icon: "download"));
        if (S.RunText != "") col.Add(N.Txt(S.RunText, 13, .8, fg: S.RunKind == "err" ? "Risky" : "Font", wrap: true));
        col.Add(N.Txt(S.Game ? "Roblox is connected." : "Connect Roblox: run this once in your executor (it reconnects by itself):", 13, wrap: true).M(0, 6, 0, 0));
        if (!S.Game) col.Add(N.Box(N.Row(10, N.Txt(MainWindow.BridgeLine, 12, wrap: true).Fl(), N.Btn("Copy", c.A("copyBridge", () => c.Copy(MainWindow.BridgeLine)), h: 30)), "Main", "Out", 8, 10));
        return N.Box(N.Col(10, col), "Main", "Out", 12, 14);
    }
}

static class NodeExt {
    public static string Str(this JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToJsonString().Trim('"') ?? "";
    public static double Num(this JsonNode? n) => n is JsonValue v && (v.TryGetValue<double>(out var d) || (v.TryGetValue<string>(out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))) ? d : 0;
}
