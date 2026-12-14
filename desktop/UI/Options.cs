using Avalonia.VisualTree;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Settings > Options: game settings, account settings, device linking, app settings.
public static class Options {
    static MainWindow W => MainWindow.I!;
    static State S => W.S;
    static string page = Prefs.Get("optPage", "game");

    /// the pages on Settings' left: the four main ones, and the parts of App settings that have their own page now
    public static readonly (string id, string label, string icon)[] Pages = new (string id, string label, string icon)[] {
        ("game", "Game settings", "gamepad-2"), ("headless", "Headless settings", "eye-off"), ("account", "Account settings", "circle-user"), ("devices", "Device linking", "monitor-smartphone"),
        ("app", "App settings", "settings"), ("configs", "Configs", "save"), ("theme", "Theme", "palette"), ("music", "Music player", "music"), ("alerts", "Notifications", "bell"),
        ("mcp", "AI control (MCP)", "bot"), ("telegram", "Telegram bot", "send"), ("discord", "Discord", "message-circle"),
    }.Where(p => p.id != "headless" || OperatingSystem.IsWindows() || Program.Testing).ToArray(); // (headless is Windows only)
    // pages made of App settings' sections (by their heading)
    static readonly Dictionary<string, string> fromApp = new() {
        ["theme"] = "Theme", ["music"] = "Music player", ["alerts"] = "Notifications", ["mcp"] = "RhyoliteMcp (AI control)", ["telegram"] = "Telegram bot", ["discord"] = "Discord Rich Presence",
    };
    public static string Page { get => page; set { page = value; Prefs.Set("optPage", value); } }

    static Control PageBody(string id) {
        switch (id) {
            case "account": return Accounts();
            case "devices": return Devices();
            case "game": return Game();
            case "headless": return HeadlessPage();
            case "configs": return ConfigsPage();
        }
        var app = App();
        if (app is not StackPanel m) return app;
        var kids = m.Children.ToList();
        // the sections each page takes: a heading and everything up to the next heading
        List<Control> Section(string heading) {
            var outp = new List<Control>(); bool on = false;
            foreach (var k in kids) {
                if (IsHeading(k)) { if (on) break; on = (k as TextBlock)?.Text == heading; if (on) continue; }
                if (on) outp.Add(k);
            }
            return outp;
        }
        if (fromApp.TryGetValue(id, out var head)) {
            var part = Section(head);
            foreach (var k in part) m.Children.Remove(k);
            var sp = new StackPanel { Spacing = 4 };
            foreach (var k in part) sp.Children.Add(k);
            return sp;
        }
        // App settings: what's left once the other pages have taken theirs
        foreach (var h in fromApp.Values) {
            var part = Section(h);
            foreach (var k in part) m.Children.Remove(k);
            foreach (var k in kids.Where(k => IsHeading(k) && (k as TextBlock)?.Text == h).ToList()) m.Children.Remove(k);
        }
        return m;
    }

    public static Control Render() {
        if (!Pages.Any(p => p.id == page)) page = "game";
        // search: every page's settings, only the ones that match (a matching heading shows its whole section)
        // (pages keep a readable width, left-aligned: their rows line up like a list)
        var holder = new ContentControl { MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var title = U.T(Pages.First(p => p.id == page).label, 20, bold: true);
        void Show() {
            var q = query.Trim();
            if (q == "") { title.Text = Pages.First(p => p.id == page).label; holder.Content = PageBody(page); return; }
            title.Text = "Search";
            var found = new StackPanel { Spacing = 6 };
            foreach (var (id, label, _) in Pages) {
                Control body; try { body = PageBody(id); } catch { continue; }
                if (!Keep(body, q) && !label.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                if (label.Contains(q, StringComparison.OrdinalIgnoreCase)) Unhide(body);
                var pid = id;
                var go = U.T(label + "  →", 12, .55); go.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
                go.PointerPressed += (_, _) => { query = ""; Page = pid; Settings.Render(); };
                found.Children.Add(go.Margin(0, 10, 0, 0));
                found.Children.Add(body);
            }
            if (found.Children.Count == 0) found.Children.Add(U.T("No settings match \"" + q + "\"", 13, .6).Margin(0, 10, 0, 0));
            holder.Content = found;
        }
        var search = new TextBox { Text = query, Watermark = "Search all settings", Width = 260, Height = 34, MinHeight = 34, CornerRadius = new CornerRadius(999), Padding = new Thickness(34, 6, 10, 6), VerticalContentAlignment = VerticalAlignment.Center };
        var sIcon = Icons.Make("search", 15, "Font"); sIcon.HorizontalAlignment = HorizontalAlignment.Left; sIcon.Margin = new Thickness(12, 0, 0, 0); sIcon.IsHitTestVisible = false; sIcon.Opacity = .6;
        var searchBox = new Panel { Children = { search, sIcon }, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 44, 0) }; // (clear of the close button)
        search.TextChanged += (_, _) => { query = search.Text ?? ""; Show(); };
        Show();
        return U.V(14, U.Row(10, title.Star(), searchBox), holder);
    }
    static void Unhide(Control c) { c.IsVisible = true; if (c is Panel p) foreach (var k in p.Children) Unhide(k); else if (c is Decorator d && d.Child != null) Unhide(d.Child); }
    static string query = "";

    /// shows only the parts of a settings page whose words contain the search
    static bool Keep(Control c, string q) {
        if (c is Panel p and (StackPanel or WrapPanel) && p.Children.Count > 0) {
            var kids = p.Children.ToList(); var keep = new bool[kids.Count]; bool any = false;
            for (int i = 0; i < kids.Count; i++) keep[i] = Keep(kids[i], q);
            // headings: shown when something under them is; a matching heading shows its whole section
            for (int i = 0; i < kids.Count; i++) {
                if (!IsHeading(kids[i])) continue;
                bool hit = Words(kids[i]).Contains(q, StringComparison.OrdinalIgnoreCase), under = false;
                for (int j = i + 1; j < kids.Count && !IsHeading(kids[j]); j++) { if (hit) keep[j] = true; under |= keep[j]; }
                keep[i] = hit || under;
            }
            for (int i = 0; i < kids.Count; i++) { kids[i].IsVisible = keep[i]; any |= keep[i]; }
            return any;
        }
        return Words(c).Contains(q, StringComparison.OrdinalIgnoreCase);
    }
    static bool IsHeading(Control c) => c is TextBlock t && t.FontWeight >= FontWeight.Bold && t.FontSize >= 14;
    static string Words(Control? c) => c switch {
        null => "",
        TextBlock t => t.Text ?? "",
        TextBox b => (b.Text ?? "") + " " + (b.Watermark ?? ""),
        Panel p => string.Join(" ", p.Children.Select(Words)),
        Decorator d => Words(d.Child),
        ContentControl cc => cc.Content is Control k ? Words(k) : cc.Content?.ToString() ?? "",
        _ => "",
    };

    static Control H(string t) => U.T(t, 14, bold: true).Margin(0, 10, 0, 2);
    static Border SwitchRow(string text, string sub, bool on, Action<bool> toggle) {
        var sw = new SwitchView { On = on, VerticalAlignment = VerticalAlignment.Center };
        // a short line under the name (its first sentence); the whole explanation is in the tooltip
        var shortSub = Short(sub);
        var title = U.T(text, 13, bold: true);
        Control t = shortSub != "" ? U.V(2, title, new TextBlock { Text = shortSub, FontSize = 11, Opacity = .5, TextTrimming = TextTrimming.CharacterEllipsis }.Fg("Font")) : title;
        t.VerticalAlignment = VerticalAlignment.Center;
        var r = new Border { Child = U.Row(14, t.Star(), sw), Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 4), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch };
        r.Bg("Main"); r.BorderThickness = new Thickness(1); r.Edge("Main"); r.Hover("Main", "Out");
        if (sub != "" && sub != shortSub) ToolTip.SetTip(r, sub);
        return r.Click(() => { sw.On = !sw.On; toggle(sw.On); });
    }
    /// the first sentence of an explanation, kept short
    static string Short(string sub) {
        if (string.IsNullOrWhiteSpace(sub)) return "";
        var s = sub.Trim();
        foreach (var stop in new[] { ". ", ": ", " (", "; ", ", so ", ", and " }) { int i = s.IndexOf(stop, StringComparison.Ordinal); if (i > 12) s = s[..i]; }
        s = s.TrimEnd('.', ':', ',');
        return s.Length > 90 ? s[..87].TrimEnd() + "…" : s;
    }
    static Control Cards(List<(string id, string label, string desc)> items, string cur, Action<string> pick) {
        var g = new WrapPanel();
        foreach (var (id, label, desc) in items) {
            bool on = id == cur;
            var c = U.Box(desc == "" ? U.T(label, 13, bold: true) : U.V(2, U.T(label, 13, bold: true), U.T(desc, 11, .5)), "Main", on ? "Acc" : "Out", 12, 12);
            c.MinWidth = 140; c.Margin = new Thickness(0, 0, 8, 8); if (!on) c.Hover();
            g.Children.Add(c.Click(() => { if (!on) pick(id); })); // the one already picked: nothing to redraw
        }
        return g;
    }

