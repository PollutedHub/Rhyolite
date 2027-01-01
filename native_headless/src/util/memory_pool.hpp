#pragma once
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <new>
#include <atomic>

namespace rhy::mem {

class Arena {
public:
    explicit Arena(std::size_t bytes) : cap_(bytes) {
        base_ = static_cast<std::uint8_t*>(std::malloc(bytes));
        if (!base_) std::abort();
        for (auto& b : bins_) b.store(nullptr, std::memory_order_relaxed);
    }
    ~Arena() { std::free(base_); }
    Arena(const Arena&) = delete;
    Arena& operator=(const Arena&) = delete;

    void* alloc(std::size_t n) {
        n = align_up(n, 16);
        int b = bin_for(n);
        if (b >= 0) {
            Node* h = bins_[b].load(std::memory_order_acquire);
            while (h && !bins_[b].compare_exchange_weak(
                       h, h->next, std::memory_order_acq_rel)) {}
            if (h) return h;
            n = bin_size(b);
        }
        std::size_t off = head_.fetch_add(n, std::memory_order_relaxed);
        if (off + n > cap_) { head_.fetch_sub(n); return nullptr; }
        return base_ + off;
    }

    void free(void* p, std::size_t n) {
        if (!p) return;
        n = align_up(n, 16);
        int b = bin_for(n);
        if (b < 0) return;
        Node* node = static_cast<Node*>(p);
        Node* h = bins_[b].load(std::memory_order_relaxed);
        do { node->next = h; } while (
            !bins_[b].compare_exchange_weak(h, node, std::memory_order_acq_rel));
    }

    std::size_t used() const { return head_.load(std::memory_order_relaxed); }
    std::size_t capacity() const { return cap_; }

private:
    struct Node { Node* next; };
    static std::size_t align_up(std::size_t n, std::size_t a) {
        return (n + a - 1) & ~(a - 1);
    }
    static constexpr std::size_t bin_size(int i) { return std::size_t(16) << i; }
    static int bin_for(std::size_t n) {
        for (int i = 0; i < 12; ++i) if (n <= bin_size(i)) return i;
        return -1;
    }
    std::uint8_t* base_ = nullptr;
    std::size_t cap_ = 0;
    std::atomic<std::size_t> head_{0};
    std::atomic<Node*> bins_[12];
};

template <class T>
class PoolAllocator {
public:
    using value_type = T;
    explicit PoolAllocator(Arena* a) noexcept : arena_(a) {}
    template <class U> PoolAllocator(const PoolAllocator<U>& o) noexcept
        : arena_(o.arena_) {}
    T* allocate(std::size_t n) {
        void* p = arena_->alloc(n * sizeof(T));
        if (!p) throw std::bad_alloc();
        return static_cast<T*>(p);
    }
    void deallocate(T* p, std::size_t n) noexcept { arena_->free(p, n * sizeof(T)); }
    Arena* arena_;
};

template <class T, class U>
bool operator==(const PoolAllocator<T>& a, const PoolAllocator<U>& b) noexcept { return a.arena_ == b.arena_; }
template <class T, class U>
bool operator!=(const PoolAllocator<T>& a, const PoolAllocator<U>& b) noexcept { return !(a == b); }

} // namespace rhy::mem
