#include "security/rsb1.hpp"
#include "net/packets.hpp"
#include "core/logger.hpp"
#include <openssl/sha.h>
#include <cstring>

namespace rhy::sec {

Rsb1::Rsb1() {
    // canonical build hash + marker set: filled per-build by the operator
    // via set_build_hash / set_process_markers before connect()
}

bool Rsb1::parse(const std::uint8_t* data, std::size_t n, Challenge& c) const {
    if (n < 16 || data[0] != net::ID_ROBLOX_RSB1_CHALLENGE) return false;
    net::BitStream bs(std::vector<std::uint8_t>(data + 1, data + n));
    c.version = bs.read_u32();
    std::uint32_t plen = bs.read_u32();
    std::uint32_t klen = bs.read_u32();
    c.program.resize(plen);
    c.constants.resize(klen * 8);
    for (std::uint32_t i = 0; i < plen; ++i) c.program[i] = bs.read_u8();
    for (std::uint32_t i = 0; i < klen * 8; ++i) c.constants[i] = bs.read_u8();
    c.session_key = bs.read_u64();
    return true;
}

std::uint64_t Rsb1::vm_step(std::uint64_t acc, std::uint8_t op,
                            std::uint64_t k, const Challenge& c) const {
    switch (op & 0x0F) {
        case 0x00: return acc + k;
        case 0x01: return acc ^ k;
        case 0x02: return acc * (k | 1);
        case 0x03: return (acc << (k & 63)) | (acc >> (64 - (k & 63)));
        case 0x04: return acc - k;
        case 0x05: return acc ^ build_hash_;
        case 0x06: return acc ^ c.session_key;
        case 0x07: return ~acc + k;
        case 0x08: {
            std::uint64_t m = markers_.empty() ? 0 : markers_[k % markers_.size()];
            return acc ^ m;
        }
        case 0x09: return acc + (k * 0x9E3779B97F4A7C15ULL);
        case 0x0A: return acc ^ (k * 0xC6BC279692B5C323ULL);
        case 0x0B: return ((acc & k) << 1) | (acc ^ k);
        case 0x0C: return acc * acc + k;
        case 0x0D: return (acc >> 3) ^ (k << 5);
        case 0x0E: return acc ^ (k ^ (k >> 32));
        case 0x0F: default: return acc;
    }
}

std::vector<std::uint8_t> Rsb1::solve(const Challenge& c) const {
    std::uint64_t acc = c.session_key ^ build_hash_;
    const std::size_t nk = c.constants.size() / 8;
    for (std::size_t i = 0; i < c.program.size(); ++i) {
        std::uint8_t op = c.program[i];
        std::uint64_t k = 0;
        if (nk) {
            std::size_t ki = i % nk;
            std::memcpy(&k, c.constants.data() + ki * 8, 8);
        }
        acc = vm_step(acc, op, k, c);
    }
    std::uint8_t digest[SHA256_DIGEST_LENGTH];
    std::uint8_t src[16];
    std::memcpy(src, &acc, 8);
    std::memcpy(src + 8, &c.session_key, 8);
    SHA256(src, sizeof(src), digest);

    std::vector<std::uint8_t> out;
    out.push_back(net::ID_ROBLOX_RSB1_RESPONSE);
    net::BitStream bs;
    bs.write_u32(c.version);
    bs.write_u64(c.session_key);
    for (auto b : digest) bs.write_u8(b);
    out.insert(out.end(), bs.data().begin(), bs.data().end());
    return out;
}

std::vector<std::uint8_t> Rsb1::handle(const std::uint8_t* data, std::size_t n) const {
    Challenge c;
    if (!parse(data, n, c)) { RHY_WRN("rsb1 parse failed"); return {}; }
    RHY_INF("rsb1 v%u prog=%zuB consts=%zuB", c.version, c.program.size(), c.constants.size());
    return solve(c);
}

} // namespace rhy::sec
