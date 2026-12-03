using System.Runtime.InteropServices;
using SkiaSharp;
namespace Rhyolite.Core;

/// A window's picture through Windows.Graphics.Capture (Windows 10 1903+): the window's own content even while
/// other windows (or the taskbar) are over it and it isn't focused, which copying the screen can't do and
/// PrintWindow can't do for a DirectX game like Roblox. Used for a Roblox that's covered; one that's in plain
/// sight is copied off the screen (no capture session, so no capture border). Raw COM: no extra packages.
/// Each capture keeps running a few seconds after the last picture asked of it, then it's closed.
public static unsafe class WinCapture {
    [StructLayout(LayoutKind.Sequential)] struct SizeInt32 { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct TexDesc { public uint W, H, Mips, Array, Format, SampleCount, SampleQuality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint nLevels, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr inspectable);
    [DllImport("combase.dll")] static extern int RoInitialize(int type);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);

    static Guid IID_ItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    static Guid IID_Item = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    static Guid IID_PoolStatics2 = new("589B103F-6BBC-5DF5-A991-02E28B3B66D5");
    static Guid IID_Session2 = new("2C39AE40-7D2E-5044-804E-8B6799D4CF9E");
    static Guid IID_Session3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
    static Guid IID_Closable = new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");
    static Guid IID_DxgiAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    static Guid IID_Tex2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    static Guid IID_DxgiDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    static Guid IID_Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");

