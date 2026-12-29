#include "gdl/engine/engine.hpp"

#include "gdl/engine/db.hpp"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>
#include <thread>

#if defined(__SSE__) || defined(_M_X64) || defined(_M_AMD64)
#include <xmmintrin.h>
#define GDL_HAS_SSE 1
#endif

namespace gdl::engine {

namespace {

constexpr float kMaxEffectiveGainDb = 24.0f;

// Lineare Rampe gegen Klicks bei Parameteränderungen.
struct Ramp {
    float current = 0.0f;
    float target = 0.0f;
    float inc = 0.0f;
    std::uint32_t remaining = 0;

    void setTarget(float t, std::uint32_t len) noexcept {
        if (t == target) return;
        target = t;
        if (len == 0) {
            current = t;
            remaining = 0;
            return;
        }
        inc = (t - current) / static_cast<float>(len);
        remaining = len;
    }
    float next() noexcept {
        if (remaining > 0) {
            current += inc;
            if (--remaining == 0) current = target;
        }
        return current;
    }
    void reset() noexcept { *this = Ramp{}; }
};

template <typename T>
void atomicMax(std::atomic<T>& a, T v) noexcept {
    // Nur der Audio-Thread schreibt, der Leser setzt per exchange zurück.
    if (v > a.load(std::memory_order_relaxed)) a.store(v, std::memory_order_relaxed);
}


// --- Insert-DSP --------------------------------------------------------------------------

struct BiquadCoef {
    double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
};

// RBJ Audio EQ Cookbook.
BiquadCoef designBiquad(const EqBandDesc& b, double fs) noexcept {
    constexpr double kPi = 3.14159265358979323846;
    const double f = std::min(static_cast<double>(b.freqHz), fs * 0.49);
    const double w0 = 2.0 * kPi * f / fs;
    const double cw = std::cos(w0), sw = std::sin(w0);
    const double q = std::max(0.1, static_cast<double>(b.q));
    const double alpha = sw / (2.0 * q);
    const double A = std::pow(10.0, b.gainDb / 40.0);
    double b0 = 1, b1 = 0, b2 = 0, a0 = 1, a1 = 0, a2 = 0;
    switch (b.type) {
        case EqType::Bell:
            b0 = 1 + alpha * A; b1 = -2 * cw; b2 = 1 - alpha * A;
            a0 = 1 + alpha / A; a1 = -2 * cw; a2 = 1 - alpha / A;
            break;
        case EqType::LowShelf: {
            const double sa = 2 * std::sqrt(A) * alpha;
            b0 = A * ((A + 1) - (A - 1) * cw + sa); b1 = 2 * A * ((A - 1) - (A + 1) * cw); b2 = A * ((A + 1) - (A - 1) * cw - sa);
            a0 = (A + 1) + (A - 1) * cw + sa; a1 = -2 * ((A - 1) + (A + 1) * cw); a2 = (A + 1) + (A - 1) * cw - sa;
            break;
        }
        case EqType::HighShelf: {
            const double sa = 2 * std::sqrt(A) * alpha;
            b0 = A * ((A + 1) + (A - 1) * cw + sa); b1 = -2 * A * ((A - 1) + (A + 1) * cw); b2 = A * ((A + 1) + (A - 1) * cw - sa);
            a0 = (A + 1) - (A - 1) * cw + sa; a1 = 2 * ((A - 1) - (A + 1) * cw); a2 = (A + 1) - (A - 1) * cw - sa;
            break;
        }
        case EqType::HighPass:
            b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = (1 + cw) / 2;
            a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
            break;
        case EqType::LowPass:
            b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = (1 - cw) / 2;
            a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
            break;
    }
    return {b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0};
}

inline float msCoef(float ms, double fs) noexcept {
    return static_cast<float>(std::exp(-1.0 / (std::max(0.01, static_cast<double>(ms)) * 0.001 * fs)));
}

inline float toDb(float lin) noexcept { return lin > 1e-6f ? 20.0f * std::log10(lin) : -120.0f; }

// Nur Audio-Thread.
struct DspState {
    DspDesc p{};
    int duckSlot = -1;
    int bandCount = 0;
    BiquadCoef coef[kMaxEqBands]{};
    bool bandActive[kMaxEqBands]{};
    double z[kMaxEqBands][2][2]{};  // Transposed Direct Form II: [Band][Kanal][Zustand]
    Ramp eqMix, gateMix, compMix, duckMix, limMix, voxOnRamp, toneOnRamp;
    double tonePhase = 0;
    float limGain = 1, limRel = 0, limThr = 1;
    // Gate
    float gateEnv = 0, gateGain = 1, gateAtt = 0, gateRel = 0, gateDet = 0, gateThr = 0, gateClose = 0, gateFloor = 1;
    std::uint32_t gateHold = 0, gateHoldLen = 0;
    bool gateOpen = false;
    // Kompressor
    float compYl = 0, compAtt = 0, compRel = 0;
    // Ducking: lineare Blende in dB (Attack/Release = Dauer für die volle Absenkung) mit Haltezeit
    float duckDb = 0, duckAttStep = 0, duckRelStep = 0;
    std::uint32_t duckHold = 0, duckHoldLen = 0;
    // Stimmenverzerrer
    float voxRatio = 1, voxPhaseInc = 0, voxRobotInc = 0, voxDriveK = 0, voxDriveNorm = 1;
    BiquadCoef voxHp{}, voxLp{};

    void configure(const DspDesc& d, int duckSlotIn, double fs) noexcept {
        p = d;
        duckSlot = duckSlotIn;
        bandCount = d.bandCount;
        for (int b = 0; b < bandCount; ++b) {
            const auto& band = d.bands[static_cast<std::size_t>(b)];
            const bool hasGain = band.type == EqType::Bell || band.type == EqType::LowShelf || band.type == EqType::HighShelf;
            bandActive[b] = band.enabled && (!hasGain || std::fabs(band.gainDb) > 0.01f);
            coef[b] = designBiquad(band, fs);
        }
        gateAtt = msCoef(d.gateAttackMs, fs);
        gateRel = msCoef(d.gateReleaseMs, fs);
        gateDet = msCoef(10.0f, fs);
        gateThr = dbToLinear(d.gateThresholdDb);
        gateClose = dbToLinear(d.gateThresholdDb - 3.0f);  // Hysterese gegen Flattern
        gateFloor = dbToLinear(-d.gateRangeDb);
        gateHoldLen = static_cast<std::uint32_t>(d.gateHoldMs * 0.001 * fs);
        compAtt = msCoef(d.compAttackMs, fs);
        compRel = msCoef(d.compReleaseMs, fs);
        const float span = std::max(1.0f, -d.duckAmountDb);  // dB, die in der Blendzeit zurückgelegt werden
        duckAttStep = span / std::max(1.0f, static_cast<float>(d.duckAttackMs * 0.001 * fs));
        duckRelStep = span / std::max(1.0f, static_cast<float>(d.duckReleaseMs * 0.001 * fs));
        duckHoldLen = static_cast<std::uint32_t>(d.duckHoldMs * 0.001 * fs);
        voxRatio = std::pow(2.0f, d.voxPitch / 12.0f);
        voxRobotInc = static_cast<float>(d.voxRobotHz / fs);
        voxDriveK = 1.0f + d.voxDrive * 9.0f;
        voxDriveNorm = 1.0f / std::tanh(voxDriveK);
        voxHp = designBiquad(EqBandDesc{EqType::HighPass, 400.0f, 0.0f, 0.707f, true}, fs);
        voxLp = designBiquad(EqBandDesc{EqType::LowPass, 3000.0f, 0.0f, 0.707f, true}, fs);
        limRel = msCoef(d.limReleaseMs, fs);
        limThr = dbToLinear(d.limThresholdDb);
    }

