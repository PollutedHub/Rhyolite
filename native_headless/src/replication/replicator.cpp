#include "replication/replicator.hpp"
#include "net/packets.hpp"
#include "core/logger.hpp"
#include "core/config.hpp"

namespace rhy::rep {

enum : std::uint8_t {
    SUB_CREATE = 0x01,
    SUB_PARENT = 0x02,
    SUB_PROP   = 0x03,
    SUB_DELETE = 0x04,
    SUB_MARKER = 0x05,
    SUB_CHAR   = 0x10,
    SUB_MOVE   = 0x11,
};

void Replicator::on_packet(const std::uint8_t* data, std::size_t n) {
    if (n < 2 || data[0] != net::ID_ROBLOX_REPLICATION) return;
    net::BitStream bs(std::vector<std::uint8_t>(data + 1, data + n));
    while (bs.bits_left() >= 8) handle_sub(bs);
}

void Replicator::handle_sub(net::BitStream& bs) {
    std::uint8_t sub = bs.read_u8();
    switch (sub) {
        case SUB_CREATE: handle_create(bs); break;
        case SUB_PARENT: handle_parent(bs); break;
        case SUB_PROP:   handle_prop(bs);   break;
        case SUB_DELETE: handle_delete(bs); break;
        default:
            RHY_TRC("unknown replication sub 0x%02x", sub);
            return;
    }
}

void Replicator::handle_create(net::BitStream& bs) {
    InstanceId id = bs.read_u64();
    std::uint32_t cls = (std::uint32_t)bs.read_zigzag();
    std::string name = bs.read_string();
    auto* i = world_.create(id, cls);
    i->name = std::move(name);
}

void Replicator::handle_parent(net::BitStream& bs) {
    InstanceId child = bs.read_u64();
    InstanceId parent = bs.read_u64();
    world_.set_parent(child, parent);
}

void Replicator::handle_prop(net::BitStream& bs) {
    InstanceId id = bs.read_u64();
    std::uint32_t pid = (std::uint32_t)bs.read_zigzag();
    std::uint8_t tag = bs.read_u8();
    auto* i = world_.get(id);
    if (!i) return;
    dt::Variant v;
    switch (tag) {
        case 1: v = bs.read_bit();          break;
        case 2: v = (std::int32_t)bs.read_i32(); break;
        case 3: v = bs.read_float();        break;
        case 4: v = bs.read_string();       break;
        case 5: v = bs.read_vector3();      break;
        case 6: v = bs.read_cframe();       break;
        default: return;
    }
    i->props[pid] = std::move(v);
}

void Replicator::handle_delete(net::BitStream& bs) {
    InstanceId id = bs.read_u64();
    world_.destroy(id);
}

void Replicator::tick() {
    ++outgoing_tick_;
}

void Replicator::request_character() {
    net::BitStream bs;
    bs.write_u8(net::ID_ROBLOX_REPLICATION);
    bs.write_u8(SUB_CHAR);
    bs.write_u64(0);
    rk_.send({bs.data(), net::Reliability::ReliableOrdered, 0});
}

void Replicator::send_move(dt::Vector3 vel, bool jump) {
    net::BitStream bs;
    bs.write_u8(net::ID_ROBLOX_REPLICATION);
    bs.write_u8(SUB_MOVE);
    bs.write_vector3(vel);
    bs.write_bit(jump);
    rk_.send({bs.data(), net::Reliability::UnreliableSequenced, 1});
}

} // namespace rhy::rep
