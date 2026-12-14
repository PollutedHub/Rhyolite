using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
namespace Rhyolite.UI;

/// Space: flying through deep space, slowly. Stars slide past; far ahead a speck appears, grows into a planet as you get
/// closer (ringed ones with their rings full of rocks going round) and passes by your side (a ringed giant, a blue world with clouds and city lights on its night side, an ice giant, a
/// lava world, a desert world, a violet giant, some with a moon), then the next. Behind it all the far sky turns
/// slowly: TON 618 and other black holes bending the light behind them, a spiral galaxy, bright nebulae, the Milky Way. The camera leans a little towards the mouse.
/// The pictures are painted once by SpaceBake (kept on disk) and drawn by SpacePano; until they're ready (a few seconds
/// the first time) it's black with the stars.
/// Each frame is drawn by the CPU on a thread of its own into a plain picture, which the window then just shows: drawn
/// with the graphics card (Skia on the GPU) it crashed Rhyolite outright on some PCs (inside Skia, no error to catch).
sealed class SpaceView : Control {
    readonly Window win; readonly DispatcherTimer timer;
    readonly Random rnd = new();
    DateTime last = DateTime.UtcNow; double t; float mouseX, mouseY;
    // the far sky's camera (radians): it starts just short of TON 618, so it turns into view
    float skyYaw = -.32f, lookYaw = -.32f, lookPitch, bob;
    float fade; // the painted sky coming in once it's ready
    const float Speed = 4;        // how fast you fly (the near stars and planets come at you this fast)
    readonly SpacePano.NearStar[] near = new SpacePano.NearStar[1800];
    readonly List<SpacePano.NearWorld> worlds = new();
    readonly List<int> order = new(); int nextInOrder; double nextWorld = 0;

    public SpaceView(Window w) {
        win = w; IsHitTestVisible = false; ClipToBounds = true; Current = this;
        SpacePano.CacheDir = Rhyolite.Core.Paths.File("space-sky");
        SpacePano.Start();
        for (int i = 0; i < near.Length; i++) near[i] = NewStar((float)(2 + rnd.NextDouble() * 148));
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        AttachedToVisualTree += (_, _) => { timer.Start(); win.PointerMoved += Moved; win.AddHandler(PointerPressedEvent, Pressed, Avalonia.Interactivity.RoutingStrategies.Bubble); StartDrawing(); };
        DetachedFromVisualTree += (_, _) => { timer.Stop(); win.PointerMoved -= Moved; win.RemoveHandler(PointerPressedEvent, Pressed); drawing?.Cancel(); drawing = null; };
    }
    void Moved(object? s, Avalonia.Input.PointerEventArgs e) {
        var p = e.GetPosition(win); double w = Math.Max(1, win.Bounds.Width), h = Math.Max(1, win.Bounds.Height);
        mouseX = (float)(p.X / w * 2 - 1); mouseY = (float)(p.Y / h * 2 - 1);
        var here = e.GetPosition(this); pointer = here;
        hoverId = Under(here);
    }

