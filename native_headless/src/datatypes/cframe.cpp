#include "datatypes/cframe.hpp"
#include <cmath>

namespace rhy::dt {

CFrame CFrame::fromMatrix(Vector3 pos, Vector3 right, Vector3 up, Vector3 back) {
    return CFrame(pos,
                  right.x, up.x, back.x,
                  right.y, up.y, back.y,
                  right.z, up.z, back.z);
}

CFrame CFrame::fromEulerAnglesXYZ(float rx, float ry, float rz) {
    float cx = std::cos(rx), sx = std::sin(rx);
    float cy = std::cos(ry), sy = std::sin(ry);
    float cz = std::cos(rz), sz = std::sin(rz);
    // Rz * Ry * Rx applied to identity then right-multiplied into row order
    float m00 =  cy*cz;
    float m01 = -cy*sz;
    float m02 =  sy;
    float m10 =  sx*sy*cz + cx*sz;
    float m11 = -sx*sy*sz + cx*cz;
    float m12 = -sx*cy;
    float m20 = -cx*sy*cz + sx*sz;
    float m21 =  cx*sy*sz + sx*cz;
    float m22 =  cx*cy;
    return CFrame({0,0,0}, m00,m01,m02, m10,m11,m12, m20,m21,m22);
}

CFrame CFrame::fromAxisAngle(Vector3 axis, float angle) {
    Vector3 a = axis.unit();
    float s = std::sin(angle), c = std::cos(angle), t = 1 - c;
    float x = a.x, y = a.y, z = a.z;
    return CFrame({0,0,0},
        t*x*x + c,   t*x*y - s*z, t*x*z + s*y,
        t*x*y + s*z, t*y*y + c,   t*y*z - s*x,
        t*x*z - s*y, t*y*z + s*x, t*z*z + c);
}

CFrame CFrame::lookAt(Vector3 eye, Vector3 target, Vector3 up) {
    Vector3 back = (eye - target).unit();
    Vector3 right = up.cross(back).unit();
    Vector3 realUp = back.cross(right);
    return fromMatrix(eye, right, realUp, back);
}

CFrame CFrame::operator*(const CFrame& o) const {
    CFrame r;
    r.r00 = r00*o.r00 + r01*o.r10 + r02*o.r20;
    r.r01 = r00*o.r01 + r01*o.r11 + r02*o.r21;
    r.r02 = r00*o.r02 + r01*o.r12 + r02*o.r22;
    r.r10 = r10*o.r00 + r11*o.r10 + r12*o.r20;
    r.r11 = r10*o.r01 + r11*o.r11 + r12*o.r21;
    r.r12 = r10*o.r02 + r11*o.r12 + r12*o.r22;
    r.r20 = r20*o.r00 + r21*o.r10 + r22*o.r20;
    r.r21 = r20*o.r01 + r21*o.r11 + r22*o.r21;
    r.r22 = r20*o.r02 + r21*o.r12 + r22*o.r22;
    r.p.x = r00*o.p.x + r01*o.p.y + r02*o.p.z + p.x;
    r.p.y = r10*o.p.x + r11*o.p.y + r12*o.p.z + p.y;
    r.p.z = r20*o.p.x + r21*o.p.y + r22*o.p.z + p.z;
    return r;
}

Vector3 CFrame::operator*(Vector3 v) const {
    return { r00*v.x + r01*v.y + r02*v.z + p.x,
             r10*v.x + r11*v.y + r12*v.z + p.y,
             r20*v.x + r21*v.y + r22*v.z + p.z };
}

CFrame CFrame::inverse() const {
    CFrame r;
    r.r00 = r00; r.r01 = r10; r.r02 = r20;
    r.r10 = r01; r.r11 = r11; r.r12 = r21;
    r.r20 = r02; r.r21 = r12; r.r22 = r22;
    r.p.x = -(r.r00*p.x + r.r01*p.y + r.r02*p.z);
    r.p.y = -(r.r10*p.x + r.r11*p.y + r.r12*p.z);
    r.p.z = -(r.r20*p.x + r.r21*p.y + r.r22*p.z);
    return r;
}

CFrame CFrame::lerp(const CFrame& o, float t) const {
    CFrame r;
    r.p = p.lerp(o.p, t);
    // slerp rotation via quaternion
    float q0w, q0x, q0y, q0z;
    auto toQ = [](const CFrame& c, float& w, float& x, float& y, float& z){
        float tr = c.r00 + c.r11 + c.r22;
        if (tr > 0) {
            float s = std::sqrt(tr + 1.0f) * 2.0f;
            w = 0.25f * s;
            x = (c.r21 - c.r12) / s;
            y = (c.r02 - c.r20) / s;
            z = (c.r10 - c.r01) / s;
        } else if (c.r00 > c.r11 && c.r00 > c.r22) {
            float s = std::sqrt(1.0f + c.r00 - c.r11 - c.r22) * 2.0f;
            w = (c.r21 - c.r12) / s;
            x = 0.25f * s;
            y = (c.r01 + c.r10) / s;
            z = (c.r02 + c.r20) / s;
        } else if (c.r11 > c.r22) {
            float s = std::sqrt(1.0f + c.r11 - c.r00 - c.r22) * 2.0f;
            w = (c.r02 - c.r20) / s;
            x = (c.r01 + c.r10) / s;
            y = 0.25f * s;
            z = (c.r12 + c.r21) / s;
        } else {
            float s = std::sqrt(1.0f + c.r22 - c.r00 - c.r11) * 2.0f;
            w = (c.r10 - c.r01) / s;
            x = (c.r02 + c.r20) / s;
            y = (c.r12 + c.r21) / s;
            z = 0.25f * s;
        }
    };
    float q1w, q1x, q1y, q1z;
    toQ(*this, q0w, q0x, q0y, q0z);
    toQ(o, q1w, q1x, q1y, q1z);
    float d = q0w*q1w + q0x*q1x + q0y*q1y + q0z*q1z;
    if (d < 0) { q1w=-q1w; q1x=-q1x; q1y=-q1y; q1z=-q1z; d=-d; }
    float k0 = 1 - t, k1 = t;
    if (d < 0.9995f) {
        float th = std::acos(d);
        float s = std::sin(th);
        k0 = std::sin((1 - t) * th) / s;
        k1 = std::sin(t * th) / s;
    }
    float w = q0w*k0 + q1w*k1;
    float x = q0x*k0 + q1x*k1;
    float y = q0y*k0 + q1y*k1;
    float z = q0z*k0 + q1z*k1;
    // quaternion -> rotation
    float xx=x*x, yy=y*y, zz=z*z, xy=x*y, xz=x*z, yz=y*z, wx=w*x, wy=w*y, wz=w*z;
    r.r00 = 1 - 2*(yy+zz); r.r01 = 2*(xy - wz);   r.r02 = 2*(xz + wy);
    r.r10 = 2*(xy + wz);   r.r11 = 1 - 2*(xx+zz); r.r12 = 2*(yz - wx);
    r.r20 = 2*(xz - wy);   r.r21 = 2*(yz + wx);   r.r22 = 1 - 2*(xx+yy);
    return r;
}

void CFrame::toEulerAnglesXYZ(float& rx, float& ry, float& rz) const {
    ry = std::asin(r02);
    if (std::cos(ry) > 1e-6f) {
        rx = std::atan2(-r12, r22);
        rz = std::atan2(-r01, r00);
    } else {
        rx = std::atan2(r21, r11);
        rz = 0;
    }
}

} // namespace rhy::dt