    /* ---------- game settings (launch-time) ---------- */
    /// Configs: settings saved under a name, exported to a file and imported back (never accounts or anything secret)
    static Control ConfigsPage() {
        var box = new StackPanel { Spacing = 6 };
        void Draw() {
            box.Children.Clear();
            box.Children.Add(H("Configs"));
            box.Children.Add(U.T("A config holds your settings: app settings, theme, headless settings, game settings and the Accounts tab's options. Never your accounts, cookies, logins, the password lock, webhooks, the Telegram bot or any key, so a config is safe to share.", 12, .6, wrap: true));
            // save
            var name = new TextBox { Watermark = "Config name", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, Width = 260 };
            void SaveIt() {
                var n = (name.Text ?? "").Trim(); if (n == "") { W.Toast("Give it a name first"); return; }
                try { Configs.Save(n); W.Toast("Saved \"" + n + "\""); Draw(); } catch (Exception e) { W.Toast("Couldn't save: " + e.Message); }
            }
            name.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) SaveIt(); };
            box.Children.Add(U.H(8, name, U.Btn("Save config", SaveIt, primary: true, height: 34, icon: "save")));
            box.Children.Add(U.H(8,
                U.Btn("Export config", () => ExportConfig(box, Configs.Current("My config"), "RhyoliteConfig"), height: 34, icon: "upload", tip: "Saves your current settings to a file you pick"),
                U.Btn("Import config", () => ImportConfig(box, Draw), height: 34, icon: "download", tip: "Pick a config .json: its settings replace yours")).Margin(0, 4, 0, 0));
            // saved ones
            box.Children.Add(H("Saved configs"));
            var list = Configs.List();
            if (list.Count == 0) box.Children.Add(U.T("None yet: type a name and press Save config.", 12, .5));
            foreach (var c in list) {
                var cc = c;
                var row = U.Row(8, U.V(1, U.T(c.Name, 13, bold: true), U.T("Saved " + c.At.ToString("d MMM yyyy, HH:mm"), 11, .5)).Star(),
                    U.Btn("Load", () => {
                        try { var res = Configs.Apply((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cc.File))!); AfterLoad(); W.Toast("Loaded \"" + cc.Name + "\": " + res); }
                        catch (Exception e) { W.Toast("Couldn't load: " + e.Message); }
                    }, primary: true, height: 30, icon: "check"),
                    U.Btn("", () => { try { ExportConfig(box, (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cc.File))!, cc.Name); } catch (Exception e) { W.Toast("Couldn't export: " + e.Message); } }, height: 30, icon: "upload", tip: "Export this config to a file"),
                    U.Btn("", () => { try { File.Delete(cc.File); W.Toast("Deleted \"" + cc.Name + "\""); } catch { } Draw(); }, risky: true, height: 30, icon: "trash-2", tip: "Delete this config"));
                var b = U.Box(row, "Main", "Out", 10, 10); b.MaxWidth = 640; b.HorizontalAlignment = HorizontalAlignment.Left;
                box.Children.Add(b);
            }
        }
        Draw();
        return box;
    }
    /// a config's settings are in place: the window shows them (theme, size), and the settings pages are drawn again
    static void AfterLoad() { W.ApplyAppTheme(); W.ApplyScale(); W.RenderAll(); Settings.Render(); }
    static async void ExportConfig(Control from, System.Text.Json.Nodes.JsonObject cfg, string name) {
        try {
            var sp = TopLevel.GetTopLevel(from)?.StorageProvider; if (sp == null) return;
            var safe = new string(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());
            var f = await sp.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { Title = "Export config", SuggestedFileName = safe + ".json", DefaultExtension = "json", FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType("Rhyolite config") { Patterns = ["*.json"] }] });
            if (f == null) return;
            await using var st = await f.OpenWriteAsync(); st.SetLength(0);
            await using var w = new StreamWriter(st); await w.WriteAsync(cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            W.Toast("Config exported");
        } catch (Exception e) { W.Toast("Couldn't export: " + e.Message); }
    }
    static async void ImportConfig(Control from, Action redraw) {
        try {
            var sp = TopLevel.GetTopLevel(from)?.StorageProvider; if (sp == null) return;
            var files = await sp.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Import config", AllowMultiple = false, FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Rhyolite config") { Patterns = ["*.json"] }] });
            if (files.Count == 0) return;
            await using var st = await files[0].OpenReadAsync(); using var r = new StreamReader(st);
            var res = Configs.Import(await r.ReadToEndAsync());
            AfterLoad(); W.Toast("Config imported: " + res);
        } catch (Exception e) { W.Toast("Couldn't import: " + e.Message); }
    }

    /// Headless settings: headless launching, its game speed, the graphics a headless Roblox runs at (bridge) and
    /// Windows' power savers
    static Control HeadlessPage() {
        var box = new StackPanel { Spacing = 4 };
        var st = Launch.Load();
        void Draw() {
            box.Children.Clear();
            box.Children.Add(H("Headless"));
            box.Children.Add(SwitchRow("Launch Roblox headless", "Every Roblox is hidden and minimised as soon as its window shows: nothing is drawn, the game keeps running. See and show them in Launched or Instances", st.Headless, v => {
                st.Headless = v; var c = st.Copy();
                Launched.Bg(() => Launch.Save(c), _ => W.Toast(v ? "Robloxes are now hidden as they open (headless)" : "Robloxes open normally again"), _ => W.Toast("Couldn't save"));
                Draw();
            }));
            box.Children.Add(U.T("Game speed while headless", 13, .8).Margin(0, 6, 0, 0));
            box.Children.Add(Launched.Seg(new() { ("full", "Full", "Physics and scripts at their normal speed: only the drawing stops"), ("light", "Light", "About half a CPU core each: the game runs, slower"), ("minimal", "Minimal", "A tiny slice of CPU: stays in the server, barely updating (can lose connection in heavy games)") },
                Manager.HeadlessSpeed, v => { Manager.HeadlessSpeed = v; W.Toast(v == "full" ? "Headless Robloxes run at full speed" : v == "light" ? "Headless Robloxes capped to about half a core" : "Headless Robloxes capped to a tiny slice of CPU"); }));

            box.Children.Add(SwitchRow("Show the one you click", "Clicking a headless Roblox in Instances shows it; clicking anything else puts it back to headless", Silent.PeekOn, v => { HeadlessFx.Set("peek", v); W.Toast(v ? "Click a headless Roblox in Instances to show it" : "Off"); }));

            // in-game graphics: the bridge
            box.Children.Add(H("Graphics while headless"));
            var warn = U.Box(U.Row(10, Icons.Make("triangle-alert", 18, "Acc"), U.V(2, U.T("EXECUTOR REQUIRED", 13, bold: true, fg: "Acc"),
                U.T("Needs Rhyolite's bridge running in each Roblox (autoexec). Only used while headless.", 12, .75, wrap: true)).Star()), "AccSoft", "Acc", 10, 12);
            warn.Margin = new Thickness(0, 4, 0, 6); warn.MaxWidth = 640; warn.HorizontalAlignment = HorizontalAlignment.Left;
            box.Children.Add(warn);
            var fpsRow = U.Row(12, U.T("FPS while headless", 13, bold: true).Star(),
                Launched.Seg(new[] { (0, "Roblox"), (10, "10"), (15, "15"), (20, "20"), (30, "30"), (45, "45"), (60, "60") }.Select(o => (o.Item1.ToString(), o.Item2, "")).ToList(), HeadlessFx.Fps.ToString(),
                    v => { HeadlessFx.Fps = int.Parse(v); W.Toast(v == "0" ? "Headless Robloxes keep their own FPS" : $"Headless Robloxes run at {v} FPS"); }));
            fpsRow.MaxWidth = 640; fpsRow.HorizontalAlignment = HorizontalAlignment.Left; fpsRow.MinWidth = 560;
            box.Children.Add(fpsRow);
            foreach (var (key, label, sub, def) in HeadlessFx.Options) {
                var k = key;
                box.Children.Add(SwitchRow(label, sub, HeadlessFx.Get(k, def), v => { HeadlessFx.Set(k, v); W.Toast("Saved: headless Robloxes change straight away"); }));
            }

            // Windows
            box.Children.Add(H("Windows power saving"));
            box.Children.Add(U.T("No executor needed. Every headless Roblox already runs at idle priority in Windows' efficiency mode.", 12, .5, wrap: true));
            box.Children.Add(SwitchRow("Extra power saving", "Windows ignores Roblox's 1 ms timer, so a headless Roblox wakes up far less often", HeadlessFx.WinSavers, v => { HeadlessFx.WinSavers = v; W.Toast(v ? "Extra power saving on for headless Robloxes" : "Extra power saving off"); }));
            box.Children.Add(SwitchRow("Low memory and disk priority", "Other programs come first for RAM and the disk. Only for PCs with plenty of RAM: when RAM is short it can make many Robloxes reload from disk at once and slow the whole PC", HeadlessFx.LowPriority, v => { HeadlessFx.LowPriority = v; W.Toast(v ? "Headless Robloxes get low memory and disk priority" : "Normal memory and disk priority"); }));
        }
        Draw();
        return box;
    }

    static Control Game() {
        var box = new StackPanel { Spacing = 4 };
        var st = Launch.Load(); List<string> installs = new();
        void Save(string? msg = null) {
            var s = st.Copy();
            Launched.Bg(() => Launch.Save(s), i => { installs = i; W.Toast(msg ?? "Saved. Applies the next time Roblox starts."); }, _ => W.Toast("Couldn't save"));
        }
        void Draw() {
            box.Children.Clear();
            box.Children.Add(H("Launch settings"));
            if (S.F("renderMode")) {
                box.Children.Add(U.T("Render mode", 13, .8));
                var c = Cards([("auto", "Automatic", ""), ("d3d11", "DirectX 11", ""), ("vulkan", "Vulkan", ""), ("opengl", "OpenGL", "")], st.Render, v => { st.Render = v; Save(); Draw(); });
                if (installs.Count > 0) c.Tip("Found: " + string.Join(", ", installs));
                box.Children.Add(c);
            }
            if (OperatingSystem.IsWindows()) {
                box.Children.Add(U.T("Graphics card", 13, .8).Margin(0, 10, 0, 0));
                var gc = Cards([("", "System default", "Windows decides"), ("power", "Power saving", "Prefers the integrated GPU: lower usage, longer battery"), ("perf", "High performance", "Prefers the discrete GPU")], st.GpuPref, v => { st.GpuPref = v; Save(); Draw(); });
                gc.Tip("The same per-app setting as Windows Settings > Display > Graphics. It'll show up there too.");
                box.Children.Add(gc);
            }
            if (Monitors.Supported) {
                var mons = Monitors.All();
                if (mons.Count > 1 || Monitors.Roblox != "") {
                    var sys = OperatingSystem.IsMacOS() ? "macOS" : "Windows";
                    box.Children.Add(U.T("Open Roblox on", 13, .8).Margin(0, 10, 0, 0));
                    box.Children.Add(MonitorCards(mons, Monitors.Roblox, "Where " + sys + " puts it", v => {
                        Monitors.Roblox = v; Draw();
                        W.Toast(v == "" ? "Roblox opens where " + sys + " puts it" : "New Robloxes open on " + (Monitors.Find(v)?.Label ?? "that monitor"));
                    }).Tip("Each Roblox you start is moved to this monitor as soon as its window shows. Robloxes docked in Instances stay docked."));
                    if (Monitors.MacNeedsAccess && Monitors.Roblox != "")
                        box.Children.Add(U.T("Allow Rhyolite in System Settings > Privacy & Security > Accessibility so it can move Roblox's window. A Roblox in macOS full screen stays where it is.", 11, fg: "Risky", wrap: true).Margin(0, 2, 0, 0));
                }
            }
            box.Children.Add(H("Optimisation"));
            var best = U.Btn("Choose best settings for PC", () => {
                W.Toast("Working out the best settings…");
                Launched.Bg(Optimise.ChooseBest, msg => { st = Launch.Load(); Draw(); W.Toast(msg); Notifications.Notify("Best settings chosen", msg); }, _ => W.Toast("Couldn't work them out"));
            }, primary: true, height: 32, icon: "gauge", tip: "Sets FPS, graphics and Auto Limit to suit this PC's memory, CPU and graphics");
            best.HorizontalAlignment = HorizontalAlignment.Left; best.Margin = new Thickness(0, 4, 0, 4);
            box.Children.Add(best);
            {
                // CPU temperature protection
                var reading = U.T("", 12, .65, wrap: true); reading.MaxWidth = 640; reading.HorizontalAlignment = HorizontalAlignment.Left;
                void ShowTemp() => reading.Text = double.IsNaN(TempGuard.Now)
                    ? (OperatingSystem.IsMacOS() ? "macOS doesn't give apps the CPU temperature, so this can't work on a Mac."
                       : "No temperature yet. Windows doesn't report a real CPU temperature on many PCs, so open Core Temp (free, coretemp.net) and leave it running, or HWiNFO with \"Shared Memory Support\" turned on in its settings. Rhyolite reads the temperature from them.")
                    : $"Now: {TempGuard.Now:0}°C, from {TempGuard.Source}" + (TempGuard.Level > 0 ? $" · limiting Robloxes (step {TempGuard.Level} of 5)" : "")
                      + (TempGuard.Source.StartsWith("Windows") ? ". If this number never changes, open Core Temp or HWiNFO for a real reading." : "");
                ShowTemp();
                var tt = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (t, _) => { if (reading.GetVisualRoot() == null) ((DispatcherTimer)t!).Stop(); else ShowTemp(); });
                tt.Start();
                var lim = Launched.Seg([("70", "70°C", ""), ("75", "75°C", ""), ("80", "80°C", ""), ("85", "85°C", ""), ("90", "90°C", "")], TempGuard.Limit.ToString(), v => TempGuard.Limit = int.Parse(v));
                var limRow = U.V(6, U.T("Lower Robloxes' CPU use when the CPU is hotter than:", 12, .7), lim);
                limRow.Margin = new Thickness(0, 2, 0, 4);
                box.Children.Add(SwitchRow("CPU temperature protection", "When the CPU gets hotter than the limit, every Roblox's CPU use is lowered a step at a time until it cools down, then put back how it was", TempGuard.On, v => TempGuard.On = v));
                box.Children.Add(limRow);
                box.Children.Add(reading);
            }
            box.Children.Add(SwitchRow("Auto Limit", "Shares RAM between running Robloxes. When another one is starting and memory is short, the ones already running are limited a little so it has room; the limits come off when there's plenty free again. Robloxes you've given a limit yourself are left alone.", Optimise.AutoLimit, v => Optimise.AutoLimit = v));
            box.Children.Add(SwitchRow("Launch in fullscreen", "", st.Fullscreen, v => { st.Fullscreen = v; Save(); }));
            if (S.F("exclusive")) box.Children.Add(SwitchRow("Exclusive fullscreen with Alt+Enter", "", st.Exclusive, v => { st.Exclusive = v; Save(); }));
            box.Children.Add(H("Graphics")); box.Children.Add(U.T("Set when Roblox starts, no executor needed", 12, .5));
            Control SegRow(string label, int cur, (int v, string t)[] opts, Action<int> pick) {
                var r = U.Row(12, U.T(label, 13).Star(), Launched.Seg(opts.Select(o => (o.v.ToString(), o.t, "")).ToList(), cur.ToString(), v => { pick(int.Parse(v)); Save(); }));
                r.MaxWidth = 640; r.HorizontalAlignment = HorizontalAlignment.Left; r.MinWidth = 560; return r;
            }
            box.Children.Add(SegRow("FPS cap", st.Fps, [(0, "Roblox"), (15, "15"), (30, "30"), (60, "60"), (120, "120"), (240, "240")], v => st.Fps = v));
            box.Children.Add(SegRow("Graphics quality", st.Quality, [(0, "Roblox"), (1, "Lowest"), (5, "Low"), (10, "Medium"), (15, "High"), (21, "Max")], v => st.Quality = v));
            box.Children.Add(SegRow("Textures", st.Textures, [(0, "Normal"), (1, "Lowest"), (2, "Low"), (3, "Medium"), (4, "High")], v => st.Textures = v));
            box.Children.Add(SegRow("Anti-aliasing", st.Msaa, [(0, "Auto"), (1, "Off"), (2, "2x"), (4, "4x"), (8, "8x")], v => st.Msaa = v));
            box.Children.Add(SwitchRow("No grass", "", st.NoGrass, v => { st.NoGrass = v; Save(); }));
            box.Children.Add(SwitchRow("Low detail models", "", st.LowMesh, v => { st.LowMesh = v; Save(); }));
            box.Children.Add(SwitchRow("Plain grey sky", "", st.GraySky, v => { st.GraySky = v; Save(); }));
            box.Children.Add(H("Fast flags")); box.Children.Add(U.T("Only flags on Roblox's allowed list (the graphics options above are too). Roblox ignores any others.", 12, .5, wrap: true));
            box.Children.Add(SwitchRow("Grass doesn't move", "FIntGrassMovementReducedMotionFactor", st.StillGrass, v => { st.StillGrass = v; Save(); }));
            box.Children.Add(SwitchRow("Freeze lighting updates (less CPU)", "DFFlagDebugPauseVoxelizer", st.PauseVoxels, v => { st.PauseVoxels = v; Save(); }));
            box.Children.Add(SwitchRow("Ignore display scaling (sharper)", "DFFlagDisableDPIScale", st.NoDpiScale, v => { st.NoDpiScale = v; Save(); }));
            if (OperatingSystem.IsWindows()) {
                var go = U.T("Headless mode and its settings have their own page: Headless settings", 12, .7, fg: "Acc"); go.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
                go.PointerPressed += (_, _) => { Page = "headless"; Settings.Render(); };
                box.Children.Add(H("Headless")); box.Children.Add(go);
            }
            box.Children.Add(H("Focus FPS"));
            box.Children.Add(SwitchRow("Cap Robloxes you're not looking at", "Needs your executor (Rhyolite's bridge running in each Roblox). Robloxes in the background drop to a low FPS, and the one you click into or view goes back to a steady FPS straight away, so you never have to change it by hand", FocusFps.On, v => { FocusFps.On = v; W.Toast(v ? "Background Robloxes will be capped (bridge needed)" : "Focus FPS off: the usual FPS cap is back"); Settings.Render(); }));
            if (FocusFps.On) {
                box.Children.Add(SegRow("In the background", FocusFps.Background, [(5, "5"), (10, "10"), (15, "15"), (20, "20"), (30, "30")], v => FocusFps.Background = v));
                box.Children.Add(SegRow("When you're looking at it", FocusFps.Focused, [(30, "30"), (60, "60"), (120, "120"), (144, "144"), (240, "240"), (0, "No cap")], v => FocusFps.Focused = v));
            }
            if (S.F("tray")) {
                box.Children.Add(H("System tray"));
                box.Children.Add(SwitchRow("Close Roblox fully when its window is closed", "No system tray", st.NoTray, v => { st.NoTray = v; Save(v ? "Roblox will close fully when you close its window" : "Saved"); }));
            }
            box.Children.Add(H("Loading screen"));
            if (S.F("cover")) {
                box.Children.Add(SwitchRow("Replace Roblox's loading screen", "", st.Cover, v => { st.Cover = v; st.CoverSet = true; Save(v ? "The Rhyolite loading screen shows next time you join a game" : "Saved"); }));
                box.Children.Add(Background());
            }
            if (!S.Values.ContainsKey("g:loading")) S.Values["g:loading"] = true;
            box.Children.Add(SwitchRow("In-game loading screen", "Needs the bridge in autoexec", J.Truthy(S.Values["g:loading"]), v => {
                S.Values["g:loading"] = v;
                if (S.Game) W.Send(new JsonObject { ["type"] = "gfx", ["key"] = "loading", ["value"] = v }); else W.Toast("Connect Roblox (run the bridge) to change this");
            }));
        }
        Draw();
        Launched.Bg(Launch.Apply, i => installs = i);
        return box;
    }

    /// the loading screen's background: the game's picture, or one of your own (stored on this PC, made smaller)
    static Control Background() {
        var o = Data.Options; bool own = o.Str("loadingBg") != "";
        var useGame = U.Btn("The game's picture", () => { o.Remove("loadingBg"); Data.Save(); W.Toast("Using the game's picture"); Settings.Render(); }, height: 32);
        var pick = U.Btn(own ? "Change image" : "My own image", async () => {
            var files = await W.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Loading screen background", FileTypeFilter = [Avalonia.Platform.Storage.FilePickerFileTypes.ImageAll] });
            if (files.Count == 0) return;
            try {
                await using var s = await files[0].OpenReadAsync();
                using var bmp = new Bitmap(s);
                double k = Math.Min(1, Math.Min(1920 / bmp.Size.Width, 1080 / bmp.Size.Height));
                using var small = bmp.CreateScaledBitmap(new PixelSize((int)(bmp.PixelSize.Width * k), (int)(bmp.PixelSize.Height * k)));
                using var ms = new MemoryStream(); small.Save(ms, 88);
                o["loadingBg"] = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
                Data.Save(); W.Toast("Loading screen background set"); Settings.Render();
            } catch { W.Toast("Couldn't read that image"); }
        }, height: 32);
        (own ? pick : useGame).Edge("Acc");
        var row = U.H(8, U.T("Background:", 13), useGame, pick);
        if (own) try { var b64 = o.Str("loadingBg"); var bytes = Convert.FromBase64String(b64[(b64.IndexOf(',') + 1)..]); row.Children.Add(new Image { Height = 44, Source = new Bitmap(new MemoryStream(bytes)) }); } catch { }
        return row;
    }

    /* ---------- accounts ---------- */
    static Control Accounts() {
        var grid = new CardGrid(360, 12);
        var seen = new Dictionary<long, (string name, string display, HashSet<string> where)>();
        void Add(long id, string name, string display, string where) {
            if (id == 0) return;
            if (!seen.TryGetValue(id, out var a)) a = ("", "", new());
            if (a.name == "") a.name = name; if (a.display == "") a.display = display; a.where.Add(where); seen[id] = a;
        }
        void Draw() {
            grid.Children.Clear();
            if (seen.Count == 0) { grid.Children.Add(U.T("No accounts found", 13, .5)); return; }
            foreach (var (id, a) in seen) {
                var av = Launched.RemoteImage(RobloxWeb.Avatar(id), 46, 23);
                var who = U.V(2, U.T(U.Clean(a.display != "" ? a.display : a.name != "" ? a.name : "User " + id), 15, bold: true), U.T((a.name != "" ? "@" + U.Clean(a.name) + " · " : "") + "ID " + id, 12, .5));
                var tags = new WrapPanel(); foreach (var w in a.where) tags.Children.Add(Tag(w));
                // (buttons wrap onto a second line in a narrow card instead of running out of it)
                var row = new WrapPanel();
                void Btn(Control c) { c.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(c); }
                Btn(U.Btn("Copy user ID", () => { _ = W.Clipboard?.SetTextAsync(id.ToString()); W.Toast("Copied " + id); }, height: 32));
                Btn(U.Btn("Copy profile link", () => { _ = W.Clipboard?.SetTextAsync($"https://www.roblox.com/users/{id}/profile"); W.Toast("Copied profile link"); }, height: 32));
                if (S.Game && S.UserId == id) Btn(U.Btn("Player settings", () => { Settings.Close(); S.View = "player"; W.RenderAll(); }, height: 32));
                grid.Children.Add(U.Box(U.V(10, U.Row(12, av, who.Star()), tags, row), "Main", "Out", 14, 14));
            }
        }
        if (S.Game && S.UserId != 0) Add(S.UserId, S.Player ?? "", "", "Connected through the bridge");
        foreach (var d in Hub.Instance.Devices) Add(d.UserId, d.Player, d.Display, Kind(d).name);
        Draw();
        Launched.Bg(Manager.List, procs => { foreach (var p in procs) Add(p.UserId, p.Name, p.Display, "Roblox open on this PC"); Draw(); });
        return grid;
    }
    static Border Tag(string t, bool acc = false) {
        var b = U.Box(U.T(t, 11, acc ? 1 : .8, fg: acc ? "Acc" : "Font"), acc ? "AccSoft" : "Bg", "Out", 999); b.Padding = new Thickness(8, 2); b.Margin = new Thickness(0, 0, 6, 6); return b;
    }

    /* ---------- devices ---------- */
    public static (string icon, string name) Kind(Device d) {
        var p = d.Platform.ToLowerInvariant();
        if (p is "windows" or "uwp") return ("monitor", "Windows PC");
        if (p == "osx") return ("laptop", "Mac");
        if (p == "ios") return ("tablet-smartphone", d.Keyboard ? "iPad (iOS)" : "iPhone / iPad (iOS)");
        if (p == "android") return ("smartphone", "Android");
        if (p.Contains("xbox") || p.Contains("ps4") || p.Contains("ps5") || p.Contains("console") || d.Console) return ("gamepad-2", "Console");
        if (p == "linux") return ("monitor", "Linux");
        if (d.Touch && !d.Keyboard) return ("smartphone", "Phone / tablet");
        if (!d.Remote) return ("monitor", "Windows PC");
        return ("monitor", d.Platform != "" ? d.Platform : "Unknown device");
    }
    static int VerNum(string v) { var p = (v ?? "0").Split('.'); int a = p.Length > 0 && int.TryParse(p[0], out var x) ? x : 0, b = p.Length > 1 && int.TryParse(p[1], out var y) ? y : 0; return a * 1000 + b; }

    static Control Devices() {
        var page = new StackPanel { Spacing = 10 };
        var grid = new CardGrid(360, 12);
        var list = Hub.Instance.Devices;
        if (list.Count == 0) grid.Children.Add(U.T("Nothing connected", 13, .5));
        foreach (var d in list) {
            var k = Kind(d);
            var who = U.V(2, U.T(k.name, 15, bold: true), U.T((d.Player is { Length: > 0 } and not "?" ? "@" + U.Clean(d.Player) : "Roblox") + (d.Place != 0 ? " · place " + d.Place : ""), 12, .5));
            var hd = U.Row(12, Icons.Make(k.icon, 26), who.Star(), d.UserId != 0 ? Launched.RemoteImage(RobloxWeb.Avatar(d.UserId), 34, 17) : null);
            var tags = new WrapPanel();
            tags.Children.Add(Tag(d.Active ? "Shown in the app" : "Connected", d.Active));
            tags.Children.Add(Tag(d.Remote ? "Wi-Fi · " + d.Address : "This PC"));
            if (d.Executor != "") tags.Children.Add(Tag(U.Clean(d.Executor)));
            tags.Children.Add(Tag("for " + Launched.FmtUp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - d.Since)));
            if (VerNum(d.Bridge) < 1012) tags.Children.Add(Tag("old bridge: run it again for device details"));
            var col = U.V(10, hd, tags);
            if (!d.Active) { var id = d.Id; var b = U.Btn("Show this one", () => { W.Send(new JsonObject { ["type"] = "useDevice", ["id"] = id }); Settings.Render(); }, height: 32); b.HorizontalAlignment = HorizontalAlignment.Left; col.Children.Add(b); }
            grid.Children.Add(U.Box(col, "Main", d.Active ? "Acc" : "Out", 14, 14));
        }
        page.Children.Add(grid);
        page.Children.Add(H("Phones and other computers"));
        var box = new StackPanel { Spacing = 8 }; page.Children.Add(box);
        void Draw(Lan.Status st) {
            box.Children.Clear();
            box.Children.Add(SwitchRow("Let devices on my Wi-Fi connect", "", st.Enabled, v => Launched.Bg(() => Lan.Set(v), Draw)));
            if (st.Error != "") box.Children.Add(Warn(st.Error));
            if (!st.Enabled) return;
            var code = U.T(st.Code, 22, bold: true, fg: "Acc");
            box.Children.Add(U.H(12, code, U.Btn("New code", () => Launched.Bg(() => Lan.Set(true, true), Draw), height: 32)));
            var addr = st.Addresses.FirstOrDefault();
            if (addr == null) { box.Children.Add(Warn("This PC isn't on a local network.")); return; }
            var line = Lan.PhoneLine(addr, st);
            box.Children.Add(U.T("Run this in the executor on your phone (or other computer):", 13));
            var codeLine = new SelectableTextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            box.Children.Add(U.Box(U.Row(10, codeLine.Star(), U.Btn("Copy", () => { _ = W.Clipboard?.SetTextAsync(line); W.Toast("Copied"); }, height: 30)), "Main", "Out", 8, 10));
            if (st.Addresses.Count > 1) box.Children.Add(U.T("Other addresses for this PC: " + string.Join(", ", st.Addresses.Skip(1)), 12, .5));
            box.Children.Add(U.T($"The line also finds this PC by its name ({Mdns.Name}), so it keeps working on another network, like your phone's hotspot. A line copied before Rhyolite 2.9.7 only has the old address: copy it again.", 12, .5, wrap: true));
            // works on a phone's hotspot but not on home Wi-Fi: almost always the firewall (home Wi-Fi set to Public) or the router
            var fwText = U.T(OperatingSystem.IsWindows() ? "Checking the firewall…" : "", 12, .6, wrap: true);
            var help = U.V(8, U.T("Can't connect on your home Wi-Fi?", 13, bold: true), fwText,
                U.T("If it still can't connect: make sure the phone is on the same Wi-Fi (not a guest network), and turn off \"AP / client isolation\" in your router's Wi-Fi settings if it's on. A phone's hotspot works because it has neither.", 12, .55, wrap: true));
            if (OperatingSystem.IsWindows()) {
                Border? fix = null;
                fix = U.Btn("Fix firewall", () => {
                    W.Toast("Windows will ask for permission…");
                    Launched.Bg(Lan.FixFirewall, ok => { W.Toast(ok ? "Firewall fixed: phones can connect now" : "The firewall wasn't changed"); fwText.Text = ok ? "The firewall lets phones in. ✓" : fwText.Text; }, _ => W.Toast("The firewall wasn't changed"));
                }, primary: true, height: 30, icon: "shield", tip: "Lets other devices reach Rhyolite on port " + st.Port + ", on any network (asks for admin once)");
                fix.HorizontalAlignment = HorizontalAlignment.Left;
                help.Children.Insert(2, fix);
                Launched.Bg(Lan.FirewallOpen, open => fwText.Text = open == true ? "The firewall lets phones in. ✓" : "Windows' firewall may be blocking phones, especially when this Wi-Fi is set to Public. Fix firewall allows Rhyolite through.");
            }
            box.Children.Add(U.Box(help, "Main", "Out", 10, 12));
            box.Children.Add(H("Rhyolite Remote (Android)"));
            box.Children.Add(U.T("No Roblox needed on the phone — enter these in the Remote app to see accounts and what's running, and to launch accounts from there.", 13, wrap: true));
            var remoteLine = new SelectableTextBlock { Text = $"{addr}:{st.Port}  ·  code {st.Code}", TextWrapping = TextWrapping.Wrap, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            box.Children.Add(U.Box(U.Row(10, remoteLine.Star(), U.Btn("Copy", () => { _ = W.Clipboard?.SetTextAsync($"{addr}:{st.Port} {st.Code}"); W.Toast("Copied"); }, height: 30)), "Main", "Out", 8, 10));
        }
        Draw(Lan.Get());
        return page;
    }
    static Control Warn(string t) { var w = U.T(t, 12, wrap: true); w.Foreground = new SolidColorBrush(Color.Parse("#ffb347")); return w; }

    /* ---------- Discord Rich Presence ---------- */
    static Control DiscordBox() {
        var box = new StackPanel { Spacing = 4 };
        void Draw() {
            box.Children.Clear();
            var st = Discord.Load();
            void Save() { Discord.Save(st); Draw(); }
            box.Children.Add(SwitchRow("Show what I'm doing on Discord", "", st.Enabled, v => { st.Enabled = v; Save(); }));
            if (!st.Enabled) return;
            var status = U.T(Discord.Status == "Off" ? "Starting..." : Discord.Status, 12, wrap: true);
            var statusBox = U.Box(status, "Main", "Out", 10, 8); statusBox.Margin = new Thickness(0, 0, 0, 6); statusBox.MaxWidth = 620; statusBox.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(statusBox, "Nothing on your profile? In Discord: User Settings > Activity Privacy > Share my activity");
            void Colour() => status.Foreground = new SolidColorBrush(Color.Parse(Discord.Status.StartsWith("Connected") ? "#3ad46a" : "#ffb347"));
            Colour();
            DispatcherTimer? t = null;
            t = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => { if (statusBox.GetVisualRoot() == null) { t!.Stop(); return; } status.Text = Discord.Status; Colour(); });
            t.Start();
            box.Children.Add(statusBox);
            box.Children.Add(SwitchRow("Roblox games", "", st.ShowGame, v => { st.ShowGame = v; Save(); }));
            box.Children.Add(SwitchRow("\"View game\" button", "", st.ShowButton, v => { st.ShowButton = v; Save(); }));
            box.Children.Add(SwitchRow("Roblox Studio", "", st.ShowStudio, v => { st.ShowStudio = v; Save(); }));
            box.Children.Add(SwitchRow("Script names", "", st.ShowScripts, v => { st.ShowScripts = v; Save(); }));
            box.Children.Add(SwitchRow("Instance names", "", st.ShowInstances, v => { st.ShowInstances = v; Save(); }));
            box.Children.Add(SwitchRow("What I'm doing in Rhyolite", "", st.ShowApp, v => { st.ShowApp = v; Save(); }));
            box.Children.Add(SwitchRow("Executor", "", st.ShowExecutor, v => { st.ShowExecutor = v; Save(); }));
            box.Children.Add(SwitchRow("How many Robloxes are running", "Adds \"5 Robloxes running\" when more than one is open", st.ShowCount, v => { st.ShowCount = v; Save(); }));
            // Studio plugin
            bool inst = Discord.PluginInstalled;
            var row = U.H(8, U.Btn(inst ? "Reinstall Studio plugin" : "Install Studio plugin", () => {
                var err = Discord.InstallPlugin(false);
                W.Toast(err ?? "Installed. Restart Roblox Studio (allow it to talk to 127.0.0.1 when asked)"); Draw();
            }, height: 32));
            if (inst) row.Children.Add(U.Btn("Remove plugin", () => { Discord.InstallPlugin(true); W.Toast("Plugin removed"); Draw(); }, height: 32));
            var studio = Discord.StudioText;
            var note = U.T(studio != "" ? studio : inst ? "Installed" : "For Roblox Studio", 12, .5); note.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(note); row.Margin = new Thickness(0, 4, 0, 10);
            box.Children.Add(row);
        }
        Draw();
        return box;
    }

    /* ---------- RhyoliteMcp: AI apps controlling Rhyolite ---------- */
    static Action? tgChanged;
    static Control TelegramBox() {
        var box = new StackPanel { Spacing = 8, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        void Draw() {
            box.Children.Clear();
            box.Children.Add(U.T("Control Rhyolite from Telegram: see what's running, launch and close accounts, get screenshots, run scripts, and get Rhyolite's notifications on your phone.", 12, .6, wrap: true));
            box.Children.Add(U.T("1. In Telegram, message @BotFather, send /newbot and follow the steps. 2. Paste the token it gives you here. 3. Turn the bot on and send it the pair message below.", 12, .6, wrap: true));
            var tok = new TextBox { Text = Telegram.Token, PasswordChar = '•', Watermark = "Bot token (123456:ABC...)", Height = 34, MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
            var save = U.Btn("Save token", () => { Telegram.SetToken(tok.Text ?? ""); W.Toast("Saved"); Draw(); }, height: 34);
            box.Children.Add(U.Row(8, tok.Star(), save));
            box.Children.Add(SwitchRow("Telegram bot", Telegram.Status + (Telegram.LastProblem != "" ? " · last problem: " + Telegram.LastProblem : ""), Telegram.On, v => { if (v && Telegram.Token == "" && (tok.Text ?? "").Trim() != "") Telegram.SetToken(tok.Text!); Telegram.Set(v); Draw(); }));
            // the bot's log: every message / tap, when it arrived, each step and how long it took
            box.Children.Add(U.Row(8, U.T("Log: every message and tap, when it arrived and how long each step took. Also /log in the chat.", 12, .55, wrap: true).Star(),
                U.Btn("Copy log", () => { _ = W.Clipboard?.SetTextAsync(Telegram.LogTail(400)); W.Toast("Copied the last 400 lines"); }, height: 30),
                U.Btn("Open folder", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(Telegram.LogFile)!) { UseShellExecute = true }); } catch { } }, height: 30)));
            if (Telegram.On) {
                var line = "/pair " + Telegram.Code;
                var code = new SelectableTextBlock { Text = line, FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center }; code.Fg("Acc");
                box.Children.Add(U.T("Send this to your bot to link your Telegram (each code links one chat):", 13));
                box.Children.Add(U.Box(U.Row(10, code.Star(), U.Btn("Copy", () => { _ = W.Clipboard?.SetTextAsync(line); W.Toast("Copied"); }, height: 30), U.Btn("New code", () => { Telegram.NewPairingCode(); Draw(); }, height: 30)), "Main", "Out", 8, 10));
                box.Children.Add(SwitchRow("Send me Rhyolite's notifications", "Kicks, expired logins, limits and other alerts go to the linked chats too (kicks come with Rejoin / Close buttons)", Telegram.Notify, v => Telegram.Notify = v));
                var every = new TextBox { Text = Telegram.ShotEvery > 0 ? Telegram.ShotEvery.ToString() : "", Watermark = "Off", Width = 80, Height = 30, MinHeight = 30, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                every.TextChanged += (_, _) => Telegram.ShotEvery = int.TryParse(every.Text, out var h) && h > 0 ? Math.Min(h, 48) : 0;
                box.Children.Add(U.Row(10, U.V(1, U.T("Send a picture every (hours)", 13), U.T("One picture of every running Roblox (like /grid) to the linked chats on a timer, while any are running. Empty = off", 11, .55, wrap: true)).Star(), every));
                foreach (var (id, name) in Telegram.Chats) {
                    var cid = id;
                    box.Children.Add(U.Box(U.Row(10, Icons.Make("send", 15, "Acc"), U.T("Linked: " + name, 13).Star(), U.Btn("Unlink", () => { Telegram.Forget(cid); Draw(); }, risky: true, height: 28)), "Main", "Out", 8, 8));
                }
            }
        }
        if (tgChanged != null) Telegram.Changed -= tgChanged;
        tgChanged = () => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (box.GetVisualRoot() != null) Draw(); });
        Telegram.Changed += tgChanged;
        Draw();
        return box;
    }
    static Control McpBox() {
        var box = new StackPanel { Spacing = 6 };
        void Draw() {
            box.Children.Clear();
            box.Children.Add(SwitchRow("Let AI apps control Rhyolite", "Claude, Cursor and other apps that use MCP can launch accounts, see and close Robloxes, change limits and graphics, install Roblox versions, and update / minimise / close the app. Only from this PC. Install it in Claude once; after that this switch turns it on and off straight away.", Mcp.On, v => { Mcp.On = v; Draw(); }));
            if (!Mcp.On) return;
            box.Children.Add(U.H(8,
                U.Btn("Install in Claude Desktop", () => {
                    try {
                        var f = Mcp.MakeExtension();
                        // Claude Desktop opens .mcpb files: it asks to install it
                        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true }); } catch { }
                        W.Toast("Claude Desktop should ask to install RhyoliteMcp. If it doesn't, drag RhyoliteMcp.mcpb (next to RhyoliteLoader) onto Claude Desktop's Settings > Extensions");
                        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + f + "\"") { UseShellExecute = true }); } catch { }
                    } catch (Exception e) { W.Toast(e.Message); }
                }, primary: true, height: 32),
                U.Btn("Copy config", () => {
                    var cfg = new JsonObject { ["mcpServers"] = new JsonObject { [Mcp.Name] = Mcp.ServerConfig() } };
                    _ = W.Clipboard?.SetTextAsync(Mcp.Pretty(cfg)); W.Toast("Copied: paste it into the app's MCP settings");
                }, height: 32),
                U.Btn("Check Claude's logs", () => { Mcp.LastSetup = Mcp.ClaudeLogs(); Draw(); }, height: 32),
                U.Btn("Copy Claude Code command", () => { _ = W.Clipboard?.SetTextAsync($"claude mcp add {Mcp.Name} -- \"{Mcp.Exe}\" --mcp"); W.Toast("Copied"); }, height: 32)));
            if (Mcp.LastSetup != "") box.Children.Add(U.Box(new SelectableTextBlock { Text = "Last setup:\n" + Mcp.LastSetup, TextWrapping = TextWrapping.Wrap, FontSize = 11 }, "Bg", "Out", 8, 8));
            var line = new SelectableTextBlock { Text = $"Command: \"{Mcp.Exe}\" --mcp\nOr over HTTP: {Mcp.Url}  (header Authorization: Bearer {Mcp.Key})", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            box.Children.Add(U.Box(line, "Main", "Out", 8, 10));
        }
        Draw();
        return box;
    }

    /* ---------- app settings ---------- */
    public static Control CardsPublic(List<(string id, string title, string sub)> items, string cur, Action<string> pick) => Cards(items, cur, pick);

    /// a card per monitor (and one for "leave it to Windows"); a saved monitor that isn't plugged in still shows, picked
    static Control MonitorCards(List<Monitors.Mon> mons, string cur, string defLabel, Action<string> pick) {
        var items = new List<(string, string, string)> { ("", "Default", defLabel) };
        foreach (var mo in mons) items.Add((mo.Id, mo.Label.Split(" · ")[0], mo.Label.Contains(" · ") ? mo.Label[(mo.Label.IndexOf(" · ") + 3)..] : ""));
        if (cur != "" && !mons.Any(x => x.Id == cur)) items.Add((cur, "Unplugged monitor", "Using Default until it's back"));
        return Cards(items, cur, pick);
    }

    static Control App() {
        var m = new StackPanel { Spacing = 4 };
        // interface size (compact = smaller); accent colours live in Theme > Custom
        m.Children.Add(H("Interface"));
        m.Children.Add(U.T("Interface size", 13, .8));
        var sizes = new List<(string, string, string)> { ("0.8", "80%", "Compact: most on screen"), ("0.9", "90%", "A little smaller"), ("1", "100%", "Normal"), ("1.1", "110%", "A little bigger"), ("1.25", "125%", "Big") };
        m.Children.Add(Launched.Seg(sizes, MainWindow.UiScale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), v => MainWindow.UiScale = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)));
        m.Children.Add(SwitchRow("Auto update", "Installs a new Rhyolite version as soon as it's out (docked and headless Robloxes stay open)", Update.Auto, v => { Update.Auto = v; W.Toast(v ? "Updates install by themselves" : "Updates wait for you to press Update"); }));
        m.Children.Add(U.Row(12, U.T("Check for updates every", 13, bold: true).Star(), Launched.Seg([("2", "2 min", ""), ("5", "5 min", ""), ("10", "10 min", ""), ("30", "30 min", "")], Update.Every.ToString(), v => { Update.Every = int.Parse(v); W.Toast("Checking every " + v + " minutes"); })).Margin(14, 4, 0, 8));
        m.Children.Add(SwitchRow("Software rendering", "Draws Rhyolite's window without the graphics card. Turn on if Rhyolite closes by itself (a graphics driver problem); switches on by itself when that's seen. Takes effect next start", CloseWatch.SoftwareRender, v => { CloseWatch.SoftwareRender = v; W.Toast("Restart Rhyolite for this to take effect"); }));
        m.Children.Add(SwitchRow("Only icons in the side panel on Instances", "On the Instances page the side panel shrinks to its icons (names show when you point at them), giving the Robloxes more room", MainWindow.IconSidebar, v => { MainWindow.IconSidebar = v; W.RenderSide(); W.Toast(v ? "The side panel shows only icons on Instances" : "The side panel shows names again"); }));
        m.Children.Add(U.T("Accent and other colours: Custom colours, further down this page. " + (OperatingSystem.IsMacOS() ? "Cmd+K" : "Ctrl+K") + " opens the command palette anywhere.", 11, .5, wrap: true));

        m.Children.Add(H("Global hotkeys"));
        m.Children.Add(SwitchRow("Global hotkeys", $"Work from anywhere: {Hotkeys.Combo('H')} hides / shows every Roblox" + (OperatingSystem.IsWindows() ? $", {Hotkeys.Combo('M')} mutes / unmutes them all" : "") + $", {Hotkeys.Combo('X')} twice closes them all"
            + (OperatingSystem.IsMacOS() ? ". Hiding needs Rhyolite allowed in Accessibility" : ""), Hotkeys.On, v => Hotkeys.On = v));

        if (Battery.HasBattery || Battery.On) {
            m.Children.Add(H("Battery mode"));
            m.Children.Add(SwitchRow("Battery mode", "On battery: Roblox gets a lower FPS cap and graphics; plugged in again, your usual settings come back" + (Battery.Active ? " (on now: running on battery)" : ""), Battery.On, v => { Battery.On = v; Settings.Render(); }));
            if (Battery.On) {
                TextBox Num(int v, int min, int max, Action<int> set) { var b = new TextBox { Text = v.ToString(), Width = 70, Height = 30, MinHeight = 30, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }; b.TextChanged += (_, _) => { if (int.TryParse(b.Text, out var n) && n >= min && n <= max) set(n); }; return b; }
                m.Children.Add(U.Row(10, U.V(1, U.T("FPS cap on battery", 13), U.T("15 to 120", 11, .5)).Star(), Num(Battery.Fps, 15, 120, v => Battery.Fps = v)));
                m.Children.Add(U.Row(10, U.V(1, U.T("Graphics quality on battery", 13), U.T("1 (lowest) to 21", 11, .5)).Star(), Num(Battery.Quality, 1, 21, v => Battery.Quality = v)));
            }
        }

        // testers get builds first (staff in desktop/staff.json; once on, it stays visible to turn off)
        if (Staff.Of(Discord.User?.Id) != null || Core.Update.Beta) {
            m.Children.Add(SwitchRow("Beta updates", "Get testers' builds before everyone else (for Rhyolite staff). Turn off to go back to normal releases at the next update", Core.Update.Beta, v => { Core.Update.Beta = v; _ = Core.Update.Check(true); }));
        }
        if (Monitors.Supported) {
            var mons = Monitors.All();
            var sys = OperatingSystem.IsMacOS() ? "macOS" : "Windows";
            if (mons.Count > 1 || Monitors.App != "") {
                m.Children.Add(H("Window"));
                m.Children.Add(U.T("Open Rhyolite on", 13, .8));
                m.Children.Add(MonitorCards(mons, Monitors.App, "Where " + sys + " puts it", v => {
                    Monitors.App = v;
                    W.MoveToMonitor();
                    W.Toast(v == "" ? "Rhyolite opens where " + sys + " puts it" : "Rhyolite opens on " + (Monitors.Find(v)?.Label ?? "that monitor"));
                    Settings.Render();
                }));
            }
        }
        m.Children.Add(H("Performance"));
        m.Children.Add(SwitchRow("Slow down backgrounds when Rhyolite isn't focused",
            "On (saves CPU and heat): animated theme backgrounds (snow, fireworks, synthwave) and the music player's record run at a few frames a second while you're in another window. Off: they stay smooth all the time. Minimised, they always pause.",
            Fx.SlowWhenUnfocused, v => { Fx.SlowWhenUnfocused = v; W.Toast(v ? "Backgrounds slow down when Rhyolite isn't focused" : "Backgrounds stay smooth when Rhyolite isn't focused"); }));
        m.Children.Add(H("Anti-AFK"));
        {
            var afk = AccountSettings.Get();
            var more = new StackPanel { Spacing = 6, IsVisible = afk.AntiAfk };
            m.Children.Add(SwitchRow("Anti-AFK", "Stops Roblox kicking accounts for being idle (after 20 minutes). Robloxes running the bridge (1.35+) are kept active inside the game, so no window comes up. Others get a quick jump or camera turn every few minutes, saved for when you stop using the PC for a bit (unless one is close to being kicked). A Roblox you're playing in is left alone.",
                afk.AntiAfk, v => { afk.AntiAfk = v; AccountSettings.Save(); more.IsVisible = v; W.Toast(v ? $"Anti-AFK on: every {afk.AntiAfkMinutes} minutes" : "Anti-AFK off"); }));
            var every = new NumericUpDown { Minimum = 1, Maximum = 19, Value = afk.AntiAfkMinutes, Increment = 1, FormatString = "0", Width = 130, Height = 32 };
            every.ValueChanged += (_, _) => { afk.AntiAfkMinutes = (int)(every.Value ?? 15); AccountSettings.Save(); };
            more.Children.Add(U.Row(10, U.T("Every (minutes)", 13).Star(), every));
            more.Children.Add(SwitchRow("Without bringing Roblox up (may not work)", "Off (best): each Roblox comes to the front for a split second, gets the key, and what you were using comes back. On: the key is sent to the window where it is, nothing on screen changes, but Roblox often ignores it. Each Roblox's countdown shows on its tile in Instances (click it to do it now).", afk.AntiAfkQuiet, v => { afk.AntiAfkQuiet = v; AccountSettings.Save(); }));
            more.Children.Add(Launched.Seg(new List<(string, string, string)> { ("jump", "Jump", "Space"), ("turn", "Camera turn", "Left arrow"), ("both", "Both", "Jump and a camera turn") }, afk.AntiAfkAction, v => { afk.AntiAfkAction = v; AccountSettings.Save(); }));
            m.Children.Add(more);
        }
        m.Children.Add(H("Power"));
        var screenRow = SwitchRow("Keep the screen on too", "The screen doesn't turn off or lock by itself either", KeepAwake.Screen, v => { KeepAwake.Screen = v; W.Toast(v ? "The screen stays on" : "The screen can turn off (the computer still stays awake)"); });
        screenRow.IsVisible = KeepAwake.On;
        m.Children.Add(SwitchRow("Keep desktop awake", "Stops this computer going to sleep while Rhyolite is open, so Robloxes keep running when you're away", KeepAwake.On, v => { KeepAwake.On = v; screenRow.IsVisible = v; W.Toast(v ? "This computer won't go to sleep while Rhyolite is open" : "Sleep is back to normal"); }));
        m.Children.Add(screenRow);
        m.Children.Add(H("RhyoliteMcp (AI control)")); m.Children.Add(McpBox());
        m.Children.Add(H("Telegram bot")); m.Children.Add(TelegramBox());
        m.Children.Add(H("Discord Rich Presence")); m.Children.Add(DiscordBox());
        m.Children.Add(H("Notifications"));
        JsonObject Al() { if (Data.Options["alerts"] is not JsonObject a) Data.Options["alerts"] = a = new JsonObject(); return a; }
        void SetAl(string k, bool v) { Al()[k] = v; Data.Save(); }
        m.Children.Add(SwitchRow("Over RAM / CPU limit", "", Al()["limit"] is not JsonValue l || l.GetValue<bool>(), v => SetAl("limit", v)));
        m.Children.Add(SwitchRow("Back under the limit", "", Al()["normal"] is not JsonValue n || n.GetValue<bool>(), v => SetAl("normal", v)));
        m.Children.Add(SwitchRow("RAM cleared", "Auto clear, at most every 2 minutes", Al()["cleared"] is not JsonValue c || c.GetValue<bool>(), v => SetAl("cleared", v)));
        m.Children.Add(H("Music player"));
        m.Children.Add(SwitchRow("Show the music player", "The song that's playing, in the side panel", MusicPlayer.Enabled, v => MusicPlayer.Enabled = v));
        m.Children.Add(SwitchRow("Spotify: close when an ad plays", "Closes Spotify, opens it again straight away and carries on with the song",
            Data.Options.Bool("spotifyAdRestart"), v => { Data.Options["spotifyAdRestart"] = v; Data.Save(); }));
        // theme
        m.Children.Add(H("Theme"));
        var choice = Data.Options.Str("theme", "christmas");
        var grid = new WrapPanel();
        void Pick(string id) { Data.Options["theme"] = id; Data.Save(); W.ApplyAppTheme(); Settings.Render(); }
        foreach (var (id, t) in AppTheme.All) grid.Children.Add(ThemeCard(t.Name, [t.Bg, t.Main, t.Acc, t.Out], choice == id, () => Pick(id), id));
        var cc = Custom();
        grid.Children.Add(ThemeCard("Custom", [cc["bg"]!, cc["main"]!, cc["acc"]!, cc["out"]!], choice == "custom", () => Pick("custom"), "custom"));
        m.Children.Add(grid);
        m.Children.Add(H("Custom colours"));
        var row = new WrapPanel();
        foreach (var (key, label) in new[] { ("bg", "Background"), ("main", "Boxes"), ("acc", "Accent"), ("out", "Outline"), ("font", "Text") }) {
            var col = AppTheme.Parse(cc[key]!);
            var sw = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Background = new SolidColorBrush(col) }; sw.Edge("Out");
            var b = U.Box(U.H(8, sw, U.T(label, 13)), "Main", "Out", 10, 6); b.Margin = new Thickness(0, 0, 8, 8); b.Hover();
            b.Click(() => {
                // the whole app recolours a few times a second while dragging (it did on every mouse move: laggy), saved once at the end
                void Use(Color c) {
                    sw.Background = new SolidColorBrush(c);
                    var colors = Custom(); colors[key] = ColorPick.Hex(c);
                    Data.Options["colors"] = new JsonObject(colors.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
                    Data.Options["theme"] = "custom"; W.ApplyAppTheme();
                }
                ColorPick.Show(b, AppTheme.Parse(Custom()[key]!), Use, c => { Use(c); Data.Save(); }, liveMs: 120, closed: () => Dispatcher.UIThread.Post(Settings.Render, DispatcherPriority.Background));
            });
            row.Children.Add(b);
        }
        m.Children.Add(row);
        m.Children.Add(H("Controller"));
        var po = Pad.Opts();
        var cards = new WrapPanel();
        foreach (var (id, label, desc) in new[] { ("cursor", "Cursor", "LB + RB pointer"), ("square", "Square", "D-pad highlight") }) {
            bool on = po.mode == id;
            var card = U.Box(U.V(3, U.T(label, 13, bold: true), U.T(desc, 12, .6)), on ? "Main" : "Bg", on ? "Acc" : "Out", 12, 12); card.Width = 170; card.Margin = new Thickness(0, 0, 8, 8);
            if (!on) card.Hover();
            card.Click(() => { var o = (JsonObject)Data.Options.Obj("pad").DeepClone(); o["mode"] = id; o["speed"] = po.speed; Data.Options["pad"] = o; Data.Save(); Settings.Render(); });
            cards.Children.Add(card);
        }
        m.Children.Add(cards);
        var speed = new Slider { Minimum = .5, Maximum = 2, Value = po.speed, TickFrequency = .1, IsSnapToTickEnabled = true, Width = 220, VerticalAlignment = VerticalAlignment.Center };
        IDisposable? st = null;
        speed.ValueChanged += (_, e) => { var o = (JsonObject)Data.Options.Obj("pad").DeepClone(); o["speed"] = Math.Round(e.NewValue, 1); o["mode"] = Pad.Opts().mode; Data.Options["pad"] = o; st?.Dispose(); st = DispatcherTimer.RunOnce(Data.Save, TimeSpan.FromMilliseconds(300)); };
        m.Children.Add(U.H(10, U.T("Cursor speed", 13), speed));
        var conn = U.T(Pad.Name != "" ? "Connected: " + Pad.Name : "No controller found. Plug one in and press a button.", 12, .6);
        DispatcherTimer? ct = null;
        ct = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => { if (conn.GetVisualRoot() == null) { ct!.Stop(); return; } conn.Text = Pad.Name != "" ? "Connected: " + Pad.Name : "No controller found. Plug one in and press a button."; });
        ct.Start();
        m.Children.Add(conn);
        var help = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (keys, what) in new[] { ("D-Pad", "move"), ("A", "select"), ("B", "back"), ("LB RB", "tabs"), ("LB+RB", "cursor"), ("Start", "settings"), ("R-Stick", "scroll") }) {
            var k = U.Box(U.T(keys, 11, bold: true), "Main", "Out", 6); k.Padding = new Thickness(6, 2);
            var pair = U.H(6, k, U.T(what, 12, .7)); pair.Margin = new Thickness(0, 0, 14, 6); help.Children.Add(pair);
        }
        m.Children.Add(help);
        var upText = U.T("Rhyolite v" + Rhyolite.App.Version + " · updates install when you press Update (the bell shows them)", 13, .8, wrap: true); upText.VerticalAlignment = VerticalAlignment.Center;
        m.Children.Add(U.Row(10, upText.Star(), U.Btn("Check for updates", () => _ = Rhyolite.Core.Update.Check(true), height: 32)));
        return m;
    }
    public static Dictionary<string, string> Custom() {
        var d = new Dictionary<string, string> { ["bg"] = "#0f0f0f", ["main"] = "#191919", ["acc"] = "#7d55ff", ["out"] = "#282828", ["font"] = "#ffffff" };
        if (Data.Options["colors"] is JsonObject c) foreach (var k in d.Keys.ToList()) if (c.Str(k) is { Length: > 0 } v) d[k] = v;
        return d;
    }
    static Control ThemeCard(string name, string[] cols, bool on, Action pick, string id) {
        var sw = new Grid { Height = 54, ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        if (id == "sirmeme") {
            var img = new Image { Source = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RhyoliteLoader/Assets/sirmeme.png"))), Width = 80 };
            sw = new Grid { Height = 54, Background = Brushes.Black, Children = { img } };
        } else if (id == "synth") {
            var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var v in new[] { 30, 55, 80, 62, 92, 70, 45, 70, 92, 62, 80, 55, 30 }) { var b = new Border { Width = 5, Height = 50 * v / 100.0, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Bottom }; b.Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#5b2bff"), 0), new(Color.Parse("#ff3fd8"), 1) } }; bars.Children.Add(b); }
            sw = new Grid { Height = 54, Background = new SolidColorBrush(Color.Parse("#0a0618")), Children = { bars } };
        } else if (id == "stickman") {
            // a little stickman mid-move on his white line
            var fig = new Canvas { Width = 140, Height = 54 };
            void Bone(double x1, double y1, double x2, double y2, string col) => fig.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2), Stroke = new SolidColorBrush(Color.Parse(col)), StrokeThickness = 2, StrokeLineCap = PenLineCap.Round });
            fig.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(14, 49), EndPoint = new Point(126, 49), Stroke = Brushes.White, StrokeThickness = 1 });
            Bone(70, 31, 64, 40, "#3dff8f"); Bone(64, 40, 63, 49, "#b45cff"); Bone(70, 31, 76, 40, "#3dff8f"); Bone(76, 40, 79, 49, "#b45cff");
            Bone(70, 31, 71, 16, "#3dff8f");
            Bone(71, 18, 62, 13, "#3dff8f"); Bone(62, 13, 60, 4, "#b45cff"); Bone(71, 18, 79, 22, "#3dff8f"); Bone(79, 22, 86, 18, "#b45cff");
            var head = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Stroke = new SolidColorBrush(Color.Parse("#3dff8f")), StrokeThickness = 2 };
            Canvas.SetLeft(head, 67.5); Canvas.SetTop(head, 5); fig.Children.Add(head);
            sw = new Grid { Height = 54, Background = Brushes.Black, Children = { fig } };
        } else if (id == "christmas") {
            var snow = new Canvas { Height = 54 };
            var rnd = new Random(7);
            for (int i = 0; i < 26; i++) { double r = 1 + rnd.NextDouble() * 2; var e = new Avalonia.Controls.Shapes.Ellipse { Width = r * 2, Height = r * 2, Fill = new SolidColorBrush(Color.FromArgb((byte)(90 + rnd.Next(150)), 255, 255, 255)) }; Canvas.SetLeft(e, rnd.NextDouble() * 140); Canvas.SetTop(e, 10 + rnd.NextDouble() * 42); snow.Children.Add(e); }
            var lights = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var col in new[] { "#ff3b52", "#ffd166", "#3ddc84", "#5aa9ff", "#ff8a3d", "#ff3b52", "#ffd166" }) lights.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = 6, Height = 8, Fill = new SolidColorBrush(Color.Parse(col)) });
            sw = new Grid { Height = 54, Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#2a1418"), 0), new(Color.Parse("#0d2318"), .5), new(Color.Parse("#061009"), 1) } }, Children = { snow, lights } };
        } else if (id == "newyear") {
            var sky = new Canvas { Height = 54 };
            var rnd = new Random(27);
            for (int i = 0; i < 18; i++) { var e = new Avalonia.Controls.Shapes.Ellipse { Width = 1.6, Height = 1.6, Fill = new SolidColorBrush(Color.FromArgb((byte)(80 + rnd.Next(170)), 255, 255, 255)) }; Canvas.SetLeft(e, rnd.NextDouble() * 140); Canvas.SetTop(e, rnd.NextDouble() * 50); sky.Children.Add(e); }
            // two little bursts
            foreach (var (bx, by, col) in new[] { (28.0, 16.0, "#ff4d6d"), (118.0, 14.0, "#4dd0ff") })
                for (int k = 0; k < 12; k++) { double a = k * Math.PI / 6; var d = new Avalonia.Controls.Shapes.Ellipse { Width = 2.4, Height = 2.4, Fill = new SolidColorBrush(Color.Parse(col)) }; Canvas.SetLeft(d, bx + Math.Cos(a) * 9); Canvas.SetTop(d, by + Math.Sin(a) * 9); sky.Children.Add(d); }
            var year = new TextBlock { Text = "2027", FontSize = 26, FontWeight = FontWeight.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#ffc44d"), 0), new(Color.Parse("#fff3c4"), .5), new(Color.Parse("#e69632"), 1) } } };
            sw = new Grid { Height = 54, Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#0b1033"), 0), new(Color.Parse("#140b2e"), .6), new(Color.Parse("#05040d"), 1) } }, Children = { sky, year } };
        } else if (id == "space") {
            // a little night sky: a glowing teal-blue cloud, stars, a planet with its lit edge
            var sky = new Canvas { Height = 54 };
            var rnd = new Random(11);
            var cloud = new Avalonia.Controls.Shapes.Ellipse { Width = 120, Height = 44, Fill = new RadialGradientBrush { GradientStops = { new(Color.FromArgb(150, 70, 200, 220), 0), new(Color.FromArgb(70, 40, 80, 200), .5), new(Colors.Transparent, 1) } } };
            Canvas.SetLeft(cloud, 2); Canvas.SetTop(cloud, 4); sky.Children.Add(cloud);
            for (int i = 0; i < 40; i++) { double r = rnd.NextDouble() < .1 ? 1.8 : .9 + rnd.NextDouble() * .6; var e = new Avalonia.Controls.Shapes.Ellipse { Width = r, Height = r, Fill = new SolidColorBrush(Color.FromArgb((byte)(110 + rnd.Next(145)), 220, 232, 255)) }; Canvas.SetLeft(e, rnd.NextDouble() * 140); Canvas.SetTop(e, rnd.NextDouble() * 52); sky.Children.Add(e); }
            var planet = new Avalonia.Controls.Shapes.Ellipse { Width = 30, Height = 30, Fill = new RadialGradientBrush { Center = new RelativePoint(.3, .3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.3, .3, RelativeUnit.Relative), RadiusX = new RelativeScalar(.8, RelativeUnit.Relative), RadiusY = new RelativeScalar(.8, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#f2c08a"), 0), new(Color.Parse("#a8542a"), .45), new(Color.Parse("#160804"), .85) } }, Stroke = new SolidColorBrush(Color.FromArgb(90, 255, 178, 122)), StrokeThickness = 1 };
            Canvas.SetLeft(planet, 102); Canvas.SetTop(planet, 18); sky.Children.Add(planet);
            sw = new Grid { Height = 54, Background = Brushes.Black, Children = { sky } };
        } else for (int i = 0; i < 4; i++) { var c = AppTheme.Parse(cols[i]); var b = new Border { Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)) }; Grid.SetColumn(b, i); sw.Children.Add(b); }
        var pic = new Border { Child = sw, CornerRadius = new CornerRadius(8), ClipToBounds = true };
        var card = U.Box(U.V(8, pic, U.T(name, 13, bold: true)), "Main", on ? "Acc" : "Out", 12, 8); card.Width = 150; card.Margin = new Thickness(0, 0, 8, 8);
        if (!on) card.Hover();
        return card.Click(pick);
    }
}
