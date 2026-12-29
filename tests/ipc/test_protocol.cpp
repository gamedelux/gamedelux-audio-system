// Protokolltests: applyGraph, Parameterbefehle, Validierung, Fehlerfälle, Meter-Ereignisse.

#include "gdl/ipc/command_handler.hpp"
#include "test_harness.hpp"

#include <chrono>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <random>
#include <thread>
#include <set>
#include <string>

using namespace gdl::ipc;
using namespace gdl::engine;

namespace {

struct Fixture {
    Engine engine;
    CommandHandler handler;
    std::vector<std::vector<float>> in, out;
    std::vector<const float*> ip;
    std::vector<float*> op;
    std::string mic = Uuid::generate().toString(), grp = Uuid::generate().toString(), master = Uuid::generate().toString();
    std::string r1 = Uuid::generate().toString(), r2 = Uuid::generate().toString(), vca = Uuid::generate().toString();

    Fixture()
        : engine([] {
              EngineConfig c;
              c.maxBlockFrames = 256;
              c.limits.externalInputs = 1;
              c.limits.externalOutputs = 1;
              return c;
          }()),
          handler(engine, {{"capture:default", 0}}, {{"render:default", 0}}),
          in(2, std::vector<float>(256, 0.5f)),
          out(2, std::vector<float>(256, 0.0f)) {
        for (auto& v : in) ip.push_back(v.data());
        for (auto& v : out) op.push_back(v.data());
    }

    std::string graph(const std::string& extraRoute = "") const {
        return R"({"v":1,"id":1,"cmd":"applyGraph","nodes":[)"
               R"({"id":")" + mic + R"(","kind":"input","name":"Mic 1","channels":2,"input":"capture:default"},)"
               R"({"id":")" + grp + R"(","kind":"subgroup","name":"Microphones"},)"
               R"({"id":")" + master + R"(","kind":"master","name":"Headphones","output":"render:default","faderDb":0}],)"
               R"("routes":[{"id":")" + r1 + R"(","source":")" + mic + R"(","target":")" + grp + R"("},)"
               R"({"id":")" + r2 + R"(","source":")" + grp + R"(","target":")" + master + R"(","tap":"post-fader"})" + extraRoute + "],"
               R"("vcas":[{"id":")" + vca + R"(","name":"VCA","members":[")" + mic + R"("],"gainDb":0}]})";
    }

    Json call(const std::string& line) {
        auto r = parseJson(handler.handle(line));
        return r.value ? *r.value : Json();
    }

    void run(int blocks = 8) {
        ProcessIo io{ip.data(), 1, op.data(), 1, 256};
        for (int i = 0; i < blocks; ++i) engine.process(io);
    }
};

}  // namespace

TEST_CASE("Protokoll: hello liefert Version und Host-Daten") {
    Fixture f;
    f.handler.info.bufferFrames = 1056;
    auto r = f.call(R"({"v":1,"id":"a","cmd":"hello"})");
    CHECK(r.getBool("ok") == true);
    CHECK(r.getString("id") == "a");
    CHECK(r.getNumber("protocol") == 1.0);
    CHECK(r.getNumber("bufferFrames") == 1056.0);
}

TEST_CASE("Protokoll: applyGraph committet, Audio fließt Mic → Gruppe → Ausgang") {
    Fixture f;
    auto r = f.call(f.graph());
    CHECK(r.getBool("ok") == true);
    CHECK(r.getNumber("rev") == 1.0);
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.5f) < 1e-5f);
}

TEST_CASE("Protokoll: setFader/setMute/VCA wirken, Revision steigt") {
    Fixture f;
    f.call(f.graph());
    auto r = f.call(R"({"v":1,"id":2,"cmd":"setFader","node":")" + f.mic + R"(","db":-6.0206})");
    CHECK(r.getBool("ok") == true);
    CHECK(r.getNumber("rev") == 2.0);
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.25f) < 1e-4f);
    f.call(R"({"v":1,"id":3,"cmd":"setFader","node":")" + f.vca + R"(","db":-6.0206})");
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.125f) < 1e-4f);
    f.call(R"({"v":1,"id":4,"cmd":"setMute","node":")" + f.grp + R"(","mute":true})");
    f.run();
    CHECK(f.out[0].back() == 0.0f);
    // -inf als null
    f.call(R"({"v":1,"id":5,"cmd":"setMute","node":")" + f.grp + R"(","mute":false})");
    r = f.call(R"({"v":1,"id":6,"cmd":"setFader","node":")" + f.master + R"(","db":null})");
    CHECK(r.getBool("ok") == true);
    f.run();
    CHECK(f.out[0].back() == 0.0f);
}

TEST_CASE("Protokoll: Graph mit Zyklus wird mit Issues abgelehnt, alter Graph bleibt") {
    Fixture f;
    f.call(f.graph());
    const std::string back = R"(,{"id":")" + Uuid::generate().toString() + R"(","source":")" + f.master + R"(","target":")" + f.grp + R"("})";
    auto r = f.call(f.graph(back));
    CHECK(r.getBool("ok") == false);
    CHECK(r.find("error")->getString("code") == "VALIDATION_FAILED");
    CHECK(r.find("issues") && r.find("issues")->asArray().size() >= 1);
    CHECK(f.handler.revision() == 1);
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.5f) < 1e-5f);
}

TEST_CASE("Protokoll: veraltete Revision wird abgelehnt") {
    Fixture f;
    f.call(f.graph());
    std::string g = f.graph();
    g.insert(g.find("\"nodes\""), "\"baseRev\":0,");
    auto r = f.call(g);
    CHECK(r.find("error")->getString("code") == "STALE_REVISION");
}

TEST_CASE("Protokoll: Fehlerfälle liefern Codes statt Absturz") {
    Fixture f;
    CHECK(f.call("kein json").find("error")->getString("code") == "PARSE_ERROR");
    CHECK(f.call("[1,2]").find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":2,"cmd":"hello"})").find("error")->getString("code") == "PROTOCOL_VERSION");
    CHECK(f.call(R"({"v":1})").find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":1,"cmd":"rm -rf"})").find("error")->getString("code") == "UNKNOWN_COMMAND");
    CHECK(f.call(R"({"v":1,"cmd":"setFader","node":"x","db":0})").find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":1,"cmd":"setFader","node":")" + Uuid::generate().toString() + R"(","db":0})")
              .find("error")->getString("code") == "UNKNOWN_NODE");
    CHECK(f.call(R"({"v":1,"cmd":"applyGraph","nodes":3,"routes":[]})").find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":1,"cmd":"applyGraph","nodes":[{"id":"zz","kind":"input"}],"routes":[]})")
              .find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":1,"cmd":"setRouteGain","route":")" + Uuid::generate().toString() + R"(","db":0})")
              .find("error")->getString("code") == "UNKNOWN_ROUTE");
}

TEST_CASE("Protokoll: unbekannte Gerätebindung führt zu Stille, nicht zu Fehler") {
    Fixture f;
    std::string g = f.graph();
    g.replace(g.find("capture:default"), 15, "capture:missing");
    CHECK(f.call(g).getBool("ok") == true);
    f.run();
    CHECK(f.out[0].back() == 0.0f);
}

TEST_CASE("Protokoll: Meter-Ereignis enthält alle Knoten mit echten Pegeln") {
    Fixture f;
    f.call(f.graph());
    f.run();
    auto ev = parseJson(f.handler.meterEvent(7));
    CHECK(ev.value.has_value());
    CHECK(ev.value->getString("event") == "meters");
    CHECK(ev.value->getNumber("seq") == 7.0);
    const auto& m = ev.value->find("m")->asArray();
    CHECK(m.size() == 3);
    bool found = false;
    for (const auto& e : m) {
        if (e.getString("n") == f.master) {
            found = true;
            CHECK(std::fabs(*e.getNumber("l") - 0.5) < 1e-3);
        }
    }
    CHECK(found);
}

TEST_CASE("Protokoll: Zufallsbefehle (Fuzz) erzeugen immer gültige Antworten") {
    Fixture f;
    f.call(f.graph());
    std::mt19937 rng(99);
    const std::vector<std::string> cmds = {"hello", "getSnapshot", "applyGraph", "setFader", "setMute", "setPan", "setTrim",
                                           "setRouteGain", "setRoutePan", "setPolarity", "x"};
    const std::vector<std::string> ids = {f.mic, f.grp, f.master, f.r1, f.vca, "nope", ""};
    for (int i = 0; i < 3000; ++i) {
        std::string line = R"({"v":1,"id":)" + std::to_string(i) + R"(,"cmd":")" + cmds[rng() % cmds.size()] + "\"";
        if (rng() % 2) line += R"(,"node":")" + ids[rng() % ids.size()] + "\"";
        if (rng() % 2) line += R"(,"route":")" + ids[rng() % ids.size()] + "\"";
        if (rng() % 2) line += R"(,"db":)" + std::to_string(static_cast<int>(rng() % 200) - 150);
        if (rng() % 3 == 0) line += R"(,"mute":true)";
        if (rng() % 3 == 0) line += R"(,"pan":0.3)";
        if (rng() % 4 == 0) line += R"(,"nodes":[],"routes":[])";
        line += "}";
        auto r = parseJson(f.handler.handle(line));
        CHECK(r.value.has_value() && r.value->getBool("ok").has_value());
        if (i % 50 == 0) f.run(1);
    }
}

