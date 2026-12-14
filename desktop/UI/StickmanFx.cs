using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Rhyolite.Core;
namespace Rhyolite.UI;

/// Dancing stickman: a green and purple stickman on a white line, on black. He dances to whatever is playing on this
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
        double floor = H * .86, size = Math.Min(H * .5, W * .5);
        // the floor: a white line, fading out at the ends
        var line = new LinearGradientBrush {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(235, 255, 255, 255), .2), new(Color.FromArgb(235, 255, 255, 255), .8), new(Color.FromArgb(0, 255, 255, 255), 1) } };
        dc.DrawLine(new Pen(line, Math.Max(1.5, H * .003)), new Point(0, floor), new Point(W, floor));
        dancer.Draw(dc, W / 2, floor - Math.Max(1.5, H * .003) / 2, size, groove.Kick);
    }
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

/// The dancer: a stickman's pose (where the hips are, how the body leans, each arm and foot), from one of his moves,
/// worked out for where in the beat it is; moves change every couple of bars, blended into each other
sealed class Dancer {
    /// a pose, in heights of the stickman (1 tall): x right, y up, from where he stands. Arms: the angle from hanging
    /// straight down, outwards (pi/2 out sideways, pi straight up; less than 0 across the body), and the elbow's bend
    public struct Pose {
        public float HipX, HipY, Lean, Head, Nod, LS, LE, RS, RE, LFx, LFy, RFx, RFy;
        public static Pose Lerp(Pose a, Pose b, float k) => new() {
            HipX = a.HipX + (b.HipX - a.HipX) * k, HipY = a.HipY + (b.HipY - a.HipY) * k, Lean = a.Lean + (b.Lean - a.Lean) * k, Head = a.Head + (b.Head - a.Head) * k, Nod = a.Nod + (b.Nod - a.Nod) * k,
            LS = a.LS + (b.LS - a.LS) * k, LE = a.LE + (b.LE - a.LE) * k, RS = a.RS + (b.RS - a.RS) * k, RE = a.RE + (b.RE - a.RE) * k,
            LFx = a.LFx + (b.LFx - a.LFx) * k, LFy = a.LFy + (b.LFy - a.LFy) * k, RFx = a.RFx + (b.RFx - a.RFx) * k, RFy = a.RFy + (b.RFy - a.RFy) * k };
    }
    static Pose Stand(float breathe = 0, float look = 0) => new() { HipY = breathe * .004f, LS = .14f, LE = .12f, RS = .14f, RE = .12f, Head = look };

    readonly Random rnd = new();
    int move, prevMove = -1; double moveFrom, blendFrom;     // which move, since which beat; the blend into it
    float dancing;                                           // 0 standing, 1 dancing (eased)
    Pose now = Stand();
    public float Dancing => dancing;
    public int MoveNow => move;
    const int Moves = 12;

    public void Step(Groove g, double dt, double t) {
        dancing += ((g.Playing ? 1 : 0) - dancing) * (float)Math.Min(1, dt * (g.Playing ? 3 : 1.6));
        double b = g.Beats;
        // a new move every 8 beats (on the bar), never the same twice running; the wilder ones when it's loud
        if (b - moveFrom >= 8 || move < 0) {
            prevMove = move; moveFrom = Math.Floor(b); blendFrom = b;
            int pick; do pick = Pick(g.Intensity); while (pick == move);
            move = pick;
        }
        float energy = .45f + .55f * g.Intensity;
        var pose = Move(move, b - moveFrom, energy, g);
        // blending from the last move over half a beat
        float k = (float)Math.Clamp((b - blendFrom) / .5, 0, 1);
        if (k < 1 && prevMove >= 0) pose = Pose.Lerp(Move(prevMove, b - moveFrom + 8, energy, g), pose, Ease(k));
        // a bass hit: a little extra dip and nod
        pose.HipY -= .018f * g.Kick * energy; pose.Nod += .5f * g.Kick;
        var stand = Stand((float)Math.Sin(t * 1.6), (float)(.05 * Math.Sin(t * .37)));
        now = Pose.Lerp(stand, pose, Ease(dancing));
    }
    int Pick(float intensity) {
        // calmer moves for quiet music, wilder ones for loud
        int[] calm = { 0, 2, 4, 5, 6, 9 }, wild = { 1, 3, 6, 7, 8, 10, 11, 2 };
        var set = intensity > .62f ? wild : intensity < .35f ? calm : rnd.Next(2) == 0 ? calm : wild;
        return set[rnd.Next(set.Length)];
    }
    static float Ease(float k) => k * k * (3 - 2 * k);
    static float S(double x) => (float)Math.Sin(x);
    static float C(double x) => (float)Math.Cos(x);
    /// 1 on the beat, falling away between beats
    static float OnBeat(double b, double sharp = 2) => (float)Math.Pow(.5 + .5 * Math.Cos(2 * Math.PI * b), sharp);