    float compCurve(float xg) const noexcept {
        const float over = xg - p.compThresholdDb;
        const float knee = p.compKneeDb;
        const float slope = 1.0f / p.compRatio - 1.0f;
        if (2 * over < -knee) return xg;
        if (knee > 0 && 2 * std::fabs(over) <= knee) return xg + slope * (over + knee / 2) * (over + knee / 2) / (2 * knee);
        return p.compThresholdDb + over / p.compRatio;
    }
};

// Dreifachpuffer: Steuer-Thread schreibt, Audio-Thread liest – ohne Sperren und ohne Datenrennen.
struct DspShared {
    DspDesc desc{};
    int duckSlot = -1;
};

// Stimmenverzerrer-Zustand (Nur Audio-Thread). Tonhöhe: zwei Leseköpfe auf einer Verzögerungsleitung,
// die mit dem Faktor (1 − Verhältnis) wandern und sich mit sin²/cos² überblenden (Summe immer 1).
struct VoxState {
    static constexpr std::size_t kLen = 8192;  // Zweierpotenz, > Fenster + Reserve
    float buf[2][kLen]{};
    std::size_t w = 0;
    float phase = 0, robot = 0;
    double z[2][2][2]{};  // [Filter HP/LP][Kanal][Zustand]
    void reset() noexcept { std::memset(this, 0, sizeof(*this)); }
};

struct NodeSlot {
    std::atomic<float> trimDb{0.0f};
    std::atomic<float> faderDb{0.0f};
    std::atomic<float> pan{0.0f};
    std::atomic<float> width{1.0f};
    std::atomic<float> tone{0.0f};
    std::atomic<bool> mute{false};
    std::atomic<bool> polarity{false};
    std::atomic<std::uint32_t> generation{0};
    std::atomic<InsertProcessor*> insert{nullptr};  // Fremd-Effekte (VST3), gehört dem Aufrufer
    // Meter (Audio schreibt, Steuerung liest und setzt zurück)
    std::atomic<float> peakL{0}, peakR{0}, peakPre{0};
    std::atomic<double> sumSqL{0}, sumSqR{0};
    std::atomic<std::uint64_t> sampleCount{0};
    std::atomic<std::uint32_t> clipCount{0};
    std::atomic<std::uint64_t> sequence{0};
    std::atomic<float> grComp{0}, grGate{0}, grDuck{0}, grLim{0};
    std::atomic<double> kSum{0};             // K-gewichtete Energie (nur Master)
    std::atomic<std::uint64_t> kCount{0};
    // DSP-Parameter (Dreifachpuffer, Bit 4 = neu)
    DspShared dspBuf[3];
    std::atomic<std::uint32_t> dspBack{1};
    std::uint32_t dspWrite = 0;  // Steuer-Thread
    std::uint32_t dspRead = 2;   // Audio-Thread
    // Nur Audio-Thread
    DspState dsp;
    VoxState vox;
    float scPeak = 0.0f;  // Pegel des letzten Blocks (nach Trim/Mute) als Sidechain für Ducking
    std::uint32_t seenGeneration = 0;
    Ramp pre, postL, postR, widthRamp, toneRamp;
    float lpL = 0.0f, lpR = 0.0f;  // Tiefpass-Zustand des Tilt-Klangs
    double kz[2][2][2]{};          // K-Gewichtung: [Stufe][Kanal][Zustand]
};

struct RouteSlot {
    std::atomic<float> gainDb{0.0f};
    std::atomic<float> pan{0.0f};
    std::atomic<bool> limOn{false};
    std::atomic<float> limThr{1.0f};
    float limGain = 1.0f;
    std::atomic<std::uint32_t> generation{0};
    std::uint32_t seenGeneration = 0;
    Ramp gL, gR;
};

struct VcaSlot {
    std::atomic<float> gainDb{0.0f};
    std::atomic<bool> mute{false};
};

struct MuteGroupSlot {
    std::atomic<bool> active{false};
};

struct PlanNode {
    std::uint32_t slot = 0;
    std::uint8_t channels = 2;
    NodeKind kind = NodeKind::Input;
    int inputBinding = -1;
    int outputBinding = -1;
    std::uint32_t routeBegin = 0, routeEnd = 0;
    std::uint32_t vcaBegin = 0, vcaEnd = 0;
    std::uint32_t mgBegin = 0, mgEnd = 0;
    float* pre[2]{};
    float* post[2]{};
    float* accum[2]{};
};

struct PlanRoute {
    std::uint32_t slot = 0;
    std::uint32_t target = 0;  // Index in Plan::nodes
    TapPoint tap = TapPoint::PostFader;
    bool monoPanned = false;  // Mono-Quelle vor dem Kanal-Pan: Route-Pan mit Equal-Power
};

struct Plan {
    std::uint64_t generation = 0;
    std::vector<PlanNode> nodes;
    std::vector<PlanRoute> routes;
    std::vector<std::uint32_t> vcaSlots;
    std::vector<std::uint32_t> mgSlots;
    std::vector<float> storage;
};

// Slot-Verwaltung auf dem Steuer-Thread mit verzögerter Freigabe.
struct SlotAllocator {
    std::unordered_map<Uuid, std::uint32_t, UuidHash> map;
    std::vector<std::uint32_t> freeList;
    std::vector<std::pair<std::uint64_t, std::uint32_t>> pendingFree;

    explicit SlotAllocator(std::size_t capacity) {
        freeList.reserve(capacity);
        for (std::size_t i = capacity; i-- > 0;) freeList.push_back(static_cast<std::uint32_t>(i));
    }
    std::optional<std::uint32_t> find(const Uuid& id) const {
        auto it = map.find(id);
        if (it == map.end()) return std::nullopt;
        return it->second;
    }
    std::size_t newNeeded(const std::vector<Uuid>& ids) const {
        std::size_t n = 0;
        for (const auto& id : ids) n += map.contains(id) ? 0u : 1u;
        return n;
    }
    // Gibt neu belegte Slots zurück; alle nicht mehr enthaltenen IDs werden vorgemerkt.
    std::vector<std::uint32_t> assign(const std::vector<Uuid>& ids, std::uint64_t generation) {
        std::vector<std::uint32_t> fresh;
        std::unordered_map<Uuid, std::uint32_t, UuidHash> next;
        for (const auto& id : ids) {
            auto it = map.find(id);
            if (it != map.end()) {
                next[id] = it->second;
            } else {
                const auto s = freeList.back();
                freeList.pop_back();
                next[id] = s;
                fresh.push_back(s);
            }
        }
        for (const auto& [id, s] : map) {
            if (!next.contains(id)) pendingFree.emplace_back(generation, s);
        }
        map = std::move(next);
        return fresh;
    }
    void release(std::uint64_t activeGeneration) {
        std::erase_if(pendingFree, [&](const auto& p) {
            if (p.first > activeGeneration) return false;
            freeList.push_back(p.second);
            return true;
        });
    }
};

void sanitizeCopy(const float* src, float* dst, std::size_t n, std::uint64_t& bad) noexcept {
    for (std::size_t i = 0; i < n; ++i) {
        const float x = src[i];
        if (std::isfinite(x)) {
            dst[i] = x;
        } else {
            dst[i] = 0.0f;
            ++bad;
        }
    }
}

}  // namespace

struct Engine::Impl {
    EngineConfig cfg;
    std::uint32_t rampLen;
    BiquadCoef kShelf{}, kHp{};  // K-Gewichtung nach ITU-R BS.1770 für die Samplerate

