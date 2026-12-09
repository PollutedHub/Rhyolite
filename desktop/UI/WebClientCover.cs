using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// The loading screen inside a WebClient's own window: Rhyolite draws its loading screen (LoadingView) off screen
/// at the window's size and puts each frame in a shared memory section, and the WebClient (WEBLOX_COVER=1) shows it
/// instead of a black window and its own joining card, until the game is playable. The WebClient decides when that
/// is (it knows when its frames flow) and says so in the section ("done").
/// Section (u32): 0 magic 'RCVR', 4 version, 8 active, 12 width, 16 height, 20 stride, 24 seq, 28 done; BGRA from 64.
public static class WebClientCover {
    const int Header = 64; const int MaxW = 3840, MaxH = 2160;
    const long Size = Header + (long)MaxW * MaxH * 4;
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Win32.Rect r);
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);

    sealed class Cover {
        public uint Pid; public MemoryMappedFile Map = null!; public MemoryMappedViewAccessor View = null!; public unsafe byte* Ptr;
        public LoadingView Ui = new(withSkip: false, cover: true); public Loading.State State = new();
        public RenderTargetBitmap? Rtb; public int W, H; public double Scale; public uint Seq; public DateTime Last = DateTime.UtcNow, Began = DateTime.UtcNow;
    }
    static readonly Dictionary<uint, Cover> covers = new();
    static DispatcherTimer? timer;

    /// for a WebClient just started with WEBLOX_COVER=1 (call on the UI thread, straight after starting it)
    public static unsafe void Start(uint pid, long place) {
        if (!OperatingSystem.IsWindows() || covers.ContainsKey(pid)) return;
        try {
            var map = MemoryMappedFile.CreateNew($"Local\\rhyoblox-cover-{pid}", Size, MemoryMappedFileAccess.ReadWrite);
            var view = map.CreateViewAccessor(0, Size, MemoryMappedFileAccess.ReadWrite);
            byte* p = null; view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            var c = new Cover { Pid = pid, Map = map, View = view, Ptr = p };
            c.State = new Loading.State { Pid = pid, Place = place, Since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), StepAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Begun = DateTime.UtcNow, Stage = "Starting the WebClient" };
            W32(p, 0, 0x52564352u); W32(p, 4, 1); W32(p, 8, 1);
            covers[pid] = c;
            timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Background, (_, _) => Tick());
            timer.Start();
        } catch (Exception e) { Loading.Note($"WebClient {pid}: loading screen in its window failed ({e.Message})"); }
    }

    static unsafe void W32(byte* p, int off, uint v) => *(uint*)(p + off) = v;
    static unsafe uint R32(byte* p, int off) => *(uint*)(p + off);

    static unsafe void Tick() {
        foreach (var c in covers.Values.ToList()) {
            try {
                var now = DateTime.UtcNow;
                var run = WebClient.Of(c.Pid);
                if (R32(c.Ptr, 28) == 1 || run == null || now - c.Began > TimeSpan.FromMinutes(4)) { End(c); continue; }
                // its progress, from the WebClient's own status
                switch (run.State) {
                    case "loading": if (c.State.Step < 1) c.State.To(1, "Joining the server"); break;
                    case "joined": case "in-game": if (c.State.Step < 2) c.State.To(2, "Loading the game"); break;
                }
                var hwnd = Win32.RobloxWindow(c.Pid);
                if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out var rc)) continue;
                int w = Math.Min(rc.R - rc.L, MaxW), h = Math.Min(rc.B - rc.T, MaxH);
                if (w < 64 || h < 64) continue;
                double scale = Math.Max(1, GetDpiForWindow(hwnd) / 96.0);
                if (c.Rtb == null || c.W != w || c.H != h || c.Scale != scale) {
                    c.Rtb?.Dispose();
                    c.Rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96 * scale, 96 * scale));
                    c.W = w; c.H = h; c.Scale = scale;
                }
                var size = new Avalonia.Size(w / scale, h / scale);
                double dt = Math.Min((now - c.Last).TotalSeconds, .2); c.Last = now;
                c.Ui.Measure(size); c.Ui.Arrange(new Rect(size)); // (sized first: the animation places things by its size)
                c.Ui.Step(c.State, dt);
                c.Ui.Opacity = 1; // (it ends by itself in the WebClient: no fade here)
                c.Rtb.Render(c.Ui);
                int stride = w * 4;
                c.Rtb.CopyPixels(new PixelRect(0, 0, w, h), (IntPtr)(c.Ptr + Header), stride * h, stride);
                W32(c.Ptr, 12, (uint)w); W32(c.Ptr, 16, (uint)h); W32(c.Ptr, 20, (uint)stride);
                W32(c.Ptr, 24, ++c.Seq);
            } catch (Exception e) { Loading.Note($"WebClient {c.Pid}: loading screen frame failed ({e.Message})"); End(c); }
        }
        if (covers.Count == 0) timer?.Stop();
    }

    static void End(Cover c) {
        covers.Remove(c.Pid);
        try { c.View.SafeMemoryMappedViewHandle.ReleasePointer(); } catch { }
        try { c.View.Dispose(); c.Map.Dispose(); } catch { }
        c.Rtb?.Dispose();
    }

    /// take it down now (the WebClient shows the game straight away)
    public static unsafe void Stop(uint pid) { if (covers.TryGetValue(pid, out var c)) { W32(c.Ptr, 8, 0); End(c); } }
}
