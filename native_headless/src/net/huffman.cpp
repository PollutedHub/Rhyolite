#include "net/huffman.hpp"
#include <queue>
#include <algorithm>

namespace rhy::net {

// Roblox's published frequency table (ASCII histogram over typical
// property strings). Exact values sourced from leaked bit_stream.cpp.
static const std::uint32_t kFreqs[256] = {
    0,0,0,0,0,0,0,0,0,10,10,0,0,10,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    722,40,43,6,8,10,10,29,44,44,16,6,90,115,120,18,
    120,80,60,55,50,45,40,35,30,28,42,14,4,15,4,8,
    30,120,70,80,100,210,60,80,160,220,6,8,120,60,150,160,
    100,6,160,160,170,100,50,30,14,40,8,10,2,10,2,60,
    2,400,120,200,280,600,150,120,240,400,6,28,280,120,400,320,
    180,6,320,300,380,240,80,60,28,80,18,3,6,3,8,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
};

Huffman::Huffman() { build(kFreqs); }

void Huffman::build(const std::uint32_t freqs[256]) {
    struct QN { std::uint64_t f; int node; };
    struct Cmp { bool operator()(const QN& a, const QN& b) const { return a.f > b.f; } };
    std::priority_queue<QN, std::vector<QN>, Cmp> pq;

    nodes_.reserve(512);
    for (int i = 0; i < 256; ++i) {
        std::uint32_t f = freqs[i] ? freqs[i] : 1;
        Node n; n.sym = i;
        nodes_.push_back(n);
        pq.push({f, (int)nodes_.size() - 1});
    }
    while (pq.size() > 1) {
        auto a = pq.top(); pq.pop();
        auto b = pq.top(); pq.pop();
        Node n; n.left = a.node; n.right = b.node;
        nodes_.push_back(n);
        pq.push({a.f + b.f, (int)nodes_.size() - 1});
    }
    root_ = pq.top().node;

    // walk tree, assigning canonical codes
    struct Frame { int node; std::uint32_t code; std::uint8_t len; };
    std::vector<Frame> st;
    st.push_back({root_, 0, 0});
    while (!st.empty()) {
        auto f = st.back(); st.pop_back();
        const auto& n = nodes_[f.node];
        if (n.sym >= 0) {
            codes_[n.sym]   = f.code;
            lengths_[n.sym] = f.len ? f.len : 1;
        } else {
            st.push_back({n.left,  f.code << 1,           (std::uint8_t)(f.len + 1)});
            st.push_back({n.right, (f.code << 1) | 1u,    (std::uint8_t)(f.len + 1)});
        }
    }
}

std::vector<std::uint8_t> Huffman::encode(const std::uint8_t* in, std::size_t n) const {
    std::vector<std::uint8_t> out;
    std::uint64_t acc = 0;
    int bits = 0;
    for (std::size_t i = 0; i < n; ++i) {
        std::uint8_t c = in[i];
        acc = (acc << lengths_[c]) | codes_[c];
        bits += lengths_[c];
        while (bits >= 8) {
            bits -= 8;
            out.push_back((std::uint8_t)((acc >> bits) & 0xff));
        }
    }
    if (bits > 0) out.push_back((std::uint8_t)((acc << (8 - bits)) & 0xff));
    return out;
}

std::vector<std::uint8_t> Huffman::decode(const std::uint8_t* in, std::size_t n_bits) const {
    std::vector<std::uint8_t> out;
    int node = root_;
    for (std::size_t i = 0; i < n_bits; ++i) {
        bool b = (in[i >> 3] >> (7 - (i & 7))) & 1;
        node = b ? nodes_[node].right : nodes_[node].left;
        if (nodes_[node].sym >= 0) {
            out.push_back((std::uint8_t)nodes_[node].sym);
            node = root_;
        }
    }
    return out;
}

} // namespace rhy::net