    std::unique_ptr<NodeSlot[]> nodeSlots;
    std::unique_ptr<RouteSlot[]> routeSlots;
    std::unique_ptr<VcaSlot[]> vcaSlots;
    std::unique_ptr<MuteGroupSlot[]> mgSlots;

    SlotAllocator nodeAlloc, routeAlloc, vcaAlloc, mgAlloc;

    std::atomic<Plan*> pending{nullptr};
    Plan* active = nullptr;  // gehört dem Audio-Thread
    SpscRing<Plan*> retired{16};
    std::uint64_t nextGeneration = 1;

    std::atomic<std::uint64_t> blocks{0}, swaps{0}, nonFinite{0}, split{0}, activeGeneration{0};

    // Aufnahme (Hazard-Pointer: Audio-Thread meldet, welche Puffer er gerade benutzt)
    std::shared_ptr<CaptureBuffers> captureOwned;
    std::atomic<CaptureBuffers*> capture{nullptr};
    std::atomic<CaptureBuffers*> captureInUse{nullptr};
    CaptureBuffers* captureActive = nullptr;  // nur Audio-Thread, je Block

    std::vector<const float*> inChunk;
    std::vector<float*> outChunk;
    float routeLimRel = 0.0f;

    explicit Impl(const EngineConfig& c)
        : cfg(c),
          rampLen(static_cast<std::uint32_t>(std::max(1.0, c.sampleRate * c.smoothingMs / 1000.0))),
          nodeSlots(std::make_unique<NodeSlot[]>(c.limits.maxNodes)),
          routeSlots(std::make_unique<RouteSlot[]>(c.limits.maxRoutes)),
          vcaSlots(std::make_unique<VcaSlot[]>(c.limits.maxVcas)),
          mgSlots(std::make_unique<MuteGroupSlot[]>(c.limits.maxMuteGroups)),
          nodeAlloc(c.limits.maxNodes),
          routeAlloc(c.limits.maxRoutes),
          vcaAlloc(c.limits.maxVcas),
          mgAlloc(c.limits.maxMuteGroups),
          inChunk(static_cast<std::size_t>(c.limits.externalInputs) * 2),
          outChunk(static_cast<std::size_t>(c.limits.externalOutputs) * 2) {
        routeLimRel = msCoef(60.0f, c.sampleRate);
        // K-Gewichtung (ITU-R BS.1770-4): Hochton-Shelf + Hochpass, Koeffizienten für beliebige Samplerate.
        const double fs = c.sampleRate;
        {
            const double f0 = 1681.974450955533, g = 3.999843853973347, q = 0.7071752369554196;
            const double k = std::tan(3.14159265358979 * f0 / fs);
            const double vh = std::pow(10.0, g / 20.0), vb = std::pow(vh, 0.4996667741545416);
            const double a0 = 1.0 + k / q + k * k;
            kShelf = {(vh + vb * k / q + k * k) / a0, 2.0 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0,
                      2.0 * (k * k - 1.0) / a0, (1.0 - k / q + k * k) / a0};
        }
        {
            const double f0 = 38.13547087602444, q = 0.5003270373238773;
            const double k = std::tan(3.14159265358979 * f0 / fs);
            const double a0 = 1.0 + k / q + k * k;
            kHp = {1.0, -2.0, 1.0, 2.0 * (k * k - 1.0) / a0, (1.0 - k / q + k * k) / a0};
        }
    }

    ~Impl() {
        delete pending.exchange(nullptr);
        delete active;
        Plan* p = nullptr;
        while (retired.pop(p)) delete p;
    }

    void processChunk(const ProcessIo& io) noexcept;