    /// a move's pose at beat b (since it started); e: energy 0.45-1
    static Pose Move(int m, double b, float e, Groove g) {
        const double P = Math.PI;
        float dip = OnBeat(b) * e, sway = S(P * b);   // sway: left and right over two beats
        var p = new Pose();
        switch (m) {
            case 0: // the groove: knees bounce on the beat, a sway, arms swinging loose
                p.HipY = -.045f * dip; p.HipX = .025f * sway * e; p.Lean = .07f * sway * e; p.Head = .1f * sway; p.Nod = .6f * dip;
                p.LS = .55f + .3f * sway * e; p.LE = 1.05f + .35f * dip; p.RS = .55f - .3f * sway * e; p.RE = 1.05f + .35f * dip;
                break;
            case 1: { // arm pumps: a fist punched up on every beat, left then right
                int side = (int)Math.Floor(b) % 2; float up = OnBeat(b, 1.5);
                float pumpS = 1.8f + .6f * up, pumpE = 1.2f - 1.1f * up;
                p.HipY = -.045f * dip; p.Nod = .7f * dip; p.HipX = .015f * (side == 0 ? -1 : 1);
                if (side == 0) { p.LS = pumpS; p.LE = pumpE; p.RS = .6f; p.RE = 2.1f; } else { p.RS = pumpS; p.RE = pumpE; p.LS = .6f; p.LE = 2.1f; }
                break;
            }
            case 2: { // two-step: step out left, close, step out right, close; arms swinging the other way
                double q = b % 4; float lOut = (float)(q < 2 ? Math.Sin(Math.PI * Math.Min(1, q)) : 0), rOut = (float)(q >= 2 ? Math.Sin(Math.PI * Math.Min(1, q - 2)) : 0);
                p.LFx = -.09f * lOut; p.RFx = .09f * rOut; p.LFy = .03f * (float)Math.Max(0, Math.Sin(2 * P * q)) * (q < 1 ? 1 : 0); p.RFy = .03f * (float)Math.Max(0, Math.Sin(2 * P * (q - 2))) * (q >= 2 && q < 3 ? 1 : 0);
                p.HipX = -.045f * lOut + .045f * rOut; p.HipY = -.035f * dip; p.Lean = .06f * (rOut - lOut);
                p.LS = .3f + .35f * rOut; p.LE = .9f; p.RS = .3f + .35f * lOut; p.RE = .9f; p.Head = .1f * dip;
                break;
            }
            case 3: { // running man: knees up in turn, arms pumping against them
                float l = (float)Math.Max(0, Math.Sin(P * b)), r = (float)Math.Max(0, -Math.Sin(P * b));
                p.LFy = .13f * l * e; p.RFy = .13f * r * e; p.LFx = .02f * l; p.RFx = -.02f * r;
                p.HipY = -.03f * dip + .02f * Math.Max(l, r); p.Lean = .05f * (l - r);
                p.LS = .9f + .7f * r; p.LE = 1.6f; p.RS = .9f + .7f * l; p.RE = 1.6f; p.Head = .08f * dip;
                break;
            }
            case 4: { // disco: one hand on the hip, the other pointing up and out, then down across the body
                float pt = (float)(.5 + .5 * Math.Cos(P * b));   // 1 up, 0 down, every other beat
                p.RS = -.85f + 3.25f * pt; p.RE = .1f; p.LS = .8f; p.LE = -2f;
                p.HipX = .035f * (2 * pt - 1) * e; p.Lean = -.12f * (2 * pt - 1) * e; p.HipY = -.03f * dip; p.Head = -.15f * (2 * pt - 1);
                p.RFx = .03f * pt; p.RFy = .02f * pt * OnBeat(b);
                break;
            }
            case 5: { // the wave: arms out, a ripple running from one hand to the other
                double w = 2 * P * b / 2;
                p.LS = 1.55f + .25f * S(w); p.LE = .9f * S(w + .9); p.RS = 1.55f + .25f * S(w + 2.4); p.RE = .9f * S(w + 3.3);
                p.HipX = .025f * S(w + 1.6); p.Lean = .08f * S(w + 1.6); p.HipY = -.03f * dip; p.Head = .15f * S(w + 1.6);
                break;
            }
            case 6: { // the floss: hips one way, both straight arms swinging the other, every beat
                float s = S(P * (b + .5)) * e;
                p.HipX = -.045f * s; p.Lean = .08f * s;
                p.LS = .45f - .85f * s; p.LE = .05f; p.RS = .45f + .85f * s; p.RE = .05f;
                p.HipY = -.025f * dip; p.Head = -.1f * s;
                break;
            }
            case 7: { // jumping: up on every other beat, arms thrown up in a V
                double q = b % 2; float air = q < 1 ? (float)Math.Sin(P * q) : 0;
                p.HipY = .1f * air * e - .05f * (q >= 1 ? OnBeat(q - 1) : 0); p.LFy = .09f * air * e; p.RFy = .09f * air * e;
                p.LS = .9f + 1.55f * air; p.LE = .5f - .4f * air; p.RS = .9f + 1.55f * air; p.RE = .5f - .4f * air; p.Nod = .6f * (q >= 1 ? OnBeat(q - 1) : 0);
                p.LFx = -.02f * air; p.RFx = .02f * air;
                break;
            }
            case 8: { // headbang with an air guitar: head down hard on the beat, one hand on the neck, the other strumming
                p.Nod = 1f * dip; p.Head = .12f * dip; p.HipY = -.06f * dip; p.Lean = .08f;
                p.LS = 1.2f; p.LE = 1.1f; p.RS = .55f + .35f * S(4 * P * b); p.RE = 1.5f;
                p.LFx = -.04f; p.RFx = .04f;
                break;
            }
            case 9: { // the robot: sharp, stopping dead in a new shape every half beat
                int k = (int)Math.Floor(b * 2) % 4; float snap = Ease((float)Math.Min(1, (b * 2 - Math.Floor(b * 2)) / .18));
                Pose[] shapes = {
                    new() { LS = 1.57f, LE = 1.57f, RS = .2f, RE = 1.57f },
                    new() { LS = .2f, LE = 1.57f, RS = 1.57f, RE = 1.57f, Head = .3f },
                    new() { LS = 1.57f, LE = -1.57f, RS = 1.57f, RE = 1.57f, HipY = -.04f },
                    new() { LS = .9f, LE = 0, RS = 2.5f, RE = -1.2f, Head = -.3f },
                };
                var from = shapes[(k + 3) % 4]; var to = shapes[k];
                p = Pose.Lerp(from, to, snap); p.HipX = .02f * (k % 2 == 0 ? 1 : -1);
                break;
            }
            case 10: { // shuffle: quick heel taps, feet in and out
                double q = b * 2; float tap = (float)Math.Abs(Math.Sin(P * q));
                int side = (int)Math.Floor(q) % 2;
                if (side == 0) { p.LFx = -.1f * tap * e; p.LFy = .05f * tap; } else { p.RFx = .1f * tap * e; p.RFy = .05f * tap; }
                p.HipY = -.04f * OnBeat(q) * e; p.HipX = .02f * (side == 0 ? -tap : tap);
                p.LS = .55f + .35f * (side == 0 ? tap : 0); p.LE = 1.5f; p.RS = .55f + .35f * (side == 1 ? tap : 0); p.RE = 1.5f; p.Nod = .5f * OnBeat(q); p.Lean = .06f * (side == 0 ? tap : -tap);
                break;
            }
            default: { // claps over his head on 2 and 4, a bounce on 1 and 3
                double q = b % 2; float clap = q >= 1 ? OnBeat(q - 1, 3) : 0;
                p.LS = 2.15f + .35f * clap; p.LE = .45f + .7f * clap; p.RS = 2.15f + .35f * clap; p.RE = .45f + .7f * clap;
                p.HipY = -.04f * dip; p.Nod = .5f * dip; p.Head = .08f * sway; p.HipX = .02f * sway; p.Lean = .05f * sway;
                break;
            }
        }
        return p;
    }

