#pragma once
#include <cstdint>
#include <string>
#include <vector>
#include "net/bitstream.hpp"

namespace rhy::sec {

// Roblox Security Bot 1 (RSB1): challenge/response the server sends to
// verify the client is a real Roblox build. Server sends opcode, constants
// and a session key; client runs the program against its own "trust state"
// and returns the digest. We reproduce that machine here.
class Rsb1 {
public:
    struct Challenge {
        std::uint32_t version = 0;
        std::vector<std::uint8_t> program;
        std::vector<std::uint8_t> constants;
        std::uint64_t session_key = 0;
    };

    Rsb1();
    void set_build_hash(std::uint64_t h) { build_hash_ = h; }
    void set_process_markers(const std::vector<std::uint64_t>& m) { markers_ = m; }

    bool parse(const std::uint8_t* data, std::size_t n, Challenge& out) const;
    std::vector<std::uint8_t> solve(const Challenge& c) const;

    std::vector<std::uint8_t> handle(const std::uint8_t* data, std::size_t n) const;

private:
    std::uint64_t build_hash_ = 0;
    std::vector<std::uint64_t> markers_;

    std::uint64_t vm_step(std::uint64_t acc, std::uint8_t op,
                          std::uint64_t k, const Challenge& c) const;
};

} // namespace rhy::sec
