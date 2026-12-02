using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// The first controller plugged in, read the same way on every system and in the browser's "standard"
/// order (A B X Y LB RB LT RT Back Start LS RS D-Up D-Down D-Left D-Right; sticks: left x, y, right x, y,
/// with up negative). Windows: XInput (Xbox and compatible pads). Linux: /dev/input/js*. macOS: Apple's
/// GameController framework (Xbox, PlayStation, Switch Pro and MFi pads).
public static class Gamepad {
    public sealed class State {
        public string Name = "";
        public readonly bool[] Buttons = new bool[16];
        public readonly float[] Axes = new float[4];
    }
    public static readonly string[] Keys = ["ButtonA", "ButtonB", "ButtonX", "ButtonY", "ButtonL1", "ButtonR1", "ButtonL2", "ButtonR2", "ButtonSelect", "ButtonStart", "ButtonL3", "ButtonR3", "DPadUp", "DPadDown", "DPadLeft", "DPadRight"];
    public static readonly Dictionary<string, string> Show = new() { ["ButtonA"] = "A", ["ButtonB"] = "B", ["ButtonX"] = "X", ["ButtonY"] = "Y", ["ButtonL1"] = "LB", ["ButtonR1"] = "RB", ["ButtonL2"] = "LT", ["ButtonR2"] = "RT",
        ["ButtonSelect"] = "Back", ["ButtonStart"] = "Start", ["ButtonL3"] = "LS", ["ButtonR3"] = "RS", ["DPadUp"] = "D-Up", ["DPadDown"] = "D-Down", ["DPadLeft"] = "D-Left", ["DPadRight"] = "D-Right" };
    public static string ShowName(string? name) => string.IsNullOrEmpty(name) || name == "None" ? "None" : string.Join(" + ", name.Split('+').Select(p => Show.TryGetValue(p, out var s) ? s : p));

