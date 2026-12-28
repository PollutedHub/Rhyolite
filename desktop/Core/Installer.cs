using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
namespace Rhyolite.Core;

/// WEAO (whatexpsare.online): Roblox's current / previous / next versions and the executors' status.
public static class Weao {
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20), DefaultRequestHeaders = { { "User-Agent", "WEAO-3PService" } } };
    static readonly string[] hosts = ["https://weao.xyz", "https://whatexpsare.online", "https://weao.gg"];
    static readonly Dictionary<string, (DateTime at, JsonNode node)> cache = new();
    static async Task<JsonNode?> Get(string path) {
        lock (cache) if (cache.TryGetValue(path, out var c) && (DateTime.UtcNow - c.at).TotalMinutes < 3) return c.node;
        foreach (var h in hosts) {
            try {
                var r = await http.GetAsync(h + path);
                if (!r.IsSuccessStatusCode) continue;
                var n = JsonNode.Parse(await r.Content.ReadAsStringAsync());
                if (n == null) continue;
                lock (cache) cache[path] = (DateTime.UtcNow, n);
                return n;
            } catch { }
        }
        lock (cache) return cache.TryGetValue(path, out var old) ? old.node : null;
    }
    public sealed record Versions(string Current, string CurrentNumber, string Past, string Future, string CurrentDate) {
        public long CurrentAt { get; init; } public long PastAt { get; init; } public long FutureAt { get; init; } // (unix seconds: when each came out)
        public string FutureNumber { get; init; } = ""; public string PastNumber { get; init; } = "";
        /// a newer build is waiting (deployed, not live yet)
        public bool HasNext => Future != "" && Future != Current && Future != Past && FutureAt > CurrentAt;
        /// when the newest version will probably stop being the newest: Roblox updates on a steady rhythm, so the gap
        /// between the last two updates is added to the last one (an estimate; Roblox can go early or late)
        public DateTime? NextLiveEstimate {
            get {
                if (CurrentAt == 0 || PastAt == 0 || CurrentAt <= PastAt) return null;
                long gap = CurrentAt - PastAt; if (gap < 3 * 86400 || gap > 30 * 86400) gap = 7 * 86400;
                var t = CurrentAt + gap; var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                while (t < now) t += 7 * 86400; // already past it: the week after
                return DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime;
            }
        }
    }
    /// the current version from the last answer (no request; "" if nothing was asked yet)
    public static string CachedCurrent(bool mac) { lock (cache) return cache.TryGetValue("/api/versions/current", out var c) ? (c.node as JsonObject).Str(mac ? "Mac" : "Windows") : ""; }
    /// mac: the Mac versions (else Windows)
    public static async Task<Versions?> RobloxVersions(bool mac) {
        var key = mac ? "Mac" : "Windows";
        var cur = await Get("/api/versions/current") as JsonObject; if (cur == null) return null;
        var past = await Get("/api/versions/past") as JsonObject; var fut = await Get("/api/versions/future") as JsonObject;
        long At(JsonObject? o) => o?.Obj(key + "Response").Long("timestamp") ?? 0;
        return new Versions(cur.Str(key), cur.Obj(key + "Response").Str("version"), past?.Str(key) ?? "", fut?.Str(key) ?? "", cur.Str(key + "Date")) {
            CurrentAt = At(cur), PastAt = At(past), FutureAt = At(fut),
            FutureNumber = fut?.Obj(key + "Response").Str("version") ?? "", PastNumber = past?.Obj(key + "Response").Str("version") ?? "" };
    }
    public static async Task<List<JsonObject>> Exploits() => (await Get("/api/status/exploits") as JsonArray)?.OfType<JsonObject>().Where(e => !e.Bool("hidden")).ToList() ?? new();
    public static string PlatformOf(JsonObject e) => e.Str("platform");
    public static bool External(JsonObject e) => e.Str("extype").EndsWith("external");
}

