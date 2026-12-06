using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
namespace Rhyolite.Core;

/// A Telegram bot for Rhyolite: make a bot with @BotFather, paste its token in Options, then send /pair <code> to it.
/// Linked chats can see what's running, launch and close accounts, take screenshots, run scripts (bridge) and get
/// Rhyolite's notifications (kicks, expired logins...). It uses the same actions as AI apps (MCP).
public static class Telegram {
    // short long-polls: many routers quietly drop a connection that's idle for ~30 s, and a dropped poll used to sit
    // waiting up to a minute before the next message got through
    // (from the bot's log on a PC where it was slow: replies failed after 5-20 s on connections that had quietly died
    // while unused, then went through straight away on a new one; and TCP keep-alive probes went unanswered on that
    // network, which cut off healthy polls at 11 s. So: no keep-alive probes; a connection unused for 3 s is never used
    // again (the next request opens a new one, ~100 ms); each try is cut short quickly and tried again on a new one.)
    static SocketsHttpHandler Handler() => new() {
        PooledConnectionLifetime = TimeSpan.FromSeconds(60), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(3),
        ConnectTimeout = TimeSpan.FromSeconds(5),
    };
    static readonly HttpClient http = new(Handler()) { Timeout = Timeout.InfiniteTimeSpan }; // (each try has its own short limit)
    static readonly HttpClient poll = new(Handler()) { Timeout = Timeout.InfiniteTimeSpan };
    /// why a request failed, all the way down (".. while sending the request" says nothing on its own)
    static string Why(Exception e) { var w = e.GetType().Name + ": " + e.Message; for (var x = e.InnerException; x != null; x = x.InnerException) w += " <- " + x.GetType().Name + ": " + x.Message; return Short(w, 300); }

