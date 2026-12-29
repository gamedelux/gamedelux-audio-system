#pragma once
// VST3-Hosting für die Kanalzüge (Steinberg VST 3 SDK, MIT-Lizenz).
//
// Threads: Alle Plugin-Steuerung (Laden, Zustand, Editor) läuft auf EINEM eigenen Plugin-Thread – so verlangt
// es VST3 für Controller und Editor. process() läuft im Audio-Thread über die Insert-Kette der Engine.
// Abstürze in process() fängt der Host unter Windows (MSVC) ab: das Plugin wird stillgelegt und gemeldet.

#include "gdl/engine/engine.hpp"

#include <atomic>
#include <cstdint>
#include <filesystem>
#include <functional>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

namespace gdl::vst {

struct PluginInfo {
    std::string path;      // .vst3-Bundle oder -Datei (UTF-8)
    std::string uid;       // Klassen-ID (32 Hex-Zeichen)
    std::string name, vendor, version, category;  // category z. B. "Fx|Dynamics"
};

// Standard-Suchorte: Windows %CommonProgramFiles%\VST3 und %LOCALAPPDATA%\Programs\Common\VST3,
// Linux ~/.vst3, /usr/lib/vst3, /usr/local/lib/vst3.
std::vector<std::filesystem::path> defaultPluginDirs();

class Plugin;

struct InsertState {
    std::string slot;   // ID vom Aufrufer (UI)
    std::string name;
    std::string path, uid;
    bool bypass = false;
    bool faulted = false;
    bool hasEditor = false;
    int latency = 0;    // Samples
};

// Verwaltet alle Plugins aller Kanäle. Thread-sicher: jeder Aufruf läuft auf dem Plugin-Thread.
class Manager {
public:
    Manager(engine::Engine& engine, double sampleRate, int maxBlock);
    ~Manager();
    Manager(const Manager&) = delete;
    Manager& operator=(const Manager&) = delete;

    // Durchsucht die Ordner (rekursiv) nach VST3-Effekten; Ergebnis wird zwischengespeichert.
    std::vector<PluginInfo> scan(const std::vector<std::filesystem::path>& dirs, std::vector<std::string>& errors);
    std::vector<PluginInfo> lastScan() const;

    // Plugin in die Kette eines Kanals einfügen (index < 0 = ans Ende). state: Base64 von getState (optional).
    bool add(const engine::Uuid& node, const std::string& slot, const std::string& path, const std::string& uid,
             const std::string& state, bool bypass, int index, std::string& error);
    bool remove(const engine::Uuid& node, const std::string& slot);
    bool setBypass(const engine::Uuid& node, const std::string& slot, bool bypass);
    bool move(const engine::Uuid& node, const std::string& slot, int index);
    void clear();
    // Zustand aller Plugins (Base64) – zum Speichern in der Sitzung
    struct SavedState { engine::Uuid node; std::string slot, state; };
    std::vector<SavedState> states();
    std::vector<InsertState> list(const engine::Uuid& node);
    std::map<engine::Uuid, std::vector<InsertState>> listAll();
    // Plugin-Fenster öffnen (nur Windows). title: Fenstertitel.
    bool openEditor(const engine::Uuid& node, const std::string& slot, const std::string& title, std::string& error);
    // Nach jedem Graph-Wechsel: Ketten nicht mehr vorhandener Kanäle verwerfen, übrige neu einhängen.
    void syncNodes(const std::vector<engine::Uuid>& nodes);
    // Plugins, die seit dem letzten Aufruf im Audio-Thread abgestürzt sind (Knoten, Slot)
    std::vector<std::pair<engine::Uuid, std::string>> takeFaults();
    // Ohne Sperre: ist seit dem letzten takeFaults ein Plugin abgestürzt?
    bool faultPending() const noexcept;

    // Basis-64 (für Zustände)
    static std::string base64(const std::string& raw);
    static bool unbase64(const std::string& text, std::string& raw);

private:
    struct Slot {
        std::string id;
        std::shared_ptr<Plugin> plugin;
        bool bypass = false;
        bool faultReported = false;
    };
    class Chain;
    void runOnPluginThread(const std::function<void()>& fn);
    void rebuild(const engine::Uuid& node);
    void collectRetired(bool wait);
    Slot* find(const engine::Uuid& node, const std::string& slot);

    engine::Engine& engine_;
    double sampleRate_;
    int maxBlock_;
    std::map<engine::Uuid, std::vector<Slot>> nodes_;
    std::map<engine::Uuid, std::unique_ptr<Chain>> chains_;
    struct Retired { std::unique_ptr<Chain> chain; std::uint64_t block; };
    std::vector<Retired> retired_;
    std::vector<PluginInfo> scanned_;
    mutable std::mutex scanMutex_;
    struct Worker;
    std::unique_ptr<Worker> worker_;
};

}  // namespace gdl::vst
