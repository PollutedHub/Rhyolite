using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
namespace Rhyolite.Core;

/// Synthesiser theme: the background bars move with whatever is playing on this computer (any app).
/// What goes to the speakers is read (loopback; nothing is recorded or stored) only while the theme is
/// on, and turned into 48 bar heights about 30 times a second.
/// Windows: WASAPI loopback. Linux: PulseAudio / PipeWire's monitor (parec or pw-record). macOS can't hear
/// other apps without an audio driver, so the bars just breathe there. RHYOLITELOADER_FAKE_AUDIO: a made-up beat.
public static class Audio {
    public const int Bands = 48;
    const int FftSize = 4096;
    static readonly object gate = new();
    static readonly float[] ring = new float[FftSize];
    static int pos, rate; static DateTime fresh;
    static int users; static CancellationTokenSource? stop;
    /// the newest bar heights (0-255, low notes to high) and when they were worked out
    public static byte[] Latest { get; private set; } = new byte[Bands];
    public static DateTime LatestAt { get; private set; }

    public static void Start() {
        lock (gate) {
            if (users++ > 0) return;
            stop = new CancellationTokenSource(); var tok = stop.Token;
            new Thread(() => CaptureLoop(tok)) { IsBackground = true, Name = "audio capture" }.Start();
            new Thread(() => { while (!tok.IsCancellationRequested) { Latest = BandsNow(); LatestAt = DateTime.UtcNow; Thread.Sleep(33); } }) { IsBackground = true, Name = "audio bands" }.Start();
        }
    }
    public static void Stop() {
        lock (gate) {
            if (users == 0 || --users > 0) return;
            stop?.Cancel(); stop = null; Latest = new byte[Bands];
        }
    }

    static void Push(ReadOnlySpan<float> samples, int r) {
        lock (ring) {
            foreach (var v in samples) { ring[pos] = v; pos = (pos + 1) % FftSize; }
            rate = r; if (samples.Length > 0) fresh = DateTime.UtcNow;
        }
    }

