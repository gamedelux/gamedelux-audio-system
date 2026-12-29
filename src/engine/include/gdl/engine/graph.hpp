#pragma once
// Routing-Graph als Datenmodell (Steuer-Thread) plus Validierung.
// Der Audio-Thread sieht dieses Modell nie direkt, sondern nur einen daraus
// kompilierten, unveränderlichen Plan (siehe engine.hpp).

#include "gdl/engine/uuid.hpp"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <string>
#include <vector>

namespace gdl::engine {

enum class NodeKind : std::uint8_t {
    Input,     // Eingangskanal: physisch, virtuell, Prozess-Capture, Soundboard
    Subgroup,  // echte Audiosumme mit eigenem Fader und Ausgangsrouting
    Aux,       // unabhängiger Mix (Kopfhörer, Discord, Stream ...)
    Fx,        // FX-Bus (Send/Return)
    Master     // Ausgangsbus mit Zuordnung zu einem Ausgabegerät
};

// Abgriffspunkte im Kanalzug.
enum class TapPoint : std::uint8_t {
    PreDsp,    // nach Trim/Polarität, vor Insert-DSP
    PreFader,  // nach Insert-DSP, vor Fader
    PostFader  // nach Fader, Pan, Mute und VCA
};

const char* toString(NodeKind kind) noexcept;
const char* toString(TapPoint tap) noexcept;

// --- Insert-DSP je Kanal (Reihenfolge: Gate → EQ → Kompressor → Ducking) ---------------
enum class EqType : std::uint8_t { Bell, LowShelf, HighShelf, HighPass, LowPass };

struct EqBandDesc {
    EqType type = EqType::Bell;
    float freqHz = 1000.0f;
    float gainDb = 0.0f;
    float q = 0.707f;
    bool enabled = true;
};

constexpr std::size_t kMaxEqBands = 8;

struct DspDesc {
    bool eqOn = false;
    std::uint8_t bandCount = 0;
    std::array<EqBandDesc, kMaxEqBands> bands{};

    bool gateOn = false;
    float gateThresholdDb = -50.0f, gateRangeDb = 60.0f, gateAttackMs = 1.0f, gateHoldMs = 60.0f, gateReleaseMs = 150.0f;

    bool compOn = false;
    float compThresholdDb = -18.0f, compRatio = 3.0f, compKneeDb = 6.0f, compAttackMs = 10.0f, compReleaseMs = 120.0f,
          compMakeupDb = 0.0f;

    // Ducking: Pegel dieses Kanals sinkt um amount dB, solange die Quelle (Sidechain) über der Schwelle liegt.
    bool duckOn = false;
    Uuid duckSource{};
    // Attack/Release = Dauer der Blende (linear in dB über die volle Absenkung), Hold = so lange bleibt es
    // nach dem letzten Signal der Quelle noch unten (gegen Pumpen in Sprechpausen).
    float duckThresholdDb = -35.0f, duckAmountDb = -12.0f, duckAttackMs = 15.0f, duckReleaseMs = 350.0f, duckHoldMs = 0.0f;

    // Stimmenverzerrer: Tonhöhe (Halbtöne) → Roboter (Ringmodulation) → Funk (Bandpass) → Verzerrung → Mischung.
    bool voxOn = false;
    float voxPitch = 0.0f;      // −12..+12 Halbtöne
    float voxRobotHz = 0.0f;    // 0 = aus, sonst 20..400 Hz
    float voxRobotMix = 1.0f;   // 0..1
    bool voxRadio = false;      // Bandpass 400–3000 Hz
    float voxDrive = 0.0f;      // 0..1
    float voxMix = 1.0f;        // 0..1 (trocken ↔ Effekt)

    // Tongenerator (Piep-Taste): Sinus wird zum Signal des Knotens addiert (weich ein-/ausgeblendet).
    bool toneOn = false;
    float toneHz = 1000.0f;     // 100..8000 Hz
    float toneDb = -14.0f;      // −60..0 dBFS

