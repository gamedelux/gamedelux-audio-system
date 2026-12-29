#pragma once
// Stabile 128-Bit-IDs (UUID v4) für Kanäle, Busse, Routen und Gruppen.

#include <array>
#include <cstdint>
#include <functional>
#include <optional>
#include <string>
#include <string_view>

namespace gdl::engine {

struct Uuid {
    std::array<std::uint8_t, 16> bytes{};

    static Uuid generate();  // nicht im Audio-Thread aufrufen
    static std::optional<Uuid> parse(std::string_view text);
    std::string toString() const;
    bool isNil() const noexcept;

    friend bool operator==(const Uuid&, const Uuid&) = default;
    friend auto operator<=>(const Uuid&, const Uuid&) = default;
};

struct UuidHash {
    std::size_t operator()(const Uuid& id) const noexcept {
        std::uint64_t h = 1469598103934665603ull;
        for (auto b : id.bytes) {
            h ^= b;
            h *= 1099511628211ull;
        }
        return static_cast<std::size_t>(h);
    }
};

}  // namespace gdl::engine
