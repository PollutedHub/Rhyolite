#pragma once
#include "replication/instance.hpp"
#include "replication/schema.hpp"
#include "net/bitstream.hpp"
#include "net/raknet.hpp"

namespace rhy::rep {

// Decodes ID_ROBLOX_REPLICATION streams into World; encodes local state
// back out on the same channel. Handles the sub-message multiplex
// (instance create, parent, prop update, delete, marker).
class Replicator {
public:
    Replicator(World& w, Schema& s, net::RakClient& rk) : world_(w), schema_(s), rk_(rk) {}

    void on_packet(const std::uint8_t* data, std::size_t n);
    void tick();

    void request_character();     // sends the "ready to spawn" signal
    void send_move(dt::Vector3 target_velocity, bool jump);

private:
    void handle_sub(net::BitStream& bs);
    void handle_create(net::BitStream& bs);
    void handle_parent(net::BitStream& bs);
    void handle_prop(net::BitStream& bs);
    void handle_delete(net::BitStream& bs);

    World& world_;
    Schema& schema_;
    net::RakClient& rk_;
    std::uint32_t outgoing_tick_ = 0;
};

} // namespace rhy::rep
