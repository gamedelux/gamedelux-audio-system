// Signalverarbeitung: Summierung, VCA, Pre/Post-Sends, Gruppen-Mute, Mute-Gruppen,
// Glättung, Planwechsel und Echtzeit-Sicherheit.

#include "alloc_guard.hpp"
#include "rig.hpp"
#include "test_harness.hpp"

#include <cmath>
#include <limits>

using namespace gdltest;

static constexpr double kEps = 1e-5;

TEST_CASE("Mix: zwei Signale werden über Subgroup korrekt summiert") {
    Rig r;
    auto a = r.input("Game", 0);
    auto b = r.input("Music", 1);
    auto g = r.bus(NodeKind::Subgroup, "Media");
    auto m = r.bus(NodeKind::Master, "Master", 0);
    r.route(a, g);
    r.route(b, g);
    r.route(g, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.25f, 0.1f);
    r.dc(1, 0.5f, 0.2f);
    r.run();
    CHECK_NEAR(r.L(0), 0.75, kEps);
    CHECK_NEAR(r.R(0), 0.30, kEps);
}

TEST_CASE("VCA: Verhältnis der Mitglieder bleibt erhalten, Pegel folgt") {
    Rig r;
    auto a = r.input("A", 0);
    auto b = r.input("B", 1);
    auto ma = r.bus(NodeKind::Master, "MA", 0);
    auto mb = r.bus(NodeKind::Master, "MB", 1);
    r.route(a, ma);
    r.route(b, mb);
    r.model.findNode(a)->faderDb = -6.0f;
    VcaDesc v;
    v.id = Uuid::generate();
    v.members = {a, b};
    r.model.vcas.push_back(v);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.dc(1, 0.5f, 0.5f);
    r.run();
    const double ratioBefore = r.L(0) / r.L(1);
    CHECK(r.engine.setVcaGainDb(v.id, -10.0f));
    r.run();
    const double ratioAfter = r.L(0) / r.L(1);
    CHECK_NEAR(ratioAfter, ratioBefore, 1e-5);
    CHECK_NEAR(r.L(1), 0.5 * std::pow(10.0, -10.0 / 20.0), kEps);
    CHECK_NEAR(r.L(0), 0.5 * std::pow(10.0, -16.0 / 20.0), kEps);
}

TEST_CASE("VCA: Mehrfachmitgliedschaft addiert dB, VCA-Mute stummschaltet") {
    Rig r;
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    VcaDesc v1, v2;
    v1.id = Uuid::generate();
    v1.members = {a};
    v1.gainDb = -6.0f;
    v2.id = Uuid::generate();
    v2.members = {a};
    v2.gainDb = -4.0f;
    r.model.vcas = {v1, v2};
    CHECK(r.commit().committed);
    r.dc(0, 1.0f, 1.0f);
    r.run();
    CHECK_NEAR(r.L(0), std::pow(10.0, -10.0 / 20.0), kEps);
    r.engine.setVcaMute(v2.id, true);
    r.run();
    CHECK_NEAR(r.L(0), 0.0, kEps);
}

TEST_CASE("Sends: Pre-Fader bleibt bei Faderänderung stabil, Post-Fader folgt") {
    Rig r;
    auto a = r.input("Mic", 0);
    auto master = r.bus(NodeKind::Master, "Master", 0);
    auto aux = r.bus(NodeKind::Aux, "Monitor", 1);
    r.route(a, master, TapPoint::PostFader);
    r.route(a, aux, TapPoint::PreFader);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.run();
    CHECK_NEAR(r.L(0), 0.5, kEps);
    CHECK_NEAR(r.L(1), 0.5, kEps);
    r.engine.setFaderDb(a, -20.0f);
    r.run();
    CHECK_NEAR(r.L(0), 0.05, kEps);
    CHECK_NEAR(r.L(1), 0.5, kEps);
}