#include <fstream>
#include <sstream>

TEST_CASE("Vertrag: applyGraph der C#-Standardsitzung wird vom Host angenommen") {
    std::ifstream f(GDL_FIXTURE_DIR "/default_session_applygraph.json");
    CHECK(f.good());
    if (!f.good()) return;
    std::stringstream ss;
    ss << f.rdbuf();
    Fixture fx;
    auto r = fx.call(ss.str());
    CHECK(r.getBool("ok") == true);
    if (r.getBool("ok") != true) std::printf("    Antwort: %s\n", r.dump().c_str());
    CHECK(fx.handler.model().nodes.size() == 37);   // 36 Kanäle + Piep-Tongenerator
    CHECK(fx.handler.model().vcas.size() == 2);
    // Konservatives Routing: das Mikrofon (an capture:default) darf den gebundenen Ausgang nicht erreichen.
    fx.run(16);
    bool silent = true;
    for (float v : fx.out[0]) silent = silent && v == 0.0f;
    CHECK(silent);
    // Der Mic-Kanal hat trotzdem Pegel (Meter beweisen den Signalfluss).
    auto ev = parseJson(fx.handler.meterEvent(1));
    double micPeak = 0;
    for (const auto& e : ev.value->find("m")->asArray()) micPeak = std::max(micPeak, e.getNumber("l").value_or(0));
    CHECK(micPeak > 0.3);
}

TEST_CASE("Protokoll: listDevices/setDevices über Host-Hooks, Validierung, audioState") {
    Fixture f;
    CHECK(f.call(R"({"v":1,"cmd":"listDevices"})").find("error")->getString("code") == "UNSUPPORTED");
    f.handler.listDevices = [] {
        return Json(Json::Object{{"render", Json(Json::Array{Json(Json::Object{{"id", "r1"}, {"name", "Kopfhörer"}, {"default", true}})})},
                                 {"capture", Json(Json::Array{})}});
    };
    std::string lastOut;
    f.handler.setDevices = [&](const Json& req) {
        lastOut = req.getString("output").value_or("");
        if (lastOut == "kaputt") return Json(Json::Object{{"error", Json(Json::Object{{"code", "DEVICE_OPEN_FAILED"}, {"message", "x"}})}});
        return Json(Json::Object{{"ok", true}, {"outputDevice", "Kopfhörer"}});
    };
    f.handler.audioState = [] { return std::string("recovering"); };
    auto r = f.call(R"({"v":1,"cmd":"listDevices"})");
    CHECK(r.getBool("ok") == true);
    CHECK(r.find("devices")->find("render")->asArray()[0].getString("name") == "Kopfhörer");
    r = f.call(R"({"v":1,"cmd":"setDevices","output":"r1","input":"none","bufferMs":10})");
    CHECK(r.getBool("ok") == true && lastOut == "r1" && r.getString("outputDevice") == "Kopfhörer");
    CHECK(f.call(R"({"v":1,"cmd":"setDevices","output":"kaputt"})").find("error")->getString("code") == "DEVICE_OPEN_FAILED");
    CHECK(f.call(R"({"v":1,"cmd":"setDevices","output":5})").find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":1,"cmd":"setDevices","bufferMs":500})").find("error")->getString("code") == "BAD_REQUEST");
    auto ev = parseJson(f.handler.meterEvent(1));
    CHECK(ev.value->getString("audio") == "recovering");
}

TEST_CASE("Protokoll: frei gewählte Quellen werden über den Host aufgelöst und wieder freigegeben") {
    Fixture f;
    std::vector<std::string> resolved;
    std::set<std::string> lastUsed;
    int releases = 0;
    f.handler.resolveInput = [&](const std::string& b) {
        resolved.push_back(b);
        return b == "app:Spotify.exe" ? 0 : -1;  // Spotify liefert Ton auf Eingang 0, alles andere fehlt
    };
    f.handler.inputsInUse = [&](const std::set<std::string>& used) {
        lastUsed = used;
        ++releases;
    };
    std::string g = f.graph();
    g.replace(g.find("capture:default"), 15, "app:Spotify.exe");
    CHECK(f.call(g).getBool("ok") == true);
    CHECK(resolved.size() == 1);
    CHECK(resolved[0] == "app:Spotify.exe");
    CHECK(lastUsed.count("app:Spotify.exe") == 1);
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.5f) < 1e-5f);

    // Fest vergebene Bindungen fragen den Host nicht; die alte Quelle fällt aus der Nutzung.
    CHECK(f.call(f.graph()).getBool("ok") == true);
    CHECK(resolved.size() == 1);
    CHECK(lastUsed.count("app:Spotify.exe") == 0);
    CHECK(lastUsed.count("capture:default") == 1);

    // Fehlende Quelle → Stille, kein Fehler.
    g = f.graph();
    g.replace(g.find("capture:default"), 15, "mic:Gibt es nicht");
    CHECK(f.call(g).getBool("ok") == true);
    f.run();
    CHECK(f.out[0].back() == 0.0f);
    CHECK(releases == 3);
}

TEST_CASE("Protokoll: frei gewählte Ausgabegeräte werden über den Host aufgelöst und freigegeben") {
    Fixture f;
    std::vector<std::string> resolved;
    std::set<std::string> lastUsed;
    f.handler.resolveOutput = [&](const std::string& b) {
        resolved.push_back(b);
        return b == "device:Kopfhörer 2" ? 0 : -1;
    };
    f.handler.outputsInUse = [&](const std::set<std::string>& used) { lastUsed = used; };
    std::string g = f.graph();
    g.replace(g.find("render:default"), 14, "device:Kopfhörer 2");
    CHECK(f.call(g).getBool("ok") == true);
    CHECK(resolved.size() == 1);
    CHECK(lastUsed.count("device:Kopfhörer 2") == 1);
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.5f) < 1e-5f);
    // Zurück auf den festen Ausgang: das Gerät fällt aus der Nutzung.
    CHECK(f.call(f.graph()).getBool("ok") == true);
    CHECK(resolved.size() == 1);
    CHECK(lastUsed.count("device:Kopfhörer 2") == 0);
}

TEST_CASE("Protokoll: reconnect nur mit Host-Hook, Graph bleibt erhalten") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    auto none = f.call(R"({"v":1,"cmd":"reconnect"})");
    CHECK(none.find("error") != nullptr);
    int calls = 0;
    f.handler.reconnect = [&] {
        ++calls;
        return gdl::ipc::Json(gdl::ipc::Json::Object{{"ok", true}});
    };
    CHECK(f.call(R"({"v":1,"cmd":"reconnect"})").getBool("ok") == true);
    CHECK(calls == 1);
    f.run();
    CHECK(std::fabs(f.out[0].back() - 0.5f) < 1e-5f);
}

// Prüft die Graph-Muster, in die GAS Stream Preview, Sidetone und Panic übersetzt (EngineProtocol.Compile).
TEST_CASE("Signal: Stream Preview, Sidetone vor dem Fader und Panic-Mute nach der Summe") {
    Fixture f;
    const std::string mon = Uuid::generate().toString(), str = Uuid::generate().toString();
    auto graph = [&](const std::string& micFader, bool previewRoute, bool sidetone, bool panicStream) {
        std::string g = R"({"v":1,"cmd":"applyGraph","nodes":[)"
            R"({"id":")" + f.mic + R"(","kind":"input","name":"Mic 1","channels":2,"input":"capture:default","faderDb":)" + micFader + "},"
            R"({"id":")" + str + R"(","kind":"master","name":"Stream","faderDb":0,"mute":)" + (panicStream ? "true" : "false") + "},"
            R"({"id":")" + mon + R"(","kind":"master","name":"Monitor","output":"render:default","faderDb":0}],"routes":[)"
            R"({"id":")" + f.r1 + R"(","source":")" + f.mic + R"(","target":")" + str + R"("})";
        if (previewRoute) g += R"(,{"id":")" + f.r2 + R"(","source":")" + str + R"(","target":")" + mon + R"("})";
        if (sidetone) g += R"(,{"id":")" + f.vca + R"(","source":")" + f.mic + R"(","target":")" + mon + R"(","tap":"pre-fader","gainDb":-20})";
        return g + R"(],"vcas":[]})";
    };
    auto settle = [&] { f.run(40); return f.out[0].back(); };

    // Stream Preview: Monitor gibt den fertigen Stream-Bus wieder.
    CHECK(f.call(graph("0", true, false, false)).getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f) < 1e-4f);
    // Panic auf dem Stream-Bus: Vorschau zeigt sofort die Stille des öffentlichen Ausgangs.
    CHECK(f.call(graph("0", true, false, true)).getBool("ok") == true);
    CHECK(std::fabs(settle()) < 1e-6f);
    // Sidetone (Processed = vor dem Fader, -20 dB): hörbar, obwohl der Kanalfader zu ist; Stream bleibt still.
    CHECK(f.call(graph("null", true, true, false)).getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.05f) < 1e-3f);
    // Ohne Vorschau-Route: nur der Sidetone erreicht den Monitor.
    CHECK(f.call(graph("0", false, true, false)).getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.05f) < 1e-3f);
}

