#pragma once
#include "datatypes/vector3.hpp"
#include <vector>
#include <cstdint>

namespace rhy::svc {

// A* over a uniform voxel grid derived from the replicated world's BaseParts.
// Grid is built on demand; Roblox's own PathfindingService uses a navmesh
// but for headless automation the voxel path is accurate enough at 4 studs.
struct PathNode { std::int32_t x, y, z; };
using Path = std::vector<dt::Vector3>;

class PathfindingService {
public:
    float voxel = 4.0f;
    dt::Vector3 origin{0, 0, 0};
    std::int32_t dims[3] = { 256, 64, 256 };

    void mark_solid(std::int32_t x, std::int32_t y, std::int32_t z, bool on);
    bool is_solid(std::int32_t x, std::int32_t y, std::int32_t z) const;

    Path find(dt::Vector3 from, dt::Vector3 to);

private:
    std::size_t idx(std::int32_t x, std::int32_t y, std::int32_t z) const {
        return (std::size_t)x + (std::size_t)y * dims[0] + (std::size_t)z * dims[0] * dims[1];
    }
    std::vector<std::uint8_t> solid_;

    void ensure_sized() {
        std::size_t want = (std::size_t)dims[0] * dims[1] * dims[2];
        if (solid_.size() != want) solid_.assign(want, 0);
    }
};

} // namespace rhy::svc