TEST_CASE("Gruppen-Mute isoliert Gruppenausgang, direkter Send des Mitglieds bleibt") {
    Rig r;
    auto a = r.input("Game", 0);
    auto g = r.bus(NodeKind::Subgroup, "Gaming");
    auto master = r.bus(NodeKind::Master, "Master", 0);
    auto aux = r.bus(NodeKind::Aux, "Discord", 1);
    r.route(a, g);
    r.route(g, master);
    r.route(a, aux);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.run();
    CHECK_NEAR(r.L(0), 0.5, kEps);
    r.engine.setMute(g, true);
    r.run();
    CHECK_NEAR(r.L(0), 0.0, kEps);
    CHECK_NEAR(r.L(1), 0.5, kEps);
}

TEST_CASE("Kanal-Mute wirkt auch auf Pre-Fader-Sends (Mikrofon nie versehentlich offen)") {
    Rig r;
    auto mic = r.input("Mic", 0, 1);
    auto stream = r.bus(NodeKind::Master, "Stream", 0);
    r.route(mic, stream, TapPoint::PreFader);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.0f);
    r.run();
    CHECK(r.L(0) > 0.1f);
    r.engine.setMute(mic, true);
    r.run();
    CHECK_NEAR(r.L(0), 0.0, kEps);
}

TEST_CASE("Mute-Gruppe: Aufheben stellt individuelle Mute-Zustände wieder her") {
    Rig r;
    auto a = r.input("A", 0);
    auto b = r.input("B", 1);
    auto ma = r.bus(NodeKind::Master, "MA", 0);
    auto mb = r.bus(NodeKind::Master, "MB", 1);
    r.route(a, ma);
    r.route(b, mb);
    r.model.findNode(a)->mute = true;
    MuteGroupDesc mg;
    mg.id = Uuid::generate();
    mg.members = {a, b};
    r.model.muteGroups.push_back(mg);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.dc(1, 0.5f, 0.5f);
    r.run();
    CHECK_NEAR(r.L(0), 0.0, kEps);
    CHECK_NEAR(r.L(1), 0.5, kEps);
    r.engine.setMuteGroupActive(mg.id, true);
    r.run();
    CHECK_NEAR(r.L(1), 0.0, kEps);
    r.engine.setMuteGroupActive(mg.id, false);
    r.run();
    CHECK_NEAR(r.L(0), 0.0, kEps);
    CHECK_NEAR(r.L(1), 0.5, kEps);
}

TEST_CASE("Mono-Kanal: Equal-Power-Pan in der Mitte (-3 dB je Seite)") {
    Rig r;
    auto mic = r.input("Mic", 0, 1);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(mic, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.9f);  // rechter Kanal wird bei Mono ignoriert
    r.run();
    CHECK_NEAR(r.L(0), 0.5 * 0.70710678, kEps);
    CHECK_NEAR(r.R(0), 0.5 * 0.70710678, kEps);
    r.engine.setPan(mic, -1.0f);
    r.run();
    CHECK_NEAR(r.L(0), 0.5, kEps);
    CHECK_NEAR(r.R(0), 0.0, kEps);
}

TEST_CASE("Trim, Polarität und Fader-Obergrenze +12 dB") {
    Rig r;
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.1f, 0.1f);
    r.engine.setPolarity(a, true);
    r.engine.setTrimDb(a, 6.0206f);
    r.run();
    CHECK_NEAR(r.L(0), -0.2, 1e-4);
    r.engine.setPolarity(a, false);
    r.engine.setTrimDb(a, 0.0f);
    r.engine.setFaderDb(a, 40.0f);
    r.run();
    CHECK_NEAR(r.L(0), 0.1 * std::pow(10.0, 12.0 / 20.0), 1e-4);
}

TEST_CASE("Glättung: Fader-Sprung auf -inf ohne Klick, danach exakt Stille") {
    Rig r(64);
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.run(20);
    r.engine.setFaderDb(a, -std::numeric_limits<float>::infinity());
    float prev = r.L(0);
    float maxStep = 0.0f;
    for (int b = 0; b < 8; ++b) {
        r.run(1);
        for (float v : r.out[0]) {
            maxStep = std::max(maxStep, std::fabs(v - prev));
            prev = v;
        }
    }
    CHECK(maxStep <= 0.5f / 240.0f + 1e-6f);
    CHECK(r.L(0) == 0.0f);
}