    /// where each joint is for a pose, in heights of the stickman from where he stands (x right, y up)
    public struct Body { public double Hx, Hy, Nx, Ny, Sx, Sy, Tx, Ty, Cx, Cy, LKx, LKy, LFx, LFy, RKx, RKy, RFx, RFy, LEx, LEy, LWx, LWy, REx, REy, RWx, RWy; }
    public const double Thigh = .245, Shin = .245, Torso = .3, Neck = .035, HeadR = .075, Upper = .155, Fore = .15;
    public static Body Joints(Pose p) {
        var j = new Body();
        // hips and the body above them
        double hx = p.HipX, hy = .475 + p.HipY, lean = p.Lean;
        j.Hx = hx; j.Hy = hy;
        j.Nx = hx + Math.Sin(lean) * Torso; j.Ny = hy + Math.Cos(lean) * Torso;                       // top of the body
        j.Sx = hx + Math.Sin(lean) * (Torso - .055); j.Sy = hy + Math.Cos(lean) * (Torso - .055);      // where the arms join
        double ha = lean + p.Head;
        double neck = Neck * (1 - Math.Clamp(p.Nod, 0, 1) * .9);                                       // a nod: the head dips down the neck
        j.Tx = j.Nx + Math.Sin(ha) * neck; j.Ty = j.Ny + Math.Cos(ha) * neck;                          // top of the neck
        j.Cx = j.Nx + Math.Sin(ha) * (neck + HeadR); j.Cy = j.Ny + Math.Cos(ha) * (neck + HeadR);      // middle of the head
        // legs: from the hips to each foot on the floor (or lifted), the knee bending outwards
        static (double, double) Knee(double ax, double ay, double fx, double fy, int side) {
            double dx = fx - ax, dy = fy - ay, d = Math.Sqrt(dx * dx + dy * dy); d = Math.Clamp(d, .01, Thigh + Shin - 1e-4);
            double a = (Thigh * Thigh - Shin * Shin + d * d) / (2 * d), h = Math.Sqrt(Math.Max(0, Thigh * Thigh - a * a));
            double ux = dx / d, uy = dy / d, mx = ax + ux * a, my = ay + uy * a;
            // the two answers either side of the line hip-foot: the one further out
            double k1x = mx - uy * h, k1y = my + ux * h, k2x = mx + uy * h, k2y = my - ux * h;
            return side < 0 ? (k1x < k2x ? (k1x, k1y) : (k2x, k2y)) : (k1x > k2x ? (k1x, k1y) : (k2x, k2y));
        }
        double lfx = -.07 + p.LFx, lfy = Math.Max(0, p.LFy), rfx = .07 + p.RFx, rfy = Math.Max(0, p.RFy);
        // the feet can't be further from the hips than the legs reach: if the hips rise past that, the feet come up too
        const double Leg = Thigh + Shin - .002;
        double Reach(double fx, double fy) => Math.Sqrt((fx - hx) * (fx - hx) + (fy - hy) * (fy - hy));
        if (Reach(lfx, lfy) > Leg) lfy = hy - Math.Sqrt(Math.Max(0, Leg * Leg - (lfx - hx) * (lfx - hx)));
        if (Reach(rfx, rfy) > Leg) rfy = hy - Math.Sqrt(Math.Max(0, Leg * Leg - (rfx - hx) * (rfx - hx)));
        j.LFx = lfx; j.LFy = lfy; j.RFx = rfx; j.RFy = rfy;
        (j.LKx, j.LKy) = Knee(hx - .012, hy, lfx, lfy, -1); (j.RKx, j.RKy) = Knee(hx + .012, hy, rfx, rfy, 1);
        // arms: the angle from hanging straight down, outwards; the forearm turned further the same way by the elbow
        (double, double, double, double) Arm(double sa, double e, int side) {
            double ex = j.Sx + side * Math.Sin(sa) * Upper, ey = j.Sy - Math.Cos(sa) * Upper, b = sa + e;
            return (ex, ey, ex + side * Math.Sin(b) * Fore, ey - Math.Cos(b) * Fore);
        }
        (j.LEx, j.LEy, j.LWx, j.LWy) = Arm(p.LS, p.LE, -1); (j.REx, j.REy, j.RWx, j.RWy) = Arm(p.RS, p.RE, 1);
        return j;
    }

