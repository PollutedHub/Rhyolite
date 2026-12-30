using System.Numerics;
using Avalonia;
using Avalonia.Media;
namespace Rhyolite.UI;

/// The dancer: a stickman in real 3D (every joint has a depth, seen by a camera a little above the floor), cutting
/// shapes. That's the house style of shuffling: light, quick footwork on the heels and balls of the feet, twisting
/// them in and out (the Charleston), with running mans, T-steps, criss-crosses, heel-toes, swivels and spins, a new
/// shape on every half beat; sat low in the knees with the chest forward, the arms swinging loose across him on the
/// beat. And the two styles it's danced next to: the Melbourne shuffle (an upright running man, fists pumping) and
/// jumpstyle (hops with the free leg kicked out in front and back behind). Each move is a list of those shapes; he snaps from one to the next in time, and his arms, chest
/// and head follow on springs, so they swing and settle instead of being placed.
/// Units: he is 1 tall. x right, y up, z towards you; facing you is a turn of 0.
sealed class Dancer {
    /// a foot: where the ball of it is, how far off the floor, which way it points (0 ahead, + to his left as you see
    /// it on the right), and its tilt: + up on the ball (heel raised), - on the heel (toes raised)
    public struct Foot {
        public float X, Z, Lift, Yaw, Tilt;
        public Foot(float x, float z, float yaw = 0, float tilt = 0, float lift = 0) { X = x; Z = z; Yaw = yaw; Tilt = tilt; Lift = lift; }
        public static Foot Lerp(Foot a, Foot b, float k) => new(a.X + (b.X - a.X) * k, a.Z + (b.Z - a.Z) * k, a.Yaw + (b.Yaw - a.Yaw) * k, a.Tilt + (b.Tilt - a.Tilt) * k, a.Lift + (b.Lift - a.Lift) * k);
        public Foot Flip() => new(-X, Z, -Yaw, Tilt, Lift);
    }
    /// a whole shape: X where he is along the stage, Turn which way he faces, the hips' height (Dip) and place over the
    /// feet, Twist of the chest against the hips, Lean sideways, Bow forwards, the head, the feet, and the hands
    /// (from between the shoulders: x right, y up, z ahead of him)
    public struct Pose {
        public float X, Turn, Dip, HipX, HipZ, Hips, Twist, Lean, Bow, Look, Nod;
        public Foot L, R; public Vector3 LH, RH;
        public static Pose Lerp(Pose a, Pose b, float k) {
            float M(float p, float q) => p + (q - p) * k;
            return new() {
                X = M(a.X, b.X), Turn = a.Turn + Wrap(b.Turn - a.Turn) * k, Dip = M(a.Dip, b.Dip), HipX = M(a.HipX, b.HipX), HipZ = M(a.HipZ, b.HipZ), Hips = M(a.Hips, b.Hips),
                Twist = M(a.Twist, b.Twist), Lean = M(a.Lean, b.Lean), Bow = M(a.Bow, b.Bow), Look = M(a.Look, b.Look), Nod = M(a.Nod, b.Nod),
                L = Foot.Lerp(a.L, b.L, k), R = Foot.Lerp(a.R, b.R, k), LH = Vector3.Lerp(a.LH, b.LH, k), RH = Vector3.Lerp(a.RH, b.RH, k) };
        }
        /// the same shape the other way round
        public Pose Flip() => new() {
            X = -X, Turn = -Turn, Dip = Dip, HipX = -HipX, HipZ = HipZ, Hips = -Hips, Twist = -Twist, Lean = -Lean, Bow = Bow, Look = -Look, Nod = Nod,
            L = R.Flip(), R = L.Flip(), LH = new(-RH.X, RH.Y, RH.Z), RH = new(-LH.X, LH.Y, LH.Z) };
    }
    static float Wrap(float a) { while (a > MathF.PI) a -= 2 * MathF.PI; while (a < -MathF.PI) a += 2 * MathF.PI; return a; }
    static float Ease(float k) { k = Math.Clamp(k, 0, 1); return k * k * (3 - 2 * k); }
    static float S(double x) => (float)Math.Sin(x);
    static float OnBeat(double b, double sharp = 2) => (float)Math.Pow(.5 + .5 * Math.Cos(2 * Math.PI * b), sharp);

