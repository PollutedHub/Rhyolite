#pragma once
#include <cstdint>
#include <string>
#include <string_view>
#include <unordered_map>

namespace rhy::rep {

// Roblox transmits property/class names via a rolling dictionary populated
// on the connection. Schema keeps that mapping.
class Schema {
public:
    std::uint32_t intern_class(std::string_view name) { return intern(class_ids_, class_names_, name); }
    std::uint32_t intern_prop (std::string_view name) { return intern(prop_ids_,  prop_names_,  name); }

    std::string_view class_name(std::uint32_t id) const {
        return id < class_names_.size() ? std::string_view(class_names_[id]) : std::string_view{};
    }
    std::string_view prop_name(std::uint32_t id) const {
        return id < prop_names_.size() ? std::string_view(prop_names_[id]) : std::string_view{};
    }

private:
    static std::uint32_t intern(std::unordered_map<std::string, std::uint32_t>& ids,
                                std::vector<std::string>& names,
                                std::string_view s) {
        auto it = ids.find(std::string(s));
        if (it != ids.end()) return it->second;
        std::uint32_t id = (std::uint32_t)names.size();
        names.emplace_back(s);
        ids.emplace(std::string(s), id);
        return id;
    }
    std::unordered_map<std::string, std::uint32_t> class_ids_;
    std::unordered_map<std::string, std::uint32_t> prop_ids_;
    std::vector<std::string> class_names_;
    std::vector<std::string> prop_names_;
};

} // namespace rhy::rep
