#include "services/tween.hpp"
#include <algorithm>

namespace rhy::svc {

static float in_sine(float t)  { return 1 - std::cos(t * 3.14159265f / 2); }
static float in_quad(float t)  { return t*t; }
static float in_cubic(float t) { return t*t*t; }
static float in_quart(float t) { return t*t*t*t; }
static float in_quint(float t) { return t*t*t*t*t; }
static float in_expo(float t)  { return t == 0 ? 0 : std::pow(2.0f, 10*(t-1)); }
static float in_circ(float t)  { return 1 - std::sqrt(1 - t*t); }
static float in_back(float t)  { const float s = 1.70158f; return t*t*((s+1)*t - s); }
static float in_elastic(float t) {
    if (t == 0 || t == 1) return t;
    float p = 0.3f;
    return -std::pow(2.0f, 10*(t-1)) * std::sin((t - 1 - p/4) * (2 * 3.14159265f) / p);
}
static float out_bounce(float t) {
    if (t < 1/2.75f)       return 7.5625f*t*t;
    else if (t < 2/2.75f) { t -= 1.5f/2.75f;  return 7.5625f*t*t + 0.75f; }
    else if (t < 2.5f/2.75f){t -= 2.25f/2.75f; return 7.5625f*t*t + 0.9375f; }
    else                  { t -= 2.625f/2.75f; return 7.5625f*t*t + 0.984375f; }
}
static float in_bounce(float t) { return 1 - out_bounce(1 - t); }

float ease(float t, EasingStyle s, EasingDirection d) {
    auto apply_in = [&](float x) -> float {
        switch (s) {
            case EasingStyle::Linear:      return x;
            case EasingStyle::Sine:        return in_sine(x);
            case EasingStyle::Quad:        return in_quad(x);
            case EasingStyle::Cubic:       return in_cubic(x);
            case EasingStyle::Quart:       return in_quart(x);
            case EasingStyle::Quint:       return in_quint(x);
            case EasingStyle::Exponential: return in_expo(x);
            case EasingStyle::Circular:    return in_circ(x);
            case EasingStyle::Back:        return in_back(x);
            case EasingStyle::Elastic:     return in_elastic(x);
            case EasingStyle::Bounce:      return in_bounce(x);
        }
        return x;
    };
    switch (d) {
        case EasingDirection::In:    return apply_in(t);
        case EasingDirection::Out:   return 1 - apply_in(1 - t);
        case EasingDirection::InOut:
            return t < 0.5f ? apply_in(t * 2) * 0.5f
                            : 1 - apply_in((1 - t) * 2) * 0.5f;
    }
    return t;
}

void Tween::advance(float dt) {
    if (done_) return;
    elapsed_ += dt;
    if (elapsed_ < info_.delay) return;
    float t = (elapsed_ - info_.delay) / info_.time;
    bool reversing = info_.reverses && (iteration_ & 1);
    if (t >= 1.0f) {
        ++iteration_;
        if (info_.repeat_count >= 0 && iteration_ > info_.repeat_count * (info_.reverses ? 2 : 1)) {
            apply_(reversing ? 0.0f : 1.0f);
            done_ = true;
            return;
        }
        elapsed_ = info_.delay;
        t = 0;
    }
    float e = ease(t, info_.style, info_.direction);
    if (reversing) e = 1 - e;
    apply_(e);
}

void TweenService::step(float dt) {
    for (auto& t : tweens_) t.advance(dt);
    tweens_.erase(std::remove_if(tweens_.begin(), tweens_.end(),
        [](const Tween& t){ return t.done(); }), tweens_.end());
}

Tween TweenService::make_vector3(dt::Vector3& target, dt::Vector3 from, dt::Vector3 to, TweenInfo i) {
    return Tween(i, [&target, from, to](float a) { target = from.lerp(to, a); });
}
Tween TweenService::make_cframe(dt::CFrame& target, dt::CFrame from, dt::CFrame to, TweenInfo i) {
    return Tween(i, [&target, from, to](float a) { target = from.lerp(to, a); });
}
Tween TweenService::make_float(float& target, float from, float to, TweenInfo i) {
    return Tween(i, [&target, from, to](float a) { target = from + (to - from) * a; });
}

} // namespace rhy::svc