TEST_CASE("Signal: Stereobreite (XY-Pad Y) per M/S, neutral unverändert, 0 = mono") {
    Fixture f;
    for (auto& v : f.in[1]) v = 0.1f;  // L = 0.5, R = 0.1 → M = 0.3, S = 0.2
    CHECK(f.call(f.graph()).getBool("ok") == true);
    auto settle = [&] { f.run(40); return std::pair{f.out[0].back(), f.out[1].back()}; };
    auto [l1, r1] = settle();
    CHECK(std::fabs(l1 - 0.5f) < 1e-4f);
    CHECK(std::fabs(r1 - 0.1f) < 1e-4f);
    auto set = [&](const char* w) { return f.call(std::string(R"({"v":1,"id":3,"cmd":"setWidth","node":")") + f.mic + R"(","width":)" + w + "}"); };
    CHECK(set("0").getBool("ok") == true);
    auto [l0, r0] = settle();
    CHECK(std::fabs(l0 - 0.3f) < 1e-4f);
    CHECK(std::fabs(r0 - 0.3f) < 1e-4f);
    CHECK(set("2").getBool("ok") == true);
    auto [l2, r2] = settle();
    CHECK(std::fabs(l2 - 0.7f) < 1e-4f);
    CHECK(std::fabs(r2 + 0.1f) < 1e-4f);
    CHECK(set("9").getBool("ok") == true);  // wird auf 2 begrenzt
    auto [lc, rc] = settle();
    CHECK(std::fabs(lc - 0.7f) < 1e-4f);
    (void)rc;
    CHECK(set("\"x\"").find("error") != nullptr);
}

TEST_CASE("Signal: Klang (XY-Pad Y bei Mics) – Tilt ±6 dB, neutral bitgenau, begrenzt") {
    Fixture f;  // Gleichanteil 0,5: Tiefen werden mit 10^(-6t/20) gewichtet
    CHECK(f.call(f.graph()).getBool("ok") == true);
    auto settle = [&] { f.run(60); return f.out[0].back(); };
    CHECK(std::fabs(settle() - 0.5f) < 1e-6f);
    auto set = [&](const char* t) { return f.call(std::string(R"({"v":1,"id":4,"cmd":"setTone","node":")") + f.mic + R"(","tone":)" + t + "}"); };
    CHECK(set("1").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f * 0.50119f) < 2e-3f);   // hell: Tiefen −6 dB
    CHECK(set("-1").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f * 1.99526f) < 5e-3f);   // warm: Tiefen +6 dB
    CHECK(set("5").getBool("ok") == true);                   // auf +1 begrenzt
    CHECK(std::fabs(settle() - 0.5f * 0.50119f) < 2e-3f);
    CHECK(set("0").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f) < 1e-3f);
}

TEST_CASE("Protokoll: listSources nur mit Host-Hook") {
    Fixture f;
    auto r = f.call(R"({"v":1,"id":1,"cmd":"listSources"})");
    CHECK(r.find("error") != nullptr);
    f.handler.listSources = [] {
        return Json(Json::Object{{"apps", Json(Json::Array{Json(Json::Object{{"exe", "Spotify.exe"}, {"name", "Spotify"}, {"active", true}})})}});
    };
    r = f.call(R"({"v":1,"id":2,"cmd":"listSources"})");
    CHECK(r.getBool("ok") == true);
    const Json* src = r.find("sources");
    CHECK(src != nullptr && src->find("apps") != nullptr);
}

