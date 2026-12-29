#pragma once
// Pegelumrechnung. Intern wird ausschließlich mit linearen Faktoren gerechnet,
// die Benutzeroberfläche und das Datenmodell arbeiten in dB.

#include <algorithm>
#include <cmath>
#include <limits>

namespace gdl::engine {

inline constexpr float kMinusInfDb = -std::numeric_limits<float>::infinity();
inline constexpr float kFaderMaxDb = 12.0f;
// Unterhalb dieser Grenze gilt ein Fader als -inf (vollständig stumm).
inline constexpr float kFaderFloorDb = -120.0f;
inline constexpr float kTrimMinDb = -24.0f;
inline constexpr float kTrimMaxDb = 24.0f;

inline float dbToLinear(float db) noexcept {
    if (!(db > kFaderFloorDb)) return 0.0f;  // fängt auch NaN und -inf ab
    return std::pow(10.0f, db / 20.0f);
}

inline float linearToDb(float lin) noexcept {
    if (!(lin > 0.0f)) return kMinusInfDb;
    return 20.0f * std::log10(lin);
}

inline float clampFaderDb(float db) noexcept {
    if (std::isnan(db)) return kMinusInfDb;
    if (db <= kFaderFloorDb) return kMinusInfDb;
    return std::min(db, kFaderMaxDb);
}

inline float clampTrimDb(float db) noexcept {
    if (std::isnan(db)) return 0.0f;
    return std::clamp(db, kTrimMinDb, kTrimMaxDb);
}

// Stereobreite (M/S): 0 = mono, 1 = unverändert, 2 = doppelt breit.
// Klang (Tilt, XY-Pad Y bei Mono-Kanälen): -1 = warm/dunkel, 0 = neutral, +1 = hell. ±6 dB um 800 Hz.
inline float clampTone(float t) noexcept {
    if (std::isnan(t)) return 0.0f;
    return std::clamp(t, -1.0f, 1.0f);
}

inline float clampWidth(float w) noexcept {
    if (std::isnan(w)) return 1.0f;
    return std::clamp(w, 0.0f, 2.0f);
}

inline float clampPan(float pan) noexcept {
    if (std::isnan(pan)) return 0.0f;
    return std::clamp(pan, -1.0f, 1.0f);
}

struct StereoGain {
    float left;
    float right;
};

// Konstante Leistung (-3 dB in der Mitte) für Mono-Quellen auf Stereo-Ziele.
inline StereoGain equalPowerPan(float pan) noexcept {
    constexpr float kHalfPi = 1.57079632679489661923f;
    const float angle = (clampPan(pan) + 1.0f) * 0.5f * kHalfPi;
    return {std::cos(angle), std::sin(angle)};
}

// Balance für Stereo-Quellen: Mitte = 0 dB auf beiden Seiten,
// die Gegenseite wird linear abgesenkt.
inline StereoGain stereoBalance(float pan) noexcept {
    const float p = clampPan(pan);
    return {p > 0.0f ? 1.0f - p : 1.0f, p < 0.0f ? 1.0f + p : 1.0f};
}

}  // namespace gdl::engine
