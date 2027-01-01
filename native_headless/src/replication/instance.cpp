#include "replication/instance.hpp"
#include <algorithm>

namespace rhy::rep {

Instance* World::create(InstanceId id, std::uint32_t class_id) {
    auto& i = by_id_[id];
    i.id = id;
    i.class_id = class_id;
    return &i;
}

Instance* World::get(InstanceId id) {
    auto it = by_id_.find(id);
    return it == by_id_.end() ? nullptr : &it->second;
}

void World::set_parent(InstanceId child, InstanceId parent) {
    auto c = get(child);
    if (!c) return;
    if (c->parent) {
        auto old = get(c->parent);
        if (old) {
            auto& v = old->children;
            v.erase(std::remove(v.begin(), v.end(), child), v.end());
        }
    }
    c->parent = parent;
    if (parent) {
        auto p = get(parent);
        if (p) p->children.push_back(child);
    }
}

void World::destroy(InstanceId id) {
    auto c = get(id);
    if (!c) return;
    auto kids = c->children;
    for (auto k : kids) destroy(k);
    set_parent(id, 0);
    by_id_.erase(id);
}

} // namespace rhy::rep
