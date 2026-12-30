using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Dancing stickman: a green and purple 3D stickman on a lit stage, on black, cutting shapes. He dances to whatever is playing on this
/// computer (Spotify, a video, a game: any app; heard the way the Synthesiser theme hears it, see Audio), in time
/// with the beat, harder when the music is louder; when the music stops he eases back to standing and just breathes.
/// The beat: how much the sound jumps up from moment to moment (mostly the bass) is followed over the last several
/// seconds to find the tempo, and a beat clock runs at that tempo, nudged onto the hits it hears.
sealed class StickmanView : Control {
    readonly Window win; readonly DispatcherTimer timer;
    bool listening; DateTime last = DateTime.UtcNow, fedAt, quietFed; double t;
    readonly byte[] silence = new byte[Audio.Bands];
    readonly Groove groove = new();
    readonly Dancer dancer = new();

    internal static StickmanView? Current;
    /// for tests: whether he's hearing music, the tempo he found, how loud, which move
    internal string Where() => $"playing={groove.Playing} bpm={60 / groove.Period:0} intensity={groove.Intensity:0.00} dancing={dancer.Dancing:0.00} move={dancer.MoveNow}";

    public StickmanView(Window w) {
        Current = this; win = w; IsHitTestVisible = false; ClipToBounds = true;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        timer.Start();
    }
    public void Stop() { timer.Stop(); if (listening) { Audio.Stop(); listening = false; } }

    void Tick() {
        if (Fx.Paused) return; // (Settings open over it: nothing to see, nothing drawn)
        timer.Interval = Fx.Frame(win, 16);
        // minimised: stop listening until it's back
        bool hidden = win.WindowState == WindowState.Minimized || !win.IsVisible;
        if (hidden) { if (listening) { Audio.Stop(); listening = false; } return; }
        if (!listening) { Audio.Start(); listening = true; }
        var now = DateTime.UtcNow; double dt = Math.Min(.05, (now - last).TotalSeconds); last = now; t += dt;
        // each new set of levels from the sound, once
        if (Audio.LatestAt != fedAt) { fedAt = Audio.LatestAt; groove.Hear(Audio.Latest, now); }
        // no levels at all for a while (the sound couldn't be heard): the same as silence
        else if ((now - Audio.LatestAt).TotalMilliseconds > 500 && (now - quietFed).TotalMilliseconds > 33) { quietFed = now; groove.Hear(silence, now); }
        groove.Advance(dt, now);
        dancer.Step(groove, dt, t);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc) {
        double W = Bounds.Width, H = Bounds.Height; if (W < 10 || H < 10) return;
        dancer.Draw(dc, W / 2, H * .84, Math.Min(H * .6, W * .55), W, H, groove.Kick);
    }
}

/// him standing still in the shape a spin ends on (the theme's card in Options)
sealed class StickmanStill : Control {
    readonly Dancer dancer = new();
    public StickmanStill() { IsHitTestVisible = false; for (int i = 0; i < 60; i++) dancer.Show(6, 2.5, .016); }
    public override void Render(DrawingContext dc) { if (Bounds.Width > 10) dancer.Draw(dc, Bounds.Width / 2, Bounds.Height * .87, Bounds.Height * .76, Bounds.Width, Bounds.Height, .3f); }
}

/// Listens for the beat: tempo, where in the beat it is, how loud and busy the music is, and the bass hits.
sealed class Groove {
    const int Keep = 260;                         // about 8-9 seconds of the sound's jumps
    readonly float[] flux = new float[Keep]; readonly DateTime[] when = new DateTime[Keep]; int count, head;
    readonly float[] prev = new float[Audio.Bands];
    float loud, ceiling = .2f, fluxAvg, fluxDev; DateTime lastTempo, loudSince = DateTime.MinValue, quietSince = DateTime.UtcNow;
    double phaseFix;
    public double Period = .5;                    // seconds a beat (120 a minute until it's heard otherwise)
    public double Beats;                          // beats so far (its fraction: where in the beat it is)
    public float Intensity;                       // 0-1: how loud now, against the loudest lately
    public float Kick;                            // 1 on a bass hit, fading
    public float Busy;                            // 0-1: how much is going on up high (hi-hats, cymbals)
    public bool Playing;                          // music on (heard for a moment), or stopped (quiet for a moment)