TEST_CASE("Signal: Kanal-DSP – EQ (Hochpass, Shelf), Kompressor, Gate, Ducking, An/Aus und Gain-Reduction") {
    Fixture f;  // Gleichanteil 0,5 (−6 dBFS) am Mic
    CHECK(f.call(f.graph()).getBool("ok") == true);
    auto settle = [&] { f.run(80); return f.out[0].back(); };
    auto dsp = [&](const std::string& node, const std::string& body) {
        return f.call(R"({"v":1,"id":9,"cmd":"setDsp","node":")" + node + R"(","dsp":)" + body + "}");
    };
    CHECK(std::fabs(settle() - 0.5f) < 1e-6f);

    // Hochpass 100 Hz entfernt den Gleichanteil.
    CHECK(dsp(f.mic, R"({"eqOn":true,"bands":[{"t":"highpass","f":100,"q":0.707,"on":true}]})").getBool("ok") == true);
    CHECK(std::fabs(settle()) < 1e-3f);
    // Low-Shelf +6 dB bei 1 kHz: Gleichanteil um 6 dB lauter.
    CHECK(dsp(f.mic, R"({"eqOn":true,"bands":[{"t":"lowshelf","f":1000,"g":6,"q":0.707,"on":true}]})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f * 1.99526f) < 5e-3f);
    // EQ aus: wieder unverändert.
    CHECK(dsp(f.mic, R"({"eqOn":false,"bands":[{"t":"lowshelf","f":1000,"g":6,"q":0.707,"on":true}]})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f) < 1e-4f);

    // Kompressor: −6 dB über −18 dB Schwelle bei 4:1, harte Kennlinie → −15 dB.
    CHECK(dsp(f.mic, R"({"compOn":true,"compThr":-18,"compRatio":4,"compKnee":0,"compAtt":1,"compRel":50})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.17783f) < 2e-3f);
    {
        auto ev = parseJson(f.handler.meterEvent(1));
        bool found = false;
        for (const auto& m : ev.value->find("m")->asArray())
            if (m.getString("n") == f.mic) { found = true; CHECK(std::fabs(*m.getNumber("gc") - 9.0) < 0.2); }
        CHECK(found);
    }
    // Make-up +3 dB.
    CHECK(dsp(f.mic, R"({"compOn":true,"compThr":-18,"compRatio":4,"compKnee":0,"compAtt":1,"compRel":50,"compMakeup":3})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.17783f * 1.41254f) < 3e-3f);

    // Gate: Schwelle über dem Signal → zu (−20 dB Range), darunter → offen.
    CHECK(dsp(f.mic, R"({"gateOn":true,"gateThr":-3,"gateRange":20,"gateHold":0,"gateRel":10})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.05f) < 2e-3f);
    CHECK(dsp(f.mic, R"({"gateOn":true,"gateThr":-20,"gateRange":20})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f) < 2e-3f);

    // Ducking: Gruppe wird um 12 dB abgesenkt, solange das Mic (Sidechain) über −35 dB liegt.
    CHECK(dsp(f.mic, "{}").getBool("ok") == true);
    CHECK(dsp(f.grp, R"({"duckOn":true,"duckSrc":")" + f.mic + R"(","duckThr":-35,"duckAmt":-12,"duckAtt":5,"duckRel":50})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f * 0.25119f) < 3e-3f);
    // Eigene Quelle wird ignoriert (kein Selbst-Ducking).
    CHECK(dsp(f.grp, R"({"duckOn":true,"duckSrc":")" + f.grp + R"(","duckAmt":-12})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f) < 3e-3f);

    // Limiter (nach dem Fader): 0,5 (−6 dB) mit Schwelle −12 dB → 0,2512, Absenkung 6 dB gemeldet; aus → wieder 0,5.
    CHECK(dsp(f.grp, "{}").getBool("ok") == true);
    CHECK(dsp(f.mic, R"({"limOn":true,"limThr":-12,"limRel":20})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.25119f) < 2e-3f);
    {
        auto ev = parseJson(f.handler.meterEvent(2));
        for (const auto& m : ev.value->find("m")->asArray())
            if (m.getString("n") == f.mic) CHECK(std::fabs(m.getNumber("gl").value_or(0) - 6.0) < 0.2);
    }
    // Fader +6 dB: trotzdem nicht lauter als die Grenze
    CHECK(f.call(R"({"v":1,"id":2,"cmd":"setFader","node":")" + f.mic + R"(","db":6})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.25119f) < 2e-3f);
    CHECK(f.call(R"({"v":1,"id":2,"cmd":"setFader","node":")" + f.mic + R"(","db":0})").getBool("ok") == true);
    CHECK(dsp(f.mic, R"({"limOn":false})").getBool("ok") == true);
    CHECK(std::fabs(settle() - 0.5f) < 2e-3f);

    // DSP im Graphen übersteht applyGraph; Unsinn wird begrenzt bzw. abgelehnt.
    CHECK(dsp(f.mic, R"({"compOn":true,"compThr":-999,"compRatio":0})").getBool("ok") == true);
    CHECK(std::isfinite(settle()));
    CHECK(f.call(R"({"v":1,"id":9,"cmd":"setDsp","node":")" + f.mic + R"(","dsp":5})").find("error") != nullptr);
    CHECK(f.call(R"({"v":1,"id":9,"cmd":"setDsp","node":")" + Uuid::generate().toString() + R"(","dsp":{}})").find("error") != nullptr);
}

namespace {
std::vector<float> readWavFloats(const std::filesystem::path& p) {
    std::vector<float> out;
    std::FILE* f = std::fopen(p.string().c_str(), "rb");
    if (!f) return out;
    std::fseek(f, 0, SEEK_END);
    const long size = std::ftell(f);
    if (size > 58) {
        out.resize(static_cast<std::size_t>(size - 58) / 4);
        std::fseek(f, 58, SEEK_SET);
        if (std::fread(out.data(), 4, out.size(), f) != out.size()) out.clear();
    }
    std::fclose(f);
    return out;
}
}  // namespace

TEST_CASE("Aufnahme: Mehrspur je Kanal, vor/nach Fader, Ordner/Dateinamen, Stop liefert Dateien, Fehlerfälle") {
    Fixture f;  // Mic: Gleichanteil 0,5; Fader −6 dB
    CHECK(f.call(f.graph()).getBool("ok") == true);
    CHECK(f.call(R"({"v":1,"id":2,"cmd":"setFader","node":")" + f.mic + R"(","db":-6})").getBool("ok") == true);
    f.run(20);
    const auto dir = std::filesystem::temp_directory_path() / ("gas-rec-test-" + Uuid::generate().toString());
    auto dirStr = dir.string();
    for (auto& c : dirStr) if (c == '\\') c = '/';
    auto start = f.call(R"({"v":1,"id":3,"cmd":"startRecording","folder":")" + dirStr + R"(","session":"Test: 1","tracks":[{"node":")" + f.mic +
                        R"(","name":"Mic 1"},{"node":")" + f.grp + R"(","name":"Mikro/Gruppe"}]})");
    CHECK(start.getBool("ok") == true);
    CHECK(f.call(R"({"v":1,"id":3,"cmd":"startRecording","folder":")" + dirStr + R"(","tracks":[]})").find("error") != nullptr);  // läuft schon
    {
        auto ev = parseJson(f.handler.meterEvent(1));
        CHECK(ev.value->getNumber("rec").value_or(-1) >= 0);
    }
    f.run(40);  // 40 × 256 Frames
    std::this_thread::sleep_for(std::chrono::milliseconds(60));
    auto stop = f.call(R"({"v":1,"id":4,"cmd":"stopRecording"})");
    CHECK(stop.getBool("ok") == true);
    CHECK(stop.getNumber("dropped") == 0.0);
    const Json* files = stop.find("files");
    CHECK(files != nullptr && files->asArray().size() == 2);
    const auto micFile = dir / "Test_ 1" / "01 Mic 1.wav";
    const auto grpFile = dir / "Test_ 1" / "02 Mikro_Gruppe.wav";
    CHECK(std::filesystem::exists(micFile));
    CHECK(std::filesystem::exists(grpFile));
    auto mic = readWavFloats(micFile);
    CHECK(mic.size() == 40u * 256u * 2u);
    // vor dem Fader: unverändert 0,5 trotz Fader −6 dB
    CHECK(!mic.empty() && std::fabs(mic.back() - 0.5f) < 1e-4f && std::fabs(mic[mic.size() - 2] - 0.5f) < 1e-4f);
    CHECK(f.call(R"({"v":1,"id":5,"cmd":"stopRecording"})").find("error") != nullptr);  // nichts läuft
    CHECK(parseJson(f.handler.meterEvent(2)).value->getNumber("rec").value_or(0) < 0);

    // nach dem Fader: −6 dB
    auto s2 = f.call(R"({"v":1,"id":6,"cmd":"startRecording","folder":")" + dirStr + R"(","session":"Post","tap":"post-fader","tracks":[{"node":")" + f.mic + R"("}]})");
    CHECK(s2.getBool("ok") == true);
    f.run(10);
    CHECK(f.call(R"({"v":1,"id":7,"cmd":"stopRecording"})").getBool("ok") == true);
    auto post = readWavFloats(dir / "Post" / "01 Mic 1.wav");
    CHECK(!post.empty() && std::fabs(post.back() - 0.5f * 0.50119f) < 2e-3f);

    // Fehler: unbekannter Kanal, fehlender Ordner
    CHECK(f.call(R"({"v":1,"id":8,"cmd":"startRecording","folder":")" + dirStr + R"(","tracks":[{"node":")" + Uuid::generate().toString() + R"("}]})").find("error") != nullptr);
    CHECK(f.call(R"({"v":1,"id":9,"cmd":"startRecording","tracks":[{"node":")" + f.mic + R"("}]})").find("error") != nullptr);
    std::error_code ec;
    std::filesystem::remove_all(dir, ec);
}

TEST_CASE("Aufnahme: große Dateien werden vor der Grenze in Teile aufgeteilt, Stop ohne laufende Engine blockiert nicht") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    const auto dir = std::filesystem::temp_directory_path() / ("gas-rec-split-" + Uuid::generate().toString());
    gdl::ipc::Recorder rec(f.engine);
    rec.splitBytes = 256 * 2 * 4 * 10;  // 10 Blöcke je Teil
    std::string err;
    CHECK(rec.start(dir, "Split", {{*Uuid::parse(f.mic), "Mic"}}, TapPoint::PreFader, 48000, err));
    for (int i = 0; i < 35; ++i) { f.run(1); std::this_thread::sleep_for(std::chrono::milliseconds(2)); }
    auto r = rec.stop();
    CHECK(r.files.size() >= 3);
    std::size_t total = 0;
    for (const auto& p : r.files) total += readWavFloats(p).size();
    CHECK(total == 35u * 256u * 2u);
    CHECK(!r.writeError);
    CHECK(gdl::ipc::Recorder::sanitize("a<b>:c?") == "a_b__c_");
    CHECK(gdl::ipc::Recorder::sanitize("  ") == "Spur");
    std::error_code ec;
    std::filesystem::remove_all(dir, ec);
}

TEST_CASE("Signal: Ducking blendet linear über Attack/Release und hält nach dem letzten Signal (Hold)") {
    Fixture f;  // 48 kHz, Blöcke à 256 Samples
    CHECK(f.call(f.graph()).getBool("ok") == true);
    f.run(4);
    auto dsp = [&](const std::string& body) {
        return f.call(R"({"v":1,"id":9,"cmd":"setDsp","node":")" + f.grp + R"(","dsp":)" + body + "}").getBool("ok") == true;
    };
    auto gd = [&] {  // Absenkung im zuletzt gelaufenen Block
        double v = -1;
        const auto ev = parseJson(f.handler.meterEvent(1));
        for (const auto& m : ev.value->find("m")->asArray())
            if (m.getString("n") == f.grp) v = m.getNumber("gd").value_or(0);
        return v;
    };
    auto block = [&] { (void)gd(); f.run(1); return gd(); };
    auto trim = [&](int db) {
        return f.call(R"({"v":1,"id":3,"cmd":"setTrim","node":")" + f.mic + R"(","db":)" + std::to_string(db) + "}").getBool("ok") == true;
    };
    // Attack 100 ms = 4800 Samples für die vollen 12 dB → nach 2560 Samples ≈ 6,4 dB.
    CHECK(dsp(R"({"duckOn":true,"duckSrc":")" + f.mic + R"(","duckThr":-20,"duckAmt":-12,"duckAtt":100,"duckRel":200,"duckHold":0})"));
    f.run(9);
    const double half = block();
    CHECK(half > 5.0);
    CHECK(half < 7.6);
    f.run(20);
    CHECK(std::fabs(block() - 12.0) < 0.1);
    // Quelle leise (Trim −24 → −30 dB < Schwelle −20), ohne Hold: Release 200 ms (9600 Samples) → nach 10 Blöcken ≈ 12 − 3,2 dB.
    CHECK(trim(-24));
    f.run(10);
    const double rel = block();
    CHECK(rel < 11.0);
    CHECK(rel > 7.5);
    // Mit Hold 500 ms bleibt es nach dem Verstummen noch unten.
    CHECK(trim(0));
    CHECK(dsp(R"({"duckOn":true,"duckSrc":")" + f.mic + R"(","duckThr":-20,"duckAmt":-12,"duckAtt":10,"duckRel":50,"duckHold":500})"));
    f.run(30);
    CHECK(trim(-24));
    f.run(40);  // 213 ms
    CHECK(std::fabs(block() - 12.0) < 0.1);
    f.run(80);  // 640 ms > 500 ms Hold + 50 ms Release
    CHECK(block() < 0.5);
}

TEST_CASE("Signal: Stimmenverzerrer – Tonhöhe, Roboter, Funk, Mischung, An/Aus") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    // Sinus 300 Hz am Eingang (fortlaufende Phase über die Blöcke)
    double ph = 0;
    std::vector<float> rec;
    auto runSine = [&](int blocks, double hz, bool keep) {
        ProcessIo io{f.ip.data(), 1, f.op.data(), 1, 256};
        for (int b = 0; b < blocks; ++b) {
            for (std::size_t i = 0; i < 256; ++i) {
                f.in[0][i] = f.in[1][i] = static_cast<float>(0.5 * std::sin(ph));
                ph += 2 * 3.14159265358979 * hz / 48000.0;
            }
            f.engine.process(io);
            if (keep) rec.insert(rec.end(), f.out[0].begin(), f.out[0].end());
        }
    };
    // Grundfrequenz über Nulldurchgänge zählen
    auto freq = [&] {
        int z = 0;
        for (std::size_t i = 1; i < rec.size(); ++i)
            if ((rec[i - 1] < 0) != (rec[i] < 0)) ++z;
        return z / 2.0 / (static_cast<double>(rec.size()) / 48000.0);
    };
    auto dsp = [&](const std::string& body) {
        return f.call(R"({"v":1,"id":9,"cmd":"setDsp","node":")" + f.mic + R"(","dsp":)" + body + "}").getBool("ok") == true;
    };
    runSine(20, 300, false);
    runSine(80, 300, true);
    CHECK(std::fabs(freq() - 300) < 5);
    // +12 Halbtöne → 600 Hz, −12 → 150 Hz
    CHECK(dsp(R"({"voxOn":true,"voxPitch":12})"));
    runSine(20, 300, false); rec.clear();
    runSine(80, 300, true);
    CHECK(std::fabs(freq() - 600) < 25);
    CHECK(dsp(R"({"voxOn":true,"voxPitch":-12})"));
    runSine(20, 300, false); rec.clear();
    runSine(80, 300, true);
    CHECK(std::fabs(freq() - 150) < 12);
    // Pegel bleibt ungefähr erhalten (Überblendung summiert auf 1)
    float pk = 0;
    for (float x : rec) pk = std::max(pk, std::fabs(x));
    CHECK(pk > 0.3f);
    CHECK(pk < 0.65f);
    // Mischung 0 = trocken
    CHECK(dsp(R"({"voxOn":true,"voxPitch":-12,"voxMix":0})"));
    runSine(20, 300, false); rec.clear();
    runSine(80, 300, true);
    CHECK(std::fabs(freq() - 300) < 5);
    // Roboter 100 Hz voll: 300 Hz × Sinus 100 Hz → Seitenbänder 200 und 400 Hz, kein 300-Hz-Anteil mehr
    CHECK(dsp(R"({"voxOn":true,"voxRobot":100,"voxRobotMix":1})"));
    runSine(20, 300, false); rec.clear();
    runSine(96, 300, true);
    auto goertzel = [&](double hz) {
        double s1 = 0, s2 = 0, k = 2 * std::cos(2 * 3.14159265358979 * hz / 48000.0);
        for (float x : rec) { const double s0 = x + k * s1 - s2; s2 = s1; s1 = s0; }
        return std::sqrt(s1 * s1 + s2 * s2 - k * s1 * s2) / static_cast<double>(rec.size());
    };
    CHECK(goertzel(200) > 10 * goertzel(300));
    CHECK(goertzel(400) > 10 * goertzel(300));
    // Funk: 100 Hz wird stark gedämpft (Bandpass 400–3000 Hz)
    CHECK(dsp(R"({"voxOn":true,"voxRadio":true})"));
    runSine(20, 100, false); rec.clear();
    runSine(40, 100, true);
    pk = 0;
    for (float x : rec) pk = std::max(pk, std::fabs(x));
    CHECK(pk < 0.15f);
    // Aus: wieder unverändert
    CHECK(dsp(R"({"voxOn":false,"voxRadio":true,"voxPitch":7})"));
    runSine(20, 300, false); rec.clear();
    runSine(80, 300, true);
    CHECK(std::fabs(freq() - 300) < 5);
}

TEST_CASE("Signal: Piep-Tongenerator auf der Gruppe und Lautheit (LUFS) am Ausgang") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    for (auto& v : f.in) std::fill(v.begin(), v.end(), 0.0f);  // Eingang still
    CHECK(f.call(R"({"v":1,"id":2,"cmd":"setMute","node":")" + f.mic + R"(","mute":true})").getBool("ok") == true);
    f.run(20);
    (void)f.handler.meterEvent(1);
    // Ton −20 dBFS, 1 kHz auf der Gruppe
    CHECK(f.call(R"({"v":1,"id":3,"cmd":"setDsp","node":")" + f.grp + R"(","dsp":{"toneOn":true,"toneHz":1000,"toneDb":-20}})").getBool("ok") == true);
    f.run(20);
    (void)f.handler.meterEvent(2);  // Einblendung verwerfen
    f.run(80);
    float pk = 0;
    for (float x : f.out[0]) pk = std::max(pk, std::fabs(x));
    CHECK(std::fabs(20 * std::log10(pk) + 20) < 0.5);
    auto ev = parseJson(f.handler.meterEvent(3));
    CHECK(ev.value.has_value());
    double k = 0, kGroup = 1;
    for (const auto& m : ev.value->find("m")->asArray()) {
        if (m.getString("n") == f.master) k = m.getNumber("k").value_or(0);
        if (m.getString("n") == f.grp && m.getNumber("k")) kGroup = 0;
    }
    // 1-kHz-Sinus −20 dBFS auf beiden Kanälen ≈ −20 LUFS (BS.1770), Gruppen bekommen keine Lautheit
    CHECK(std::fabs(k + 20.0) < 0.5);
    CHECK(kGroup == 1);
    // Aus: weich ausgeblendet, dann still und keine Lautheit mehr
    CHECK(f.call(R"({"v":1,"id":4,"cmd":"setDsp","node":")" + f.grp + R"(","dsp":{"toneOn":false}})").getBool("ok") == true);
    f.run(40);
    (void)f.handler.meterEvent(4);
    f.run(10);
    pk = 0;
    for (float x : f.out[0]) pk = std::max(pk, std::fabs(x));
    CHECK(pk < 1e-6f);
    ev = parseJson(f.handler.meterEvent(5));
    bool hasK = false;
    for (const auto& m : ev.value->find("m")->asArray())
        if (m.getString("n") == f.master && m.getNumber("k")) hasK = true;
    CHECK(!hasK);
}

TEST_CASE("Signal: Limiter nach dem Send-Pegel – Send lauter ziehen geht nicht über die Grenze") {
    Fixture f;
    std::string g = f.graph();
    const std::string tap = R"("tap":"post-fader"})";
    g.replace(g.find(tap), tap.size(), R"("tap":"post-fader","gainDb":12})");
    CHECK(f.call(g).getBool("ok") == true);
    f.run(20);
    CHECK(f.out[0].back() > 1.5f);  // 0,5 · +12 dB ≈ 2,0: ohne Grenze lauter
    g = f.graph();
    g.replace(g.find(tap), tap.size(), R"("tap":"post-fader","gainDb":12,"limitDb":-20})");
    CHECK(f.call(g).getBool("ok") == true);
    f.run(40);
    CHECK(std::fabs(f.out[0].back() - 0.1f) < 0.005f);  // −20 dBFS
    CHECK(std::fabs(f.out[1].back() - 0.1f) < 0.005f);
    // leiser als die Grenze: Limiter greift nicht
    g = f.graph();
    g.replace(g.find(tap), tap.size(), R"("tap":"post-fader","gainDb":-26,"limitDb":-20})");
    CHECK(f.call(g).getBool("ok") == true);
    f.run(40);
    CHECK(std::fabs(f.out[0].back() - 0.5f * std::pow(10.0f, -26.0f / 20.0f)) < 0.002f);
}

namespace {
std::vector<std::uint8_t> readAll(const std::filesystem::path& p) {
    std::ifstream i(p, std::ios::binary);
    return std::vector<std::uint8_t>((std::istreambuf_iterator<char>(i)), std::istreambuf_iterator<char>());
}
std::uint32_t le32(const std::vector<std::uint8_t>& b, std::size_t o) {
    return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (static_cast<std::uint32_t>(b[o + 3]) << 24);
}
std::uint64_t flacTotal(const std::vector<std::uint8_t>& b) {
    std::uint64_t packed = 0;
    for (int i = 0; i < 8; ++i) packed = (packed << 8) | b[18 + i];
    return packed & 0xFFFFFFFFFull;
}
}  // namespace

TEST_CASE("Aufnahme: Formate WAV 24/16 Bit und FLAC, unbekanntes Format, MP3 ohne Encoder") {
    Fixture f;  // Mic: Gleichanteil 0,5
    CHECK(f.call(f.graph()).getBool("ok") == true);
    const auto dir = std::filesystem::temp_directory_path() / ("gas-rec-fmt-" + Uuid::generate().toString());
    auto dirStr = dir.string();
    for (auto& c : dirStr) if (c == '\\') c = '/';
    auto rec = [&](const std::string& fmt, const std::string& session) {
        auto s = f.call(R"({"v":1,"id":3,"cmd":"startRecording","folder":")" + dirStr + R"(","session":")" + session + R"(","format":")" + fmt +
                        R"(","tracks":[{"node":")" + f.mic + R"(","name":"Mic"}]})");
        if (s.getBool("ok") != true) return s;
        f.run(40);
        std::this_thread::sleep_for(std::chrono::milliseconds(60));
        return f.call(R"({"v":1,"id":4,"cmd":"stopRecording"})");
    };
    CHECK(rec("wav24", "W24").getBool("ok") == true);
    auto w24 = readAll(dir / "W24" / "01 Mic.wav");
    CHECK(w24.size() == 44u + 40u * 256u * 2u * 3u);
    CHECK(le32(w24, 40) == 40u * 256u * 2u * 3u);                   // data-Größe
    CHECK(w24.size() > 50 && w24[34] == 24 && w24[20] == 1);         // PCM, 24 Bit
    const std::int32_t v = static_cast<std::int32_t>((w24[w24.size() - 3] << 8) | (w24[w24.size() - 2] << 16) | (static_cast<std::uint32_t>(w24.back()) << 24)) >> 8;
    CHECK(std::abs(v - 4194304) <= 1);                               // 0,5 · 2^23
    CHECK(rec("wav16", "W16").getBool("ok") == true);
    auto w16 = readAll(dir / "W16" / "01 Mic.wav");
    CHECK(w16.size() == 44u + 40u * 256u * 2u * 2u && w16[34] == 16);
    auto fl = rec("flac", "FL");
    CHECK(fl.getBool("ok") == true);
    CHECK(fl.find("files")->asArray()[0].asString().ends_with("01 Mic.flac"));
    auto flac = readAll(dir / "FL" / "01 Mic.flac");
    CHECK(flac.size() > 42 && std::string(flac.begin(), flac.begin() + 4) == "fLaC");
    CHECK(flacTotal(flac) == 40u * 256u);
    CHECK(flac.size() < 40u * 256u * 2u * 3u / 4u);                  // Gleichanteil: stark komprimiert
    CHECK(!std::filesystem::exists(dir / "FL" / gdl::ipc::Recorder::kMarkerName));  // sauber beendet: kein Merker
    CHECK(rec("ogg", "X").find("error")->getString("code") == "BAD_REQUEST");
#ifndef _WIN32
    CHECK(rec("mp3", "M").find("error")->getString("code") == "RECORD_FAILED");
#endif
    std::error_code ec;
    std::filesystem::remove_all(dir, ec);
}

TEST_CASE("Aufnahme: Absturz während der Aufnahme – WAV und FLAC werden beim nächsten Start gerettet") {
    for (const auto format : {gdl::ipc::RecordFormat::Wav24, gdl::ipc::RecordFormat::Flac, gdl::ipc::RecordFormat::Wav32f}) {
        Fixture f;
        CHECK(f.call(f.graph()).getBool("ok") == true);
        const auto base = std::filesystem::temp_directory_path() / ("gas-rec-crash-" + Uuid::generate().toString());
        gdl::ipc::Recorder rec(f.engine);
        rec.checkpointEvery = std::chrono::milliseconds(20);
        rec.stateFile = base / "state" / "aufnahme-aktiv.txt";
        std::string err;
        CHECK(rec.start(base / "rec", "Live", {{*Uuid::parse(f.mic), "Mic"}}, TapPoint::PreFader, 48000, err, format));
        CHECK(std::filesystem::exists(rec.stateFile));
        CHECK(std::filesystem::exists(base / "rec" / "Live" / gdl::ipc::Recorder::kMarkerName));
        for (int i = 0; i < 60; ++i) { f.run(1); std::this_thread::sleep_for(std::chrono::milliseconds(2)); }  // > 3 FLAC-Blöcke
        std::this_thread::sleep_for(std::chrono::milliseconds(80));
        // „Absturz“: Zustand der offenen Dateien so kopieren, wie er jetzt auf der Platte liegt
        const auto crashed = base / "crash";
        std::filesystem::copy(base / "rec" / "Live", crashed, std::filesystem::copy_options::recursive);
        const auto crashState = base / "crash-state.txt";
        {
            std::ofstream o(crashState, std::ios::binary);
            auto u = crashed.u8string();
            o << std::string(u.begin(), u.end());
        }
        rec.stop();
        CHECK(!std::filesystem::exists(rec.stateFile));  // sauber beendet
        auto rep = gdl::ipc::Recorder::recover(crashState);
        CHECK(rep.has_value());
        if (!rep) continue;
        CHECK(rep->error.empty());
        CHECK(rep->files.size() == 1);
        CHECK(rep->seconds > 0.0);
        CHECK(!std::filesystem::exists(crashState));
        CHECK(!std::filesystem::exists(crashed / gdl::ipc::Recorder::kMarkerName));
        auto b = readAll(rep->files.at(0));
        if (format == gdl::ipc::RecordFormat::Flac) {
            CHECK(flacTotal(b) >= 4096u && flacTotal(b) % 4096u == 0);  // nur ganze Blöcke bis zum Sicherungspunkt
        } else {
            const std::size_t hdr = format == gdl::ipc::RecordFormat::Wav24 ? 44 : 58;
            const std::size_t frame = format == gdl::ipc::RecordFormat::Wav24 ? 6 : 8;
            CHECK(le32(b, 4) == b.size() - 8 - (b.size() - hdr) % frame);
            CHECK(le32(b, hdr - 4) == (b.size() - hdr) / frame * frame);
            CHECK((b.size() - hdr) / frame >= 50u * 256u);  // fast alles da
        }
        CHECK(!gdl::ipc::Recorder::recover(crashState).has_value());  // zweiter Start: nichts mehr zu tun
        std::error_code ec;
        std::filesystem::remove_all(base, ec);
    }
}

TEST_CASE("Aufnahme: Rettungsmeldung kommt genau einmal mit dem Meter-Ereignis") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    f.handler.setRecoveryNote(Json(Json::Object{{"dir", "C:/x"}, {"files", 2}, {"seconds", 12.5}, {"error", ""}}));
    auto e1 = parseJson(f.handler.meterEvent(1));
    CHECK(e1.value->find("recovered") != nullptr && e1.value->find("recovered")->getNumber("files") == 2.0);
    auto e2 = parseJson(f.handler.meterEvent(2));
    CHECK(e2.value->find("recovered") == nullptr);
    CHECK(e2.value->getNumber("conv") == 0.0);
}

TEST_CASE("Aufnahme: Marker landen sofort in Marker.txt/.csv und beim Abschluss als Cue-Punkte in der WAV") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    const auto base = std::filesystem::temp_directory_path() / ("gas-rec-marker-" + Uuid::generate().toString());
    gdl::ipc::Recorder rec(f.engine);
    std::string err;
    CHECK(rec.start(base, "Show", {{*Uuid::parse(f.mic), "Mic"}}, TapPoint::PreFader, 48000, err, gdl::ipc::RecordFormat::Wav24));
    CHECK(!rec.addMarker("zu früh").has_value() == false);  // läuft schon: Marker bei 0 s erlaubt
    f.run(20);
    std::this_thread::sleep_for(std::chrono::milliseconds(80));
    auto m = rec.addMarker("Intro;\tEnde");
    CHECK(m.has_value());
    if (m) {
        CHECK(m->index == 2);
        CHECK(std::abs(m->seconds - 20.0 * 256 / 48000) < 0.002);
        CHECK(m->label == "Intro  Ende");  // Trenner entfernt
    }
    // schon vor dem Stopp gesichert
    auto txt = readAll(base / "Show" / "Marker.txt");
    CHECK(std::count(txt.begin(), txt.end(), '\n') == 2);
    f.run(10);
    std::this_thread::sleep_for(std::chrono::milliseconds(60));
    CHECK(rec.addMarker("").value().label == "Marker 3");
    auto r = rec.stop();
    CHECK(r.markers == 3);
    auto csv = readAll(base / "Show" / "Marker.csv");
    const std::string c(csv.begin(), csv.end());
    CHECK(c.find("Nr;Zeit;Sekunden;Name") == 0);
    CHECK(c.find("2;00:00:00.107;0.107;Intro  Ende") != std::string::npos);
    auto wav = readAll(base / "Show" / "01 Mic.wav");
    const std::string w(wav.begin(), wav.end());
    CHECK(le32(wav, 4) == wav.size() - 8);                 // RIFF-Größe deckt die Cue-Chunks ab
    CHECK(le32(wav, 40) == 30u * 256u * 2u * 3u);          // data unverändert
    const auto cue = w.find("cue ");
    CHECK(cue == 44u + 30u * 256u * 2u * 3u);              // direkt hinter den Audiodaten
    if (cue != std::string::npos) {
        CHECK(le32(wav, cue + 8) == 3u);                   // drei Cue-Punkte
        CHECK(le32(wav, cue + 12 + 24 + 4) == 20u * 256u); // Position des zweiten Markers
    }
    CHECK(w.find("adtl") != std::string::npos);
    CHECK(w.find("Intro  Ende") != std::string::npos);
    CHECK(gdl::engine::WavWriter::repair(base / "Show" / "01 Mic.wav") == 30 * 256);  // bleibt lesbar
    std::error_code ec;
    std::filesystem::remove_all(base, ec);
}

TEST_CASE("Aufnahme: zu wenig Speicherplatz – Start verweigert, während der Aufnahme gesichert und gemeldet") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    const auto base = std::filesystem::temp_directory_path() / ("gas-rec-disk-" + Uuid::generate().toString());
    gdl::ipc::Recorder rec(f.engine);
    rec.checkpointEvery = std::chrono::milliseconds(20);
    rec.fakeFreeBytes = 150ull * 1024 * 1024;  // unter der Reserve
    std::string err;
    CHECK(!rec.start(base, "Voll", {{*Uuid::parse(f.mic), "Mic"}}, TapPoint::PreFader, 48000, err, gdl::ipc::RecordFormat::Wav32f));
    CHECK(err.find("Zu wenig Speicherplatz") == 0);
    rec.fakeFreeBytes = 10ull * 1024 * 1024 * 1024;
    CHECK(rec.start(base, "Voll", {{*Uuid::parse(f.mic), "Mic"}}, TapPoint::PreFader, 48000, err, gdl::ipc::RecordFormat::Wav32f));
    f.run(5);
    std::this_thread::sleep_for(std::chrono::milliseconds(80));
    CHECK(rec.remainingSeconds() > 1000.0);  // 10 GB bei 384 kB/s
    CHECK(!rec.diskFull());
    rec.fakeFreeBytes = 100ull * 1024 * 1024;
    for (int i = 0; i < 50 && !rec.diskFull(); ++i) std::this_thread::sleep_for(std::chrono::milliseconds(10));
    CHECK(rec.diskFull());
    CHECK(rec.remainingSeconds() == 0.0);
    auto r = rec.stop();
    CHECK(r.seconds > 0.0);
    CHECK(!r.writeError);
    std::error_code ec;
    std::filesystem::remove_all(base, ec);
}

namespace {
// Testklang: Mono-WAV mit 24 kHz, Gleichanteil 0,25 (prüft Kanal- und Ratenwandlung)
std::filesystem::path makeClip(const std::filesystem::path& dir, const std::string& name, std::size_t frames24k) {
    std::filesystem::create_directories(dir);
    const auto p = dir / name;
    gdl::engine::WavWriter w;
    w.open(p, 24000, 1, gdl::engine::WavSampleFormat::Pcm16);
    std::vector<float> s(frames24k, 0.25f);
    w.write(s);
    w.close();
    return p;
}
float peakOf(const std::vector<float>& v) {
    float m = 0;
    for (float x : v) m = std::max(m, std::abs(x));
    return m;
}
}  // namespace

TEST_CASE("Soundboard: Dekodieren (Mono 24 kHz → Stereo 48 kHz), Einmal, Ein/Aus, Schleife, Halten, Alles stoppen") {
    const auto dir = std::filesystem::temp_directory_path() / ("gas-sb-" + Uuid::generate().toString());
    const auto clipPath = makeClip(dir, "boom.wav", 2400);  // 0,1 s
    std::string err;
    auto clip = gdl::ipc::decodeSoundFile(clipPath, 48000, err);
    CHECK(clip != nullptr);
    if (clip) {
        CHECK(clip->frames >= 4790 && clip->frames <= 4800);
        CHECK(std::abs(clip->data[2000] - 0.25f) < 0.001f);
        CHECK(std::abs(clip->data[2001] - 0.25f) < 0.001f);  // rechts = links
    }
    CHECK(gdl::ipc::decodeSoundFile(dir / "fehlt.wav", 48000, err) == nullptr);
    CHECK(err == "Datei nicht gefunden");

    gdl::ipc::SoundPlayer sp;
    std::vector<float> L(256), R(256);
    auto block = [&] { sp.render(L.data(), R.data(), 256); return peakOf(L); };
    CHECK(block() == 0.0f);  // still ohne Pad
    CHECK(sp.press("a", clipPath, 0.0f, gdl::ipc::PadMode::Once, false, err));
    CHECK(sp.loaded("a"));
    block();  // Einblenden
    CHECK(std::abs(block() - 0.25f) < 0.001f);
    CHECK(sp.playing().size() == 1);
    for (int i = 0; i < 30; ++i) block();  // 0,1 s ist durch
    CHECK(block() == 0.0f);
    CHECK(sp.playing().empty());
    // -6 dB
    sp.press("a", {}, -6.0f, gdl::ipc::PadMode::Once, false, err);
    block();
    CHECK(std::abs(block() - 0.125f) < 0.003f);
    sp.stopAll();
    block(); block();        // 10 ms Ausblenden = 480 Samples ≈ 2 Blöcke
    CHECK(block() == 0.0f);
    // Ein/Aus: zweiter Druck stoppt
    CHECK(sp.press("a", {}, 0.0f, gdl::ipc::PadMode::Toggle, false, err));
    CHECK(!sp.press("a", {}, 0.0f, gdl::ipc::PadMode::Toggle, false, err));
    block(); block();
    CHECK(block() == 0.0f);
    // Schleife läuft über das Ende hinaus
    CHECK(sp.press("a", {}, 0.0f, gdl::ipc::PadMode::Loop, false, err));
    for (int i = 0; i < 60; ++i) block();
    CHECK(block() > 0.2f);
    CHECK(sp.playing().size() == 1 && sp.playing()[0].looping);
    CHECK(!sp.press("a", {}, 0.0f, gdl::ipc::PadMode::Loop, false, err));  // zweiter Druck stoppt
    block(); block();
    CHECK(block() == 0.0f);
    // Halten: Loslassen stoppt
    const auto longClip = makeClip(dir, "lang.wav", 48000);
    CHECK(sp.press("h", longClip, 0.0f, gdl::ipc::PadMode::Hold, false, err));
    for (int i = 0; i < 5; ++i) block();
    CHECK(block() > 0.2f);
    sp.release("h");
    block(); block();
    CHECK(block() == 0.0f);
    // Exklusiv stoppt andere Pads; zwei Pads gleichzeitig addieren sich
    sp.press("h", {}, 0.0f, gdl::ipc::PadMode::Once, false, err);
    sp.press("x", longClip, 0.0f, gdl::ipc::PadMode::Once, false, err);
    block(); block();
    CHECK(std::abs(block() - 0.5f) < 0.002f);
    sp.press("x", {}, 0.0f, gdl::ipc::PadMode::Once, true, err);
    block(); block(); block();
    CHECK(std::abs(block() - 0.25f) < 0.002f);
    // Speichergrenze
    sp.memoryLimit = 1000;
    CHECK(!sp.load("big", longClip, err));
    CHECK(err.find("Speicher voll") != std::string::npos);
    std::error_code ec;
    std::filesystem::remove_all(dir, ec);
}

TEST_CASE("Soundboard: Befehle über das Protokoll und Spielstand im Meter-Ereignis") {
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    CHECK(f.call(R"({"v":1,"id":2,"cmd":"sbStopAll"})").find("error")->getString("code") == "NO_SOUNDBOARD");
    f.handler.soundPlayer = std::make_shared<gdl::ipc::SoundPlayer>();
    const auto dir = std::filesystem::temp_directory_path() / ("gas-sb2-" + Uuid::generate().toString());
    auto p = makeClip(dir, "pad.wav", 48000).string();
    for (auto& c : p) if (c == '\\') c = '/';
    auto r = f.call(R"({"v":1,"id":3,"cmd":"sbPress","pad":"p1","mode":"loop","gainDb":-3,"path":")" + p + R"("})");
    CHECK(r.getBool("ok") == true);
    CHECK(r.getBool("playing") == true);
    std::vector<float> L(256), R(256);
    f.handler.soundPlayer->render(L.data(), R.data(), 256);
    const auto ev = f.handler.meterEvent(1);
    CHECK(ev.find(R"("sb":[{"p":"p1")") != std::string::npos);
    CHECK(f.call(R"({"v":1,"id":4,"cmd":"sbPress","pad":"p1","mode":"bogus"})").find("error")->getString("code") == "BAD_REQUEST");
    CHECK(f.call(R"({"v":1,"id":5,"cmd":"sbPress","pad":"leer","mode":"once"})").find("error")->getString("code") == "SOUND_FAILED");
    CHECK(f.call(R"({"v":1,"id":6,"cmd":"sbLoad","pad":"p2","path":"/gibt/es/nicht.wav"})").find("error")->getString("code") == "SOUND_FAILED");
    CHECK(f.call(R"({"v":1,"id":7,"cmd":"sbStop","pad":"p1"})").getBool("ok") == true);
    for (int i = 0; i < 3; ++i) f.handler.soundPlayer->render(L.data(), R.data(), 256);
    CHECK(f.handler.meterEvent(2).find("\"sb\"") == std::string::npos);
    CHECK(f.call(R"({"v":1,"id":8,"cmd":"sbUnload","pad":"p1"})").getBool("ok") == true);
    CHECK(!f.handler.soundPlayer->loaded("p1"));
    std::error_code ec;
    std::filesystem::remove_all(dir, ec);
}

TEST_CASE("VST3: Plugin suchen, in den Kanal laden, Zustand, Überbrücken, Entfernen (ADelay aus dem SDK)") {
    const char* dirEnv = std::getenv("GAS_TEST_VST3_DIR");  // Ordner mit adelay.vst3 (ohne: Test übersprungen)
    if (!dirEnv || !std::filesystem::exists(std::filesystem::path(dirEnv) / "adelay.vst3")) {
        std::printf("    (übersprungen: GAS_TEST_VST3_DIR nicht gesetzt)\n");
        return;
    }
    Fixture f;
    CHECK(f.call(f.graph()).getBool("ok") == true);
    CHECK(f.call(R"({"v":1,"id":2,"cmd":"vstScan"})").find("error")->getString("code") == "NO_VST");
    f.handler.vst = std::make_shared<gdl::vst::Manager>(f.engine, 48000.0, 256);
    f.handler.vstDirs = {std::filesystem::path(dirEnv)};
    auto scan = f.call(R"({"v":1,"id":3,"cmd":"vstScan","rescan":true})");
    CHECK(scan.getBool("ok") == true);
    std::string path, uid;
    for (const auto& p : scan.find("plugins")->asArray())
        if (p.getString("name") == "ADelay") { path = *p.getString("path"); uid = *p.getString("uid"); }
    CHECK(!path.empty() && uid.size() == 32);
    // Ausgang ohne Plugin: Gleichanteil kommt sofort durch
    f.run(2);
    const float direct = f.out[0][100];
    CHECK(direct > 0.1f);
    // Zustand von ADelay: Verzögerung 0,1 s (float) + Bypass (int32) – im GAS-Zustandsformat
    std::string comp(8, '\0');
    const float delay = 0.1f;
    std::memcpy(comp.data(), &delay, 4);
    std::string raw = "GAS-VST3";
    auto put = [&](const std::string& s) { for (int i = 0; i < 4; ++i) raw.push_back(static_cast<char>((s.size() >> (8 * i)) & 0xFF)); raw += s; };
    put(comp);
    put("");
    const auto state = gdl::vst::Manager::base64(raw);
    auto add = f.call(R"({"v":1,"id":4,"cmd":"vstAdd","node":")" + f.mic + R"(","slot":"s1","path":")" + path + R"(","uid":")" + uid + R"(","state":")" + state + R"("})");
    CHECK(add.getBool("ok") == true);
    if (add.getBool("ok") != true) { std::printf("    %s\n", add.dump().c_str()); return; }
    CHECK(add.find("insert")->getString("name") == "ADelay");
    // 0,1 s = 4800 Samples = 18,75 Blöcke: die ersten 18 Blöcke still, danach Signal
    f.run(18);
    CHECK(std::abs(f.out[0][200]) < 1e-6f);
    f.run(2);
    CHECK(std::abs(f.out[0][200] - direct) < 1e-4f);
    // Zustand kommt unverändert zurück
    auto st = f.call(R"({"v":1,"id":5,"cmd":"vstStates"})");
    CHECK(st.find("states")->asArray().size() == 1);
    std::string back;
    CHECK(gdl::vst::Manager::unbase64(*st.find("states")->asArray()[0].getString("state"), back));
    CHECK(back.size() >= 16 && back.compare(0, 8, "GAS-VST3") == 0);
    float savedDelay = 0;
    std::memcpy(&savedDelay, back.data() + 12, 4);
    CHECK(std::abs(savedDelay - 0.1f) < 1e-6f);
    // Überbrücken: Signal wieder sofort, Plugin bleibt geladen
    CHECK(f.call(R"({"v":1,"id":6,"cmd":"vstBypass","node":")" + f.mic + R"(","slot":"s1","bypass":true})").getBool("ok") == true);
    f.run(1);
    CHECK(std::abs(f.out[0][10] - direct) < 1e-4f);
    auto list = f.call(R"({"v":1,"id":7,"cmd":"vstList","node":")" + f.mic + R"("})");
    CHECK(list.find("inserts")->asArray().size() == 1 && list.find("inserts")->asArray()[0].getBool("bypass") == true);
    // Editor gibt es unter Linux nicht – saubere Fehlermeldung statt Absturz
    CHECK(f.call(R"({"v":1,"id":8,"cmd":"vstEditor","node":")" + f.mic + R"(","slot":"s1"})").find("error")->getString("code") == "VST_FAILED");
    // Graph ohne den Kanal: Plugin wird verworfen
    CHECK(f.call(R"({"v":1,"id":9,"cmd":"vstRemove","node":")" + f.mic + R"(","slot":"s1"})").getBool("ok") == true);
    CHECK(f.call(R"({"v":1,"id":10,"cmd":"vstList","node":")" + f.mic + R"("})").find("inserts")->asArray().empty());
    // Fehlerfälle
    CHECK(f.call(R"({"v":1,"id":11,"cmd":"vstAdd","node":")" + f.mic + R"(","slot":"x","path":"/gibt/es/nicht.vst3","uid":")" + uid + R"("})").find("error")->getString("code") == "VST_FAILED");
    CHECK(f.call(R"({"v":1,"id":12,"cmd":"vstAdd","node":")" + Uuid::generate().toString() + R"(","slot":"x","path":"a","uid":"b"})").find("error")->getString("code") == "UNKNOWN_NODE");
    // Wieder laden und Kanal aus dem Graphen nehmen → Plugin weg
    CHECK(f.call(R"({"v":1,"id":13,"cmd":"vstAdd","node":")" + f.mic + R"(","slot":"s2","path":")" + path + R"(","uid":")" + uid + R"("})").getBool("ok") == true);
    f.run(2);
    CHECK(f.call(R"({"v":1,"id":14,"cmd":"applyGraph","nodes":[{"id":")" + f.master + R"(","kind":"master","name":"H","output":"render:default"}],"routes":[]})").getBool("ok") == true);
    CHECK(f.call(R"({"v":1,"id":15,"cmd":"vstListAll"})").find("nodes")->asArray().empty());
    CHECK(gdl::vst::Manager::base64("ab") == "YWI=" && gdl::vst::Manager::base64("abc") == "YWJj");
}
