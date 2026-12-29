#include "gdl/ipc/command_handler.hpp"

#include "gdl/engine/db.hpp"

#include <algorithm>
#include <cmath>

namespace gdl::ipc {

using namespace gdl::engine;

namespace {

struct ProtocolError {
    std::string code;
    std::string message;
};

Json error(const std::string& code, const std::string& message) {
    return Json(Json::Object{{"code", code}, {"message", message}});
}

// dB-Werte: null bedeutet -inf (JSON kennt keine Unendlichkeit).
std::optional<float> getDb(const Json& j, std::string_view key) {
    const Json* v = j.find(key);
    if (!v) return std::nullopt;
    if (v->isNull()) return kMinusInfDb;
    if (!v->isNumber()) return std::nullopt;
    return static_cast<float>(v->asNumber());
}

std::optional<Uuid> getId(const Json& j, std::string_view key) {
    auto s = j.getString(key);
    if (!s) return std::nullopt;
    return Uuid::parse(*s);
}

std::optional<EqType> parseEqType(const std::string& t) {
    if (t == "bell") return EqType::Bell;
    if (t == "lowshelf") return EqType::LowShelf;
    if (t == "highshelf") return EqType::HighShelf;
    if (t == "highpass") return EqType::HighPass;
    if (t == "lowpass") return EqType::LowPass;
    return std::nullopt;
}

// Liest einen DSP-Block; fehlende Felder behalten ihre Standardwerte.
DspDesc parseDsp(const Json& j) {
    DspDesc d;
    auto f = [&](const char* key, float& out) {
        if (auto v = j.getNumber(key)) out = static_cast<float>(*v);
    };
    auto b = [&](const char* key, bool& out) {
        if (auto v = j.getBool(key)) out = *v;
    };
    b("eqOn", d.eqOn);
    if (const Json* bands = j.find("bands"); bands && bands->isArray()) {
        std::size_t n = 0;
        for (const auto& band : bands->asArray()) {
            if (n >= kMaxEqBands) break;
            EqBandDesc e;
            if (auto t = band.getString("t")) {
                if (auto et = parseEqType(*t)) e.type = *et;
            }
            if (auto v = band.getNumber("f")) e.freqHz = static_cast<float>(*v);
            if (auto v = band.getNumber("g")) e.gainDb = static_cast<float>(*v);
            if (auto v = band.getNumber("q")) e.q = static_cast<float>(*v);
            if (auto v = band.getBool("on")) e.enabled = *v;
            d.bands[n++] = e;
        }
        d.bandCount = static_cast<std::uint8_t>(n);
    }
    b("gateOn", d.gateOn);
    f("gateThr", d.gateThresholdDb);
    f("gateRange", d.gateRangeDb);
    f("gateAtt", d.gateAttackMs);
    f("gateHold", d.gateHoldMs);
    f("gateRel", d.gateReleaseMs);
    b("compOn", d.compOn);
    f("compThr", d.compThresholdDb);
    f("compRatio", d.compRatio);
    f("compKnee", d.compKneeDb);
    f("compAtt", d.compAttackMs);
    f("compRel", d.compReleaseMs);
    f("compMakeup", d.compMakeupDb);
    b("duckOn", d.duckOn);
    if (auto src = getId(j, "duckSrc")) d.duckSource = *src;
    f("duckThr", d.duckThresholdDb);
    f("duckAmt", d.duckAmountDb);
    f("duckAtt", d.duckAttackMs);
    f("duckRel", d.duckReleaseMs);
    f("duckHold", d.duckHoldMs);
    b("voxOn", d.voxOn);
    f("voxPitch", d.voxPitch);
    f("voxRobot", d.voxRobotHz);
    f("voxRobotMix", d.voxRobotMix);
    b("voxRadio", d.voxRadio);
    f("voxDrive", d.voxDrive);
    f("voxMix", d.voxMix);
    b("toneOn", d.toneOn);
    f("toneHz", d.toneHz);
    f("toneDb", d.toneDb);
    b("limOn", d.limOn);
    f("limThr", d.limThresholdDb);
    f("limRel", d.limReleaseMs);
    return clampDsp(d);
}

std::optional<NodeKind> parseKind(const std::string& k) {
    if (k == "input") return NodeKind::Input;
    if (k == "subgroup") return NodeKind::Subgroup;
    if (k == "aux") return NodeKind::Aux;
    if (k == "fx") return NodeKind::Fx;
    if (k == "master") return NodeKind::Master;
    return std::nullopt;
}

std::optional<TapPoint> parseTap(const std::string& t) {
    if (t == "pre-dsp") return TapPoint::PreDsp;
    if (t == "pre-fader") return TapPoint::PreFader;
    if (t == "post-fader") return TapPoint::PostFader;
    return std::nullopt;
}

const char* issueCode(IssueCode c) {
    switch (c) {
        case IssueCode::UnknownNode: return "UNKNOWN_NODE";
        case IssueCode::DuplicateId: return "DUPLICATE_ID";
        case IssueCode::InvalidChannelCount: return "INVALID_CHANNELS";
        case IssueCode::InputBindingOutOfRange: return "INPUT_BINDING";
        case IssueCode::InputBindingOnBus: return "INPUT_BINDING_ON_BUS";
        case IssueCode::OutputBindingOutOfRange: return "OUTPUT_BINDING";
        case IssueCode::OutputBindingOnInput: return "OUTPUT_BINDING_ON_INPUT";
        case IssueCode::OutputBindingConflict: return "OUTPUT_CONFLICT";
        case IssueCode::SelfRoute: return "SELF_ROUTE";
        case IssueCode::RouteIntoInput: return "ROUTE_INTO_INPUT";
        case IssueCode::DuplicateRoute: return "DUPLICATE_ROUTE";
        case IssueCode::Cycle: return "CYCLE";
        case IssueCode::ParallelPath: return "PARALLEL_PATH";
        case IssueCode::VcaUnknownMember: return "VCA_UNKNOWN_MEMBER";
        case IssueCode::VcaDuplicateMember: return "VCA_DUPLICATE_MEMBER";
        case IssueCode::MuteGroupUnknownMember: return "MUTEGROUP_UNKNOWN_MEMBER";
        case IssueCode::ResourceLimit: return "RESOURCE_LIMIT";
    }
    return "UNKNOWN";
}

Json issuesJson(const ValidationResult& v) {
    Json::Array arr;
    for (const auto& i : v.issues) {
        arr.emplace_back(Json::Object{{"severity", i.severity == Severity::Error ? "error" : "warning"},
                                      {"code", issueCode(i.code)},
                                      {"subject", i.subject.isNil() ? std::string() : i.subject.toString()},
                                      {"message", i.message}});
    }
    return Json(std::move(arr));
}

double round4(float v) { return std::round(static_cast<double>(v) * 1e5) / 1e5; }

}  // namespace

CommandHandler::CommandHandler(Engine& engine, std::map<std::string, int> inputBindings, std::map<std::string, int> outputBindings)
    : engine_(engine), inputs_(std::move(inputBindings)), outputs_(std::move(outputBindings)) {}

std::string CommandHandler::handle(std::string_view line) {
    Json::Object resp{{"v", kProtocolVersion}};
    auto parsed = parseJson(line);
    if (!parsed.value) {
        resp.emplace_back("ok", false);
        resp.emplace_back("error", error("PARSE_ERROR", parsed.error));
        return Json(std::move(resp)).dump();
    }
    const Json& req = *parsed.value;
    if (!req.isObject()) {
        resp.emplace_back("ok", false);
        resp.emplace_back("error", error("BAD_REQUEST", "Anfrage muss ein JSON-Objekt sein"));
        return Json(std::move(resp)).dump();
    }
    if (auto id = req.find("id"); id && (id->isNumber() || id->isString())) resp.emplace_back("id", *id);

    const auto v = req.getNumber("v");
    if (!v || *v != kProtocolVersion) {
        resp.emplace_back("ok", false);
        resp.emplace_back("error", error("PROTOCOL_VERSION", "Protokollversion " + std::to_string(kProtocolVersion) + " erwartet"));
        return Json(std::move(resp)).dump();
    }
    const auto cmd = req.getString("cmd");
    if (!cmd) {
        resp.emplace_back("ok", false);
        resp.emplace_back("error", error("BAD_REQUEST", "Feld 'cmd' fehlt"));
        return Json(std::move(resp)).dump();
    }

    Json result = dispatch(req, *cmd);
    if (const Json* err = result.find("error"); err && result.find("ok") == nullptr) {
        resp.emplace_back("ok", false);
        resp.emplace_back("error", *err);
        if (const Json* issues = result.find("issues")) resp.emplace_back("issues", *issues);
    } else {
        resp.emplace_back("ok", true);
        resp.emplace_back("rev", revision_);
        for (auto& [k, val] : result.asObject()) {
            if (k != "ok") resp.emplace_back(k, val);
        }
    }
    return Json(std::move(resp)).dump();
}

Json CommandHandler::dispatch(const Json& req, const std::string& cmd) {
    if (cmd == "hello" || cmd == "ping") {
        if (infoProvider) infoProvider(info);
        Json::Object o{{"ok", true},
                       {"protocol", kProtocolVersion},
                       {"sampleRate", info.sampleRate},
                       {"bufferFrames", static_cast<std::uint64_t>(info.bufferFrames)},
                       {"outputDevice", info.outputDevice},
                       {"inputDevice", info.inputDevice}};
        return Json(std::move(o));
    }
    if (cmd == "getSnapshot") {
        const auto st = engine_.stats();
        Json::Object o{{"ok", true},
                       {"nodes", static_cast<std::uint64_t>(model_.nodes.size())},
                       {"routes", static_cast<std::uint64_t>(model_.routes.size())},
                       {"blocks", st.blocksProcessed},
                       {"nonFinite", st.nonFiniteSamples}};
        if (snapshotExtras) o.emplace_back("host", snapshotExtras());
        return Json(std::move(o));
    }
    if (cmd == "subscribeMeters") {
        metersSubscribed = req.getBool("enabled").value_or(true);
        return Json(Json::Object{{"ok", true}});
    }
    if (cmd == "listDevices") {
        if (!listDevices) return Json(Json::Object{{"error", error("UNSUPPORTED", "Host stellt keine Geräteliste bereit")}});
        Json::Object o{{"ok", true}, {"devices", listDevices()}};
        return Json(std::move(o));
    }
    if (cmd == "listSources") {
        if (!listSources) return Json(Json::Object{{"error", error("UNSUPPORTED", "Host stellt keine Quellenliste bereit")}});
        return Json(Json::Object{{"ok", true}, {"sources", listSources()}});
    }
    if (cmd == "setDevices") {
        if (!setDevices) return Json(Json::Object{{"error", error("UNSUPPORTED", "Gerätewechsel nicht verfügbar")}});
        for (const char* key : {"output", "input"}) {
            if (const Json* v = req.find(key); v && !v->isString())
                return Json(Json::Object{{"error", error("BAD_REQUEST", std::string("Feld '") + key + "' muss ein String sein")}});
        }
        if (auto b = req.getNumber("bufferMs"); b && (*b < 2 || *b > 100))
            return Json(Json::Object{{"error", error("BAD_REQUEST", "bufferMs muss zwischen 2 und 100 liegen")}});
        Json result = setDevices(req);
        if (result.find("error") == nullptr) ++revision_;
        return result;
    }
    if (cmd == "setCaptureMute") {
        if (!setCaptureMute) return Json(Json::Object{{"error", error("UNSUPPORTED", "Mikrofon-Stummschaltung nicht verfügbar")}});
        return setCaptureMute(req.getBool("mute").value_or(false));
    }
    if (cmd == "reconnect") {
        if (!reconnect) return Json(Json::Object{{"error", error("UNSUPPORTED", "Reconnect nicht verfügbar")}});
        Json result = reconnect();
        if (result.find("error") == nullptr) ++revision_;
        return result;
    }
    if (cmd == "applyGraph") return applyGraph(req);
    if (cmd == "setFader" || cmd == "setTrim" || cmd == "setPan" || cmd == "setWidth" || cmd == "setTone" || cmd == "setMute" || cmd == "setPolarity")
        return setNodeParam(req, cmd);
    if (cmd == "setRouteGain" || cmd == "setRoutePan") return setRouteParam(req, cmd);
    if (cmd == "startRecording") return startRecording(req);
    if (cmd == "stopRecording") return stopRecording();
    if (cmd == "addMarker") return addMarker(req);
    if (cmd.rfind("sb", 0) == 0) return soundboard(cmd, req);
    if (cmd.rfind("vst", 0) == 0) return vstCommand(cmd, req);
    if (cmd == "recordingStatus") {
        const bool on = recorder_ && recorder_->running();
        return Json(Json::Object{{"ok", true}, {"recording", on}, {"seconds", on ? recorder_->seconds() : 0.0},
                                 {"converting", recorder_ ? recorder_->converting() : 0}});
    }
    if (cmd == "setDsp") {
        auto id = getId(req, "node");
        const Json* dsp = req.find("dsp");
        if (!id || !dsp || !dsp->isObject())
            return Json(Json::Object{{"error", error("BAD_REQUEST", "'node' (UUID) und Objekt 'dsp' nötig")}});
        NodeDesc* n = model_.findNode(*id);
        if (!n) return Json(Json::Object{{"error", error("UNKNOWN_NODE", "Knoten nicht im aktuellen Graphen")}});
        n->dsp = parseDsp(*dsp);
        engine_.setDsp(n->id, n->dsp);
        return Json(Json::Object{{"ok", true}});
    }
    return Json(Json::Object{{"error", error("UNKNOWN_COMMAND", "Unbekannter Befehl: " + cmd)}});
}

Json CommandHandler::applyGraph(const Json& req) {
    auto bad = [](const std::string& m) { return Json(Json::Object{{"error", error("BAD_REQUEST", m)}}); };
    if (auto base = req.getNumber("baseRev"); base && static_cast<std::uint64_t>(*base) != revision_) {
        return Json(Json::Object{{"error", error("STALE_REVISION", "Graph wurde zwischenzeitlich geändert (rev " + std::to_string(revision_) + ")")}});
    }
    const Json* nodes = req.find("nodes");
    const Json* routes = req.find("routes");
    if (!nodes || !nodes->isArray() || !routes || !routes->isArray()) return bad("'nodes' und 'routes' müssen Arrays sein");

    GraphModel m;
    std::set<std::string> used, usedOut;
    for (const auto& n : nodes->asArray()) {
        NodeDesc d;
        auto id = getId(n, "id");
        auto kind = n.getString("kind");
        if (!id || !kind) return bad("Knoten braucht 'id' (UUID) und 'kind'");
        auto k = parseKind(*kind);
        if (!k) return bad("Unbekannter Knotentyp: " + *kind);
        d.id = *id;
        d.kind = *k;
        d.name = n.getString("name").value_or("");
        d.channels = static_cast<std::uint8_t>(n.getNumber("channels").value_or(2));
        d.trimDb = static_cast<float>(n.getNumber("trimDb").value_or(0));
        d.faderDb = getDb(n, "faderDb").value_or(0.0f);
        d.pan = static_cast<float>(n.getNumber("pan").value_or(0));
        d.width = clampWidth(static_cast<float>(n.getNumber("width").value_or(1)));
        d.tone = clampTone(static_cast<float>(n.getNumber("tone").value_or(0)));
        d.mute = n.getBool("mute").value_or(false);
        d.polarityInvert = n.getBool("polarity").value_or(false);
        if (const Json* dsp = n.find("dsp"); dsp && dsp->isObject()) d.dsp = parseDsp(*dsp);
        if (auto in = n.getString("input")) {
            auto it = inputs_.find(*in);
            if (it != inputs_.end()) {
                d.inputBinding = it->second;
            } else if (resolveInput && !in->empty()) {
                d.inputBinding = resolveInput(*in);  // Host öffnet die Quelle; -1 → Stille
            } else {
                d.inputBinding = -1;  // unbekannt → Stille
            }
            if (!in->empty()) used.insert(*in);
        }
        if (auto out = n.getString("output")) {
            auto it = outputs_.find(*out);
            if (it != outputs_.end()) d.outputBinding = it->second;
            else if (resolveOutput && !out->empty()) d.outputBinding = resolveOutput(*out);  // Host öffnet das Gerät
            else d.outputBinding = -1;
            if (!out->empty()) usedOut.insert(*out);
        }
        m.nodes.push_back(std::move(d));
    }
    for (const auto& r : routes->asArray()) {
        RouteDesc d;
        auto id = getId(r, "id");
        auto src = getId(r, "source");
        auto dst = getId(r, "target");
        if (!id || !src || !dst) return bad("Route braucht 'id', 'source', 'target' (UUIDs)");
        d.id = *id;
        d.source = *src;
        d.target = *dst;
        auto tap = parseTap(r.getString("tap").value_or("post-fader"));
        if (!tap) return bad("Unbekannter Abgriff");
        d.tap = *tap;
        d.gainDb = getDb(r, "gainDb").value_or(0.0f);
        d.pan = static_cast<float>(r.getNumber("pan").value_or(0));
        d.enabled = r.getBool("enabled").value_or(true);
        if (auto lim = getDb(r, "limitDb")) {
            d.limitOn = true;
            d.limitDb = std::clamp(*lim, -60.0f, 0.0f);
        }
        m.routes.push_back(d);
    }
    if (const Json* vcas = req.find("vcas"); vcas && vcas->isArray()) {
        for (const auto& v : vcas->asArray()) {
            VcaDesc d;
            auto id = getId(v, "id");
            if (!id) return bad("VCA braucht 'id'");
            d.id = *id;
            d.name = v.getString("name").value_or("");
            d.gainDb = getDb(v, "gainDb").value_or(0.0f);
            d.mute = v.getBool("mute").value_or(false);
            if (const Json* mem = v.find("members"); mem && mem->isArray()) {
                for (const auto& x : mem->asArray()) {
                    if (!x.isString()) return bad("VCA-Mitglieder müssen UUID-Strings sein");
                    auto u = Uuid::parse(x.asString());
                    if (!u) return bad("Ungültige VCA-Mitglieds-UUID");
                    d.members.push_back(*u);
                }
            }
            m.vcas.push_back(std::move(d));
        }
    }

    auto res = engine_.commit(m);
    if (!res.committed) {
        if (inputsInUse) inputsInUse(usedInputs_);  // vorläufig geöffnete Quellen wieder freigeben
        if (outputsInUse) outputsInUse(usedOutputs_);
        return Json(Json::Object{{"error", error("VALIDATION_FAILED", "Graph abgelehnt")}, {"issues", issuesJson(res.validation)}});
    }
    model_ = std::move(m);
    if (vst) {
        // Plugins verwaister Kanäle verwerfen, übrige wieder einhängen (neu vergebene Engine-Plätze starten leer)
        std::vector<Uuid> ids;
        for (const auto& n : model_.nodes) ids.push_back(n.id);
        vst->syncNodes(ids);
    }
    // Aufnahme läuft und ein aufgenommener Kanal ist verschwunden: sauber beenden (Slot könnte neu vergeben werden).
    if (recorder_ && recorder_->running()) {
        for (const auto& id : recordedNodes_) {
            if (!model_.findNode(id)) { recorder_->stop(); break; }
        }
    }
    usedInputs_ = std::move(used);
    if (inputsInUse) inputsInUse(usedInputs_);
    usedOutputs_ = std::move(usedOut);
    if (outputsInUse) outputsInUse(usedOutputs_);
    ++revision_;
    return Json(Json::Object{{"ok", true}, {"warnings", issuesJson(res.validation)}});
}

Json CommandHandler::setNodeParam(const Json& req, const std::string& cmd) {
    auto id = getId(req, "node");
    if (!id) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'node' (UUID) fehlt")}});

    // VCAs werden über dieselben Befehle gesteuert (Fader/Mute eines VCA-Strips).
    for (auto& v : model_.vcas) {
        if (v.id != *id) continue;
        if (cmd == "setFader") {
            auto db = getDb(req, "db");
            if (!db) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'db' fehlt")}});
            v.gainDb = clampFaderDb(*db);
            engine_.setVcaGainDb(v.id, v.gainDb);
        } else if (cmd == "setMute") {
            auto mute = req.getBool("mute");
            if (!mute) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'mute' fehlt")}});
            v.mute = *mute;
            engine_.setVcaMute(v.id, v.mute);
        } else {
            return Json(Json::Object{{"error", error("BAD_REQUEST", "VCA unterstützt nur setFader/setMute")}});
        }
        ++revision_;
        return Json(Json::Object{{"ok", true}});
    }

    NodeDesc* n = model_.findNode(*id);
    if (!n) return Json(Json::Object{{"error", error("UNKNOWN_NODE", "Knoten nicht im aktuellen Graphen")}});
    if (cmd == "setMute" || cmd == "setPolarity") {
        auto b = req.getBool(cmd == "setMute" ? "mute" : "invert");
        if (!b) return Json(Json::Object{{"error", error("BAD_REQUEST", "Boolescher Wert fehlt")}});
        if (cmd == "setMute") {
            n->mute = *b;
            engine_.setMute(n->id, *b);
        } else {
            n->polarityInvert = *b;
            engine_.setPolarity(n->id, *b);
        }
    } else if (cmd == "setTone") {
        auto t = req.getNumber("tone");
        if (!t) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'tone' fehlt")}});
        n->tone = clampTone(static_cast<float>(*t));
        engine_.setTone(n->id, n->tone);
    } else if (cmd == "setWidth") {
        auto w = req.getNumber("width");
        if (!w) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'width' fehlt")}});
        n->width = clampWidth(static_cast<float>(*w));
        engine_.setWidth(n->id, n->width);
    } else if (cmd == "setPan") {
        auto p = req.getNumber("pan");
        if (!p) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'pan' fehlt")}});
        n->pan = clampPan(static_cast<float>(*p));
        engine_.setPan(n->id, n->pan);
    } else {
        auto db = getDb(req, "db");
        if (!db) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'db' fehlt")}});
        if (cmd == "setFader") {
            n->faderDb = clampFaderDb(*db);
            engine_.setFaderDb(n->id, n->faderDb);
        } else {
            n->trimDb = clampTrimDb(*db);
            engine_.setTrimDb(n->id, n->trimDb);
        }
    }
    ++revision_;
    return Json(Json::Object{{"ok", true}});
}

Json CommandHandler::setRouteParam(const Json& req, const std::string& cmd) {
    auto id = getId(req, "route");
    if (!id) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'route' (UUID) fehlt")}});
    RouteDesc* r = model_.findRoute(*id);
    if (!r) return Json(Json::Object{{"error", error("UNKNOWN_ROUTE", "Route nicht im aktuellen Graphen")}});
    if (cmd == "setRouteGain") {
        auto db = getDb(req, "db");
        if (!db) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'db' fehlt")}});
        r->gainDb = clampFaderDb(*db);
        engine_.setRouteGainDb(r->id, r->gainDb);
    } else {
        auto p = req.getNumber("pan");
        if (!p) return Json(Json::Object{{"error", error("BAD_REQUEST", "Feld 'pan' fehlt")}});
        r->pan = clampPan(static_cast<float>(*p));
        engine_.setRoutePan(r->id, r->pan);
    }
    ++revision_;
    return Json(Json::Object{{"ok", true}});
}

CommandHandler::~CommandHandler() {
    if (recorder_ && recorder_->running()) recorder_->stop();
}

namespace {
std::string pathUtf8(const std::filesystem::path& p) {
    auto u = p.u8string();
    return std::string(u.begin(), u.end());
}
}  // namespace

Json CommandHandler::startRecording(const Json& req) {
    auto bad = [](const std::string& code, const std::string& m) { return Json(Json::Object{{"error", error(code, m)}}); };
    auto folder = req.getString("folder");
    const Json* tracks = req.find("tracks");
    if (!folder || folder->empty() || !tracks || !tracks->isArray()) return bad("BAD_REQUEST", "'folder' und 'tracks' nötig");
    std::vector<RecordTrackSpec> specs;
    for (const auto& t : tracks->asArray()) {
        auto id = getId(t, "node");
        if (!id) return bad("BAD_REQUEST", "Spur braucht 'node' (UUID)");
        const NodeDesc* n = model_.findNode(*id);
        if (!n) return bad("UNKNOWN_NODE", "Kanal nicht im aktuellen Graphen");
        specs.push_back({*id, t.getString("name").value_or(n->name)});
    }
    const auto tapName = req.getString("tap").value_or("pre-fader");
    const auto tap = tapName == "post-fader" ? TapPoint::PostFader : TapPoint::PreFader;
    const auto formatName = req.getString("format").value_or("wav32f");
    const auto format = parseRecordFormat(formatName);
    if (!format) return bad("BAD_REQUEST", "Unbekanntes Aufnahmeformat '" + formatName + "'");
    if (!recorder_) recorder_ = std::make_unique<Recorder>(engine_);
    recorder_->stateFile = recordStateFile;
    std::string err;
    const std::u8string f8(folder->begin(), folder->end());
    if (!recorder_->start(std::filesystem::path(f8), req.getString("session").value_or("GAS Aufnahme"), specs, tap,
                          static_cast<std::uint32_t>(info.sampleRate > 0 ? info.sampleRate : 48000), err, *format))
        return bad("RECORD_FAILED", err);
    recordedNodes_.clear();
    for (const auto& s : specs) recordedNodes_.push_back(s.node);
    Json::Array files;
    for (const auto& p : recorder_->files()) files.emplace_back(pathUtf8(p));
    return Json(Json::Object{{"ok", true}, {"dir", pathUtf8(recorder_->directory())}, {"files", Json(std::move(files))}});
}

Json CommandHandler::recordStopNote(const RecordResult& r, const char* reason) {
    Json::Array files;
    for (const auto& p : r.files) files.emplace_back(pathUtf8(p));
    Json::Object o{{"ok", true}, {"dir", pathUtf8(r.directory)}, {"seconds", r.seconds},
                   {"dropped", static_cast<std::uint64_t>(r.droppedSamples)}, {"writeError", r.writeError},
                   {"converting", r.converting}, {"markers", static_cast<std::uint64_t>(r.markers)}, {"files", Json(std::move(files))}};
    if (reason) o.emplace_back("reason", reason);
    return Json(std::move(o));
}

Json CommandHandler::stopRecording() {
    if (!recorder_ || !recorder_->running()) return Json(Json::Object{{"error", error("NOT_RECORDING", "Es läuft keine Aufnahme")}});
    auto r = recorder_->stop();
    recordedNodes_.clear();
    return recordStopNote(r, nullptr);
}

Json CommandHandler::soundboard(const std::string& cmd, const Json& req) {
    auto bad = [](const std::string& code, const std::string& m) { return Json(Json::Object{{"error", error(code, m)}}); };
    if (!soundPlayer) return bad("NO_SOUNDBOARD", "Soundboard im Host nicht verfügbar");
    if (cmd == "sbStopAll") {
        soundPlayer->stopAll();
        return Json(Json::Object{{"ok", true}});
    }
    const auto pad = req.getString("pad").value_or("");
    if (pad.empty()) return bad("BAD_REQUEST", "'pad' nötig");
    const auto path8 = req.getString("path").value_or("");
    const std::filesystem::path path(std::u8string(path8.begin(), path8.end()));
    std::string err;
    if (cmd == "sbLoad") {
        if (path8.empty()) return bad("BAD_REQUEST", "'path' nötig");
        if (!soundPlayer->load(pad, path, err)) return bad("SOUND_FAILED", err);
        return Json(Json::Object{{"ok", true}});
    }
    if (cmd == "sbPress") {
        PadMode mode = PadMode::Once;
        if (!parsePadMode(req.getString("mode").value_or("once"), mode)) return bad("BAD_REQUEST", "Unbekannter Pad-Modus");
        const auto gain = static_cast<float>(req.getNumber("gainDb").value_or(0.0));
        const bool playing = soundPlayer->press(pad, path, gain, mode, req.getBool("exclusive").value_or(false), err);
        if (!err.empty()) return bad("SOUND_FAILED", err);
        return Json(Json::Object{{"ok", true}, {"playing", playing}});
    }
    if (cmd == "sbRelease") { soundPlayer->release(pad); return Json(Json::Object{{"ok", true}}); }
    if (cmd == "sbStop") { soundPlayer->stop(pad); return Json(Json::Object{{"ok", true}}); }
    if (cmd == "sbUnload") { soundPlayer->unload(pad); return Json(Json::Object{{"ok", true}}); }
    if (cmd == "sbGain") {
        soundPlayer->setGain(pad, static_cast<float>(req.getNumber("gainDb").value_or(0.0)));
        return Json(Json::Object{{"ok", true}});
    }
    return bad("UNKNOWN_COMMAND", "Unbekannter Soundboard-Befehl " + cmd);
}

Json CommandHandler::vstCommand(const std::string& cmd, const Json& req) {
    auto bad = [](const std::string& code, const std::string& m) { return Json(Json::Object{{"error", error(code, m)}}); };
    if (!vst) return bad("NO_VST", "VST3 im Host nicht verfügbar");
    auto insertJson = [](const vst::InsertState& s) {
        return Json(Json::Object{{"slot", s.slot}, {"name", s.name}, {"path", s.path}, {"uid", s.uid}, {"bypass", s.bypass},
                                 {"faulted", s.faulted}, {"editor", s.hasEditor}, {"latency", static_cast<std::int64_t>(s.latency)}});
    };
    if (cmd == "vstScan") {
        std::vector<vst::PluginInfo> list;
        std::vector<std::string> errors;
        if (req.getBool("rescan").value_or(false) || vst->lastScan().empty()) {
            auto dirs = vst::defaultPluginDirs();
            dirs.insert(dirs.end(), vstDirs.begin(), vstDirs.end());
            if (auto extra = req.getString("dir"); extra && !extra->empty()) dirs.emplace_back(std::u8string(extra->begin(), extra->end()));
            list = vst->scan(dirs, errors);
        } else {
            list = vst->lastScan();
        }
        Json::Array arr, errs;
        for (const auto& p : list)
            arr.emplace_back(Json::Object{{"path", p.path}, {"uid", p.uid}, {"name", p.name}, {"vendor", p.vendor}, {"version", p.version}, {"category", p.category}});
        for (const auto& e : errors) errs.emplace_back(e);
        return Json(Json::Object{{"ok", true}, {"plugins", Json(std::move(arr))}, {"errors", Json(std::move(errs))}});
    }
    if (cmd == "vstStates") {
        Json::Array arr;
        for (const auto& s : vst->states()) arr.emplace_back(Json::Object{{"node", s.node.toString()}, {"slot", s.slot}, {"state", s.state}});
        return Json(Json::Object{{"ok", true}, {"states", Json(std::move(arr))}});
    }
    if (cmd == "vstClear") {
        vst->clear();
        return Json(Json::Object{{"ok", true}});
    }
    if (cmd == "vstListAll") {
        Json::Array arr;
        for (const auto& [node, list] : vst->listAll()) {
            Json::Array ins;
            for (const auto& s : list) ins.emplace_back(insertJson(s));
            arr.emplace_back(Json::Object{{"node", node.toString()}, {"inserts", Json(std::move(ins))}});
        }
        return Json(Json::Object{{"ok", true}, {"nodes", Json(std::move(arr))}});
    }
    auto node = getId(req, "node");
    if (!node) return bad("BAD_REQUEST", "'node' (UUID) nötig");
    if (cmd == "vstList") {
        Json::Array arr;
        for (const auto& s : vst->list(*node)) arr.emplace_back(insertJson(s));
        return Json(Json::Object{{"ok", true}, {"inserts", Json(std::move(arr))}});
    }
    const auto slot = req.getString("slot").value_or("");
    if (slot.empty()) return bad("BAD_REQUEST", "'slot' nötig");
    std::string err;
    if (cmd == "vstAdd") {
        if (!model_.findNode(*node)) return bad("UNKNOWN_NODE", "Kanal nicht im aktuellen Graphen");
        const auto path = req.getString("path").value_or("");
        const auto uid = req.getString("uid").value_or("");
        if (path.empty() || uid.empty()) return bad("BAD_REQUEST", "'path' und 'uid' nötig");
        if (!vst->add(*node, slot, path, uid, req.getString("state").value_or(""), req.getBool("bypass").value_or(false),
                      static_cast<int>(req.getNumber("index").value_or(-1)), err))
            return bad("VST_FAILED", err);
        for (const auto& s : vst->list(*node))
            if (s.slot == slot) return Json(Json::Object{{"ok", true}, {"insert", insertJson(s)}});
        return Json(Json::Object{{"ok", true}});
    }
    if (cmd == "vstRemove") return vst->remove(*node, slot) ? Json(Json::Object{{"ok", true}}) : bad("NOT_FOUND", "Plugin nicht gefunden");
    if (cmd == "vstBypass")
        return vst->setBypass(*node, slot, req.getBool("bypass").value_or(true)) ? Json(Json::Object{{"ok", true}}) : bad("NOT_FOUND", "Plugin nicht gefunden");
    if (cmd == "vstMove")
        return vst->move(*node, slot, static_cast<int>(req.getNumber("index").value_or(0))) ? Json(Json::Object{{"ok", true}}) : bad("NOT_FOUND", "Plugin nicht gefunden");
    if (cmd == "vstEditor") {
        if (!vst->openEditor(*node, slot, req.getString("title").value_or("Plugin"), err)) return bad("VST_FAILED", err);
        return Json(Json::Object{{"ok", true}});
    }
    return bad("UNKNOWN_COMMAND", "Unbekannter VST-Befehl " + cmd);
}

Json CommandHandler::addMarker(const Json& req) {
    if (!recorder_ || !recorder_->running()) return Json(Json::Object{{"error", error("NOT_RECORDING", "Es läuft keine Aufnahme")}});
    auto m = recorder_->addMarker(req.getString("label").value_or(""));
    if (!m) return Json(Json::Object{{"error", error("NOT_RECORDING", "Es läuft keine Aufnahme")}});
    return Json(Json::Object{{"ok", true}, {"index", static_cast<std::uint64_t>(m->index)}, {"seconds", m->seconds}, {"label", m->label}});
}

void CommandHandler::setRecoveryNote(Json note) {
    std::lock_guard lock(recoveryMutex_);
    recoveryNote_ = std::move(note);
}

std::string CommandHandler::meterEvent(std::uint64_t seq) {
    Json::Array meters;
    meters.reserve(model_.nodes.size());
    for (const auto& n : model_.nodes) {
        auto m = engine_.takeMeter(n.id);
        if (!m) continue;
        Json::Object o{{"n", n.id.toString()},
                       {"l", round4(m->peakL)},
                       {"r", round4(m->peakR)},
                       {"c", static_cast<std::uint64_t>(m->clipCount)}};
        // Absenkung durch Dynamics (dB), nur wenn vorhanden – hält das Ereignis klein.
        auto gr = [&](const char* key, float db) {
            if (db >= 0.05f) o.emplace_back(key, Json(static_cast<double>(std::round(db * 10.0f) / 10.0f)));
        };
        gr("gc", m->grCompDb);
        gr("gg", m->grGateDb);
        gr("gd", m->grDuckDb);
        gr("gl", m->grLimDb);
        // Lautheit der Ausgänge: K-gewichtete Energie dieses Fensters in LUFS (nur wenn Signal da ist)
        if (n.kind == engine::NodeKind::Master && m->kFrames > 0 && m->kMeanSquare > 1e-12)
            o.emplace_back("k", Json(std::round((-0.691 + 10.0 * std::log10(m->kMeanSquare)) * 100.0) / 100.0));
        meters.emplace_back(std::move(o));
    }
    // Platte voll: Aufnahme ist gesichert – jetzt sauber beenden und der Oberfläche einmal melden
    if (recorder_ && recorder_->running() && recorder_->diskFull()) {
        auto r = recorder_->stop();
        recordedNodes_.clear();
        recStopNote_ = recordStopNote(r, "disk");
    }
    const auto st = engine_.stats();
    Json::Object ev{{"v", kProtocolVersion},
                    {"event", "meters"},
                    {"seq", seq},
                    {"blocks", st.blocksProcessed},
                    {"audio", audioState ? audioState() : std::string("running")},
                    {"rec", recorder_ && recorder_->running() ? recorder_->seconds() : -1.0},
                    {"conv", recorder_ ? recorder_->converting() : 0},
                    {"recLeft", recorder_ && recorder_->running() ? std::round(recorder_->remainingSeconds()) : -1.0},
                    {"m", Json(std::move(meters))}};
    {
        // Rettung einer abgebrochenen Aufnahme: einmal an die Oberfläche melden
        std::lock_guard lock(recoveryMutex_);
        if (recoveryNote_) { ev.emplace_back("recovered", std::move(*recoveryNote_)); recoveryNote_.reset(); }
    }
    if (soundPlayer) {
        // spielende Pads mit Position (für den Fortschrittsbalken)
        auto pads = soundPlayer->playing();
        if (!pads.empty()) {
            Json::Array sb;
            for (const auto& p : pads)
                sb.emplace_back(Json::Object{{"p", p.pad}, {"t", std::round(p.position * 100.0) / 100.0}, {"d", std::round(p.length * 100.0) / 100.0}});
            ev.emplace_back("sb", Json(std::move(sb)));
        }
    }
    if (vst && vst->faultPending()) {
        // abgestürzte Plugins einmal melden (sind schon aus der Kette genommen)
        Json::Array f;
        for (const auto& [node, slot] : vst->takeFaults()) f.emplace_back(Json::Object{{"node", node.toString()}, {"slot", slot}});
        if (!f.empty()) ev.emplace_back("vstFault", Json(std::move(f)));
    }
    if (recStopNote_) { ev.emplace_back("recStop", std::move(*recStopNote_)); recStopNote_.reset(); }
    return Json(std::move(ev)).dump();
}

}  // namespace gdl::ipc