    /// draws him standing on the floor at (x, floorY), size pixels tall
    public void Draw(DrawingContext dc, double x, double floorY, double size, float kick) {
        var j = Joints(now);
        Point At(double px, double py) => new(x + px * size, floorY - py * size);
        double w = Math.Max(2.5, size * .024);
        var green = Color.Parse("#3dff8f"); var purple = Color.Parse("#b45cff");
        IBrush Grad(Color a, Color b, Point p1, Point p2) => new LinearGradientBrush {
            StartPoint = new RelativePoint(p1, RelativeUnit.Absolute), EndPoint = new RelativePoint(p2, RelativeUnit.Absolute), GradientStops = { new(a, 0), new(b, 1) } };
        void Bone(Point a, Point b, Color ca, Color cb) {
            // a soft glow in the bone's own colours (brighter on a bass hit), then the bone
            var glow = new Pen(Grad(Color.FromArgb((byte)(40 + 50 * kick), ca.R, ca.G, ca.B), Color.FromArgb((byte)(40 + 50 * kick), cb.R, cb.G, cb.B), a, b), w * 2.6, lineCap: PenLineCap.Round);
            dc.DrawLine(glow, a, b);
            dc.DrawLine(new Pen(Grad(ca, cb, a, b), w, lineCap: PenLineCap.Round), a, b);
        }
        var hip = At(j.Hx, j.Hy); var top = At(j.Nx, j.Ny); var sh = At(j.Sx, j.Sy);
        // the limbs green at the body, purple at the hands and feet; the body and head green
        var mid = Color.FromRgb((byte)((green.R + purple.R) / 2), (byte)((green.G + purple.G) / 2), (byte)((green.B + purple.B) / 2));
        Bone(hip, At(j.LKx, j.LKy), green, mid); Bone(At(j.LKx, j.LKy), At(j.LFx, j.LFy), mid, purple);
        Bone(hip, At(j.RKx, j.RKy), green, mid); Bone(At(j.RKx, j.RKy), At(j.RFx, j.RFy), mid, purple);
        Bone(hip, top, green, green);
        Bone(sh, At(j.LEx, j.LEy), green, mid); Bone(At(j.LEx, j.LEy), At(j.LWx, j.LWy), mid, purple);
        Bone(sh, At(j.REx, j.REy), green, mid); Bone(At(j.REx, j.REy), At(j.RWx, j.RWy), mid, purple);
        Bone(top, At(j.Tx, j.Ty), green, green);
        var head = At(j.Cx, j.Cy); double r = HeadR * size;
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(40 + 50 * kick), purple.R, purple.G, purple.B)), w * 2.6), head, r, r);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(255, 8, 6, 14)), new Pen(new SolidColorBrush(green), w), head, r, r);
    }
}
