#pragma once
#include <cstdint>
#include <vector>

namespace rhy::net {

// Roblox's static Huffman tree for string compression in replication payloads.
// The frequency table is well-documented in public RE notes; the encoder /
// decoder here rebuilds the canonical tree from it at startup.
class Huffman {
public:
    Huffman();
    std::vector<std::uint8_t> encode(const std::uint8_t* in, std::size_t n) const;
    std::vector<std::uint8_t> decode(const std::uint8_t* in, std::size_t n_bits) const;

private:
    struct Node { int left=-1, right=-1; int sym=-1; };
    std::vector<Node> nodes_;
    std::uint32_t codes_[256]{};
    std::uint8_t  lengths_[256]{};
    int root_ = -1;

    void build(const std::uint32_t freqs[256]);
};

} // namespace rhy::net
