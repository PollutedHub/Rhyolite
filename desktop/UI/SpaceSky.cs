using SkiaSharp;
namespace Rhyolite.UI;

/// The Space theme's sky, drawn by the graphics card every frame (one shader): a slow turn round the whole sky with
/// TON 618 (a quasar's black hole: its accretion disk bent over and under it by its gravity, a photon ring, the stars
/// and a nebula behind it lensed into arcs, and jets), far-off planets lit from the side (a ringed gas giant and its
/// moon, an ice giant, a small red one), a big spiral galaxy, nebulae, the Milky Way with its dust lanes, thousands
/// of stars and tiny far galaxies. Only on the graphics card: drawn by the CPU (software drawing) it would be far too
/// slow, so then the older pictures (SpaceArt) are used instead.
static class SpaceSky {
    static SKRuntimeEffect? effect;
    static volatile int state; // 0: not tried yet, 1: works, -1: can't here
    public static bool Works => state == 1;
    public static bool Failed => state == -1;

    /// draws the sky over (0, 0, w, h); false when it can't be drawn here (then nothing was drawn)
    public static bool Draw(SKCanvas c, GRContext? gpu, float w, float h, float time, float yaw, float pitch, float roll) {
        if (state == -1) return false;
        if (gpu == null) { Give(null); return false; } // (normal with software drawing: nothing to report)
        try {
            if (effect == null) {
                effect = SKRuntimeEffect.Create(Source, out var errors);
                if (effect == null) { Give("shader: " + errors); return false; }
            }
            if (state == 0) {
                // the first time: draw a few pixels off screen and check they came out (a graphics driver that can't
                // build the shader draws nothing, without saying so)
                using var test = SKSurface.Create(gpu, false, new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul));
                if (test == null) { Give("no off-screen surface"); return false; }
                using (var ts = Shader(8, 8, 1, 0, 0, 0)) using (var tp = new SKPaint { Shader = ts }) test.Canvas.DrawRect(0, 0, 8, 8, tp);
                test.Canvas.Flush();
                using var bmp = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul));
                if (!test.ReadPixels(bmp.Info, bmp.GetPixels(), bmp.RowBytes, 0, 0) || bmp.GetPixel(4, 4).Alpha == 0) { Give("the graphics card drew nothing"); return false; }
                state = 1;
            }
            using var sh = Shader(w, h, time, yaw, pitch, roll);
            using var p = new SKPaint { Shader = sh };
            c.DrawRect(0, 0, w, h, p);
            return true;
        } catch (Exception e) { Give(e.Message); return false; }
    }
    static SKShader Shader(float w, float h, float time, float yaw, float pitch, float roll) {
        var u = new SKRuntimeEffectUniforms(effect!);
        u["iRes"] = new[] { w, h };
        u["iTime"] = time;
        u["uCam"] = new[] { yaw, pitch, roll };
        u["uFov"] = 0.42f;
        return effect!.ToShader(true, u);
    }
    static void Give(string? why) {
        if (state == -1) return;
        state = -1;
        // a background note in the logs (3: kept running), not a crash
        if (why != null) try { Rhyolite.Program.LogCrash(3, "space sky: using the older pictures", new Exception(why)); } catch { }
    }

    // (Skia's shader language here is older: no smoothstep or two-value atan, so it has its own ss and at2)
    const string Source = """
// Rhyolite Space theme: deep space, drawn on the GPU every frame.
// A slow pan round the sky: TON 618 (a quasar's black hole: a lensed accretion disk, photon ring and jets), far-off
// planets lit from the side, a spiral galaxy, nebulae, the Milky Way with its dust lanes, and stars of every colour.
uniform float2 iRes;     // pixels
uniform float iTime;     // seconds
uniform float3 uCam;     // yaw, pitch, roll (radians)
uniform float uFov;      // half the view's height, as a tangent

const float PI = 3.14159265;
// (this Skia's shader language has no smoothstep or two-value atan)
float ss(float a, float b, float x) { float t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }
float at2(float y, float x) {
    if (abs(x) < 1e-6) return y >= 0.0 ? PI * 0.5 : -PI * 0.5;
    float a = atan(y / x);
    if (x < 0.0) a += y >= 0.0 ? PI : -PI;
    return a;
}

/* ---------- noise ---------- */
float hash13(float3 p3) { p3 = fract(p3 * 0.1031); p3 += dot(p3, p3.zyx + 31.32); return fract((p3.x + p3.y) * p3.z); }
float3 hash33(float3 p3) { p3 = fract(p3 * float3(0.1031, 0.1030, 0.0973)); p3 += dot(p3, p3.yxz + 33.33); return fract((p3.xxy + p3.yxx) * p3.zyx); }
float hash12(float2 p) { float3 p3 = fract(float3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
float noise3(float3 x) {
    float3 i = floor(x); float3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    return mix(mix(mix(hash13(i), hash13(i + float3(1, 0, 0)), f.x), mix(hash13(i + float3(0, 1, 0)), hash13(i + float3(1, 1, 0)), f.x), f.y),
               mix(mix(hash13(i + float3(0, 0, 1)), hash13(i + float3(1, 0, 1)), f.x), mix(hash13(i + float3(0, 1, 1)), hash13(i + float3(1, 1, 1)), f.x), f.y), f.z);
}
float noise2(float2 x) {
    float2 i = floor(x); float2 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash12(i), hash12(i + float2(1, 0)), f.x), mix(hash12(i + float2(0, 1)), hash12(i + float2(1, 1)), f.x), f.y);
}
float fbm3(float3 p) {
    float s = 0.0; float a = 0.5;
    for (int i = 0; i < 5; i++) { s += a * noise3(p); p = p * 2.03 + float3(1.7, 9.2, 3.1); a *= 0.5; }
    return s;
}
float fbm2(float2 p) {
    float s = 0.0; float a = 0.5;
    for (int i = 0; i < 6; i++) { s += a * noise2(p); p = float2(p.x * 1.6 - p.y * 1.2, p.x * 1.2 + p.y * 1.6) + float2(3.1, 1.7); a *= 0.5; }
    return s;
}

/* ---------- colour of hot things (blackbody, Kelvin) ---------- */
float3 blackbody(float t) {
    t = clamp(t, 1000.0, 40000.0) / 100.0;
    float r = t <= 66.0 ? 1.0 : clamp(1.293 * pow(t - 60.0, -0.1332), 0.0, 1.0);
    float g = t <= 66.0 ? clamp(0.3901 * log(t) - 0.6318, 0.0, 1.0) : clamp(1.1298 * pow(t - 60.0, -0.0755), 0.0, 1.0);
    float b = t >= 66.0 ? 1.0 : (t <= 19.0 ? 0.0 : clamp(0.5432 * log(t - 10.0) - 1.1962, 0.0, 1.0));
    return float3(r, g, b);
}

/* ---------- where things are (directions on the sky) ---------- */
float3 dirOf(float yaw, float pitch) { return float3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch)); }
// a frame on the sky around a direction: (t1, t2) span the plane facing it
float3 tangentOf(float3 c) { return normalize(cross(abs(c.y) > 0.95 ? float3(1, 0, 0) : float3(0, 1, 0), c)); }

/* ---------- stars ---------- */
float3 starColor(float h) {
    // mostly white / yellow, some blue giants and orange-red dwarfs
    return h < 0.12 ? float3(0.62, 0.74, 1.0) : h < 0.35 ? float3(0.82, 0.88, 1.0) : h < 0.65 ? float3(1.0, 0.98, 0.95)
         : h < 0.85 ? float3(1.0, 0.88, 0.70) : float3(1.0, 0.70, 0.50);
}
// the sky as the six faces of a cube: a direction's face, and where on it (-1..1). Stars sit in a square grid on
// each face, each one well inside its own square, so a star's glow is never cut off by the grid
float3 faceUV(float3 d) {
    float3 a = abs(d);
    if (a.x >= a.y && a.x >= a.z) return float3(d.y / a.x, d.z / a.x, d.x > 0.0 ? 0.0 : 1.0);
    if (a.y >= a.z) return float3(d.x / a.y, d.z / a.y, d.y > 0.0 ? 2.0 : 3.0);
    return float3(d.x / a.z, d.y / a.z, d.z > 0.0 ? 4.0 : 5.0);
}
float3 faceDir(float2 uv, float f) {
    float s = (f == 0.0 || f == 2.0 || f == 4.0) ? 1.0 : -1.0;
    float3 v = f < 1.5 ? float3(s, uv.x, uv.y) : f < 3.5 ? float3(uv.x, s, uv.y) : float3(uv.x, uv.y, s);
    return normalize(v);
}
// one layer: cells across a face; chance of a star in a cell; how bright; the most a glow may reach, in pixels
float3 stars(float3 d, float3 fu, float cells, float chance, float bright, float pa, float seed, float3 rt, float3 up, float big) {
    float2 g = (fu.xy * 0.5 + 0.5) * cells;
    float2 c = floor(g);
    float3 key = float3(c, fu.z * 37.0 + seed);
    float3 h = hash33(key);
    if (h.x > chance) return float3(0.0);
    float jit = big > 0.5 ? 0.36 : 0.7;
    float2 suv = (c + 0.5 - jit * 0.5 + jit * hash33(key + 17.0).xy) / cells * 2.0 - 1.0;
    float3 o = d - faceDir(suv, fu.z);
    float r = length(o) / pa;                                                    // pixels from the star
    float m = big > 0.5 ? 1.0 + pow(h.y, 2.0) * 3.0 : pow(h.y, 6.0) * 1.6 + h.y * 0.18 + 0.03;
    float tw = 0.88 + 0.12 * sin(iTime * (1.0 + h.z * 3.0) + h.z * 40.0);
    float3 sc = starColor(hash13(key + 5.0));
    float core = exp(-r * r / (0.5 + m * 0.35));
    float3 col = sc * core * m * bright * tw;
    if (big > 0.5) {                                                             // the few bright ones: a glow and spikes
        float ox = abs(dot(o, rt)) / pa; float oy = abs(dot(o, up)) / pa;
        float sp = exp(-ox / (4.0 + m * 5.0)) * exp(-oy * oy * 1.2) + exp(-oy / (4.0 + m * 5.0)) * exp(-ox * ox * 1.2);
        col += sc * (exp(-r / (2.0 + m * 1.6)) * 0.22 + sp * 0.16) * m * bright * tw * ss(55.0, 28.0, r);
    }
    return col;
}
/* ---------- the Milky Way ---------- */
const float3 GAL_N = float3(0.32, 0.88, -0.35);   // the galaxy's plane (as seen from here)
float milkyWay(float3 d, out float3 col) {
    float3 n = normalize(GAL_N);
    float b = dot(d, n);                                        // how far off the plane
    float3 gc = normalize(cross(n, float3(0.0, 0.0, 1.0)));     // towards the galaxy's centre
    float3 d2 = normalize(d - n * b);
    float l = acos(clamp(dot(d2, gc), -1.0, 1.0));              // how far round from the centre
    float band = exp(-b * b / 0.018);
    float bulge = exp(-b * b / 0.03 - l * l / 0.35);
    col = float3(0.0);
    if (band + bulge < 0.01) return 0.0;
    float cl = fbm3(d * 5.0);
    float fine = fbm3(d * 22.0 + 4.0);
    float lanes = ss(0.42, 0.72, fbm3(d * 9.0 + float3(7.0, 1.0, 3.0)) + 0.25 * fine) * exp(-b * b / 0.004);
    float glow = band * (0.25 + 0.9 * cl * cl) + bulge * (0.9 + 1.2 * cl);
    glow *= 0.75 + 0.5 * fine;
    float3 c = mix(float3(0.42, 0.52, 0.85), float3(1.0, 0.78, 0.52), clamp(bulge * 1.6, 0.0, 1.0));
    col = c * glow * (1.0 - 0.92 * lanes) * 0.11;
    // red glowing gas here and there along the plane
    col += float3(0.85, 0.15, 0.25) * ss(0.62, 0.8, fbm3(d * 14.0 + 11.0)) * band * 0.06 * (1.0 - lanes);
    return clamp(band * (0.5 + cl) + bulge, 0.0, 2.0) * (1.0 - 0.8 * lanes);  // how crowded with stars it is here
}

/* ---------- a nebula: glowing gas lit by young stars, with dark dust ---------- */
float3 nebula(float3 d, float3 c, float rad, float3 cA, float3 cB, float seed) {
    float k = dot(d, c);
    if (k < cos(rad)) return float3(0.0);
    float3 t1 = tangentOf(c); float3 t2 = cross(c, t1);
    float2 q = float2(dot(d, t1), dot(d, t2)) / sin(rad);
    float fall = ss(1.0, 0.15, length(q * float2(1.0, 1.35)));
    if (fall <= 0.0) return float3(0.0);
    float2 w = float2(fbm2(q * 2.2 + seed), fbm2(q * 2.2 + seed + 5.2));
    float n1 = fbm2(q * 3.0 + w * 2.4 + float2(iTime * 0.004, 0.0) + seed);
    float n2 = fbm2(q * 4.5 - w * 1.8 + seed + 9.0);
    float dust = ss(0.48, 0.72, fbm2(q * 6.0 + w * 3.0 + seed + 2.0));
    float a = pow(clamp(n1, 0.0, 1.0), 3.2) * 2.6;
    float b = pow(clamp(n2, 0.0, 1.0), 3.6) * 2.2;
    float rims = pow(ss(0.4, 0.75, n1) * (1.0 - ss(0.75, 0.9, n1)), 2.0);
    float3 col = cA * a * 1.0 + cB * b * (0.4 + 0.6 * ss(0.2, 0.9, 1.0 - length(q))) + float3(1.0, 0.85, 0.7) * rims * 0.25;
    return col * fall * fall * (1.0 - 0.85 * dust) * 0.55;
}

/* ---------- a spiral galaxy, seen at a slant ---------- */
float3 spiral(float3 d, float3 c, float rad, float tilt, float turn, float seed) {
    float k = dot(d, c);
    if (k < cos(rad * 1.2)) return float3(0.0);
    float3 t1 = tangentOf(c); float3 t2 = cross(c, t1);
    float2 q = float2(dot(d, t1), dot(d, t2)) / sin(rad);
    q = float2(q.x * cos(turn) - q.y * sin(turn), q.x * sin(turn) + q.y * cos(turn));
    q.y /= tilt;                                                      // seen at a slant: squashed
    float r = length(q); float th = at2(q.y, q.x);
    if (r > 1.25) return float3(0.0);
    float ph = 2.0 * th - log(r + 0.02) * 4.2 + fbm2(q * 6.0 + seed) * 1.5;
    float arm = pow(0.5 + 0.5 * cos(ph), 3.0);
    float disk = exp(-r * 3.6);
    float bulge = exp(-r * r * 55.0);
    float lane = pow(0.5 + 0.5 * cos(ph + 0.9), 8.0) * ss(0.05, 0.25, r) * exp(-r * 2.0);
    float knots = ss(0.62, 0.85, fbm2(q * 22.0 + seed)) * arm * disk;
    float grain = 0.7 + 0.6 * fbm2(q * 30.0 + seed + 3.0);
    float3 col = float3(0.55, 0.68, 1.0) * (disk + exp(-r * 1.6) * 0.25) * (0.2 + arm * 1.6) * grain
               + float3(1.0, 0.82, 0.58) * (bulge * 3.0 + exp(-r * 9.0) * 0.6)
               + float3(1.0, 0.35, 0.55) * knots * 1.4;
    col *= 1.0 - 0.75 * lane;
    return col * ss(1.25, 0.6, r) * 0.55;
}

/* ---------- far-away galaxies: tiny smudges everywhere (like the Hubble Deep Field) ---------- */
float3 farGalaxies(float3 d, float3 fu, float pa, float3 rt, float3 up) {
    float cells = 36.0;
    float2 g = (fu.xy * 0.5 + 0.5) * cells; float2 c = floor(g);
    float3 key = float3(c, fu.z * 37.0 + 91.0);
    float3 h = hash33(key);
    if (h.x > 0.3) return float3(0.0);
    float2 guv = (c + 0.4 + 0.2 * hash33(key + 13.0).xy) / cells * 2.0 - 1.0;
    float3 o = d - faceDir(guv, fu.z);
    float2 q = float2(dot(o, rt), dot(o, up)) / pa;                  // pixels
    float a = h.y * 6.283; q = float2(q.x * cos(a) - q.y * sin(a), q.x * sin(a) + q.y * cos(a));
    float size = 1.2 + pow(h.z, 3.0) * 4.5;
    float e = 0.25 + 0.75 * hash13(key + 4.0);
    float r = length(float2(q.x, q.y / e)) / size;
    if (r > 3.0) return float3(0.0);
    float th = at2(q.y / e, q.x);
    float arms = h.z > 0.55 ? 0.55 + 0.45 * cos(2.0 * th - log(r + 0.05) * 3.5) : 1.0;
    float3 col = mix(float3(1.0, 0.82, 0.62), float3(0.62, 0.72, 1.0), hash13(key + 8.0));
    return col * (exp(-r * r * 5.0) * 0.45 + exp(-r * 1.8) * 0.12 * arms) * (0.3 + 0.7 * h.z) * 0.45 * ss(3.0, 2.0, r);
}

/* ---------- everything far away, in one direction ---------- */
float3 sky(float3 d, float pa, float3 rt, float3 up) {
    float3 mw; float crowd = milkyWay(d, mw);
    float3 col = mw;
    col += nebula(d, normalize(dirOf(0.18, 0.1)), 0.5, float3(0.3, 0.15, 0.75), float3(0.1, 0.45, 0.8), 41.0) * 0.55;
    col += nebula(d, normalize(dirOf(2.35, 0.18)), 0.42, float3(0.95, 0.16, 0.32), float3(0.12, 0.62, 0.72), 3.0);
    col += nebula(d, normalize(dirOf(4.55, -0.22)), 0.36, float3(0.35, 0.22, 0.95), float3(0.95, 0.45, 0.25), 17.0);
    col += nebula(d, normalize(dirOf(5.6, 0.34)), 0.24, float3(0.2, 0.75, 0.55), float3(0.9, 0.2, 0.55), 29.0) * 0.8;
    col += spiral(d, normalize(dirOf(3.3, -0.06)), 0.33, 0.34, 0.5, 5.0) * 1.3;
    col += spiral(d, normalize(dirOf(5.05, 0.22)), 0.06, 0.8, 2.1, 11.0) * 0.8;
    float3 fu = faceUV(d);
    float cw = clamp(crowd, 0.0, 1.0);
    col += farGalaxies(d, fu, pa, rt, up);
    col += stars(d, fu, 7.0, 0.22, 0.8, pa, 1.0, rt, up, 1.0);
    col += stars(d, fu, 34.0, 0.35 + 0.3 * cw, 0.9, pa, 2.0, rt, up, 0.0);
    col += stars(d, fu, 70.0, 0.3 + 0.55 * cw, 0.6, pa, 3.0, rt, up, 0.0);
    col += stars(d, fu, 130.0, 0.15 + 0.75 * cw, 0.38, pa, 4.0, rt, up, 0.0);
    col += stars(d, fu, 210.0, 0.05 + 0.8 * cw, 0.25, pa, 5.0, rt, up, 0.0);
    return col;
}

/* ---------- planets, far off, lit from the side ---------- */
// kind: 0 banded gas giant (rings), 1 ice giant, 2 rocky moon. Returns colour, and how much it covers (alpha)
float4 planet(float3 rd, float3 P, float R, float3 ax, float3 L, float kind, float3 cA, float3 cB, float ringIn, float ringOut) {
    float bq = dot(rd, P); float cq = dot(P, P) - R * R; float hq = bq * bq - cq;
    float tS = hq > 0.0 ? bq - sqrt(hq) : -1.0;
    float4 res = float4(0.0);
    // the atmosphere's thin lit edge, just outside the planet
    float closest = length(P - rd * bq) / R;
    if (kind < 1.5 && closest > 1.0) {
        float3 nE = normalize(rd * bq - P);
        float lit = ss(-0.25, 0.5, dot(nE, L));
        res.rgb += mix(cB, float3(0.6, 0.8, 1.0), 0.4) * exp(-(closest - 1.0) * 40.0) * lit * 0.55;
    }
    if (tS > 0.0) {
        float3 X = rd * tS; float3 n = (X - P) / R;
        float lat = dot(n, ax);
        float3 e1 = normalize(cross(ax, float3(0.31, 0.2, 0.93))); float3 e2 = cross(ax, e1);
        float spin = iTime * (kind < 0.5 ? 0.012 : 0.006);
        float lon = at2(dot(n, e2), dot(n, e1)) + spin;
        float3 surf;
        if (kind < 0.5) {            // gas giant: bands with storms swirling in them
            float3 q = float3(cos(lon) * 2.0, lat * 12.0, sin(lon) * 2.0);
            float turb = fbm3(q * float3(1.0, 0.35, 1.0) + float3(0.0, fbm3(q * 1.7) * 2.0, 0.0));
            float bands = 0.5 + 0.5 * sin(lat * 26.0 + turb * 4.0);
            surf = mix(cA, cB, bands) * (0.75 + 0.5 * turb);
            float storm = exp(-pow((lat + 0.32) * 9.0, 2.0) - pow(sin((lon - 1.2) * 0.5) * 7.0, 2.0));
            surf = mix(surf, float3(0.85, 0.42, 0.25), storm * 0.8);
        } else if (kind < 1.5) {     // ice giant: smooth, faint bands, a dark spot
            float t = fbm3(float3(cos(lon), lat * 7.0, sin(lon)) * 1.5);
            surf = mix(cA, cB, 0.5 + 0.5 * sin(lat * 14.0 + t * 2.0)) * (0.9 + 0.2 * t);
        } else {                     // rock: grey with craters
            float t = fbm3(n * 5.0); float cr = ss(0.55, 0.65, fbm3(n * 11.0 + 3.0));
            surf = mix(cA, cB, t) * (1.0 - 0.35 * cr);
        }
        float diff = max(dot(n, L), 0.0);
        float term = ss(-0.06, 0.35, dot(n, L));                // soft edge between day and night
        float fres = pow(1.0 - max(dot(n, -rd), 0.0), 3.0);
        float3 col = surf * (diff * 2.1 * term + 0.006);
        if (kind < 1.5) col += mix(cB, float3(0.55, 0.75, 1.0), 0.4) * fres * ss(-0.2, 0.4, dot(n, L)) * 0.8; // haze at the rim
        // the shadow of the rings across it
        if (ringOut > 0.0) {
            float tr = dot(P - X, ax) / dot(L, ax);
            float3 rp = X + L * tr; float rr = length(rp - P) / R;
            if (tr > 0.0 && rr > ringIn && rr < ringOut) col *= 1.0 - 0.75 * (0.55 + 0.45 * noise2(float2(rr * 55.0, 0.5)));
        }
        res = float4(col, 1.0);
    }
    // rings: flat, banded, see-through; in front of or behind the planet
    if (ringOut > 0.0) {
        float tR = dot(P, ax) / dot(rd, ax);
        if (tR > 0.0) {
            float3 X = rd * tR; float rr = length(X - P) / R;
            if (rr > ringIn && rr < ringOut) {
                float u = (rr - ringIn) / (ringOut - ringIn);
                float dens = (0.55 + 0.45 * noise2(float2(rr * 55.0, 0.5))) * ss(0.0, 0.05, u) * ss(1.0, 0.92, u);
                dens *= 1.0 - 0.9 * ss(0.58, 0.6, u) * ss(0.66, 0.64, u);   // a gap
                float3 rc = mix(float3(0.78, 0.68, 0.55), float3(0.95, 0.9, 0.8), noise2(float2(rr * 13.0, 2.0)));
                // in the planet's shadow?
                float bs = dot(X - P, L); float3 cl = X - P - L * bs;
                float shadow = (bs < 0.0 && length(cl) < R) ? 0.05 : 1.0;
                float lit = 0.25 + 0.75 * abs(dot(ax, L));
                float a = clamp(dens * 0.9, 0.0, 0.92);
                float3 col = rc * lit * shadow * 1.5;
                if (tS < 0.0 || tR < tS) { res.rgb = mix(res.rgb, col, a); res.a = max(res.a, a); }
                else if (res.a < 1.0) { res.rgb = mix(col, res.rgb, res.a); res.a = max(res.a, a); }
            }
        }
    }
    return res;
}

/* ---------- TON 618: the black hole of a quasar ---------- */
const float BH_DIST = 46.0;     // in Schwarzschild radii
float3 bhCentre() { return dirOf(0.0, 0.06) * BH_DIST; }
float3 bhNormal() { return normalize(float3(0.2, 1.0, -0.13)); }

// the light of the accretion disk where a ray crosses it
float4 diskLight(float3 hp, float3 v, float3 N) {
    float rr = length(hp);
    if (rr < 2.6 || rr > 17.0) return float4(0.0);
    float3 b1 = normalize(cross(N, float3(0.0, 0.0, 1.0))); float3 b2 = cross(N, b1);
    float phi = at2(dot(hp, b2), dot(hp, b1));
    float omega = 2.2 * pow(rr, -1.5);                         // inner parts go round faster
    float ph = phi + iTime * omega;
    float3 nq = float3(rr * 1.6, cos(ph) * 4.0, sin(ph) * 4.0);
    float streak = fbm3(nq + float3(0.0, 0.0, rr * 0.3));
    streak = 0.35 + 1.1 * streak * streak + 0.4 * fbm3(nq * float3(3.0, 1.0, 1.0) + 7.0);
    float tn = pow(3.0 / rr, 0.75) * pow(max(1.0 - sqrt(2.9 / rr), 0.0), 0.25) * 1.9;     // how hot (peaks near the inside)
    float3 vel = normalize(cross(N, hp)) * clamp(sqrt(0.5 / max(rr - 1.0, 0.5)), 0.0, 0.62);
    float beta = length(vel);
    float g = sqrt(1.0 - beta * beta) / (1.0 - dot(vel, -normalize(v)));                   // Doppler: brighter and bluer coming towards you
    g *= sqrt(max(1.0 - 1.0 / rr, 0.04));                                                  // and redder climbing out of the hole
    float x = tn * g;                                                                      // how hot it looks from here
    float3 hot = x < 0.45 ? mix(float3(0.45, 0.06, 0.01), float3(1.0, 0.32, 0.04), x / 0.45)
               : x < 0.8 ? mix(float3(1.0, 0.32, 0.04), float3(1.0, 0.62, 0.16), (x - 0.45) / 0.35)
               : x < 1.15 ? mix(float3(1.0, 0.62, 0.16), float3(1.0, 0.86, 0.55), (x - 0.8) / 0.35)
               : mix(float3(1.0, 0.86, 0.55), float3(0.88, 0.93, 1.0), clamp((x - 1.15) / 0.5, 0.0, 1.0));
    float inten = tn * tn * pow(g, 3.0) * streak;
    float edge = ss(2.6, 3.3, rr) * ss(17.0, 9.0, rr);
    float3 col = hot * inten * edge * 2.4;
    float a = clamp(edge * (0.55 + 0.4 * streak) * ss(17.0, 6.0, rr) + edge * 0.3, 0.0, 0.97);
    return float4(col, a);
}

// follows a ray past the black hole (light bends round it: the disk behind shows above and below, and the stars
// behind are lensed), then looks at the sky where it ends up
float3 blackHole(float3 rd, float pa, float3 rt, float3 up, out float glowOut) {
    float3 C = bhCentre(); float3 N = bhNormal();
    float3 cd = normalize(C);
    float cosA = dot(rd, cd);
    glowOut = 0.0;
    float ang = acos(clamp(cosA, -1.0, 1.0));
    // far from it: only bent a little (worked out, not followed)
    if (ang > 0.75) {
        float bimp = BH_DIST * sin(ang);
        float alpha = (1.0 + cosA) / max(bimp, 1.0);
        float3 perp = normalize(cd - rd * cosA);
        return sky(normalize(rd * cos(alpha) + perp * sin(alpha)), pa, rt, up);
    }
    float3 pos = -C; float3 v = rd;
    float3 hv = cross(pos, v); float h2 = dot(hv, hv);
    float3 col = float3(0.0); float trans = 1.0;
    bool fell = false;
    for (int i = 0; i < 260; i++) {
        float r = length(pos);
        if (r < 1.0) { fell = true; break; }
        float dt = clamp(0.045 * r, 0.02, 2.5);
        float3 prev = pos;
        float3 acc = -1.5 * h2 * pos / (r * r * r * r * r);
        v += acc * dt; pos += v * dt;
        float s0 = dot(prev, N); float s1 = dot(pos, N);
        if (s0 * s1 < 0.0) {
            float3 hp = mix(prev, pos, s0 / (s0 - s1));
            float4 dl = diskLight(hp, v, N);
            col += trans * dl.rgb * dl.a; trans *= 1.0 - dl.a;
            if (trans < 0.02) break;
        }
        if (r > BH_DIST * 1.05 && dot(pos, v) > 0.0) break;
    }
    // a faint glow of light scattered round the disk
    float bimp = sqrt(h2);
    // (and a wide flare along the disk, like a camera lens catches it)
    float3 pc = pos / max(length(pos), 1.0);
    glowOut = exp(-bimp / 4.0) * 0.45 + exp(-bimp / 12.0) * 0.08;
    if (fell) return col;
    return col + trans * sky(normalize(v), pa, rt, up);
}

// the quasar's jets: thin beams of glowing plasma going out both ways from the poles
float3 jets(float3 rd) {
    float3 C = bhCentre(); float3 N = bhNormal();
    float3 col = float3(0.0);
    for (int k = 0; k < 2; k++) {
        float3 a = N * (k == 0 ? 1.0 : -1.0);
        // nearest points between the view ray (from 0) and the jet's line (from C)
        float3 w0 = -C; float b = dot(rd, a); float dd = dot(rd, w0); float e = dot(a, w0);
        float den = 1.0 - b * b;
        float s = (e - b * dd) / den;
        s = clamp(s, 2.0, 110.0);
        float3 pj = C + a * s; float3 pv = rd * max(dot(pj, rd), 0.0);
        float dist = length(pj - pv);
        float u = s / 110.0;
        float width = 0.25 + s * 0.045;
        float turb = fbm2(float2(s * 0.12 - iTime * 0.25, float(k) * 7.0));
        float knots = 0.35 + 0.9 * turb * turb + 0.35 * pow(0.5 + 0.5 * sin(s * 0.3 - iTime * 1.2), 6.0);
        float core = exp(-dist * dist / (width * width)) * pow(1.0 - u, 2.2) * knots;
        float sheath = exp(-dist / (width * 3.0)) * pow(1.0 - u, 2.6) * 0.2;
        float3 jc = mix(float3(0.75, 0.85, 1.0), float3(0.35, 0.45, 1.0), ss(0.0, 0.35, u));
        col += (jc * core * 0.55 + float3(0.5, 0.35, 1.0) * sheath * 0.35) * ss(2.0, 9.0, s);
    }
    return col;
}

/* ---------- the picture ---------- */
half4 main(float2 fc) {
    float2 uv = (fc - 0.5 * iRes) / iRes.y; uv.y = -uv.y;
    float cr = cos(uCam.z); float sr = sin(uCam.z);
    uv = float2(uv.x * cr - uv.y * sr, uv.x * sr + uv.y * cr);
    float3 fw = dirOf(uCam.x, uCam.y);
    float3 rt = normalize(cross(float3(0.0, 1.0, 0.0), fw)); float3 up = cross(fw, rt);
    float3 rd = normalize(fw + (uv.x * rt + uv.y * up) * (2.0 * uFov));
    float pa = 2.0 * uFov / iRes.y;                         // one pixel, as an angle

    float bhGlow;
    float3 col = blackHole(rd, pa, rt, up, bhGlow);
    col += float3(1.0, 0.62, 0.3) * bhGlow * 0.55 + jets(rd);
    {   // the lens flare: a thin streak across, through the hole
        float3 cdir = normalize(bhCentre());
        float2 sp = float2(dot(rd - cdir, rt), dot(rd - cdir, up)) / (2.0 * uFov);
        float fl = exp(-abs(sp.y) * 240.0) * exp(-abs(sp.x) * 3.2) * ss(-0.2, 0.6, dot(fw, cdir));
        col += float3(1.0, 0.7, 0.45) * fl * 0.35;
    }

    // planets, far off (in front of everything else), lit from beside and a little behind: crescents
    float3 pd = dirOf(1.35, -0.08);
    float3 L1 = normalize(pd * 0.45 - normalize(cross(float3(0.0, 1.0, 0.0), pd)) * 0.9 + float3(0.0, 0.15, 0.0));
    float4 p1 = planet(rd, pd * 30.0, 2.3, normalize(float3(0.28, 1.0, 0.1)), L1, 0.0,
                       float3(0.72, 0.55, 0.38), float3(0.96, 0.88, 0.72), 1.3, 2.4);
    col = mix(col, p1.rgb, p1.a);
    float4 m1 = planet(rd, dirOf(1.66, 0.03) * 30.0, 0.32, float3(0.0, 1.0, 0.0), L1, 2.0,
                       float3(0.42, 0.40, 0.39), float3(0.78, 0.75, 0.70), 0.0, 0.0);
    col = mix(col, m1.rgb, m1.a);
    float3 pd2 = dirOf(4.1, 0.1);
    float3 L2 = normalize(pd2 * 0.3 + normalize(cross(float3(0.0, 1.0, 0.0), pd2)) * 0.95 - float3(0.0, 0.1, 0.0));
    float4 p2 = planet(rd, pd2 * 30.0, 1.8, normalize(float3(-0.3, 1.0, 0.1)), L2, 1.0,
                       float3(0.18, 0.5, 0.8), float3(0.5, 0.82, 0.95), 0.0, 0.0);
    col = mix(col, p2.rgb, p2.a);
    float3 pd3 = dirOf(2.8, -0.26);
    float3 L3 = normalize(pd3 * 0.2 - normalize(cross(float3(0.0, 1.0, 0.0), pd3)) * 0.98);
    float4 p3 = planet(rd, pd3 * 30.0, 0.55, normalize(float3(0.2, 1.0, 0.0)), L3, 1.0,
                       float3(0.7, 0.3, 0.16), float3(0.95, 0.58, 0.32), 0.0, 0.0);
    col = mix(col, p3.rgb, p3.a);

    // exposure and a soft filmic curve (bright things roll off instead of clipping), edges a touch darker
    col = max(col * 1.2, float3(0.0));
    float lum = dot(col, float3(0.2126, 0.7152, 0.0722));
    float lt = lum / (1.0 + lum * 0.6);
    col = col * (lum > 1e-5 ? lt / lum : 1.0);
    col = mix(col, float3(lt), ss(0.9, 1.6, lt) * 0.6);     // only the very brightest go towards white
    col = pow(col, float3(0.88));
    float vig = 1.0 - 0.32 * ss(0.35, 1.05, length(uv * float2(0.85, 1.0)));
    col *= vig;
    col += (hash12(fc + fract(iTime) * 91.0) - 0.5) / 255.0;    // no banding in the dark gradients
    return half4(half3(col), 1.0);
}
""";
}
