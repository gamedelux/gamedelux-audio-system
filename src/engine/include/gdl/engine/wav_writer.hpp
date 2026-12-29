#pragma once
// WAV-Schreiber (nicht für den Audio-Thread): 32-Bit Float, 24-Bit oder 16-Bit PCM.
// Absturzsicher: checkpoint() schreibt die Header-Größen fest und leert die Puffer, sodass die Datei
// bis zu diesem Punkt jederzeit abspielbar ist. repair() stellt eine abgebrochene Datei wieder her.

#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <span>
#include <string>
#include <vector>

namespace gdl::engine {

enum class WavSampleFormat : std::uint8_t { Float32, Pcm24, Pcm16 };

class WavWriter {
public:
    WavWriter() = default;
    ~WavWriter();
    WavWriter(const WavWriter&) = delete;
    WavWriter& operator=(const WavWriter&) = delete;

    bool open(const std::filesystem::path& path, std::uint32_t sampleRate, std::uint16_t channels,
              WavSampleFormat format = WavSampleFormat::Float32);
    // Interleaved-Samples (float, ±1.0); Anzahl muss ein Vielfaches der Kanalzahl sein.
    bool write(std::span<const float> interleaved);
    // Header-Größen auf den aktuellen Stand, Puffer an das Betriebssystem; durable = zusätzlich auf die Platte.
    bool checkpoint(bool durable = false);
    bool close();  // schreibt die Header-Größen fest (und gesammelte Cue-Marker)
    // Marker an Frame-Position (ab Dateianfang); landet beim Schließen als "cue "- und "LIST/adtl/labl"-Chunk
    // hinter den Audiodaten – DAWs wie Reaper, Audition oder Wavelab zeigen sie direkt an.
    void addCue(std::uint64_t frame, std::string label);
    std::uint64_t framesWritten() const noexcept { return frames_; }
    std::uint64_t dataBytes() const noexcept { return frames_ * channels_ * bytesPerSample(); }
    std::uint32_t bytesPerSample() const noexcept;
    bool isOpen() const noexcept { return file_ != nullptr; }

    // Repariert eine abgebrochene WAV-Datei (Größen im Header aus der Dateilänge, halbe Frames werden
    // abgeschnitten). Liefert die Anzahl gültiger Frames oder -1, wenn die Datei kein lesbares WAV ist.
    static std::int64_t repair(const std::filesystem::path& path);

private:
    bool writeSizes();
    bool writeCues();
    struct Cue {
        std::uint32_t frame;
        std::string label;
    };
    std::vector<Cue> cues_;
    std::FILE* file_ = nullptr;
    std::uint16_t channels_ = 0;
    WavSampleFormat format_ = WavSampleFormat::Float32;
    std::uint32_t headerSize_ = 0;
    std::uint64_t frames_ = 0;
    std::uint32_t dither_ = 0x1234567u;
    std::vector<std::uint8_t> buf_;
};

}  // namespace gdl::engine
