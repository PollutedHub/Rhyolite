#pragma once
#include <string>
#include <optional>
#include "util/http.hpp"
#include "net/raknet.hpp"

namespace rhy::auth {

struct JoinResult {
    std::string ticket;            // join ticket consumed by the game server
    net::Endpoint server{};        // where to RakNet-connect
    std::uint64_t client_guid = 0; // pinned random GUID for this session
    std::uint64_t place_id = 0;
    std::uint64_t user_id = 0;
    std::string session_id;
    std::string machine_address;
};

class AuthClient {
public:
    void set_security_cookie(std::string roblosecurity);

    std::optional<std::string> fetch_csrf(http::Client& c);
    std::optional<std::string> fetch_auth_ticket(http::Client& c);

    std::optional<JoinResult> join_place(http::Client& c, std::uint64_t place_id,
                                         const std::string& auth_ticket);
private:
    std::string roblosecurity_;
    std::string csrf_;
};

} // namespace rhy::auth
