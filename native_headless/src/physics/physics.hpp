#pragma once
#include "datatypes/vector3.hpp"
#include "datatypes/cframe.hpp"
#include <vector>

namespace rhy::phys {

// Minimal PGS-compatible stepper: enough for Humanoid replication (gravity,
// ground contact, CFrame integration). The full engine is not needed — the
// server authoritative parts we only mirror so the client isn't kicked.
struct Body {
    dt::CFrame cframe{};
    dt::Vector3 velocity{};
    dt::Vector3 angular_velocity{};
    float inv_mass = 1.0f;     // 0 = anchored
    float friction = 0.3f;
    float restitution = 0.1f;
    bool  on_ground = false;
};

class World {
public:
    dt::Vector3 gravity{0, -196.2f, 0};

    std::size_t add(Body b) { bodies_.push_back(b); return bodies_.size() - 1; }
    Body& operator[](std::size_t i) { return bodies_[i]; }
    std::size_t size() const { return bodies_.size(); }

    void step(float dt);

private:
    std::vector<Body> bodies_;
};

} // namespace rhy::phys