    /// the controller right now (null: none)
    public static State? Poll() {
        try {
            if (Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_PAD") is { Length: > 0 } fake) return Fake(fake);
            if (OperatingSystem.IsWindows()) return XInput();
            if (OperatingSystem.IsLinux()) return Js();
            if (OperatingSystem.IsMacOS()) return Mac();
        } catch { }
        return null;
    }

    /// tests: {"buttons":[indices held], "axes":[lx, ly, rx, ry]} in a file
    static State? Fake(string path) {
        var j = J.Parse(File.Exists(path) ? File.ReadAllText(path) : "{}"); if (j == null) return null;
        var o = new State { Name = "Test pad" };
        foreach (var b in j.Arr("buttons")) if (b?.GetValue<int>() is int i && i is >= 0 and < 16) o.Buttons[i] = true;
        var ax = j.Arr("axes"); for (int i = 0; i < 4 && i < ax.Count; i++) o.Axes[i] = (float)(ax[i]?.GetValue<double>() ?? 0);
        return o;
    }

    /* ---------- Windows: XInput ---------- */
    [StructLayout(LayoutKind.Sequential)] struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern int XGet14(int i, out XState s);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern int XGet91(int i, out XState s);
    static bool? x14;
    static DateTime xNextScan; static int xSlot = -1;
    static State? XInput() {
        int Get(int i, out XState s) {
            if (x14 != false) try { var r = XGet14(i, out s); x14 = true; return r; } catch (DllNotFoundException) { x14 = false; }
            return XGet91(i, out s);
        }
        // a slot that answered stays in use; empty slots are looked at again once a second (asking them is slow)
        if (xSlot < 0 && DateTime.UtcNow < xNextScan) return null;
        XState st = default; bool ok = false;
        if (xSlot >= 0) ok = Get(xSlot, out st) == 0;
        if (!ok) { xSlot = -1; for (int i = 0; i < 4 && !ok; i++) if (Get(i, out st) == 0) { xSlot = i; ok = true; } }
        if (!ok) { xNextScan = DateTime.UtcNow.AddSeconds(1); return null; }
        var o = new State { Name = "Xbox controller" };
        ushort b = st.Buttons;
        bool B(int bit) => (b & bit) != 0;
        bool[] map = [B(0x1000), B(0x2000), B(0x4000), B(0x8000), B(0x100), B(0x200), st.LT > 128, st.RT > 128, B(0x20), B(0x10), B(0x40), B(0x80), B(0x1), B(0x2), B(0x4), B(0x8)];
        map.CopyTo(o.Buttons, 0);
        o.Axes[0] = st.LX / 32767f; o.Axes[1] = -st.LY / 32767f; o.Axes[2] = st.RX / 32767f; o.Axes[3] = -st.RY / 32767f;
        return o;
    }

    /* ---------- Linux: the joystick device (/dev/input/js0), read in the background ---------- */
    static readonly State js = new(); static bool jsOpen; static Thread? jsThread;
    static State? Js() {
        if (jsThread == null) { jsThread = new Thread(JsLoop) { IsBackground = true, Name = "gamepad" }; jsThread.Start(); }
        lock (js) return jsOpen ? Copy(js) : null;
    }
    static State Copy(State s) { var o = new State { Name = s.Name }; s.Buttons.CopyTo(o.Buttons, 0); s.Axes.CopyTo(o.Axes, 0); return o; }
    static void JsLoop() {
        var raw = new float[8];
        while (true) {
            var dev = Enumerable.Range(0, 4).Select(i => $"/dev/input/js{i}").FirstOrDefault(File.Exists);
            if (dev == null) { Thread.Sleep(2000); continue; }
            try {
                using var f = new FileStream(dev, FileMode.Open, FileAccess.Read);
                string name = "Controller";
                try { name = File.ReadAllText($"/sys/class/input/{Path.GetFileName(dev)}/device/name").Trim(); } catch { }
                lock (js) { jsOpen = true; js.Name = name; Array.Clear(js.Buttons); Array.Clear(js.Axes); }
                Array.Clear(raw);
                var e = new byte[8];
                while (f.Read(e, 0, 8) == 8) {
                    short value = BitConverter.ToInt16(e, 4); int type = e[6] & 0x7f, n = e[7];
                    lock (js) {
                        if (type == 1) { // buttons (xpad layout): A B X Y LB RB Back Start Guide LS RS
                            int[] to = [0, 1, 2, 3, 4, 5, 8, 9, -1, 10, 11];
                            if (n < to.Length && to[n] >= 0) js.Buttons[to[n]] = value != 0;
                        } else if (type == 2 && n < raw.Length) { // axes: LX LY LT RX RY RT DPadX DPadY
                            raw[n] = value / 32767f;
                            js.Axes[0] = raw[0]; js.Axes[1] = raw[1]; js.Axes[2] = raw[3]; js.Axes[3] = raw[4];
                            js.Buttons[6] = raw[2] > 0; js.Buttons[7] = raw[5] > 0;
                            js.Buttons[12] = raw[7] < -.5; js.Buttons[13] = raw[7] > .5; js.Buttons[14] = raw[6] < -.5; js.Buttons[15] = raw[6] > .5;
                        }
                    }
                }
            } catch { }
            lock (js) jsOpen = false;
            Thread.Sleep(2000);
        }
    }

    /* ---------- macOS: GameController framework (through the Objective-C runtime) ---------- */
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr o, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr o, IntPtr sel, nuint a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern byte MsgBool(IntPtr o, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern float MsgFloat(IntPtr o, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern nuint MsgUInt(IntPtr o, IntPtr sel);
    static bool macLoaded; static IntPtr gcClass;
    static readonly Dictionary<string, IntPtr> sels = new();
    static IntPtr S(string n) { if (!sels.TryGetValue(n, out var s)) sels[n] = s = sel_registerName(n); return s; }
    static State? Mac() {
        if (!macLoaded) { macLoaded = true; NativeLibrary.Load("/System/Library/Frameworks/GameController.framework/GameController"); gcClass = objc_getClass("GCController"); }
        if (gcClass == IntPtr.Zero) return null;
        var list = Msg(gcClass, S("controllers"));
        if (list == IntPtr.Zero || MsgUInt(list, S("count")) == 0) return null;
        var c = Msg(list, S("objectAtIndex:"), 0);
        var pad = Msg(c, S("extendedGamepad"));
        if (pad == IntPtr.Zero) return null;
        var o = new State();
        var vendor = Msg(c, S("vendorName"));
        o.Name = vendor != IntPtr.Zero ? Marshal.PtrToStringUTF8(Msg(vendor, S("UTF8String"))) ?? "Controller" : "Controller";
        bool Pressed(IntPtr input) => input != IntPtr.Zero && MsgBool(input, S("isPressed")) != 0;
        bool Btn(string name) => Pressed(Msg(pad, S(name)));
        var dpad = Msg(pad, S("dpad"));
        bool[] map = [Btn("buttonA"), Btn("buttonB"), Btn("buttonX"), Btn("buttonY"), Btn("leftShoulder"), Btn("rightShoulder"), Btn("leftTrigger"), Btn("rightTrigger"),
            Btn("buttonOptions"), Btn("buttonMenu"), Btn("leftThumbstickButton"), Btn("rightThumbstickButton"),
            Pressed(Msg(dpad, S("up"))), Pressed(Msg(dpad, S("down"))), Pressed(Msg(dpad, S("left"))), Pressed(Msg(dpad, S("right")))];
        map.CopyTo(o.Buttons, 0);
        float Axis(string stick, string axis) { var st = Msg(pad, S(stick)); if (st == IntPtr.Zero) return 0; var a = Msg(st, S(axis)); return a == IntPtr.Zero ? 0 : MsgFloat(a, S("value")); }
        o.Axes[0] = Axis("leftThumbstick", "xAxis"); o.Axes[1] = -Axis("leftThumbstick", "yAxis");
        o.Axes[2] = Axis("rightThumbstick", "xAxis"); o.Axes[3] = -Axis("rightThumbstick", "yAxis");
        return o;
    }
}
