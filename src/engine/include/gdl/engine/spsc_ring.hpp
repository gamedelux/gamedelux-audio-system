#pragma once
// Lock-freier Single-Producer/Single-Consumer-Ringbuffer.
// Speicher wird ausschließlich im Konstruktor angelegt; push/pop allokieren nie.

#include <atomic>
#include <cstddef>
#include <memory>
#include <span>
#include <stdexcept>

namespace gdl::engine {

template <typename T>
class SpscRing {
public:
    explicit SpscRing(std::size_t minCapacity) {
        if (minCapacity == 0) throw std::invalid_argument("SpscRing: Kapazität 0");
        std::size_t cap = 1;
        while (cap < minCapacity + 1) cap <<= 1;  // ein Slot bleibt frei
        capacity_ = cap;
        mask_ = cap - 1;
        data_ = std::make_unique<T[]>(cap);
    }

    SpscRing(const SpscRing&) = delete;
    SpscRing& operator=(const SpscRing&) = delete;

    std::size_t capacity() const noexcept { return capacity_ - 1; }

    std::size_t sizeApprox() const noexcept {
        const auto w = write_.load(std::memory_order_acquire);
        const auto r = read_.load(std::memory_order_acquire);
        return (w - r) & mask_;
    }

    // Freier Platz aus Sicht des Erzeugers (konservativ: eher zu wenig).
    std::size_t freeApprox() const noexcept { return capacity() - sizeApprox(); }

    bool push(const T& value) noexcept {
        const auto w = write_.load(std::memory_order_relaxed);
        const auto next = (w + 1) & mask_;
        if (next == read_.load(std::memory_order_acquire)) return false;
        data_[w] = value;
        write_.store(next, std::memory_order_release);
        return true;
    }

    bool pop(T& out) noexcept {
        const auto r = read_.load(std::memory_order_relaxed);
        if (r == write_.load(std::memory_order_acquire)) return false;
        out = data_[r];
        read_.store((r + 1) & mask_, std::memory_order_release);
        return true;
    }

    // Schreibt so viele Elemente wie Platz ist und liefert die Anzahl zurück.
    std::size_t pushBulk(std::span<const T> values) noexcept {
        std::size_t n = 0;
        for (const T& v : values) {
            if (!push(v)) break;
            ++n;
        }
        return n;
    }

    std::size_t popBulk(std::span<T> out) noexcept {
        std::size_t n = 0;
        for (T& v : out) {
            if (!pop(v)) break;
            ++n;
        }
        return n;
    }

private:
    std::unique_ptr<T[]> data_;
    std::size_t capacity_ = 0;
    std::size_t mask_ = 0;
    alignas(64) std::atomic<std::size_t> write_{0};
    alignas(64) std::atomic<std::size_t> read_{0};
};

}  // namespace gdl::engine
