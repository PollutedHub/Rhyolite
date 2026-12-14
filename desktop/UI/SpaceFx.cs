using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
namespace Rhyolite.UI;

/// Space: flying through deep space, slowly. Stars slide past; far ahead a planet appears, grows as you get closer and
/// passes by your side (a ringed giant, a blue world with clouds and city lights on its night side, an ice giant, a
/// lava world, a desert world, a violet giant, some with a moon), then the next. Behind it all the far sky turns
/// slowly: TON 618, a spiral galaxy, bright nebulae, the Milky Way. The camera leans a little towards the mouse.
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
        win = w; IsHitTestVisible = false; ClipToBounds = true;
        SpacePano.CacheDir = Rhyolite.Core.Paths.File("space-sky");
        SpacePano.Start();
        for (int i = 0; i < near.Length; i++) near[i] = NewStar((float)(2 + rnd.NextDouble() * 148));
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        AttachedToVisualTree += (_, _) => { timer.Start(); win.PointerMoved += Moved; StartDrawing(); };
        DetachedFromVisualTree += (_, _) => { timer.Stop(); win.PointerMoved -= Moved; drawing?.Cancel(); drawing = null; };
    }
    void Moved(object? s, Avalonia.Input.PointerEventArgs e) {
        var p = e.GetPosition(win); double w = Math.Max(1, win.Bounds.Width), h = Math.Max(1, win.Bounds.Height);
        mouseX = (float)(p.X / w * 2 - 1); mouseY = (float)(p.Y / h * 2 - 1);
    }
    SpacePano.NearStar NewStar(float z) {
        double m = rnd.NextDouble();
        return new SpacePano.NearStar {
            X = (float)(rnd.NextDouble() * 150 - 75), Y = (float)(rnd.NextDouble() * 100 - 50), Z = z,
            Mag = (float)(.25 + .75 * Math.Pow(m, 3)), C = (byte)rnd.Next(5),
        };
    }
    /// the next planet, far ahead and off to one side (so it passes you), sometimes with a moon
    void NewWorld(float z) {
        int count = SpaceBake.Worlds.Length - 1; // (the last is the moon)
        if (nextInOrder >= order.Count) { order.Clear(); order.AddRange(Enumerable.Range(0, count).OrderBy(_ => rnd.Next())); nextInOrder = 0; }
        int w = order[nextInOrder++];
        float R = SpaceBake.Worlds[w].Radius, side = rnd.Next(2) == 0 ? -1 : 1;
        float x = side * R * (2.2f + (float)rnd.NextDouble() * 1.6f), y = (float)(rnd.NextDouble() - .5) * R * 1.6f;
        worlds.Add(new SpacePano.NearWorld { World = w, X = x, Y = y, Z = z, R = R });
        if (SpaceBake.Worlds[w].RingOut == 0 && rnd.NextDouble() < .5) {
            var moon = SpaceBake.Worlds.Length - 1;
            worlds.Add(new SpacePano.NearWorld { World = moon, X = x - side * R * 2.6f, Y = y + R * (float)(rnd.NextDouble() - .3), Z = z + R * 3, R = SpaceBake.Worlds[moon].Radius });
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
        // flying: everything near comes towards you
        float aspect = (float)Math.Max(.5, Bounds.Width / Math.Max(1, Bounds.Height));
        for (int i = 0; i < near.Length; i++) {
            ref var s = ref near[i];
            s.Z -= Speed * dt;
            // gone past, or off the side of the view: a new one far ahead
            if (s.Z < 1 || MathF.Abs(s.X / s.Z) > SpacePano.Fov * aspect * 1.1f || MathF.Abs(s.Y / s.Z) > SpacePano.Fov * 1.1f) s = NewStar(150 + (float)rnd.NextDouble() * 20);
        }
        for (int i = worlds.Count - 1; i >= 0; i--) {
            var w = worlds[i]; w.Z -= Speed * dt; worlds[i] = w;
            float reach = w.R * SpaceBake.SpriteExtent(w.World);
            bool off = w.Z < 2 || (MathF.Abs(w.X) - reach) / w.Z > SpacePano.Fov * 2 * aspect * .55f || (MathF.Abs(w.Y) - reach) / w.Z > SpacePano.Fov * 2 * .55f;
            if (off) { worlds.RemoveAt(i); if (worlds.Count == 0) nextWorld = t + 5 + rnd.NextDouble() * 9; }
        }
        // the first planet is already on its way; after that, a new one a few seconds after the last has passed
        if (worlds.Count == 0 && t >= nextWorld) NewWorld(t < 1 ? 260 : 420);
        if (SpacePano.Ready != null && fade < 1) fade = Math.Min(1, fade + dt / 2.5f);
        // hand this moment to the drawing thread
        double W = Bounds.Width, H = Bounds.Height; if (W < 2 || H < 2) return;
        double k = (win.RenderScaling > 0 ? win.RenderScaling : 1);
        // the picture: the window's real pixels, but no more than about 1920 x 1080 worth (bigger is softened a little)
        double px = W * k * H * k, cap = 1920.0 * 1080 * 1.1; if (px > cap) k *= Math.Sqrt(cap / px);
        float roll = (float)(.012 * Math.Sin(t * .019));
        float kk = (float)H / (2 * SpacePano.Fov);
        var shift = new SKPoint(-(lookYaw - skyYaw) * kk, (lookPitch - bob) * kk);   // the near things turn with the camera's lean too
        lock (mu) {
            next = new Moment((float)W, (float)H, Math.Max(1, (int)(W * k)), Math.Max(1, (int)(H * k)), lookYaw, lookPitch, roll, fade, (SpacePano.NearStar[])near.Clone(), worlds.ToArray(), shift);
        }
        wake.Set();
    }

    /* ---------- drawing, on its own thread ---------- */
    sealed record Moment(float W, float H, int Pw, int Ph, float Yaw, float Pitch, float Roll, float Fade, SpacePano.NearStar[] Near, SpacePano.NearWorld[] Worlds, SKPoint Shift);
    readonly object mu = new(); Moment? next;
    readonly AutoResetEvent wake = new(false);
    CancellationTokenSource? drawing;
    // three pictures in turn: one being shown, one waiting, one being drawn (never drawn into while it's shown)
    readonly WriteableBitmap?[] pics = new WriteableBitmap?[3]; int picNext;
    WriteableBitmap? shown;
    double drawMs = 16;
    void StartDrawing() {
        if (drawing != null) return;
        var cts = drawing = new CancellationTokenSource(); var ct = cts.Token;
        var th = new Thread(() => {
            while (!ct.IsCancellationRequested) {
                wake.WaitOne(500);
                Moment? m; lock (mu) { m = next; next = null; }
                if (m == null || ct.IsCancellationRequested) continue;
                try {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var pic = pics[picNext];
                    if (pic == null || pic.PixelSize.Width != m.Pw || pic.PixelSize.Height != m.Ph) {
                        pic = pics[picNext] = new WriteableBitmap(new PixelSize(m.Pw, m.Ph), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                    }
                    using (var fb = pic.Lock()) {
                        var info = new SKImageInfo(fb.Size.Width, fb.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                        using var surf = SKSurface.Create(info, fb.Address, fb.RowBytes);
                        if (surf != null) {
                            var c = surf.Canvas;
                            c.Scale(fb.Size.Width / m.W, fb.Size.Height / m.H);
                            SpacePano.Draw(c, m.W, m.H, m.Yaw, m.Pitch, m.Roll, m.Fade, m.Near, m.Worlds, m.Shift);
                            c.Flush();
                        }
                    }
                    picNext = (picNext + 1) % pics.Length;
                    drawMs = drawMs * .9 + sw.Elapsed.TotalMilliseconds * .1;
                    Dispatcher.UIThread.Post(() => { if (!ct.IsCancellationRequested) { shown = pic; InvalidateVisual(); } }, DispatcherPriority.Render);
                } catch (Exception e) {
                    try { Rhyolite.Program.LogCrash(3, "space drawing", e); } catch { }
                    Thread.Sleep(1000);
                }
            }
        }) { IsBackground = true, Name = "space theme", Priority = ThreadPriority.BelowNormal };
        th.Start();
    }

    public override void Render(DrawingContext dc) {
        var p = shown;
        if (p == null) { dc.FillRectangle(Brushes.Black, new Rect(Bounds.Size)); return; }
        dc.DrawImage(p, new Rect(p.Size), new Rect(Bounds.Size));
    }
}