    /* ---------- the moves ---------- */
    /// a move: its shapes, one every half beat; Snap: how much of the half beat getting into each one takes (the rest is held)
    /// Arms: how much of the shaper's arm swing (Cut) goes over the move's own hands
    sealed record MoveDef(string Name, bool Calm, bool Wild, float Snap, Pose[] Keys, float Arms = 0);
    static Vector3 V(float x, float y, float z) => new(x, y, z);
    /// both ways: the shapes, then the same ones mirrored
    static Pose[] Both(params Pose[] k) => k.Concat(k.Select(p => p.Flip())).ToArray();
    // fists loose by the ribs: where hands go back to
    static readonly Vector3 LRest = V(-.13f, -.13f, .11f), RRest = V(.13f, -.13f, .11f);
    static readonly MoveDef[] All = Build();
    static MoveDef[] Build() {
        var l = new List<MoveDef>();
        const float P = MathF.PI;

        // the Charleston, the heart of cutting shapes: feet twisting in (knees together) and out on every half beat,
        // while one leg taps out in front, steps back, and the other flicks out behind and steps through
        l.Add(new("charleston", false, false, .7f, Arms: .65f, Keys: Both(
            new() { Turn = .35f, Dip = .035f, HipZ = -.03f, Hips = -.25f, Twist = .5f, Lean = .05f, Bow = -.04f, L = new(-.05f, 0, -.65f), R = new(.07f, .23f, .35f, -.45f, .05f), LH = V(-.09f, -.03f, .2f), RH = V(.2f, -.16f, -.04f) },
            new() { Turn = .35f, Dip = .02f, Hips = .15f, L = new(-.05f, 0, .6f, .45f), R = new(.06f, .06f, -.6f, .35f, .05f), LH = V(-.17f, -.1f, .08f), RH = V(.17f, -.1f, .08f) },
            new() { Turn = .35f, Dip = .045f, HipZ = -.05f, Hips = .25f, Twist = -.45f, Lean = -.04f, Bow = .1f, L = new(-.05f, .04f, -.65f), R = new(.06f, -.17f, .7f, .3f), LH = V(-.2f, -.16f, -.04f), RH = V(.09f, -.03f, .2f) },
            new() { Turn = .35f, Dip = .02f, HipZ = -.05f, L = new(-.05f, .03f, .6f, .45f), R = new(.05f, -.14f, -.55f, .45f), LH = V(-.17f, -.1f, .08f), RH = V(.17f, -.1f, .08f) },
            new() { Turn = .35f, Dip = .04f, HipZ = -.1f, Hips = -.2f, Twist = .45f, Bow = .16f, L = new(-.09f, -.3f, -.5f, 1.15f, .14f), R = new(.05f, -.13f, .65f), LH = V(-.06f, 0, .21f), RH = V(.21f, -.15f, -.06f) },
            new() { Turn = .35f, Dip = .02f, HipZ = -.07f, L = new(-.05f, -.06f, .6f, .5f, .06f), R = new(.05f, -.11f, -.6f, .45f), LH = V(-.17f, -.1f, .08f), RH = V(.17f, -.1f, .08f) },
            new() { Turn = .35f, Dip = .045f, HipZ = -.02f, Hips = .2f, Twist = -.45f, Lean = -.05f, L = new(-.06f, .13f, -.65f, -.2f), R = new(.05f, -.09f, .65f, .2f), LH = V(-.2f, -.16f, -.04f), RH = V(.08f, -.02f, .2f) },
            new() { Turn = .1f, Dip = .02f, L = new(-.05f, .06f, .6f, .45f), R = new(.05f, -.03f, -.6f, .45f), LH = V(-.17f, -.1f, .08f), RH = V(.17f, -.1f, .08f) })));

        // the running man, side on: a foot slides out ahead as the other slides back, then the back knee drives up
        Pose Run1(float turn) => new() { Turn = turn, Dip = .055f, Twist = .5f, Bow = .1f, L = new(-.045f, -.2f, 0, .75f), R = new(.045f, .19f, 0, -.12f), LH = V(-.09f, -.04f, .21f), RH = V(.14f, -.17f, -.09f) };
        Pose Run2(float turn) => new() { Turn = turn, Dip = .0f, Twist = -.15f, Bow = .14f, HipZ = .01f, L = new(-.045f, .16f, 0, .5f, .23f), R = new(.045f, 0, 0), LH = V(-.12f, -.16f, .06f), RH = V(.12f, -.07f, .14f) };
        Pose Swap(Pose p) { var f = p.Flip(); f.Turn = p.Turn; return f; }
        Pose[] Run(float turn) { var a = Run1(turn); var b = Run2(turn); return new[] { a, b, Swap(a), Swap(b) }; }
        l.Add(new("running man", false, true, .85f, Run(1.05f).Concat(Run(1.05f)).Concat(Run(-1.05f)).Concat(Run(-1.05f)).ToArray()));

        // the T-step: he glides sideways, the standing foot going heel, toe, heel, toe, as the other leg stabs out
        // to the side and snaps back in to the knee
        {
            var k = new List<Pose>(); const float go = .052f;
            for (int i = 0; i < 8; i++) {
                bool stab = i % 2 == 0; float x = -.19f + go * i;
                k.Add(stab
                    ? new() { X = x, Dip = .03f, HipX = -.045f, Hips = .3f, Twist = -.25f, Lean = -.15f, Look = .35f, L = new(-.05f, 0, .6f, .4f), R = new(.27f, .02f, 1.0f, .15f, .1f), LH = V(-.23f, -.05f, .06f), RH = V(.03f, -.05f, .2f) }
                    : new() { X = x, Dip = .01f, HipX = -.03f, Hips = -.25f, Twist = .3f, Lean = .03f, Look = .35f, L = new(-.05f, 0, -.45f, -.25f), R = new(.03f, .07f, .5f, .3f, .22f), LH = V(-.05f, -.03f, .19f), RH = V(.24f, -.03f, .05f) });
            }
            l.Add(new("t-step", false, true, .8f, Both(k.ToArray())));
        }

        // the criss-cross: jumped out wide, crossed, out, crossed the other way
        Pose Wide(float tw) => new() { Dip = .055f, Twist = tw, Bow = .06f, L = new(-.17f, 0, -.6f), R = new(.17f, 0, .6f), LH = V(-.27f, -.02f, .07f), RH = V(.27f, -.02f, .07f) };
        Pose Cross(float t) => new() { Turn = t, Dip = .02f, Hips = .3f, Bow = .04f, L = new(.055f, .075f, .3f, .3f), R = new(-.055f, -.065f, -.3f, .4f), LH = V(.05f, -.09f, .19f), RH = V(-.04f, -.12f, .2f) };
        l.Add(new("criss-cross", false, true, .72f, Arms: .3f, Keys: new[] { Wide(.2f), Cross(.2f), Wide(-.2f), Cross(.2f).Flip(), Wide(.2f), Cross(.2f), Wide(-.2f), Cross(.2f).Flip() }));

        // heel-toe: both feet swivelling from a V on the heels to pigeon-toed on the balls, wider and narrower, a knee popping up
        l.Add(new("heel-toe", false, false, .68f, Arms: .55f, Keys: Both(
            new() { Dip = .045f, Hips = .2f, Twist = -.3f, L = new(-.075f, .03f, -.85f, -.3f), R = new(.075f, .03f, .85f, -.3f), LH = V(-.19f, -.06f, .1f), RH = V(.08f, -.04f, .19f) },
            new() { Dip = .02f, Hips = -.1f, L = new(-.1f, .02f, .65f, .5f), R = new(.1f, .02f, -.65f, .5f), LH = V(-.13f, -.1f, .15f), RH = V(.13f, -.1f, .15f) },
            new() { Dip = .06f, Hips = -.2f, Twist = .3f, L = new(-.15f, .03f, -.8f, -.3f), R = new(.15f, .03f, .8f, -.3f), LH = V(-.08f, -.04f, .19f), RH = V(.19f, -.06f, .1f) },
            new() { Dip = .02f, HipX = -.05f, Lean = -.06f, L = new(-.06f, 0, .5f, .4f), R = new(.05f, .14f, -.35f, .5f, .22f), LH = V(-.2f, .02f, .08f), RH = V(.14f, -.15f, .1f) })));

        // the shaper's running man: heels tapped out ahead instead of steps, the other foot flicked up behind
        Pose Tap(float t) => new() { Turn = t, Dip = .05f, HipZ = -.05f, Hips = -.2f, Twist = .4f, Bow = -.02f, L = new(-.05f, -.04f, -.4f), R = new(.08f, .2f, .3f, -.6f), LH = V(-.05f, .02f, .2f), RH = V(.2f, -.15f, 0) };
        Pose Flick(float t) => new() { Turn = t, Dip = .015f, Hips = .15f, Bow = .12f, L = new(-.08f, -.24f, -.35f, 1.2f, .17f), R = new(.045f, 0, -.35f, .25f), LH = V(-.15f, -.12f, .1f), RH = V(.13f, -.07f, .15f) };
        l.Add(new("heel taps", false, false, .75f, new[] { Tap(-.4f), Flick(-.4f), Swap(Tap(-.4f)), Swap(Flick(-.4f)), Tap(.4f), Flick(.4f), Swap(Tap(.4f)), Swap(Flick(.4f)) }));

        // the spin: steps across himself, unwinds right round on the balls of his feet, and hits a shape
        {
            Pose Round(float t, float feet) => new() { Turn = t, Dip = 0, L = new(-.035f, .02f + feet, 0, .7f), R = new(.035f, -.02f - feet, 0, .7f), LH = V(-.07f, -.07f, .15f), RH = V(.07f, -.07f, .15f) };
            l.Add(new("spin", false, true, .95f, new Pose[] {
                new() { Dip = .055f, Twist = -.5f, Lean = .05f, L = new(-.08f, 0, -.3f), R = new(.18f, .02f, .5f), LH = V(-.1f, -.02f, .2f), RH = V(.28f, .02f, 0) },
                new() { Turn = -.3f, Dip = .05f, Twist = -.6f, L = new(-.05f, -.03f, -.3f, .3f), R = new(-.09f, .1f, -.2f, .2f), LH = V(-.27f, 0, -.02f), RH = V(-.02f, -.04f, .2f) },
                Round(P * .55f, .03f), Round(P * 1.2f, -.01f), Round(P * 1.8f, .02f),
                new() { Dip = .085f, Twist = .25f, Lean = -.1f, Look = .3f, L = new(-.16f, 0, -.6f), R = new(.19f, .05f, .7f, -.35f), LH = V(-.16f, .27f, .05f), RH = V(.26f, -.08f, .08f) },
                new() { Dip = .07f, Twist = .25f, Lean = -.1f, Look = .3f, L = new(-.16f, 0, -.6f), R = new(.19f, .05f, .7f, -.35f), LH = V(-.15f, .28f, .05f), RH = V(.27f, -.06f, .08f) },
                new() { Dip = .02f, L = new(-.07f, 0, .5f, .4f), R = new(.07f, .03f, -.5f, .4f), LH = LRest, RH = RRest } }));
        }

        // kick, behind, side, twist: a low kick out, stepped in behind, opened out, and both feet twisted in
        l.Add(new("side kicks", false, true, .75f, Both(
            new() { Dip = .03f, HipX = -.06f, Twist = -.35f, Lean = -.16f, L = new(-.07f, 0, -.35f), R = new(.29f, .1f, .55f, .25f, .17f), LH = V(-.08f, 0, .2f), RH = V(.24f, .01f, -.05f) },
            new() { Dip = .035f, Twist = .3f, L = new(-.04f, .05f, -.2f), R = new(-.11f, -.12f, .3f, .55f), LH = V(-.24f, -.04f, .02f), RH = V(.06f, -.05f, .19f) },
            new() { Dip = .06f, HipX = -.02f, Lean = .05f, L = new(-.2f, 0, -.65f, -.2f), R = new(.05f, -.06f, .5f), LH = V(-.27f, .02f, .06f), RH = V(.25f, -.02f, .06f) },
            new() { Dip = .02f, L = new(-.07f, .02f, .6f, .45f), R = new(.06f, 0, -.6f, .45f), LH = V(-.14f, -.1f, .13f), RH = V(.14f, -.1f, .13f) })));

        // jumpstyle: hopping on one foot, the other leg kicked straight out in front, landed, then kicked back behind
        {
            Pose Front(float hop) => new() { Turn = .95f, Dip = -.03f + hop, Bow = -.1f, Lean = .03f, Twist = -.3f, L = new(-.06f, -.02f, -.15f, .35f, .05f), R = new(.06f, .4f, .1f, -.55f, .27f), LH = V(-.05f, -.08f, .22f), RH = V(.23f, -.14f, -.12f) };
            Pose Land() => new() { Turn = .95f, Dip = .085f, Bow = .1f, L = new(-.08f, 0, -.3f, .2f), R = new(.08f, 0, .3f, .2f), LH = V(-.17f, -.2f, .12f), RH = V(.17f, -.2f, .12f) };
            Pose Behind(float hop) => new() { Turn = .95f, Dip = -.02f + hop, Bow = .2f, Twist = .3f, L = new(-.06f, .01f, -.15f, .35f, .05f), R = new(.08f, -.36f, .1f, 1.3f, .32f), LH = V(-.24f, -.12f, -.1f), RH = V(.06f, -.08f, .22f) };
            l.Add(new("jumpstyle", false, true, .55f, Both(Front(0), Land(), Behind(0), Land())));
        }

        // swivels (happy feet): both feet pointing the same way, flicking together from one side to the other on
        // heel and ball, gliding him sideways
        {
            var k = new List<Pose>();
            for (int i = 0; i < 8; i++) {
                float x = -.12f + .03f * i, side = i % 2 == 0 ? 1 : -1;
                k.Add(new() { X = x, Dip = .03f + .02f * (i % 2), Hips = .15f * side, Twist = -.2f * side, Lean = .04f * side,
                    L = new(-.07f, .02f * side, .7f * side, side > 0 ? .45f : -.3f), R = new(.07f, -.02f * side, .7f * side, side > 0 ? -.3f : .45f), LH = LRest, RH = RRest });
            }
            l.Add(new("swivels", false, false, .6f, Arms: .85f, Keys: Both(k.ToArray())));
        }

        // the Melbourne shuffle: a running man facing you, upright, the fists pumping up and down in turn
        {
            var r = Run(.5f); var pump = new Pose[r.Length];
            for (int i = 0; i < r.Length; i++) {
                var q = r[i]; bool up = (i / 2) % 2 == 0; q.Twist *= .3f; q.Bow -= .08f;
                q.LH = up ? V(-.13f, .2f, .14f) : V(-.15f, -.12f, .12f); q.RH = up ? V(.15f, -.12f, .12f) : V(.13f, .2f, .14f);
                pump[i] = q;
            }
            l.Add(new("melbourne", false, true, .85f, pump.Concat(pump.Select(q => { var f = q.Flip(); return f; })).ToArray()));
        }

        // calmer ones, for quiet music: a two-step with the hands loose...
        l.Add(new("two-step", true, false, 1f, Both(
            new() { X = .03f, Dip = .035f, HipX = .04f, Hips = -.12f, Twist = .2f, Lean = .06f, L = new(-.05f, 0, -.2f, .35f), R = new(.13f, .01f, .3f), LH = V(-.12f, -.08f, .16f), RH = V(.17f, -.17f, .05f) },
            new() { X = .045f, Dip = .008f, HipX = .06f, Lean = .03f, L = new(.0f, .02f, -.1f, .35f, .05f), R = new(.12f, .01f, .3f), LH = LRest, RH = RRest },
            new() { X = .05f, Dip = .035f, HipX = .06f, Hips = .1f, Twist = -.12f, Lean = .05f, L = new(.02f, .04f, -.15f, .4f), R = new(.12f, .01f, .3f), LH = V(-.15f, -.17f, .06f), RH = V(.12f, -.07f, .16f) },
            new() { X = .02f, Dip = .008f, HipX = .02f, L = new(-.04f, .03f, -.2f, .2f, .05f), R = new(.1f, .01f, .3f), LH = LRest, RH = RRest })));
        // ...and a slow one: feet easing in and out, a sway, an arm drifting up
        l.Add(new("slow twists", true, false, 1f, Both(
            new() { Turn = .25f, Dip = .04f, HipX = -.03f, Hips = .15f, Twist = -.2f, Lean = -.06f, L = new(-.07f, 0, -.5f), R = new(.08f, .09f, .35f, -.25f), LH = V(-.2f, .02f, .1f), RH = V(.12f, -.12f, .14f) },
            new() { Turn = .2f, Dip = .02f, HipX = -.015f, Lean = -.03f, L = new(-.07f, 0, -.1f, .15f), R = new(.075f, .05f, -.1f, .2f), LH = V(-.2f, .1f, .1f), RH = V(.13f, -.14f, .12f) },
            new() { Turn = .1f, Dip = .04f, Hips = -.05f, Twist = .1f, L = new(-.07f, 0, .35f, .3f), R = new(.07f, .02f, -.35f, .3f), LH = V(-.17f, .05f, .13f), RH = V(.14f, -.12f, .12f) },
            new() { Dip = .02f, L = new(-.07f, 0, 0, .1f), R = new(.07f, 0, 0, .1f), LH = V(-.14f, -.06f, .14f), RH = V(.14f, -.1f, .13f) })));
        return l.ToArray();
    }
    public static int Moves => All.Length;
    public static string NameOf(int m) => m >= 0 && m < All.Length ? All[m].Name : "";
    public static int BeatsOf(int m) => All[m].Keys.Length / 2;

