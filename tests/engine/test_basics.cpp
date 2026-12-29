#include "gdl/engine/db.hpp"
#include "gdl/engine/spsc_ring.hpp"
#include "gdl/engine/uuid.hpp"
#include "gdl/engine/wav_writer.hpp"
#include "test_harness.hpp"

#include <cstdio>
#include <filesystem>
#include <set>

using namespace gdl::engine;

TEST_CASE("dB: Unity, -inf und Grenzen") {
    CHECK_NEAR(dbToLinear(0.0f), 1.0, 1e-6);
    CHECK_NEAR(dbToLinear(-6.0206f), 0.5, 1e-4);
    CHECK_NEAR(dbToLinear(12.0f), 3.98107, 1e-4);
    CHECK(dbToLinear(kMinusInfDb) == 0.0f);
    CHECK(dbToLinear(-200.0f) == 0.0f);
    CHECK(dbToLinear(std::nanf("")) == 0.0f);
    CHECK(clampFaderDb(30.0f) == kFaderMaxDb);
    CHECK(std::isinf(clampFaderDb(-130.0f)));
    CHECK(std::isinf(clampFaderDb(std::nanf(""))));
    CHECK(std::isinf(linearToDb(0.0f)));
    CHECK_NEAR(linearToDb(dbToLinear(-17.5f)), -17.5, 1e-4);
}

TEST_CASE("Pan: Equal-Power -3 dB Mitte, Balance Unity Mitte") {
    auto c = equalPowerPan(0.0f);
    CHECK_NEAR(c.left, 0.70710678, 1e-6);
    CHECK_NEAR(c.right, 0.70710678, 1e-6);
    auto l = equalPowerPan(-1.0f);
    CHECK_NEAR(l.left, 1.0, 1e-6);
    CHECK_NEAR(l.right, 0.0, 1e-6);
    auto b = stereoBalance(0.0f);
    CHECK(b.left == 1.0f && b.right == 1.0f);
    auto br = stereoBalance(0.5f);
    CHECK_NEAR(br.left, 0.5, 1e-6);
    CHECK(br.right == 1.0f);
}

TEST_CASE("UUID: Erzeugung eindeutig, Parse-Roundtrip, Fehlerformat") {
    std::set<std::string> seen;
    for (int i = 0; i < 1000; ++i) seen.insert(Uuid::generate().toString());
    CHECK(seen.size() == 1000);
    const auto id = Uuid::generate();
    const auto parsed = Uuid::parse(id.toString());
    CHECK(parsed.has_value() && *parsed == id);
    CHECK(id.toString()[14] == '4');
    CHECK(!Uuid::parse("not-a-uuid").has_value());
    CHECK(!Uuid::parse("123e4567-e89b-12d3-a456-42661417400g").has_value());
    CHECK(Uuid{}.isNil());
}

TEST_CASE("SPSC-Ring: Kapazität, FIFO, voll/leer") {
    SpscRing<int> ring(3);
    CHECK(ring.capacity() >= 3);
    int v = 0;
    CHECK(!ring.pop(v));
    for (int i = 0; i < static_cast<int>(ring.capacity()); ++i) CHECK(ring.push(i));
    CHECK(!ring.push(99));
    for (int i = 0; i < static_cast<int>(ring.capacity()); ++i) {
        CHECK(ring.pop(v));
        CHECK(v == i);
    }
    CHECK(ring.sizeApprox() == 0);
}

TEST_CASE("WAV: Float-Header und Datengröße korrekt") {
    const auto path = std::filesystem::temp_directory_path() / "gdl_wav_test.wav";
    {
        WavWriter w;
        CHECK(w.open(path, 48000, 2));
        std::vector<float> data(960, 0.25f);
        CHECK(w.write(data));
        CHECK(w.framesWritten() == 480);
        CHECK(w.close());
    }
    CHECK(std::filesystem::file_size(path) == 58 + 960 * 4);
    std::FILE* f = std::fopen(path.string().c_str(), "rb");
    unsigned char h[58];
    CHECK(f && std::fread(h, 1, 58, f) == 58);
    if (f) std::fclose(f);
    CHECK(h[20] == 3);  // IEEE float
    const unsigned dataSize = h[54] | (h[55] << 8) | (h[56] << 16) | (static_cast<unsigned>(h[57]) << 24);
    CHECK(dataSize == 3840);
    std::filesystem::remove(path);
}