    // a COM call through the object's vtable
    static void** V(IntPtr p) => *(void***)p;
    static int QI(IntPtr p, ref Guid iid, out IntPtr o) { fixed (Guid* g = &iid) fixed (IntPtr* r = &o) return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)V(p)[0])(p, g, r); }
    static void Rel(IntPtr p) { if (p != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)V(p)[2])(p); }

    sealed class Cap {
        public IntPtr Hwnd, Item, Pool, Session, Staging;
        public SizeInt32 Size; public uint SW, SH;
        public bool Has; public DateTime Used = DateTime.UtcNow;
    }
    static readonly object gate = new();
    static readonly Dictionary<IntPtr, Cap> caps = new();
    static IntPtr device, context, winrtDevice, itemInterop, poolStatics;
    static bool broken;

    /// false on Windows before 10 1903, or with no Direct3D 11
    public static bool Available { get { lock (gate) return Init(); } }

    static bool Init() {
        if (broken) return false;
        if (poolStatics != IntPtr.Zero) return true;
        try {
            RoInitialize(1);
            if (D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out device, out _, out context) < 0) { broken = true; return false; }
            // the capture uses the device from its own threads too
            if (QI(device, ref IID_Multithread, out var mt) >= 0) { ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)V(mt)[5])(mt, 1); Rel(mt); }
            if (QI(device, ref IID_DxgiDevice, out var dxgi) < 0) { broken = true; return false; }
            var hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out winrtDevice); Rel(dxgi);
            if (hr < 0) { broken = true; return false; }
            itemInterop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", ref IID_ItemInterop);
            poolStatics = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", ref IID_PoolStatics2);
            if (itemInterop == IntPtr.Zero || poolStatics == IntPtr.Zero) { broken = true; return false; }
            return true;
        } catch { broken = true; return false; }
    }
    static IntPtr Factory(string cls, ref Guid iid) {
        WindowsCreateString(cls, cls.Length, out var h);
        try { return RoGetActivationFactory(h, ref iid, out var f) < 0 ? IntPtr.Zero : f; } finally { WindowsDeleteString(h); }
    }

    static Cap? Start(IntPtr hwnd) {
        IntPtr item;
        fixed (Guid* g = &IID_Item)
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)V(itemInterop)[3])(itemInterop, hwnd, g, &item) < 0) return null;
        SizeInt32 size;
        ((delegate* unmanaged[Stdcall]<IntPtr, SizeInt32*, int>)V(item)[7])(item, &size);
        if (size.W < 8 || size.H < 8) { Rel(item); return null; }
        IntPtr pool;
        // CreateFreeThreaded(device, B8G8R8A8UIntNormalized, 2 buffers, size)
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, SizeInt32, IntPtr*, int>)V(poolStatics)[6])(poolStatics, winrtDevice, 87, 2, size, &pool) < 0) { Rel(item); return null; }
        IntPtr session;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)V(pool)[10])(pool, item, &session) < 0) { Close(pool); Rel(pool); Rel(item); return null; }
        // no mouse pointer in the picture, and no yellow border around the window where Windows allows that (11)
        if (QI(session, ref IID_Session2, out var s2) >= 0) { ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)V(s2)[7])(s2, 0); Rel(s2); }
        if (QI(session, ref IID_Session3, out var s3) >= 0) { ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)V(s3)[7])(s3, 0); Rel(s3); }
        if (((delegate* unmanaged[Stdcall]<IntPtr, int>)V(session)[6])(session) < 0) { Close(session); Rel(session); Close(pool); Rel(pool); Rel(item); return null; }
        return new Cap { Hwnd = hwnd, Item = item, Pool = pool, Session = session, Size = size };
    }

    static void Close(IntPtr p) {
        if (p == IntPtr.Zero || QI(p, ref IID_Closable, out var c) < 0) return;
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(c)[6])(c); Rel(c);
    }
    static void Stop(Cap c) {
        Close(c.Session); Rel(c.Session); Close(c.Pool); Rel(c.Pool); Rel(c.Item); Rel(c.Staging);
    }

    /// takes the newest frame (if one came) into the CPU-readable copy; false if there's never been one
    static bool Pull(Cap c) {
        IntPtr last = IntPtr.Zero;
        while (true) {
            IntPtr f;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(c.Pool)[7])(c.Pool, &f) < 0 || f == IntPtr.Zero) break;
            if (last != IntPtr.Zero) { Close(last); Rel(last); }
            last = f;
        }
        if (last == IntPtr.Zero) return c.Has;
        try {
            SizeInt32 content;
            ((delegate* unmanaged[Stdcall]<IntPtr, SizeInt32*, int>)V(last)[8])(last, &content);
            IntPtr surface;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(last)[6])(last, &surface) < 0) return c.Has;
            IntPtr tex = IntPtr.Zero;
            try {
                if (QI(surface, ref IID_DxgiAccess, out var acc) < 0) return c.Has;
                fixed (Guid* g = &IID_Tex2D) ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)V(acc)[3])(acc, g, &tex);
                Rel(acc);
                if (tex == IntPtr.Zero) return c.Has;
                TexDesc d;
                ((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, void>)V(tex)[10])(tex, &d);
                if (c.Staging == IntPtr.Zero || c.SW != d.W || c.SH != d.H) {
                    Rel(c.Staging); c.Staging = IntPtr.Zero;
                    var sd = new TexDesc { W = d.W, H = d.H, Mips = 1, Array = 1, Format = d.Format, SampleCount = 1, Usage = 3, Cpu = 0x20000 };
                    IntPtr st;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, IntPtr, IntPtr*, int>)V(device)[5])(device, &sd, IntPtr.Zero, &st) < 0) return false;
                    c.Staging = st; c.SW = d.W; c.SH = d.H;
                }
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)V(context)[47])(context, c.Staging, tex);
                c.Has = true;
            } finally { Rel(tex); Rel(surface); }
            // the window changed size: the pool follows it
            if (content.W > 0 && content.H > 0 && (content.W != c.Size.W || content.H != c.Size.H)) {
                c.Size = content;
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, SizeInt32, int>)V(c.Pool)[6])(c.Pool, winrtDevice, 87, 2, content);
            }
            return c.Has;
        } finally { Close(last); Rel(last); }
    }

    /// the window's client area (no title bar), scaled to at most maxW wide, as a JPEG; null if it can't
    /// hwnd: the top-level window (what's captured); client: the window whose client area is wanted (it or a child)
    public static ScreenMirror.Frame? Capture(IntPtr hwnd, IntPtr client, int maxW, int quality) {
        lock (gate) {
            if (!Init()) return null;
            RoInitialize(1);
            var now = DateTime.UtcNow;
            foreach (var old in caps.Values.Where(x => (now - x.Used).TotalSeconds > 4 && x.Hwnd != hwnd).ToList()) { Stop(old); caps.Remove(old.Hwnd); }
            if (!caps.TryGetValue(hwnd, out var c)) {
                c = Start(hwnd); if (c == null) return null;
                caps[hwnd] = c;
                // the first frame takes a moment
                for (int i = 0; i < 20 && !Pull(c); i++) Thread.Sleep(10);
            } else Pull(c);
            c.Used = now;
            if (!c.Has || c.Staging == IntPtr.Zero) return null;

            // the client area inside the captured window (it includes the title bar and borders)
            if (DwmGetWindowAttribute(hwnd, 9, out var win, sizeof(RECT)) != 0 || !GetClientRect(client, out var cr)) return null;
            var o = new POINT(); ClientToScreen(client, ref o);
            int cw = cr.R - cr.L, ch = cr.B - cr.T;
            int ox = Math.Clamp(o.X - win.L, 0, (int)c.SW - 1), oy = Math.Clamp(o.Y - win.T, 0, (int)c.SH - 1);
            cw = Math.Min(cw, Math.Min(c.Size.W, (int)c.SW) - ox); ch = Math.Min(ch, Math.Min(c.Size.H, (int)c.SH) - oy);
            if (cw < 8 || ch < 8) return null;

            Mapped m;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)V(context)[14])(context, c.Staging, 0, 1, 0, &m) < 0) return null;
            try {
                double k = Math.Min(1, maxW / (double)cw);
                int tw = Math.Max(1, (int)(cw * k)), th = Math.Max(1, (int)(ch * k));
                using var src = new SKBitmap();
                src.InstallPixels(new SKImageInfo(cw, ch, SKColorType.Bgra8888, SKAlphaType.Opaque), m.Data + oy * (int)m.RowPitch + ox * 4, (int)m.RowPitch);
                using var small = new SKBitmap(new SKImageInfo(tw, th, SKColorType.Bgra8888, SKAlphaType.Opaque));
                if (tw == cw && th == ch) src.CopyTo(small); else src.ScalePixels(small, SKFilterQuality.Low);
                using var img = SKImage.FromBitmap(small);
                using var data = img.Encode(SKEncodedImageFormat.Jpeg, quality);
                return new ScreenMirror.Frame(data.ToArray(), tw, th);
            } finally {
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)V(context)[15])(context, c.Staging, 0);
            }
        }
    }
}