    public void Hear(byte[] b, DateTime now) {
        // how loud, and how much each band jumped up since last time (bass counts most)
        float sum = 0, f = 0, hi = 0;
        for (int i = 0; i < b.Length; i++) {
            float v = b[i] / 255f; sum += v;
            float up = Math.Max(0, v - prev[i]); prev[i] = v;
            f += up * (i < 10 ? 1.6f : i < 24 ? .7f : .35f);
            if (i >= 30) hi += v;
        }
        float level = sum / b.Length;
        loud += (level - loud) * .35f;
        ceiling = Math.Max(level, ceiling * .9985f);  // the loudest lately, slowly forgotten
        Intensity += (Math.Clamp(loud / Math.Max(.05f, ceiling), 0, 1) - Intensity) * .2f;
        Busy += (Math.Clamp(hi / 18 / Math.Max(.05f, ceiling), 0, 1) - Busy) * .15f;
        // on or off: a moment of sound to start, a moment of quiet to stop (a quiet bit of a song doesn't stop him)
        if (level > .045f) { quietSince = now; if (loudSince == DateTime.MinValue) loudSince = now; if ((now - loudSince).TotalSeconds > .25) Playing = true; }
        else { loudSince = DateTime.MinValue; if ((now - quietSince).TotalSeconds > 1.1) Playing = false; }
        if (!Playing) { count = 0; return; }
        flux[head] = f; when[head] = now; head = (head + 1) % Keep; if (count < Keep) count++;
        // a hit: a jump well above the usual. Pull the beat clock towards it
        bool hit = f > fluxAvg + 1.6f * fluxDev + .02f;
        fluxAvg += (f - fluxAvg) * .08f; fluxDev += (Math.Abs(f - fluxAvg) - fluxDev) * .08f;
        if (hit) {
            double ph = Beats - Math.Floor(Beats); double err = ph > .5 ? ph - 1 : ph;   // how far off the beat it landed
            if (Math.Abs(err) < .25) Beats -= err * .08;
            if (f > fluxAvg + 2.2f * fluxDev) Kick = 1;
        }
        if ((now - lastTempo).TotalSeconds > 1 && count > 90) { lastTempo = now; Tempo(); }
    }
    public void Advance(double dt, DateTime now) {
        // the beat clock eased onto where the beats were found to fall, over about half a second
        double fix = phaseFix * Math.Min(1, dt * 2.5); phaseFix -= fix;
        Beats += dt / Period + fix;
        Kick = Math.Max(0, Kick - (float)dt * 4.5f);
        if (!Playing) { Intensity *= (float)Math.Pow(.2, dt); Busy *= (float)Math.Pow(.2, dt); }
    }
    /// the tempo: how far apart the jumps repeat (autocorrelation), 70-180 a minute, leaning towards 120
    void Tempo() {
        var x = new float[count]; int start = (head - count + Keep) % Keep;
        for (int i = 0; i < count; i++) x[i] = flux[(start + i) % Keep];
        double span = (when[(head - 1 + Keep) % Keep] - when[start]).TotalSeconds; if (span < 2) return;
        double step = span / (count - 1);         // seconds between the levels (they come about 30 a second)
        float mean = x.Average(); for (int i = 0; i < x.Length; i++) x[i] -= mean;
        double best = 0, bestP = 0;
        for (int lag = Math.Max(2, (int)(60.0 / 180 / step)); lag <= (int)(60.0 / 70 / step) + 1 && lag < count / 2; lag++) {
            double s = 0; for (int i = lag; i < x.Length; i++) s += x[i] * x[i - lag];
            double bpm = 60 / (lag * step), lean = Math.Exp(-Math.Pow(Math.Log2(bpm / 120), 2) / (2 * .55 * .55));
            s = s / (x.Length - lag) * lean;
            if (s > best) { best = s; bestP = lag * step; }
        }
        if (bestP <= 0) return;
        Period += (bestP - Period) * (Math.Abs(bestP - Period) / Period > .25 ? .6 : .3);
        // where the beats fall: the jumps folded onto one beat at this tempo, the busiest spot is the beat
        const int Bins = 24; var fold = new double[Bins]; var now = when[(head - 1 + Keep) % Keep];
        for (int i = 0; i < count; i++) {
            int at = (start + i) % Keep; double pos = (now - when[at]).TotalSeconds / Period;   // beats before now
            double age = Math.Exp(-(now - when[at]).TotalSeconds / 5);                         // recent counts most
            int bin = (int)((1 - (pos - Math.Floor(pos))) * Bins) % Bins;
            fold[bin] += Math.Max(0, x[i] + mean) * age;
        }
        int peak = 0; double sharp = 0;
        for (int i = 0; i < Bins; i++) {
            double v = fold[(i + Bins - 1) % Bins] * .5 + fold[i] + fold[(i + 1) % Bins] * .5;
            if (v > sharp) { sharp = v; peak = i; }
        }
        // the beat was (peak/Bins) of a beat after a whole number of beats before now: so now is (1 - that) into a beat
        double want = (1 - (double)peak / Bins) % 1, have = Beats - Math.Floor(Beats);
        double err = want - have; if (err > .5) err -= 1; if (err < -.5) err += 1;
        phaseFix = err;
    }
}

/// for tests: him in one move at one beat (danced into from a beat before, so his arms have swung there)
sealed class StickmanAt : Control {
    readonly Dancer dancer = new();
    public StickmanAt(int move, double beat) {
        IsHitTestVisible = false;
        const double dt = 1 / 60.0, bps = 128 / 60.0; // 128 bpm
        for (double b = Math.Max(0, beat - 1.5); b <= beat; b += dt * bps) dancer.Show(move, b, dt);
    }
    public override void Render(DrawingContext dc) { if (Bounds.Width > 10) dancer.Draw(dc, Bounds.Width / 2, Bounds.Height * .87, Bounds.Height * .76, Bounds.Width, Bounds.Height, .3f); }
}
