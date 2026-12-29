#pragma once
// Deterministischer Sinus-Testsignalgenerator (allokationsfrei, Audio-Thread-tauglich).

#include <cstddef>

namespace gdl::engine {

class SineGenerator {
public:
    SineGenerator(double sampleRate, double frequencyHz, float levelDb);
    void render(float* out, std::size_t frames) noexcept;
    void renderStereo(float* left, float* right, std::size_t frames) noexcept;

private:
    double phase_ = 0.0;
    double increment_ = 0.0;
    float amplitude_ = 0.0f;
};

}  // namespace gdl::engine
