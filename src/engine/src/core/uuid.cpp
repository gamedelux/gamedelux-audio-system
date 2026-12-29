#include "gdl/engine/uuid.hpp"

#include <random>

namespace gdl::engine {

Uuid Uuid::generate() {
    static thread_local std::mt19937_64 rng{std::random_device{}()};
    Uuid id;
    for (int i = 0; i < 2; ++i) {
        const std::uint64_t v = rng();
        for (int b = 0; b < 8; ++b) {
            id.bytes[static_cast<std::size_t>(i * 8 + b)] = static_cast<std::uint8_t>(v >> (b * 8));
        }
    }
    id.bytes[6] = static_cast<std::uint8_t>((id.bytes[6] & 0x0F) | 0x40);  // Version 4
    id.bytes[8] = static_cast<std::uint8_t>((id.bytes[8] & 0x3F) | 0x80);  // Variante RFC 4122
    return id;
}

static int hexValue(char c) {
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return -1;
}

std::optional<Uuid> Uuid::parse(std::string_view text) {
    if (text.size() != 36) return std::nullopt;
    Uuid id;
    std::size_t byte = 0;
    for (std::size_t i = 0; i < text.size();) {
        if (i == 8 || i == 13 || i == 18 || i == 23) {
            if (text[i] != '-') return std::nullopt;
            ++i;
            continue;
        }
        const int hi = hexValue(text[i]);
        const int lo = hexValue(text[i + 1]);
        if (hi < 0 || lo < 0 || byte >= 16) return std::nullopt;
        id.bytes[byte++] = static_cast<std::uint8_t>((hi << 4) | lo);
        i += 2;
    }
    if (byte != 16) return std::nullopt;
    return id;
}

std::string Uuid::toString() const {
    static constexpr char kHex[] = "0123456789abcdef";
    std::string s;
    s.reserve(36);
    for (std::size_t i = 0; i < 16; ++i) {
        if (i == 4 || i == 6 || i == 8 || i == 10) s.push_back('-');
        s.push_back(kHex[bytes[i] >> 4]);
        s.push_back(kHex[bytes[i] & 0x0F]);
    }
    return s;
}

bool Uuid::isNil() const noexcept {
    for (auto b : bytes) {
        if (b != 0) return false;
    }
    return true;
}

}  // namespace gdl::engine
