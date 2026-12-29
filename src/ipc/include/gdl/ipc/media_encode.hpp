#pragma once
// Umwandlung einer Aufnahme-WAV in MP3 oder AAC (M4A) über die in Windows eingebauten
// Media-Foundation-Encoder (MP3 ab Windows 8, AAC ab Windows 7). Auf anderen Systemen: nicht verfügbar.

#include <filesystem>
#include <cstdint>
#include <string>
#include <vector>

namespace gdl::ipc {

enum class LossyCodec { Mp3, Aac };

// Liest PCM-16/24- oder Float-WAV, schreibt out. Fehlertext in error. Bricht ab, wenn cancel true wird.
bool encodeLossy(const std::filesystem::path& wav, const std::filesystem::path& out, LossyCodec codec, std::string& error);

// true, wenn dieses System den Encoder hat
bool lossyAvailable(LossyCodec codec);

// Liest eine WAV-Datei (PCM 16/24 Bit, Float 32) vollständig als Float, interleaved.
bool readWavFile(const std::filesystem::path& wav, std::vector<float>& interleaved, std::uint32_t& rate, std::uint16_t& channels,
                 std::string& error);

}  // namespace gdl::ipc
