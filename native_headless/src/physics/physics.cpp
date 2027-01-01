#include "physics/physics.hpp"

namespace rhy::phys {

void World::step(float dt) {
    for (auto& b : bodies_) {
        if (b.inv_mass == 0.0f) continue;
        b.velocity += gravity * dt;
        b.cframe.p += b.velocity * dt;
        if (b.cframe.p.y <= 0.0f) {
            b.cframe.p.y = 0.0f;
            if (b.velocity.y < 0) b.velocity.y = 0;
            b.on_ground = true;
            b.velocity.x *= (1.0f - b.friction * dt * 10.0f);
            b.velocity.z *= (1.0f - b.friction * dt * 10.0f);
        } else {
            b.on_ground = false;
        }
    }
}

} // namespace rhy::phys
