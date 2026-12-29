#include "gdl/engine/test_signal.hpp"

#include "gdl/engine/db.hpp"

#include <cmath>

namespace gdl::engine {

namespace {
constexpr double kTwoPi = 6.28318530717958647692;
}

SineGenerator::SineGenerator(double sampleRate, double frequencyHz, float levelDb)
    : increment_(kTwoPi * frequencyHz / sampleRate), amplitude_(dbToLinear(levelDb)) {}

void SineGenerator::render(float* out, std::size_t frames) noexcept {
    for (std::size_t i = 0; i < frames; ++i) {
        out[i] = amplitude_ * static_cast<float>(std::sin(phase_));
        phase_ += increment_;
        if (phase_ >= kTwoPi) phase_ -= kTwoPi;
    }
}

void SineGenerator::renderStereo(float* left, float* right, std::size_t frames) noexcept {
    render(left, frames);
    for (std::size_t i = 0; i < frames; ++i) right[i] = left[i];
}

}  // namespace gdl::engine