    /* ---------- visiting a planet: click one and you fly to it ---------- */
    int nextId = 1, hoverId, visitId, leaveId; float speedMul = 1; Point pointer;
    readonly Dictionary<int, float> hoverA = new();
    /// where a planet is on screen (this control's coordinates) and its radius there
    (float x, float y, float r) OnScreen(SpacePano.NearWorld w) {
        float W = (float)Bounds.Width, H = (float)Bounds.Height, K = H / (2 * SpacePano.Fov);
        float cx = W / 2 - (lookYaw - skyYaw) * K, cy = H / 2 + (lookPitch - bob) * K;
        return (cx + w.X / w.Z * K, cy - w.Y / w.Z * K, w.R / w.Z * K);
    }
    /// (tests) the Space view open now, and where its planets are on screen: "id x y radius" a line, the one visited marked
    internal static SpaceView? Current;
    internal string Where() => string.Join("\n", worlds.Select(w => { var (x, y, r) = OnScreen(w); return $"{w.Id} {x:F0} {y:F0} {r:F0}{(w.Id == visitId ? " visiting" : "")}"; }));
    /// the planet under a point (the nearest if two overlap), or 0
    int Under(Point p) {
        int id = 0; float bestZ = float.MaxValue;
        foreach (var w in worlds) {
            var (x, y, r) = OnScreen(w);
            if (r < 4) continue;   // a speck: too small to aim at
            float dx = (float)p.X - x, dy = (float)p.Y - y;
            if (dx * dx + dy * dy < r * r * 1.1f && w.Z < bestZ) { bestZ = w.Z; id = w.Id; }
        }
        return id;
    }
    /// a click the window didn't use: on a planet, fly to it (or, on the one you're at, fly on)
    void Pressed(object? s, Avalonia.Input.PointerPressedEventArgs e) {
        if (e.Handled || Fx.Paused || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        int id = Under(e.GetPosition(this));
        if (id == 0) return;
        if (id == visitId) { leaveId = visitId; visitId = 0; }
        else { if (visitId != 0) leaveId = visitId; visitId = id; }
        e.Handled = true;
    }
    SpacePano.NearStar NewStar(float z) {
        double m = rnd.NextDouble();
        return new SpacePano.NearStar {
            X = (float)(rnd.NextDouble() * 150 - 75), Y = (float)(rnd.NextDouble() * 100 - 50), Z = z,
            Mag = (float)(.25 + .75 * Math.Pow(m, 3)), C = (byte)rnd.Next(5),
        };
    }
    /// the next planet (one that's painted), far ahead and off to one side (so it passes you), sometimes with a moon.
    /// near: how far off, in its own radii (a speck at about 1900)
    void NewWorld(float near) {
        int count = SpaceBake.Worlds.Length - 1; // (the last is the moon)
        if (nextInOrder >= order.Count) { order.Clear(); order.AddRange(Enumerable.Range(0, count).OrderBy(_ => rnd.Next())); nextInOrder = 0; }
        int w = order[nextInOrder];
        if (!SpacePano.WorldReady(w)) { w = Enumerable.Range(0, count).FirstOrDefault(SpacePano.WorldReady, -1); if (w < 0) return; }
        else nextInOrder++;
        float R = SpaceBake.Worlds[w].Radius, side = rnd.Next(2) == 0 ? -1 : 1, z = R * near;
        float x = side * R * (2.2f + (float)rnd.NextDouble() * 1.6f), y = (float)(rnd.NextDouble() - .5) * R * 1.6f;
        worlds.Add(new SpacePano.NearWorld { World = w, X = x, Y = y, Z = z, R = R, Id = nextId++ });
        if (SpaceBake.Worlds[w].RingOut == 0 && rnd.NextDouble() < .5 && SpacePano.WorldReady(SpaceBake.Worlds.Length - 1)) {
            var moon = SpaceBake.Worlds.Length - 1;
            worlds.Add(new SpacePano.NearWorld { World = moon, X = x - side * R * 2.6f, Y = y + R * (float)(rnd.NextDouble() - .3), Z = z + R * 3, R = SpaceBake.Worlds[moon].Radius, Id = nextId++ });
        }
    }

    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        using var _perf = Rhyolite.Core.Perf.Of("ui: space effect");
        // (never asks for frames faster than they can be drawn)
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(Fx.Frame(win, 16).TotalMilliseconds, drawMs * 1.2));
        if (win.WindowState == WindowState.Minimized || !win.IsVisible) return;
        var now = DateTime.UtcNow; float dt = (float)Math.Min(.06, (now - last).TotalSeconds); last = now; t += dt;
        // the far sky turns slowly (all the way round in about 12 minutes)
        skyYaw += dt * .0085f;
        if (skyYaw > MathF.PI * 2) { skyYaw -= MathF.PI * 2; lookYaw -= MathF.PI * 2; } // (all the way round: same view, numbers kept small)
        bob = .03f * (float)Math.Sin(t * .021);
        float wantYaw = skyYaw + mouseX * .06f, wantPitch = bob - mouseY * .04f;
        lookYaw += (wantYaw - lookYaw) * Math.Min(1, dt * 1.2f); lookPitch += (wantPitch - lookPitch) * Math.Min(1, dt * 1.2f);
        // flying: everything near comes towards you. Rushing to a planet (or away from one) the stars streak past;
        // at one, they barely drift
        var visiting = worlds.FirstOrDefault(x => x.Id == visitId);
        float wantMul = leaveId != 0 ? 9 : visitId == 0 ? 1 : visiting.Z > visiting.R * 2.6f ? 9 : .15f;
        speedMul += (wantMul - speedMul) * Math.Min(1, dt * 2.5f);
        float aspect = (float)Math.Max(.5, Bounds.Width / Math.Max(1, Bounds.Height));
        for (int i = 0; i < near.Length; i++) {
            ref var s = ref near[i];
            s.Z -= Speed * speedMul * dt;
            // gone past, or off the side of the view: a new one far ahead
            if (s.Z < 1 || MathF.Abs(s.X / s.Z) > SpacePano.Fov * aspect * 1.1f || MathF.Abs(s.Y / s.Z) > SpacePano.Fov * 1.1f) s = NewStar(150 + (float)rnd.NextDouble() * 20);
        }
        for (int i = worlds.Count - 1; i >= 0; i--) {
            var w = worlds[i];
            if (w.Id == visitId) {
                // flying to it: fast, then easing in over its horizon, looking down on it (it fills the bottom of the view)
                float e1 = 1 - MathF.Exp(-dt * 1.6f), e2 = 1 - MathF.Exp(-dt * 1.1f);
                w.X += (0 - w.X) * e1; w.Y += (-w.R * .92f - w.Y) * e1; w.Z += (w.R * 1.85f - w.Z) * e2;
            } else if (w.Id == leaveId) {
                // flying on: skimming over it, it drops away below and to one side
                w.Z -= w.Z * .2f * dt; w.X += (w.X >= 0 ? 1 : -1) * w.R * .25f * dt; w.Y -= w.R * .35f * dt;
            } else {
                // far off they close in fast (a speck grows slowly however fast it comes), slowing as they near
                w.Z -= (Speed * (visitId != 0 ? .15f : 1) + w.Z * .055f * (visitId != 0 ? .1f : 1)) * dt;
            }
            worlds[i] = w;
            hoverA[w.Id] = Math.Clamp((hoverA.TryGetValue(w.Id, out var ha) ? ha : 0) + (w.Id == hoverId ? dt * 4 : -dt * 3), 0, 1);
            float reach = w.R * SpaceBake.SpriteExtent(w.World);
            bool off = w.Z < 2 || (MathF.Abs(w.X) - reach) / w.Z > SpacePano.Fov * 2 * aspect * .55f || (MathF.Abs(w.Y) - reach) / w.Z > SpacePano.Fov * 2 * .55f;
            if (off && w.Id != visitId) { worlds.RemoveAt(i); hoverA.Remove(w.Id); if (w.Id == leaveId) leaveId = 0; if (worlds.Count == 0) nextWorld = t + 5 + rnd.NextDouble() * 9; }
        }
        if (visitId != 0 && worlds.All(x => x.Id != visitId)) visitId = 0;
        // the first planet is already on its way; after that, a new one a few seconds after the last has passed
        if (worlds.Count == 0 && t >= nextWorld && visitId == 0) { NewWorld(t < 1 ? 160 : 1900); if (worlds.Count == 0) nextWorld = t + 1; }
        if (SpacePano.Ready != null && fade < 1) fade = Math.Min(1, fade + dt / 2.5f);
        // hand this moment to the drawing thread
        double W = Bounds.Width, H = Bounds.Height; if (W < 2 || H < 2) return;
        double k = (win.RenderScaling > 0 ? win.RenderScaling : 1);
        // the picture: the window's real pixels, but no more than about 1920 x 1080 worth (bigger is softened a little)
        double px = W * k * H * k, cap = 1920.0 * 1080 * 1.1; if (px > cap) k *= Math.Sqrt(cap / px);
        lock (mu) {
            next = new Moment(Math.Max(1, (int)(W * k)), Math.Max(1, (int)(H * k)), lookYaw, lookPitch, lookYaw - skyYaw, lookPitch - bob, fade, (SpacePano.NearStar[])near.Clone(), worlds.Select(Labelled).ToArray(), (float)t, (float)k);
        }
        wake.Set();
    }

    /* ---------- drawing, on its own thread ---------- */
    // Each frame: the far sky (a picture painted every several seconds on another thread, a little bigger than the
    // view, re-aimed exactly for where the camera looks now), then the near stars and planets, then the corners
    // darkened. Lean: how far the camera leans from its path (the near things turn with it)
    sealed record Moment(int Pw, int Ph, float Yaw, float Pitch, float LeanYaw, float LeanPitch, float Fade, SpacePano.NearStar[] Near, SpacePano.NearWorld[] Worlds, float Time, float Scale);
    /// a planet with its label, while the mouse is over it
    SpacePano.NearWorld Labelled(SpacePano.NearWorld w) {
        if (hoverA.TryGetValue(w.Id, out var a) && a > 0) {
            w.Hover = a;
            var name = SpaceBake.Worlds[w.World].Name;
            w.Label = char.ToUpper(name[0]) + name[1..] + (w.Id == visitId ? "  ·  click to fly on" : "  ·  click to fly there");
            w.LabelX = (float)pointer.X; w.LabelY = (float)pointer.Y;   // next to the mouse (in this control's coordinates)
        }
        return w;
    }
    readonly object mu = new(); Moment? next;
    readonly AutoResetEvent wake = new(false);
    CancellationTokenSource? drawing;
    // three pictures in turn: one being shown, one waiting, one being drawn (never drawn into while it's shown)
    readonly WriteableBitmap?[] pics = new WriteableBitmap?[3]; int picNext;
    WriteableBitmap? shown;
    double drawMs = 8;
    sealed record Far(SKImage Img, SKBitmap Pixels, float Yaw, float Pitch, int Pw, int Ph, int Mx, int My, bool Sky);
    volatile Far? far, farBefore; volatile bool farBusy; float farIn = 1;
    const float FarMargin = .14f;   // how much bigger than the view the far picture is, each side

    void StartDrawing() {
        if (drawing != null) return;
        var cts = drawing = new CancellationTokenSource(); var ct = cts.Token;
        var th = new Thread(() => {
            var last = DateTime.UtcNow;
            while (!ct.IsCancellationRequested) {
                wake.WaitOne(500);
                Moment? m; lock (mu) { m = next; next = null; }
                if (m == null || ct.IsCancellationRequested) continue;
                try {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    float dt = (float)Math.Min(.1, (DateTime.UtcNow - last).TotalSeconds); last = DateTime.UtcNow;
                    var pic = pics[picNext];
                    if (pic == null || pic.PixelSize.Width != m.Pw || pic.PixelSize.Height != m.Ph)
                        pic = pics[picNext] = new WriteableBitmap(new PixelSize(m.Pw, m.Ph), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                    float k = SpacePano.KFor(m.Ph);
                    var f = far;
                    // a new far picture when there's none for this size, when the sky has just been painted, or when the
                    // view is getting near its edge (painted a little ahead, the way the sky turns)
                    bool sky = SpacePano.Ready != null;
                    if (!farBusy && (f == null || f.Pw != m.Pw || f.Ph != m.Ph || f.Sky != sky ||
                                     MathF.Abs(m.Yaw - f.Yaw) * k > f.Mx * .6f || MathF.Abs(m.Pitch - f.Pitch) * k > f.My * .6f)) {
                        farBusy = true;
                        float yaw = m.Yaw + (f != null && f.Pw == m.Pw ? f.Mx * .4f / k : 0), pitch = m.Pitch;
                        int pw = m.Pw, ph = m.Ph;
                        var first = f == null || f.Pw != m.Pw || f.Ph != m.Ph;
                        Task.Run(() => {
                            try {
                                int mx = (int)(pw * FarMargin), my = (int)(ph * FarMargin), w = pw + 2 * mx, h = ph + 2 * my;
                                var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
                                using (var c = new SKCanvas(bmp)) SpacePano.DrawFar(c, w, h, k, yaw, pitch);
                                bmp.SetImmutable();
                                var nf = new Far(SKImage.FromBitmap(bmp), bmp, yaw, pitch, pw, ph, mx, my, sky);
                                var old = far;
                                // the painted sky arriving: fade it in over the stars-only picture
                                if (old != null && sky && !old.Sky && !first) { farBefore = old; farIn = 0; }
                                far = nf;
                            } catch (Exception e) { try { Rhyolite.Program.LogCrash(3, "space far sky", e); } catch { } }
                            finally { farBusy = false; }
                        });
                    }
                    f = far;
                    using (var fb = pic.Lock()) {
                        // the frame is drawn in strips, one per core, all at once (each strip its own canvas over its own
                        // rows of the picture: they never touch the same pixels)
                        int strips = Math.Clamp(Environment.ProcessorCount - 1, 1, 8), sh = (fb.Size.Height + strips - 1) / strips;
                        var addr = fb.Address; int rowBytes = fb.RowBytes, fw = fb.Size.Width, fh = fb.Size.Height;
                        var fNow = f; var fbB = farBefore; float fIn = farIn;
                        Parallel.For(0, strips, i => {
                            int y0 = i * sh, hh = Math.Min(sh, fh - y0); if (hh <= 0) return;
                            var info = new SKImageInfo(fw, hh, SKColorType.Bgra8888, SKAlphaType.Premul);
                            using var surf = SKSurface.Create(info, addr + y0 * rowBytes, rowBytes);
                            if (surf == null) return;
                            var c = surf.Canvas;
                            c.Translate(0, -y0);
                            c.Clear(SKColors.Black);
                            if (fNow != null && fNow.Pw == m.Pw && fNow.Ph == m.Ph) {
                                using var fp = new SKPaint { FilterQuality = SKFilterQuality.Low };
                                if (fbB != null && fIn < 1 && fbB.Pw == m.Pw) { DrawFarPic(c, fbB, m, k, fp); fp.Color = new SKColor(255, 255, 255, (byte)(fIn * 255)); }
                                DrawFarPic(c, fNow, m, k, fp);
                            }
                            // the near things turn with the camera's lean (they're on the camera's path)
                            c.Save();
                            c.Translate(-m.LeanYaw * k, m.LeanPitch * k);
                            SpacePano.DrawNear(c, m.Pw, m.Ph, k, m.Near, m.Worlds, m.Fade, m.Time, m.Scale);
                            c.Restore();
                            SpacePano.DrawVignette(c, m.Pw, m.Ph);
                            c.Flush();
                        });
                        if (farIn < 1) { farIn = Math.Min(1, farIn + dt / 2.5f); if (farIn >= 1) farBefore = null; }
                    }
                    picNext = (picNext + 1) % pics.Length;
                    drawMs = drawMs * .9 + sw.Elapsed.TotalMilliseconds * .1;
                    Dispatcher.UIThread.Post(() => { if (!ct.IsCancellationRequested) { shown = pic; InvalidateVisual(); } }, DispatcherPriority.Render);
                } catch (Exception e) {
                    try { Rhyolite.Program.LogCrash(3, "space drawing", e); } catch { }
                    Thread.Sleep(1000);
                }
            }
        }) { IsBackground = true, Name = "space theme", Priority = ThreadPriority.AboveNormal };
        th.Start();
    }

    /// the far picture, re-aimed exactly: it was painted looking at (f.Yaw, f.Pitch); turning a camera is a perspective
    /// change of the picture (a homography), so every star lands where it would if painted now
    static void DrawFarPic(SKCanvas c, Far f, Moment m, float k, SKPaint p) {
        var fwR = SpaceBake.DirOf(f.Yaw, f.Pitch); var rtR = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(new(0, 1, 0), fwR)); var upR = System.Numerics.Vector3.Cross(fwR, rtR);
        var fw = SpaceBake.DirOf(m.Yaw, m.Pitch); var rt = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(new(0, 1, 0), fw)); var up = System.Numerics.Vector3.Cross(fw, rt);
        float cxR = f.Pw / 2f + f.Mx, cyR = f.Ph / 2f + f.My, cx = m.Pw / 2f, cy = m.Ph / 2f;
        // picture pixel (x, y, 1) -> direction: d = A (x, y, 1)
        var a0 = rtR / k; var a1 = -upR / k; var a2 = fwR - rtR * (cxR / k) + upR * (cyR / k);
        // direction -> screen (homogeneous): rows of B
        var b0 = rt * k + fw * cx; var b1 = -up * k + fw * cy; var b2 = fw;
        static float D(System.Numerics.Vector3 x, System.Numerics.Vector3 y) => System.Numerics.Vector3.Dot(x, y);
        var mat = new SKMatrix {
            ScaleX = D(b0, a0), SkewX = D(b0, a1), TransX = D(b0, a2),
            SkewY = D(b1, a0), ScaleY = D(b1, a1), TransY = D(b1, a2),
            Persp0 = D(b2, a0), Persp1 = D(b2, a1), Persp2 = D(b2, a2),
        };
        c.Save();
        c.Concat(ref mat);
        c.DrawImage(f.Img, 0, 0, p);
        c.Restore();
    }

    public override void Render(DrawingContext dc) {
        var p = shown;
        if (p == null) { dc.FillRectangle(Brushes.Black, new Rect(Bounds.Size)); return; }
        dc.DrawImage(p, new Rect(p.Size), new Rect(Bounds.Size));
    }
}


