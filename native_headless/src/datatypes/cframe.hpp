#pragma once
#include "datatypes/vector3.hpp"

namespace rhy::dt {

// Row-major 3x3 rotation + translation. Matches Roblox CFrame semantics
// (right-handed, Y up, -Z forward).
struct CFrame {
    Vector3 p{};
    float r00=1, r01=0, r02=0;
    float r10=0, r11=1, r12=0;
    float r20=0, r21=0, r22=1;

    constexpr CFrame() = default;
    constexpr CFrame(Vector3 pos) : p(pos) {}
    CFrame(Vector3 pos,
           float a,float b,float c,
           float d,float e,float f,
           float g,float h,float i)
        : p(pos), r00(a),r01(b),r02(c),
                  r10(d),r11(e),r12(f),
                  r20(g),r21(h),r22(i) {}

    static CFrame fromMatrix(Vector3 pos, Vector3 right, Vector3 up, Vector3 back);
    static CFrame fromEulerAnglesXYZ(float rx, float ry, float rz);
    static CFrame fromAxisAngle(Vector3 axis, float angle);
    static CFrame lookAt(Vector3 eye, Vector3 target, Vector3 up = {0,1,0});

    CFrame operator*(const CFrame& o) const;
    Vector3 operator*(Vector3 v) const;
    CFrame operator+(Vector3 t) const { CFrame c = *this; c.p += t; return c; }
    CFrame operator-(Vector3 t) const { CFrame c = *this; c.p -= t; return c; }

    CFrame inverse() const;
    Vector3 pointToWorld(Vector3 local) const { return (*this) * local; }
    Vector3 pointToObject(Vector3 world) const { return inverse() * world; }

    Vector3 rightVector() const { return {r00, r10, r20}; }
    Vector3 upVector()    const { return {r01, r11, r21}; }
    Vector3 lookVector()  const { return {-r02, -r12, -r22}; }

    CFrame lerp(const CFrame& o, float t) const;
    void toEulerAnglesXYZ(float& rx, float& ry, float& rz) const;
};

} // namespace rhy::dt
