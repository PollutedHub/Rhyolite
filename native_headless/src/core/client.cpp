#include "core/client.hpp"
#include "core/config.hpp"
#include "core/logger.hpp"
#include "net/packets.hpp"
#include <chrono>
#include <thread>

namespace rhy {

Client::Client(ClientOptions o)
    : opts_(std::move(o))
    , arena_(config::kInstanceHeapBytes)
    , replicator_(world_, schema_, rak_)
{
    auth_.set_security_cookie(opts_.roblosecurity);
    rsb1_.set_build_hash(opts_.build_hash);
    rak_.on_packet([this](const std::uint8_t* d, std::size_t n){ on_packet(d, n); });
}

Client::~Client() = default;

void Client::on_packet(const std::uint8_t* d, std::size_t n) {
    if (n == 0) return;
    switch (d[0]) {
        case net::ID_ROBLOX_REPLICATION:
            replicator_.on_packet(d, n);
            break;
        case net::ID_ROBLOX_RSB1_CHALLENGE: {
            auto resp = rsb1_.handle(d, n);
            if (!resp.empty()) rak_.send({std::move(resp), net::Reliability::ReliableOrdered, 0});
            break;
        }
        case net::ID_CONNECTED_PING: {
            std::vector<std::uint8_t> pong{net::ID_CONNECTED_PONG};
            pong.insert(pong.end(), d + 1, d + n);
            rak_.send({std::move(pong), net::Reliability::Unreliable, 0});
            break;
        }
        default:
            RHY_TRC("unhandled packet 0x%02x (%zuB)", d[0], n);
    }
}

bool Client::run() {
    auto ticket = auth_.fetch_auth_ticket(http_);
    if (!ticket) { RHY_ERR("no auth ticket"); return false; }
    auto join = auth_.join_place(http_, opts_.place_id, *ticket);
    if (!join) { RHY_ERR("join failed"); return false; }
    RHY_INF("joining %s:%u place=%llu",
            join->server.host.c_str(), join->server.port,
            (unsigned long long)join->place_id);
    if (!rak_.connect(join->server, join->client_guid)) return false;

    std::vector<std::uint8_t> auth_pkt;
    auth_pkt.push_back(net::ID_ROBLOX_SUBMIT_TICKET);
    net::BitStream bs;
    bs.write_string(join->ticket);
    bs.write_u64(join->user_id);
    bs.write_u64(join->place_id);
    auth_pkt.insert(auth_pkt.end(), bs.data().begin(), bs.data().end());
    rak_.send({std::move(auth_pkt), net::Reliability::ReliableOrdered, 0});

    replicator_.request_character();

    using clock = std::chrono::steady_clock;
    auto last = clock::now();
    auto phys_last = last, rep_last = last;
    const float phys_dt = 1.0f / config::kPhysicsTickHz;
    const float rep_dt  = 1.0f / config::kReplicationTickHz;

    while (rak_.connected()) {
        auto now = clock::now();
        float dt = std::chrono::duration<float>(now - last).count();
        last = now;

        rak_.pump();
        tweens_.step(dt);

        if (std::chrono::duration<float>(now - phys_last).count() >= phys_dt) {
            physics_.step(phys_dt);
            phys_last = now;
        }
        if (std::chrono::duration<float>(now - rep_last).count() >= rep_dt) {
            replicator_.tick();
            rep_last = now;
        }
        std::this_thread::sleep_for(std::chrono::microseconds(config::kIdleSleepMicros));
    }
    RHY_INF("arena used: %zu / %zu", arena_.used(), arena_.capacity());
    return true;
}

} // namespace rhy
