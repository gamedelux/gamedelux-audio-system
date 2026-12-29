#pragma once
// Echtzeit-Mischengine.
//
// Threading-Vertrag:
//  * Steuer-Thread: commit(), set*(), meter(), collectGarbage().
//  * Audio-Thread:  process(). Keine Allokation, keine Locks, kein I/O.
//
// Ein Graphwechsel erzeugt einen neuen, unveränderlichen Plan. Der Audio-Thread
// übernimmt ihn atomar an der nächsten Blockgrenze. Parameter (Fader, Mute ...)
// liegen in einer festen Slot-Bank mit atomaren Werten und überleben Planwechsel,
// damit beim Umrouten keine Sprünge entstehen.

#include "gdl/engine/graph.hpp"
#include "gdl/engine/spsc_ring.hpp"

#include <atomic>
#include <cstdint>
#include <memory>
#include <optional>
#include <unordered_map>
#include <vector>

namespace gdl::engine {

struct EngineConfig {
    double sampleRate = 48000.0;
    std::size_t maxBlockFrames = 1024;
    ResourceLimits limits{};
    double smoothingMs = 5.0;  // Rampenlänge für Gain-Änderungen
};

// Planare Stereo-Puffer: inputs[i * 2 + 0] = links, inputs[i * 2 + 1] = rechts.
struct ProcessIo {
    const float* const* inputs = nullptr;
    int inputCount = 0;  // Anzahl Stereo-Eingänge
    float* const* outputs = nullptr;
    int outputCount = 0;  // Anzahl Stereo-Ausgänge
    std::size_t frames = 0;
};

struct MeterReading {
    float peakL = 0, peakR = 0;  // post-fader, linear
    float rmsL = 0, rmsR = 0;    // post-fader, linear
    float peakPre = 0;           // nach Trim, linear (Eingangsübersteuerung)
    std::uint32_t clipCount = 0;
    float grCompDb = 0, grGateDb = 0, grDuckDb = 0, grLimDb = 0;  // stärkste Absenkung seit dem letzten Lesen (dB, ≥ 0)
    // Lautheit (nur Ausgänge/Master): K-gewichtete mittlere Energie L+R seit dem letzten Lesen (ITU-R BS.1770),
    // LUFS = −0.691 + 10·log10(kMeanSquare). 0 = still oder kein Ausgang.
    double kMeanSquare = 0;
    std::uint64_t kFrames = 0;
    std::uint64_t sequence = 0;
};

// Mehrspur-Aufnahme: je Spur ein Ringpuffer (interleaved Stereo), den der Audio-Thread füllt
// und ein Steuer-Thread (Recorder) leert. Wird nur auf dem Steuer-Thread angelegt.
struct CaptureTrack {
    Uuid node;
    TapPoint tap = TapPoint::PreFader;
};

struct CaptureBuffers {
    std::vector<std::unique_ptr<SpscRing<float>>> rings;
    std::vector<int> slotTrack;  // Knoten-Slot → Spur (-1 = keine)
    std::vector<TapPoint> taps;
    std::atomic<std::uint64_t> droppedSamples{0};
};

struct EngineStats {
    std::uint64_t blocksProcessed = 0;
    std::uint64_t planSwaps = 0;
    std::uint64_t nonFiniteSamples = 0;  // durch Stille ersetzte NaN/Inf
    std::uint64_t splitBlocks = 0;       // Blöcke > maxBlockFrames, intern aufgeteilt
    std::uint64_t activeGeneration = 0;
};

struct CommitResult {
    ValidationResult validation;
    bool committed = false;
    std::uint64_t generation = 0;
};

// Fremd-Effekt im Kanalzug (z. B. VST3-Kette). Läuft im Audio-Thread nach dem eingebauten DSP und vor dem
// Fader, Stereo, in place. Muss echtzeitfest sein (kein Sperren, kein Speicher anfordern).
class InsertProcessor {
public:
    virtual ~InsertProcessor() = default;
    virtual void process(float* left, float* right, std::size_t frames) noexcept = 0;
};

class Engine {
public:
    explicit Engine(EngineConfig config);
    ~Engine();
    Engine(const Engine&) = delete;
    Engine& operator=(const Engine&) = delete;

    const EngineConfig& config() const noexcept { return config_; }

    // --- Steuer-Thread -------------------------------------------------------
    CommitResult commit(const GraphModel& model);

    bool setFaderDb(const Uuid& node, float db);
    bool setTrimDb(const Uuid& node, float db);
    bool setPan(const Uuid& node, float pan);
    bool setWidth(const Uuid& node, float width);
    bool setTone(const Uuid& node, float tone);
    bool setDsp(const Uuid& node, const DspDesc& dsp);

    // Aufnahme: startet das Mitschneiden der Knoten (unbekannte Knoten → Fehler/nullptr).
    // ringFrames: Puffer je Spur in Frames (z. B. 2 s). Ab dem nächsten Block schreibt der Audio-Thread.
    std::shared_ptr<CaptureBuffers> startCapture(const std::vector<CaptureTrack>& tracks, std::size_t ringFrames);
    // Beendet das Mitschneiden; kehrt erst zurück, wenn der Audio-Thread die Puffer nicht mehr benutzt.
    // Danach darf der Aufrufer den Rest leeren und die Puffer freigeben.
    void stopCapture();
    bool setMute(const Uuid& node, bool mute);
    // Insert-Kette eines Kanals setzen (nullptr = keine). Der Aufrufer hält p am Leben, bis er es ersetzt hat
    // und der Audio-Thread mindestens einen weiteren Block gerechnet hat (stats().blocksProcessed).
    bool setInsert(const Uuid& node, InsertProcessor* p);
    bool setPolarity(const Uuid& node, bool invert);
    bool setRouteGainDb(const Uuid& route, float db);
    bool setRoutePan(const Uuid& route, float pan);
    bool setVcaGainDb(const Uuid& vca, float db);
    bool setVcaMute(const Uuid& vca, bool mute);
    bool setMuteGroupActive(const Uuid& group, bool active);

    // Liest Pegel seit dem letzten Aufruf und setzt die Akkumulatoren zurück
    // (genau ein Leser, typischerweise der Host-Meter-Timer).
    std::optional<MeterReading> takeMeter(const Uuid& node);
    EngineStats stats() const;
    void collectGarbage();

    // --- Audio-Thread --------------------------------------------------------
    void process(const ProcessIo& io) noexcept;

    struct Impl;

private:
    EngineConfig config_;
    std::unique_ptr<Impl> impl_;
};

}  // namespace gdl::engine
