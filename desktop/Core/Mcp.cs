using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.AspNetCore.Http;
using Rhyolite.UI;
namespace Rhyolite.Core;

/// RhyoliteMcp: an MCP server (Model Context Protocol) inside the app, so an AI app (Claude Desktop, Claude Code,
/// Cursor...) can run Rhyolite when asked: launch accounts, see and close Robloxes, set their limits, the graphics
/// settings, install Roblox versions, update / minimise / close the app, look at a Roblox and click in it.
///
/// Two ways in:
///   http://127.0.0.1:47821/mcp       (Streamable HTTP, JSON replies) with the header "Authorization: Bearer <key>"
///   RhyoliteLoader.exe --mcp         (stdio, for apps that start their MCP servers themselves): passes each message
///                                     to the running app (starting it if it isn't), key included
/// Only this PC can reach it (localhost), web pages can't (Origin check), and only with the key.
public static class Mcp {
    public const string Name = "RhyoliteMcp";
    static string KeyPath => Paths.File("mcp-key.txt");

    /// the key MCP apps need (made the first time)
    public static string Key {
        get {
            try { var k = File.ReadAllText(KeyPath).Trim(); if (k.Length >= 16) return k; } catch { }
            var n = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
            try { File.WriteAllText(KeyPath, n); } catch { }
            return n;
        }
    }
    public static bool On { get => !(Data.Options["mcpOff"]?.GetValue<bool>() ?? false); set { Data.Options["mcpOff"] = !value; Data.Save(); } }
    public static string Url => $"http://127.0.0.1:{Server.Port}/mcp";
    /// makes the key now, so the stdio bridge and the app agree from the start
    public static void Prepare() { _ = Key; }
    public static string Exe => Environment.ProcessPath ?? "RhyoliteLoader.exe";

