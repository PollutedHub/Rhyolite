#pragma once
#include <cstdint>
#include <string>
#include <vector>
#include <functional>
#include <deque>
#include <mutex>
#include <thread>
#include <atomic>

namespace rhy::net {

struct Endpoint { std::string host; std::uint16_t port = 0; };

enum class Reliability : std::uint8_t {
    Unreliable = 0,
    UnreliableSequenced = 1,
    Reliable = 2,
    ReliableOrdered = 3,
    ReliableSequenced = 4,
};

struct OutPacket {
    std::vector<std::uint8_t> data;
    Reliability reliability = Reliability::Reliable;
    std::uint8_t channel = 0;
};

// RakNet-flavour UDP transport. Handles offline handshake, MTU probe,
// reliability layer (ACK / NACK bitfields), and message splitting.
class RakClient {
public:
    using OnPacket = std::function<void(const std::uint8_t*, std::size_t)>;

    RakClient();
    ~RakClient();

    bool connect(const Endpoint& ep, std::uint64_t client_guid);
    void disconnect();
    bool connected() const { return connected_.load(); }

    void send(OutPacket pkt);
    void on_packet(OnPacket cb) { on_packet_ = std::move(cb); }

    void pump(); // call on the client tick; flushes queues, resends lost

private:
    void io_loop();
    bool send_raw(const std::uint8_t* data, std::size_t n);
    void handle_offline(const std::uint8_t* data, std::size_t n);
    void handle_datagram(const std::uint8_t* data, std::size_t n);
    void send_ack(std::uint32_t seq);

    int sock_ = -1;
    Endpoint remote_{};
    std::uint64_t guid_ = 0;
    std::uint16_t mtu_ = 0;

    std::atomic<bool> connected_{false};
    std::atomic<bool> running_{false};
    std::thread io_thread_;

    std::mutex out_mu_;
    std::deque<OutPacket> out_queue_;

    std::uint32_t next_seq_ = 0;
    std::uint32_t next_msg_num_ = 0;

    OnPacket on_packet_;
};

} // namespace rhy::net
