#pragma once
// Eigener FLAC-Encoder (RFC 9639) für die Aufnahme: Stereo, 24 Bit, feste Blockgröße 4096,
// Stereo-Dekorrelation (links/rechts/mitte/seite), feste Prädiktoren 0–4, Rice-Partitionen.
// Jeder Frame ist eigenständig dekodierbar; checkpoint() trägt die Gesamtlänge in STREAMINFO ein
// und leert die Puffer. Nach einem Absturz bleibt die Datei bis zum letzten Checkpoint gültig.

#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <span>
#include <vector>

namespace gdl::ipc {

class FlacWriter {
public:
    FlacWriter() = default;
    ~FlacWriter();
    FlacWriter(const FlacWriter&) = delete;
    FlacWriter& operator=(const FlacWriter&) = delete;

    bool open(const std::filesystem::path& path, std::uint32_t sampleRate, std::uint16_t channels = 2, std::uint32_t bitsPerSample = 24);
    bool write(std::span<const float> interleaved);  // ±1.0, Anzahl Vielfaches der Kanalzahl
    bool checkpoint(bool durable = false);            // nur ganze Frames: der Rest bleibt gepuffert
    bool close();                                     // schreibt den letzten (kürzeren) Block
    std::uint64_t framesWritten() const noexcept { return encodedFrames_ + pendingFrames(); }
    std::uint64_t bytesWritten() const noexcept { return fileBytes_; }
    // Datei bis hierher gültig (für die Rettung nach Absturz): Byte-Länge und Sample-Frames.
    std::uint64_t safeBytes() const noexcept { return safeBytes_; }
    std::uint64_t safeFrames() const noexcept { return safeFrames_; }
    bool isOpen() const noexcept { return file_ != nullptr; }

    static constexpr std::uint32_t kBlockSize = 4096;

    // Rettung: Datei auf safeBytes kürzen und Gesamtlänge eintragen.
    static bool repair(const std::filesystem::path& path, std::uint64_t safeBytes, std::uint64_t safeFrames);

private:
    std::size_t pendingFrames() const noexcept { return channels_ ? pending_[0].size() : 0; }
    bool encodeBlock(std::size_t n);
    bool writeTotal();

    std::FILE* file_ = nullptr;
    std::uint32_t sampleRate_ = 48000, bps_ = 24;
    std::uint16_t channels_ = 2;
    std::vector<std::int32_t> pending_[8];
    std::uint64_t encodedFrames_ = 0, frameNumber_ = 0, fileBytes_ = 0;
    std::uint64_t safeBytes_ = 0, safeFrames_ = 0;
    std::uint32_t minFrame_ = 0xFFFFFF, maxFrame_ = 0;
    std::vector<std::uint8_t> out_;
};

}  // namespace gdl::ipc
