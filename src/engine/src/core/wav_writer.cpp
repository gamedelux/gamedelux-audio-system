#include "gdl/engine/wav_writer.hpp"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>

#ifdef _WIN32
#include <io.h>
#else
#include <unistd.h>
#endif

namespace gdl::engine {

namespace {
void put16(std::uint8_t* p, std::uint16_t v) {
    p[0] = static_cast<std::uint8_t>(v);
    p[1] = static_cast<std::uint8_t>(v >> 8);
}
void put32(std::uint8_t* p, std::uint32_t v) {
    for (int i = 0; i < 4; ++i) p[i] = static_cast<std::uint8_t>(v >> (8 * i));
}
std::uint32_t get32(const std::uint8_t* p) {
    return static_cast<std::uint32_t>(p[0]) | (static_cast<std::uint32_t>(p[1]) << 8) | (static_cast<std::uint32_t>(p[2]) << 16) |
           (static_cast<std::uint32_t>(p[3]) << 24);
}
std::FILE* openFile(const std::filesystem::path& path, const char* mode) {
#ifdef _WIN32
    std::wstring m(mode, mode + std::strlen(mode));
    return _wfopen(path.wstring().c_str(), m.c_str());
#else
    return std::fopen(path.string().c_str(), mode);
#endif
}
// Float-Header: RIFF + fmt(18) + fact + data = 58 Byte; PCM: RIFF + fmt(16) + data = 44 Byte.
constexpr std::uint32_t kFloatHeader = 58, kPcmHeader = 44;
}  // namespace

WavWriter::~WavWriter() { close(); }

std::uint32_t WavWriter::bytesPerSample() const noexcept {
    return format_ == WavSampleFormat::Float32 ? 4u : format_ == WavSampleFormat::Pcm24 ? 3u : 2u;
}

bool WavWriter::open(const std::filesystem::path& path, std::uint32_t sampleRate, std::uint16_t channels, WavSampleFormat format) {
    close();
    if (channels == 0) return false;
    file_ = openFile(path, "wb");
    if (!file_) return false;
    channels_ = channels;
    format_ = format;
    frames_ = 0;
    const std::uint32_t bps = bytesPerSample();
    const bool isFloat = format == WavSampleFormat::Float32;
    headerSize_ = isFloat ? kFloatHeader : kPcmHeader;
    std::array<std::uint8_t, kFloatHeader> h{};
    std::memcpy(&h[0], "RIFF", 4);
    put32(&h[4], headerSize_ - 8);
    std::memcpy(&h[8], "WAVE", 4);
    std::memcpy(&h[12], "fmt ", 4);
    put32(&h[16], isFloat ? 18 : 16);
    put16(&h[20], isFloat ? 3 : 1);  // WAVE_FORMAT_IEEE_FLOAT / WAVE_FORMAT_PCM
    put16(&h[22], channels);
    put32(&h[24], sampleRate);
    put32(&h[28], sampleRate * channels * bps);
    put16(&h[32], static_cast<std::uint16_t>(channels * bps));
    put16(&h[34], static_cast<std::uint16_t>(bps * 8));
    if (isFloat) {
        put16(&h[36], 0);
        std::memcpy(&h[38], "fact", 4);
        put32(&h[42], 4);
        std::memcpy(&h[50], "data", 4);
    } else {
        std::memcpy(&h[36], "data", 4);
    }
    return std::fwrite(h.data(), 1, headerSize_, file_) == headerSize_;
}

bool WavWriter::write(std::span<const float> interleaved) {
    if (!file_ || interleaved.size() % channels_ != 0) return false;
    std::size_t n = 0;
    if (format_ == WavSampleFormat::Float32) {
        // Little-Endian-Plattformen (x64/ARM64 Windows) schreiben float direkt.
        n = std::fwrite(interleaved.data(), sizeof(float), interleaved.size(), file_);
    } else {
        const std::uint32_t bps = bytesPerSample();
        buf_.resize(interleaved.size() * bps);
        std::uint8_t* p = buf_.data();
        for (float x : interleaved) {
            if (!std::isfinite(x)) x = 0.0f;
            x = std::clamp(x, -1.0f, 1.0f);
            if (format_ == WavSampleFormat::Pcm24) {
                const auto v = static_cast<std::int32_t>(std::lrint(static_cast<double>(x) * 8388607.0));
                p[0] = static_cast<std::uint8_t>(v);
                p[1] = static_cast<std::uint8_t>(v >> 8);
                p[2] = static_cast<std::uint8_t>(v >> 16);
                p += 3;
            } else {
                // TPDF-Dither (±1 LSB), damit leise Passagen nicht körnig werden
                auto rnd = [this] { dither_ = dither_ * 1664525u + 1013904223u; return static_cast<double>(dither_ >> 8) / 16777216.0; };
                const double d = rnd() - rnd();
                const auto v = static_cast<std::int32_t>(std::clamp(std::lrint(static_cast<double>(x) * 32767.0 + d), -32768L, 32767L));
                p[0] = static_cast<std::uint8_t>(v);
                p[1] = static_cast<std::uint8_t>(v >> 8);
                p += 2;
            }
        }
        n = std::fwrite(buf_.data(), bps, interleaved.size(), file_);
    }
    frames_ += n / channels_;
    return n == interleaved.size();
}

bool WavWriter::writeSizes() {
    const std::uint64_t data = dataBytes();
    if (data > 0xFFFFFFFFull - headerSize_) return false;
    std::uint8_t b[4];
    bool ok = true;
    put32(b, static_cast<std::uint32_t>(headerSize_ - 8 + data));
    ok = ok && std::fseek(file_, 4, SEEK_SET) == 0 && std::fwrite(b, 1, 4, file_) == 4;
    if (format_ == WavSampleFormat::Float32) {
        put32(b, static_cast<std::uint32_t>(frames_));
        ok = ok && std::fseek(file_, 46, SEEK_SET) == 0 && std::fwrite(b, 1, 4, file_) == 4;
    }
    put32(b, static_cast<std::uint32_t>(data));
    ok = ok && std::fseek(file_, static_cast<long>(headerSize_ - 4), SEEK_SET) == 0 && std::fwrite(b, 1, 4, file_) == 4;
    ok = ok && std::fseek(file_, 0, SEEK_END) == 0;
    return ok;
}

bool WavWriter::checkpoint(bool durable) {
    if (!file_) return false;
    bool ok = writeSizes() && std::fflush(file_) == 0;
#ifdef _WIN32
    if (ok && durable) ok = _commit(_fileno(file_)) == 0;
#else
    if (ok && durable) ok = fsync(fileno(file_)) == 0;
#endif
    return ok;
}

void WavWriter::addCue(std::uint64_t frame, std::string label) {
    if (frame > 0xFFFFFFFFull) return;
    cues_.push_back({static_cast<std::uint32_t>(frame), std::move(label)});
}

bool WavWriter::writeCues() {
    if (cues_.empty()) return true;
    std::vector<std::uint8_t> out;
    auto p32 = [&](std::uint32_t v) { for (int i = 0; i < 4; ++i) out.push_back(static_cast<std::uint8_t>(v >> (8 * i))); };
    auto tag = [&](const char* t) { out.insert(out.end(), t, t + 4); };
    if (dataBytes() % 2) out.push_back(0);  // Chunks beginnen auf geraden Positionen
    tag("cue ");
    p32(static_cast<std::uint32_t>(4 + 24 * cues_.size()));
    p32(static_cast<std::uint32_t>(cues_.size()));
    for (std::size_t i = 0; i < cues_.size(); ++i) {
        p32(static_cast<std::uint32_t>(i + 1));  // ID
        p32(cues_[i].frame);                     // Position (ohne Playlist = Sample-Frame)
        tag("data");
        p32(0);
        p32(0);
        p32(cues_[i].frame);  // Sample-Offset im data-Chunk
    }
    std::vector<std::uint8_t> adtl;
    for (std::size_t i = 0; i < cues_.size(); ++i) {
        const auto& l = cues_[i].label;
        const std::uint32_t len = static_cast<std::uint32_t>(4 + l.size() + 1);
        const char* t = "labl";
        adtl.insert(adtl.end(), t, t + 4);
        for (int k = 0; k < 4; ++k) adtl.push_back(static_cast<std::uint8_t>(len >> (8 * k)));
        for (int k = 0; k < 4; ++k) adtl.push_back(static_cast<std::uint8_t>((i + 1) >> (8 * k)));
        adtl.insert(adtl.end(), l.begin(), l.end());
        adtl.push_back(0);
        if (len % 2) adtl.push_back(0);
    }
    tag("LIST");
    p32(static_cast<std::uint32_t>(4 + adtl.size()));
    tag("adtl");
    out.insert(out.end(), adtl.begin(), adtl.end());
    if (std::fseek(file_, 0, SEEK_END) != 0 || std::fwrite(out.data(), 1, out.size(), file_) != out.size()) return false;
    // RIFF-Größe inkl. der neuen Chunks (gerechnet statt ftell: long ist unter Windows 32 Bit)
    const std::uint64_t end = headerSize_ + dataBytes() + out.size();
    if (end - 8 > 0xFFFFFFFFull) return false;
    std::uint8_t b[4];
    put32(b, static_cast<std::uint32_t>(end - 8));
    return std::fseek(file_, 4, SEEK_SET) == 0 && std::fwrite(b, 1, 4, file_) == 4;
}

bool WavWriter::close() {
    if (!file_) return true;
    bool ok = writeSizes();
    ok = ok && writeCues();
    ok = (std::fclose(file_) == 0) && ok;
    file_ = nullptr;
    cues_.clear();
    return ok;
}

std::int64_t WavWriter::repair(const std::filesystem::path& path) {
    std::error_code ec;
    const auto size = std::filesystem::file_size(path, ec);
    if (ec || size < kPcmHeader) return -1;
    std::FILE* f = openFile(path, "r+b");
    if (!f) return -1;
    std::array<std::uint8_t, 12> riff{};
    std::int64_t result = -1;
    if (std::fread(riff.data(), 1, 12, f) == 12 && std::memcmp(&riff[0], "RIFF", 4) == 0 && std::memcmp(&riff[8], "WAVE", 4) == 0) {
        // Chunks bis "data" durchgehen; dabei Block-Ausrichtung aus "fmt " merken.
        std::uint64_t pos = 12;
        std::uint16_t blockAlign = 0;
        bool isFloat = false;
        long factPos = -1;
        while (pos + 8 <= size) {
            std::array<std::uint8_t, 8> ch{};
            if (std::fseek(f, static_cast<long>(pos), SEEK_SET) != 0 || std::fread(ch.data(), 1, 8, f) != 8) break;
            const std::uint32_t len = get32(&ch[4]);
            if (std::memcmp(&ch[0], "fmt ", 4) == 0 && len >= 16) {
                std::array<std::uint8_t, 16> fmt{};
                if (std::fread(fmt.data(), 1, 16, f) != 16) break;
                isFloat = (fmt[0] | (fmt[1] << 8)) == 3;
                blockAlign = static_cast<std::uint16_t>(fmt[12] | (fmt[13] << 8));
            } else if (std::memcmp(&ch[0], "fact", 4) == 0) {
                factPos = static_cast<long>(pos + 8);
            } else if (std::memcmp(&ch[0], "data", 4) == 0) {
                if (blockAlign == 0) break;
                const std::uint64_t dataStart = pos + 8;
                std::uint64_t data = (size - dataStart) / blockAlign * blockAlign;
                // Sauber geschlossene Datei mit Chunks hinter den Daten (z. B. Cue-Marker): angegebene Größe behalten
                const std::uint64_t declared = len;
                if (declared > 0 && declared % blockAlign == 0 && dataStart + declared + 8 <= size) {
                    std::array<std::uint8_t, 4> next{};
                    const std::uint64_t at = dataStart + declared + (declared % 2);
                    if (std::fseek(f, static_cast<long>(at), SEEK_SET) == 0 && std::fread(next.data(), 1, 4, f) == 4 &&
                        (std::memcmp(next.data(), "cue ", 4) == 0 || std::memcmp(next.data(), "LIST", 4) == 0))
                        data = declared;
                }
                data = std::min<std::uint64_t>(data, 0xFFFFFFFFull - dataStart);
                std::uint8_t b[4];
                bool ok = true;
                put32(b, static_cast<std::uint32_t>(dataStart - 8 + data));
                ok = ok && std::fseek(f, 4, SEEK_SET) == 0 && std::fwrite(b, 1, 4, f) == 4;
                put32(b, static_cast<std::uint32_t>(data));
                ok = ok && std::fseek(f, static_cast<long>(pos + 4), SEEK_SET) == 0 && std::fwrite(b, 1, 4, f) == 4;
                if (isFloat && factPos > 0) {
                    put32(b, static_cast<std::uint32_t>(data / blockAlign));
                    ok = ok && std::fseek(f, factPos, SEEK_SET) == 0 && std::fwrite(b, 1, 4, f) == 4;
                }
                if (ok) result = static_cast<std::int64_t>(data / blockAlign);
                break;
            }
            pos += 8 + len + (len & 1u);
        }
    }
    std::fclose(f);
    // Ein halber Frame am Ende liegt hinter "data" und wird von Playern ignoriert.
    return result;
}

}  // namespace gdl::engine
