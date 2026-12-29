#pragma once
// Protokoll zwischen Oberfläche und Host (zeilenweises JSON, siehe docs/ipc-protokoll.md).
// Plattformneutral: der Transport (Named Pipe) liegt in src/host.
// Threading: alle Methoden laufen auf genau einem Steuer-Thread (Engine-Vertrag).

#include "gdl/engine/engine.hpp"
#include "gdl/ipc/json.hpp"
#include "gdl/ipc/recorder.hpp"
#include "gdl/ipc/sound_player.hpp"
#include "gdl/vst/vst_host.hpp"

#include <functional>
#include <map>
#include <mutex>
#include <optional>
#include <filesystem>
#include <set>
#include <string>
#include <string_view>

namespace gdl::ipc {

inline constexpr int kProtocolVersion = 1;

struct HostInfo {
    double sampleRate = 48000;
    std::size_t bufferFrames = 0;
    std::string outputDevice;
    std::string inputDevice;
};

class CommandHandler {
public:
    ~CommandHandler();
    // inputBindings/outputBindings: symbolische Namen ("capture:default", "render:default")
    // auf Indizes der externen Engine-Ein-/Ausgänge.
    CommandHandler(engine::Engine& engine, std::map<std::string, int> inputBindings,
                   std::map<std::string, int> outputBindings);

    // Verarbeitet genau eine Anfragezeile und liefert genau eine Antwortzeile (ohne '\n').
    std::string handle(std::string_view line);

    // Meter-Ereignis für alle Knoten des aktuellen Graphen.
    std::string meterEvent(std::uint64_t seq);

    // Zusätzliche Daten für getSnapshot (z. B. Geräteliste vom Host), als JSON-Wert.
    std::function<Json()> snapshotExtras;
    // Geräteliste des Hosts ({"render":[...],"capture":[...]}); fehlt der Hook, ist der Befehl nicht verfügbar.
    std::function<Json()> listDevices;
    // Gerätewechsel; liefert {"ok":true,...} oder {"error":{...}}.
    std::function<Json(const Json& request)> setDevices;
    // Zustand des Audiopfads für Meter-Ereignisse: "running", "recovering", "stopped".
    std::function<std::string()> audioState;
    // Quellen-Auswahl ({"apps":[...],"render":[...],"capture":[...]}) für "listSources".
    std::function<Json()> listSources;
    // Löst eine Eingangsbindung auf, die nicht fest vergeben ist ("app:Spotify.exe", "capture:{id}",
    // "loopback:Name"). Liefert den Engine-Eingang oder -1 (Stille). Der Host öffnet die Quelle.
    std::function<int(const std::string& binding)> resolveInput;
    // Nach jedem applyGraph: alle Bindungen des gültigen Graphen; nicht mehr genutzte gibt der Host frei.
    std::function<void(const std::set<std::string>& used)> inputsInUse;
    // Wie resolveInput für Ausgänge ("device:Name"): liefert den Engine-Ausgang oder -1 (kein Ausgang).
    std::function<int(const std::string& binding)> resolveOutput;
    // Nach jedem applyGraph: alle Ausgangsbindungen des gültigen Graphen.
    std::function<void(const std::set<std::string>& used)> outputsInUse;
    // "setCaptureMute": Mikrofon in Windows stumm (Räuspern auch für Discord & Co.) bzw. wieder an.
    std::function<Json(bool mute)> setCaptureMute;
    // Oberfläche getrennt (Absturz, Beenden): z. B. vorübergehende Stummschaltungen zurücknehmen.
    std::function<void()> onDisconnect;
    // "reconnect": Audio-Endpunkte neu öffnen (Reconnect Audio), ohne Graph/Pegel zu verändern.
    std::function<Json()> reconnect;
    // Aktualisiert info vor hello (Gerätenamen können sich nach Wiederherstellung ändern).
    std::function<void(HostInfo&)> infoProvider;
    HostInfo info;
    // Soundboard-Player des Hosts (speist den Eingang "player:soundboard"); null = kein Soundboard
    std::shared_ptr<SoundPlayer> soundPlayer;
    // VST3-Plugins in den Kanalzügen; null = aus
    std::shared_ptr<vst::Manager> vst;
    // Zusätzliche Suchordner für Plugins (außer den Standardordnern)
    std::vector<std::filesystem::path> vstDirs;
    // Merker-Datei für die Absturzsicherung der Aufnahme (leer = aus)
    std::filesystem::path recordStateFile;
    // Ergebnis einer Aufnahme-Rettung beim Host-Start; wird einmal mit dem nächsten Meter-Ereignis gemeldet.
    void setRecoveryNote(Json note);
    // Wird durch "subscribeMeters" gesetzt; der Transport setzt es bei Verbindungsende zurück.
    bool metersSubscribed = false;

    std::uint64_t revision() const noexcept { return revision_; }
    const engine::GraphModel& model() const noexcept { return model_; }

private:
    Json dispatch(const Json& req, const std::string& cmd);
    Json applyGraph(const Json& req);
    Json setNodeParam(const Json& req, const std::string& cmd);
    Json setRouteParam(const Json& req, const std::string& cmd);
    Json startRecording(const Json& req);
    Json stopRecording();
    Json addMarker(const Json& req);
    Json soundboard(const std::string& cmd, const Json& req);
    Json vstCommand(const std::string& cmd, const Json& req);
    Json recordStopNote(const RecordResult& r, const char* reason);
    std::optional<Json> recStopNote_;

    engine::Engine& engine_;
    std::map<std::string, int> inputs_, outputs_;
    std::set<std::string> usedInputs_;
    std::set<std::string> usedOutputs_;
    engine::GraphModel model_;
    std::uint64_t revision_ = 0;
    std::unique_ptr<Recorder> recorder_;
    std::vector<engine::Uuid> recordedNodes_;
    std::mutex recoveryMutex_;
    std::optional<Json> recoveryNote_;
};

}  // namespace gdl::ipc