TEST_CASE("Robustheit: NaN/Inf am Eingang werden zu Stille und gezählt") {
    Rig r;
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    CHECK(r.commit().committed);
    r.dc(0, std::numeric_limits<float>::quiet_NaN(), std::numeric_limits<float>::infinity());
    r.run();
    bool finite = true;
    for (float v : r.out[0]) finite = finite && std::isfinite(v);
    for (float v : r.out[1]) finite = finite && std::isfinite(v);
    CHECK(finite);
    CHECK(r.engine.stats().nonFiniteSamples > 0);
}

TEST_CASE("Fehlendes Gerät: ungebundener Eingang liefert Stille") {
    Rig r;
    auto a = r.input("Abgezogen", -1);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.run();
    CHECK(r.L(0) == 0.0f);
}

TEST_CASE("Meter: Peak und RMS aus echten Engine-Daten") {
    Rig r;
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.25f);
    r.run(4);
    (void)r.engine.takeMeter(a);  // Einschwingen verwerfen
    r.run(4);
    auto meter = r.engine.takeMeter(a);
    CHECK(meter.has_value());
    CHECK_NEAR(meter->peakL, 0.5, kEps);
    CHECK_NEAR(meter->peakR, 0.25, kEps);
    CHECK_NEAR(meter->rmsL, 0.5, kEps);
    CHECK(meter->sequence > 0);
    CHECK(!r.engine.takeMeter(Uuid::generate()).has_value());
}

TEST_CASE("Blockgröße über Maximum wird intern aufgeteilt, Ergebnis vollständig") {
    Rig r(1000, 256);
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.run(3);
    bool allSet = true;
    for (float v : r.out[0]) allSet = allSet && std::fabs(v - 0.5f) < 1e-5f;
    CHECK(allSet);
    CHECK(r.engine.stats().splitBlocks == 3);
}

TEST_CASE("Planwechsel an Blockgrenze: Fader bleibt, alter Plan wird freigegeben") {
    Rig r;
    auto a = r.input("A", 0);
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, m);
    r.model.findNode(a)->faderDb = -6.0206f;
    CHECK(r.commit().committed);
    r.dc(0, 1.0f, 1.0f);
    r.run();
    CHECK_NEAR(r.L(0), 0.5, 1e-4);
    // Neuer Graph mit zusätzlichem AUX; Kanal behält ID und Pegel.
    auto aux = r.bus(NodeKind::Aux, "Aux", 1);
    r.route(a, aux);
    auto res = r.commit();
    CHECK(res.committed);
    r.run(1);
    CHECK_NEAR(r.out[0].front(), 0.5, 1e-4);  // kein Einbruch am Übergang
    CHECK(r.engine.stats().activeGeneration == res.generation);
    r.run();
    CHECK_NEAR(r.L(1), 0.5, 1e-4);
    r.engine.collectGarbage();
    CHECK(r.engine.stats().planSwaps == 2);
}

TEST_CASE("Echtzeit: process() allokiert nicht, auch nicht beim Planwechsel") {
    Rig r;
    auto a = r.input("A", 0);
    auto g = r.bus(NodeKind::Subgroup, "G");
    auto m = r.bus(NodeKind::Master, "M", 0);
    r.route(a, g);
    r.route(g, m);
    CHECK(r.commit().committed);
    r.dc(0, 0.5f, 0.5f);
    r.run(2);
    r.route(a, r.bus(NodeKind::Aux, "Aux", 1), TapPoint::PreFader);
    CHECK(r.commit().committed);  // Steuer-Thread darf allokieren
    long allocations = 0;
    {
        AllocationScope scope;
        r.run(16);
        allocations = scope.count();
    }
    CHECK(allocations == 0);
    CHECK_NEAR(r.L(1), 0.5, kEps);
}

TEST_CASE("Slots: viele Commits mit Löschen erschöpfen die Bank nicht") {
    Rig r;
    auto m = r.bus(NodeKind::Master, "M", 0);
    for (int i = 0; i < 600; ++i) {
        auto a = r.input("tmp", 0);
        r.route(a, m);
        auto res = r.commit();
        CHECK(res.committed);
        r.run(1);
        r.model.removeNode(a);
        CHECK(r.commit().committed);
        r.run(1);
    }
}