    /// a move's shape at beat b since it started
    static Pose At(int m, double b, float energy) {
        var d = All[m]; int n = d.Keys.Length;
        double q = b * 2 + d.Snap; // he sets off early, so he lands in each shape right on the beat
        int i = (int)Math.Floor(q); float u = (float)(q - i);
        var from = d.Keys[((i - 1) % n + n) % n]; var to = d.Keys[(i % n + n) % n];
        float k = Ease(u / d.Snap);
        var p = Pose.Lerp(from, to, k);
        // a foot that moves picks itself up on the way (more the further it goes); one that only twists stays down
        float arc = 4 * k * (1 - k);
        float Step(Foot a, Foot c) { float far = MathF.Sqrt((a.X - c.X) * (a.X - c.X) + (a.Z - c.Z) * (a.Z - c.Z)); return Math.Min(.05f, Math.Max(0, far - .045f) * .3f) * arc; }
        if (d.Name is not ("running man" or "melbourne")) { p.L.Lift += Step(from.L, to.L); p.R.Lift += Step(from.R, to.R); } // (a running man's feet slide)
        if (d.Arms > 0) { var (cl, cr) = Cut(b); p.LH = Vector3.Lerp(p.LH, cl, d.Arms); p.RH = Vector3.Lerp(p.RH, cr, d.Arms); }
        // the shaper's stance under every move: sat down into the knees, chest over the toes, hips back
        p.Dip += d.Calm ? .015f : .05f; p.Bow += d.Calm ? .02f : .07f; p.HipZ -= d.Calm ? .005f : .02f;
        // smaller when it's quieter
        float size = .72f + .28f * energy;
        p.L.Lift *= size; p.R.Lift *= size; p.Dip *= .6f + .5f * energy; p.Twist *= size; p.Lean *= size;
        return p;
    }

