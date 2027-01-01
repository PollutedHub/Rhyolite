#include "auth/auth.hpp"
#include "core/config.hpp"
#include "core/logger.hpp"
#include <nlohmann/json.hpp>
#include <random>

using nlohmann::json;

namespace rhy::auth {

void AuthClient::set_security_cookie(std::string s) {
    roblosecurity_ = std::move(s);
}

std::optional<std::string> AuthClient::fetch_csrf(http::Client& c) {
    c.set_cookie(".ROBLOSECURITY", roblosecurity_);
    http::Request r;
    r.url = std::string(config::kAuthTicketURL);
    r.method = "POST";
    auto res = c.perform(r);
    if (res.status == 403) {
        auto it = res.headers.find("x-csrf-token");
        if (it == res.headers.end()) it = res.headers.find("X-CSRF-TOKEN");
        if (it != res.headers.end()) { csrf_ = it->second; return csrf_; }
    }
    return std::nullopt;
}

std::optional<std::string> AuthClient::fetch_auth_ticket(http::Client& c) {
    if (csrf_.empty() && !fetch_csrf(c)) return std::nullopt;
    http::Request r;
    r.url = std::string(config::kAuthTicketURL);
    r.method = "POST";
    r.headers["x-csrf-token"] = csrf_;
    r.headers["Referer"] = "https://www.roblox.com/";
    r.headers["Content-Type"] = "application/json";
    r.body = "{}";
    auto res = c.perform(r);
    if (res.status != 200) { RHY_WRN("auth ticket http %ld", res.status); return std::nullopt; }
    auto it = res.headers.find("rbx-authentication-ticket");
    if (it == res.headers.end()) it = res.headers.find("RBX-Authentication-Ticket");
    if (it == res.headers.end()) return std::nullopt;
    return it->second;
}

std::optional<JoinResult> AuthClient::join_place(
    http::Client& c, std::uint64_t place_id, const std::string& ticket) {

    http::Request r;
    r.url = std::string(config::kJoinGameInstanceURL);
    r.method = "POST";
    r.headers["Content-Type"] = "application/json";
    r.headers["x-csrf-token"] = csrf_;
    r.headers["rbx-authentication-ticket"] = ticket;
    json body = {
        {"placeId", place_id},
        {"isTeleport", false},
        {"gameJoinAttemptId", ""},
        {"gameId", nullptr},
    };
    r.body = body.dump();
    auto res = c.perform(r);
    if (res.status != 200) { RHY_WRN("join http %ld", res.status); return std::nullopt; }

    json j = json::parse(res.body, nullptr, false);
    if (j.is_discarded()) return std::nullopt;

    JoinResult out;
    if (j.contains("joinScript") && j["joinScript"].is_object()) {
        auto& js = j["joinScript"];
        out.ticket = js.value("ServerConnections",
                              json::array({json::object()}))[0].value("TicketString", "");
        if (js.contains("ServerConnections") && !js["ServerConnections"].empty()) {
            auto& conn = js["ServerConnections"][0];
            out.server.host = conn.value("Address", "");
            out.server.port = (std::uint16_t)conn.value("Port", 0);
        }
        out.machine_address = js.value("MachineAddress", "");
        out.session_id = js.value("SessionId", "");
        out.place_id = js.value("PlaceId", (std::uint64_t)place_id);
        out.user_id = js.value("UserId", (std::uint64_t)0);
    } else {
        RHY_WRN("joinScript missing in response");
        return std::nullopt;
    }

    std::random_device rd;
    std::mt19937_64 rng(rd());
    out.client_guid = rng();
    return out;
}

} // namespace rhy::auth