    // Limiter (letzte Stufe vor dem Fader): Spitzen über der Schwelle werden sofort begrenzt.
    bool limOn = false;
    float limThresholdDb = -6.0f, limReleaseMs = 60.0f;
};

namespace detail {
inline float clampF(float v, float lo, float hi, float fallback) noexcept {
    if (!std::isfinite(v)) return fallback;
    return std::clamp(v, lo, hi);
}
}  // namespace detail

// Begrenzt alle DSP-Werte auf sinnvolle Bereiche (NaN → Standardwert).
inline DspDesc clampDsp(DspDesc d) noexcept {
    using detail::clampF;
    d.bandCount = static_cast<std::uint8_t>(std::min<std::size_t>(d.bandCount, kMaxEqBands));
    for (auto& b : d.bands) {
        b.freqHz = clampF(b.freqHz, 20.0f, 20000.0f, 1000.0f);
        b.gainDb = clampF(b.gainDb, -24.0f, 24.0f, 0.0f);
        b.q = clampF(b.q, 0.1f, 18.0f, 0.707f);
    }
    d.gateThresholdDb = clampF(d.gateThresholdDb, -90.0f, 0.0f, -50.0f);
    d.gateRangeDb = clampF(d.gateRangeDb, 0.0f, 90.0f, 60.0f);
    d.gateAttackMs = clampF(d.gateAttackMs, 0.05f, 200.0f, 1.0f);
    d.gateHoldMs = clampF(d.gateHoldMs, 0.0f, 2000.0f, 60.0f);
    d.gateReleaseMs = clampF(d.gateReleaseMs, 5.0f, 5000.0f, 150.0f);
    d.compThresholdDb = clampF(d.compThresholdDb, -60.0f, 0.0f, -18.0f);
    d.compRatio = clampF(d.compRatio, 1.0f, 30.0f, 3.0f);
    d.compKneeDb = clampF(d.compKneeDb, 0.0f, 24.0f, 6.0f);
    d.compAttackMs = clampF(d.compAttackMs, 0.05f, 300.0f, 10.0f);
    d.compReleaseMs = clampF(d.compReleaseMs, 5.0f, 5000.0f, 120.0f);
    d.compMakeupDb = clampF(d.compMakeupDb, -12.0f, 24.0f, 0.0f);
    d.duckThresholdDb = clampF(d.duckThresholdDb, -80.0f, 0.0f, -35.0f);
    d.duckAmountDb = clampF(d.duckAmountDb, -60.0f, 0.0f, -12.0f);
    d.duckAttackMs = clampF(d.duckAttackMs, 1.0f, 1000.0f, 15.0f);
    d.duckReleaseMs = clampF(d.duckReleaseMs, 10.0f, 5000.0f, 350.0f);
    d.duckHoldMs = clampF(d.duckHoldMs, 0.0f, 3000.0f, 0.0f);
    d.voxPitch = clampF(d.voxPitch, -12.0f, 12.0f, 0.0f);
    d.voxRobotHz = clampF(d.voxRobotHz, 0.0f, 400.0f, 0.0f);
    d.voxRobotMix = clampF(d.voxRobotMix, 0.0f, 1.0f, 1.0f);
    d.voxDrive = clampF(d.voxDrive, 0.0f, 1.0f, 0.0f);
    d.voxMix = clampF(d.voxMix, 0.0f, 1.0f, 1.0f);
    d.toneHz = clampF(d.toneHz, 100.0f, 8000.0f, 1000.0f);
    d.toneDb = clampF(d.toneDb, -60.0f, 0.0f, -14.0f);
    d.limThresholdDb = clampF(d.limThresholdDb, -60.0f, 0.0f, -6.0f);
    d.limReleaseMs = clampF(d.limReleaseMs, 5.0f, 2000.0f, 60.0f);
    return d;
}

struct NodeDesc {
    Uuid id;
    NodeKind kind = NodeKind::Input;
    std::string name;
    std::uint8_t channels = 2;  // 1 = Mono, 2 = Stereo
    float trimDb = 0.0f;
    bool polarityInvert = false;
    float faderDb = 0.0f;
    float pan = 0.0f;  // Mono: Panorama, Stereo: Balance
    float width = 1.0f;
    float tone = 0.0f;   // Tilt-Klang -1..+1 (warm..hell), vor dem Fader  // nur Stereo: M/S-Breite 0..2 (vor dem Fader)
    bool mute = false;
    DspDesc dsp{};
    int inputBinding = -1;   // nur Input: Index des externen Eingangs
    int outputBinding = -1;  // nur Busse: Index des externen Ausgangs
};

struct RouteDesc {
    Uuid id;
    Uuid source;
    Uuid target;
    TapPoint tap = TapPoint::PostFader;
    float gainDb = 0.0f;
    float pan = 0.0f;
    bool enabled = true;
    // Limiter NACH dem Send-Pegel: was über diese Route ankommt, bleibt unter limitDb (dBFS),
    // auch wenn der Send lauter gezogen wird. Die Oberfläche setzt ihn auf die Kanal-Limiter-Grenze.
    bool limitOn = false;
    float limitDb = 0.0f;
};

// VCA/DCA: reine Steuergruppe, erzeugt keine Audiosumme.
struct VcaDesc {
    Uuid id;
    std::string name;
    std::vector<Uuid> members;
    float gainDb = 0.0f;
    bool mute = false;
};

struct MuteGroupDesc {
    Uuid id;
    std::string name;
    std::vector<Uuid> members;
    bool active = false;
};

struct RemovalReport {
    std::vector<Uuid> removedRoutes;
    std::vector<Uuid> affectedVcas;
    std::vector<Uuid> affectedMuteGroups;
};

class GraphModel {
public:
    std::vector<NodeDesc> nodes;
    std::vector<RouteDesc> routes;
    std::vector<VcaDesc> vcas;
    std::vector<MuteGroupDesc> muteGroups;

