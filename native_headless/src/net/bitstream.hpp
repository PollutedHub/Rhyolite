#pragma once
#include <cstdint>
#include <cstddef>
#include <cstring>
#include <vector>
#include <string>
#include <string_view>
#include "datatypes/vector3.hpp"
#include "datatypes/cframe.hpp"

namespace rhy::net {

// Bit-level reader / writer matching Roblox's big-endian, MSB-first packing.
class BitStream {
public:
    BitStream() = default;
    explicit BitStream(std::vector<std::uint8_t> data) : buf_(std::move(data)) {}

    const std::vector<std::uint8_t>& data() const { return buf_; }
    std::vector<std::uint8_t>&       data()       { return buf_; }
    std::size_t bit_pos()  const { return read_pos_; }
    std::size_t bit_size() const { return buf_.size() * 8; }
    std::size_t bits_left() const { return bit_size() - read_pos_; }
    void reset_read() { read_pos_ = 0; }
    void clear() { buf_.clear(); write_pos_ = 0; read_pos_ = 0; }

    void write_bit(bool b) {
        ensure(1);
        if (b) buf_[write_pos_ >> 3] |= (1u << (7 - (write_pos_ & 7)));
        ++write_pos_;
    }
    bool read_bit() {
        if (read_pos_ >= bit_size()) return false;
        bool v = (buf_[read_pos_ >> 3] >> (7 - (read_pos_ & 7))) & 1;
        ++read_pos_;
        return v;
    }
    void write_bits(std::uint64_t value, int n) {
        for (int i = n - 1; i >= 0; --i) write_bit((value >> i) & 1);
    }
    std::uint64_t read_bits(int n) {
        std::uint64_t v = 0;
        for (int i = 0; i < n; ++i) v = (v << 1) | read_bit();
        return v;
    }

    void write_u8(std::uint8_t v)  { write_bits(v, 8); }
    void write_u16(std::uint16_t v){ write_bits(v, 16); }
    void write_u32(std::uint32_t v){ write_bits(v, 32); }
    void write_u64(std::uint64_t v){ write_bits(v, 64); }
    void write_i32(std::int32_t v) { write_bits(static_cast<std::uint32_t>(v), 32); }

    std::uint8_t  read_u8()  { return (std::uint8_t)read_bits(8); }
    std::uint16_t read_u16() { return (std::uint16_t)read_bits(16); }
    std::uint32_t read_u32() { return (std::uint32_t)read_bits(32); }
    std::uint64_t read_u64() { return read_bits(64); }
    std::int32_t  read_i32() { return (std::int32_t)read_bits(32); }

    void write_float(float f) {
        std::uint32_t v;
        std::memcpy(&v, &f, 4);
        write_u32(v);
    }
    float read_float() {
        std::uint32_t v = read_u32();
        float f;
        std::memcpy(&f, &v, 4);
        return f;
    }

    // Z-encoded variable-length integer (1..5 bytes), used for property IDs.
    void write_zigzag(std::int32_t v) {
        std::uint32_t z = (static_cast<std::uint32_t>(v) << 1) ^
                          static_cast<std::uint32_t>(v >> 31);
        while (z >= 0x80) { write_u8((std::uint8_t)(z | 0x80)); z >>= 7; }
        write_u8((std::uint8_t)z);
    }
    std::int32_t read_zigzag() {
        std::uint32_t z = 0;
        int shift = 0;
        std::uint8_t b;
        do { b = read_u8(); z |= (std::uint32_t)(b & 0x7f) << shift; shift += 7; }
        while (b & 0x80);
        return (std::int32_t)((z >> 1) ^ -(std::int32_t)(z & 1));
    }

    void write_string(std::string_view s) {
        write_u32((std::uint32_t)s.size());
        for (char c : s) write_u8((std::uint8_t)c);
    }
    std::string read_string() {
        std::uint32_t n = read_u32();
        std::string s; s.reserve(n);
        for (std::uint32_t i = 0; i < n; ++i) s.push_back((char)read_u8());
        return s;
    }

    void write_vector3(dt::Vector3 v) {
        write_float(v.x); write_float(v.y); write_float(v.z);
    }
    dt::Vector3 read_vector3() {
        return { read_float(), read_float(), read_float() };
    }

    // CFrame: 1 byte rotation id (0 = raw 9 floats), then matrix + position.
    void write_cframe(const dt::CFrame& c) {
        write_u8(0);
        write_float(c.r00); write_float(c.r01); write_float(c.r02);
        write_float(c.r10); write_float(c.r11); write_float(c.r12);
        write_float(c.r20); write_float(c.r21); write_float(c.r22);
        write_vector3(c.p);
    }
    dt::CFrame read_cframe() {
        (void)read_u8();
        dt::CFrame c;
        c.r00 = read_float(); c.r01 = read_float(); c.r02 = read_float();
        c.r10 = read_float(); c.r11 = read_float(); c.r12 = read_float();
        c.r20 = read_float(); c.r21 = read_float(); c.r22 = read_float();
        c.p   = read_vector3();
        return c;
    }

    void append_bytes(const void* p, std::size_t n) {
        std::size_t start = buf_.size();
        if (write_pos_ & 7) { // byte-align writes then copy
            std::size_t need = (write_pos_ + 7) / 8;
            if (buf_.size() < need) buf_.resize(need);
            write_pos_ = need * 8;
            start = need;
        }
        buf_.resize(start + n);
        std::memcpy(buf_.data() + start, p, n);
        write_pos_ += n * 8;
    }

private:
    void ensure(std::size_t bits) {
        std::size_t need = (write_pos_ + bits + 7) / 8;
        if (buf_.size() < need) buf_.resize(need, 0);
    }

    std::vector<std::uint8_t> buf_;
    std::size_t write_pos_ = 0;
    std::size_t read_pos_  = 0;
};

} // namespace rhy::net
