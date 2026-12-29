#pragma once
// Testaufbau: Engine mit externen Stereo-Ein-/Ausgängen und Graph-Hilfsfunktionen.

#include "gdl/engine/db.hpp"
#include "gdl/engine/engine.hpp"

#include <algorithm>
#include <vector>

namespace gdltest {

using namespace gdl::engine;

inline EngineConfig testConfig(std::size_t maxBlock = 256) {
    EngineConfig c;
    c.sampleRate = 48000.0;
    c.maxBlockFrames = maxBlock;
    c.smoothingMs = 5.0;  // 240 Samples
    c.limits.externalInputs = 8;
    c.limits.externalOutputs = 8;
    return c;
}

struct Rig {
    Engine engine;
    GraphModel model;
    std::size_t frames;
    std::vector<std::vector<float>> in, out;
    std::vector<const float*> inPtr;
    std::vector<float*> outPtr;

    explicit Rig(std::size_t blockFrames = 256, std::size_t maxBlock = 256)
        : engine(testConfig(maxBlock)), frames(blockFrames) {
        in.assign(16, std::vector<float>(frames, 0.0f));
        out.assign(16, std::vector<float>(frames, 0.0f));
        for (auto& v : in) inPtr.push_back(v.data());
        for (auto& v : out) outPtr.push_back(v.data());
    }

    Uuid node(NodeKind kind, const char* name, std::uint8_t channels = 2, int inBind = -1, int outBind = -1) {
        NodeDesc n;
        n.id = Uuid::generate();
        n.kind = kind;
        n.name = name;
        n.channels = channels;
        n.inputBinding = inBind;
        n.outputBinding = outBind;
        model.nodes.push_back(n);
        return n.id;
    }
    Uuid input(const char* name, int bind, std::uint8_t ch = 2) { return node(NodeKind::Input, name, ch, bind); }
    Uuid bus(NodeKind k, const char* name, int outBind = -1) { return node(k, name, 2, -1, outBind); }

    Uuid route(const Uuid& s, const Uuid& t, TapPoint tap = TapPoint::PostFader, float gainDb = 0.0f) {
        RouteDesc r;
        r.id = Uuid::generate();
        r.source = s;
        r.target = t;
        r.tap = tap;
        r.gainDb = gainDb;
        model.routes.push_back(r);
        return r.id;
    }

    CommitResult commit() { return engine.commit(model); }

    void dc(int input, float l, float r) {
        std::fill(in[static_cast<std::size_t>(input) * 2].begin(), in[static_cast<std::size_t>(input) * 2].end(), l);
        std::fill(in[static_cast<std::size_t>(input) * 2 + 1].begin(), in[static_cast<std::size_t>(input) * 2 + 1].end(), r);
    }

    void run(int blocks = 8) {
        ProcessIo io;
        io.inputs = inPtr.data();
        io.inputCount = 8;
        io.outputs = outPtr.data();
        io.outputCount = 8;
        io.frames = frames;
        for (int b = 0; b < blocks; ++b) engine.process(io);
    }

    float L(int output) const { return out[static_cast<std::size_t>(output) * 2].back(); }
    float R(int output) const { return out[static_cast<std::size_t>(output) * 2 + 1].back(); }
};

}  // namespace gdltest
