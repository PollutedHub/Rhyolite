#pragma once
#include <cmath>

namespace rhy::dt {

struct Vector3 {
    float x = 0, y = 0, z = 0;
    constexpr Vector3() = default;
    constexpr Vector3(float a, float b, float c) : x(a), y(b), z(c) {}

    constexpr Vector3 operator+(Vector3 o) const { return {x+o.x, y+o.y, z+o.z}; }
    constexpr Vector3 operator-(Vector3 o) const { return {x-o.x, y-o.y, z-o.z}; }
    constexpr Vector3 operator-() const          { return {-x, -y, -z}; }
    constexpr Vector3 operator*(float s) const   { return {x*s, y*s, z*s}; }
    constexpr Vector3 operator/(float s) const   { return {x/s, y/s, z/s}; }

    Vector3& operator+=(Vector3 o) { x+=o.x; y+=o.y; z+=o.z; return *this; }
    Vector3& operator-=(Vector3 o) { x-=o.x; y-=o.y; z-=o.z; return *this; }
    Vector3& operator*=(float s)   { x*=s; y*=s; z*=s; return *this; }

    float dot(Vector3 o) const { return x*o.x + y*o.y + z*o.z; }
    Vector3 cross(Vector3 o) const {
        return { y*o.z - z*o.y, z*o.x - x*o.z, x*o.y - y*o.x };
    }
    float magnitude() const { return std::sqrt(dot(*this)); }
    float sqr_magnitude() const { return dot(*this); }
    Vector3 unit() const {
        float m = magnitude();
        return m > 1e-8f ? *this / m : Vector3{};
    }
    Vector3 lerp(Vector3 o, float t) const { return *this + (o - *this) * t; }
};

inline Vector3 operator*(float s, Vector3 v) { return v * s; }

} // namespace rhy::dt