    void publishDsp(std::uint32_t slot, const Uuid& self, const DspDesc& d) {
        NodeSlot& s = nodeSlots[slot];
        DspShared& w = s.dspBuf[s.dspWrite];
        w.desc = clampDsp(d);
        w.duckSlot = -1;
        if (w.desc.duckOn && !w.desc.duckSource.isNil() && !(w.desc.duckSource == self)) {
            if (auto src = nodeAlloc.find(w.desc.duckSource)) w.duckSlot = static_cast<int>(*src);
        }
        s.dspWrite = s.dspBack.exchange(s.dspWrite | 4u, std::memory_order_acq_rel) & 3u;
    }
};

Engine::Engine(EngineConfig config) : config_(config), impl_(std::make_unique<Impl>(config)) {}
Engine::~Engine() = default;

void Engine::collectGarbage() {
    Plan* p = nullptr;
    while (impl_->retired.pop(p)) delete p;
    const auto gen = impl_->activeGeneration.load(std::memory_order_acquire);
    impl_->nodeAlloc.release(gen);
    impl_->routeAlloc.release(gen);
    impl_->vcaAlloc.release(gen);
    impl_->mgAlloc.release(gen);
}

CommitResult Engine::commit(const GraphModel& model) {
    collectGarbage();
    auto& I = *impl_;
    CommitResult result;
    result.validation = validate(model, config_.limits);
    if (!result.validation.ok()) return result;

    std::vector<Uuid> nodeIds, routeIds, vcaIds, mgIds;
    for (const auto& n : model.nodes) nodeIds.push_back(n.id);
    for (const auto& r : model.routes) routeIds.push_back(r.id);
    for (const auto& v : model.vcas) vcaIds.push_back(v.id);
    for (const auto& m : model.muteGroups) mgIds.push_back(m.id);

    auto capacityError = [&](const char* what) {
        result.validation.issues.push_back(
            {Severity::Error, IssueCode::ResourceLimit, {}, std::string("Keine freien Slots: ") + what + " (Engine läuft nicht?)"});
        return result;
    };
    if (I.nodeAlloc.newNeeded(nodeIds) > I.nodeAlloc.freeList.size()) return capacityError("Knoten");
    if (I.routeAlloc.newNeeded(routeIds) > I.routeAlloc.freeList.size()) return capacityError("Routen");
    if (I.vcaAlloc.newNeeded(vcaIds) > I.vcaAlloc.freeList.size()) return capacityError("VCAs");
    if (I.mgAlloc.newNeeded(mgIds) > I.mgAlloc.freeList.size()) return capacityError("Mute-Gruppen");

    const std::uint64_t gen = I.nextGeneration++;
    for (auto s : I.nodeAlloc.assign(nodeIds, gen)) {
        I.nodeSlots[s].generation.fetch_add(1, std::memory_order_release);
        I.nodeSlots[s].insert.store(nullptr, std::memory_order_release);  // neu vergebener Platz: keine alten Effekte
    }
    for (auto s : I.routeAlloc.assign(routeIds, gen)) I.routeSlots[s].generation.fetch_add(1, std::memory_order_release);
    I.vcaAlloc.assign(vcaIds, gen);
    I.mgAlloc.assign(mgIds, gen);

    // Parameterwerte aus dem Modell übernehmen (Modell ist die Wahrheit beim Commit).
    for (const auto& n : model.nodes) {
        auto& s = I.nodeSlots[*I.nodeAlloc.find(n.id)];
        s.trimDb.store(clampTrimDb(n.trimDb));
        s.faderDb.store(clampFaderDb(n.faderDb));
        s.pan.store(clampPan(n.pan));
        s.width.store(clampWidth(n.width));
        s.tone.store(clampTone(n.tone));
        s.mute.store(n.mute);
        s.polarity.store(n.polarityInvert);
    }
    for (const auto& n : model.nodes) I.publishDsp(*I.nodeAlloc.find(n.id), n.id, n.dsp);
    for (const auto& r : model.routes) {
        auto& s = I.routeSlots[*I.routeAlloc.find(r.id)];
        s.gainDb.store(clampFaderDb(r.gainDb));
        s.pan.store(clampPan(r.pan));
        s.limThr.store(dbToLinear(std::clamp(r.limitDb, -60.0f, 0.0f)));
        s.limOn.store(r.limitOn);
    }
    for (const auto& v : model.vcas) {
        auto& s = I.vcaSlots[*I.vcaAlloc.find(v.id)];
        s.gainDb.store(clampFaderDb(v.gainDb));
        s.mute.store(v.mute);
    }
    for (const auto& m : model.muteGroups) I.mgSlots[*I.mgAlloc.find(m.id)].active.store(m.active);

    // Plan bauen.
    auto plan = std::make_unique<Plan>();
    plan->generation = gen;
    const auto& order = result.validation.topologicalOrder;
    std::unordered_map<Uuid, std::uint32_t, UuidHash> planIndex;
    for (std::uint32_t i = 0; i < order.size(); ++i) planIndex[model.nodes[order[i]].id] = i;

    const std::size_t F = config_.maxBlockFrames;
    plan->storage.assign(order.size() * 6 * F, 0.0f);
    plan->nodes.resize(order.size());
    for (std::uint32_t i = 0; i < order.size(); ++i) {
        const auto& n = model.nodes[order[i]];
        auto& pn = plan->nodes[i];
        pn.slot = *I.nodeAlloc.find(n.id);
        pn.channels = n.channels;
        pn.kind = n.kind;
        pn.inputBinding = n.inputBinding;
        pn.outputBinding = n.outputBinding;
        float* base = plan->storage.data() + static_cast<std::size_t>(i) * 6 * F;
        pn.pre[0] = base;
        pn.pre[1] = base + F;
        pn.post[0] = base + 2 * F;
        pn.post[1] = base + 3 * F;
        pn.accum[0] = base + 4 * F;
        pn.accum[1] = base + 5 * F;

        pn.routeBegin = static_cast<std::uint32_t>(plan->routes.size());
        for (const auto& r : model.routes) {
            if (!r.enabled || r.source != n.id) continue;
            PlanRoute pr;
            pr.slot = *I.routeAlloc.find(r.id);
            pr.target = planIndex.at(r.target);
            pr.tap = r.tap;
            pr.monoPanned = n.channels == 1 && r.tap != TapPoint::PostFader;
            plan->routes.push_back(pr);
        }
        pn.routeEnd = static_cast<std::uint32_t>(plan->routes.size());

        pn.vcaBegin = static_cast<std::uint32_t>(plan->vcaSlots.size());
        for (const auto& v : model.vcas) {
            if (std::find(v.members.begin(), v.members.end(), n.id) != v.members.end())
                plan->vcaSlots.push_back(*I.vcaAlloc.find(v.id));
        }
        pn.vcaEnd = static_cast<std::uint32_t>(plan->vcaSlots.size());

        pn.mgBegin = static_cast<std::uint32_t>(plan->mgSlots.size());
        for (const auto& m : model.muteGroups) {
            if (std::find(m.members.begin(), m.members.end(), n.id) != m.members.end())
                plan->mgSlots.push_back(*I.mgAlloc.find(m.id));
        }
        pn.mgEnd = static_cast<std::uint32_t>(plan->mgSlots.size());
    }

    // Veröffentlichen. Ein noch nicht übernommener Vorgänger wird hier gelöscht,
    // weil der Audio-Thread ihn nie gesehen hat.
    delete I.pending.exchange(plan.release(), std::memory_order_acq_rel);
    result.committed = true;
    result.generation = gen;
    return result;
}

#define GDL_SETTER(NAME, ALLOC, SLOTS, FIELD, TYPE, EXPR)            \
    bool Engine::NAME(const Uuid& id, TYPE value) {                  \
        auto s = impl_->ALLOC.find(id);                              \
        if (!s) return false;                                        \
        impl_->SLOTS[*s].FIELD.store(EXPR, std::memory_order_relaxed); \
        return true;                                                 \
    }

GDL_SETTER(setFaderDb, nodeAlloc, nodeSlots, faderDb, float, clampFaderDb(value))
GDL_SETTER(setTrimDb, nodeAlloc, nodeSlots, trimDb, float, clampTrimDb(value))
GDL_SETTER(setPan, nodeAlloc, nodeSlots, pan, float, clampPan(value))
GDL_SETTER(setWidth, nodeAlloc, nodeSlots, width, float, clampWidth(value))
GDL_SETTER(setTone, nodeAlloc, nodeSlots, tone, float, clampTone(value))
GDL_SETTER(setMute, nodeAlloc, nodeSlots, mute, bool, value)
GDL_SETTER(setPolarity, nodeAlloc, nodeSlots, polarity, bool, value)
GDL_SETTER(setRouteGainDb, routeAlloc, routeSlots, gainDb, float, clampFaderDb(value))
GDL_SETTER(setRoutePan, routeAlloc, routeSlots, pan, float, clampPan(value))
GDL_SETTER(setVcaGainDb, vcaAlloc, vcaSlots, gainDb, float, clampFaderDb(value))
GDL_SETTER(setVcaMute, vcaAlloc, vcaSlots, mute, bool, value)
GDL_SETTER(setMuteGroupActive, mgAlloc, mgSlots, active, bool, value)
#undef GDL_SETTER

bool Engine::setInsert(const Uuid& id, InsertProcessor* p) {
    auto s = impl_->nodeAlloc.find(id);
    if (!s) return false;
    impl_->nodeSlots[*s].insert.store(p, std::memory_order_release);
    return true;
}

std::shared_ptr<CaptureBuffers> Engine::startCapture(const std::vector<CaptureTrack>& tracks, std::size_t ringFrames) {
    stopCapture();
    auto& I = *impl_;
    auto buf = std::make_shared<CaptureBuffers>();
    buf->slotTrack.assign(config_.limits.maxNodes, -1);
    for (std::size_t t = 0; t < tracks.size(); ++t) {
        auto slot = I.nodeAlloc.find(tracks[t].node);
        if (!slot) return nullptr;
        if (buf->slotTrack[*slot] >= 0) return nullptr;  // doppelt
        buf->slotTrack[*slot] = static_cast<int>(t);
        buf->rings.push_back(std::make_unique<SpscRing<float>>(std::max<std::size_t>(ringFrames, 1024) * 2));
        buf->taps.push_back(tracks[t].tap);
    }
    I.captureOwned = buf;
    I.capture.store(buf.get(), std::memory_order_seq_cst);
    return buf;
}

void Engine::stopCapture() {
    auto& I = *impl_;
    CaptureBuffers* old = I.capture.exchange(nullptr, std::memory_order_seq_cst);
    if (!old) { I.captureOwned.reset(); return; }
    // Warten, bis der Audio-Thread die alten Puffer nicht mehr hält (läuft er nicht, sofort frei).
    const auto until = std::chrono::steady_clock::now() + std::chrono::seconds(2);
    while (I.captureInUse.load(std::memory_order_seq_cst) == old && std::chrono::steady_clock::now() < until)
        std::this_thread::sleep_for(std::chrono::milliseconds(1));
    I.captureOwned.reset();  // Aufrufer hält ggf. noch seine eigene Referenz zum Leeren
}

bool Engine::setDsp(const Uuid& id, const DspDesc& dsp) {
    auto s = impl_->nodeAlloc.find(id);
    if (!s) return false;
    impl_->publishDsp(*s, id, dsp);
    return true;
}

std::optional<MeterReading> Engine::takeMeter(const Uuid& node) {
    auto s = impl_->nodeAlloc.find(node);
    if (!s) return std::nullopt;
    auto& slot = impl_->nodeSlots[*s];
    MeterReading m;
    m.peakL = slot.peakL.exchange(0.0f);
    m.peakR = slot.peakR.exchange(0.0f);
    m.peakPre = slot.peakPre.exchange(0.0f);
    const double sl = slot.sumSqL.exchange(0.0);
    const double sr = slot.sumSqR.exchange(0.0);
    const auto count = slot.sampleCount.exchange(0);
    if (count > 0) {
        m.rmsL = static_cast<float>(std::sqrt(sl / static_cast<double>(count)));
        m.rmsR = static_cast<float>(std::sqrt(sr / static_cast<double>(count)));
    }
    m.clipCount = slot.clipCount.load();
    m.grCompDb = slot.grComp.exchange(0.0f);
    m.grGateDb = slot.grGate.exchange(0.0f);
    m.grDuckDb = slot.grDuck.exchange(0.0f);
    m.grLimDb = slot.grLim.exchange(0.0f);
    const double ks = slot.kSum.exchange(0.0);
    const auto kc = slot.kCount.exchange(0);
    if (kc > 0) {
        m.kMeanSquare = ks / static_cast<double>(kc);
        m.kFrames = kc;
    }
    m.sequence = slot.sequence.load(std::memory_order_acquire);
    return m;
}

EngineStats Engine::stats() const {
    EngineStats s;
    s.blocksProcessed = impl_->blocks.load();
    s.planSwaps = impl_->swaps.load();
    s.nonFiniteSamples = impl_->nonFinite.load();
    s.splitBlocks = impl_->split.load();
    s.activeGeneration = impl_->activeGeneration.load();
    return s;
}

void Engine::process(const ProcessIo& io) noexcept {
#ifdef GDL_HAS_SSE
    // Flush-to-zero / denormals-are-zero gegen CPU-Spitzen bei Ausklingvorgängen.
    _mm_setcsr(_mm_getcsr() | 0x8040u);
#endif
    auto& I = *impl_;
    if (Plan* next = I.pending.exchange(nullptr, std::memory_order_acq_rel)) {
        if (I.active && !I.retired.push(I.active)) {
            // Ring voll: Steuer-Thread sammelt nicht ein. Neuen Plan zurücklegen
            // statt den alten zu verlieren; Wechsel erfolgt im nächsten Block.
            Plan* expected = nullptr;
            if (!I.pending.compare_exchange_strong(expected, next)) {
                // Inzwischen liegt ein neuerer Plan bereit; der übersprungene wird
                // zur Freigabe übergeben. Ist auch das unmöglich, bleibt er bis zum
                // Abbau der Engine bestehen (kein Löschen im Audio-Thread).
                (void)I.retired.push(next);
            }
            next = nullptr;
        }
        if (next) {
            I.active = next;
            I.activeGeneration.store(next->generation, std::memory_order_release);
            I.swaps.fetch_add(1, std::memory_order_relaxed);
        }
    }

    // Aufnahme-Puffer für diesen Block sichern (Hazard-Pointer, siehe stopCapture).
    {
        CaptureBuffers* cs = nullptr;
        do {
            cs = I.capture.load(std::memory_order_seq_cst);
            I.captureInUse.store(cs, std::memory_order_seq_cst);
        } while (cs != I.capture.load(std::memory_order_seq_cst));
        I.captureActive = cs;
    }

    const std::size_t maxF = config_.maxBlockFrames;
    if (io.frames <= maxF) {
        I.processChunk(io);
    } else {
        I.split.fetch_add(1, std::memory_order_relaxed);
        const int inCount = std::min(io.inputCount, config_.limits.externalInputs);
        const int outCount = std::min(io.outputCount, config_.limits.externalOutputs);
        for (std::size_t off = 0; off < io.frames; off += maxF) {
            for (int c = 0; c < inCount * 2; ++c) I.inChunk[static_cast<std::size_t>(c)] = io.inputs[c] + off;
            for (int c = 0; c < outCount * 2; ++c) I.outChunk[static_cast<std::size_t>(c)] = io.outputs[c] + off;
            ProcessIo sub;
            sub.inputs = I.inChunk.data();
            sub.inputCount = inCount;
            sub.outputs = I.outChunk.data();
            sub.outputCount = outCount;
            sub.frames = std::min(maxF, io.frames - off);
            I.processChunk(sub);
        }
    }
    I.captureActive = nullptr;
    I.captureInUse.store(nullptr, std::memory_order_seq_cst);
    I.blocks.fetch_add(1, std::memory_order_relaxed);
}

void Engine::Impl::processChunk(const ProcessIo& io) noexcept {
    const std::size_t F = io.frames;
    for (int c = 0; c < io.outputCount * 2; ++c) std::memset(io.outputs[c], 0, F * sizeof(float));
    Plan* plan = active;
    if (!plan || F == 0) return;

    for (auto& pn : plan->nodes) {
        std::memset(pn.accum[0], 0, F * sizeof(float));
        std::memset(pn.accum[1], 0, F * sizeof(float));
    }

    std::uint64_t bad = 0;
    for (auto& pn : plan->nodes) {
        NodeSlot& s = nodeSlots[pn.slot];
        const auto g = s.generation.load(std::memory_order_acquire);
        if (g != s.seenGeneration) {
            s.seenGeneration = g;
            s.pre.reset();
            s.postL.reset();
            s.postR.reset();
            s.widthRamp.reset();
            s.widthRamp.setTarget(s.width.load(std::memory_order_relaxed), 0);  // ohne Einblendung aus 0 (mono)
            s.toneRamp.reset();
            s.toneRamp.setTarget(s.tone.load(std::memory_order_relaxed), 0);
            s.lpL = s.lpR = 0.0f;
            const auto keep = s.dsp.p;  // Parameter bleiben, Zustände neu
            const int keepDuck = s.dsp.duckSlot;
            s.dsp = DspState{};
            s.dsp.configure(keep, keepDuck, cfg.sampleRate);
            s.vox.reset();
            s.scPeak = 0.0f;
        }
        if (s.dspBack.load(std::memory_order_acquire) & 4u) {
            s.dspRead = s.dspBack.exchange(s.dspRead, std::memory_order_acq_rel) & 3u;
            const DspShared& d = s.dspBuf[s.dspRead];
            s.dsp.configure(d.desc, d.duckSlot, cfg.sampleRate);
        }

        // Quelle bestimmen.
        const float* srcL = pn.accum[0];
        const float* srcR = pn.accum[1];
        if (pn.kind == NodeKind::Input) {
            if (pn.inputBinding >= 0 && pn.inputBinding < io.inputCount) {
                sanitizeCopy(io.inputs[pn.inputBinding * 2], pn.accum[0], F, bad);
                sanitizeCopy(io.inputs[pn.inputBinding * 2 + 1], pn.accum[1], F, bad);
            }
            // sonst bleibt accum Stille (Gerät fehlt => Stille statt alter Samples)
        }

        // Mute-Zustand und VCA-Offset.
        bool muted = s.mute.load(std::memory_order_relaxed);
        float vcaDb = 0.0f;
        for (auto v = pn.vcaBegin; v < pn.vcaEnd; ++v) {
            const auto& vs = vcaSlots[plan->vcaSlots[v]];
            vcaDb += vs.gainDb.load(std::memory_order_relaxed);
            muted = muted || vs.mute.load(std::memory_order_relaxed);
        }
        for (auto m = pn.mgBegin; m < pn.mgEnd; ++m) {
            muted = muted || mgSlots[plan->mgSlots[m]].active.load(std::memory_order_relaxed);
        }

        // Trim + Polarität + Mute (Mute wirkt auf alle Abgriffe dieses Knotens).
        float preTarget = dbToLinear(s.trimDb.load(std::memory_order_relaxed));
        if (s.polarity.load(std::memory_order_relaxed)) preTarget = -preTarget;
        if (muted) preTarget = 0.0f;
        s.pre.setTarget(preTarget, rampLen);

        float peakPre = 0.0f;
        if (pn.channels == 1) {
            for (std::size_t i = 0; i < F; ++i) {
                const float v = srcL[i] * s.pre.next();
                pn.pre[0][i] = v;
                pn.pre[1][i] = v;
                peakPre = std::max(peakPre, std::fabs(v));
            }
        } else {
            // Stereobreite per M/S-Matrix: L' = M + wS, R' = M - wS (w = 1 neutral, 0 mono).
            s.widthRamp.setTarget(s.width.load(std::memory_order_relaxed), rampLen);
            for (std::size_t i = 0; i < F; ++i) {
                const float gn = s.pre.next();
                const float w = s.widthRamp.next();
                const float m = 0.5f * (srcL[i] + srcR[i]);
                const float d = 0.5f * (srcL[i] - srcR[i]) * w;
                const float l = (m + d) * gn;
                const float r = (m - d) * gn;
                pn.pre[0][i] = l;
                pn.pre[1][i] = r;
                peakPre = std::max(peakPre, std::max(std::fabs(l), std::fabs(r)));
            }
        }
        // Tilt-Klang (XY-Pad Y bei Mono): Tiefpass 800 Hz trennt in Tiefen/Höhen, gegenläufig ±6 dB.
        // Neutral (0) wird übersprungen – dann ist das Signal bitgenau unverändert.
        {
            const float toneTarget = s.tone.load(std::memory_order_relaxed);
            s.toneRamp.setTarget(toneTarget, rampLen);
            const float t0 = s.toneRamp.current;
            if (t0 != 0.0f || toneTarget != 0.0f) {
                const float a = std::exp(-2.0f * 3.14159265f * 800.0f / static_cast<float>(cfg.sampleRate));
                const int ch = pn.channels == 1 ? 1 : 2;
                for (std::size_t i = 0; i < F; ++i) {
                    const float t = s.toneRamp.next();
                    const float gH = std::exp2(t * 6.0f / 6.0206f);   // 10^(t*6/20)
                    const float gL = 1.0f / gH;
                    for (int c = 0; c < ch; ++c) {
                        float& lp = c == 0 ? s.lpL : s.lpR;
                        const float x = pn.pre[c][i];
                        lp = x + a * (lp - x);
                        pn.pre[c][i] = lp * gL + (x - lp) * gH;
                    }
                    if (ch == 1) pn.pre[1][i] = pn.pre[0][i];
                }
            }
        }
        // Tongenerator (Piep-Taste): Sinus dazu, weich ein-/ausgeblendet; aus = nichts gerechnet.
        {
            DspState& d = s.dsp;
            d.toneOnRamp.setTarget(d.p.toneOn ? 1.0f : 0.0f, rampLen * 2);
            if (d.toneOnRamp.current > 0.0f || d.toneOnRamp.target > 0.0f) {
                const double inc = static_cast<double>(d.p.toneHz) / cfg.sampleRate;
                const float amp = dbToLinear(d.p.toneDb);
                for (std::size_t i = 0; i < F; ++i) {
                    const float v = amp * d.toneOnRamp.next() * static_cast<float>(std::sin(6.283185307179586 * d.tonePhase));
                    d.tonePhase += inc;
                    if (d.tonePhase >= 1.0) d.tonePhase -= 1.0;
                    pn.pre[0][i] += v;
                    pn.pre[1][i] += v;
                    peakPre = std::max(peakPre, std::fabs(pn.pre[0][i]));
                }
            }
        }
        // Insert-DSP: Gate → EQ → Kompressor → Stimmenverzerrer → Ducking (vor dem Fader, wirkt auf PreFader-Abgriffe).
        s.scPeak = peakPre;
        {
            DspState& d = s.dsp;
            const int ch = pn.channels == 1 ? 1 : 2;
            float grGate = 0, grComp = 0, grDuck = 0;

            d.gateMix.setTarget(d.p.gateOn ? 1.0f : 0.0f, rampLen);
            if (d.gateMix.current > 0.0f || d.gateMix.target > 0.0f) {
                float minG = 1.0f;
                for (std::size_t i = 0; i < F; ++i) {
                    const float x = ch == 1 ? std::fabs(pn.pre[0][i]) : std::max(std::fabs(pn.pre[0][i]), std::fabs(pn.pre[1][i]));
                    d.gateEnv = x > d.gateEnv ? x : x + d.gateDet * (d.gateEnv - x);
                    if (d.gateEnv >= d.gateThr) { d.gateOpen = true; d.gateHold = d.gateHoldLen; }
                    else if (d.gateOpen && d.gateEnv < d.gateClose) {
                        if (d.gateHold > 0) --d.gateHold; else d.gateOpen = false;
                    }
                    const float target = d.gateOpen ? 1.0f : d.gateFloor;
                    const float a = target > d.gateGain ? d.gateAtt : d.gateRel;
                    d.gateGain = target + a * (d.gateGain - target);
                    const float m = d.gateMix.next();
                    const float gn = 1.0f + m * (d.gateGain - 1.0f);
                    minG = std::min(minG, gn);
                    for (int c = 0; c < ch; ++c) pn.pre[c][i] *= gn;
                }
                grGate = -toDb(minG);
            }

            d.eqMix.setTarget(d.p.eqOn ? 1.0f : 0.0f, rampLen);
            if (d.eqMix.current > 0.0f || d.eqMix.target > 0.0f) {
                for (std::size_t i = 0; i < F; ++i) {
                    const float m = d.eqMix.next();
                    for (int c = 0; c < ch; ++c) {
                        const double dry = pn.pre[c][i];
                        double y = dry;
                        for (int b = 0; b < d.bandCount; ++b) {
                            if (!d.bandActive[b]) continue;
                            const BiquadCoef& k = d.coef[b];
                            double* z = d.z[b][c];
                            const double out = k.b0 * y + z[0];
                            z[0] = k.b1 * y - k.a1 * out + z[1];
                            z[1] = k.b2 * y - k.a2 * out;
                            y = out;
                        }
                        pn.pre[c][i] = static_cast<float>(dry + m * (y - dry));
                    }
                }
            } else {
                std::memset(d.z, 0, sizeof(d.z));  // aus: Filter sauber neu starten
            }

            d.compMix.setTarget(d.p.compOn ? 1.0f : 0.0f, rampLen);
            if (d.compMix.current > 0.0f || d.compMix.target > 0.0f) {
                float maxRed = 0.0f;
                for (std::size_t i = 0; i < F; ++i) {
                    const float x = ch == 1 ? std::fabs(pn.pre[0][i]) : std::max(std::fabs(pn.pre[0][i]), std::fabs(pn.pre[1][i]));
                    const float xg = toDb(x);
                    const float xl = xg - d.compCurve(xg);
                    d.compYl = xl > d.compYl ? xl + d.compAtt * (d.compYl - xl) : xl + d.compRel * (d.compYl - xl);
                    const float m = d.compMix.next();
                    const float gDb = m * (d.p.compMakeupDb - d.compYl);
                    maxRed = std::max(maxRed, d.compYl);
                    const float gn = dbToLinear(gDb);
                    for (int c = 0; c < ch; ++c) pn.pre[c][i] *= gn;
                }
                grComp = maxRed;
            }

            // Stimmenverzerrer
            d.voxOnRamp.setTarget(d.p.voxOn ? 1.0f : 0.0f, rampLen);
            if (d.voxOnRamp.current > 0.0f || d.voxOnRamp.target > 0.0f) {
                VoxState& v = s.vox;
                constexpr std::size_t mask = VoxState::kLen - 1;
                const float win = std::min(static_cast<float>(cfg.sampleRate * 0.045), static_cast<float>(VoxState::kLen - 8));  // Fenster 45 ms
                const float inc = (1.0f - d.voxRatio) / win;
                const bool pitch = std::fabs(d.p.voxPitch) > 0.01f;
                constexpr float kTwoPi = 6.28318530718f;
                for (std::size_t i = 0; i < F; ++i) {
                    const float on = d.voxOnRamp.next() * d.p.voxMix;
                    // Ringmodulator: Sinus mit voxRobotHz
                    float ring = 1.0f;
                    if (d.voxRobotInc > 0.0f) {
                        ring = 1.0f - d.p.voxRobotMix + d.p.voxRobotMix * std::sin(kTwoPi * v.robot);
                        v.robot += d.voxRobotInc;
                        if (v.robot >= 1.0f) v.robot -= 1.0f;
                    }
                    float ph2 = v.phase + 0.5f;
                    if (ph2 >= 1.0f) ph2 -= 1.0f;
                    const float g1 = std::sin(3.14159265f * v.phase);
                    const float g2 = std::sin(3.14159265f * ph2);
                    for (int c = 0; c < ch; ++c) {
                        const float dry = pn.pre[c][i];
                        v.buf[c][v.w] = dry;
                        float y = dry;
                        if (pitch) {
                            auto tap = [&](float ph) {
                                const float delay = 2.0f + ph * win;
                                const float pos = static_cast<float>(v.w) - delay + static_cast<float>(VoxState::kLen);
                                const auto i0 = static_cast<std::size_t>(pos);
                                const float fr = pos - static_cast<float>(i0);
                                const float a = v.buf[c][i0 & mask], b = v.buf[c][(i0 + 1) & mask];
                                return a + fr * (b - a);
                            };
                            y = tap(v.phase) * g1 * g1 + tap(ph2) * g2 * g2;
                        }
                        y *= ring;
                        if (d.p.voxRadio) {
                            for (int k = 0; k < 2; ++k) {
                                const BiquadCoef& q = k == 0 ? d.voxHp : d.voxLp;
                                double* z = v.z[k][c];
                                const double out = q.b0 * y + z[0];
                                z[0] = q.b1 * y - q.a1 * out + z[1];
                                z[1] = q.b2 * y - q.a2 * out;
                                y = static_cast<float>(out);
                            }
                            y *= 1.6f;  // Bandpass kostet Pegel
                        }
                        if (d.p.voxDrive > 0.001f) y = std::tanh(y * d.voxDriveK) * d.voxDriveNorm;
                        pn.pre[c][i] = dry + on * (y - dry);
                    }
                    v.w = (v.w + 1) & mask;
                    if (pitch) {
                        v.phase += inc;
                        if (v.phase >= 1.0f) v.phase -= 1.0f;
                        if (v.phase < 0.0f) v.phase += 1.0f;
                    }
                }
            }

            d.duckMix.setTarget(d.p.duckOn && d.duckSlot >= 0 ? 1.0f : 0.0f, rampLen);
            if (d.duckMix.current > 0.0f || d.duckMix.target > 0.0f) {
                const float sc = d.duckSlot >= 0 ? nodeSlots[d.duckSlot].scPeak : 0.0f;
                const bool srcLoud = toDb(sc) > d.p.duckThresholdDb;
                float maxRed = 0.0f;
                for (std::size_t i = 0; i < F; ++i) {
                    if (srcLoud) d.duckHold = d.duckHoldLen;
                    else if (d.duckHold > 0) --d.duckHold;
                    const float target = srcLoud || d.duckHold > 0 ? d.p.duckAmountDb : 0.0f;
                    if (target < d.duckDb) d.duckDb = std::max(target, d.duckDb - d.duckAttStep);
                    else if (target > d.duckDb) d.duckDb = std::min(target, d.duckDb + d.duckRelStep);
                    const float m = d.duckMix.next();
                    const float gDb = m * d.duckDb;
                    maxRed = std::max(maxRed, -gDb);
                    const float gn = dbToLinear(gDb);
                    for (int c = 0; c < ch; ++c) pn.pre[c][i] *= gn;
                }
                grDuck = maxRed;
            } else {
                d.duckDb = 0.0f;
                d.duckHold = 0;
            }
            if (ch == 1) std::memcpy(pn.pre[1], pn.pre[0], F * sizeof(float));
            // Fremd-Effekte (VST3) nach dem eingebauten DSP, vor dem Fader
            if (InsertProcessor* ins = s.insert.load(std::memory_order_acquire)) ins->process(pn.pre[0], pn.pre[1], F);
            atomicMax(s.grGate, grGate);
            atomicMax(s.grComp, grComp);
            atomicMax(s.grDuck, grDuck);
        }

        // Fader inkl. VCA (additive dB = multiplikativ linear), dann Pan/Balance.
        const float faderDb = s.faderDb.load(std::memory_order_relaxed);
        const float effDb = std::min(faderDb + vcaDb, kMaxEffectiveGainDb);
        const float fader = dbToLinear(effDb);
        const float pan = s.pan.load(std::memory_order_relaxed);
        const StereoGain pg = pn.channels == 1 ? equalPowerPan(pan) : stereoBalance(pan);
        s.postL.setTarget(fader * pg.left, rampLen);
        s.postR.setTarget(fader * pg.right, rampLen);

        // Limiter NACH dem Fader: lauter ziehen geht nicht über die Grenze hinaus
        // (Attack 0 = Spitzen sofort abgefangen, weich zurück mit Release).
        DspState& ld = s.dsp;
        ld.limMix.setTarget(ld.p.limOn ? 1.0f : 0.0f, rampLen);
        const bool limActive = ld.limMix.current > 0.0f || ld.limMix.target > 0.0f;
        if (!limActive) ld.limGain = 1.0f;
        float limMinG = 1.0f;

        float peakL = 0, peakR = 0;
        double sqL = 0, sqR = 0, kSq = 0;
        const bool loud = pn.kind == NodeKind::Master;
        for (std::size_t i = 0; i < F; ++i) {
            float l = pn.pre[0][i] * s.postL.next();
            float r = pn.pre[1][i] * s.postR.next();
            if (limActive) {
                const float x = std::max(std::fabs(l), std::fabs(r));
                const float target = x > ld.limThr ? ld.limThr / x : 1.0f;
                ld.limGain = target < ld.limGain ? target : target + ld.limRel * (ld.limGain - target);
                const float gn = 1.0f + ld.limMix.next() * (ld.limGain - 1.0f);
                limMinG = std::min(limMinG, gn);
                l *= gn;
                r *= gn;
            }
            pn.post[0][i] = l;
            pn.post[1][i] = r;
            peakL = std::max(peakL, std::fabs(l));
            peakR = std::max(peakR, std::fabs(r));
            sqL += static_cast<double>(l) * l;
            sqR += static_cast<double>(r) * r;
            if (loud) {
                for (int c = 0; c < 2; ++c) {
                    double y = c == 0 ? l : r;
                    for (int st = 0; st < 2; ++st) {
                        const BiquadCoef& q = st == 0 ? kShelf : kHp;
                        double* z = s.kz[st][c];
                        const double out = q.b0 * y + z[0];
                        z[0] = q.b1 * y - q.a1 * out + z[1];
                        z[1] = q.b2 * y - q.a2 * out;
                        y = out;
                    }
                    kSq += y * y;
                }
            }
        }
        if (loud) {
            if (!std::isfinite(kSq)) { kSq = 0; std::memset(s.kz, 0, sizeof(s.kz)); }
            s.kSum.store(s.kSum.load(std::memory_order_relaxed) + kSq, std::memory_order_relaxed);
            s.kCount.store(s.kCount.load(std::memory_order_relaxed) + F, std::memory_order_relaxed);
        }

        if (limActive) atomicMax(s.grLim, -toDb(limMinG));
        atomicMax(s.peakL, peakL);
        atomicMax(s.peakR, peakR);
        atomicMax(s.peakPre, peakPre);
        s.sumSqL.store(s.sumSqL.load(std::memory_order_relaxed) + sqL, std::memory_order_relaxed);
        s.sumSqR.store(s.sumSqR.load(std::memory_order_relaxed) + sqR, std::memory_order_relaxed);
        s.sampleCount.store(s.sampleCount.load(std::memory_order_relaxed) + F, std::memory_order_relaxed);
        if (peakPre >= 1.0f || peakL >= 1.0f || peakR >= 1.0f) s.clipCount.fetch_add(1, std::memory_order_relaxed);
        s.sequence.fetch_add(1, std::memory_order_release);

        // Aufnahme: interleaved Stereo in den Ring der Spur (bei vollem Ring wird verworfen und gezählt).
        if (captureActive) {
            const int track = captureActive->slotTrack[pn.slot];
            if (track >= 0) {
                auto& ring = *captureActive->rings[static_cast<std::size_t>(track)];
                float* const* src = captureActive->taps[static_cast<std::size_t>(track)] == TapPoint::PostFader ? pn.post : pn.pre;
                if (ring.freeApprox() >= 2 * F) {  // ganzer Block oder nichts – Kanäle bleiben paarweise
                    for (std::size_t i = 0; i < F; ++i) {
                        ring.push(src[0][i]);
                        ring.push(src[1][i]);
                    }
                } else {
                    captureActive->droppedSamples.fetch_add(2 * F, std::memory_order_relaxed);
                }
            }
        }

        // Sends/Routen.
        for (auto ri = pn.routeBegin; ri < pn.routeEnd; ++ri) {
            const PlanRoute& pr = plan->routes[ri];
            RouteSlot& rs = routeSlots[pr.slot];
            const auto rg = rs.generation.load(std::memory_order_acquire);
            if (rg != rs.seenGeneration) {
                rs.seenGeneration = rg;
                rs.gL.reset();
                rs.gR.reset();
                rs.limGain = 1.0f;
            }
            const float gain = dbToLinear(rs.gainDb.load(std::memory_order_relaxed));
            const float rpan = rs.pan.load(std::memory_order_relaxed);
            const StereoGain rp = pr.monoPanned ? equalPowerPan(rpan) : stereoBalance(rpan);
            rs.gL.setTarget(gain * rp.left, rampLen);
            rs.gR.setTarget(gain * rp.right, rampLen);

            float* const* tap = pr.tap == TapPoint::PostFader ? pn.post : pn.pre;
            const float* a = tap[0];
            const float* b = pr.monoPanned ? tap[0] : tap[1];
            PlanNode& tgt = plan->nodes[pr.target];
            if (rs.limOn.load(std::memory_order_relaxed)) {
                // Limiter nach dem Send-Pegel (Attack 0, Release ~60 ms) – wie der Kanal-Limiter.
                const float thr = rs.limThr.load(std::memory_order_relaxed);
                for (std::size_t i = 0; i < F; ++i) {
                    float l = a[i] * rs.gL.next();
                    float r = b[i] * rs.gR.next();
                    const float x = std::max(std::fabs(l), std::fabs(r));
                    const float target = x > thr ? thr / x : 1.0f;
                    rs.limGain = target < rs.limGain ? target : target + routeLimRel * (rs.limGain - target);
                    tgt.accum[0][i] += l * rs.limGain;
                    tgt.accum[1][i] += r * rs.limGain;
                }
            } else {
                rs.limGain = 1.0f;
                for (std::size_t i = 0; i < F; ++i) {
                    tgt.accum[0][i] += a[i] * rs.gL.next();
                    tgt.accum[1][i] += b[i] * rs.gR.next();
                }
            }
        }

        if (pn.outputBinding >= 0 && pn.outputBinding < io.outputCount) {
            float* outL = io.outputs[pn.outputBinding * 2];
            float* outR = io.outputs[pn.outputBinding * 2 + 1];
            for (std::size_t i = 0; i < F; ++i) {
                const float l = pn.post[0][i];
                const float r = pn.post[1][i];
                outL[i] = std::isfinite(l) ? l : 0.0f;
                outR[i] = std::isfinite(r) ? r : 0.0f;
            }
        }
    }
    if (bad) nonFinite.fetch_add(bad, std::memory_order_relaxed);
}

}  // namespace gdl::engine
