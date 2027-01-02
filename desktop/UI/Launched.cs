using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Settings > Launched: a card for every running Roblox (stats, clear RAM, auto clear, CPU cleaner,
/// 3D off, headless, the limiter), and the in-game graphics for the connected one.
public static class Launched {
    static MainWindow W => MainWindow.I!;
    static State S => W.S;
    public static uint OpenLimit;
    static readonly Dictionary<uint, LimitRequest> drafts = new();

    public static string FmtUp(long ms) { var s = Math.Max(0, ms / 1000); long h = s / 3600, m = s % 3600 / 60; return h > 0 ? $"{h}h {m}m" : $"{m}m {s % 60}s"; }
    public static string FmtRam(ulong b) => b >= 1UL << 30 ? $"{b / (double)(1UL << 30):0.0} GB" : $"{Math.Round(b / (double)(1 << 20))} MB";
    public static string FmtGpu(double v) => v < 0 ? "–" : v > 0 && v < 0.05 ? "<0.1%" : $"{Math.Min(100, v):0.0}%";

    /// runs `work` off the window's thread, then `done` back on it
    public static void Bg<T>(Func<T> work, Action<T> done, Action<Exception>? fail = null,
        [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerMemberName] string member = "") {
        var tag = "ui: " + Path.GetFileNameWithoutExtension(file) + "." + member;
        Task.Run(() => { try { var r = work(); Dispatcher.UIThread.Post(() => { using var _perf = Perf.Of(tag); done(r); }); } catch (Exception e) { Dispatcher.UIThread.Post(() => (fail ?? (x => W.Toast(x.Message)))(e)); } });
    }

    public static Control Render() {
        var grid = new CardGrid(380, 12);
        var cards = new Dictionary<uint, (Control card, string sig, Action<Proc> update)>();
        DateTime lastTouch = default;
        grid.AddHandler(InputElement.PointerPressedEvent, (_, _) => lastTouch = DateTime.UtcNow, RoutingStrategies.Tunnel, true);
        var empty = U.T("Roblox isn't running", 13, .5);
        bool drewOnce = false;
        void Draw(List<Proc> procs) {
            if (procs.Count == 0) { cards.Clear(); grid.Children.Clear(); grid.Children.Add(empty); drewOnce = true; return; }
            grid.Children.Remove(empty);
            var seen = new HashSet<uint>();
            for (int i = 0; i < procs.Count; i++) {
                var p = procs[i]; seen.Add(p.Pid);
                var sig = Sig(p) + procs.Count;
                if (cards.TryGetValue(p.Pid, out var item) && item.sig == sig) item.update(p);
                else {
                    var (c, upd) = Card(p, procs.Count);
                    bool isNew = !cards.ContainsKey(p.Pid) && drewOnce; // (a newly opened Roblox fades in; a rebuilt card doesn't)
                    if (cards.TryGetValue(p.Pid, out var old)) grid.Children.Remove(old.card);
                    cards[p.Pid] = item = (c, sig, upd);
                    if (isNew) Anim.In(c, 10, .95, 220);
                }
                if (grid.Children.IndexOf(item.card) != i) { grid.Children.Remove(item.card); grid.Children.Insert(Math.Min(i, grid.Children.Count), item.card); }
            }
            // a Roblox that closed: its card fades out, then goes
            foreach (var pid in cards.Keys.Where(k => !seen.Contains(k)).ToList()) {
                var gc = cards[pid].card; cards.Remove(pid);
                gc.IsHitTestVisible = false; Anim.Out(gc, () => grid.Children.Remove(gc), 0, .92, 200);
            }
            drewOnce = true;
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        bool busy = false;
        void Tick() {
            if (busy || DateTime.UtcNow - lastTouch < TimeSpan.FromMilliseconds(900)) return;
            busy = true;
            Bg(Manager.List, l => { busy = false; Draw(l); }, _ => busy = false);
        }
        timer.Tick += (_, _) => Tick();
        grid.AttachedToVisualTree += (_, _) => { timer.Start(); Tick(); };
        grid.DetachedFromVisualTree += (_, _) => timer.Stop();
        var page = U.V(14, U.T("Launched", 20, bold: true), grid, Graphics());
        return page;
    }

    // what decides whether a card is rebuilt (uptime / RAM / CPU and Auto's numbers update in place)
    static string Sig(Proc p) {
        var c = p.Copy(); c.Started = 0; c.Ram = 0; c.Cpu = 0; c.AutoNote = ""; c.AutoCores = 0; c.AutoFps = 0; c.AutoWhy = ""; c.AutoLean = false; c.Fps = 0; c.Focused = false; c.Gpu = 0; // (GPU changes every second: it made the card rebuild, a flicker)
        return System.Text.Json.JsonSerializer.Serialize(c);
    }

    static Control Graphics() {
        if (!S.Game) return U.T("Run the bridge in Roblox for in-game graphics. Launch-time graphics are in Options > Game settings.", 12, .6, wrap: true);
        foreach (var (k, v) in new (string, JsonNode)[] { ("g:shadows", true), ("g:render3d", true), ("g:fps", 0), ("g:quality", 0), ("g:distance", 0), ("g:particles", true), ("g:effects", true), ("g:textures", true), ("g:plastic", false), ("g:water", true), ("g:clouds", true), ("g:sound", true) })
            if (!S.Values.ContainsKey(k)) S.Values[k] = v;
        JsonObject Sl(string k, string text, int max, string suffix = "") => new() { ["k"] = k, ["t"] = "slider", ["text"] = text, ["min"] = 0, ["max"] = max, ["rounding"] = 0, ["suffix"] = suffix };
        JsonObject Tg(string k, string text) => new() { ["k"] = k, ["t"] = "toggle", ["text"] = text };
        var els = new[] { Sl("g:fps", "FPS cap (0 = none)", 360), Sl("g:quality", "Graphics quality (0 = auto)", 10), Sl("g:distance", "View distance (0 = normal)", 3000, " studs"),
            Tg("g:shadows", "Shadows"), Tg("g:particles", "Particles & trails"), Tg("g:effects", "Bloom, blur & colour effects"), Tg("g:textures", "Decals & textures"),
            Tg("g:plastic", "Plain materials (low detail)"), Tg("g:water", "Water waves"), Tg("g:clouds", "Clouds"), Tg("g:sound", "Sound"), Tg("g:render3d", "3D rendering") };
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(7) };
        foreach (var e in els) body.Children.Add(LayoutView.Element(e)!);
        var head = new Border { Height = 34, Padding = new Thickness(12, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = U.T("Graphics" + (S.Player is { Length: > 0 } ? " · @" + S.Player : ""), 15) }; head.Edge("Out");
        var box = U.Box(new StackPanel { Children = { head, body } }); box.MaxWidth = 520; box.HorizontalAlignment = HorizontalAlignment.Left;
        return box;
    }

    /* ---------- one card ---------- */
    static Border IconBtn(string icon, string tip, Action click, bool danger = false, bool on = false) {
        var b = U.Box(Icons.Make(icon, 15, on ? "Acc" : "Font"), "Bg", on ? "Acc" : "Out", 8); b.Width = 30; b.Height = 30; b.Opacity = on ? 1 : .75;
        b.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerEntered += (_, _) => { b.Opacity = 1; b.Edge(danger ? "Risky" : "Acc"); };
        b.PointerExited += (_, _) => { b.Opacity = on ? 1 : .75; b.Edge(on ? "Acc" : "Out"); };
        return b.Click(click).Tip(tip);
    }
    public static Image RemoteImage(Task<byte[]?> load, double size, double radius) {
        var img = new Image { Width = size, Height = size, Stretch = Stretch.UniformToFill };
        // already downloaded (drawn before): the picture straight away, so a page drawn again doesn't flash the logo
        if (load.IsCompletedSuccessfully && load.Result is { } got && Decode(got) is { } now) img.Source = now;
        else {
            img.Source = U.LogoBitmap;
            load.ContinueWith(t => { if (t.Result is { } bytes && Decode(bytes) is { } bmp) Dispatcher.UIThread.Post(() => img.Source = bmp); });
        }
        img.Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius);
        return img;
    }
    /// a picture from the web: shows `until` (a letter, say) until it's loaded, and keeps it if it never does
    public static Control RemoteImageOr(Task<byte[]?> load, double size, double radius, Control until) {
        var holder = new ContentControl { Width = size, Height = size, Content = until };
        Image Pic(Bitmap bmp) => new() { Width = size, Height = size, Stretch = Stretch.UniformToFill, Source = bmp, Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius) };
        if (load.IsCompletedSuccessfully && load.Result is { } got && Decode(got) is { } now) { holder.Content = Pic(now); return holder; }
        load.ContinueWith(t => {
            if (t.Result is not { } bytes || Decode(bytes) is not { } bmp) return;
            Dispatcher.UIThread.Post(() => holder.Content = Pic(bmp));
        });
        return holder;
    }
    /// PNG / JPEG, and WebP (what some sites send even when the name says .png), which is turned into PNG first.
    /// Each downloaded picture is decoded once and shared: avatars were decoded again for every card, sidebar tab
    /// and tile each time they were drawn, and that memory built up over hours
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], Bitmap> decoded = new();
    public static Bitmap? Decode(byte[] bytes) {
        lock (decoded) if (decoded.TryGetValue(bytes, out var have)) return have;
        var b = DecodeNew(bytes);
        if (b != null) lock (decoded) decoded.AddOrUpdate(bytes, b);
        return b;
    }
    static Bitmap? DecodeNew(byte[] bytes) {
        try { return new Bitmap(new MemoryStream(bytes)); } catch { }
        try {
            using var sk = SkiaSharp.SKBitmap.Decode(bytes); if (sk == null) return null;
            using var img = SkiaSharp.SKImage.FromBitmap(sk); using var png = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return new Bitmap(new MemoryStream(png.ToArray()));
        } catch { return null; }
    }

    static (Control, Action<Proc>) Card(Proc p, int count) {
        bool mine = S.Game && count == 1; // the bridge's player when only one Roblox is open
        long uid = p.UserId != 0 ? p.UserId : mine ? S.UserId : 0;
        var user = p.Name != "" ? p.Name : mine ? S.Player ?? "" : "";
        var title = p.Display != "" ? p.Display : user != "" ? user : uid != 0 ? "Loading name..." : "Roblox";
        var av = RemoteImage(uid != 0 ? RobloxWeb.Avatar(uid) : Task.FromResult<byte[]?>(null), 46, 23);
        var who = U.V(2, U.T(U.Clean(title), 15, bold: true), U.T((user != "" ? "@" + U.Clean(user) + " · " : "") + (p.WebClient ? "WebClient · " : "") + "PID " + p.Pid, 12, .5)).Star();
        var head = U.Row(12, av, who);
        var hd = (Grid)head;
        void AddHd(Control c) { c.Margin = new Thickness(8, 0, 0, 0); hd.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); Grid.SetColumn(c, hd.ColumnDefinitions.Count - 1); hd.Children.Add(c); }
        bool webHeadless = p.WebClient && WebClient.Of(p.Pid)?.Headless == true; // started headless
        if (OperatingSystem.IsWindows() && WebClient.Of(p.Pid)?.Full != true) AddHd(IconBtn(p.Headless ? "eye-off" : "eye", p.Headless ? "Headless (hidden, nothing drawn). Click to view its window" : Silent.On ? "Being viewed: click to hide it again (headless)" : "Make headless: hide its window and stop it drawing",
            () => Bg(() => { if (p.Headless) { if (Silent.On) Silent.View(p.Pid); else Manager.SetHeadless(p.Pid, false); } else if (Silent.On) Silent.Hide(p.Pid); else Manager.SetHeadless(p.Pid, true); return 0; },
                     _ => W.Toast(p.Headless ? "Showing its window" : "Headless: hidden and not drawing")), on: p.Headless));
        var panelHolder = new ContentControl();
        AddHd(IconBtn("memory-stick", p.Headless ? "Headless settings" : "Limit RAM / CPU", () => {
            if (p.Headless && !p.WebClient) { Options.Page = "headless"; Settings.Open("options"); return; } // headless: its limits are the Headless settings page
            OpenLimit = OpenLimit == p.Pid ? 0 : p.Pid; panelHolder.IsVisible = OpenLimit == p.Pid; }));
        AddHd(IconBtn("power", "End this Roblox", () => Bg(() => { Manager.Kill(p.Pid); return 0; }, _ => W.Toast("Ended Roblox (PID " + p.Pid + ")")), danger: true));
        var col = new StackPanel { Spacing = 10 };
        col.Children.Add(head);
        if (p.Headless && !webHeadless) { var b = U.Box(U.T("Headless · hidden, nothing drawn, low power", 12, fg: "Acc"), "AccSoft", "Out", 999, border: 0); b.Padding = new Thickness(10, 3); b.HorizontalAlignment = HorizontalAlignment.Left; col.Children.Add(b); }
        if (p.WebClient) {
            var st = p.WebState switch { "loading" => "loading", "joined" => "loading the game", "in-game" => "in game", "left" => "left the game", "join-failed" => "couldn't join", "gpu-lost" => "GPU lost", "starting" => "starting", "" => "", var x => x };
            var txt = "WebClient" + (st != "" ? " · " + st : "") + (!webHeadless ? "" : WebClient.Of(p.Pid)?.Full == true ? " · full headless (nothing drawn)" : p.Headless ? " · headless (hidden)" : " · headless, being viewed");
            var b = U.Box(U.H(6, U.Logo(14), U.T(txt, 12, fg: "Acc")), "AccSoft", "Out", 999, border: 0); b.Padding = new Thickness(8, 3, 10, 3); b.HorizontalAlignment = HorizontalAlignment.Left; col.Children.Add(b);
        }
        // stats
        TextBlock upV = U.T(FmtUp(Now - p.Started), 15, bold: true), ramV = U.T(FmtRam(p.Ram), 15, bold: true), cpuV = U.T($"{p.Cpu:0.0}%", 15, bold: true), gpuV = U.T(FmtGpu(p.Gpu), 15, bold: true);
        Control Stat(string icon, string label, TextBlock v, Control? extra = null) {
            var l = U.H(5, Icons.Make(icon, 13, "Font"), U.T(label, 11)); l.Opacity = .5;
            var s = U.V(2, l, v); if (extra != null) s.Children.Add(extra); return s;
        }
        Control? clr = null;
        if (S.F("ramLimit")) {
            var clrText = U.T("Clear RAM", 11);
            var cb = U.Box(clrText, "Bg", "Out", 7); cb.Height = 24; cb.Padding = new Thickness(10, 0); cb.HorizontalAlignment = HorizontalAlignment.Left; cb.Margin = new Thickness(0, 6, 0, 0); cb.Hover();
            cb.Tip("Move this Roblox's memory out of RAM. The game keeps running and takes back only what it needs.");
            cb.Click(() => {
                if (clrText.Text != "Clear RAM") return;
                clrText.Text = "Clearing..."; cb.Opacity = .5;
                Bg(() => Manager.Trim(p.Pid), r => { clrText.Text = "Clear RAM"; cb.Opacity = 1; W.Toast($"Cleared {FmtRam(r.before > r.after ? r.before - r.after : 0)} ({FmtRam(r.before)} → {FmtRam(r.after)})"); },
                    e => { clrText.Text = "Clear RAM"; cb.Opacity = 1; W.Toast(e.Message); });
            });
            clr = cb;
        }
        bool showGpu = OperatingSystem.IsWindows();
        var stats = new Grid { ColumnDefinitions = new ColumnDefinitions(showGpu ? "*,*,*,*" : "*,*,*") };
        var s1 = Stat("clock", "Uptime", upV, clr); var s2 = Stat("memory-stick", "RAM", ramV); var s3 = Stat("cpu", "CPU", cpuV);
        Grid.SetColumn(s2, 1); Grid.SetColumn(s3, 2); stats.Children.Add(s1); stats.Children.Add(s2); stats.Children.Add(s3);
        if (showGpu) {
            var s4 = Stat("gauge", "GPU", gpuV);
            s4.Tip(Gpu.LastError == 0 ? "Added up across this Roblox's render/copy/video engines. Windows' own GPU figures, same source as Task Manager" : $"Couldn't read Windows' GPU counters (error 0x{Gpu.LastError:X8}). Showing 0% until that clears");
            Grid.SetColumn(s4, 3); stats.Children.Add(s4);
        }
        col.Children.Add(stats);
        var (auto, autoNote) = AutoBox(p);
        col.Children.Add(auto);
        if (p.PlaceId != 0) {
            var gi = RemoteImage(p.GameIcon != "" ? RobloxWeb.Image(p.GameIcon) : Task.FromResult<byte[]?>(null), 38, 8);
            var lbl = U.T("PLAYING", 10, .5);
            var g = U.Box(U.Row(10, gi, U.V(1, lbl, U.T(U.Clean(p.Game != "" ? p.Game : "Place " + p.PlaceId), 13, bold: true)).Star()), "Bg", "Out", 10, 8).Hover();
            g.Tip("Open this game"); g.Click(() => Games.Open(p.PlaceId));
            col.Children.Add(g);
        }
        var badges = U.H(6);
        Control Badge(string t) { var b = U.Box(U.T(t, 11, fg: "Acc"), "AccSoft", "Out", 999, border: 0); b.Padding = new Thickness(8, 2); return b; }
        if (p.RamLimit > 0) badges.Children.Add(Badge("RAM ≤ " + FmtRam((ulong)p.RamLimit << 20)));
        if (p.CpuLimit > 0) badges.Children.Add(Badge("CPU ≤ " + p.CpuLimit + "%"));
        if (badges.Children.Count > 0) col.Children.Add(badges);
        if (p.Note != "") { var w = U.T(p.Note, 11, wrap: true); w.Foreground = new SolidColorBrush(Color.Parse("#ffb347")); col.Children.Add(w); }
        var (panel, updAuto) = LimiterPanel(p);
        panelHolder.Content = panel; panelHolder.IsVisible = OpenLimit == p.Pid;
        col.Children.Add(panelHolder);
        var card = U.Box(col, "Main", "Out", 14, 14);
        void Update(Proc q) { upV.Text = FmtUp(Now - q.Started); ramV.Text = FmtRam(q.Ram); cpuV.Text = $"{q.Cpu:0.0}%"; gpuV.Text = FmtGpu(q.Gpu); autoNote.Text = q.AutoNote; updAuto(q); }
        return (card, Update);
    }
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// the limiter and auto clear for one Roblox (the Instances page shows them in a pop-up)
    public static Control Limits(Proc p) {
        var (auto, _) = AutoBox(p); var (panel, _) = LimiterPanel(p);
        var col = U.V(10, ThreeD(p), FpsBox(p), auto, panel);
        // headless Robloxes have their own limits: changing them here doesn't touch the ones used while it's showing
        if (p.Headless) {
            var ic = Icons.Make("eye-off", 14, "Acc");
            var note = U.Box(U.Row(8, ic, U.T("Headless limits: used only while it's headless. Its normal limits come back when you view it.", 12, .8, wrap: true).Star()), "AccSoft", "Acc", 8, 8);
            col.Children.Insert(0, note);
        }
        return col;
    }

    /// 3D rendering on / off, at the top of the limiter (through the bridge; a headless Roblox draws nothing anyway)
    static Control ThreeD(Proc p) {
        var sub = p.Headless ? "Headless: it already draws nothing. This applies once it's viewed (with the bridge)" : p.Bridge ? "Off: a black screen, much less GPU and some CPU / RAM" : "Needs the bridge in that Roblox (saved until then)";
        var row = SwitchRow("3D rendering", sub, !p.No3D, on => Bg(() => Manager.SetNo3D(p.Pid, !on), bridge => W.Toast(on ? "3D rendering on" : bridge ? "3D rendering off" : "Saved: 3D turns off when the bridge runs in that Roblox")));
        return U.Box(row, "Main", "Out", 12, 12);
    }

    /// a live FPS cap (through the bridge, changes straight away while playing)
    static readonly Dictionary<uint, int> fpsCaps = new();
    static Control FpsBox(Proc p) {
        int[] STEPS = [0, 5, 10, 15, 20, 30, 45, 60, 75, 90, 120, 144, 165, 240];
        int cur = fpsCaps.GetValueOrDefault(p.Pid);
        int idx = Math.Max(0, Array.IndexOf(STEPS, cur));
        string Text(int v) => v == 0 ? "No cap" : v + " FPS";
        var val = U.T(Text(cur), 13, .8);
        bool bridge = Manager.HasBridge(p.Pid);
        var s = Range(0, STEPS.Length - 1, 1, idx, v => val.Text = Text(STEPS[(int)v]), v => {
            int fps = STEPS[(int)v]; fpsCaps[p.Pid] = fps;
            if (p.UserId == 0 || Hub.Instance.SendToUser(p.UserId, System.Text.Json.JsonSerializer.Serialize(new { type = "fpscap", fps })) == 0) W.Toast("Run the bridge in that Roblox to cap its FPS");
        });
        var head = U.Row(8, U.T("FPS cap", 13, bold: true).Star(), val);
        var box = U.V(10, head, s);
        if (!bridge) box.Children.Add(U.T("Needs the bridge in that Roblox", 11, .55));
        else if (p.Fps > 0) box.Children.Add(U.T("Now " + p.Fps + " FPS", 11, .55));
        var b = U.Box(box, "Main", "Out", 12, 12);
        return b;
    }

    /// a slider that calls input while dragging and change when let go
    public static Slider Range(double min, double max, double step, double value, Action<double> input, Action<double> change) {
        var s = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step, TickFrequency = step, IsSnapToTickEnabled = true, Value = value, Margin = new Thickness(0, -8) };
        s.ValueChanged += (_, e) => input(e.NewValue);
        bool down = false;
        s.AddHandler(InputElement.PointerPressedEvent, (_, _) => down = true, RoutingStrategies.Tunnel, true);
        s.AddHandler(InputElement.PointerReleasedEvent, (_, _) => { if (down) { down = false; change(s.Value); } }, RoutingStrategies.Tunnel, true);
        s.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => { if (down) { down = false; change(s.Value); } }, RoutingStrategies.Tunnel, true);
        s.KeyUp += (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End) change(s.Value); };
        return s;
    }
    static Border SwitchRow(string text, string sub, bool on, Action<bool> toggle, bool locked = false) {
        var sw = new SwitchView { On = on };
        var t = U.V(1, U.T(text, 13), U.T(sub, 11, .5, wrap: true)).Star();
        var r = new Border { Child = U.Row(10, t, sw), Background = Brushes.Transparent };
        r.Click(() => { if (locked) return; sw.On = !sw.On; toggle(sw.On); });
        return r;
    }

    /// Auto clear RAM (every N seconds, down to a target), the CPU cleaner and 3D off
    static (Control, TextBlock) AutoBox(Proc p) {
        int every = p.AutoEvery, target = p.AutoTarget; bool cpu = p.CpuClean;
        void Save() => Bg(() => { Manager.SetAutoClear(p.Pid, every, target, cpu); return 0; }, _ => { }, _ => W.Toast("Couldn't save"));
        int[] EVERY = [0, 5, 10, 15, 30, 45, 60, 90, 120, 180, 300, 600];
        string EveryText(int v) => v == 0 ? "Off" : v >= 60 ? (v / 60.0).ToString("0.#") + " min" : v + " s";
        string TargetText(int v) => v == 0 ? "Lowest" : v >= 1000 ? (v / 1000.0).ToString("0.#") + " GB" : v + " MB";
        var box = new StackPanel { Spacing = 6 };
        var note = U.T(p.AutoNote, 11, .55, wrap: true);
        if (S.F("ramLimit")) {
            Grid Row(string label, Control input, TextBlock outp) {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("62,*,108") };
                var l = U.T(label, 12); Grid.SetColumn(input, 1); Grid.SetColumn(outp, 2); outp.Margin = new Thickness(10, 0, 0, 0); outp.HorizontalAlignment = HorizontalAlignment.Right;
                g.Children.Add(l); g.Children.Add(input); g.Children.Add(outp); return g;
            }
            var everyOut = U.T(EveryText(every), 12); var targetOut = U.T(TargetText(target), 12);
            Slider? tgt = null;
            var ev = Range(0, EVERY.Length - 1, 1, Math.Max(0, Array.IndexOf(EVERY, every)), v => { every = EVERY[(int)v]; everyOut.Text = EveryText(every); if (tgt != null) tgt.IsEnabled = every > 0; },
                _ => { Save(); W.Toast(every > 0 ? $"Clearing this Roblox's RAM every {EveryText(every)}" : "Auto clear off"); });
            tgt = Range(0, 4000, 50, target, v => { target = (int)v; targetOut.Text = TargetText(target); }, _ => Save());
            tgt.IsEnabled = every > 0;
            box.Children.Add(U.T("Auto clear RAM", 12, .85, bold: true));
            box.Children.Add(Row("Every", ev, everyOut)); box.Children.Add(Row("Clear to", tgt, targetOut)); box.Children.Add(note);
            box.Children.Add(U.Line());
        }
        box.Children.Add(SwitchRow("CPU cleaner", p.Headless ? "Headless already runs it at the lowest CPU" : "Power-saving, lower priority", cpu,
            on => { cpu = on; Save(); W.Toast(on ? "CPU cleaner on" : "CPU cleaner off"); }, p.Headless));
        return (U.Box(box, "Bg", "Out", 12, 10), note); // (3D rendering is at the top of the limiter now)
    }

    /// The limiter: RAM limit (or RAM saver), CPU limit and its style, cores, priority. Changes apply
    /// straight away; until the app confirms them they're kept here, so a refresh doesn't undo them.
    static (Control, Action<Proc>) LimiterPanel(Proc p) {
        var server = new LimitRequest { Pid = p.Pid, Ram = p.RamLimit, Cpu = p.CpuLimit, Mode = p.CpuMode == "" ? "auto" : p.CpuMode, Cores = p.Cores, Priority = p.Priority };
        if (drafts.TryGetValue(p.Pid, out var d) && Same(d, server)) { drafts.Remove(p.Pid); d = null; }
        var st = d != null ? Clone(d) : server;
        if ((st.Mode == "strict" && !S.F("strict")) || (st.Mode == "smooth" && !S.F("smooth"))) st.Mode = "auto";
        IDisposable? timer = null;
        void Apply(string msg) {
            drafts[p.Pid] = Clone(st);
            timer?.Dispose();
            timer = DispatcherTimer.RunOnce(() => {
                var req = Clone(st);
                Bg(() => Manager.Limit(req), note => W.Toast(note != "" ? note : msg), e => W.Toast(e.Message));
            }, TimeSpan.FromMilliseconds(250));
        }
        var panel = new StackPanel { Spacing = 8 };
        Grid Lbl(string name, TextBlock value) {
            // long status text wraps on the right instead of running past the edge
            var n = U.T(name, 12, .8); n.Margin = new Thickness(0, 0, 10, 0);
            value.Opacity = .8; value.FontSize = 12; value.TextWrapping = TextWrapping.Wrap; value.TextAlignment = TextAlignment.Right;
            return U.Row(0, n, value.Star());
        }
        Control Sub(string t) => U.T(t, 11, .5, bold: true).Margin(0, 4, 0, 0);
        // RAM
        if (S.F("ramLimit")) {
            var ramV = U.T("");
            void RamText() => ramV.Text = st.Ram > 0 ? FmtRam((ulong)st.Ram << 20) : "None";
            RamText();
            panel.Children.Add(Lbl("RAM limit", ramV));
            panel.Children.Add(Range(0, 8192, 128, st.Ram, v => { st.Ram = (int)v; RamText(); }, _ => Apply(st.Ram > 0 ? "RAM limit set" : "RAM limit off")));
        } else if (S.F("ramSaver")) {
            // RAM can't be capped here: lower Roblox's graphics live instead (through the bridge)
            string[] LV = ["Off", "Low", "Lower", "Lowest", "Minimum (3D off)"];
            var sv = U.T(LV[Math.Clamp(p.RamSaver, 0, 4)]);
            panel.Children.Add(Lbl("RAM saver", sv));
            var sl = Range(0, 4, 1, p.RamSaver, v => sv.Text = LV[(int)v], v => Bg(() => Manager.SetRamSaver(p.Pid, (int)v),
                bridge => W.Toast((int)v > 0 ? (bridge ? "RAM saver: " + LV[(int)v] : "Saved: applies when the bridge runs in this Roblox") : "RAM saver off")));
            sl.Tip("Lowers Roblox's graphics to use less RAM: quality, particles and effects, then shadows, textures, water and clouds, then plain materials, then 3D off. Needs the bridge in this Roblox");
            panel.Children.Add(sl);
        }
        // CPU
        int cores = p.CoreCount > 0 ? p.CoreCount : 8;
        var cpuV = U.T("");
        void CpuText() {
            var t = st.Cpu > 0 ? st.Cpu + "%" : "None";
            if (st.Cpu > 0 && st.Mode == "smooth" && st.Cores.Length == 0 && S.F("cores")) t += $" · {Math.Max(1, (int)Math.Ceiling(st.Cpu * cores / 100.0))} of {cores} cores";
            if (st.Cpu > 0 && st.Mode == "auto" && p.CpuMode == "auto") {
                var now = string.Join(", ", new[] { S.F("cores") && p.AutoCores > 0 ? p.AutoCores + " cores" : "", p.AutoFps > 0 ? p.AutoFps + " FPS" : "" }.Where(x => x != ""));
                if (now != "") t += " · now " + now;
                if (p.AutoLean) t += ", 3D off";
                if (p.AutoWhy == "bridge") t += S.F("cores") ? " · FPS needs the bridge" : " · needs the bridge in this Roblox";
                if (p.AutoWhy == "fpscap") t += " · your executor can't cap FPS";
            }
            cpuV.Text = t;
        }
        CpuText();
        panel.Children.Add(Lbl("CPU limit", cpuV));
        panel.Children.Add(Range(0, 99, 1, st.Cpu, v => { st.Cpu = (int)v; CpuText(); }, _ => Apply(st.Cpu > 0 ? "CPU limit set" : "CPU limit off")));
        bool mac = S.Features.Str("platform") == "darwin";
        var modes = new List<(string id, string label, string tip)> {
            ("auto", "Auto", "Steers Roblox to the % every second: lowers its FPS (with the bridge)" + (S.F("cores") ? " and cores" : "") + "; if that's not enough, turns 3D off. No stutter"),
            ("smooth", mac ? "Efficiency" : "Smooth", mac ? "Runs Roblox on the Mac's efficiency cores: slower, cooler, much less power. No stutter" : "Fixed number of cores"),
            ("strict", "Strict", "Exact cap: Roblox is paused whenever it goes over (can stutter)") }
            .Where(m => (m.id != "strict" || S.F("strict")) && (m.id != "smooth" || S.F("smooth"))).ToList();
        panel.Children.Add(Sub("Limit style"));
        panel.Children.Add(Seg(modes.Select(m => (m.id, m.label, m.tip)).ToList(), st.Mode, v => { st.Mode = v; CpuText(); Apply(v switch { "auto" => "Auto limit", "smooth" => mac ? "Efficiency limit" : "Smooth limit", _ => "Strict limit" }); }));
        // cores
        if (S.F("cores")) {
            var coreBox = new WrapPanel();
            void DrawCores() {
                coreBox.Children.Clear();
                var all = SegButton("All", st.Cores.Length == 0, "Let the system choose (or the smooth limit)", () => { st.Cores = []; DrawCores(); CpuText(); Apply("All cores"); });
                coreBox.Children.Add(all);
                for (int i = 0; i < cores; i++) {
                    int c = i;
                    coreBox.Children.Add(SegButton(c.ToString(), st.Cores.Contains(c), "Core " + c, () => {
                        st.Cores = st.Cores.Contains(c) ? st.Cores.Where(x => x != c).ToArray() : st.Cores.Append(c).OrderBy(x => x).ToArray();
                        DrawCores(); CpuText(); Apply(st.Cores.Length > 0 ? $"{st.Cores.Length} core{(st.Cores.Length > 1 ? "s" : "")}" : "All cores");
                    }));
                }
            }
            DrawCores();
            panel.Children.Add(Sub("Cores")); panel.Children.Add(coreBox);
        }
        panel.Children.Add(Sub("Priority"));
        panel.Children.Add(Seg([("idle", "Low", ""), ("below", "Below", ""), ("normal", "Normal", ""), ("above", "Above", ""), ("high", "High", "")], st.Priority == "" ? "normal" : st.Priority, v => { st.Priority = v; Apply("Priority: " + v); }));
        panel.Children.Add(U.Btn("Remove limits", () => { st = new LimitRequest { Pid = p.Pid, Mode = "smooth", Priority = "normal" }; Apply("Limits removed"); OpenLimit = p.Pid; }));
        var wrap = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = panel }; wrap.Edge("Out");
        return (wrap, q => { p.AutoCores = q.AutoCores; p.AutoFps = q.AutoFps; p.AutoWhy = q.AutoWhy; p.AutoLean = q.AutoLean; CpuText(); });
    }
    static LimitRequest Clone(LimitRequest r) => new() { Pid = r.Pid, Ram = r.Ram, Cpu = r.Cpu, Mode = r.Mode, Cores = r.Cores.ToArray(), Priority = r.Priority };
    static bool Same(LimitRequest a, LimitRequest b) => a.Ram == b.Ram && a.Cpu == b.Cpu && a.Mode == b.Mode && a.Priority == b.Priority && a.Cores.SequenceEqual(b.Cores);

    /// the web version's .seg: a row of buttons, one picked
    public static Control Seg(List<(string id, string label, string tip)> options, string value, Action<string> pick) {
        var w = new WrapPanel();
        var buttons = new List<(string id, Border b)>(); var cur = value;
        foreach (var (id, label, tip) in options) {
            Border? b = null;
            b = SegButton(label, id == value, tip, () => { if (id == cur) return; cur = id; foreach (var (i2, b2) in buttons) Style(b2, i2 == id); pick(id); });
            buttons.Add((id, b)); w.Children.Add(b);
        }
        return w;
    }
    static void Style(Border b, bool on) { b.Edge(on ? "Acc" : "Out"); b.Bg(on ? "AccSoft" : "Bg"); b.Opacity = on ? 1 : .75; if (b.Child is TextBlock t) t.Fg(on ? "Acc" : "Font"); }
    public static Border SegButton(string label, bool on, string tip, Action click) {
        var b = U.Box(U.T(label, 12), "Bg", "Out", 7); b.Height = 26; b.Padding = new Thickness(10, 0); b.Margin = new Thickness(0, 0, 4, 4);
        Style(b, on);
        return b.Click(click).Tip(tip);
    }
}