    /// the shaper's arms: loose and low, swinging across in front of him like scissors, one arm over on each beat,
    /// with a little pop of the hands on the half beat between
    static (Vector3 l, Vector3 r) Cut(double b) {
        var across = V(.05f, -.2f, .2f); var back = V(.25f, -.19f, -.08f);      // (the right hand's two places)
        int beat = (int)Math.Floor(b); float k = Ease((float)(b - beat) / .45f);
        bool odd = (beat & 1) == 1;
        Vector3 R(bool a) => a ? across : back;
        Vector3 L(bool a) => a ? new(-back.X, back.Y, back.Z) : new(-across.X, across.Y, across.Z);
        var r = Vector3.Lerp(R(odd), R(!odd), k); var l = Vector3.Lerp(L(odd), L(!odd), k);
        float pop = .03f * OnBeat(b + .5, 4); r.Y += pop; l.Y += pop;
        return (l, r);
    }

    /* ---------- dancing ---------- */
    readonly Random rnd = new();
    int move = -1, prevMove = -1; double moveFrom, blendFrom, prevFrom;
    float dancing; Pose shown = Stand(0, 0); bool sprung;
    Vector3 lh, rh, lhV, rhV; // hands, on springs
    float twist, twistV, lean, leanV, bow, bowV, look, lookV, nod, nodV;
    public float Dancing => dancing;
    public string MoveNow => NameOf(move);

