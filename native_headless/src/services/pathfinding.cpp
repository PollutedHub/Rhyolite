#include "services/pathfinding.hpp"
#include <algorithm>
#include <queue>
#include <unordered_map>
#include <cmath>
#include <cstdint>

namespace rhy::svc {

void PathfindingService::mark_solid(std::int32_t x, std::int32_t y, std::int32_t z, bool on) {
    ensure_sized();
    if (x < 0 || y < 0 || z < 0 || x >= dims[0] || y >= dims[1] || z >= dims[2]) return;
    solid_[idx(x, y, z)] = on ? 1 : 0;
}

bool PathfindingService::is_solid(std::int32_t x, std::int32_t y, std::int32_t z) const {
    if (x < 0 || y < 0 || z < 0 || x >= dims[0] || y >= dims[1] || z >= dims[2]) return true;
    if (solid_.empty()) return false;
    return solid_[(std::size_t)x + (std::size_t)y * dims[0] +
                  (std::size_t)z * dims[0] * dims[1]] != 0;
}

Path PathfindingService::find(dt::Vector3 from, dt::Vector3 to) {
    auto to_grid = [&](dt::Vector3 w) {
        return PathNode{
            (std::int32_t)std::floor((w.x - origin.x) / voxel),
            (std::int32_t)std::floor((w.y - origin.y) / voxel),
            (std::int32_t)std::floor((w.z - origin.z) / voxel),
        };
    };
    auto to_world = [&](PathNode n) {
        return dt::Vector3{
            origin.x + (n.x + 0.5f) * voxel,
            origin.y + (n.y + 0.5f) * voxel,
            origin.z + (n.z + 0.5f) * voxel,
        };
    };

    PathNode s = to_grid(from), g = to_grid(to);
    struct Item { float f; PathNode n; };
    struct Cmp { bool operator()(const Item& a, const Item& b) const { return a.f > b.f; } };
    std::priority_queue<Item, std::vector<Item>, Cmp> open;
    std::unordered_map<std::uint64_t, std::uint64_t> came;
    std::unordered_map<std::uint64_t, float> gscore;

    auto key = [](PathNode n) {
        return ((std::uint64_t)(std::uint32_t)n.x)
             | ((std::uint64_t)(std::uint32_t)n.y << 21)
             | ((std::uint64_t)(std::uint32_t)n.z << 42);
    };
    auto heur = [&](PathNode a, PathNode b) {
        float dx = (float)(a.x - b.x), dy = (float)(a.y - b.y), dz = (float)(a.z - b.z);
        return std::sqrt(dx*dx + dy*dy + dz*dz);
    };

    open.push({0, s});
    gscore[key(s)] = 0;

    const int nbs[26][3] = {
        {+1,0,0},{-1,0,0},{0,+1,0},{0,-1,0},{0,0,+1},{0,0,-1},
        {+1,0,+1},{+1,0,-1},{-1,0,+1},{-1,0,-1},
        {+1,+1,0},{-1,+1,0},{0,+1,+1},{0,+1,-1},
        {+1,-1,0},{-1,-1,0},{0,-1,+1},{0,-1,-1},
        {+1,+1,+1},{+1,+1,-1},{-1,+1,+1},{-1,+1,-1},
        {+1,-1,+1},{+1,-1,-1},{-1,-1,+1},{-1,-1,-1},
    };

    while (!open.empty()) {
        auto cur = open.top(); open.pop();
        if (cur.n.x == g.x && cur.n.y == g.y && cur.n.z == g.z) {
            Path path;
            auto k = key(cur.n);
            path.push_back(to_world(cur.n));
            while (came.count(k)) {
                auto pk = came[k];
                PathNode p{ (std::int32_t)(std::int32_t)(pk & 0x1FFFFF),
                            (std::int32_t)((pk >> 21) & 0x1FFFFF),
                            (std::int32_t)((pk >> 42) & 0x1FFFFF) };
                path.push_back(to_world(p));
                k = pk;
            }
            std::reverse(path.begin(), path.end());
            return path;
        }
        float cg = gscore[key(cur.n)];
        for (auto& d : nbs) {
            PathNode nb{cur.n.x + d[0], cur.n.y + d[1], cur.n.z + d[2]};
            if (is_solid(nb.x, nb.y, nb.z)) continue;
            float step = std::sqrt((float)(d[0]*d[0] + d[1]*d[1] + d[2]*d[2]));
            float tg = cg + step;
            auto k = key(nb);
            auto it = gscore.find(k);
            if (it == gscore.end() || tg < it->second) {
                gscore[k] = tg;
                came[k] = key(cur.n);
                open.push({tg + heur(nb, g), nb});
            }
        }
    }
    return {};
}

} // namespace rhy::svc
