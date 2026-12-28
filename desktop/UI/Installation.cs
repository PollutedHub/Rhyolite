using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Installation: install Roblox / Roblox Studio (any version, on any drive), see installed versions (and
/// whether they're the latest or what executors need), the Roblox apps installed (Bloxstrap, Fishstrap...),
/// and the Executors list from WEAO.
public static class Installation {
    static MainWindow W => MainWindow.I!;
    static string tab = "install";
    static Weao.Versions? versions; static string studioLatest = ""; static List<JsonObject> exploits = new();
    static List<Installer.Installed> installed = new(); static List<Installer.App> apps = new();
    static DateTime loadedAt; static bool loading;
    static readonly Dictionary<string, string> chosen = new(); // kind -> version
    static string? drive;
    sealed class Job { public double Pct; public string Text = ""; public CancellationTokenSource Stop = new(); public string Error = ""; public ProgressBar? Bar; public TextBlock? Label; }
    static readonly Dictionary<string, Job> jobs = new();
    // executor filters
    static string fPlatform = OperatingSystem.IsMacOS() ? "Mac" : "Windows", fPrice = "all", fType = "all"; static bool fUpdated;
    static Panel? host; static string confirmKey = ""; static DateTime confirmAt;

    static bool Mac => OperatingSystem.IsMacOS();
    static bool CanInstall => !OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("RHYOLITELOADER_TEST_INSTALL") is { Length: > 0 };
    public static string Activity() => tab == "executors" ? "Looking at executors" : jobs.Count > 0 ? "Installing Roblox" : "Managing Roblox installs";

    /* ---------- for the phone app (same data and installs as this page) ---------- */
    public static void EnsureLoaded() { if ((DateTime.UtcNow - loadedAt).TotalSeconds > 60) Load(); }
    public static void Reload() { loadedAt = default; Load(); }
    public static bool Loading => loading;
    public static Weao.Versions? Versions => versions;
    public static string StudioLatestVersion => studioLatest;
    public static List<JsonObject> ExploitList => exploits;
    public static List<Installer.Installed> InstalledList => installed;
    public static List<Installer.App> AppList => apps;
    public static bool CanInstallHere => CanInstall;
    public static Dictionary<string, string> Chosen => chosen;
    public static Dictionary<string, bool> CustomVersion => custom;
    public static string? DriveRoot { get => drive; set { drive = value; Redraw(); } }
    public static (double pct, string text)? JobOf(string kind) => jobs.TryGetValue(kind, out var j) ? (j.Pct, j.Text) : null;
    public static void Cancel(string kind) { if (jobs.TryGetValue(kind, out var j)) j.Stop.Cancel(); }
    public static void StartInstall(string kind, string version, Installer.Drive? d) => Start(kind, version, d);
    public static void UpdateFrom(Installer.Installed i) => UpdateInstalled(i);
    public static string DriveLabel(Installer.Drive d) => DriveName(d);
    public static void Changed() => Redraw();
    /// what a version is, as (text, "good" / "warn" / "plain")
    public static List<(string text, string kind)> ChipsFor(string kind, string version, string number = "") {
        var l = new List<(string, string)>();
        if (kind == "Studio") {
            if (version != "" && version == studioLatest) l.Add(("Latest", "good"));
            else if (version != "" && studioLatest != "") l.Add(("Older", "warn"));
            return l;
        }
        if (versions == null) return l;
        bool latest = version != "" ? version == versions.Current : number != "" && number == versions.CurrentNumber;
        if (latest) l.Add(("Latest", "good"));
        else if (version != "" && version == versions.Future) l.Add(("Next (not out yet)", "plain"));
        else if (version != "" && version == versions.Past) l.Add(("Previous", "warn"));
        else if (version != "" || number != "") l.Add(("Older", "warn"));
        if (SupportFor(version).Count > 0) l.Add(("Supported", "good"));
        else if (version != "" && exploits.Count > 0) l.Add(("No executors yet", "plain"));
        return l;
    }
    public static bool Outdated(Installer.Installed i) => i.Kind == "Studio" ? studioLatest != "" && i.Version != "" && i.Version != studioLatest
        : versions != null && ((i.Version != "" && i.Version != versions.Current && i.Version != versions.Future) || (i.Version == "" && i.Number != "" && i.Number != versions.CurrentNumber));
    public static string ExecPlatform => ExPlatform;

    public static Control Render() {
        host = new Panel();
        Draw();
        if ((DateTime.UtcNow - loadedAt).TotalSeconds > 60) Load();
        return host;
    }
    static void Load() {
        if (loading) return; loading = true;
        Task.Run(async () => {
            var v = await Weao.RobloxVersions(Mac); var ex = await Weao.Exploits(); var st = await Installer.StudioLatest();
            List<Installer.Installed> inst; List<Installer.App> ap;
            try { inst = Installer.Find(); } catch { inst = new(); }
            try { ap = Installer.Apps(); } catch { ap = new(); }
            Dispatcher.UIThread.Post(() => {
                versions = v ?? versions; exploits = ex.Count > 0 ? ex : exploits; if (st != "") studioLatest = st;
                installed = inst; apps = ap; loadedAt = DateTime.UtcNow; loading = false;
                Draw();
            });
        });
    }
    static void Redraw() { if (host?.GetVisualRoot() != null) Draw(); }

    static void Draw() {
        if (host == null) return;
        var keep = (host.Children.FirstOrDefault() as DockPanel)?.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset;
        var head = U.Row(10, U.T("Installation", 18, bold: true),
            Launched.Seg([("install", "Roblox", "Install Roblox and Roblox Studio"), ("executors", "Executors", "Executors and what they support (from WEAO)")], tab, v => { tab = v; Draw(); }),
            new Panel().Star(),
            U.Btn("Refresh", () => { loadedAt = default; Load(); }, height: 30, icon: "refresh-cw"));
        head.Margin = new Thickness(0, 0, 0, 12);
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 20) };
        if (tab == "executors") Executors(body); else Installs(body);
        var scroll = U.Scroll(body);
        var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(scroll);
        host.Children.Clear(); host.Children.Add(dock);
        if (keep is { } k) Dispatcher.UIThread.Post(() => scroll.Offset = k, DispatcherPriority.Loaded);
    }

    static TextBlock Section(string t) { var x = U.T(t.ToUpperInvariant(), 11, .5, bold: true); x.LetterSpacing = .8; x.Margin = new Thickness(2, 12, 0, 4); return x; }
    static Border Chip(string text, string fg = "Font", string bg = "Main", string? tip = null, bool mono = false) {
        var t = U.T(text, 11, 1, fg: fg); if (mono) t.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        var b = U.Box(t, bg, "Out", 6); b.Padding = new Thickness(8, 3); b.VerticalAlignment = VerticalAlignment.Center; return b.Tip(tip);
    }
    static Border Good(string t, string? tip = null) { var b = Chip(t, "Font", "Main", tip); ((TextBlock)b.Child!).Foreground = new SolidColorBrush(Color.Parse("#3ad46a")); return b; }
    static Border Warn(string t, string? tip = null) { var b = Chip(t, "Font", "Main", tip); ((TextBlock)b.Child!).Foreground = new SolidColorBrush(Color.Parse("#ffb347")); return b; }
    static Border Card(Control c, double pad = 14) { var b = U.Box(c, "Main", "Out", 12, pad); return b; }
    /// a second click within 3 s confirms
    static bool Confirm(string key, string ask) {
        if (confirmKey == key && (DateTime.UtcNow - confirmAt).TotalSeconds < 3) { confirmKey = ""; return true; }
        confirmKey = key; confirmAt = DateTime.UtcNow; W.Toast(ask); return false;
    }

    /* ---------- versions: what a version is, for the player ---------- */
    static string ExPlatform => Mac ? "Mac" : "Windows";
    static List<JsonObject> SupportFor(string version) => exploits.Where(e => Weao.PlatformOf(e) == ExPlatform && e.Str("rbxversion") == version && (e.Bool("updateStatus") || (versions != null && version != versions.Current))).ToList();
    static IEnumerable<Control> VersionChips(string kind, string version, string number = "") {
        if (kind == "Studio") {
            if (version != "" && version == studioLatest) yield return Good("Latest");
            else if (version != "" && studioLatest != "") yield return Warn("Older");
            yield break;
        }
        if (versions == null) yield break;
        bool latest = version != "" ? version == versions.Current : number != "" && number == versions.CurrentNumber;
        if (latest) yield return Good("Latest");
        else if (version != "" && version == versions.Future) yield return Chip("Next (not out yet)");
        else if (version != "" && version == versions.Past) yield return Warn("Previous");
        else if (version != "" || number != "") yield return Warn("Older", "An update is needed to play on the newest servers");
        var sup = SupportFor(version);
        if (sup.Count > 0) yield return Good("Supported", "Executors updated for this version: " + string.Join(", ", sup.Select(e => e.Str("title"))));
        else if (version != "" && exploits.Count > 0) yield return Chip("No executors yet", tip: "No updated executor lists this version");
    }
    /// what the executors need, compared with the newest Roblox
    static Control? DowngradeNote() {
        if (versions == null || exploits.Count == 0) return null;
        var mine = exploits.Where(e => Weao.PlatformOf(e) == ExPlatform).ToList();
        int onLatest = mine.Count(e => e.Bool("updateStatus") && e.Str("rbxversion") == versions.Current);
        var older = mine.Where(e => e.Str("rbxversion") != "" && e.Str("rbxversion") != versions.Current).GroupBy(e => e.Str("rbxversion")).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (older == null) return null;
        var line = U.T($"{onLatest} executor{(onLatest == 1 ? " is" : "s are")} updated for the newest Roblox. {older.Count()} still need {older.Key} (a downgrade): {string.Join(", ", older.Take(5).Select(e => e.Str("title")))}{(older.Count() > 5 ? "…" : "")}", 12, .8, wrap: true);
        var pick = U.Btn("Pick that version", () => { chosen["Player"] = older.Key; Draw(); }, height: 30);
        return Card(U.Row(10, Icons.Make("circle-alert", 18, "Acc"), line.Star(), pick), 12);
    }

    /// Roblox's versions right now (from WEAO): the live one and how long ago it came out, the next one if Roblox has
    /// already put it out ahead, and a countdown to when the live one probably stops being the newest
    static Control? VersionsCard() {
        if (versions == null) return null;
        var v = versions;
        string Ago(long at) { if (at == 0) return ""; var d = DateTime.UtcNow - DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime; return d.TotalDays >= 1 ? $"{(int)d.TotalDays}d {d.Hours}h ago" : d.TotalHours >= 1 ? $"{(int)d.TotalHours}h ago" : $"{Math.Max(1, (int)d.TotalMinutes)}m ago"; }
        TextBlock Mono(string s) { var t = U.T(s, 12, .9); t.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono"); return t; }
        var rows = new StackPanel { Spacing = 8 };
        rows.Children.Add(U.Row(10, Icons.Make("radio", 16, "Acc"), U.T("Live now", 13, bold: true), Mono(v.Current), U.T((v.CurrentNumber != "" ? v.CurrentNumber + " · " : "") + "current since " + Ago(v.CurrentAt), 12, .55), new Panel().Star()));
        if (v.HasNext) rows.Children.Add(U.Row(10, Icons.Make("clock", 16, "Acc"), U.T("Next", 13, bold: true), Mono(v.Future), U.T((v.FutureNumber != "" ? v.FutureNumber + " · " : "") + "upcoming since " + Ago(v.FutureAt), 12, .55), new Panel().Star()));
        if (v.Past != "") rows.Children.Add(U.Row(10, Icons.Make("history", 16, "Font"), U.T("Before", 13, bold: true), Mono(v.Past), U.T((v.PastNumber != "" ? v.PastNumber + " · " : "") + "out " + Ago(v.PastAt), 12, .55), new Panel().Star()));
        if (v.NextLiveEstimate is { } est) {
            var timer = U.T("", 13, bold: true, fg: "Acc");
            void Tick() {
                var left = est - DateTime.UtcNow;
                timer.Text = left.TotalSeconds <= 0 ? "any time now" : (left.TotalDays >= 1 ? $"{(int)left.TotalDays}d " : "") + $"{left.Hours}h {left.Minutes:00}m {left.Seconds:00}s";
            }
            Tick();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; t.Tick += (_, _) => { if (timer.GetVisualRoot() == null) { t.Stop(); return; } Tick(); }; t.Start();
            rows.Children.Add(U.Row(10, Icons.Make("timer", 16, "Acc"), U.T(v.HasNext ? "Next goes live in about" : "Live version probably old in", 13), timer,
                U.T("(estimate, " + est.ToLocalTime().ToString("ddd d MMM, HH:mm") + ")", 11, .45), new Panel().Star()).Tip("Worked out from how far apart Roblox's last two updates were. Roblox can update early or late."));
        }
        return Card(rows, 12);
    }

    /* ---------- the Roblox page ---------- */
    static void Installs(StackPanel p) {
        if (versions == null && loading) p.Children.Add(U.T("Loading versions…", 13, .5));
        if (VersionsCard() is { } vc) p.Children.Add(vc);
        if (!CanInstall) p.Children.Add(Card(U.T("On Linux, Roblox runs through Sober (install it from Flathub). Installed versions and the executors list still show here.", 13, .8, wrap: true)));
        p.Children.Add(Section("Download"));
        if (CanInstall) {
            if (DowngradeNote() is { } dn) p.Children.Add(dn);
            p.Children.Add(DownloadCard("Player"));
            p.Children.Add(DownloadCard("Studio"));
        }
        // installed versions, by where they came from
        p.Children.Add(Section("Installed versions"));
        if (installed.Count == 0) p.Children.Add(U.T(loading ? "Looking…" : "None found", 13, .5));
        var def = Installer.DefaultExe();
        foreach (var g in installed.GroupBy(i => i.Source)) {
            var rows = new StackPanel { Spacing = 0 };
            var label = U.T(g.Key.ToUpperInvariant(), 11, .5, bold: true); label.Margin = new Thickness(0, 0, 0, 6);
            rows.Children.Add(label);
            bool first = true;
            foreach (var i in g) {
                if (!first) rows.Children.Add(U.Line().Margin(0, 6, 0, 6)); first = false;
                rows.Children.Add(InstalledRow(i, def));
            }
            p.Children.Add(Card(rows, 12));
        }
        // the apps themselves
        p.Children.Add(Section("Applications"));
        if (apps.Count == 0) p.Children.Add(U.T(loading ? "Looking…" : OperatingSystem.IsWindows() ? "No Roblox apps found" : "None found", 13, .5));
        else {
            var list = new StackPanel();
            bool first = true;
            foreach (var a in apps) {
                if (!first) list.Children.Add(U.Line().Margin(0, 6, 0, 6)); first = false;
                var name = U.V(1, U.T(a.Name, 13, bold: true), U.T(string.Join(" · ", new[] { a.Publisher, a.Version }.Where(x => x != "")), 11, .5));
                var r = U.Row(10, ProgIcon(a.Exe, a.Name.Contains("strap", StringComparison.OrdinalIgnoreCase) ? "package" : "gamepad-2", 28,
                    a.Name.Contains("strap", StringComparison.OrdinalIgnoreCase) ? null : a.Name.Contains("Studio", StringComparison.OrdinalIgnoreCase) ? "Studio" : "Player"), name.Star());
                if (a.Folder != "" && Directory.Exists(a.Folder)) Add(r, Icon("folder-open", "Open its folder", () => Installer.OpenFolder(a.Folder)));
                if (a.Uninstall != "") Add(r, Icon("trash-2", "Uninstall", () => { if (Confirm("un" + a.Name, $"Click the bin again to uninstall {a.Name}")) { try { Installer.Uninstall(a); W.Toast($"{a.Name}'s uninstaller opened"); } catch (Exception e) { W.Toast("Couldn't: " + e.Message); } } }, risky: true));
                list.Children.Add(r);
            }
            p.Children.Add(Card(list, 12));
        }
    }
    /// the program's own icon (once it's installed somewhere), else a plain one
    public static Control ProgIcon(string? exe, string fallback, double size, string? official = null) {
        var holder = new Panel { Width = size, Height = size };
        holder.Children.Add(Icons.Make(fallback, size * .6, "Acc").Margin(size * .2, size * .2, 0, 0));
        void Put(Avalonia.Media.Imaging.Bitmap bmp) { holder.Children.Clear(); holder.Children.Add(new Image { Source = bmp, Width = size, Height = size }); }
        void Show(Avalonia.Media.Imaging.Bitmap bmp) => Dispatcher.UIThread.Post(() => Put(bmp));
        // already worked out (drawn before): straight away, no flash of the plain icon
        var ready = official != null ? AppIcon.Official(official) : !string.IsNullOrEmpty(exe) ? AppIcon.Of(exe) : null;
        if (ready is { IsCompletedSuccessfully: true, Result: { } have }) { Put(have); return holder; }
        // Roblox / Studio: their own icon from Roblox (installed or not); other apps: the icon their program has
        if (official != null) AppIcon.Official(official).ContinueWith(t => { if (t.Result is { } b) Show(b); else if (!string.IsNullOrEmpty(exe)) AppIcon.Of(exe).ContinueWith(t2 => { if (t2.Result is { } b2) Show(b2); }); });
        else if (!string.IsNullOrEmpty(exe)) AppIcon.Of(exe).ContinueWith(t => { if (t.Result is { } bmp) Show(bmp); });
        return holder;
    }
    /// where to read Roblox's / Studio's icon from on this computer
    static string? IconSource(string kind) {
        var i = installed.FirstOrDefault(x => x.Kind == kind)?.Exe;
        if (i != null) return i;
        var app = apps.FirstOrDefault(a => kind == "Studio" ? a.Name.Contains("Studio", StringComparison.OrdinalIgnoreCase) : a.Name.Contains("Roblox", StringComparison.OrdinalIgnoreCase) && !a.Name.Contains("Studio", StringComparison.OrdinalIgnoreCase));
        return app?.Exe is { Length: > 0 } e && (File.Exists(e) || Directory.Exists(e)) ? e : null;
    }
    static void Add(Grid row, Control c) { row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); c.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(c, row.ColumnDefinitions.Count - 1); row.Children.Add(c); }
    static Border Icon(string icon, string tip, Action a, bool risky = false) {
        var b = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = Icons.Make(icon, 15, risky ? "Risky" : "Font"), Opacity = .75 };
        b.Child.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerEntered += (_, _) => { b.Opacity = 1; b.Bg("MainHalf"); }; b.PointerExited += (_, _) => { b.Opacity = .75; b.Background = Brushes.Transparent; };
        return b.Click(a).Tip(tip);
    }

    static Control InstalledRow(Installer.Installed i, string def) {
        bool isDefault = def != "" && def.Equals(i.Exe, StringComparison.OrdinalIgnoreCase);
        var title = U.H(8, U.T(i.Kind == "Studio" ? "Roblox Studio" : "Roblox", 14, bold: true));
        foreach (var c in VersionChips(i.Kind, i.Version, i.Number)) title.Children.Add(c);
        bool auto = Installer.LinksAuto;
        if (isDefault) title.Children.Add(Chip(auto ? "Opens Roblox links (auto)" : "Opens Roblox links", "Acc", tip: auto
            ? "Joining from the website (or this app) opens the current Roblox version: this one now, and the new one after you update"
            : "roblox:// links (joining games from the website or this app) always open this version"));
        bool outdated = i.Kind == "Studio" ? studioLatest != "" && i.Version != "" && i.Version != studioLatest : versions != null && ((i.Version != "" && i.Version != versions.Current && i.Version != versions.Future) || (i.Version == "" && i.Number != "" && i.Number != versions.CurrentNumber));
        if (outdated && CanInstall) title.Children.Add(jobs.ContainsKey(i.Kind) ? Chip("Updating…", "Acc") : U.Btn("Update", () => UpdateInstalled(i), primary: true, height: 24, icon: "refresh-cw", tip: "Removes this version, fetches the newest and installs it"));
        var ver = U.T(i.Version != "" ? i.Version : i.Number, 11, .55); ver.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        var r = U.Row(10, ProgIcon(i.Exe, i.Kind == "Studio" ? "hammer" : "gamepad-2", 30, i.Kind), U.V(3, title, ver).Star(),
            U.Btn("Launch", () => { try { Installer.Launch(i); W.Toast("Starting " + (i.Kind == "Studio" ? "Roblox Studio" : "Roblox")); } catch (Exception e) { W.Toast("Couldn't start it: " + e.Message); } }, primary: true, height: 32, icon: "play"));
        Border? more = null;
        more = Icon("ellipsis-vertical", "More", () => {
            var items = new List<string>();
            if (OperatingSystem.IsWindows() && i.Kind == "Player" && (!isDefault || auto)) items.Add("Use for Roblox links");
            if (OperatingSystem.IsWindows() && i.Kind == "Player" && isDefault && !auto) items.Add("Pick the version automatically");
            items.Add("Open folder");
            items.Add("Uninstall");
            Menu.Show(more!, items, Array.Empty<string>(), pick => {
                switch (pick) {
                    case "Use for Roblox links": try { Installer.MakeDefault(i); W.Toast("Roblox links now always open " + i.Version); } catch (Exception e) { W.Toast("Couldn't: " + e.Message); } Redraw(); break;
                    case "Pick the version automatically": try { Installer.MakeAuto(); W.Toast("Roblox links now open the current Roblox version"); } catch (Exception e) { W.Toast("Couldn't: " + e.Message); } Redraw(); break;
                    case "Open folder": Installer.OpenFolder(i.Folder); break;
                    case "Uninstall":
                        var what = (i.Kind == "Studio" ? "Roblox Studio " : "Roblox ") + (i.Version != "" ? i.Version : i.Number);
                        if (Confirm("del" + i.Folder + i.Kind, "Choose Uninstall again to remove " + what + " from this computer")) {
                            Task.Run(() => {
                                try { var done = Installer.UninstallInstalled(i); Dispatcher.UIThread.Post(() => { W.Toast(done); loadedAt = default; Load(); }); }
                                catch (Exception e) { Dispatcher.UIThread.Post(() => W.Toast("Couldn't uninstall it (close it first if it's open): " + e.Message)); }
                            });
                        }
                        break;
                }
                return null;
            });
        });
        Add(r, more);
        return r;
    }

    static Control DownloadCard(string kind) {
        bool studio = kind == "Studio";
        // versions to pick from
        var opts = new List<(string label, string version)>();
        if (studio) { if (studioLatest != "") opts.Add(("Latest · " + studioLatest, studioLatest)); }
        else if (versions != null) {
            if (versions.Current != "") opts.Add(("Latest · " + versions.Current, versions.Current));
            if (versions.Past != "" && versions.Past != versions.Current) opts.Add(("Previous · " + versions.Past, versions.Past));
            if (versions.Future != "" && versions.Future != versions.Current && versions.Future != versions.Past) opts.Add(("Next · " + versions.Future, versions.Future));
            foreach (var g in exploits.Where(e => Weao.PlatformOf(e) == ExPlatform && e.Str("rbxversion").StartsWith("version-")).GroupBy(e => e.Str("rbxversion")))
                if (opts.All(o => o.version != g.Key)) opts.Add((g.Key + " · " + string.Join(", ", g.Take(3).Select(e => e.Str("title"))), g.Key));
        }
        if (!chosen.TryGetValue(kind, out var version) || version == "") version = opts.FirstOrDefault().version ?? "";
        chosen[kind] = version;

        var verText = U.T(version == "" ? "Pick a version" : version, 12); verText.FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono");
        var verChip = U.Box(U.H(6, verText, Icons.Make("chevron-down", 14, "Font")), "Bg", "Out", 8); verChip.Padding = new Thickness(10, 4); verChip.Hover();
        verChip.Click(() => Menu.Show(verChip, opts.Select(o => o.label).Append("Type a version…").ToList(), opts.Where(o => o.version == version).Select(o => o.label).ToList(), pick => {
            if (pick == "Type a version…") { custom[kind] = true; Draw(); return null; }
            chosen[kind] = opts.First(o => o.label == pick).version; custom[kind] = false; Draw(); return null;
        }));
        var row2 = U.H(8, verChip); row2.VerticalAlignment = VerticalAlignment.Center;
        foreach (var c in VersionChips(kind, version)) row2.Children.Add(c);

        // where it goes
        var drives = Installer.Drives();
        drive ??= drives.FirstOrDefault()?.Root;
        var d = drives.FirstOrDefault(x => x.Root == drive) ?? drives.FirstOrDefault();
        var driveText = U.T(d == null ? "Choose a drive" : DriveName(d), 12);
        var driveChip = U.Box(U.H(6, Icons.Make("hard-drive", 14, "Acc"), driveText, Icons.Make("chevron-down", 14, "Font")), "Bg", "Out", 8); driveChip.Padding = new Thickness(10, 4); driveChip.Hover();
        driveChip.Click(() => Menu.Show(driveChip, drives.Select(DriveName).ToList(), d == null ? Array.Empty<string>() : [DriveName(d)], pick => { drive = drives.First(x => DriveName(x) == pick).Root; Draw(); return null; }));
        ToolTip.SetTip(driveChip, d == null ? "" : "Installs to " + Installer.FolderFor(d.Root, kind, version == "" ? "version-…" : version));

        var info = new StackPanel { Spacing = 8 };
        info.Children.Add(U.V(1, U.T(studio ? "Roblox Studio" : "Roblox", 18, bold: true), U.T(studio ? "Build games" : "Play games", 12, .55)));
        info.Children.Add(row2);
        if (custom.GetValueOrDefault(kind)) {
            var box = new TextBox { Text = version, Watermark = "version-0123456789abcdef", Width = 260, FontSize = 12, FontFamily = new FontFamily("avares://RhyoliteLoader/Assets#Roboto Mono"), HorizontalAlignment = HorizontalAlignment.Left };
            box.TextChanged += (_, _) => chosen[kind] = (box.Text ?? "").Trim();
            box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { custom[kind] = false; Draw(); } };
            info.Children.Add(box);
        }
        info.Children.Add(driveChip.Margin(0, 0, 0, 0)); driveChip.HorizontalAlignment = HorizontalAlignment.Left;

        Control action;
        if (jobs.TryGetValue(kind, out var job)) {
            job.Bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = job.Pct, Width = 200, Height = 6 }; job.Bar.Bind(ProgressBar.ForegroundProperty, U.Res("Acc"));
            job.Label = U.T(job.Text, 11, .7); job.Label.MaxWidth = 260; job.Label.TextTrimming = TextTrimming.CharacterEllipsis;
            action = U.V(6, job.Bar, job.Label, U.Btn("Cancel", () => job.Stop.Cancel(), height: 28));
        } else {
            var already = installed.Any(i => i.Kind == kind && i.Version == version);
            action = U.Btn(already ? "Reinstall" : "Install", () => Start(kind, chosen[kind], d), primary: !already, height: 36, icon: "download");
        }
        var icon = U.Box(ProgIcon(IconSource(kind), studio ? "hammer" : "gamepad-2", 44, kind), "Bg", "Out", 14); icon.Width = icon.Height = 64; ((Control)icon.Child!).HorizontalAlignment = HorizontalAlignment.Center; ((Control)icon.Child!).VerticalAlignment = VerticalAlignment.Center;
        action.VerticalAlignment = VerticalAlignment.Center;
        return Card(U.Row(14, icon, info.Star(), action), 16);
    }
    static readonly Dictionary<string, bool> custom = new();
    static string DriveName(Installer.Drive d) {
        var name = OperatingSystem.IsWindows() ? d.Root.TrimEnd('\\') : d.Root == "/" ? (OperatingSystem.IsMacOS() ? "This Mac" : "This computer") : Path.GetFileName(d.Root.TrimEnd('/'));
        if (OperatingSystem.IsWindows() && d.Label != "") name += " " + d.Label;
        return $"{name} · {Installer.FormatSize(d.Free)} free";
    }

    static void Start(string kind, string version, Installer.Drive? d) {
        if (d == null) { W.Toast("Choose a drive first"); return; }
        if (version == "") { W.Toast("Pick a version first"); return; }
        if (jobs.ContainsKey(kind)) return;
        var job = new Job { Text = "Starting…" }; jobs[kind] = job; Draw();
        var folder = Installer.FolderFor(d.Root, kind, version);
        DateTime last = default;
        Task.Run(async () => {
            try {
                await Installer.Install(kind, version, folder, (pct, text) => {
                    job.Pct = pct; job.Text = text;
                    if ((DateTime.UtcNow - last).TotalMilliseconds < 100 && pct < 1) return; last = DateTime.UtcNow;
                    Dispatcher.UIThread.Post(() => { if (job.Bar != null) job.Bar.Value = job.Pct; if (job.Label != null) job.Label.Text = job.Text; });
                }, job.Stop.Token);
                Dispatcher.UIThread.Post(() => { jobs.Remove(kind); W.Toast((kind == "Studio" ? "Roblox Studio " : "Roblox ") + version + " installed"); loadedAt = default; Load(); Redraw(); });
            } catch (Exception e) {
                if (job.Stop.IsCancellationRequested) try { if (Directory.Exists(folder) && !Installer.Find().Any(i => i.Folder == folder)) Directory.Delete(folder, true); } catch { }
                Dispatcher.UIThread.Post(() => { jobs.Remove(kind); W.Toast(job.Stop.IsCancellationRequested ? "Install cancelled" : "Install failed: " + e.Message); Redraw(); });
            }
        });
    }

    /// Update: 1 remove the old version, 2 fetch the newest, 3 install it
    static void UpdateInstalled(Installer.Installed i) {
        var kind = i.Kind; var version = kind == "Studio" ? studioLatest : versions?.Current ?? "";
        if (version == "") { W.Toast("The newest version isn't known yet. Try Refresh"); return; }
        if (jobs.ContainsKey(kind)) return;
        var d = Installer.Drives().OrderByDescending(x => i.Folder.StartsWith(x.Root, StringComparison.OrdinalIgnoreCase) ? x.Root.Length : 0).FirstOrDefault();
        if (d == null) { W.Toast("No drive to install on"); return; }
        var def = Installer.DefaultExe(); bool wasDefault = def != "" && def.Equals(i.Exe, StringComparison.OrdinalIgnoreCase);
        var job = new Job { Text = "1/3 Removing the old version…" }; jobs[kind] = job; Draw();
        var folder = Installer.FolderFor(d.Root, kind, version);
        void Say(string t, double pct) { job.Text = t; job.Pct = pct; Dispatcher.UIThread.Post(() => { if (job.Bar != null) job.Bar.Value = pct; if (job.Label != null) job.Label.Text = t; }); }
        Task.Run(async () => {
            try {
                if (i.Ours) Installer.Delete(i); // versions that came from Roblox / Bloxstrap are theirs: left alone
                Say("2/3 Fetching the newest version…", 0);
                var now = await Installer.Install(kind, version, folder, (pct, text) => Say((pct < .5 ? "2/3 Fetching: " : "3/3 Installing: ") + text, pct), job.Stop.Token);
                if (wasDefault && AccountSettings.Get().LinksPinned) try { Installer.MakeDefault(now); } catch { } // (Auto picks the new one by itself)
                Dispatcher.UIThread.Post(() => { jobs.Remove(kind); W.Toast((kind == "Studio" ? "Roblox Studio" : "Roblox") + " updated to " + version); loadedAt = default; Load(); Redraw(); });
            } catch (Exception e) {
                Dispatcher.UIThread.Post(() => { jobs.Remove(kind); W.Toast(job.Stop.IsCancellationRequested ? "Update cancelled" : "Update failed: " + e.Message); loadedAt = default; Load(); Redraw(); });
            }
        });
    }

    /* ---------- executors (WEAO) ---------- */
    static string execSearch = "";
    static bool HideDetected => Prefs.Get("hideDetected") == "1";
    static void Executors(StackPanel p) {
        var filters = new StackPanel { Spacing = 6 };
        var box = new TextBox { Text = execSearch, Watermark = "Search executors (Real, Wave, Volt…)", Height = 34, MinHeight = 34, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10) };
        filters.Children.Add(box);
        filters.Children.Add(Launched.Seg([("all", "All", ""), ("Windows", "Windows", ""), ("Mac", "Mac", ""), ("Android", "Android", ""), ("iOS", "iOS", "")], fPlatform, v => { fPlatform = v; Draw(); }));
        filters.Children.Add(U.H(16,
            Launched.Seg([("all", "Any price", ""), ("free", "Free", "No key system"), ("key", "Free with key", "Free, with a key system"), ("paid", "Paid", "")], fPrice, v => { fPrice = v; Draw(); }),
            Launched.Seg([("all", "Any type", ""), ("internal", "Internal", "Injects into Roblox"), ("external", "External", "Reads Roblox from outside")], fType, v => { fType = v; Draw(); }),
            Launched.Seg([("all", "Updated or not", ""), ("updated", "Updated only", "Works on its Roblox version now")], fUpdated ? "updated" : "all", v => { fUpdated = v == "updated"; Draw(); }),
            Launched.Seg([("show", "Detected tag", "WEAO's own flag: the executor was caught in a Roblox banwave"), ("hide", "Hide it", "Leave the Detected tag off the cards")], HideDetected ? "hide" : "show", v => { Prefs.Set("hideDetected", v == "hide" ? "1" : "0"); Draw(); })));
        p.Children.Add(filters);
        if (exploits.Count == 0) { p.Children.Add(U.T(loading ? "Loading executors…" : "Couldn't load the list (WEAO). Try Refresh.", 13, .5)); return; }
        var results = new StackPanel { Spacing = 4 }; p.Children.Add(results);
        void Fill() {
            results.Children.Clear();
            var q = (execSearch != "" ? execSearch : W.S.Search).Trim();
            var list = exploits.Where(e => fPlatform == "all" || Weao.PlatformOf(e) == fPlatform)
                .Where(e => q == "" || e.Str("title").Contains(q, StringComparison.OrdinalIgnoreCase))
                .Where(e => fPrice switch { "free" => e.Bool("free") && !e.Bool("keysystem"), "key" => e.Bool("free") && e.Bool("keysystem"), "paid" => !e.Bool("free"), _ => true })
                .Where(e => fType switch { "internal" => !Weao.External(e), "external" => Weao.External(e), _ => true })
                .Where(e => !fUpdated || e.Bool("updateStatus"))
                .OrderByDescending(e => e.Bool("updateStatus")).ThenBy(e => e.Long("index", 999)).ToList();
            var count = U.T($"{list.Count} executor{(list.Count == 1 ? "" : "s")}" + (versions != null && fPlatform == ExPlatform ? $" · newest Roblox: {versions.Current}" : ""), 12, .5); count.Margin = new Thickness(2, 4, 0, 2);
            results.Children.Add(count);
            if (list.Count == 0) { results.Children.Add(U.T("No executor matches that", 13, .5)); return; }
            var grid = new CardGrid(270, 10);
            foreach (var e in list) grid.Children.Add(ExecutorCard(e));
            results.Children.Add(grid);
        }
        box.TextChanged += (_, _) => { execSearch = box.Text ?? ""; Fill(); };
        Fill();
    }
    static Control ExecutorCard(JsonObject e) {
        var logo = e.Obj("slug").Str("logo");
        // the executor's own logo; its first letter until (and unless) that loads, never Rhyolite's logo
        Control pic = logo != "" ? Launched.RemoteImageOr(RobloxWeb.Image(logo), 40, 10, LetterIcon(e.Str("title"))) : LetterIcon(e.Str("title"));
        var title = U.V(1, U.T(e.Str("title"), 15, bold: true), U.T(string.Join(" · ", new[] { e.Str("version") is { Length: > 0 } v0 ? (char.IsDigit(v0[0]) ? "v" + v0 : v0) : "", e.Str("platform"), Weao.External(e) ? "External" : "Internal" }.Where(x => x != "")), 11, .55));
        var chips = new WrapPanel();
        void C(Control c) { c.Margin = new Thickness(0, 0, 5, 5); chips.Children.Add(c); }
        C(e.Bool("updateStatus") ? Good("Updated") : Warn("Not updated", "Doesn't work on the newest Roblox yet"));
        C(e.Bool("free") ? (e.Bool("keysystem") ? Chip("Free · key system") : Good("Free")) : Chip(e.Str("cost") != "" ? e.Str("cost") : "Paid"));
        if (e.Bool("detected") && !HideDetected) C(Warn("Detected", e.Str("detectionReason") != "" ? e.Str("detectionReason") : "WEAO lists it as detected: use an alt account"));
        if (e["suncPercentage"] != null) C(Chip($"sUNC {e.Long("suncPercentage")}%"));
        if (e["uncPercentage"] != null) C(Chip($"UNC {e.Long("uncPercentage")}%"));
        if (e.Bool("decompiler")) C(Chip("Decompiler"));
        if (e.Bool("multiInject")) C(Chip("Multi-instance"));
        if (e.Bool("beta")) C(Chip("Beta"));
        var rv = e.Str("rbxversion");
        var support = U.T(rv == "" ? "" : versions != null && Weao.PlatformOf(e) == ExPlatform ? (rv == versions.Current ? "Works on the newest Roblox" : $"Needs Roblox {rv} (downgrade)") : "For Roblox " + rv, 12, .75, wrap: true);
        var date = U.T(e.Str("updatedDate") != "" ? "Updated " + e.Str("updatedDate") : "", 11, .45);
        var links = new WrapPanel();
        void L(string label, string url, string icon, bool primary = false) { if (url.StartsWith("http")) links.Children.Add(U.Btn(label, () => OpenUrl(url), primary: primary, height: 28, icon: icon).Margin(0, 0, 6, 6)); }
        L("Website", e.Str("websitelink"), "globe");
        L("Discord", e.Str("discordlink"), "message-circle");
        if (!e.Bool("free")) L("Buy", e.Str("purchaselink"), "shopping-cart", true);
        if (rv.StartsWith("version-") && Weao.PlatformOf(e) == ExPlatform && versions != null && rv != versions.Current)
            links.Children.Add(U.Btn("Get this Roblox", () => { chosen["Player"] = rv; tab = "install"; Draw(); }, height: 28, icon: "download", tip: "Pick " + rv + " to install").Margin(0, 0, 6, 6));
        var col = U.V(8, U.Row(10, pic, title.Star()), chips, support, date, links);
        return Card(col, 14);
    }
    static Control LetterIcon(string name) {
        var b = U.Box(U.T(name.Length > 0 ? name[..1].ToUpperInvariant() : "?", 18, bold: true, fg: "Acc"), "Bg", "Out", 10); b.Width = b.Height = 40;
        ((Control)b.Child!).HorizontalAlignment = HorizontalAlignment.Center; ((Control)b.Child!).VerticalAlignment = VerticalAlignment.Center; return b;
    }
    public static void OpenUrl(string url) {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return;
        try {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            else Process.Start(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [u.AbsoluteUri])?.Dispose();
        } catch { }
    }
}