    static Pose Stand(float breathe, float look) => new() { Dip = .004f - breathe * .004f, Look = look, L = new(-.07f, 0, -.25f), R = new(.07f, 0, .25f), LH = V(-.13f, -.265f + breathe * .002f, .03f), RH = V(.13f, -.265f + breathe * .002f, .03f) };

    public void Step(Groove g, double dt, double t) {
        dancing += ((g.Playing ? 1 : 0) - dancing) * (float)Math.Min(1, dt * (g.Playing ? 3 : 1.6));
        double b = g.Beats;
        // a new move once this one's gone round (at least 8 beats), on the bar, never the same twice running
        if (move < 0 || b - moveFrom >= Math.Max(8, BeatsOf(move))) {
            prevMove = move; prevFrom = moveFrom; moveFrom = Math.Floor(b); blendFrom = b;
            int pick; do pick = Pick(g.Intensity); while (pick == move);
            move = pick;
        }
        float energy = .4f + .6f * g.Intensity;
        var p = At(move, b - moveFrom, energy);
        float k = (float)Math.Clamp((b - blendFrom) / .75, 0, 1);
        if (k < 1 && prevMove >= 0) {
            p = Pose.Lerp(At(prevMove, b - prevFrom, energy), p, Ease(k));
            p.L.Lift += .035f * S(Math.PI * Math.Min(1, k * 2)); p.R.Lift += .035f * S(Math.PI * Math.Max(0, k * 2 - 1)); // stepping into it, one foot then the other
        }
        Put(p, b, energy, g.Kick, dt, t);
    }
    /// for the preview and tests: this move, this far in
    public void Show(int m, double beat, double dt, float energy = 1) { move = m; dancing = 1; Put(At(m, beat, energy), beat, energy, OnBeat(beat, 6), dt, beat * .5); }

    void Put(Pose p, double b, float energy, float kick, double dt, double t) {
        // the bounce under everything: down on every beat, a smaller one between; the head keeps time
        p.Dip += energy * (.018f * OnBeat(b) + .008f * OnBeat(b + .5)) + .012f * kick * energy;
        p.Nod += .22f * energy * OnBeat(b) + .15f * kick; p.Bow += .035f * energy * OnBeat(b);
        p = Pose.Lerp(Stand(S(t * 1.6), .12f * S(t * .37)), p, Ease(dancing));
        // the top half on springs: it follows the feet, overshoots a little, and settles
        if (!sprung) { sprung = true; lh = p.LH; rh = p.RH; twist = p.Twist; lean = p.Lean; bow = p.Bow; look = p.Look; nod = p.Nod; }
        int n = Math.Max(1, (int)Math.Ceiling(dt / .009)); float h = (float)(dt / n);
        for (int i = 0; i < n; i++) {
            SpringV(ref lh, ref lhV, p.LH, 21, .5f, h); SpringV(ref rh, ref rhV, p.RH, 21, .5f, h); // (loose: they swing past and settle)
            Spring(ref twist, ref twistV, p.Twist, 30, .65f, h); Spring(ref lean, ref leanV, p.Lean, 24, .7f, h); Spring(ref bow, ref bowV, p.Bow, 24, .7f, h);
            Spring(ref look, ref lookV, p.Look, 14, .8f, h); Spring(ref nod, ref nodV, p.Nod, 30, .6f, h);
        }
        p.LH = lh; p.RH = rh; p.Twist = twist; p.Lean = lean; p.Bow = bow; p.Look = look; p.Nod = nod;
        shown = p;
        body = Joints(p);
        trail.Add((body.LToe, body.RToe, dt)); while (trail.Count > TrailMax) trail.RemoveAt(0);
    }
    static void Spring(ref float x, ref float v, float to, float w, float z, float h) { v += (w * w * (to - x) - 2 * z * w * v) * h; x += v * h; }
    static void SpringV(ref Vector3 x, ref Vector3 v, Vector3 to, float w, float z, float h) { v += (w * w * (to - x) - 2 * z * w * v) * h; x += v * h; }
    int Pick(float intensity) {
        // calmer moves for quiet music; shapes the rest of the time, the wilder ones more often when it's loud
        var set = new List<int>();
        for (int i = 0; i < All.Length; i++) {
            var d = All[i];
            int weight = intensity < .3f ? (d.Calm ? 3 : d.Wild ? 0 : 1) : intensity > .62f ? (d.Calm ? 0 : d.Wild ? 3 : 2) : d.Calm ? 1 : 3;
            for (int w = 0; w < weight; w++) set.Add(i);
        }
        return set[rnd.Next(set.Count)];
    }

