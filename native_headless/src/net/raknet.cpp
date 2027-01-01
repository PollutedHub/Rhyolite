#include "net/raknet.hpp"
#include "net/packets.hpp"
#include "core/config.hpp"
#include "core/logger.hpp"
#include <chrono>
#include <cstring>

#ifdef _WIN32
  #include <winsock2.h>
  #include <ws2tcpip.h>
  using ssize_t = int;
#else
  #include <sys/socket.h>
  #include <netinet/in.h>
  #include <arpa/inet.h>
  #include <unistd.h>
  #include <fcntl.h>
  #include <netdb.h>
  #define closesocket ::close
#endif

namespace rhy::net {

static bool resolve(const std::string& host, std::uint16_t port, sockaddr_in& out) {
    addrinfo hints{}, *res = nullptr;
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_DGRAM;
    if (getaddrinfo(host.c_str(), nullptr, &hints, &res) != 0 || !res) return false;
    out = *reinterpret_cast<sockaddr_in*>(res->ai_addr);
    out.sin_port = htons(port);
    freeaddrinfo(res);
    return true;
}

RakClient::RakClient() {
#ifdef _WIN32
    WSADATA w; WSAStartup(MAKEWORD(2,2), &w);
#endif
}

RakClient::~RakClient() {
    disconnect();
#ifdef _WIN32
    WSACleanup();
#endif
}

bool RakClient::connect(const Endpoint& ep, std::uint64_t guid) {
    remote_ = ep;
    guid_ = guid;

    sock_ = (int)socket(AF_INET, SOCK_DGRAM, 0);
    if (sock_ < 0) { RHY_ERR("socket failed"); return false; }

    // MTU probe: OCR1 with decreasing payload sizes
    sockaddr_in sa{};
    if (!resolve(ep.host, ep.port, sa)) { RHY_ERR("resolve failed"); return false; }
    if (::connect(sock_, (sockaddr*)&sa, sizeof(sa)) < 0) {
        RHY_ERR("udp connect failed"); return false;
    }

    for (auto mtu : config::kMTUProbe) {
        std::vector<std::uint8_t> pkt;
        pkt.push_back(ID_OPEN_CONNECTION_REQUEST_1);
        pkt.insert(pkt.end(), std::begin(config::kRakOfflineMagic),
                              std::end(config::kRakOfflineMagic));
        pkt.push_back(config::kRakProtocolVersion);
        pkt.resize(pkt.size() + mtu - (int)pkt.size() - 28, 0);
        send_raw(pkt.data(), pkt.size());

        std::uint8_t buf[2048];
        ssize_t got = recv(sock_, (char*)buf, sizeof(buf), 0);
        if (got > 0 && buf[0] == ID_OPEN_CONNECTION_REPLY_1) {
            mtu_ = mtu;
            break;
        }
    }
    if (!mtu_) { RHY_ERR("mtu probe failed"); return false; }

    // OCR2
    std::vector<std::uint8_t> pkt;
    pkt.push_back(ID_OPEN_CONNECTION_REQUEST_2);
    pkt.insert(pkt.end(), std::begin(config::kRakOfflineMagic),
                          std::end(config::kRakOfflineMagic));
    pkt.resize(pkt.size() + 4, 0);
    std::uint16_t mbe = htons(mtu_);
    std::memcpy(&pkt[pkt.size() - 2], &mbe, 2);
    std::uint64_t gbe = guid_;
    for (int i = 0; i < 8; ++i) pkt.push_back((std::uint8_t)(gbe >> (56 - i*8)));
    send_raw(pkt.data(), pkt.size());

    std::uint8_t buf[2048];
    ssize_t got = recv(sock_, (char*)buf, sizeof(buf), 0);
    if (got <= 0 || buf[0] != ID_OPEN_CONNECTION_REPLY_2) {
        RHY_ERR("OCR2 reply failed"); return false;
    }

    connected_.store(true);
    running_.store(true);
    io_thread_ = std::thread(&RakClient::io_loop, this);
    RHY_INF("raknet connected %s:%u mtu=%u", ep.host.c_str(), ep.port, mtu_);
    return true;
}

void RakClient::disconnect() {
    if (!running_.exchange(false)) return;
    connected_.store(false);
    if (sock_ >= 0) { closesocket(sock_); sock_ = -1; }
    if (io_thread_.joinable()) io_thread_.join();
}

bool RakClient::send_raw(const std::uint8_t* d, std::size_t n) {
    return send(sock_, (const char*)d, (int)n, 0) == (ssize_t)n;
}

void RakClient::send(OutPacket pkt) {
    std::scoped_lock lk(out_mu_);
    out_queue_.push_back(std::move(pkt));
}

void RakClient::send_ack(std::uint32_t seq) {
    std::uint8_t buf[5];
    buf[0] = ID_ACK;
    for (int i = 0; i < 4; ++i) buf[1 + i] = (std::uint8_t)(seq >> (24 - i*8));
    send_raw(buf, 5);
}

void RakClient::io_loop() {
    std::uint8_t buf[4096];
    while (running_.load()) {
        ssize_t got = recv(sock_, (char*)buf, sizeof(buf), 0);
        if (got <= 0) continue;
        handle_datagram(buf, (std::size_t)got);
    }
}

void RakClient::handle_datagram(const std::uint8_t* data, std::size_t n) {
    if (n == 0) return;
    if (data[0] == ID_ACK || data[0] == ID_NACK) return; // TODO: resend/forget
    if (n >= 5 && (data[0] & 0x80)) {
        std::uint32_t seq = ((std::uint32_t)data[1] << 24) |
                            ((std::uint32_t)data[2] << 16) |
                            ((std::uint32_t)data[3] << 8)  |
                            ((std::uint32_t)data[4]);
        send_ack(seq);
        if (on_packet_ && n > 5) on_packet_(data + 5, n - 5);
        return;
    }
    if (on_packet_) on_packet_(data, n);
}

void RakClient::pump() {
    std::deque<OutPacket> q;
    { std::scoped_lock lk(out_mu_); q.swap(out_queue_); }
    for (auto& p : q) {
        std::vector<std::uint8_t> dg;
        dg.reserve(p.data.size() + 5);
        std::uint32_t seq = next_seq_++;
        dg.push_back(0x80 | (std::uint8_t)p.reliability);
        dg.push_back((std::uint8_t)(seq >> 24));
        dg.push_back((std::uint8_t)(seq >> 16));
        dg.push_back((std::uint8_t)(seq >> 8));
        dg.push_back((std::uint8_t)(seq));
        dg.insert(dg.end(), p.data.begin(), p.data.end());
        send_raw(dg.data(), dg.size());
    }
}

} // namespace rhy::net
