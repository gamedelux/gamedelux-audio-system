#pragma once
// Mehrspur-Recorder (Steuer-Seite): leert die Aufnahme-Ringe der Engine in einem eigenen Thread
// und schreibt je Spur eine Datei im gewählten Format.
//  - WAV (32-Bit Float, 24 oder 16 Bit): vor 4 GB in Teile "Name (2).wav" usw. aufgeteilt.
//  - FLAC (24 Bit, verlustfrei): eigener Encoder, keine Größengrenze.
//  - MP3/AAC: Aufnahme als abgesicherte 24-Bit-WAV, nach dem Stopp im Hintergrund umgewandelt;
//    die WAV wird erst gelöscht, wenn die Zieldatei fertig ist.
// Absturzsicherung: alle 2 s werden die Dateien in einen abspielbaren Zustand gebracht (Header,
// Puffer leeren; alle 10 s auch auf die Platte) und der Stand in einer Merker-Datei im Aufnahmeordner
// festgehalten. recover() repariert eine unterbrochene Aufnahme beim nächsten Start.

#include "gdl/engine/engine.hpp"
#include "gdl/engine/wav_writer.hpp"
#include "gdl/ipc/flac_writer.hpp"

#include <atomic>
#include <chrono>
#include <filesystem>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <thread>
#include <vector>

namespace gdl::ipc {

enum class RecordFormat : std::uint8_t { Wav32f, Wav24, Wav16, Flac, Mp3, Aac };

std::optional<RecordFormat> parseRecordFormat(std::string_view s);
std::string_view recordFormatName(RecordFormat f);
// Dateiendung der fertigen Aufnahme
std::string_view recordFormatExtension(RecordFormat f);

struct RecordTrackSpec {
    engine::Uuid node;
    std::string name;
};

struct RecordResult {
    std::filesystem::path directory;
    std::vector<std::filesystem::path> files;  // fertige Dateien (bei MP3/AAC: Zielnamen)
    double seconds = 0;
    std::uint64_t droppedSamples = 0;
    bool writeError = false;
    bool converting = false;  // MP3/AAC: Umwandlung läuft noch im Hintergrund
    std::size_t markers = 0;
};

struct RecordMarker {
    int index = 0;
    double seconds = 0;
    std::string label;
};

struct RecoveryReport {
    std::filesystem::path directory;
    std::vector<std::filesystem::path> files;
    double seconds = 0;
    std::string error;  // leer = alles gerettet
};

class Recorder {
public:
    explicit Recorder(engine::Engine& engine) : engine_(engine) {}
    ~Recorder();
    Recorder(const Recorder&) = delete;
    Recorder& operator=(const Recorder&) = delete;

    // Legt <folder>/<session>/NN Name.<ext> an und startet. Fehlertext in error, wenn es nicht geht.
    bool start(const std::filesystem::path& folder, const std::string& sessionName, const std::vector<RecordTrackSpec>& tracks,
               engine::TapPoint tap, std::uint32_t sampleRate, std::string& error, RecordFormat format = RecordFormat::Wav32f);
    RecordResult stop();

    bool running() const noexcept { return running_.load(); }
    // Dateien, die gerade noch in MP3/AAC umgewandelt werden
    int converting() const noexcept { return converting_.load(); }
    double seconds() const noexcept;
    const std::filesystem::path& directory() const noexcept { return dir_; }
    std::vector<std::filesystem::path> files() const;
    RecordFormat format() const noexcept { return format_; }

    // Marker an der aktuellen Aufnahmeposition. Sofort in "Marker.txt" (Audacity-Labels) und "Marker.csv"
    // im Aufnahmeordner gesichert; WAV-Dateien bekommen beim Abschluss zusätzlich Cue-Punkte.
    std::optional<RecordMarker> addMarker(const std::string& label);
    std::vector<RecordMarker> markers() const;

    // Speicherplatz: freie Bytes auf dem Ziellaufwerk beim letzten Sicherungspunkt und geschätzte
    // Restlaufzeit in Sekunden (bis die Reserve erreicht ist). -1 = unbekannt.
    double remainingSeconds() const noexcept { return remainingSeconds_.load(); }
    // Platte (fast) voll: die Aufnahme ist gesichert und soll jetzt beendet werden.
    bool diskFull() const noexcept { return diskFull_.load(); }
    // Geschätzte Datenrate aller Spuren (Bytes/s) im gewählten Format.
    double bytesPerSecond() const noexcept;
    // Bytes, die immer frei bleiben (darunter wird die Aufnahme beendet).
    std::uint64_t reserveBytes = 200ull * 1024 * 1024;
    // Mindest-Laufzeit, die beim Start frei sein muss (Sekunden).
    double minStartSeconds = 120;
    // Nur für Tests: freier Platz statt Abfrage des Laufwerks.
    std::optional<std::uint64_t> fakeFreeBytes;

    // Merker-Datei des Hosts (z. B. %LOCALAPPDATA%\GDL Audio Studio\aufnahme-aktiv.txt): enthält den Pfad
    // der laufenden Aufnahme, bis sie sauber beendet und umgewandelt ist. Leer = keine Rettung.
    std::filesystem::path stateFile;

    // Prüft stateFile auf eine unterbrochene Aufnahme, repariert sie (und wandelt bei MP3/AAC um).
    static std::optional<RecoveryReport> recover(const std::filesystem::path& stateFile);

    // Dateiname ohne verbotene Zeichen (Windows), nie leer.
    static std::string sanitize(const std::string& name);
    // Maximale Datenmenge je WAV-Datei vor dem Aufteilen (Tests dürfen sie verkleinern).
    std::uint64_t splitBytes = 3'900'000'000ull;
    // Abstand der Sicherungspunkte (Tests dürfen ihn verkürzen)
    std::chrono::milliseconds checkpointEvery{2000};

    static constexpr const char* kMarkerName = "GAS-Aufnahme-laeuft.txt";

private:
    struct Part {
        std::filesystem::path path;
        bool flac = false;
    };
    struct Track {
        std::string baseName;
        engine::WavWriter wav;
        FlacWriter flac;
        std::vector<Part> parts;
        std::uint64_t partBytes = 0;
        std::uint64_t frames = 0;
    };
    void loop();
    void drain(bool all);
    bool openPart(Track& t);
    void checkpoint(bool durable);
    void writeMarker();
    void startConversion(std::vector<std::filesystem::path> wavs);
    void writeMarkerFiles();
    void checkSpace();
    std::uint64_t freeBytes() const;

    engine::Engine& engine_;
    std::shared_ptr<engine::CaptureBuffers> buffers_;
    std::vector<std::unique_ptr<Track>> tracks_;
    std::filesystem::path dir_;
    std::uint32_t sampleRate_ = 48000;
    RecordFormat format_ = RecordFormat::Wav32f;
    std::thread thread_;
    std::thread convertThread_;
    std::atomic<bool> running_{false};
    std::atomic<bool> writeError_{false};
    std::atomic<int> converting_{0};
    std::atomic<double> remainingSeconds_{-1};
    std::atomic<bool> diskFull_{false};
    std::vector<RecordMarker> markers_;
    mutable std::mutex mutex_;
    std::vector<float> scratch_;
};

}  // namespace gdl::ipc
