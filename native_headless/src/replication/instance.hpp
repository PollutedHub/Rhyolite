#pragma once
#include <cstdint>
#include <string>
#include <vector>
#include <unordered_map>
#include "datatypes/types.hpp"

namespace rhy::rep {

using InstanceId = std::uint64_t;

struct Instance {
    InstanceId id = 0;
    std::uint32_t class_id = 0;     // reflection class id
    std::string name;
    InstanceId parent = 0;
    std::vector<InstanceId> children;
    std::unordered_map<std::uint32_t, dt::Variant> props;
};

class World {
public:
    Instance* create(InstanceId id, std::uint32_t class_id);
    Instance* get(InstanceId id);
    void set_parent(InstanceId child, InstanceId parent);
    void destroy(InstanceId id);
    std::size_t size() const { return by_id_.size(); }

    InstanceId root() const { return root_; }
    void set_root(InstanceId id) { root_ = id; }

private:
    std::unordered_map<InstanceId, Instance> by_id_;
    InstanceId root_ = 0;
};

} // namespace rhy::rep
