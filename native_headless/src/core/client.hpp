#pragma once
#include <string>
#include <memory>
#include "util/memory_pool.hpp"
#include "util/http.hpp"
#include "auth/auth.hpp"
#include "net/raknet.hpp"
#include "replication/instance.hpp"
#include "replication/schema.hpp"
#include "replication/replicator.hpp"
#include "physics/physics.hpp"
#include "services/pathfinding.hpp"
#include "services/tween.hpp"
#include "security/rsb1.hpp"

namespace rhy {

struct ClientOptions {
    std::uint64_t place_id = 0;
    std::string roblosecurity;
    std::uint64_t build_hash = 0;
};

class Client {
public:
    explicit Client(ClientOptions o);
    ~Client();

    bool run(); // blocks until disconnect

private:
    void on_packet(const std::uint8_t* data, std::size_t n);

    ClientOptions opts_;
    mem::Arena arena_;
    http::Client http_;
    auth::AuthClient auth_;
    net::RakClient rak_;
    rep::World world_;
    rep::Schema schema_;
    rep::Replicator replicator_;
    phys::World physics_;
    svc::PathfindingService pathfinding_;
    svc::TweenService tweens_;
    sec::Rsb1 rsb1_;
};

} // namespace rhy