/// cards in as many columns as fit (each at least `min` wide), filled row by row in reading order; each row as tall as
/// its tallest card. (It used to put each card under the shortest column: cards a pixel or two different in height —
/// an emoji in a game's name — sent the last ones to scattered columns, leaving holes.)
public sealed class CardGrid : Panel {
    readonly double min, gap;
    public CardGrid(double min, double gap) { this.min = min; this.gap = gap; }
    int Cols(double w) => Math.Max(1, (int)((w + gap) / (min + gap)));
    List<Rect> Place(double w) {
        int cols = Cols(w); double cw = (w - gap * (cols - 1)) / cols;
        var outp = new List<Rect>(); double y = 0;
        var kids = Children.ToList();
        for (int i = 0; i < kids.Count; i += cols) {
            var row = kids.Skip(i).Take(cols).ToList();
            double h = row.Max(c => c.IsVisible ? c.DesiredSize.Height : 0);
            for (int k = 0; k < row.Count; k++) outp.Add(new Rect(k * (cw + gap), y, cw, row[k].DesiredSize.Height)); // (its own height, top-aligned)
            y += h + gap;
        }
        return outp;
    }
    protected override Size MeasureOverride(Size avail) {
        double w = double.IsInfinity(avail.Width) ? min : avail.Width; int cols = Cols(w); double cw = (w - gap * (cols - 1)) / cols;
        foreach (var c in Children) c.Measure(new Size(cw, double.PositiveInfinity));
        var r = Place(w);
        return new Size(w, r.Count == 0 ? 0 : r.Max(x => x.Bottom));
    }
    protected override Size ArrangeOverride(Size size) {
        var r = Place(size.Width);
        for (int i = 0; i < Children.Count; i++) Children[i].Arrange(r[i]);
        return size;
    }
}