    /* ---------- the body ---------- */
    const float Thigh = .235f, Shin = .235f, Torso = .265f, Upper = .145f, Fore = .14f, HeadR = .073f, HipW = .038f, ShoulderW = .078f, Sole = .024f, FootLen = .068f;
    public struct Body { public Vector3 Pelvis, Chest, Neck, Head, LHip, RHip, LKnee, RKnee, LAnkle, RAnkle, LHeel, RHeel, LToe, RToe, LSh, RSh, LElbow, RElbow, LHand, RHand; }
    Body body = Joints(Stand(0, 0));
    static Vector3 Yaw(Vector3 v, float a) { float c = MathF.Cos(a), s = MathF.Sin(a); return new(v.X * c + v.Z * s, v.Y, -v.X * s + v.Z * c); }
    /// two bones from a to b, bending towards `pole`
    static Vector3 Bend(Vector3 a, ref Vector3 b, float l1, float l2, Vector3 pole) {
        var d = b - a; float len = d.Length(); if (len < 1e-4f) { d = new(0, -1, 0); len = 1e-4f; }
        var dir = d / len; float max = l1 + l2 - .0015f;
        if (len > max) { len = max; b = a + dir * len; }
        len = Math.Max(len, Math.Abs(l1 - l2) + .02f);
        float x = (l1 * l1 - l2 * l2 + len * len) / (2 * len), h = MathF.Sqrt(Math.Max(0, l1 * l1 - x * x));
        var side = pole - dir * Vector3.Dot(pole, dir); side = side.LengthSquared() < 1e-6f ? Vector3.UnitZ : Vector3.Normalize(side);
        return a + dir * x + side * h;
    }
    static Body Joints(Pose p) {
        var j = new Body(); var at = new Vector3(p.X, 0, 0);
        // the feet first: they're on the floor, and the hips go where the legs can hold them
        (Vector3 heel, Vector3 ankle, Vector3 toe, Vector3 dir) Place(Foot f) {
            var dir = Yaw(new(MathF.Sin(f.Yaw), 0, MathF.Cos(f.Yaw)), p.Turn);
            var ball = at + Yaw(new(f.X, 0, f.Z), p.Turn); float up = Sole + Math.Max(0, f.Lift);
            float c = MathF.Cos(f.Tilt), s = MathF.Sin(f.Tilt); Vector3 heel, toe;
            if (f.Tilt >= 0) { toe = ball + new Vector3(0, up, 0); heel = toe - dir * (FootLen * c) + new Vector3(0, FootLen * s, 0); }          // up on the ball
            else { heel = ball - dir * FootLen + new Vector3(0, up, 0); toe = heel + dir * (FootLen * c) + new Vector3(0, -FootLen * s, 0); }    // back on the heel
            var top = Vector3.Normalize(Vector3.Cross(toe - heel, Vector3.Cross(Vector3.UnitY, dir))); // straight up out of the foot
            return (heel, heel + top * .028f, toe, dir);
        }
        var lf = Place(p.L); var rf = Place(p.R);
        float face = p.Turn + p.Hips;
        var fwd = Yaw(Vector3.UnitZ, face); var right = Yaw(Vector3.UnitX, face);
        var hip = at + Yaw(new(p.HipX, 0, p.HipZ), p.Turn); hip.Y = .515f - p.Dip;
        float Hold(Vector3 ankle, Vector3 socket) { float dx = ankle.X - socket.X, dz = ankle.Z - socket.Z, l = Thigh + Shin - .004f; return ankle.Y + MathF.Sqrt(Math.Max(.01f, l * l - dx * dx - dz * dz)); }
        hip.Y = Math.Min(hip.Y, Math.Min(Hold(lf.ankle, hip - right * HipW), Hold(rf.ankle, hip + right * HipW)));
        j.Pelvis = hip; j.LHip = hip - right * HipW; j.RHip = hip + right * HipW;
        j.LAnkle = lf.ankle; j.RAnkle = rf.ankle;
        // knees go the way the foot points: twisting the feet in and out is what opens and closes them
        j.LKnee = Bend(j.LHip, ref j.LAnkle, Thigh, Shin, Vector3.Normalize(lf.dir * .75f + fwd * .45f - right * .12f));
        j.RKnee = Bend(j.RHip, ref j.RAnkle, Thigh, Shin, Vector3.Normalize(rf.dir * .75f + fwd * .45f + right * .12f));
        j.LHeel = lf.heel; j.LToe = lf.toe; j.RHeel = rf.heel; j.RToe = rf.toe;
        // up the back: leaning and bowing, the chest turned against the hips
        float cf = face + p.Twist; var cFwd = Yaw(Vector3.UnitZ, cf); var cRight = Yaw(Vector3.UnitX, cf);
        var spine = Vector3.Normalize(Vector3.UnitY + right * MathF.Tan(p.Lean) + fwd * MathF.Tan(p.Bow));
        j.Chest = hip + spine * (Torso - .03f); j.Neck = hip + spine * Torso;
        cRight = Vector3.Normalize(cRight - spine * Vector3.Dot(cRight, spine)); cFwd = Vector3.Normalize(Vector3.Cross(cRight, spine)); 
        if (Vector3.Dot(cFwd, Yaw(Vector3.UnitZ, cf)) < 0) cFwd = -cFwd;
        j.LSh = j.Chest - cRight * ShoulderW; j.RSh = j.Chest + cRight * ShoulderW;
        // the head looks where he's going more than the chest does
        var hFwd = Yaw(Vector3.UnitZ, p.Turn + (p.Hips + p.Twist) * .35f + p.Look);
        var up2 = Vector3.Normalize(Vector3.UnitY + spine * .8f + hFwd * (p.Nod * .9f));
        j.Head = j.Neck + up2 * (.022f + HeadR);
        Vector3 Hand(Vector3 h) => j.Chest + cRight * h.X + spine * h.Y + cFwd * h.Z;
        j.LHand = Hand(p.LH); j.RHand = Hand(p.RH);
        j.LElbow = Bend(j.LSh, ref j.LHand, Upper, Fore, Vector3.Normalize(-spine * .8f - cRight * .75f - cFwd * .55f));
        j.RElbow = Bend(j.RSh, ref j.RHand, Upper, Fore, Vector3.Normalize(-spine * .8f + cRight * .75f - cFwd * .55f));
        return j;
    }