    /* ======================= HTTP ======================= */
    public static async Task Serve(HttpContext c) {
        var origin = c.Request.Headers.Origin.ToString().Trim().ToLowerInvariant();
        if (origin != "" && (origin == "null" || origin.StartsWith("http"))) { c.Response.StatusCode = 403; return; }
        if (!On) { c.Response.StatusCode = 503; await c.Response.WriteAsync("RhyoliteMcp is switched off in Rhyolite > Settings"); return; }
        var auth = c.Request.Headers.Authorization.ToString();
        var given = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : c.Request.Query["key"].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(Key))) { c.Response.StatusCode = 401; return; }
        if (c.Request.Method != "POST") { c.Response.StatusCode = 405; return; }
        JsonNode? body;
        try { body = await JsonNode.ParseAsync(c.Request.Body); } catch { c.Response.StatusCode = 400; return; }
        JsonNode? reply;
        if (body is JsonArray batch) {
            var outs = new JsonArray();
            foreach (var m in batch.OfType<JsonObject>()) if (await Handle(m) is { } r) outs.Add(r);
            reply = outs.Count == 0 ? null : outs;
        } else reply = body is JsonObject o ? await Handle(o) : Err(null, -32600, "Invalid request");
        if (reply == null) { c.Response.StatusCode = 202; return; }
        c.Response.ContentType = "application/json";
        await c.Response.WriteAsync(reply.ToJsonString());
    }

    static JsonObject Err(JsonNode? id, int code, string msg) => new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = msg } };
    static JsonObject Ok(JsonNode? id, JsonNode result) => new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result };

    static async Task<JsonObject?> Handle(JsonObject m) {
        var id = m["id"]; var method = m.Str("method");
        if (id == null) return null; // a notification (initialized, cancelled...)
        try {
            switch (method) {
                case "initialize":
                    return Ok(id, new JsonObject {
                        ["protocolVersion"] = m["params"]?["protocolVersion"]?.GetValue<string>() ?? "2025-06-18",
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                        ["serverInfo"] = new JsonObject { ["name"] = Name, ["title"] = "Rhyolite", ["version"] = App.Version },
                        ["instructions"] = "Controls the Rhyolite app on this PC: Roblox accounts, running Roblox instances (each one is a 'pid'), their limits and graphics settings, Roblox installs, and the app itself. Call list_accounts / list_instances first to get names and pids.",
                    });
                case "ping": return Ok(id, new JsonObject());
                case "tools/list": return Ok(id, new JsonObject { ["tools"] = new JsonArray(Tools.Select(t => (JsonNode)t.Spec()).ToArray()) });
                case "tools/call": {
                    var name = m["params"]?["name"]?.GetValue<string>() ?? "";
                    var args = m["params"]?["arguments"] as JsonObject ?? new JsonObject();
                    var tool = Tools.FirstOrDefault(t => t.Name == name);
                    if (tool == null) return Err(id, -32602, "Unknown tool: " + name);
                    try { return Ok(id, await tool.Run(args)); }
                    catch (Exception e) { return Ok(id, Text(e.Message, true)); }
                }
                default: return Err(id, -32601, "Method not found: " + method);
            }
        } catch (Exception e) { return Err(id, -32603, e.Message); }
    }

    /// runs one of the tools from inside the app (the Telegram bot uses the same actions as AI apps)
    public static async Task<JsonObject> Call(string name, JsonObject args) {
        var tool = Tools.FirstOrDefault(t => t.Name == name) ?? throw new Exception("Unknown action: " + name);
        try { return await tool.Run(args); } catch (Exception e) { return Text(e.Message, true); }
    }

    /* ======================= stdio (RhyoliteLoader.exe --mcp) ======================= */
    public static int Bridge() {
        // the raw pipes: this is a window program, it has no console (setting the console's encoding would throw)
        var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        var stderr = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
        try { return BridgeLoop(stdin, stdout, stderr); }
        catch (Exception e) { try { stderr.WriteLine("RhyoliteMcp: " + e); } catch { } return 1; }
    }
    static int BridgeLoop(StreamReader stdin, StreamWriter stdout, StreamWriter stderr) {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        bool started = false;
        async Task<string?> Post(string line) {
            for (int attempt = 0; ; attempt++) {
                try {
                    var req = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new StringContent(line, Encoding.UTF8, "application/json") };
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
                    req.Headers.Accept.ParseAdd("application/json");
                    var r = await http.SendAsync(req);
                    if ((int)r.StatusCode == 202 || (int)r.StatusCode == 204) return null;
                    var text = await r.Content.ReadAsStringAsync();
                    if (!r.IsSuccessStatusCode) throw new Exception(text != "" ? text : "Rhyolite answered " + (int)r.StatusCode);
                    return text;
                } catch (HttpRequestException) when (attempt < 60) {
                    // Rhyolite isn't running: start it, and wait for it
                    if (!started) { started = true; try { Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false }); } catch { } }
                    await Task.Delay(500);
                }
            }
        }
        string? line;
        stderr.WriteLine("RhyoliteMcp: passing messages to Rhyolite at " + Url);
        while ((line = stdin.ReadLine()) != null) {
            if (line.Trim() == "") continue;
            JsonNode? id = null;
            try { id = JsonNode.Parse(line)?["id"]?.DeepClone(); } catch { }
            string? reply;
            try { reply = Post(line).GetAwaiter().GetResult(); }
            catch (Exception e) { stderr.WriteLine("RhyoliteMcp: " + e.Message); reply = id == null ? null : Err(id, -32603, "Couldn't reach Rhyolite: " + e.Message).ToJsonString(); }
            if (reply == null) continue;
            stdout.Write(reply.Replace("\r", "").Replace("\n", "") + "\n");
        }
        return 0;
    }

    /// the config other apps use to start it, e.g. for Claude Desktop's claude_desktop_config.json
    public static JsonObject ServerConfig() => new() { ["command"] = Exe, ["args"] = new JsonArray("--mcp") };

    /// every place Claude Desktop may keep its settings: the normal install, and the Microsoft Store / MSIX install
    /// (which keeps its own copy under Packages, even when the normal folder also exists)
    static List<string> ClaudeDirs() {
        var l = new List<string>();
        if (OperatingSystem.IsWindows()) {
            l.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"));
            var pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            try { if (Directory.Exists(pk)) foreach (var d in Directory.GetDirectories(pk, "*Claude*")) l.Add(Path.Combine(d, "LocalCache", "Roaming", "Claude")); } catch { }
        } else if (OperatingSystem.IsMacOS()) l.Add(Path.Combine(Paths.Home, "Library", "Application Support", "Claude"));
        else l.Add(Path.Combine(Paths.Home, ".config", "Claude"));
        return l;
    }

    /// adds RhyoliteMcp to Claude Desktop's settings, in every copy of them (it shows up after Claude Desktop is
    /// fully quit and opened again). Returns the files changed.
    public static List<string> AddToClaudeDesktop() {
        // Claude Desktop writes its settings back when it quits, over anything changed while it ran: so it's closed
        // first (straight away, so it doesn't save over this), the settings changed, then it's opened again
        var running = Process.GetProcessesByName("Claude").Concat(Process.GetProcessesByName("claude")).Where(p => { try { var f = p.MainModule?.FileName ?? ""; return f.Contains("AnthropicClaude", StringComparison.OrdinalIgnoreCase) || f.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase) || f.Contains("Claude.app", StringComparison.OrdinalIgnoreCase); } catch { return false; } }).ToList(); // the desktop app only, never Claude Code
        string? relaunch = null;
        foreach (var p in running) { try { relaunch ??= p.MainModule?.FileName; } catch { } try { p.Kill(true); } catch { } }
        var killed = running.Count;
        foreach (var p in running) try { p.WaitForExit(5000); } catch { }
        try { var r = Write(); LastSetup = $"Claude Desktop closed: {killed} process(es) · reopened: {relaunch ?? "no"}\n" + LastSetup + "\n" + AddToClaudeSettings(); return r; }
        finally {
            if (relaunch != null) try { Process.Start(new ProcessStartInfo(relaunch) { UseShellExecute = true }); } catch { }
            AddToClaudeCode();
        }
    }
    /// the Desktop app's "Local MCP servers" (what Cowork and Code sessions use) come from ~/.claude/settings.json's
    /// mcpServers (where Roblox Studio puts its own); kept with everything else in that file, and backed up first
    static string AddToClaudeSettings() {
        try {
            var dir = Path.Combine(Paths.Home, ".claude");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            JsonObject cfg = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new() : new();
            if (File.Exists(file)) File.Copy(file, file + ".rhyolite-backup", true);
            if (cfg["mcpServers"] is not JsonObject servers) cfg["mcpServers"] = servers = new JsonObject();
            servers[Name] = new JsonObject { ["type"] = "stdio", ["command"] = Exe, ["args"] = new JsonArray("--mcp") };
            File.WriteAllText(file, Pretty(cfg));
            return "wrote: " + file;
        } catch (Exception e) { return "couldn't write ~/.claude/settings.json: " + e.Message; }
    }
    /// Claude Code (and the Desktop app's Code tab) keeps its own list in ~/.claude.json
    static void AddToClaudeCode() {
        try {
            var file = Path.Combine(Paths.Home, ".claude.json");
            if (!File.Exists(file) && !Directory.Exists(Path.Combine(Paths.Home, ".claude"))) return;
            JsonObject cfg = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new() : new();
            if (cfg["mcpServers"] is not JsonObject servers) cfg["mcpServers"] = servers = new JsonObject();
            servers[Name] = new JsonObject { ["type"] = "stdio", ["command"] = Exe, ["args"] = new JsonArray("--mcp"), ["env"] = new JsonObject() };
            File.WriteAllText(file, cfg.ToJsonString());
        } catch { }
    }
    /// what Claude Desktop's own logs say about RhyoliteMcp (and its config): why it is or isn't loading it
    public static string ClaudeLogs() {
        var lines = new List<string>();
        foreach (var d in ClaudeDirs()) {
            var logs = Path.Combine(d, "logs");
            if (!Directory.Exists(logs)) continue;
            foreach (var f in Directory.GetFiles(logs, "*.log").OrderByDescending(File.GetLastWriteTime).Take(8)) {
                try {
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var r = new StreamReader(fs);
                    var all = r.ReadToEnd().Split('\n');
                    foreach (var l in all.TakeLast(4000).Where(l => l.Contains("Rhyolite", StringComparison.OrdinalIgnoreCase) || l.Contains("claude_desktop_config", StringComparison.OrdinalIgnoreCase) || (l.Contains("mcp", StringComparison.OrdinalIgnoreCase) && (l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.Contains("invalid", StringComparison.OrdinalIgnoreCase) || l.Contains("skip", StringComparison.OrdinalIgnoreCase)))).TakeLast(25))
                        lines.Add(Path.GetFileName(f) + ": " + l.Trim());
                } catch { }
            }
        }
        return lines.Count == 0 ? "Nothing about RhyoliteMcp in Claude Desktop's logs" : string.Join("\n", lines.TakeLast(40));
    }

    /// what the last "Add to Claude Desktop" did, shown under the button
    public static string LastSetup = "";

    static List<string> Write() {
        var log = new List<string>();
        var dirs = ClaudeDirs();
        // one list of servers from every copy (so whichever copy Claude reads keeps everything already in any of them)
        var merged = new JsonObject();
        JsonObject? baseCfg = null;
        foreach (var d in dirs) {
            var f = Path.Combine(d, "claude_desktop_config.json");
            if (!File.Exists(f)) { log.Add("none: " + f); continue; }
            try {
                var c = JsonNode.Parse(File.ReadAllText(f)) as JsonObject;
                log.Add((c?["mcpServers"] is JsonObject ms ? "has " + string.Join(", ", ms.Select(kv => kv.Key)) : "no servers") + ": " + f);
                baseCfg ??= c;
                if (c?["mcpServers"] is JsonObject m) foreach (var kv in m) if (!merged.ContainsKey(kv.Key) && kv.Value != null) merged[kv.Key] = kv.Value.DeepClone();
            } catch (Exception e) { log.Add("couldn't read (" + e.Message + "): " + f); }
        }
        merged[Name] = ServerConfig();
        // every copy that exists, plus the Store version's own folder when that's installed
        var targets = dirs.Where(d => Directory.Exists(d) || Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(d)!)!)!)).ToList();
        if (targets.Count == 0) targets.Add(dirs[0]);
        var done = new List<string>();
        foreach (var dir in targets) {
            var file = Path.Combine(dir, "claude_desktop_config.json");
            try {
                Directory.CreateDirectory(dir);
                JsonObject cfg = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new() : (JsonObject?)baseCfg?.DeepClone() ?? new();
                if (File.Exists(file)) File.Copy(file, file + ".bak", true);
                cfg["mcpServers"] = merged.DeepClone();
                File.WriteAllText(file, Pretty(cfg));
                done.Add(file); log.Add("wrote: " + file);
            } catch (Exception e) { log.Add("couldn't write (" + e.Message + "): " + file); }
        }
        LastSetup = string.Join("\n", log);
        try { File.WriteAllText(Paths.File("mcp-setup.txt"), DateTime.Now + "\n" + LastSetup); } catch { }
        if (done.Count == 0) throw new Exception("Couldn't write Claude Desktop's settings: " + LastSetup);
        return done;
    }

    /// RhyoliteMcp as a Claude Desktop extension (.mcpb): opening it (or dragging it onto Claude Desktop's
    /// Settings > Extensions) installs it with one click. It's a few lines of JavaScript (Claude Desktop runs
    /// them itself) that start this program with --mcp. Saved next to the program; returns its path.
    public static string MakeExtension() {
        var outPath = Path.Combine(Path.GetDirectoryName(Exe) ?? Paths.AppData, "RhyoliteMcp.mcpb");
        var exeJs = JsonValue.Create(Exe)!.ToJsonString();
        var manifest = new JsonObject {
            ["manifest_version"] = "0.2", ["name"] = "rhyolitemcp", ["display_name"] = "RhyoliteMcp", ["version"] = App.Version,
            ["description"] = "Control Rhyolite: launch Roblox accounts, see and close Robloxes, set their limits and graphics, install Roblox versions, update or close the app.",
            ["author"] = new JsonObject { ["name"] = "PollutedHub" },
            ["server"] = new JsonObject { ["type"] = "node", ["entry_point"] = "server/index.js",
                ["mcp_config"] = new JsonObject { ["command"] = "node", ["args"] = new JsonArray("${__dirname}/server/index.js") } },
            ["tools"] = new JsonArray(Tools.Select(t => (JsonNode)new JsonObject { ["name"] = t.Name, ["description"] = t.Description }).ToArray()),
            ["compatibility"] = new JsonObject { ["platforms"] = new JsonArray("win32", "darwin", "linux") },
        };
        // the messages go straight to the running app over 127.0.0.1 (Node does the pipes; nothing for the exe to
        // get wrong); if Rhyolite isn't running it's started (through Explorer on Windows, so it runs as itself,
        // not inside Claude's app container)
        string J(string v) => JsonValue.Create(v)!.ToJsonString();
        var js = $$"""
// RhyoliteMcp: passes Claude's MCP messages to the Rhyolite app on this computer
const fs = require('fs'), { spawn } = require('child_process'), readline = require('readline');
const EXE = {{J(Exe)}}, KEYFILE = {{J(KeyPath)}}, URL = {{J(Url)}};
const key = () => { try { return fs.readFileSync(KEYFILE, 'utf8').trim(); } catch { return ''; } };
let started = false;
function startRhyolite() {
  if (started) return; started = true;
  console.error("RhyoliteMcp: Rhyolite isn't running, starting it");
  try {
    if (process.platform === 'win32') spawn('explorer.exe', [EXE], { detached: true, stdio: 'ignore' }).unref();
    else spawn(EXE, [], { detached: true, stdio: 'ignore' }).unref();
  } catch (e) { console.error("RhyoliteMcp: couldn't start Rhyolite: " + e.message); }
}
async function post(body) {
  for (let i = 0; i < 80; i++) {
    let r;
    try {
      r = await fetch(URL, { method: 'POST', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json', 'Authorization': 'Bearer ' + key() }, body });
    } catch (e) { startRhyolite(); await new Promise(res => setTimeout(res, 500)); continue; }
    if (r.status === 202 || r.status === 204) return null;
    const text = await r.text();
    if (!r.ok) throw new Error(text || ('Rhyolite answered ' + r.status));
    return text;
  }
  throw new Error("Rhyolite didn't start (" + EXE + ')');
}
let chain = Promise.resolve();
const rl = readline.createInterface({ input: process.stdin });
rl.on('line', line => {
  if (!line.trim()) return;
  chain = chain.then(async () => {
    let id = null; try { id = JSON.parse(line).id ?? null; } catch {}
    try { const out = await post(line); if (out) process.stdout.write(out.replace(/\r?\n/g, '') + '\n'); }
    catch (e) {
      console.error('RhyoliteMcp: ' + e.message);
      if (id !== null) process.stdout.write(JSON.stringify({ jsonrpc: '2.0', id, error: { code: -32603, message: 'Rhyolite: ' + e.message } }) + '\n');
    }
  });
});
rl.on('close', () => chain.then(() => process.exit(0)));
console.error('RhyoliteMcp: talking to Rhyolite at ' + URL);

""";
        if (File.Exists(outPath)) File.Delete(outPath);
        using (var zip = System.IO.Compression.ZipFile.Open(outPath, System.IO.Compression.ZipArchiveMode.Create)) {
            void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(text); }
            Add("manifest.json", Pretty(manifest));
            Add("server/index.js", js);
        }
        return outPath;
    }

    /* ======================= the tools ======================= */
    sealed record Tool(string Name, string Description, JsonObject Props, string[] Required, Func<JsonObject, Task<JsonObject>> Run) {
        public JsonObject Spec() => new() {
            ["name"] = Name, ["description"] = Description,
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = Props.DeepClone(), ["required"] = new JsonArray(Required.Select(r => (JsonNode)r).ToArray()) },
        };
    }
    static JsonObject P(params (string name, string type, string desc)[] ps) {
        var o = new JsonObject();
        foreach (var (n, t, d) in ps) {
            var s = new JsonObject { ["description"] = d };
            if (t.EndsWith("[]")) { s["type"] = "array"; s["items"] = new JsonObject { ["type"] = t[..^2] }; } else s["type"] = t;
            o[n] = s;
        }
        return o;
    }
    static JsonObject Text(string s, bool error = false) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = s }), ["isError"] = error };
    static JsonObject Json(JsonNode n) => Text(Pretty(n));
    /// indented JSON text (written directly: no serializer options needed)
    public static string Pretty(JsonNode n) {
        using var ms = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(ms, new System.Text.Json.JsonWriterOptions { Indented = true })) n.WriteTo(w);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
    static JsonNode? Val(object? v) => v switch { bool b => b, int i => i, long l => l, double d => d, string s => s, null => null, _ => v.ToString() };
    static JsonObject Props(object o) {
        var r = new JsonObject();
        foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)) if (p.CanRead && p.GetIndexParameters().Length == 0) r[p.Name] = Val(p.GetValue(o));
        return r;
    }
    // bounded: a heavy redraw on the window's own thread (Accounts refreshing, a page rebuilding) could otherwise
    // hold one of these up indefinitely, which is what made Telegram/AI commands "sometimes take ages" — now they
    // fail fast instead, after a few seconds, rather than hang with no word back at all
    static async Task<T> UI<T>(Func<T> f) {
        var t = Dispatcher.UIThread.InvokeAsync(f).GetTask();
        if (await Task.WhenAny(t, Task.Delay(4000)) != t) throw new Exception("Rhyolite's window is busy right now, try again in a moment");
        return await t;
    }
    static async Task UI(Action f) {
        var t = Dispatcher.UIThread.InvokeAsync(f).GetTask();
        if (await Task.WhenAny(t, Task.Delay(4000)) != t) throw new Exception("Rhyolite's window is busy right now, try again in a moment");
        await t;
    }
    // a screenshot or a click waits on PrintWindow/SendInput actually reaching the Roblox window, which (like
    // moving or hiding it) needs that window's own thread to pump messages — a stuttering, heavily CPU-limited
    // one can take a while. Bounded so a single slow instance can't make the command hang indefinitely.
    static async Task<T> Bounded<T>(Func<Task<T>> f, T onTimeout, int ms = 6000) {
        var t = f();
        return await Task.WhenAny(t, Task.Delay(ms)) == t ? await t : onTimeout;
    }

    static string AccName(SavedAccount a) => U.Clean(a.Display != "" ? a.Display : a.Name);
    /// an account by user id, @name or display name (any case)
    static SavedAccount FindAccount(string q) {
        q = q.Trim().TrimStart('@');
        var all = AccountStore.All();
        return (long.TryParse(q, out var id) ? all.FirstOrDefault(a => a.UserId == id) : null)
            ?? all.FirstOrDefault(a => a.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(a => a.Display.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Display.Contains(q, StringComparison.OrdinalIgnoreCase))
            ?? throw new Exception("No saved account matches \"" + q + "\". list_accounts shows them.");
    }
    static List<Proc> Running() => Manager.List().Where(p => p.HasWindow || p.Headless).ToList();
    /// a running Roblox by pid, or by its account's name
    static Proc FindProc(JsonObject a) {
        var list = Running();
        if (a["pid"] is JsonNode pn && uint.TryParse(pn.ToString(), out var pid)) return list.FirstOrDefault(p => p.Pid == pid) ?? throw new Exception("No running Roblox with pid " + pid);
        var name = a.Str("account").TrimStart('@');
        if (name != "") return list.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Display.Equals(name, StringComparison.OrdinalIgnoreCase) || p.UserId.ToString() == name)
            ?? throw new Exception("No running Roblox for " + name);
        if (list.Count == 1) return list[0];
        throw new Exception("Say which Roblox: pid (from list_instances) or account");
    }
    static JsonObject ProcJson(Proc p) => new() {
        ["pid"] = p.Pid, ["account"] = p.Name, ["display"] = p.Display, ["userId"] = p.UserId, ["game"] = p.Game, ["placeId"] = p.PlaceId,
        ["focused"] = p.Focused, ["headless"] = p.Headless, ["muted"] = Mute.IsMuted(p.Pid), ["fps"] = p.Fps, ["cpuPercent"] = Math.Round(p.Cpu, 1), ["gpuPercent"] = Math.Round(p.Gpu, 1),
        ["ramMB"] = p.Ram >> 20, ["upMinutes"] = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - p.Started) / 60000, ["bridge"] = Manager.HasBridge(p.Pid),
        ["webclient"] = p.WebClient, ["webclientState"] = p.WebState,
        ["limits"] = new JsonObject { ["ramMB"] = p.RamLimit, ["cpuPercent"] = p.CpuLimit, ["mode"] = p.CpuMode, ["priority"] = p.Priority, ["cores"] = new JsonArray(p.Cores.Select(c => (JsonNode)c).ToArray()),
            ["autoClearEverySeconds"] = p.AutoEvery, ["autoClearToMB"] = p.AutoTarget, ["cpuCleaner"] = p.CpuClean, ["no3D"] = p.No3D },
    };

    static readonly List<Tool> Tools = new() {
        new("get_status", "Rhyolite's state: app version, whether an update is waiting, the window, how many accounts and Robloxes, and the game Launch goes to.", P(), [], async _ => {
            var up = Notifications.Update;
            var (place, job) = await UI(() => AccountsPage.CurrentTarget());
            var win = await UI(() => MainWindow.I is { } w ? (w.WindowState == WindowState.Minimized ? "minimised" : w.IsVisible ? "shown" : "hidden") : "none");
            return Json(new JsonObject {
                ["app"] = "Rhyolite", ["version"] = App.Version, ["os"] = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux",
                ["update"] = up == null ? "none known (check_update looks)" : up.Str("state") + (up["version"] != null ? " " + up.Str("version") : ""),
                ["window"] = win, ["accounts"] = AccountStore.All().Count, ["runningRoblox"] = Running().Count,
                ["launchTarget"] = new JsonObject { ["placeId"] = place, ["jobId"] = job, ["game"] = await UI(AccountsPage.CurrentLabel) },
            });
        }),

        new("list_accounts", "The saved Roblox accounts: user id, @name, display name, group, whether its login expired, and whether a Roblox is running for it.", P(), [], _ => {
            var run = Running();
            return Task.FromResult(Json(new JsonArray(AccountStore.All().Select(a => (JsonNode)new JsonObject {
                ["userId"] = a.UserId, ["name"] = a.Name, ["display"] = a.Display, ["group"] = a.Group, ["loginExpired"] = a.Expired,
                ["running"] = run.Any(p => p.UserId == a.UserId), ["lastUsed"] = a.LastUsed == default ? null : a.LastUsed.ToString("u"),
            }).ToArray())));
        }),

        new("list_instances", "The Roblox windows running on this PC: pid, account, game, FPS, CPU / GPU / RAM use, focused, headless, muted, and their limits.", P(), [], _ =>
            Task.FromResult(Json(new JsonArray(Running().Select(p => (JsonNode)ProcJson(p)).ToArray())))),

        new("launch_accounts", "Starts Roblox signed in as each account given (one after another, with the launch delay from the settings). Goes to place_id (and job_id, a server) if given, else to the game set for the account's group, or the game picked in Rhyolite's Accounts page.",
            P(("accounts", "string[]", "Accounts by @name, display name or user id; [\"all\"] for every account whose login hasn't expired"),
              ("place_id", "string", "Game place id, or a roblox.com game link (optional)"), ("job_id", "string", "A particular server's job id (optional)"),
              ("roblox_exe", "string", "A particular installed Roblox to use (the exe path from list_roblox_installs), or \"webclient\" to start them in the WebClient (needs a place; optional)")), ["accounts"], async a => {
            var names = (a["accounts"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x != "").ToList() ?? new();
            var list = names.Count == 1 && names[0].Equals("all", StringComparison.OrdinalIgnoreCase) ? AccountStore.All().Where(x => !x.Expired).ToList() : names.Select(FindAccount).ToList();
            if (list.Count == 0) throw new Exception("No accounts to launch");
            long place = a.Str("place_id") is { Length: > 0 } ps ? Launch.ParsePlace(ps) is > 0 and var pl ? pl : long.TryParse(ps, out var pp) ? pp : 0 : 0;
            string job = a.Str("job_id");
            bool perGroup = place == 0;
            string? exe = a.Str("roblox_exe") is { Length: > 0 } e ? (e.Equals("webclient", StringComparison.OrdinalIgnoreCase) ? WebClient.Marker : e) : null;
            var lines = new List<string>();
            for (int i = 0; i < list.Count; i++) {
                var acc = list[i];
                long pl2 = place; string jb2 = job;
                if (perGroup) { var t = await UI(() => AccountsPage.TargetFor(acc)); pl2 = t.place; if (jb2 == "") jb2 = t.job; }
                try { Remote.Notify("Launching Roblox", AccName(acc)); await AccountLauncher.Start(acc, pl2, jb2, exe); lines.Add(AccName(acc) + ": started"); }
                catch (Exception ex) { lines.Add(AccName(acc) + ": " + ex.Message); }
                if (i < list.Count - 1) await Task.Delay((int)(AccountSettings.Get().LaunchDelay * 1000));
            }
            await UI(() => AccountsPage.Refresh());
            return Text(string.Join("\n", lines) + (place != 0 ? $"\n(place {place})" : "\n(each account's group game, or the Accounts page game)"));
        }),

        new("execute_script", "Runs Luau code in Roblox, in the executor, through Rhyolite's bridge (like Execute in Rhyolite's script editor). Returns whether it ran, any error (with its line), and what it printed with print / warn. Needs the bridge running in that Roblox.",
            P(("source", "string", "The Luau code to run"),
              ("account", "string", "Which linked Roblox: @name, display name or user id. Leave out for the one shown in Rhyolite; \"all\" for every linked one"),
              ("wait_seconds", "number", "How long to keep collecting print / warn output after it starts (default 3, at most 30)"),
              ("show_in_editor", "boolean", "Also open the code as a tab in Rhyolite's script editor")), ["source"], async a => {
            var source = a.Str("source");
            if (source.Trim() == "") throw new Exception("No code given");
            var want = a.Str("account").Trim().TrimStart('@');
            var devs = Hub.Instance.Devices;
            var to = want == "" ? devs.Where(d => d.Active).ToList()
                : want.Equals("all", StringComparison.OrdinalIgnoreCase) ? devs
                : devs.Where(d => d.Player.Equals(want, StringComparison.OrdinalIgnoreCase) || d.Display.Equals(want, StringComparison.OrdinalIgnoreCase) || d.UserId.ToString() == want).ToList();
            if (to.Count == 0) throw new Exception(devs.Count == 0 ? "No Roblox is linked: run the bridge in the executor first" : "No linked Roblox matches " + want + " (linked: " + string.Join(", ", devs.Select(d => d.Player)) + ")");
            double wait = Math.Clamp(a["wait_seconds"] is JsonValue wv && wv.TryGetValue<double>(out var ws) ? ws : 3, 0, 30);
            if (a.Bool("show_in_editor")) await UI(() => { Rhyolite.UI.Editor.OpenCode("From AI", source); if (Rhyolite.UI.MainWindow.I is { } w) { w.S.View = "editor"; w.RenderAll(); } });
            var jobs = to.Select(d => (dev: d, tag: "mcp-" + Guid.NewGuid().ToString("N")[..12], started: new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously),
                done: new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously), output: new List<string>())).ToList();
            void On(Device dev, JsonObject m) {
                var tag = m.Str("tag"); var job = jobs.FirstOrDefault(j => j.tag == tag); if (job.tag == null) return;
                var type = m.Str("type");
                if (type == "output") { lock (job.output) if (job.output.Count < 400) job.output.Add((m.Str("kind") == "warn" ? "[warn] " : "") + m.Str("text")); }
                else if (type == "exec") { job.started.TrySetResult(m); if (m.Bool("done") || !m.Bool("ok")) job.done.TrySetResult(m); }
            }
            Hub.Instance.FromBridge += On;
            try {
                foreach (var j in jobs) if (!Hub.Instance.SendTo(j.dev.Id, J.Msg(new { type = "exec", source, tag = j.tag }))) j.started.TrySetResult(new JsonObject { ["ok"] = false, ["error"] = "That Roblox isn't connected any more" });
                await Task.WhenAny(Task.WhenAll(jobs.Select(j => j.started.Task)), Task.Delay(10000));
                await Task.WhenAny(Task.WhenAll(jobs.Select(j => j.done.Task)), Task.Delay(TimeSpan.FromSeconds(wait)));
            } finally { Hub.Instance.FromBridge -= On; }
            var sb = new StringBuilder();
            foreach (var j in jobs) {
                sb.Append(j.dev.Player).Append(": ");
                if (!j.started.Task.IsCompleted) sb.Append("no answer from the bridge (is it running and up to date?)");
                else {
                    var r = j.done.Task.IsCompleted ? j.done.Task.Result : j.started.Task.Result;
                    if (!r.Bool("ok")) sb.Append("error").Append(r.Long("line") > 0 ? " on line " + r.Long("line") : "").Append(": ").Append(r.Str("error"));
                    else if (r.Bool("done")) sb.Append("ran and finished").Append(r.Long("ms") > 0 ? $" in {r.Long("ms")} ms" : "");
                    else sb.Append("ran (still running after ").Append(wait).Append(" s)");
                }
                sb.Append('\n');
                lock (j.output) if (j.output.Count > 0) { sb.Append("output:\n"); foreach (var l in j.output) sb.Append("  ").Append(l).Append('\n'); }
            }
            return Text(sb.ToString().TrimEnd());
        }),

        new("close_instances", "Closes Roblox windows: by pid, by account, or all of them.", P(("pids", "integer[]", "pids from list_instances"), ("account", "string", "Close this account's Roblox"), ("all", "boolean", "Close every Roblox")), [], a => {
            var run = Running(); var kill = new List<Proc>();
            if (a.Bool("all")) kill.AddRange(run);
            if (a["pids"] is JsonArray ids) foreach (var x in ids) if (uint.TryParse(x?.ToString(), out var pid)) kill.AddRange(run.Where(p => p.Pid == pid));
            if (a.Str("account") != "") kill.Add(FindProc(new JsonObject { ["account"] = a.Str("account") }));
            if (kill.Count == 0) throw new Exception("Nothing to close: give pids, account or all");
            foreach (var p in kill.DistinctBy(p => p.Pid)) Manager.Kill(p.Pid);
            return Task.FromResult(Text("Closed " + string.Join(", ", kill.DistinctBy(p => p.Pid).Select(p => (p.Display != "" ? p.Display : "Roblox") + " (" + p.Pid + ")"))));
        }),

        new("set_limits", "Sets the resource limits on one Roblox: RAM limit, CPU limit, limit style, CPU cores and priority. Leave out what shouldn't change; 0 removes a limit.",
            P(("pid", "integer", "pid from list_instances"), ("account", "string", "or the account's name"), ("ram_mb", "integer", "RAM limit in MB (0 = none)"), ("cpu_percent", "integer", "CPU limit 1-99 % of the PC (0 = none)"),
              ("mode", "string", "Limit style: auto, smooth or strict"), ("priority", "string", "idle, below, normal, above or high"), ("cores", "integer[]", "CPU cores it may use ([] = all)")), [], a => {
            var p = FindProc(a);
            var r = new LimitRequest { Pid = p.Pid, Ram = a["ram_mb"] != null ? (int)a.Num("ram_mb") : p.RamLimit, Cpu = a["cpu_percent"] != null ? (int)a.Num("cpu_percent") : p.CpuLimit,
                Mode = a.Str("mode") is { Length: > 0 } m ? m : p.CpuMode == "" ? "auto" : p.CpuMode, Priority = a.Str("priority") is { Length: > 0 } pr ? pr : p.Priority == "" ? "normal" : p.Priority,
                Cores = a["cores"] is JsonArray cs ? cs.Select(x => int.TryParse(x?.ToString(), out var c) ? c : -1).Where(c => c >= 0).ToArray() : p.Cores };
            var note = Manager.Limit(r);
            return Task.FromResult(Text((note != "" ? note + "\n" : "") + $"Limits on {p.Pid}: RAM {(r.Ram > 0 ? r.Ram + " MB" : "none")}, CPU {(r.Cpu > 0 ? r.Cpu + "%" : "none")}, {r.Mode}, priority {r.Priority}, cores {(r.Cores.Length == 0 ? "all" : string.Join(",", r.Cores))}"));
        }),

        new("clear_ram", "Clears one Roblox's RAM now, and/or sets it to clear on a timer.", P(("pid", "integer", "pid"), ("account", "string", "or the account's name"),
            ("every_seconds", "integer", "Clear automatically this often (0 = off; leave out to keep)"), ("to_mb", "integer", "Clear down to about this much (0 = as low as it goes)"), ("cpu_cleaner", "boolean", "Power-saving, lower priority"), ("now", "boolean", "Clear it now (default true)")), [], a => {
            var p = FindProc(a); var lines = new List<string>();
            if (a["every_seconds"] != null || a["to_mb"] != null || a["cpu_cleaner"] != null) {
                Manager.SetAutoClear(p.Pid, a["every_seconds"] != null ? (int)a.Num("every_seconds") : p.AutoEvery, a["to_mb"] != null ? (int)a.Num("to_mb") : p.AutoTarget, a["cpu_cleaner"] != null ? a.Bool("cpu_cleaner") : p.CpuClean);
                lines.Add("Auto clear saved");
            }
            if (a["now"] == null || a.Bool("now")) { var (b, f) = Manager.Trim(p.Pid, a["to_mb"] != null ? (int)a.Num("to_mb") : 0); lines.Add($"Cleared: {b >> 20} MB → {f >> 20} MB"); }
            return Task.FromResult(Text(string.Join("\n", lines)));
        }),

        new("set_instance", "Changes one Roblox: headless (window hidden, not drawing), muted, 3D rendering off, an FPS cap (needs Rhyolite's bridge running in it), RAM saver level.",
            P(("pid", "integer", "pid"), ("account", "string", "or the account's name"), ("headless", "boolean", ""), ("muted", "boolean", ""), ("no_3d", "boolean", "Turn off 3D rendering"),
              ("fps_cap", "integer", "0 = no cap"), ("ram_saver", "integer", "0 off … 4 minimum")), [], a => {
            var p = FindProc(a); var lines = new List<string>();
            if (a["headless"] != null) { Manager.SetHeadless(p.Pid, a.Bool("headless")); lines.Add("Headless " + (a.Bool("headless") ? "on" : "off")); }
            if (a["muted"] != null && Mute.IsMuted(p.Pid) != a.Bool("muted")) { Mute.Toggle(p.Pid, p.UserId); lines.Add(a.Bool("muted") ? "Muted" : "Unmuted"); }
            if (a["no_3d"] != null) { var br = Manager.SetNo3D(p.Pid, a.Bool("no_3d")); lines.Add("3D rendering " + (a.Bool("no_3d") ? "off" : "on") + (br ? "" : " (applies when the bridge runs in it)")); }
            if (a["ram_saver"] != null) { var br = Manager.SetRamSaver(p.Pid, (int)a.Num("ram_saver")); lines.Add("RAM saver " + (int)a.Num("ram_saver") + (br ? "" : " (applies when the bridge runs in it)")); }
            if (a["fps_cap"] != null) {
                int fps = (int)a.Num("fps_cap");
                lines.Add(p.UserId != 0 && Hub.Instance.SendToUser(p.UserId, System.Text.Json.JsonSerializer.Serialize(new { type = "fpscap", fps })) > 0 ? (fps == 0 ? "FPS cap off" : "Capped at " + fps + " FPS") : "FPS cap needs Rhyolite's bridge running in that Roblox");
            }
            return Task.FromResult(Text(lines.Count == 0 ? "Nothing to change" : string.Join("\n", lines)));
        }),

        new("get_graphics", "Roblox's graphics settings Rhyolite applies when Roblox starts (all accounts).", P(), [], _ => {
            var q = Launch.Load();
            return Task.FromResult(Json(Props(q)));
        }),
        new("set_graphics", "Changes Roblox's graphics settings (they apply the next time each Roblox starts). Leave out what shouldn't change.",
            P(("quality", "integer", "Graphics quality 1-21 (0 = Roblox decides)"), ("textures", "integer", "0 normal, 1 lowest, 2 low, 3 medium, 4 high"), ("fps", "integer", "FPS cap (0 = Roblox's)"),
              ("no_grass", "boolean", "Remove grass"), ("low_mesh", "boolean", "Low mesh detail"), ("gray_sky", "boolean", "Plain grey sky"), ("msaa", "integer", "Anti-aliasing: 0 auto, 1 off, 2, 4, 8"),
              ("render", "string", "auto, d3d11, vulkan or opengl"), ("fullscreen", "boolean", ""), ("headless", "boolean", "Start new Robloxes headless")), [], a => {
            var q = Launch.Load();
            if (a["quality"] != null) q.Quality = (int)a.Num("quality");
            if (a["textures"] != null) q.Textures = (int)a.Num("textures");
            if (a["fps"] != null) q.Fps = (int)a.Num("fps");
            if (a["no_grass"] != null) q.NoGrass = a.Bool("no_grass");
            if (a["low_mesh"] != null) q.LowMesh = a.Bool("low_mesh");
            if (a["gray_sky"] != null) q.GraySky = a.Bool("gray_sky");
            if (a["msaa"] != null) q.Msaa = (int)a.Num("msaa");
            if (a.Str("render") != "") q.Render = a.Str("render");
            if (a["fullscreen"] != null) q.Fullscreen = a.Bool("fullscreen");
            if (a["headless"] != null) q.Headless = a.Bool("headless") && Manager.HeadlessSupported;
            var notes = Launch.Save(q);
            return Task.FromResult(Text("Saved. Applies the next time Roblox starts." + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "")));
        }),

        new("get_settings", "Rhyolite's account settings (launch delay, Multi Roblox, Recover, Unlock window size, cookie refresh, backups...).", P(), [], _ => {
            var o = new JsonObject();
            foreach (var pr in Settable()) o[pr.Name] = Val(pr.GetValue(AccountSettings.Get()));
            return Task.FromResult(Json(o));
        }),
        new("set_setting", "Changes one of Rhyolite's account settings (names from get_settings).", P(("name", "string", "Setting name, e.g. Recover, Multi, LaunchDelay, UnlockSize"), ("value", "string", "New value (true/false, a number, or text)")), ["name", "value"], a => {
            var pr = Settable().FirstOrDefault(x => x.Name.Equals(a.Str("name"), StringComparison.OrdinalIgnoreCase)) ?? throw new Exception("No setting " + a.Str("name"));
            var raw = a["value"]?.ToString() ?? "";
            object v = pr.PropertyType == typeof(bool) ? bool.Parse(raw) : pr.PropertyType == typeof(int) ? int.Parse(raw) : pr.PropertyType == typeof(double) ? double.Parse(raw, System.Globalization.CultureInfo.InvariantCulture) : raw;
            pr.SetValue(AccountSettings.Get(), v); AccountSettings.Save();
            if (pr.Name == "Multi") Task.Run(AccountLauncher.AllowMultiple);
            return Task.FromResult(Text(pr.Name + " = " + v));
        }),

        new("list_roblox_installs", "The Roblox (and Studio) installs on this PC, and Roblox's current / previous / next versions.", P(), [], async _ => {
            var inst = Installer.Find();
            var v = await Weao.RobloxVersions(OperatingSystem.IsMacOS());
            return Json(new JsonObject {
                ["installed"] = new JsonArray(inst.Select(i => (JsonNode)new JsonObject { ["kind"] = i.Kind, ["version"] = i.Version, ["number"] = i.Number, ["source"] = i.Source, ["exe"] = i.Exe, ["folder"] = i.Folder }).ToArray()),
                ["robloxVersions"] = v == null ? null : new JsonObject { ["current"] = v.Current, ["currentNumber"] = v.CurrentNumber, ["previous"] = v.Past, ["next"] = v.Future },
                ["drives"] = new JsonArray(Installer.Drives().Select(d => (JsonNode)new JsonObject { ["root"] = d.Root, ["label"] = d.Label, ["freeGB"] = d.Free >> 30 }).ToArray()),
            });
        }),
        new("install_roblox", "Installs a Roblox version (it downloads in the background; get_install_progress shows how far). Windows and Mac.",
            P(("kind", "string", "Player (Roblox) or Studio"), ("version", "string", "A version-… hash, or current / previous / next (default current)"), ("drive", "string", "Drive root to install on, e.g. C:\\ (default: the system drive)")), [], async a => {
            var kind = a.Str("kind") is { Length: > 0 } k && k.StartsWith("s", StringComparison.OrdinalIgnoreCase) ? "Studio" : "Player";
            var want = a.Str("version") is { Length: > 0 } w ? w : "current";
            var version = want;
            if (!want.StartsWith("version-")) {
                if (kind == "Studio") version = await UI(() => { Installation.EnsureLoaded(); return Installation.StudioLatestVersion; });
                else { var v = await Weao.RobloxVersions(OperatingSystem.IsMacOS()) ?? throw new Exception("Couldn't get Roblox's versions");
                    version = want.StartsWith("p") ? v.Past : want.StartsWith("n") || want.StartsWith("f") ? v.Future : v.Current; }
            }
            if (string.IsNullOrEmpty(version)) throw new Exception("No such version right now");
            var drives = Installer.Drives();
            var d = a.Str("drive") is { Length: > 0 } dr ? drives.FirstOrDefault(x => x.Root.StartsWith(dr, StringComparison.OrdinalIgnoreCase)) : drives.FirstOrDefault(x => Path.GetPathRoot(Environment.SystemDirectory)?.Equals(x.Root, StringComparison.OrdinalIgnoreCase) == true) ?? drives.FirstOrDefault();
            if (d == null) throw new Exception("No drive to install on");
            await UI(() => Installation.StartInstall(kind, version, d));
            return Text($"Installing {kind} {version} on {d.Root}");
        }),
        new("get_install_progress", "How far a Roblox install has got.", P(("kind", "string", "Player or Studio (default Player)")), [], async a => {
            var kind = a.Str("kind") is { Length: > 0 } k && k.StartsWith("s", StringComparison.OrdinalIgnoreCase) ? "Studio" : "Player";
            var j = await UI(() => Installation.JobOf(kind));
            return Text(j is { } x ? $"{Math.Round(x.pct * 100)}% · {x.text}" : "No " + kind + " install running");
        }),

        new("check_update", "Looks for a new version of Rhyolite.", P(), [], async _ => {
            await Update.Check(true);
            var u = Notifications.Update;
            return Text(u == null ? "No answer" : u.Str("state") switch { "available" => "Update available: " + u.Str("version") + " (install_update installs it)", "current" => "Rhyolite " + App.Version + " is the newest", var s => s + " " + u.Str("text") });
        }),
        new("install_update", "Downloads and installs the waiting Rhyolite update, then restarts Rhyolite (this connection drops while it restarts).", P(), [], async _ => {
            await Update.Check(true);
            if (Notifications.Update?.Str("state") != "available") return Text("No update waiting: Rhyolite " + App.Version + " is the newest");
            var later = Task.Run(async () => { await Task.Delay(400); await Update.Install(); });
            return Text("Installing " + Notifications.Update?.Str("version") + "; Rhyolite restarts when it's done");
        }),

        new("app_window", "Rhyolite's own window: minimise, restore (show it), or close Rhyolite completely (Robloxes keep running).", P(("action", "string", "minimise, restore or quit")), ["action"], async a => {
            var act = a.Str("action").ToLowerInvariant();
            if (act.StartsWith("quit") || act.StartsWith("close") || act.StartsWith("exit")) {
                _ = Task.Run(async () => { await Task.Delay(600); await UI(() => (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown()); });
                return Text("Closing Rhyolite");
            }
            await UI(() => {
                var w = MainWindow.I ?? throw new Exception("No window");
                if (act.StartsWith("min")) w.WindowState = WindowState.Minimized;
                else { if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Show(); w.Activate(); }
            });
            return Text(act.StartsWith("min") ? "Minimised" : "Shown");
        }),

        new("get_log", "One of Rhyolite's logs: \"telegram\" (the Telegram bot: every message / button tap, when it arrived, each step and request with timings, and how busy the app was).",
            P(("name", "string", "telegram"), ("lines", "integer", "How many of the newest lines (default 300)")), [], a => {
            var n = a["lines"] != null ? Math.Clamp((int)a.Num("lines"), 10, 3000) : 300;
            return Task.FromResult(Text(a.Str("name") is "" or "telegram" ? Core.Telegram.LogTail(n) : "Unknown log: " + a.Str("name")));
        }),
        new("get_crash_log", "Why Rhyolite closed or hit an error: its own crash log, and (Windows) the last times Windows recorded Rhyolite stopping.", P(), [], async _ => {
            var sb = new StringBuilder();
            var logs = Directory.Exists(Errors.LogDir) ? new DirectoryInfo(Errors.LogDir).GetFiles("*.txt").OrderByDescending(x => x.LastWriteTime).Take(5).ToList() : new();
            if (logs.Count == 0) sb.AppendLine("== crash logs: none (nothing caught)");
            foreach (var l in logs) { var t = File.ReadAllText(l.FullName); sb.AppendLine("== " + l.Name + "\n" + (t.Length > 4000 ? t[..4000] + "…" : t)); }
            if (OperatingSystem.IsWindows()) {
                try {
                    var psi = new ProcessStartInfo("wevtutil", "qe Application /q:\"*[System[(Provider[@Name='Application Error'] or Provider[@Name='.NET Runtime'] or Provider[@Name='Windows Error Reporting'])]]\" /c:30 /rd:true /f:text") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                    using var p = Process.Start(psi)!;
                    var text = await p.StandardOutput.ReadToEndAsync();
                    var events = text.Split("Event[", StringSplitOptions.RemoveEmptyEntries).Where(e => e.Contains("RhyoliteLoader", StringComparison.OrdinalIgnoreCase)).Take(6).ToList();
                    sb.AppendLine("\n== Windows' records of Rhyolite stopping (" + events.Count + ")");
                    foreach (var e in events) sb.AppendLine("Event[" + (e.Length > 2500 ? e[..2500] + "…" : e));
                } catch (Exception e) { sb.AppendLine("Windows' event log: " + e.Message); }
            }
            return Text(sb.ToString());
        }),
        new("screenshot_instance", "A picture of one Roblox's window right now (works while it's behind other windows).", P(("pid", "integer", "pid"), ("account", "string", "or the account's name"), ("max_width", "integer", "Largest width in pixels (default 1024)")), [], async a => {
            var p = FindProc(a);
            var f = await Bounded(() => Task.Run(() => ScreenMirror.Capture(p.Pid, a["max_width"] != null ? Math.Clamp((int)a.Num("max_width"), 160, 1920) : 1024, 80)), null)
                ?? throw new Exception(ScreenMirror.MacPermissionNote() is { Length: > 0 } mac ? "No picture. " + mac : "No picture: the window may be minimised, or too busy/stuttering to answer right now");
            return new JsonObject { ["content"] = new JsonArray(
                new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(f.Jpeg), ["mimeType"] = "image/jpeg" },
                new JsonObject { ["type"] = "text", ["text"] = $"{f.W}x{f.H}. Positions for instance_input are 0-1 across and down this picture." }) };
        }),
        new("instance_input", "Clicks, types or presses keys in one Roblox (it doesn't need to be in front). x / y are 0-1 across / down its picture (see screenshot_instance).",
            P(("pid", "integer", "pid"), ("account", "string", "or the account's name"), ("action", "string", "click, right_click, double_click, move, scroll, type, key, key_down, key_up, hold_key"),
              ("x", "number", "0-1 from the left"), ("y", "number", "0-1 from the top"), ("text", "string", "For type: the text. For key actions: W, A, S, D, Space, Shift, E, I, O, Return, Escape, Tab, Backspace, Up, Down, Left, Right"),
              ("amount", "number", "scroll: + up / - down (notches); hold_key: seconds (default 1)")), ["action"], async a => {
            var p = FindProc(a); var act = a.Str("action"); double x = a["x"] != null ? a.Num("x") : .5, y = a["y"] != null ? a.Num("y") : .5; var t = a.Str("text");
            string In(string ev, double dy = 0, string s = "") => ScreenMirror.Input(p.Pid, ev, x, y, dy, s);
            var why = await Bounded(() => Task.Run(async () => {
                switch (act) {
                    case "click": { var r = In("down"); await Task.Delay(60); return r + In("up"); }
                    case "double_click": { var r = In("down"); await Task.Delay(50); In("up"); await Task.Delay(80); In("down"); await Task.Delay(50); return r + In("up"); }
                    case "right_click": { var r = In("rdown"); await Task.Delay(60); return r + In("rup"); }
                    case "move": return In("move");
                    case "scroll": return In("wheel", -(a["amount"] != null ? a.Num("amount") : 1) * 120);
                    case "type": return In("text", 0, t);
                    case "key": return In("key", 0, t);
                    case "key_down": return In("keydown", 0, t);
                    case "key_up": return In("keyup", 0, t);
                    case "hold_key": { var r = In("keydown", 0, t); await Task.Delay((int)(Math.Clamp(a["amount"] != null ? a.Num("amount") : 1, .05, 30) * 1000)); return r + In("keyup", 0, t); }
                    default: return "Unknown action " + act;
                }
            }), "Too busy/stuttering to answer right now");
            return Text(why != "" ? why : "Done: " + act + " on " + p.Pid, why != "");
        }),
    };

    static IEnumerable<PropertyInfo> Settable() => typeof(AccountSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanWrite && p.Name is not ("PinSalt" or "PinHash" or "LockOn") && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(int) || p.PropertyType == typeof(double) || p.PropertyType == typeof(string)));
}
