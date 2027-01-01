#pragma once
#include "datatypes/vector3.hpp"
#include "datatypes/cframe.hpp"
#include <functional>
#include <vector>
#include <cmath>

namespace rhy::svc {

enum class EasingStyle {
    Linear, Sine, Back, Quad, Quart, Quint, Bounce, Elastic, Exponential, Circular, Cubic
};
enum class EasingDirection { In, Out, InOut };

struct TweenInfo {
    float time = 1.0f;
    EasingStyle style = EasingStyle::Quad;
    EasingDirection direction = EasingDirection::Out;
    int repeat_count = 0;
    bool reverses = false;
    float delay = 0.0f;
};

float ease(float t, EasingStyle s, EasingDirection d);

class Tween {
public:
    Tween(TweenInfo info, std::function<void(float)> apply)
        : info_(info), apply_(std::move(apply)) {}

    void advance(float dt);
    bool done() const { return done_; }

private:
    TweenInfo info_;
    std::function<void(float)> apply_;
    float elapsed_ = 0;
    int iteration_ = 0;
    bool done_ = false;
};

class TweenService {
public:
    void add(Tween t) { tweens_.push_back(std::move(t)); }
    void step(float dt);

    // helpers that construct the apply function for common cases
    Tween make_vector3(dt::Vector3& target, dt::Vector3 from, dt::Vector3 to, TweenInfo i);
    Tween make_cframe (dt::CFrame&  target, dt::CFrame  from, dt::CFrame  to, TweenInfo i);
    Tween make_float  (float&       target, float       from, float       to, TweenInfo i);

private:
    std::vector<Tween> tweens_;
};

} // namespace rhy::svc
