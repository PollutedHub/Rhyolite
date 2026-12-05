using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Using the app with a controller: Cursor mode (LB + RB shows a pointer the left stick moves, A clicks and
/// drags) or Square mode (the D-pad moves a highlight, A presses it). B goes back, LB / RB change tab,
/// Start opens Settings, the right stick scrolls. Also picks controller binds (hold one button, press another
/// for a combo). Only while the app's window is in front, so playing Roblox with the controller is left alone.
public static class Pad {
    static MainWindow W => MainWindow.I!;
    public static readonly Canvas Layer = new() { IsHitTestVisible = false };
    static readonly Border cursorDot = new() { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2), BorderBrush = Brushes.White, IsVisible = false,
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 8, Color = Color.FromArgb(160, 0, 0, 0) }) };
    static readonly Border hlBox = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), IsVisible = false };
    public static string Name { get; private set; } = "";
    static bool[] prev = new bool[16];
    static bool cursor, hl, aDown, combo; static Point pos; static Control? sel;
    static readonly HashSet<int> swallow = new(), ignore = new();
    static readonly Dictionary<int, (DateTime at, DateTime rep, bool was)> dirs = new();
    static Action<string?>? capture; static int? pendingBtn;
    static DateTime last = DateTime.UtcNow;

    public static (string mode, double speed) Opts() { var o = Data.Options.Obj("pad"); return (o.Str("mode", "cursor"), o.Num("speed", 1) is var s && s > 0 ? s : 1); }

    public static void Start() {
        cursorDot.Bind(Border.BackgroundProperty, U.Res("Acc")); hlBox.Bind(Border.BorderBrushProperty, U.Res("Acc"));
        Layer.Children.Add(hlBox); Layer.Children.Add(cursorDot);
        // a real mouse takes over from the controller
        W.AddHandler(InputElement.PointerMovedEvent, (_, e) => { if (!Owns(e.Pointer) && !injecting && (cursor || hl)) { SetCursor(false); hl = false; ShowHL(); } }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        // 60 times a second only while a controller is connected and Rhyolite is in front; otherwise it just checks now and then
        new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (t, _) => {
            Loop();
            ((DispatcherTimer)t!).Interval = TimeSpan.FromMilliseconds(Name == "" ? 1000 : W.IsActive ? 16 : 250);
        }).Start();
    }

    /// picking a controller bind: the next button (or held + pressed combo); null if cancelled
    public static void Capture(Action<string?> done) {
        ignore.Clear(); for (int i = 0; i < prev.Length; i++) if (prev[i]) ignore.Add(i);
        pendingBtn = null; capture = done;
    }
    public static void CancelCapture() { capture = null; }

    /* ---------- the controller's own pointer (its events go through the app like a mouse's) ---------- */
    static readonly Pointer pointer = new(Pointer.GetNextFreeId(), PointerType.Mouse, false);
    public static bool Owns(IPointer p) => ReferenceEquals(p, pointer);
    static bool injecting;
    /// what's under a point of the app's window (an open menu first)
    static (Control? target, TopLevel top) HitAt(Point p) {
        if (Menu.OpenChild is { } m && TopLevel.GetTopLevel(m) is { } mt && mt != W) {
            var mp = mt.PointToClient(W.PointToScreen(p));
            if (new Rect(mt.ClientSize).Contains(mp) && mt.InputHitTest(mp) is Control mc) return (mc, mt);
        }
        return (W.InputHitTest(p) as Control, W);
    }
    static void Send(Control target, TopLevel top, string kind, Point p, bool left) {
        var props = new PointerPointProperties(left ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None,
            kind == "down" ? PointerUpdateKind.LeftButtonPressed : kind == "up" ? PointerUpdateKind.LeftButtonReleased : PointerUpdateKind.Other);
        ulong ts = (ulong)Environment.TickCount64;
        PointerEventArgs e = kind switch {
            "down" => new PointerPressedEventArgs(target, pointer, top, p, ts, props, KeyModifiers.None, 1),
            "up" => new PointerReleasedEventArgs(target, pointer, top, p, ts, props, KeyModifiers.None, MouseButton.Left),
            _ => new PointerEventArgs(InputElement.PointerMovedEvent, target, pointer, top, p, ts, props, KeyModifiers.None),
        };
        injecting = true;
        try { target.RaiseEvent(e); } finally { injecting = false; }
    }
    static Control? held; static TopLevel? heldTop;
    static void Down(Point p) { var (t, top) = HitAt(p); if (t == null) return; var tp = top == W ? p : top.PointToClient(W.PointToScreen(p)); held = t; heldTop = top; Send(t, top, "down", tp, true); }
    static void Drag(Point p, bool down) {
        var (t, top) = down && pointer.Captured is Control c ? (c, heldTop ?? W) : HitAt(p);
        if (t == null) return; var tp = top == W ? p : top.PointToClient(W.PointToScreen(p));
        Send(t, top, "move", tp, down);
    }
    static void Up(Point p) {
        var (t, top) = pointer.Captured is Control c ? (c, heldTop ?? W) : HitAt(p);
        var tp = top == W ? p : top.PointToClient(W.PointToScreen(p));
        if (t != null) Send(t, top, "up", tp, false);
        pointer.Capture(null); held = null;
    }
    static void Click(Control c) {
        if (c is TextBox tb) { tb.Focus(); return; }
        if (c is ComboBox cb) { cb.IsDropDownOpen = true; return; }
        if (c.Classes.Contains("padbar")) { c.Focus(); return; }
        if (TopLevel.GetTopLevel(c) is not { } top || c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), top) is not { } p) return;
        Send(c, top, "down", p, true); Send(c, top, "up", p, false); pointer.Capture(null);
    }

    /* ---------- square mode: the highlight ---------- */
    static Control NavRoot() {
        if (Menu.OpenChild is { } m) return m;
        var root = W.RootPanel;
        for (int i = root.Children.Count - 1; i >= 0; i--) {
            var c = root.Children[i];
            if (c == W.AppGrid) break;
            if (c is Border { IsVisible: true } b && b != Notifications.PanelIfOpen && b.IsHitTestVisible && b.Background != null) return b;
        }
        return W.AppGrid;
    }
    static bool Navigable(Control c) => (c.Classes.Contains("pad") || c.Classes.Contains("padbar") || c is TextBox || c is ComboBox) && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Bounds.Width > 2 && c.Bounds.Height > 2;
    static List<Control> Candidates() => NavRoot().GetVisualDescendants().OfType<Control>().Where(Navigable).Where(c => !c.GetVisualAncestors().OfType<Control>().Any(a => a != c && Navigable(a) && a is not TextBox)).ToList();
    static Point? Centre(Control c) => c.GetVisualRoot() is null ? null : W.PointToClient(c.PointToScreen(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2)));
    static void ShowHL() {
        if (!hl || sel == null || sel.GetVisualRoot() == null || !sel.IsEffectivelyVisible) { hlBox.IsVisible = false; return; }
        var tl = W.PointToClient(sel.PointToScreen(new Point(0, 0)));
        hlBox.Width = sel.Bounds.Width + 6; hlBox.Height = sel.Bounds.Height + 6;
        Canvas.SetLeft(hlBox, tl.X - 3); Canvas.SetTop(hlBox, tl.Y - 3); hlBox.IsVisible = true;
    }
    static void Move(int dx, int dy) {
        var list = Candidates(); if (list.Count == 0) return;
        hl = true;
        var cur = sel != null && list.Contains(sel) ? sel : null;
        if (cur == null) sel = list.OrderBy(c => Centre(c)?.Y ?? 0).ThenBy(c => Centre(c)?.X ?? 0).First();
        else if (Centre(cur) is { } c) {
            Control? best = null; double bestScore = double.MaxValue;
            foreach (var e in list) {
                if (e == cur || Centre(e) is not { } p) continue;
                double vx = p.X - c.X, vy = p.Y - c.Y, along = vx * dx + vy * dy;
                if (along <= 2) continue;
                double score = along + Math.Abs(vx * dy - vy * dx) * 2.5;
                if (score < bestScore) { bestScore = score; best = e; }
            }
            if (best != null) sel = best;
        }
        sel?.BringIntoView();
        Dispatcher.UIThread.Post(ShowHL, DispatcherPriority.Loaded);
    }
    /// D-pad left / right on a slider changes it instead of moving away
    static bool Adjust(int d) {
        if (sel == null || !sel.Classes.Contains("padbar")) return false;
        sel.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = d > 0 ? Key.Right : Key.Left, Source = sel });
        return true;
    }
    static void SetCursor(bool on) {
        cursor = on; cursorDot.IsVisible = on;
        if (on) { hl = false; ShowHL(); if (pos == default) pos = new Point(W.Bounds.Width / 2, W.Bounds.Height / 2); Place(); }
        if (!on && aDown) { Up(pos); aDown = false; cursorDot.Opacity = 1; }
    }
    static void Place() { Canvas.SetLeft(cursorDot, pos.X - 9); Canvas.SetTop(cursorDot, pos.Y - 9); }
    static void Back() {
        if (Menu.OpenChild != null) { Menu.Close(); return; }
        if (Settings.IsOpen) { Settings.Close(); sel = null; ShowHL(); return; }
        if (Games.Back() || ScriptHub.Back()) { sel = null; ShowHL(); return; }
        var top = NavRoot();
        if (top != W.AppGrid) { top.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = top }); return; }
        W.FocusManager?.ClearFocus();
    }
    static ScrollViewer? ScrollerAt(Control? c) {
        for (var v = c as Visual; v != null; v = v.GetVisualParent()) if (v is ScrollViewer sv && sv.Extent.Height > sv.Viewport.Height + 1) return sv;
        return NavRoot().GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 1).OrderByDescending(s => s.Bounds.Width * s.Bounds.Height).FirstOrDefault();
    }

    static void Loop() {
        var now = DateTime.UtcNow; double dt = Math.Min(.05, (now - last).TotalSeconds); last = now;
        var gp = Gamepad.Poll();
        if (gp == null) { Name = ""; return; }
        Name = gp.Name;
        var b = gp.Buttons;
        var was = prev; prev = (bool[])b.Clone();
        bool Pressed(int i) => b[i] && !was[i];
        bool Released(int i) => !b[i] && was[i];
        // only while this window is in front, so playing Roblox with the controller doesn't click things here
        if (!W.IsActive && !Program.Testing) return;

        if (capture != null) {
            foreach (var i in ignore.ToList()) if (!b[i]) ignore.Remove(i);
            for (int i = 0; i < b.Length; i++) {
                if (!Pressed(i) || ignore.Contains(i)) continue;
                int held = Enumerable.Range(0, b.Length).FirstOrDefault(j => j != i && b[j] && was[j] && !ignore.Contains(j), -1);
                if (held >= 0) { Finish(Gamepad.Keys[held] + "+" + Gamepad.Keys[i]); return; }
                pendingBtn = i;
            }
            if (pendingBtn is int p && Released(p)) Finish(Gamepad.Keys[p]);
            return;
        }
        foreach (var i in swallow.ToList()) if (!b[i] && !was[i]) swallow.Remove(i);
        bool Act(int i) => !swallow.Contains(i);
        var (mode, speed) = Opts();

        // LB + RB together: cursor on / off (cursor mode); LB / RB alone: previous / next tab
        if (b[4] && b[5] && (Pressed(4) || Pressed(5))) { combo = true; if (mode == "cursor") SetCursor(!cursor); }
        if (Released(4) && !combo && Act(4)) { W.CycleTab(-1); sel = null; ShowHL(); }
        if (Released(5) && !combo && Act(5)) { W.CycleTab(1); sel = null; ShowHL(); }
        if (!b[4] && !b[5]) combo = false;
        if (Pressed(9) && Act(9)) { if (Settings.IsOpen) Settings.Close(); else Settings.Open(); sel = null; ShowHL(); }
        if (Pressed(1) && Act(1)) Back();

        float Ax(int i) => Math.Abs(gp.Axes[i]) < .15f ? 0 : gp.Axes[i];
        if (cursor) {
            float lx = Ax(0), ly = Ax(1);
            if (lx != 0 || ly != 0) {
                double mag = Math.Min(1, Math.Sqrt(lx * lx + ly * ly)), sp = 1100 * speed * mag * mag * dt / (mag == 0 ? 1 : mag);
                pos = new Point(Math.Clamp(pos.X + lx * sp, 0, W.Bounds.Width - 1), Math.Clamp(pos.Y + ly * sp, 0, W.Bounds.Height - 1)); Place();
                Drag(pos, aDown);
            }
            if (Pressed(0) && Act(0)) { aDown = true; Down(pos); cursorDot.Opacity = .6; }
            if (Released(0) && aDown) { aDown = false; cursorDot.Opacity = 1; Up(pos); }
        } else if (Pressed(0) && Act(0) && hl && sel != null) Click(sel);

        // D-pad (and the left stick in square mode) moves the highlight; held = repeat
        bool stick = !cursor && mode == "square";
        foreach (var (i, dx, dy, st) in new[] { (12, 0, -1, Ax(1) < -.6), (13, 0, 1, Ax(1) > .6), (14, -1, 0, Ax(0) < -.6), (15, 1, 0, Ax(0) > .6) }) {
            bool down = b[i] || (stick && st);
            var s = dirs.TryGetValue(i, out var x) ? x : (default, default, false);
            if (down && !s.was) { s.at = s.rep = now; Step(dx, dy); }
            else if (down && (now - s.at).TotalMilliseconds > 350 && (now - s.rep).TotalMilliseconds > 110) { s.rep = now; Step(dx, dy); }
            s.was = down; dirs[i] = s;
        }
        void Step(int dx, int dy) { if (cursor) SetCursor(false); if (dx != 0 && hl && Adjust(dx)) return; Move(dx, dy); }

        // right stick scrolls
        float ry = Ax(3);
        if (ry != 0) {
            Control? at = cursor ? W.InputHitTest(pos) as Control : hl ? sel : null;
            if (ScrollerAt(at) is { } sv) sv.Offset = new Vector(sv.Offset.X, Math.Clamp(sv.Offset.Y + ry * 900 * dt, 0, Math.Max(0, sv.Extent.Height - sv.Viewport.Height)));
        }
        if (hl) ShowHL();
    }
    static void Finish(string? name) {
        var f = capture; capture = null; pendingBtn = null;
        for (int i = 0; i < prev.Length; i++) if (prev[i]) swallow.Add(i); // don't act on the buttons used for the bind
        f?.Invoke(name);
    }
}
