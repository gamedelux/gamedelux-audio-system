#pragma once
// Soundboard-Player im Audio-Host. Spielt vorab dekodierte Klänge (48 kHz Stereo, Float) direkt in einen
// Eingang des Mischpults ("player:soundboard") – damit laufen Pads durch Kanalzug, Fader, DSP, Routing,
// Aufnahme und Panic wie jede andere Quelle.
//
// Threads: load/play/stop/... aus dem Steuer-Thread, render() aus dem Audio-Thread. Der Audio-Thread nimmt
// die Sperre nur mit try_lock (blockiert nie); hält der Steuer-Thread sie gerade (Mikrosekunden), bleibt das
// Soundboard für diesen einen Block still. Klänge werden nie im Audio-Thread freigegeben.

#include <atomic>
#include <cstdint>
#include <filesystem>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

namespace gdl::ipc {

enum class PadMode : std::uint8_t {
    Once,    // Druck spielt von vorn (läuft es schon: neu starten)
    Toggle,  // Druck startet, nächster Druck stoppt
    Loop,    // Schleife, nächster Druck stoppt
    Hold,    // spielt, solange gedrückt (Loslassen stoppt)
};

bool parsePadMode(const std::string& s, PadMode& out);

struct SoundClip {
    std::vector<float> data;  // interleaved Stereo
    std::uint64_t frames = 0;
    std::filesystem::path path;
};

// Liest eine Audiodatei (Windows: alles, was Media Foundation kann – WAV, MP3, FLAC, AAC/M4A, WMA …;
// sonst WAV) und wandelt sie in Stereo mit der Zielrate.
std::shared_ptr<SoundClip> decodeSoundFile(const std::filesystem::path& path, std::uint32_t rate, std::string& error,
                                           double maxSeconds = 600.0);

struct PadState {
    std::string pad;
    double position = 0;  // Sekunden
    double length = 0;
    bool looping = false;
};

class SoundPlayer {
public:
    explicit SoundPlayer(std::uint32_t rate = 48000) : rate_(rate) {}

    // --- Steuer-Thread ---
    // Lädt (oder behält) den Klang eines Pads. false + error, wenn die Datei nicht geht.
    bool load(const std::string& pad, const std::filesystem::path& path, std::string& error);
    void unload(const std::string& pad);
    bool loaded(const std::string& pad) const;
    // Pad gedrückt. Lädt bei Bedarf (path leer = schon geladen). exclusive: alle anderen Pads stoppen.
    // Liefert true, wenn das Pad jetzt spielt (Toggle/Loop: false = gestoppt).
    bool press(const std::string& pad, const std::filesystem::path& path, float gainDb, PadMode mode, bool exclusive, std::string& error);
    void release(const std::string& pad);  // Halten: Loslassen
    void stop(const std::string& pad);
    void stopAll();
    void setGain(const std::string& pad, float gainDb);
    std::vector<PadState> playing() const;
    // Gesamt-Speicher der geladenen Klänge (Bytes); über dem Limit lehnt load ab.
    std::uint64_t memoryBytes() const;
    std::uint64_t memoryLimit = 1024ull * 1024 * 1024;
    double maxSeconds = 600.0;

    // --- Audio-Thread ---
    void render(float* left, float* right, std::size_t frames) noexcept;

    static constexpr int kVoices = 24;

private:
    struct Voice {
        std::shared_ptr<SoundClip> clip;  // nur unter mutex_ ändern
        std::string pad;
        std::uint64_t pos = 0;
        float gain = 1.0f, gainNow = 1.0f;
        bool loop = false;
        bool active = false;
        int fade = 0;  // > 0: blendet aus (Samples), danach aus
        int fadeIn = 0;
    };
    void startVoice(const std::string& pad, std::shared_ptr<SoundClip> clip, float gain, bool loop);
    void fadeOutLocked(const std::string& pad);
    void collectLocked();

    std::uint32_t rate_;
    mutable std::mutex mutex_;
    std::map<std::string, std::shared_ptr<SoundClip>> clips_;
    Voice voices_[kVoices];
    std::map<std::string, PadMode> modes_;
};

}  // namespace gdl::ipc