    NodeDesc* findNode(const Uuid& id);
    const NodeDesc* findNode(const Uuid& id) const;
    RouteDesc* findRoute(const Uuid& id);
    VcaDesc* findVca(const Uuid& id);
    MuteGroupDesc* findMuteGroup(const Uuid& id);

    // Liefert die Auswirkungen einer Löschung, ohne etwas zu ändern (Vorschau für die UI).
    RemovalReport previewRemoveNode(const Uuid& id) const;
    // Entfernt Knoten samt aller Referenzen. Quellen anderer Routen bleiben erhalten.
    RemovalReport removeNode(const Uuid& id);
};

enum class IssueCode : std::uint8_t {
    UnknownNode,
    DuplicateId,
    InvalidChannelCount,
    InputBindingOutOfRange,
    InputBindingOnBus,
    OutputBindingOutOfRange,
    OutputBindingOnInput,
    OutputBindingConflict,
    SelfRoute,
    RouteIntoInput,
    DuplicateRoute,
    Cycle,
    ParallelPath,
    VcaUnknownMember,
    VcaDuplicateMember,
    MuteGroupUnknownMember,
    ResourceLimit
};

enum class Severity : std::uint8_t { Error, Warning };

struct Issue {
    Severity severity;
    IssueCode code;
    Uuid subject;
    std::string message;
};

struct ResourceLimits {
    std::size_t maxNodes = 256;
    std::size_t maxRoutes = 2048;
    std::size_t maxVcas = 64;
    std::size_t maxMuteGroups = 32;
    int externalInputs = 32;
    int externalOutputs = 32;
};

struct ValidationResult {
    std::vector<Issue> issues;
    std::vector<std::size_t> topologicalOrder;  // Indizes in GraphModel::nodes

    bool ok() const noexcept;
    std::size_t count(Severity s) const noexcept;
    bool has(IssueCode code) const noexcept;
};

ValidationResult validate(const GraphModel& model, const ResourceLimits& limits);

}  // namespace gdl::engine