    static readonly double[] hann = Enumerable.Range(0, FftSize).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1))).ToArray();
    static void Fft(Complex[] a) {
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++) {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (int size = 2; size <= n; size <<= 1) {
            var w = Complex.Exp(new Complex(0, -2 * Math.PI / size));
            for (int start = 0; start < n; start += size) {
                var wk = Complex.One;
                for (int k = 0; k < size / 2; k++) {
                    var u = a[start + k]; var v = a[start + k + size / 2] * wk;
                    a[start + k] = u + v; a[start + k + size / 2] = u - v; wk *= w;
                }
            }
        }
    }
    /// bar heights 0-255, low notes to high (log spaced, 35 Hz - 16 kHz)
    static byte[] BandsNow() {
        var buf = new Complex[FftSize]; int r; bool quiet;
        lock (ring) {
            r = rate; quiet = (DateTime.UtcNow - fresh).TotalMilliseconds > 250;
            for (int i = 0; i < FftSize; i++) buf[i] = new Complex(ring[(pos + i) % FftSize] * hann[i], 0);
        }
        var o = new byte[Bands];
        if (r == 0 || quiet) return o;
        Fft(buf);
        double lo = Math.Log(35), hi = Math.Log(16000), binHz = (double)r / FftSize;
        for (int b = 0; b < Bands; b++) {
            double f0 = Math.Exp(lo + (hi - lo) * b / Bands), f1 = Math.Exp(lo + (hi - lo) * (b + 1) / Bands);
            int i0 = (int)(f0 / binHz), i1 = (int)(f1 / binHz); if (i1 <= i0) i1 = i0 + 1;
            double peak = 0;
            if (i1 - i0 <= 1) {
                // narrow band (low notes): read between the two nearest bins so neighbours differ
                double c = Math.Sqrt(f0 * f1) / binHz; int k = (int)c;
                if (k + 1 < FftSize / 2) { double fr = c - k; peak = buf[k].Magnitude * (1 - fr) + buf[k + 1].Magnitude * fr; }
            } else for (int i = i0; i < i1 && i < FftSize / 2; i++) peak = Math.Max(peak, buf[i].Magnitude);
            // to dB, with higher notes lifted a little (they're naturally quieter)
            double db = 20 * Math.Log10(peak / (FftSize / 4.0) + 1e-9) + 3 * Math.Log2(f0 / 100 + 1);
            o[b] = (byte)(Math.Clamp((db + 62) / 56, 0, 1) * 255);
        }
        return o;
    }

    // keeps the capture going (restarting it if the output device changes)
    static void CaptureLoop(CancellationToken stop) {
        while (!stop.IsCancellationRequested) {
            try {
                if (Environment.GetEnvironmentVariable("RHYOLITELOADER_FAKE_AUDIO") is { Length: > 0 }) Fake(stop);
                else if (OperatingSystem.IsWindows()) Wasapi(stop);
                else if (OperatingSystem.IsLinux()) Pulse(stop);
                else stop.WaitHandle.WaitOne();
            } catch (Exception e) { Loading.Note("synthesiser: " + e.Message); }
            stop.WaitHandle.WaitOne(2000);
        }
    }

    static void Fake(CancellationToken stop) {
        const int r = 48000; double t = 0; var buf = new float[r / 100];
        while (!stop.WaitHandle.WaitOne(10)) {
            for (int i = 0; i < buf.Length; i++) {
                double beat = Math.Exp(-(t % 0.5) * 9);
                buf[i] = (float)(0.6 * beat * Math.Sin(2 * Math.PI * 60 * t) + 0.15 * Math.Sin(2 * Math.PI * 440 * t) + 0.08 * Math.Sin(2 * Math.PI * 2500 * t) * (0.5 + 0.5 * Math.Sin(t)));
                t += 1.0 / r;
            }
            Push(buf, r);
        }
    }

    static string? Which(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Select(d => System.IO.Path.Combine(d, name)).FirstOrDefault(File.Exists);
    static void Pulse(CancellationToken stop) {
        const int r = 48000;
        ProcessStartInfo psi;
        if (Which("parec") is { } parec) psi = new ProcessStartInfo(parec, ["--device=@DEFAULT_MONITOR@", "--format=float32le", "--rate=48000", "--channels=1", "--latency-msec=20"]);
        else if (Which("pw-record") is { } pw) psi = new ProcessStartInfo(pw, ["-P", "{ stream.capture.sink=true }", "--format", "f32", "--rate", "48000", "--channels", "1", "-"]);
        else { stop.WaitHandle.WaitOne(); throw new Exception("no parec or pw-record to hear what's playing"); }
        psi.RedirectStandardOutput = true; psi.UseShellExecute = false;
        using var p = Process.Start(psi)!;
        using var reg = stop.Register(() => { try { p.Kill(); } catch { } });
        var s = p.StandardOutput.BaseStream; var bytes = new byte[4 * r / 100]; var samples = new float[r / 100];
        while (!stop.IsCancellationRequested) {
            int got = 0;
            while (got < bytes.Length) { int n = s.Read(bytes, got, bytes.Length - got); if (n <= 0) { if (stop.IsCancellationRequested) return; throw new Exception("the sound stopped"); } got += n; }
            for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToSingle(bytes, i * 4);
            Push(samples, r);
        }
    }

    /* ---------- Windows: WASAPI loopback on the default speakers / headphones ---------- */
    [DllImport("ole32")] static extern int CoInitializeEx(IntPtr r, uint mode);
    [DllImport("ole32")] static extern void CoUninitialize();
    [DllImport("ole32")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint ctx, ref Guid iid, out IntPtr ppv);
    [DllImport("ole32")] static extern void CoTaskMemFree(IntPtr p);
    static unsafe IntPtr Fn(IntPtr obj, int idx) => (*(IntPtr**)obj)[idx];
    static unsafe void Release(IntPtr obj) { if (obj != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Fn(obj, 2))(obj); }

    static unsafe void Wasapi(CancellationToken stop) {
        CoInitializeEx(IntPtr.Zero, 0); // multithreaded
        IntPtr en = IntPtr.Zero, device = IntPtr.Zero, client = IntPtr.Zero, capture = IntPtr.Zero, format = IntPtr.Zero; bool started = false;
        try {
            var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); var iidEnum = new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6");
            var iidClient = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"); var iidCapture = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, 0x17, ref iidEnum, out en);
            if (hr != 0 || en == IntPtr.Zero) throw new Exception($"no audio devices ({hr:x})");
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr*, int>)Fn(en, 4))(en, 0, 0, &device); // GetDefaultAudioEndpoint(eRender, eConsole)
            if (hr != 0 || device == IntPtr.Zero) throw new Exception($"no speakers / headphones ({hr:x})");
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, IntPtr, IntPtr*, int>)Fn(device, 3))(device, &iidClient, 0x17, IntPtr.Zero, &client); // Activate
            if (hr != 0 || client == IntPtr.Zero) throw new Exception($"couldn't open the audio device ({hr:x})");
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Fn(client, 8))(client, &format); // GetMixFormat
            if (hr != 0 || format == IntPtr.Zero) throw new Exception($"couldn't read the audio format ({hr:x})");
            byte* f = (byte*)format;
            ushort tag = *(ushort*)f; int channels = *(ushort*)(f + 2), r = (int)*(uint*)(f + 4), block = *(ushort*)(f + 12), bits = *(ushort*)(f + 14);
            bool isFloat = tag == 3;
            if (tag == 0xFFFE) isFloat = *(uint*)(f + 24) == 3; // WAVE_FORMAT_EXTENSIBLE: the sub format says float or whole numbers
            if (channels < 1 || block < 1 || (isFloat && bits != 32) || (!isFloat && bits is not (16 or 24 or 32))) throw new Exception($"unsupported audio format ({bits} bits)");
            // shared mode, loopback, 200 ms buffer
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, uint, long, long, IntPtr, IntPtr, int>)Fn(client, 3))(client, 0, 0x00020000, 2_000_000, 0, format, IntPtr.Zero);
            if (hr != 0) throw new Exception($"couldn't start reading the sound ({hr:x})");
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Fn(client, 14))(client, &iidCapture, &capture); // GetService
            if (hr != 0 || capture == IntPtr.Zero) throw new Exception($"couldn't read the sound ({hr:x})");
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(client, 10))(client); // Start
            if (hr != 0) throw new Exception($"couldn't start ({hr:x})");
            started = true;
            var mono = new float[8192];
            while (!stop.WaitHandle.WaitOne(10)) {
                while (true) {
                    uint packet;
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Fn(capture, 5))(capture, &packet); // GetNextPacketSize
                    if (hr != 0) throw new Exception($"audio device changed ({hr:x})");
                    if (packet == 0) break;
                    byte* data; uint frames, flags;
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, ulong*, ulong*, int>)Fn(capture, 3))(capture, &data, &frames, &flags, null, null); // GetBuffer
                    if (hr != 0) throw new Exception($"audio device changed ({hr:x})");
                    if (mono.Length < frames) mono = new float[frames];
                    for (int fr = 0; fr < frames; fr++) {
                        float sum = 0;
                        if ((flags & 2) == 0 && data != null) // not silent
                            for (int c = 0; c < channels; c++) {
                                byte* p = data + fr * block + c * bits / 8;
                                if (isFloat) { float v = *(float*)p; if (!float.IsNaN(v)) sum += v; }
                                else if (bits == 16) sum += *(short*)p / 32768f;
                                else if (bits == 32) sum += *(int*)p / 2147483648f;
                                else sum += ((p[0] << 8 | p[1] << 16 | p[2] << 24) >> 8) / 8388608f;
                            }
                        mono[fr] = sum / channels;
                    }
                    ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Fn(capture, 4))(capture, frames); // ReleaseBuffer
                    Push(mono.AsSpan(0, (int)frames), r);
                }
            }
        } finally {
            if (started) ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(client, 11))(client); // Stop
            Release(capture); if (format != IntPtr.Zero) CoTaskMemFree(format); Release(client); Release(device); Release(en);
            CoUninitialize();
        }
    }
}