    /* ---------- the bot's log (Options > Telegram bot > Copy log, /log in the chat, or get_log for AI apps) ---------- */
    static readonly object logMu = new();
    static string LogPath => Paths.File("telegram.log");
    /// one line: time, what happened, how long it took, and how busy the app was (threads in use / waiting work)
    public static void Log(string what) {
        try {
            ThreadPool.GetAvailableThreads(out var free, out _); ThreadPool.GetMaxThreads(out var max, out _);
            var line = $"{DateTime.Now:HH:mm:ss.fff}  {what}  [threads {ThreadPool.ThreadCount} busy {max - free} queued {ThreadPool.PendingWorkItemCount}]";
            lock (logMu) {
                var f = new FileInfo(LogPath);
                if (f.Exists && f.Length > 1_000_000) { File.Move(LogPath, LogPath + ".old", true); }
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        } catch { }
    }
    /// the last lines of the log (newest last)
    public static string LogTail(int lines = 200) {
        try { lock (logMu) { var all = File.ReadAllLines(LogPath); return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines))); } }
        catch { return "(nothing logged yet)"; }
    }
    public static string LogFile => LogPath;
    /// how long the app's window takes to get round to something right now (a busy window holds up some commands)
    static async Task<string> WindowLag() {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var t = Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }).GetTask();
        return await Task.WhenAny(t, Task.Delay(3000)) == t ? sw.ElapsedMilliseconds + " ms" : "over 3000 ms";
    }
    static CancellationTokenSource? cts;
    static string status = "Off";
    public static string Status => status;
    public static event Action? Changed;

    static JsonObject Cfg => Data.Options["telegram"] as JsonObject ?? (JsonObject)(Data.Options["telegram"] = new JsonObject());
    public static bool On => Cfg.Bool("on");
    public static string Token => Cfg.Str("token");
    public static bool Notify { get => Cfg.Bool("notify", true); set { Cfg["notify"] = value; Data.Save(); } }
    public static string Code {
        get { var c = Cfg.Str("code"); if (c.Length != 6) { c = NewCode(); Cfg["code"] = c; Data.Save(); } return c; }
    }
    public static List<(long id, string name)> Chats => (Cfg["chats"] as JsonArray ?? new()).OfType<JsonObject>().Select(o => (o.Long("id"), o.Str("name"))).ToList();
    static string NewCode() { const string L = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; return new string(RandomNumberGenerator.GetBytes(6).Select(b => L[b % L.Length]).ToArray()); }

    /// (spaces and line breaks that come along when a token is copied from a phone are taken out; a token is digits:letters)
    public static void SetToken(string t) {
        t = new string(t.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
        var m = System.Text.RegularExpressions.Regex.Match(t, @"\d{6,}:[A-Za-z0-9_-]{30,}");
        Cfg["token"] = m.Success ? m.Value : t; Data.Save(); if (On) Start();
    }
    public static void Set(bool on) { Cfg["on"] = on; Data.Save(); if (on) Start(); else Stop(); }
    public static void NewPairingCode() { Cfg["code"] = NewCode(); Data.Save(); Changed?.Invoke(); }
    public static void Forget(long id) {
        var arr = new JsonArray(); foreach (var (i, n) in Chats.Where(c => c.id != id)) arr.Add(new JsonObject { ["id"] = i, ["name"] = n });
        Cfg["chats"] = arr; Data.Save(); Changed?.Invoke();
    }
    static void AddChat(long id, string name) {
        if (Chats.Any(c => c.id == id)) return;
        var arr = Cfg["chats"] as JsonArray ?? new JsonArray(); arr.Add(new JsonObject { ["id"] = id, ["name"] = name }); Cfg["chats"] = arr;
        Cfg["code"] = NewCode(); // a code only links one chat
        Data.Save(); Changed?.Invoke();
    }

    public static void StartFromSaved() { StartShotLoop(); if (On && Token != "") Start(); }
    static void Start() {
        Stop();
        if (Token == "") { SetStatus("Paste the bot's token first"); return; }
        var me = cts = new CancellationTokenSource();
        Log($"--- bot starting (Rhyolite {Rhyolite.App.Version}, {Environment.ProcessorCount} cores)");
        _ = Task.Run(() => Loop(me.Token));
    }
    static void Stop() { cts?.Cancel(); cts = null; SetStatus("Off"); }
    static void SetStatus(string s) { status = s; try { Changed?.Invoke(); } catch { } }

    static string Api(string method) => $"https://api.telegram.org/bot{Token}/{method}";

    static async Task Loop(CancellationToken ct) {
        long offset = 0; int fails = 0;
        try {
            JsonObject? me = null;
            for (int i = 0; i < 3 && me == null; i++) {
                using var gcts = CancellationTokenSource.CreateLinkedTokenSource(ct); gcts.CancelAfter(TimeSpan.FromSeconds(8));
                try { me = JsonNode.Parse(await http.GetStringAsync(Api("getMe"), gcts.Token)) as JsonObject; }
                catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.NotFound) { throw; } // (a wrong token: no point trying again)
                catch (Exception e) when (!ct.IsCancellationRequested && i < 2) { Log($"getMe FAILED: {Why(e)}"); }
            }
            var user = me?["result"]?["username"]?.ToString() ?? "";
            SetStatus("Running as @" + user);
            Cfg["botName"] = user; Data.Save();
            await Post("setMyCommands", new JsonObject { ["commands"] = new JsonArray(
                Cmd("status", "Rhyolite and what's running"), Cmd("instances", "Running Robloxes"), Cmd("accounts", "Saved accounts"),
                Cmd("launch", "Start an account (pick from a list)"), Cmd("close", "Close a Roblox (pick from a list)"),
                Cmd("screenshot", "A picture of a Roblox (pick from a list)"), Cmd("run", "Run Luau (bridge): /run [@name] code"),
                Cmd("ram", "Clear a Roblox's RAM: /ram name"), Cmd("farm", "Start or stop a farm: /farm name"), Cmd("grid", "One picture of every running Roblox"), Cmd("stats", "Today's numbers"), Cmd("kicks", "Recent kicks and crashes"), Cmd("update", "Check for a Rhyolite update"), Cmd("log", "The bot's log, to find out why something was slow"), Cmd("help", "What I can do")) }, ct);
        } catch (Exception e) when (!ct.IsCancellationRequested) { SetStatus("Couldn't connect: check the token (" + e.Message + ")"); return; }
        // How long Telegram holds each "anything new?" before answering "nothing". From a bot log: on some networks a
        // connection quiet for ~8 s is dropped without a word, so every "nothing" answer was lost, the check sat there until
        // it was given up on, and messages sent meanwhile waited 10-14 s. So: short holds (3 s), and if even those keep
        // getting lost, shorter (1 s), then quick checks with no hold at all (an answer straight away, about one a second).
        int hold = 3, lostInARow = 0, empties = 0;
        while (!ct.IsCancellationRequested) {
            var pollSw = System.Diagnostics.Stopwatch.StartNew();
            try {
                using var pcts = CancellationTokenSource.CreateLinkedTokenSource(ct); pcts.CancelAfter(TimeSpan.FromSeconds(hold + 3));
                var res = JsonNode.Parse(await poll.GetStringAsync(Api($"getUpdates?timeout={hold}&offset={offset}&allowed_updates=%5B%22message%22%2C%22callback_query%22%5D"), pcts.Token)) as JsonObject;
                fails = 0; lostInARow = 0;
                var got = (res?["result"] as JsonArray ?? new()).OfType<JsonObject>().ToList();
                if (got.Count == 0 && ++empties % 200 == 0) Log($"poll: {empties} \"nothing new\" answers so far, all fine (holding {hold} s)");
                if (got.Count > 0) Log($"poll: {got.Count} update(s) after {pollSw.ElapsedMilliseconds} ms");
                if (got.Count == 0 && hold == 0) await Task.Delay(700, ct).ContinueWith(_ => { }); // (quick checks: about one a second)
                foreach (var u in got) {
                    offset = Math.Max(offset, u.Long("update_id") + 1);
                    var arrived = DateTime.UtcNow;
                    if (u["message"] is JsonObject m) {
                        // (Telegram stamps when it got the message: the gap is how late it reached Rhyolite)
                        var sent = DateTimeOffset.FromUnixTimeSeconds(m.Long("date")).UtcDateTime;
                        Log($"got message #{u.Long("update_id")} \"{Short(m.Str("text"))}\" sent {(arrived - sent).TotalSeconds:0.0} s ago");
                        _ = Task.Run(async () => { Log($"  message #{u.Long("update_id")} handling starts after {(DateTime.UtcNow - arrived).TotalMilliseconds:0} ms"); try { await Handle(m, ct); } catch (Exception e) { Problem("message: " + e.Message); } });
                    }
                    if (u["callback_query"] is JsonObject q) {
                        Log($"got button #{u.Long("update_id")} \"{q.Str("data")}\"");
                        _ = Task.Run(async () => { Log($"  button #{u.Long("update_id")} handling starts after {(DateTime.UtcNow - arrived).TotalMilliseconds:0} ms"); try { await Button(q, ct); } catch (Exception e) { Problem("button: " + e.Message); } });
                    }
                }
            } catch (Exception e) when (!ct.IsCancellationRequested) {
                Log($"poll FAILED after {pollSw.ElapsedMilliseconds} ms: {Why(e)}");
                // the answer never came (a dropped quiet connection): hold for less next time
                if (e is TaskCanceledException && hold > 0 && ++lostInARow >= 2) {
                    hold = hold > 1 ? 1 : 0; lostInARow = 0;
                    Log(hold == 0 ? "poll: answers keep getting lost on this network: switching to quick checks (no hold)" : "poll: answers keep getting lost: holding 1 s");
                }
                fails++; SetStatus(fails > 3 ? "Can't reach Telegram, trying again…" : status);
                await Task.Delay(fails <= 3 ? 100 : Math.Min(5000, 500 * fails), ct).ContinueWith(_ => { }); // a dropped poll: straight back
            }
        }
    }
    static JsonObject Cmd(string c, string d) => new() { ["command"] = c, ["description"] = d };

    static async Task Handle(JsonObject m, CancellationToken ct) {
        long chat = m["chat"]?["id"]?.GetValue<long>() ?? 0; if (chat == 0) return;
        var text = (m.Str("text")).Trim();
        if (text == "") return;
        var from = m["from"] as JsonObject;
        var name = from?.Str("username") is { Length: > 0 } un ? "@" + un : from?.Str("first_name") ?? "chat " + chat;
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var cmd = parts[0].ToLowerInvariant(); var at = cmd.IndexOf('@'); if (at > 0) cmd = cmd[..at];
        var rest = parts.Length > 1 ? parts[1].Trim() : "";
        if (!Chats.Any(c => c.id == chat)) {
            if ((cmd is "/pair" or "/start") && rest.Equals(Code, StringComparison.OrdinalIgnoreCase)) {
                AddChat(chat, name);
                await Say(chat, "Linked to Rhyolite ✅\nSend /help to see what I can do.", ct);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Rhyolite.UI.Notifications.Notify("Telegram linked", name + " can now control Rhyolite from Telegram"));
            } else {
                await Task.Delay(800, ct); // slows guessing
                await Say(chat, "This chat isn't linked to Rhyolite. Open Rhyolite > Options > Telegram bot and send me:\n/pair CODE", ct);
            }
            return;
        }
        _ = Post("sendChatAction", new JsonObject { ["chat_id"] = chat, ["action"] = "typing" }, ct);
        var cmdSw = System.Diagnostics.Stopwatch.StartNew();
        Log($"  command {cmd} starts (window answers in {await WindowLag()})");
        var work = Command(chat, cmd, rest, ct).ContinueWith(t => { Log($"  command {cmd} done in {cmdSw.ElapsedMilliseconds} ms{(t.IsFaulted ? " FAILED: " + t.Exception?.InnerException?.Message : "")}"); return t; }).Unwrap();
        try {
            if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(40), ct)) != work) { await Say(chat, "⏳ Rhyolite is busy, it'll answer when it can.", ct); await work; }
            else await work;
        } catch (Exception e) { Problem(cmd + ": " + e.Message); try { await Say(chat, "⚠️ " + e.Message, ct); } catch { } }
    }

    static async Task Command(long chat, string cmd, string rest, CancellationToken ct) {
        switch (cmd) {
            case "/start": case "/help":
                await Say(chat, "Rhyolite bot\n\n/status – Rhyolite and what's running\n/instances – running Robloxes\n/accounts – saved accounts\n/launch – pick an account and game with buttons\n/launch all · /launch name [place ID or link]\n/close – pick which to close · /close all\n/screenshot – pick a Roblox for a picture\n/run [@name|all] code – run Luau through the bridge\n" + (OperatingSystem.IsWindows() ? "/ram name – clear its RAM\n" : "") + "/farm – farms: start / stop one\n/grid – one picture of every Roblox\n/stats – today's numbers · /kicks – recent kicks\n/update – check for an update\n/unpair – unlink this chat", ct);
                return;
            case "/unpair": Forget(chat); await Say(chat, "Unlinked. Bye 👋", ct); return;
            case "/log": {
                // the bot's log, as a file (the last 400 lines)
                var tail = LogTail(400);
                using var form = new MultipartFormDataContent();
                form.Add(new StringContent(chat.ToString()), "chat_id");
                form.Add(new StringContent("Rhyolite's Telegram log (newest at the bottom)"), "caption");
                form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(tail)), "document", "rhyolite-telegram-log.txt");
                using var dcts = CancellationTokenSource.CreateLinkedTokenSource(ct); dcts.CancelAfter(TimeSpan.FromSeconds(30));
                using var r = await http.PostAsync(Api("sendDocument"), form, dcts.Token);
                Log($"  /log sent: {(int)r.StatusCode}");
                return;
            }
            case "/status": {
                var st = Json(await Mcp.Call("get_status", new()));
                var inst = (Json(await Mcp.Call("list_instances", new())) as JsonArray ?? new()).Count;
                await Say(chat, $"Rhyolite {st?["version"]} ({st?["os"]})\nRobloxes running: {inst}\nAccounts: {st?["accounts"]}\nUpdate: {st?["update"]}\nLaunch goes to: {st?["launchTarget"]?["game"]}", ct);
                return;
            }
            case "/instances": {
                var list = Json(await Mcp.Call("list_instances", new())) as JsonArray ?? new();
                if (list.Count == 0) { await Say(chat, "No Roblox is running.", ct); return; }
                var sb = new StringBuilder($"{list.Count} running:\n");
                foreach (var p in list.OfType<JsonObject>())
                    sb.Append($"\n• {(p.Str("display") != "" ? p.Str("display") : "Roblox")} (@{p.Str("account")}) · {p.Long("fps")} FPS · {p.Long("ramMB")} MB · {p.Long("upMinutes")} min{(p.Bool("bridge") ? " · bridge" : "")}");
                await Say(chat, sb.ToString(), ct); return;
            }
            case "/accounts": {
                var list = Json(await Mcp.Call("list_accounts", new())) as JsonArray ?? new();
                if (list.Count == 0) { await Say(chat, "No saved accounts.", ct); return; }
                var sb = new StringBuilder($"{list.Count} accounts:\n");
                foreach (var a in list.OfType<JsonObject>())
                    sb.Append($"\n{(a.Bool("running") ? "🟢" : a.Bool("loginExpired") ? "🔴" : "⚪")} {a.Str("display")} (@{a.Str("name")}){(a.Str("group") != "" ? " · " + a.Str("group") : "")}");
                await Say(chat, sb.ToString(), ct); return;
            }
            case "/launch": {
                if (rest == "") { await PickAccount(chat, ct); return; }
                var bits = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                string place = "";
                if (bits.Count > 1 && (Launch.ParsePlace(bits[^1]) > 0 || long.TryParse(bits[^1], out _))) { place = bits[^1]; bits.RemoveAt(bits.Count - 1); }
                var args = new JsonObject { ["accounts"] = new JsonArray(bits.Select(b => (JsonNode)b.TrimStart('@')).ToArray()) };
                if (place != "") args["place_id"] = place;
                await Say(chat, "Starting…", ct);
                await Say(chat, Friendly(TextOf(await Mcp.Call("launch_accounts", args))), ct); return;
            }
            case "/close":
                if (rest == "") { await PickRunning(chat, "C", "Which Roblox should I close?", true, ct); return; }
                await Say(chat, TextOf(await Mcp.Call("close_instances", rest.Equals("all", StringComparison.OrdinalIgnoreCase) ? new JsonObject { ["all"] = true } : new JsonObject { ["account"] = rest.TrimStart('@') })), ct);
                return;
            case "/ram":
                if (rest == "") { await Say(chat, "Which? /ram name", ct); return; }
                await Say(chat, TextOf(await Mcp.Call("clear_ram", new JsonObject { ["account"] = rest.TrimStart('@'), ["now"] = true })), ct); return;
            case "/update": await Say(chat, TextOf(await Mcp.Call("check_update", new())), ct); return;
            case "/grid": {
                _ = Post("sendChatAction", new JsonObject { ["chat_id"] = chat, ["action"] = "upload_photo" }, ct);
                await SendGrid(chat, "", ct); return;
            }
            case "/stats": await Say(chat, TodayText(), ct); return;
            case "/kicks": {
                var ev = History.Events(7).Take(10).ToList();
                if (ev.Count == 0) { await Say(chat, "No kicks or crashes in the last 7 days. 🎉", ct); return; }
                await Say(chat, "Last kicks and crashes\n\n" + string.Join("\n", ev.Select(e => {
                    var when = DateTimeOffset.FromUnixTimeMilliseconds(e.At).ToLocalTime();
                    var what = e.Kind switch { "kick" => "🚪 Kicked", "rejoin" => "🔁 Rejoined", "crash" => "💥 Crashed", "frozen" => "🧊 Froze", _ => e.Kind };
                    return $"{when:ddd HH:mm} {what} · {e.Name}\n   {e.Why}" + (e.BackAfter >= 0 ? $" · back in {(e.BackAfter >= 60 ? $"{e.BackAfter / 60} min" : $"{e.BackAfter} s")}" : "");
                })), ct);
                return;
            }
            case "/farm": {
                // /farm (list) · /farm name (start) · /farm stop name · /farm stop all
                var presets = Farm.All();
                if (rest == "") {
                    if (presets.Count == 0) { await Say(chat, "No farms yet: make one in Rhyolite's Farm tab.", ct); return; }
                    await Say(chat, "Farms\n\n" + string.Join("\n", presets.Select(p => (Farm.IsRunning(p.Id) ? "🟢 " : "⚪ ") + p.Name + (Farm.IsRunning(p.Id) ? " · " + Farm.StatusOf(p.Id) : Farm.NextRun(p) is { } n ? $" · next {n:ddd HH:mm}" : ""))) + "\n\n/farm name – start it\n/farm stop name · /farm stop all", ct);
                    return;
                }
                if (rest.StartsWith("stop", StringComparison.OrdinalIgnoreCase)) {
                    var which = rest[4..].Trim();
                    var stop = which.Equals("all", StringComparison.OrdinalIgnoreCase) || which == "" ? presets.Where(p => Farm.IsRunning(p.Id)).ToList() : presets.Where(p => p.Name.Equals(which, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (stop.Count == 0) { await Say(chat, "No running farm called that.", ct); return; }
                    foreach (var p in stop) Farm.Stop(p.Id);
                    await Say(chat, "Stopped " + string.Join(", ", stop.Select(p => p.Name)) + " and closed their Robloxes.", ct); return;
                }
                var f = Farm.Find(rest);
                if (f == null) { await Say(chat, "No farm called that. /farm lists them.", ct); return; }
                try { Farm.Start(f.Id); await Say(chat, $"Starting {f.Name} ({f.Accounts.Count} accounts).", ct); } catch (Exception e) { await Say(chat, "Couldn't start it: " + e.Message, ct); }
                return;
            }
            case "/run": {
                if (rest == "") { await Say(chat, "Send: /run [@name|all] print('hi')", ct); return; }
                string account = "";
                if (rest.StartsWith('@') || rest.StartsWith("all ", StringComparison.OrdinalIgnoreCase)) { var sp = rest.Split(' ', 2); account = sp[0].TrimStart('@'); rest = sp.Length > 1 ? sp[1] : ""; }
                var args = new JsonObject { ["source"] = rest.Trim().Trim('`'), ["wait_seconds"] = 3 };
                if (account != "") args["account"] = account;
                await Say(chat, TextOf(await Mcp.Call("execute_script", args)), ct); return;
            }
            case "/screenshot": case "/shot": {
                var args = new JsonObject { ["max_width"] = 1280 };
                if (rest != "") args["account"] = rest.TrimStart('@');
                else { await PickRunning(chat, "S", "Which Roblox?", false, ct); return; }
                var r = await Mcp.Call("screenshot_instance", args);
                var img = (r["content"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => c.Str("type") == "image");
                if (img == null) { await Say(chat, TextOf(r), ct); return; }
                await Photo(chat, Convert.FromBase64String(img.Str("data")), rest == "" ? "" : rest, ct); return;
            }
            default: await Say(chat, "I don't know that one. Send /help", ct); return;
        }
    }

    /* ---------- buttons (inline keyboards) ---------- */
    static JsonObject Btn(string text, string data) => new() { ["text"] = text, ["callback_data"] = data };
    static JsonArray Rows(IEnumerable<JsonObject> buttons, int per) {
        var rows = new JsonArray(); JsonArray? row = null;
        foreach (var b in buttons) { if (row == null || row.Count >= per) { row = new JsonArray(); rows.Add(row); } row.Add(b); }
        return rows;
    }
    static async Task Ask(long chat, string text, JsonArray rows, CancellationToken ct, long editId = 0) {
        var body = new JsonObject { ["chat_id"] = chat, ["text"] = text, ["reply_markup"] = new JsonObject { ["inline_keyboard"] = rows } };
        if (editId != 0) { body["message_id"] = editId; await Post("editMessageText", body, ct); } else await Post("sendMessage", body, ct);
    }
    /// what's running now: the list Rhyolite already has if it's recent, otherwise a fresh one (bounded)
    static async Task<List<Proc>> Running() {
        if (Manager.Peek() is { } l) return l;
        var t = Task.Run(Manager.List);
        return await Task.WhenAny(t, Task.Delay(3000)) == t ? await t : new();
    }
    // (read straight from the saved accounts: going through the AI-control layer for a list of names held every tap up)
    static async Task PickAccount(long chat, CancellationToken ct, long edit = 0) {
        var list = AccountStore.All();
        if (list.Count == 0) { await Say(chat, "No saved accounts. Add them in Rhyolite's Accounts tab.", ct); return; }
        var on = (await Running()).Where(p => p.HasWindow || p.Headless).Select(p => p.UserId).ToHashSet();
        var buttons = list.Select(a => Btn((on.Contains(a.UserId) ? "🟢 " : a.Expired ? "🔴 " : "") + (a.Display != "" ? a.Display : a.Name), "L|" + a.UserId)).ToList();
        var rows = Rows(buttons, 2);
        rows.Add(new JsonArray(Btn("▶️ All accounts", "L|all")));
        await Ask(chat, "Who should I start? (🟢 already running)", rows, ct, edit);
    }
    static async Task PickGame(long chat, long edit, string who, string label, CancellationToken ct) {
        // (saved data, read here directly: waiting for the app's window to hand it over could stall this for seconds)
        List<(long place, string name)> games; try { games = Rhyolite.UI.AccountsPage.Games().Select(g => (g.place, g.name)).Distinct().Take(8).ToList(); } catch { games = new(); }
        var buttons = new List<JsonObject> { Btn("🎮 Usual game", "G|" + who + "|0") };
        buttons.AddRange(games.Select(g => Btn(g.name.Length > 28 ? g.name[..28] + "…" : g.name, "G|" + who + "|" + g.place)));
        await Ask(chat, "Start " + label + " in which game? (send /launch " + (who == "all" ? "all" : label) + " <place ID or link> for another)", Rows(buttons, 1), ct, edit);
    }
    static async Task PickRunning(long chat, string kind, string text, bool all, CancellationToken ct) {
        var list = (await Running()).Where(p => p.HasWindow || p.Headless).ToList();
        if (list.Count == 0) { await Say(chat, "No Roblox is running.", ct); return; }
        var buttons = list.Select(p => Btn(p.Display != "" ? p.Display : p.Name != "" ? p.Name : "Roblox " + p.Pid, kind + "|" + p.Pid)).ToList();
        var rows = Rows(buttons, 2);
        if (all) rows.Add(new JsonArray(Btn("⏹ All of them", kind + "|all")));
        await Ask(chat, text, rows, ct);
    }

    static async Task Button(JsonObject q, CancellationToken ct) {
        var msg = q["message"] as JsonObject; long chat = msg?["chat"]?["id"]?.GetValue<long>() ?? 0; long mid = msg?.Long("message_id") ?? 0;
        var data = q.Str("data");
        var bsw = System.Diagnostics.Stopwatch.StartNew();
        try { await Post("answerCallbackQuery", new JsonObject { ["callback_query_id"] = q.Str("id") }, ct); } catch { }
        Log($"  button {data}: tap acknowledged after {bsw.ElapsedMilliseconds} ms (window answers in {await WindowLag()})");
        try { await ButtonWork(q, msg, chat, mid, data, ct); } finally { Log($"  button {data}: done in {bsw.ElapsedMilliseconds} ms"); }
    }
    static async Task ButtonWork(JsonObject q, JsonObject? msg, long chat, long mid, string data, CancellationToken ct) {
        if (chat == 0 || !Chats.Any(c => c.id == chat)) return;
        _ = Post("sendChatAction", new JsonObject { ["chat_id"] = chat, ["action"] = p0(data) == "S" ? "upload_photo" : "typing" }, ct);
        var p = data.Split('|');
        try {
            switch (p[0]) {
                case "L": {
                    string label = p[1] == "all" ? "every account" : await AccountName(p[1]);
                    await PickGame(chat, mid, p[1], label, ct); return;
                }
                case "G": {
                    var args = new JsonObject { ["accounts"] = new JsonArray((JsonNode)(p[1] == "all" ? "all" : p[1])) };
                    if (p.Length > 2 && p[2] != "0") args["place_id"] = p[2];
                    var who = p[1] == "all" ? "every account" : await AccountName(p[1]);
                    var where = p.Length > 2 && p[2] != "0" ? Rhyolite.UI.AccountsPage.Games().FirstOrDefault(g => g.place.ToString() == p[2]).name ?? p[2] : "the usual game";
                    await Edit(chat, mid, $"Starting {who} in {where}…", ct);
                    await Edit(chat, mid, Friendly(TextOf(await Mcp.Call("launch_accounts", args))), ct); return;
                }
                case "C": {
                    var args = p[1] == "all" ? new JsonObject { ["all"] = true } : new JsonObject { ["pids"] = new JsonArray((JsonNode)long.Parse(p[1])) };
                    await Edit(chat, mid, TextOf(await Mcp.Call("close_instances", args)), ct); return;
                }
                case "R": { // rejoin a kicked account (in the game it was in)
                    var uid = long.Parse(p[1]);
                    var acc = AccountStore.All().FirstOrDefault(a => a.UserId == uid) ?? throw new Exception("That account isn't saved any more");
                    var place = History.Events(1).FirstOrDefault(e => e.User == uid && e.Place != 0)?.Place ?? 0;
                    var run = (await Running()).FirstOrDefault(x => x.UserId == uid);
                    if (run != null && place == 0) place = run.PlaceId;
                    if (run != null) await Edit(chat, mid, await Rejoin.Join(run.Pid, uid, place != 0 ? place : run.PlaceId) + " " + (acc.Display != "" ? acc.Display : acc.Name) + "…", ct);
                    else { await AccountLauncher.Start(acc, place); await Edit(chat, mid, "Starting " + (acc.Display != "" ? acc.Display : acc.Name) + " again…", ct); }
                    return;
                }
                case "X": { // close a kicked account's Roblox (and leave it closed)
                    var uid = long.Parse(p[1]); int n = 0;
                    foreach (var x in (await Running()).Where(x => x.UserId == uid)) { Manager.Kill(x.Pid); n++; }
                    await Edit(chat, mid, n > 0 ? "Closed it." : "It wasn't running.", ct); return;
                }
                case "S": {
                    var r = await Mcp.Call("screenshot_instance", new JsonObject { ["pid"] = long.Parse(p[1]), ["max_width"] = 1280 });
                    var img = (r["content"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => c.Str("type") == "image");
                    if (img == null) await Say(chat, TextOf(r), ct); else await Photo(chat, Convert.FromBase64String(img.Str("data")), "", ct);
                    return;
                }
            }
        } catch (Exception e) { Problem("button: " + e.Message); try { await Say(chat, "⚠️ " + e.Message, ct); } catch { } }
    }
    static string p0(string d) => d.Split('|')[0];
    static async Task Edit(long chat, long mid, string text, CancellationToken ct) =>
        await Post("editMessageText", new JsonObject { ["chat_id"] = chat, ["message_id"] = mid, ["text"] = text == "" ? "(nothing)" : text[..Math.Min(4000, text.Length)] }, ct);
    static Task<string> AccountName(string userId) {
        var a = AccountStore.All().FirstOrDefault(x => x.UserId.ToString() == userId);
        return Task.FromResult(a == null ? userId : a.Display != "" ? a.Display : a.Name);
    }
    /// launch results read nicely ("started" -> ✅)
    static string Friendly(string t) => string.Join("\n", t.Split('\n').Where(l => !l.StartsWith("(")).Select(l => l.EndsWith(": started") ? "✅ " + l[..^9] + " is starting" : "⚠️ " + l));

    static JsonNode? Json(JsonObject r) { var t = TextOf(r); try { return JsonNode.Parse(t); } catch { return null; } }
    static string TextOf(JsonObject r) => string.Join("\n", (r["content"] as JsonArray ?? new()).OfType<JsonObject>().Where(c => c.Str("type") == "text").Select(c => c.Str("text")));

    public static string LastProblem { get; private set; } = "";
    static async Task Post(string method, JsonObject body, CancellationToken ct) {
        for (int attempt = 0; attempt < 4; attempt++) {
            var psw = System.Diagnostics.Stopwatch.StartNew();
            using var tcts = CancellationTokenSource.CreateLinkedTokenSource(ct); tcts.CancelAfter(TimeSpan.FromSeconds(attempt == 0 ? 6 : 10)); // (normally ~50-300 ms)
            try {
                using var res = await http.PostAsync(Api(method), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), tcts.Token);
                if (method != "sendChatAction" || psw.ElapsedMilliseconds > 1500 || !res.IsSuccessStatusCode) Log($"    {method}{(attempt > 0 ? " (try " + (attempt + 1) + ")" : "")}: {(int)res.StatusCode} in {psw.ElapsedMilliseconds} ms");
                if (res.IsSuccessStatusCode) return;
                var text = await res.Content.ReadAsStringAsync(ct);
                if ((int)res.StatusCode == 429) { // too fast: Telegram says how long to wait
                    int wait = (JsonNode.Parse(text)?["parameters"]?["retry_after"]?.GetValue<int>() ?? 2);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait, 1, 30)), ct); continue;
                }
                if (text.Contains("message is not modified")) return;
                Problem(method + ": " + text); return;
            } catch (Exception e) when (!ct.IsCancellationRequested) { Log($"    {method} FAILED after {psw.ElapsedMilliseconds} ms: {Why(e)}"); Problem(method + ": " + e.Message); await Task.Delay(100, ct); }
        }
    }
    static string Short(string t, int n = 60) { t = t.Replace("\n", " ").Replace("\r", ""); return t.Length > n ? t[..n] + "…" : t; }
    static void Problem(string p) { Log("  problem: " + Short(p, 200)); LastProblem = DateTime.Now.ToString("HH:mm:ss") + " " + (p.Length > 200 ? p[..200] : p); try { Changed?.Invoke(); } catch { } }
    static async Task Say(long chat, string text, CancellationToken ct) {
        if (text == "") text = "(nothing)";
        for (int i = 0; i < text.Length; i += 4000) await Post("sendMessage", new JsonObject { ["chat_id"] = chat, ["text"] = text.Substring(i, Math.Min(4000, text.Length - i)) }, ct);
    }
    static async Task Photo(long chat, byte[] jpeg, string caption, CancellationToken ct) {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(chat.ToString()), "chat_id");
        if (caption != "") form.Add(new StringContent(caption), "caption");
        var file = new ByteArrayContent(jpeg); file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "photo", "roblox.jpg");
        using var pcts = CancellationTokenSource.CreateLinkedTokenSource(ct); pcts.CancelAfter(TimeSpan.FromSeconds(30));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { using var res = await http.PostAsync(Api("sendPhoto"), form, pcts.Token); Log($"    sendPhoto: {(int)res.StatusCode} in {sw.ElapsedMilliseconds} ms"); }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log($"    sendPhoto FAILED after {sw.ElapsedMilliseconds} ms: {Why(e)}"); throw; }
    }

    /// a message to every linked chat (the daily summary), whether notifications are on or not
    public static void Broadcast(string text) {
        if (!On || cts == null || Token == "") return;
        var ct = cts.Token; var chats = Chats;
        _ = Task.Run(async () => { foreach (var (id, _) in chats) try { await Say(id, text, ct); } catch { } });
    }

    /// Rhyolite's notifications go to linked chats too (if turned on)
    public static void Forward(string title, string text) {
        if (!On || !Notify || cts == null || Token == "") return;
        var ct = cts.Token; var chats = Chats;
        if (chats.Count == 0) return;
        // a kick / failed recovery: buttons to rejoin or close it from here
        var first = text.Split('\n')[0].Trim();
        var acc = title is "Kicked" or "Couldn't recover Roblox" or "Recover stopped" ? AccountStore.All().FirstOrDefault(a => first == a.Name || first == a.Display || first.StartsWith(a.Name + "'s") || first.StartsWith(a.Name + ":") || (a.Display != "" && first.StartsWith(a.Display))) : null;
        _ = Task.Run(async () => {
            foreach (var (id, _) in chats) try {
                var msg = title + (text != "" ? "\n" + text : "");
                if (acc != null) await Ask(id, msg, new JsonArray(new JsonArray(Btn("🔁 Rejoin", "R|" + acc.UserId), Btn("⏹ Close it", "X|" + acc.UserId))), ct);
                else await Say(id, msg, ct);
            } catch { }
        });
    }

    /* ---------- the grid and the stats ---------- */
    static async Task SendGrid(long chat, string caption, CancellationToken ct) {
        var (jpeg, count, missing) = await ShotGrid.Make(await Running());
        if (count == 0) { await Say(chat, "No Roblox is running.", ct); return; }
        if (jpeg == null) { await Say(chat, "Couldn't get a picture of any of them." + (ScreenMirror.MacPermissionNote() is { Length: > 0 } m ? " " + m : " (minimised windows can't be pictured)"), ct); return; }
        await Photo(chat, jpeg, (caption != "" ? caption + " · " : "") + $"{count} running" + (missing > 0 ? $" ({missing} couldn't be pictured)" : ""), ct);
    }
    static string TodayText() {
        var day = History.Days(1)[0].users; var ev = History.Events(1);
        if (day.Count == 0 && ev.Count == 0) return "Nothing farmed yet today.";
        var lines = new List<string> { $"📊 Today: {History.Hours(day.Values.Sum(d => d.Game))} in game", "" };
        foreach (var (u, d) in day.OrderByDescending(kv => kv.Value.Game)) {
            var k = ev.Count(e => e.User == u && e.Kind == "kick"); var c = ev.Count(e => e.User == u && e.Kind is "crash" or "frozen");
            var g = History.Gains(u, 1).Where(x => x.change != 0).Take(2).Select(x => $"{x.stat} {(x.change > 0 ? "+" : "")}{History.Short(x.change)}");
            lines.Add($"• {History.Name(u)}: {History.Hours(d.Game)}" + (k > 0 ? $", {k} kick{(k == 1 ? "" : "s")}" : "") + (c > 0 ? $", {c} crash{(c == 1 ? "" : "es")}" : "") + (g.Any() ? " · " + string.Join(", ", g) : ""));
        }
        return string.Join("\n", lines);
    }

    /// "Send a picture every N hours" (0 = off): the grid to every linked chat while Robloxes are running
    public static int ShotEvery { get => (int)Cfg.Num("shotEvery", 0); set { Cfg["shotEvery"] = value; Data.Save(); } }
    static bool shotLoop;
    static void StartShotLoop() {
        if (shotLoop) return; shotLoop = true;
        _ = Task.Run(async () => {
            var last = DateTime.UtcNow;
            while (true) {
                await Task.Delay(TimeSpan.FromMinutes(1));
                try {
                    if (ShotEvery <= 0 || !On || cts == null || DateTime.UtcNow - last < TimeSpan.FromHours(ShotEvery)) continue;
                    last = DateTime.UtcNow;
                    var ct = cts.Token;
                    if ((await Running()).Count(p => p.HasWindow || p.Headless) == 0) continue;
                    foreach (var (id, _) in Chats) try { await SendGrid(id, "⏰ Scheduled picture", ct); } catch { }
                } catch { }
            }
        });
    }
}
