using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;
namespace Rhyolite.UI;

/// Space: deep space, as a camera would see it. The camera turns slowly round the whole sky (all the way in about
/// 12 minutes), bobbing a little and leaning towards the mouse: TON 618, far-off planets, a spiral galaxy, nebulae,
/// the Milky Way, and thousands of sharp stars. The sky is painted once by SpaceBake (kept on disk) and drawn by
/// SpacePano; until it's ready (a few seconds the first time) it's black with the stars.
sealed class SpaceView : Control {
    readonly Window win; readonly DispatcherTimer timer;
    DateTime last = DateTime.UtcNow; double t; float mouseX, mouseY;
    // the camera (radians): it starts just short of TON 618, so it turns into view
    float skyYaw = -.32f, lookYaw = -.32f, lookPitch;
    float fade; // the painted sky coming in once it's ready

    public SpaceView(Window w) {
        win = w; IsHitTestVisible = false; ClipToBounds = true;
        SpacePano.CacheDir = Rhyolite.Core.Paths.File("space-sky");
        SpacePano.Start();
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        AttachedToVisualTree += (_, _) => { timer.Start(); win.PointerMoved += Moved; };
        DetachedFromVisualTree += (_, _) => { timer.Stop(); win.PointerMoved -= Moved; };
    }
    void Moved(object? s, Avalonia.Input.PointerEventArgs e) {
        var p = e.GetPosition(win); double w = Math.Max(1, win.Bounds.Width), h = Math.Max(1, win.Bounds.Height);
        mouseX = (float)(p.X / w * 2 - 1); mouseY = (float)(p.Y / h * 2 - 1);
    }

    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        using var _perf = Rhyolite.Core.Perf.Of("ui: space effect");
        timer.Interval = Fx.Frame(win, 16);
        if (win.WindowState == WindowState.Minimized || !win.IsVisible) return;
        var now = DateTime.UtcNow; float dt = (float)Math.Min(.06, (now - last).TotalSeconds); last = now; t += dt;
        skyYaw += dt * .0085f;
        if (skyYaw > MathF.PI * 2) { skyYaw -= MathF.PI * 2; lookYaw -= MathF.PI * 2; } // (all the way round: same view, numbers kept small)
        float wantYaw = skyYaw + mouseX * .06f, wantPitch = .03f * (float)Math.Sin(t * .021) - mouseY * .04f;
        lookYaw += (wantYaw - lookYaw) * Math.Min(1, dt * 1.2f); lookPitch += (wantPitch - lookPitch) * Math.Min(1, dt * 1.2f);
        if (SpacePano.Ready != null && fade < 1) fade = Math.Min(1, fade + dt / 2.5f);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc) {
        double W = Bounds.Width, H = Bounds.Height; if (W < 2 || H < 2) return;
        float roll = (float)(.012 * Math.Sin(t * .019));
        dc.Custom(new SpaceOp(new Rect(0, 0, W, H), lookYaw, lookPitch, roll, fade));
    }
}

sealed class SpaceOp : ICustomDrawOperation {
    readonly float yaw, pitch, roll, fade;
    public SpaceOp(Rect b, float yaw, float pitch, float roll, float fade) { Bounds = b; this.yaw = yaw; this.pitch = pitch; this.roll = roll; this.fade = fade; }
    public Rect Bounds { get; }
    public bool HitTest(Point p) => false;
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() { }
    public void Render(ImmediateDrawingContext context) {
        if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature leaseF) return;
        using var lease = leaseF.Lease();
        var c = lease.SkCanvas;
        float W = (float)Bounds.Width, H = (float)Bounds.Height;
        c.Save();
        c.ClipRect(new SKRect(0, 0, W, H));
        try { SpacePano.Draw(c, W, H, yaw, pitch, roll, fade); } catch { }
        c.Restore();
    }
}
