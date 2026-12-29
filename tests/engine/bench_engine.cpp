// Lastmessung mit der Referenzlast aus dem Masterplan (Abschnitt 12):
// 16 Inputs, 8 Subgroups, 8 Busse (AUX/Master), 4 Ausgänge, 48 kHz, ohne DSP.
// Gibt Mittelwert, p95, p99 und Maximum der process()-Dauer je Block aus sowie den
// Anteil am Echtzeitbudget (Blockdauer). Kein Test, keine Bestanden-Schwelle.

#include "gdl/engine/engine.hpp"
#include "gdl/engine/test_signal.hpp"

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <vector>

using namespace gdl::engine;

int main(int argc, char** argv) {
    const std::size_t frames = argc > 1 ? static_cast<std::size_t>(std::atoi(argv[1])) : 256;
    const int blocks = 20000;
    EngineConfig cfg;
    cfg.maxBlockFrames = frames;
    cfg.limits.externalInputs = 16;
    cfg.limits.externalOutputs = 4;
    Engine engine(cfg);

    GraphModel m;
    std::vector<Uuid> inputs, groups, buses;
    for (int i = 0; i < 16; ++i) {
        NodeDesc n;
        n.id = Uuid::generate();
        n.kind = NodeKind::Input;
        n.name = "In";
        n.channels = i % 4 == 0 ? 1 : 2;
        n.inputBinding = i;
        m.nodes.push_back(n);
        inputs.push_back(n.id);
    }
    for (int i = 0; i < 8; ++i) {
        NodeDesc n;
        n.id = Uuid::generate();
        n.kind = NodeKind::Subgroup;
        n.name = "Grp";
        m.nodes.push_back(n);
        groups.push_back(n.id);
    }
    for (int i = 0; i < 8; ++i) {
        NodeDesc n;
        n.id = Uuid::generate();
        n.kind = i < 4 ? NodeKind::Master : NodeKind::Aux;
        n.name = "Bus";
        n.outputBinding = i < 4 ? i : -1;
        m.nodes.push_back(n);
        buses.push_back(n.id);
    }
    auto route = [&](const Uuid& s, const Uuid& t, TapPoint tap) {
        RouteDesc r;
        r.id = Uuid::generate();
        r.source = s;
        r.target = t;
        r.tap = tap;
        m.routes.push_back(r);
    };
    for (int i = 0; i < 16; ++i) {
        route(inputs[static_cast<std::size_t>(i)], groups[static_cast<std::size_t>(i % 8)], TapPoint::PostFader);
        route(inputs[static_cast<std::size_t>(i)], buses[4 + static_cast<std::size_t>(i % 4)], TapPoint::PreFader);
    }
    for (int g = 0; g < 8; ++g)
        for (int b = 0; b < 4; ++b) route(groups[static_cast<std::size_t>(g)], buses[static_cast<std::size_t>(b)], TapPoint::PostFader);
    auto res = engine.commit(m);
    if (!res.committed) {
        std::printf("Commit fehlgeschlagen\n");
        return 1;
    }

    std::vector<std::vector<float>> in(32, std::vector<float>(frames)), out(8, std::vector<float>(frames));
    std::vector<const float*> ip;
    std::vector<float*> op;
    for (auto& v : in) ip.push_back(v.data());
    for (auto& v : out) op.push_back(v.data());
    SineGenerator gen(48000, 997, -12);
    for (auto& v : in) gen.render(v.data(), frames);

    ProcessIo io{ip.data(), 16, op.data(), 4, frames};
    std::vector<double> us;
    us.reserve(blocks);
    for (int b = 0; b < blocks; ++b) {
        const auto t0 = std::chrono::steady_clock::now();
        engine.process(io);
        us.push_back(std::chrono::duration<double, std::micro>(std::chrono::steady_clock::now() - t0).count());
    }
    std::sort(us.begin(), us.end());
    double sum = 0;
    for (double v : us) sum += v;
    const double budget = 1e6 * static_cast<double>(frames) / 48000.0;
    const double mean = sum / static_cast<double>(us.size());
    std::printf("Referenzlast 16 In / 8 Grp / 8 Busse / 4 Out, %zu Frames @ 48 kHz (Budget %.0f us)\n", frames, budget);
    std::printf("Mittel %.1f us (%.2f %% Budget)  p95 %.1f us  p99 %.1f us  max %.1f us\n", mean, 100.0 * mean / budget,
                us[us.size() * 95 / 100], us[us.size() * 99 / 100], us.back());
    return 0;
}