    /* ---------- drawing ---------- */
    static readonly Color Green = Color.Parse("#35f58a"), Purple = Color.Parse("#a94dff");
    static Color Mix(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
    static Color Fade(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
    readonly List<(Vector3 l, Vector3 r, double dt)> trail = new(); const int TrailMax = 16;

    /// the camera: a little above the floor, looking slightly down, so there's a near and a far
    const float Dist = 3.1f, Tilt = .2f;
    static readonly float TC = MathF.Cos(Tilt), TS = MathF.Sin(Tilt);
    double cx, floorY, size;
    /// where a point is on screen, how big things are there, and how near
    (Point at, double scale, float near) See(Vector3 v) {
        // turned about the middle of the floor
        float y = v.Y * TC - v.Z * TS, z = v.Y * TS + v.Z * TC;
        double s = Dist / (Dist - z) * size;
        return (new(cx + v.X * s, floorY - y * s), s, z);
    }

    public void Draw(DrawingContext dc, double x, double floor, double tall, double W, double H, float kick) {
        cx = x; floorY = floor; size = tall;
        Stage(dc, W, H, kick);
        var bones = Bones(body);
        // his reflection in the floor, fading out with height
        using (dc.PushGeometryClip(Ring(StageR))) using (dc.PushOpacity(.24 + .06 * kick)) foreach (var b in bones.OrderBy(b => b.Near)) if (Math.Min(b.A.Y, b.B.Y) < .34f) {
            var m = b with { A = b.A with { Y = -b.A.Y }, B = b.B with { Y = -b.B.Y } };
            using (dc.PushOpacity(Math.Clamp(1 - (b.A.Y + b.B.Y) / .62, 0, 1))) Tube(dc, m, false);
        }
        // a soft shadow under the hips and each foot (tighter and darker the closer it is to the floor)
        Shade(dc, body.Pelvis, .15f, .34); Shade(dc, (body.LHeel + body.LToe) / 2, .062f, .75); Shade(dc, (body.RHeel + body.RToe) / 2, .062f, .75);
        Trails(dc, kick);
        // the glow round him, then him, from the back forwards
        foreach (var b in bones) Glow(dc, b, kick);
        foreach (var b in bones.OrderBy(b => b.Near)) Tube(dc, b, true);
    }

    const float StageR = .78f;
    /// a circle on the floor
    StreamGeometry Ring(float rad, float y = 0) {
        var g = new StreamGeometry(); using var c = g.Open();
        for (int i = 0; i <= 64; i++) { double a = i * Math.PI / 32; var p = See(new((float)Math.Cos(a) * rad, y, (float)Math.Sin(a) * rad)).at; if (i == 0) c.BeginFigure(p, true); else c.LineTo(p); }
        c.EndFigure(true); return g;
    }
    void Stage(DrawingContext dc, double W, double H, float kick) {
        // light coming down from behind him
        var mid = See(new(0, .55f, -.4f)).at; double r = size * (.95 + .05 * kick);
        dc.DrawEllipse(new RadialGradientBrush { GradientStops = { new(Fade(Purple, .2 + .1 * kick), 0), new(Fade(Mix(Purple, Green, .3), .07 + .04 * kick), .5), new(Fade(Purple, 0), 1) } }, null, mid, r * 1.25, r);
        // the stage: a round floor, brighter in the middle, with rings and spokes running away into the distance
        const float R = StageR;
        var disc = Ring(R);
        dc.DrawGeometry(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#2a1640"), 0), new(Color.Parse("#0a0612"), 1) } }, null, Ring(R, -.035f)); // its edge
        dc.DrawGeometry(new RadialGradientBrush { GradientStops = { new(Mix(Color.Parse("#1d1230"), Purple, .12 + .16 * kick), 0), new(Color.Parse("#120a20"), .6), new(Color.Parse("#0b0714"), 1) } }, null, disc);
        for (int i = 1; i < 4; i++) dc.DrawGeometry(null, new Pen(new SolidColorBrush(Fade(i % 2 == 0 ? Green : Purple, .1 + .16 * kick)), 1), Ring(R * i / 4));
        for (int i = 0; i < 12; i++) { float a = i * MathF.PI / 6; dc.DrawLine(new Pen(new SolidColorBrush(Fade(Purple, .07)), 1), See(new(MathF.Cos(a) * R * .25f, 0, MathF.Sin(a) * R * .25f)).at, See(new(MathF.Cos(a) * R, 0, MathF.Sin(a) * R)).at); }
        // the lit rim: white at the front, where his line used to be
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Fade(Colors.White, .08 + .08 * kick)), size * .02), disc);
        dc.DrawGeometry(null, new Pen(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new(Fade(Purple, .55), 0), new(Fade(Colors.White, .92), 1) } }, Math.Max(1.4, size * .005)), disc);
    }
    void Shade(DrawingContext dc, Vector3 v, float r, double dark) {
        var (p, s, _) = See(new(v.X, 0, v.Z)); double up = Math.Max(0, v.Y - .03) * 1.6, rr = (r + up * .12) * s;
        dc.DrawEllipse(new RadialGradientBrush { GradientStops = { new(Color.FromArgb((byte)(255 * dark * Math.Exp(-up * 2.2)), 0, 0, 0), 0), new(Color.FromArgb((byte)(130 * dark * Math.Exp(-up * 2.2)), 0, 0, 0), .55), new(Color.FromArgb(0, 0, 0, 0), 1) } }, null, p, rr, rr * .34);
    }
    /// light left behind by his feet: the shapes he's cutting
    void Trails(DrawingContext dc, float kick) {
        for (int side = 0; side < 2; side++) for (int i = 1; i < trail.Count; i++) {
            var a = side == 0 ? trail[i - 1].l : trail[i - 1].r; var b = side == 0 ? trail[i].l : trail[i].r;
            float far = (b - a).Length(); if (far < .003f || far > .3f) continue;
            double k = (double)i / trail.Count; var pa = See(a); var pb = See(b);
            dc.DrawLine(new Pen(new SolidColorBrush(Fade(side == 0 ? Green : Purple, k * k * (.28 + .25 * kick) * dancing)), pb.scale * .034 * k, lineCap: PenLineCap.Round), pa.at, pb.at);
        }
    }

    sealed record Bone(Vector3 A, Vector3 B, float Ra, float Rb, Color Ca, Color Cb, bool Ball = false, float Bias = 0) { public float Near => ((A.Y + B.Y) * TS + (A.Z + B.Z) * TC) / 2 + Bias; }
    static List<Bone> Bones(Body j) {
        var m1 = Color.Parse("#22c3e6"); var m2 = Color.Parse("#7a62ff"); // (green to purple by way of blue: straight there is grey)
        const float T = .0245f;
        return new() {
            new(j.LHip, j.LKnee, T * 1.12f, T, Green, m1), new(j.LKnee, j.LAnkle, T, T * .82f, m1, m2), new(j.LHeel, j.LToe, T * .92f, T * 1.04f, Purple, Purple, Bias: .004f),
            new(j.RHip, j.RKnee, T * 1.12f, T, Green, m1), new(j.RKnee, j.RAnkle, T, T * .82f, m1, m2), new(j.RHeel, j.RToe, T * .92f, T * 1.04f, Purple, Purple, Bias: .004f),
            new(j.LHip, j.RHip, T * 1.12f, T * 1.12f, Green, Green), new(j.Pelvis, j.Chest, T * 1.15f, T * 1.35f, Green, Green), new(j.LSh, j.RSh, T, T, Green, Green),
            new(j.Chest, j.Neck + (j.Head - j.Neck) * .35f, T * 1.1f, T * .85f, Green, Green),
            new(j.LSh, j.LElbow, T, T * .88f, Green, m1), new(j.LElbow, j.LHand, T * .88f, T * .76f, m1, m2), new(j.LHand, j.LHand, T * 1.2f, T * 1.2f, Purple, Purple, true, .004f),
            new(j.RSh, j.RElbow, T, T * .88f, Green, m1), new(j.RElbow, j.RHand, T * .88f, T * .76f, m1, m2), new(j.RHand, j.RHand, T * 1.2f, T * 1.2f, Purple, Purple, true, .004f),
            new(j.Head, j.Head, HeadR, HeadR, Green, Green, true) };
    }
    /// a rounded tube between two discs of different sizes (nearer is bigger)
    static StreamGeometry Capsule(Point a, double ra, Point b, double rb) {
        double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
        double ang = Math.Atan2(dy, dx), t = Math.Acos(Math.Clamp((ra - rb) / Math.Max(d, 1e-6), -1, 1)); // where a line touches both
        Point On(Point c, double r, double x) => new(c.X + Math.Cos(x) * r, c.Y + Math.Sin(x) * r);
        var g = new StreamGeometry(); using var o = g.Open();
        o.BeginFigure(On(a, ra, ang + t), true);
        o.ArcTo(On(a, ra, ang - t), new Size(ra, ra), 0, t < Math.PI / 2 ? true : false, SweepDirection.Clockwise);
        o.LineTo(On(b, rb, ang - t));
        o.ArcTo(On(b, rb, ang + t), new Size(rb, rb), 0, t < Math.PI / 2 ? false : true, SweepDirection.Clockwise);
        o.EndFigure(true); return g;
    }
    void Glow(DrawingContext dc, Bone b, float kick) {
        var a = See(b.A); var c = See(b.B); double al = .022 + .035 * kick;
        if (b.Ball) { double r = b.Ra * a.scale * 1.7; dc.DrawEllipse(new RadialGradientBrush { GradientStops = { new(Fade(b.Ca, al * 7), .4), new(Fade(b.Ca, 0), 1) } }, null, a.at, r, r); return; }
        var ink = new SolidColorBrush(Fade(Mix(b.Ca, b.Cb, .5), al));
        for (int i = 0; i < 5; i++) dc.DrawLine(new Pen(ink, a.scale * b.Ra * (2.6 + i * .75), lineCap: PenLineCap.Round), a.at, c.at);
    }
    void Tube(DrawingContext dc, Bone b, bool full) {
        var a = See(b.A); var c = See(b.B); double ra = b.Ra * a.scale, rb = b.Rb * c.scale;
        double dx = c.at.X - a.at.X, dy = c.at.Y - a.at.Y, d = Math.Sqrt(dx * dx + dy * dy);
        // things further back are a little darker
        double back = Math.Clamp(.12 - b.Near * .75, 0, .42); Color Dim(Color x) => Mix(x, Color.Parse("#0a0616"), back);
        var edge = full ? new Pen(new SolidColorBrush(Color.FromArgb(190, 6, 3, 12)), Math.Max(.8, size * .0035)) : null;
        if (b.Ball || d < Math.Abs(ra - rb) + .5) {
            // a ball: lit from the upper left, purple light catching it from behind on the right
            double r = Math.Max(ra, rb); var at = ra >= rb ? a.at : c.at; var col = Dim(b.Ca);
            dc.DrawEllipse(new RadialGradientBrush { Center = new RelativePoint(.36, .3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.36, .3, RelativeUnit.Relative), RadiusX = new RelativeScalar(.78, RelativeUnit.Relative), RadiusY = new RelativeScalar(.78, RelativeUnit.Relative),
                GradientStops = { new(Mix(col, Colors.White, .72), 0), new(Mix(col, Colors.White, .2), .2), new(col, .45), new(Mix(col, Colors.Black, .62), .86), new(Mix(col, Purple, .55), 1) } }, edge, at, r, r);
            return;
        }
        var shape = Capsule(a.at, ra, c.at, rb);
        RelativePoint Abs(double x, double y) => new(x, y, RelativeUnit.Absolute);
        // its colour along its length...
        dc.DrawGeometry(new LinearGradientBrush { StartPoint = Abs(a.at.X, a.at.Y), EndPoint = Abs(c.at.X, c.at.Y), GradientStops = { new(Dim(b.Ca), 0), new(Dim(b.Cb), 1) } }, edge, shape);
        // ...and round it: the light's from the upper left, so whichever side faces that is the lit one
        double nx = -dy / d, ny = dx / d, w = Math.Max(ra, rb); if (nx * -.55 + ny * -.83 < 0) { nx = -nx; ny = -ny; }
        double mx = (a.at.X + c.at.X) / 2, my = (a.at.Y + c.at.Y) / 2;
        dc.DrawGeometry(new LinearGradientBrush { StartPoint = Abs(mx + nx * w, my + ny * w), EndPoint = Abs(mx - nx * w, my - ny * w),
            GradientStops = { new(Color.FromArgb(40, 0, 0, 0), 0), new(Color.FromArgb(60, 255, 255, 255), .14), new(Color.FromArgb(190, 255, 255, 255), .28), new(Color.FromArgb(40, 255, 255, 255), .44), new(Color.FromArgb(40, 0, 0, 0), .6), new(Color.FromArgb(165, 0, 0, 0), .9), new(Color.FromArgb(120, Purple.R, Purple.G, Purple.B), 1) } }, null, shape);
    }
}