/// Installing Roblox / Roblox Studio (any version, on any drive), and finding what's installed already
/// (Roblox's own install, Bloxstrap, Fishstrap and the like, and versions installed here).
public static class Installer {
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "RhyoliteLoader" } } };
    public const string Cdn = "https://setup.rbxcdn.com";

    public sealed record Installed(string Kind, string Version, string Folder, string Exe, string Source, string Number = "") { public bool Ours => Source == "Rhyolite"; }
    public sealed record App(string Name, string Publisher, string Version, string Folder, string Uninstall, string Exe);

    /* ---------- what's installed ---------- */
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string ListPath => Paths.File("installs.json");
    static List<Installed> Ours() {
        try { return JsonSerializer.Deserialize<List<Installed>>(File.ReadAllText(ListPath)) ?? new(); } catch { return new(); }
    }
    static void SaveOurs(List<Installed> l) { try { File.WriteAllText(ListPath, JsonSerializer.Serialize(l)); } catch { } }

    public static List<Installed> Find() {
        var o = new List<Installed>();
        foreach (var i in Ours()) if (File.Exists(i.Exe) || Directory.Exists(i.Exe)) o.Add(i);
        if (OperatingSystem.IsWindows()) {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var places = new (string dir, string source)[] {
                (Path.Combine(Local, "Roblox", "Versions"), "Roblox"), (Path.Combine(pf, "Roblox", "Versions"), "Roblox"),
                (Path.Combine(Local, "Bloxstrap", "Versions"), "Bloxstrap"), (Path.Combine(Local, "Fishstrap", "Versions"), "Fishstrap"),
                (Path.Combine(Local, "Voidstrap", "Versions"), "Voidstrap"), (Path.Combine(Local, "Froststrap", "Versions"), "Froststrap"),
            };
            foreach (var (dir, source) in places) {
                if (!Directory.Exists(dir)) continue;
                foreach (var v in Directory.GetDirectories(dir)) {
                    var name = Path.GetFileName(v);
                    if (o.Any(x => x.Folder.Equals(v, StringComparison.OrdinalIgnoreCase))) continue;
                    var player = Path.Combine(v, "RobloxPlayerBeta.exe"); var studio = Path.Combine(v, "RobloxStudioBeta.exe");
                    if (File.Exists(player)) o.Add(new("Player", name, v, player, source, FileNumber(player)));
                    if (File.Exists(studio)) o.Add(new("Studio", name, v, studio, source, FileNumber(studio)));
                }
            }
        } else if (OperatingSystem.IsMacOS()) {
            foreach (var (app, kind) in new[] { ("/Applications/Roblox.app", "Player"), ("/Applications/RobloxStudio.app", "Studio"),
                (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", "Roblox.app"), "Player") }) {
                if (!Directory.Exists(app) || o.Any(x => x.Exe == app)) continue;
                o.Add(new(kind, "", Path.GetDirectoryName(app)!, app, "Roblox", PlistVersion(app)));
            }
        }
        return o;
    }
    static string FileNumber(string exe) { try { return FileVersionInfo.GetVersionInfo(exe).FileVersion?.Replace(", ", ".") ?? ""; } catch { return ""; } }
    static string PlistVersion(string app) {
        try {
            var t = File.ReadAllText(Path.Combine(app, "Contents", "Info.plist"));
            var m = System.Text.RegularExpressions.Regex.Match(t, @"<key>CFBundleShortVersionString</key>\s*<string>([^<]+)</string>");
            return m.Success ? m.Groups[1].Value : "";
        } catch { return ""; }
    }

    /// Bloxstrap, Fishstrap, Roblox itself... (Windows: from the installed-programs list)
    public static List<App> Apps() {
        var o = new List<App>();
        if (OperatingSystem.IsWindows()) {
            using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root == null) return o;
            foreach (var k in root.GetSubKeyNames()) {
                using var key = root.OpenSubKey(k); if (key == null) continue;
                var name = key.GetValue("DisplayName") as string ?? "";
                var lower = name.ToLowerInvariant();
                if (!(lower.Contains("roblox") || lower.Contains("bloxstrap") || lower.Contains("fishstrap") || lower.Contains("voidstrap") || lower.Contains("froststrap"))) continue;
                var icon = (key.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim('"');
                o.Add(new App(name, key.GetValue("Publisher") as string ?? "", key.GetValue("DisplayVersion") as string ?? "", key.GetValue("InstallLocation") as string ?? (icon != "" ? Path.GetDirectoryName(icon) ?? "" : ""),
                    key.GetValue("UninstallString") as string ?? "", icon));
            }
        } else if (OperatingSystem.IsMacOS()) {
            foreach (var app in new[] { "/Applications/Roblox.app", "/Applications/RobloxStudio.app" })
                if (Directory.Exists(app)) o.Add(new App(Path.GetFileNameWithoutExtension(app), "Roblox Corporation", PlistVersion(app), "/Applications", "", app));
        }
        return o.OrderBy(a => a.Name).ToList();
    }

    /* ---------- using one ---------- */
    public static void Launch(Installed i) {
        if (OperatingSystem.IsMacOS()) Process.Start("open", ["-a", i.Exe])?.Dispose();
        else Process.Start(new ProcessStartInfo(i.Exe) { WorkingDirectory = i.Folder, UseShellExecute = false })?.Dispose();
    }
    public static void OpenFolder(string folder) {
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false })?.Dispose();
        else Process.Start(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [folder])?.Dispose();
    }
    /// Windows: the version Roblox links (roblox://, roblox-player:) open in. When Rhyolite handles the links
    /// (Auto), the version it would pick right now.
    public static string DefaultExe() {
        if (!OperatingSystem.IsWindows()) return "";
        var cmd = HandlerCommand();
        if (cmd.Contains(LinkArg)) return PickPlayer(Weao.CachedCurrent(false))?.Exe ?? "";
        var m = System.Text.RegularExpressions.Regex.Match(cmd, "^\"([^\"]+)\"");
        return m.Success ? m.Groups[1].Value : cmd.Split(' ')[0];
    }
    static string HandlerCommand() {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\roblox-player\shell\open\command");
        return k?.GetValue("") as string ?? "";
    }
    /// Roblox links always open in one version (Use for Roblox links): Rhyolite stops picking the version itself
    public static void MakeDefault(Installed i) {
        if (!OperatingSystem.IsWindows() || i.Kind != "Player") return;
        Register(i.Exe, $"\"{i.Exe}\" %1");
        var s = AccountSettings.Get(); s.LinksPinned = true; AccountSettings.Save();
    }
    static void Register(string icon, string command) {
        foreach (var scheme in new[] { "roblox-player", "roblox" }) {
            using var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{scheme}");
            k.SetValue("", "URL: Roblox Protocol"); k.SetValue("URL Protocol", "");
            using (var ic = k.CreateSubKey("DefaultIcon")) ic.SetValue("", icon);
            using var c = k.CreateSubKey(@"shell\open\command"); c.SetValue("", command);
        }
    }

    /* ---------- Auto: Rhyolite opens Roblox links in the right version ---------- */
    // Joining from the website (Chrome, Edge...) opens whatever program Windows has for roblox-player: links. That was
    // one fixed version folder, so after Roblox updated, the website kept opening the old one: error 280 (out of date).
    // With Auto, the links open Rhyolite with the link (rhyoblox.exe --roblox-link "<link>"); it picks the installed
    // version that is current right now (the newest installed if the current one isn't there) and starts it with the link.
    public const string LinkArg = "--roblox-link";
    public static bool LinksAuto => OperatingSystem.IsWindows() && HandlerCommand().Contains(LinkArg);
    /// Rhyolite handles the links from now on (and "Use for Roblox links" no longer pins a version)
    public static void MakeAuto() {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } self) return;
        Register(self, $"\"{self}\" {LinkArg} \"%1\"");
        var s = AccountSettings.Get(); s.LinksPinned = false; AccountSettings.Save();
    }
    /// at start: take the links back (Roblox's own installer, Bloxstrap and the like set them to themselves, and the
    /// path changes when Rhyolite moves), unless a version was chosen with Use for Roblox links
    public static void ClaimLinks() {
        if (!OperatingSystem.IsWindows() || AccountSettings.Get().LinksPinned || Environment.ProcessPath is not { } self) return;
        if (HandlerCommand().Contains($"\"{self}\" {LinkArg}", StringComparison.OrdinalIgnoreCase)) return;
        try { MakeAuto(); } catch { }
    }
    /// the installed player to use: the current version if it's installed, else the newest installed (by its number)
    public static Installed? PickPlayer(string current) {
        var players = Find().Where(i => i.Kind == "Player" && File.Exists(i.Exe)).ToList();
        if (players.Count == 0) return null;
        if (current != "" && players.FirstOrDefault(i => i.Version.Equals(current, StringComparison.OrdinalIgnoreCase)) is { } cur) return cur;
        return players.OrderByDescending(i => NumberOf(i.Number)).ThenByDescending(i => File.GetLastWriteTimeUtc(i.Exe)).First();
    }
    static Version NumberOf(string n) {
        var parts = System.Text.RegularExpressions.Regex.Matches(n, @"\d+").Select(m => int.TryParse(m.Value, out var x) ? x : 0).Take(4).ToList();
        while (parts.Count < 4) parts.Add(0);
        return new Version(parts[0], parts[1], parts[2], parts[3]);
    }
    /// Roblox's current player version: from WEAO, or Roblox itself if WEAO doesn't answer ("" if neither does)
    public static async Task<string> CurrentPlayer() {
        try { if (await Weao.RobloxVersions(false) is { Current: { Length: > 0 } c }) return c; } catch { }
        try {
            var j = JsonNode.Parse(await http.GetStringAsync("https://clientsettings.roblox.com/v2/client-version/WindowsPlayer")) as JsonObject;
            return j.Str("clientVersionUpload");
        } catch { return ""; }
    }
    /// only versions installed here are deleted (others belong to Roblox / Bloxstrap...)
    public static void Delete(Installed i) {
        if (!i.Ours) return;
        var l = Ours(); l.RemoveAll(x => x.Folder == i.Folder && x.Kind == i.Kind); SaveOurs(l);
        if (l.All(x => x.Folder != i.Folder) && Directory.Exists(i.Folder)) Directory.Delete(i.Folder, true);
    }
    /// Uninstall for any version listed: one installed here is deleted; Roblox's own runs Roblox's
    /// uninstaller (or, if it has none, its version folder goes); on a Mac the app goes to the Bin.
    /// Returns what happened, for the message.
    public static string UninstallInstalled(Installed i) {
        if (i.Ours) { Delete(i); return "Uninstalled"; }
        if (OperatingSystem.IsMacOS()) {
            var p = Process.Start(new ProcessStartInfo("osascript", ["-e", $"tell application \"Finder\" to delete POSIX file \"{i.Exe}\""]) { UseShellExecute = false });
            p?.WaitForExit(15000);
            if (Directory.Exists(i.Exe)) throw new Exception("macOS didn't let it be moved to the Bin");
            return "Moved to the Bin";
        }
        var want = i.Kind == "Studio" ? "studio" : "player";
        var app = i.Source == "Roblox" ? Apps().FirstOrDefault(a => a.Name.ToLowerInvariant() is var n && n.Contains("roblox") && n.Contains(want) && a.Uninstall != "") : null;
        if (app != null) { Uninstall(app); return "Roblox's uninstaller is open"; }
        if (Directory.Exists(i.Folder)) Directory.Delete(i.Folder, true); // (in use: throws, and the message says so)
        return "Uninstalled";
    }
    public static void Uninstall(App a) {
        if (a.Uninstall == "") return;
        var cmd = a.Uninstall.Trim(); string exe, args;
        if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); exe = cmd[1..e]; args = cmd[(e + 1)..].Trim(); }
        else { int sp = cmd.IndexOf(' '); exe = sp < 0 ? cmd : cmd[..sp]; args = sp < 0 ? "" : cmd[(sp + 1)..]; }
        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true })?.Dispose();
    }

    /* ---------- where to put it ---------- */
    public sealed record Drive(string Root, string Label, long Free);
    public static List<Drive> Drives() {
        try {
            return DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable)
                .Where(d => { var r = d.RootDirectory.FullName; return OperatingSystem.IsWindows() || r == "/" || r.StartsWith("/Volumes/") || r.StartsWith("/mnt/") || r.StartsWith("/media/"); })
                .Select(d => new Drive(d.RootDirectory.FullName, d.VolumeLabel, d.AvailableFreeSpace)).ToList();
        } catch { return new(); }
    }
    /// the folder a version goes in, on that drive
    public static string FolderFor(string root, string kind, string version) {
        if (OperatingSystem.IsMacOS() && root == "/") root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications");
        if (OperatingSystem.IsLinux() && root == "/") root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(root, "Rhyolite", kind == "Studio" ? "Studio" : "Roblox", version);
    }

    /// Studio's newest version (it has its own, apart from the player's)
    public static async Task<string> StudioLatest() {
        try {
            var j = JsonNode.Parse(await http.GetStringAsync($"https://clientsettings.roblox.com/v2/client-version/{(OperatingSystem.IsMacOS() ? "MacStudio" : "WindowsStudio64")}")) as JsonObject;
            return j.Str("clientVersionUpload");
        } catch { return ""; }
    }

    /* ---------- installing ---------- */
    // where each package's files go inside the version folder (the same map Roblox's own installer uses)
    static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase) {
        ["RobloxApp.zip"] = "", ["RobloxStudio.zip"] = "", ["Libraries.zip"] = "", ["LibrariesQt5.zip"] = "", ["redist.zip"] = "", ["WebView2.zip"] = "",
        ["shaders.zip"] = "shaders/", ["ssl.zip"] = "ssl/",
        ["content-avatar.zip"] = "content/avatar/", ["content-configs.zip"] = "content/configs/", ["content-fonts.zip"] = "content/fonts/",
        ["content-sky.zip"] = "content/sky/", ["content-sounds.zip"] = "content/sounds/", ["content-textures2.zip"] = "content/textures/",
        ["content-models.zip"] = "content/models/", ["content-qt_translations.zip"] = "content/qt_translations/",
        ["content-studio_svg_textures.zip"] = "content/studio_svg_textures/", ["content-api-docs.zip"] = "content/api_docs/",
        ["content-textures3.zip"] = "PlatformContent/pc/textures/", ["content-terrain.zip"] = "PlatformContent/pc/terrain/",
        ["content-platform-fonts.zip"] = "PlatformContent/pc/fonts/", ["content-platform-dictionaries.zip"] = "PlatformContent/pc/shared_compression_dictionaries/",
        ["extracontent-luapackages.zip"] = "ExtraContent/LuaPackages/", ["extracontent-translations.zip"] = "ExtraContent/translations/",
        ["extracontent-models.zip"] = "ExtraContent/models/", ["extracontent-textures.zip"] = "ExtraContent/textures/",
        ["extracontent-places.zip"] = "ExtraContent/places/", ["extracontent-scripts.zip"] = "ExtraContent/scripts/",
        ["studiocontent-models.zip"] = "StudioContent/models/", ["studiocontent-textures.zip"] = "StudioContent/textures/",
        ["ApplicationConfig.zip"] = "ApplicationConfig/", ["BuiltInPlugins.zip"] = "BuiltInPlugins/", ["BuiltInStandalonePlugins.zip"] = "BuiltInStandalonePlugins/",
        ["Plugins.zip"] = "Plugins/", ["StudioFonts.zip"] = "StudioFonts/", ["Qml.zip"] = "Qml/", ["RibbonConfig.zip"] = "RibbonConfig/",
    };
    static string? Target(string package) {
        if (Map.TryGetValue(package, out var t)) return t;
        if (!package.EndsWith(".zip") || package.StartsWith("WebView2RuntimeInstaller", StringComparison.OrdinalIgnoreCase)) return null;
        var n = package[..^4];
        if (n.StartsWith("content-")) return "content/" + n[8..] + "/";
        if (n.StartsWith("extracontent-")) return "ExtraContent/" + n[13..] + "/";
        return "";
    }

    /// progress: (0-1, what it's doing)
    public static async Task<Installed> Install(string kind, string version, string folder, Action<double, string> progress, CancellationToken stop) {
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, "^version-[0-9a-f]{16}$")) throw new Exception("that isn't a Roblox version (version- and 16 letters / numbers)");
        Directory.CreateDirectory(folder);
        Installed result;
        if (OperatingSystem.IsMacOS()) result = await InstallMac(kind, version, folder, progress, stop);
        else if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_INSTALL") is { Length: > 0 }) result = await InstallWindows(kind, version, folder, progress, stop);
        else throw new Exception("On Linux, Roblox runs through Sober (from Flathub)");
        var l = Ours(); l.RemoveAll(x => x.Folder == result.Folder && x.Kind == kind); l.Add(result); SaveOurs(l);
        return result;
    }

    static async Task<Installed> InstallWindows(string kind, string version, string folder, Action<double, string> progress, CancellationToken stop) {
        progress(0, "Reading the version's file list...");
        string manifest;
        try { manifest = await http.GetStringAsync($"{Cdn}/{version}-rbxPkgManifest.txt", stop); }
        catch (HttpRequestException) { throw new Exception("Roblox doesn't have that version (or it isn't a " + (kind == "Studio" ? "Studio" : "player") + " version)"); }
        var lines = manifest.Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList();
        if (lines.Count < 5 || lines[0] != "v0") throw new Exception("the version's file list wasn't readable");
        var pkgs = new List<(string name, string md5, long packed)>();
        for (int i = 1; i + 2 < lines.Count; i += 4) pkgs.Add((lines[i], lines[i + 1], long.TryParse(lines[i + 2], out var p) ? p : 0));
        bool studio = pkgs.Any(p => p.name.Equals("RobloxStudio.zip", StringComparison.OrdinalIgnoreCase));
        if (studio != (kind == "Studio")) throw new Exception(studio ? "that's a Studio version, not a player one" : "that's a player version, not a Studio one");
        pkgs = pkgs.Where(p => Target(p.name) != null).ToList();
        long total = Math.Max(1, pkgs.Sum(p => p.packed)), done = 0;
        var tmp = Path.Combine(folder, ".download"); Directory.CreateDirectory(tmp);
        var speed = new Speed(total);
        try {
            using var gate = new SemaphoreSlim(4);
            var tasks = pkgs.Select(async p => {
                await gate.WaitAsync(stop);
                try {
                    var file = Path.Combine(tmp, p.name);
                    for (int attempt = 0; ; attempt++) {
                        try {
                            using var r = await http.GetAsync($"{Cdn}/{version}-{p.name}", HttpCompletionOption.ResponseHeadersRead, stop);
                            r.EnsureSuccessStatusCode();
                            using var md5 = MD5.Create(); long mine = 0;
                            await using (var src = await r.Content.ReadAsStreamAsync(stop)) await using (var f = File.Create(file)) {
                                var buf = new byte[1 << 16]; int n;
                                while ((n = await src.ReadAsync(buf, stop)) > 0) {
                                    await f.WriteAsync(buf.AsMemory(0, n), stop); md5.TransformBlock(buf, 0, n, null, 0); mine += n;
                                    var all = Interlocked.Add(ref done, n);
                                    progress(.9 * all / total, speed.Text(all));
                                }
                            }
                            md5.TransformFinalBlock([], 0, 0);
                            if (!Convert.ToHexString(md5.Hash!).Equals(p.md5, StringComparison.OrdinalIgnoreCase)) { Interlocked.Add(ref done, -mine); throw new IOException(p.name + " came down damaged"); }
                            break;
                        } catch (Exception) when (attempt < 2 && !stop.IsCancellationRequested) { await Task.Delay(1000, stop); }
                    }
                } finally { gate.Release(); }
            }).ToList();
            await Task.WhenAll(tasks);
            int k = 0;
            foreach (var p in pkgs) {
                stop.ThrowIfCancellationRequested();
                progress(.9 + .1 * k++ / pkgs.Count, "Unpacking " + p.name);
                var under = Path.GetFullPath(Path.Combine(folder, Target(p.name)!));
                using var z = ZipFile.OpenRead(Path.Combine(tmp, p.name));
                foreach (var e in z.Entries) {
                    var rel = e.FullName.Replace('\\', '/').TrimStart('/');
                    if (rel == "" || rel.EndsWith('/')) continue;
                    var dest = Path.GetFullPath(Path.Combine(under, rel));
                    if (!dest.StartsWith(Path.GetFullPath(folder))) continue; // nothing outside the folder
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    e.ExtractToFile(dest, true);
                }
            }
            File.WriteAllText(Path.Combine(folder, "AppSettings.xml"), "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t<BaseUrl>http://www.roblox.com</BaseUrl>\r\n</Settings>\r\n");
        } finally { try { Directory.Delete(tmp, true); } catch { } }
        progress(1, "Installed");
        var exe = Path.Combine(folder, kind == "Studio" ? "RobloxStudioBeta.exe" : "RobloxPlayerBeta.exe");
        return new Installed(kind, version, folder, exe, "Rhyolite", OperatingSystem.IsWindows() ? FileNumber(exe) : "");
    }

    static async Task<Installed> InstallMac(string kind, string version, string folder, Action<double, string> progress, CancellationToken stop) {
        var arm = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64;
        var file = kind == "Studio" ? "RobloxStudioApp.zip" : "RobloxPlayer.zip";
        var url = $"{Cdn}/mac/{(arm ? "arm64/" : "")}{version}-{file}";
        var zip = Path.Combine(folder, ".download.zip");
        try {
            using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop)) {
                if (!r.IsSuccessStatusCode) throw new Exception("Roblox doesn't have that version for Mac (" + (int)r.StatusCode + ")");
                long total = r.Content.Headers.ContentLength ?? 1, done = 0; var speed = new Speed(total);
                await using var src = await r.Content.ReadAsStreamAsync(stop); await using var f = File.Create(zip);
                var buf = new byte[1 << 16]; int n;
                while ((n = await src.ReadAsync(buf, stop)) > 0) { await f.WriteAsync(buf.AsMemory(0, n), stop); done += n; progress(.9 * done / total, speed.Text(done)); }
            }
            progress(.92, "Unpacking...");
            // ditto keeps the app's links and permissions (a plain unzip breaks Mac apps)
            using var p = Process.Start("ditto", ["-x", "-k", zip, folder])!;
            await p.WaitForExitAsync(stop);
            if (p.ExitCode != 0) throw new Exception("couldn't unpack it");
        } finally { try { File.Delete(zip); } catch { } }
        var app = Directory.GetDirectories(folder, "*.app").FirstOrDefault() ?? throw new Exception("the download didn't have the app in it");
        Process.Start("xattr", ["-dr", "com.apple.quarantine", app])?.WaitForExit(5000);
        progress(1, "Installed");
        return new Installed(kind, version, folder, app, "Rhyolite", PlistVersion(app));
    }

    /// download speed and time left, smoothed over the last few seconds
    sealed class Speed(long total) {
        readonly Queue<(DateTime at, long done)> samples = new();
        public string Text(long done) {
            var now = DateTime.UtcNow;
            lock (samples) {
                samples.Enqueue((now, done));
                while (samples.Count > 2 && (now - samples.Peek().at).TotalSeconds > 3) samples.Dequeue();
                var (t0, d0) = samples.Peek(); double secs = (now - t0).TotalSeconds;
                if (secs < .3) return $"Downloading {FormatSize(done)} of {FormatSize(total)}";
                double rate = (done - d0) / secs; // bytes a second
                string sp = rate >= 1 << 20 ? $"{rate / (1 << 20):0.0} MB/s" : $"{rate / 1024:0} KB/s";
                string left = rate > 0 ? Left((total - done) / rate) : "";
                return $"{FormatSize(done)} of {FormatSize(total)} · {sp}{(left != "" ? " · " + left : "")}";
            }
        }
        static string Left(double s) => s >= 3600 ? $"{(int)(s / 3600)}h {(int)(s % 3600 / 60)}m left" : s >= 60 ? $"{(int)(s / 60)}m {(int)(s % 60)}s left" : $"{Math.Max(1, (int)s)}s left";
    }

    public static string FormatSize(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1 << 20):0} MB";
}
