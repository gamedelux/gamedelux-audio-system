// gdl-host: Engine-Host in der Benutzersitzung. Betreibt die Engine mit echten Geräten
// und stellt sie der Oberfläche per Named Pipe bereit. Ein UI-Neustart unterbricht kein Audio.
//
//   gdl-host [--mic ID|default|none] [--mic-name NAME] [--out ID|default] [--buffer MS] [--log DATEI]
//
// Ohne Angabe: Windows-Standardmikrofon und Standard-Wiedergabegerät. Der Host ändert
// keine Standardgeräte. Er gibt nur aus, was der Graph der Oberfläche dorthin routet.

#include "gdl/engine/engine.hpp"
#include "gdl/engine/spsc_ring.hpp"
#include "gdl/engine/win/wasapi.hpp"
#include "gdl/ipc/command_handler.hpp"
#include "pipe_server.hpp"
#include "feed_shm_writer.hpp"
#include "host_log.hpp"

#include <fcntl.h>
#include <io.h>
#include <windows.h>
#include <tlhelp32.h>

#include <algorithm>
#include <atomic>
#include <cstdio>
#include <iterator>
#include <map>
#include <memory>
#include <mutex>
#include <set>
#include <string>
#include <filesystem>
#include <thread>
#include <vector>

using namespace gdl;
using namespace gdl::engine;
using namespace gdl::engine::win;
using namespace gdl::host;

namespace {

constexpr std::uint32_t kRate = 48000;
constexpr std::size_t kMaxBlock = 4096;
HANDLE g_stop = nullptr;

BOOL WINAPI onConsoleCtrl(DWORD) {
    if (g_stop) SetEvent(g_stop);
    return TRUE;
}

std::string narrow(const std::wstring& w) {
    if (w.empty()) return {};
    const int n = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
    std::string s(static_cast<std::size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.c_str(), static_cast<int>(w.size()), s.data(), n, nullptr, nullptr);
    return s;
}

std::wstring arg(int argc, wchar_t** argv, const wchar_t* name, const wchar_t* def) {
    for (int i = 1; i + 1 < argc; ++i) {
        if (std::wstring(argv[i]) == name) return argv[i + 1];
    }
    return def;
}

std::wstring wide(const std::string& u) {
    if (u.empty()) return {};
    const int n = MultiByteToWideChar(CP_UTF8, 0, u.c_str(), static_cast<int>(u.size()), nullptr, 0);
    std::wstring w(static_cast<std::size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, u.c_str(), static_cast<int>(u.size()), w.data(), n);
    return w;
}

// Eingangsquellen. Platz 0 ist Mic 1 ("capture:default", Gerät aus den Einstellungen).
// Alle weiteren Plätze bilden einen Pool, den die Kanalzüge frei belegen:
//   "mic:<Name>"       Aufnahmegerät nach Namen (z. B. "Mikrofon (Razer Kraken V3 X)")
//   "loopback:<Name>"  Ton eines Wiedergabegeräts abgreifen (Name oder Namensanfang, z. B. "GDL Game")
//   "app:<Datei.exe>"  Ton eines Programms samt Unterprozessen (Process Loopback, kein Treiber nötig)
//   "player:soundboard" eingebauter Soundboard-Player (Pads aus der Oberfläche)
// Die Liste selbst ist fest (wird nach dem Start nie verändert) – der Audio-Callback liest sie ohne Sperre.
// Belegung, Art und Namen ändern sich nur unter reopenMutex, während active == false ist.
constexpr std::size_t kPoolSize = 32;

struct InputSource {
    enum class Kind { Mic, Capture, Loopback, App, Player };
    Kind kind = Kind::Mic;
    std::string binding;        // wie im Graph; leer = Platz frei
    bool loopback = false;      // liefert nur Daten, solange etwas spielt (Loopback, App)
    std::wstring match;         // Gerätename bzw. Programmdatei
    std::uint32_t pid = 0;      // App: abgegriffener Hauptprozess
    std::wstring sinkName, sinkId;  // App: stummes Gerät, auf das GDL das Programm umgeleitet hat
    WasapiStream stream;
    SpscRing<float> ring{kRate * 2};
    std::atomic<bool> active{false};   // Stream läuft, Render-Thread darf lesen
    std::atomic<bool> missing{false};  // gewünscht, aber Quelle fehlt
    std::atomic<bool> reset{false};    // Render-Thread leert den Ring (einziger Konsument)
    bool primed = false;               // nur Render-Thread
    std::vector<float> L = std::vector<float>(kMaxBlock), R = std::vector<float>(kMaxBlock);
    std::atomic<std::uint64_t> underruns{0}, drops{0};
    std::wstring deviceName;           // nur unter reopenMutex
    std::wstring lastError;            // nur unter reopenMutex
};

// true, wenn ein Gerätename zu einem eigenen virtuellen Gerät gehört: "GAS GAME IN (GameDeLux Audio System
// Virtual Audio)" bzw. aus der Zeit vor dem Rebranding "GDL Game (GDL Audio Studio Virtual Audio)".
bool isGdlDeviceName(const std::wstring& name) {
    return name.rfind(L"GAS ", 0) == 0 || name.rfind(L"GDL ", 0) == 0 ||
           name.find(L"GameDeLux Audio System Virtual Audio") != std::wstring::npos ||
           name.find(L"GDL Audio Studio Virtual Audio") != std::wstring::npos;
}

// Virtuelle Kabel fremder Hersteller (VoiceMeeter, VB-CABLE): geben nur Ton aus, solange deren
// Programm läuft (VoiceMeeter) bzw. jemand sie abhört. Als Abhörausgang nie automatisch wählen.
bool isVirtualCableName(const std::wstring& name) {
    return isGdlDeviceName(name) || name.find(L"VB-Audio") != std::wstring::npos ||
           name.find(L"Voicemeeter") != std::wstring::npos || name.rfind(L"CABLE ", 0) == 0;
}

bool isVoicemeeterDevice(const std::wstring& name) {
    return name.find(L"Voicemeeter") != std::wstring::npos;
}

// Läuft irgendeine VoiceMeeter-Variante (voicemeeter.exe, voicemeeterpro.exe, voicemeeter8(x64).exe)?
bool voicemeeterRunning() {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return false;
    PROCESSENTRY32W pe{};
    pe.dwSize = sizeof pe;
    bool found = false;
    for (BOOL ok = Process32FirstW(snap, &pe); ok && !found; ok = Process32NextW(snap, &pe)) {
        std::wstring exe = pe.szExeFile;
        std::transform(exe.begin(), exe.end(), exe.begin(), ::towlower);
        found = exe.rfind(L"voicemeeter", 0) == 0;
    }
    CloseHandle(snap);
    return found;
}

// Interne Einspeisung des Treibers (nie als Quelle oder frei wählbarer Ausgang anbieten).
bool isInternFeedName(const std::wstring& name) {
    return name.rfind(L"GAS INTERN ", 0) == 0 || name.rfind(L"GDL Intern ", 0) == 0;
}

// Programme, die nie abgegriffen werden: GDL selbst (Rückkopplung).
bool isOwnProcess(const std::wstring& exe) {
    return _wcsicmp(exe.c_str(), L"gdl-host.exe") == 0 || _wcsicmp(exe.c_str(), L"GdlAudioStudio.exe") == 0;
}

// Einspeisungen in die GDL-Aufnahmegeräte: Der Treiber reicht, was auf "GDL Stream Feed" läuft,
// an das Aufnahmegerät "GDL Stream" weiter (OBS, Discord …). Ausgang 0 ist der Abhörausgang (Takt).
struct FeedOutput {
    std::string binding;          // Ausgangsbindung im Graph, z. B. "feed:stream" oder "device:Name"
    std::wstring device;          // Wiedergabegerät (Treiber-Einspeisung oder frei gewähltes Gerät)
    std::wstring fallback;        // ohne GAS-Treiber: Ersatzgerät (Chat Mic → "CABLE Input" von VB-CABLE)
    std::wstring opened;          // tatsächlich geöffnetes Gerät (device oder fallback), nur unter reopenMutex
    FeedShmWriter shm;            // für das GAS-OBS-Plugin, schreibt immer (auch ohne Gerät)
    bool dynamic = false;         // frei belegbarer Geräteausgang (AUX/Master → beliebiges Gerät)
    std::wstring lastError;
    WasapiStream stream;
    SpscRing<float> ring{kRate * 2};
    std::atomic<bool> active{false};
    bool primed = false;          // nur Feed-Render-Thread
    std::vector<float> L = std::vector<float>(kMaxBlock), R = std::vector<float>(kMaxBlock);
    std::atomic<std::uint64_t> underruns{0}, drops{0};
};

// Virtuelle Ausgänge (Kap. 14.3): Ausgangsbindung im Graph → interne Einspeisung des Treibers.
// Der Treiber reicht sie an "GAS … OUT" weiter (Aufnahmegerät für OBS, Discord …).
constexpr std::pair<const char*, const wchar_t*> kFeeds[] = {
    {"feed:stream", L"GAS INTERN STREAM"},
    {"feed:chatmic", L"GAS INTERN CHAT MIC"},
    {"feed:recording", L"GAS INTERN RECORDING"},
    {"feed:vod", L"GAS INTERN VOD"},
    {"feed:auxout1", L"GAS INTERN AUX 1"},
    {"feed:auxout2", L"GAS INTERN AUX 2"},
    {"feed:auxout3", L"GAS INTERN AUX 3"},
    {"feed:auxout4", L"GAS INTERN AUX 4"},
    {"feed:auxout5", L"GAS INTERN AUX 5"},
};

// Frei belegbare Geräteausgänge (z. B. AUX 1–10 → zweites Headset), zusätzlich zu den Einspeisungen.
constexpr std::size_t kDeviceOutputs = 12;

// Render-getakteter Audiopfad: Ausgabegerät gibt den Takt vor, alle Eingänge laufen über je einen Ring.
struct AudioPath {
    Engine& engine;
    std::shared_ptr<ipc::SoundPlayer> player = std::make_shared<ipc::SoundPlayer>(kRate);
    WasapiStream out;
    std::vector<std::unique_ptr<InputSource>> inputs;  // fest nach dem Start: Mic 1 + Pool
    std::size_t target = 0;
    std::vector<float> scratch = std::vector<float>(kMaxBlock * 2);
    std::vector<const float*> inPtr;
    std::vector<float> outL = std::vector<float>(kMaxBlock), outR = std::vector<float>(kMaxBlock);
    std::vector<std::unique_ptr<FeedOutput>> feeds;  // fest nach dem Start
    std::vector<float*> outPtr;                      // je Ausgang L, R
    std::vector<float> feedScratch = std::vector<float>(kMaxBlock * 2);
    std::atomic<std::uint64_t> underruns{0}, drops{0};

    explicit AudioPath(Engine& e) : engine(e) {
        auto mic = std::make_unique<InputSource>();
        mic->binding = "capture:default";
        inputs.push_back(std::move(mic));
        for (std::size_t i = 0; i < kPoolSize; ++i) inputs.push_back(std::make_unique<InputSource>());
        for (auto& in : inputs) {
            inPtr.push_back(in->L.data());
            inPtr.push_back(in->R.data());
        }
        outPtr.push_back(outL.data());
        outPtr.push_back(outR.data());
        for (const auto& [binding, device] : kFeeds) {
            auto f = std::make_unique<FeedOutput>();
            f->binding = binding;
            f->device = device;
            if (f->binding == "feed:chatmic") f->fallback = L"CABLE Input";
            std::wstring shmErr;
            const std::string shmName = f->binding.substr(5);  // "feed:stream" → "stream"
            if (!f->shm.open(std::wstring(shmName.begin(), shmName.end()), kRate, shmErr)) logf(L"OBS-Ausgang: %ls\n", shmErr.c_str());
            outPtr.push_back(f->L.data());
            outPtr.push_back(f->R.data());
            feeds.push_back(std::move(f));
        }
        for (std::size_t i = 0; i < kDeviceOutputs; ++i) {
            auto f = std::make_unique<FeedOutput>();
            f->dynamic = true;
            outPtr.push_back(f->L.data());
            outPtr.push_back(f->R.data());
            feeds.push_back(std::move(f));
        }
    }

    // Ausgang "device:<Name>" auf einen freien Geräteausgang legen. -1: unbekannt, Pool voll.
    int resolveOutput(const std::string& binding) {
        std::lock_guard lock(reopenMutex);
        for (std::size_t i = 0; i < feeds.size(); ++i)
            if (feeds[i]->binding == binding) return static_cast<int>(1 + i);
        if (binding.rfind("device:", 0) != 0 || binding.size() <= 7) {
            logf(L"Unbekannter Ausgang: %ls\n", wide(binding).c_str());
            return -1;
        }
        for (std::size_t i = 0; i < feeds.size(); ++i) {
            FeedOutput& f = *feeds[i];
            if (!f.dynamic || !f.binding.empty()) continue;
            f.binding = binding;
            f.device = wide(binding.substr(7));
            f.lastError.clear();
            // Ein Ersatzgerät (Chat Mic → CABLE Input) weicht, wenn der Benutzer das Gerät selbst belegt.
            for (auto& op : feeds) {
                FeedOutput& o = *op;
                if (o.dynamic || o.opened.empty() || o.opened == o.device) continue;
                if (o.opened == f.device || f.device.rfind(o.opened + L" (", 0) == 0 || o.opened.rfind(f.device + L" (", 0) == 0) {
                    o.active = false;
                    o.stream.stop();
                    logf(L"%ls gibt %ls frei (vom Benutzer als Ausgang gewählt)\n", wide(o.binding).c_str(), o.opened.c_str());
                    o.opened.clear();
                }
            }
            if (state.load() == 0) openFeeds(renderDevices());
            return static_cast<int>(1 + i);
        }
        logf(L"Keine freien Geräteausgänge mehr – %ls bleibt stumm\n", wide(binding).c_str());
        return -1;
    }

    void releaseOutputs(const std::set<std::string>& used) {
        std::lock_guard lock(reopenMutex);
        for (auto& fp : feeds) {
            FeedOutput& f = *fp;
            if (!f.dynamic || f.binding.empty() || used.count(f.binding)) continue;
            f.active = false;
            f.stream.stop();
            logf(L"Geräteausgang getrennt: %ls\n", f.device.c_str());
            f.binding.clear();
            f.device.clear();
            f.lastError.clear();
        }
    }

    // Läuft ein Geräteausgang auf dieses Gerät? Nur unter reopenMutex.
    bool usedAsOutput(const std::wstring& name) const {
        for (const auto& f : feeds)
            if (!f->dynamic && !f->opened.empty() && f->opened != f->device && (f->opened == name || name.rfind(f->opened + L" (", 0) == 0))
                return true;
        for (const auto& f : feeds)
            if (f->dynamic && !f->device.empty() && (f->device == name || name.rfind(f->device + L" (", 0) == 0 || f->device.rfind(name + L" (", 0) == 0))
                return true;
        return false;
    }

    // Hat der Benutzer dieses Gerät selbst als Ausgang (AUX/Master → Gerät) gewählt? Nur unter reopenMutex.
    bool usedAsOutputByDevice(const std::wstring& name) const {
        for (const auto& f : feeds)
            if (f->dynamic && !f->device.empty() && (f->device == name || name.rfind(f->device + L" (", 0) == 0 || f->device.rfind(name + L" (", 0) == 0))
                return true;
        return false;
    }

    // Darf auf dieses Gerät ausgegeben werden? Leer = ja, sonst Grund. Nur unter reopenMutex.
    std::wstring outputRefusal(const std::wstring& name) const {
        auto same = [](const std::wstring& a, const std::wstring& b) { return a == b || b.rfind(a + L" (", 0) == 0 || a.rfind(b + L" (", 0) == 0; };
        if (isGdlDeviceName(name))
            return L"\"" + name + L"\" ist ein GDL-Gerät – Ausgabe darauf würde rückkoppeln";
        for (const auto& in : inputs) {
            if (in->binding.empty() || !in->loopback) continue;
            if (same(in->match, name) || (!in->sinkName.empty() && same(in->sinkName, name)))
                return L"\"" + name + L"\" wird als Quelle abgegriffen – Ausgabe darauf würde rückkoppeln";
        }
        return {};
    }

    InputSource& mic() { return *inputs[0]; }
    const InputSource& mic() const { return *inputs[0]; }

    // Gewünschte Geräte (leer = Windows-Standard, "none" = kein Mikrofon).
    // wantInName: Name des Mikrofons, falls sich seine ID ändert (anderer USB-Anschluss).
    std::wstring wantOut, wantIn, wantInName;
    std::uint32_t bufferMs = 10;
    std::recursive_mutex reopenMutex;  // schützt Gerätewahl, Belegung und Streams; nie im Audio-Callback
    std::atomic<int> state{0};  // 0 = läuft, 1 = Ausgabe wird wiederhergestellt
    std::wstring lastError;
    std::atomic<bool> micMissing{false};
    std::atomic<bool> monitorViaVoicemeeterIdle{false};  // Monitor = VoiceMeeter-Eingang, VoiceMeeter läuft nicht

    // Sucht in devs das Gerät, dessen Name match ist oder mit "match (" beginnt; leer, wenn nicht vorhanden.
    static std::wstring findDevice(const std::vector<DeviceInfo>& devs, const std::wstring& match) {
        for (const auto& d : devs) {
            if (d.friendlyName == match || d.friendlyName.rfind(match + L" (", 0) == 0) return d.id;
        }
        return {};
    }

    static std::vector<DeviceInfo> renderDevices() {
        std::wstring e;
        return enumerateDevices(Flow::Render, false, e);
    }

    static std::vector<DeviceInfo> captureDevices() {
        std::wstring e;
        return enumerateDevices(Flow::Capture, false, e);
    }

    // Öffnet die Quelle eines Platzes (neu). Nur unter reopenMutex.
    bool openInput(InputSource& in, std::wstring& err, const std::vector<DeviceInfo>* devs = nullptr) {
        in.active = false;
        in.stream.stop();
        in.reset = true;
        InputSource* p = &in;
        auto fail = [&](const std::wstring& e) {
            in.stream.stop();
            err = e;
            in.lastError = e;
            in.missing = true;
            return false;
        };
        if (in.kind == InputSource::Kind::Player) {
            // kein Gerät: der Render-Thread holt die Samples direkt beim Player
            in.deviceName = L"GAS Soundboard";
            in.missing = false;
            in.lastError.clear();
            in.active = true;
            return true;
        }
        if (in.kind == InputSource::Kind::App) {
            in.pid = findRootProcess(in.match);
            if (in.pid == 0) return fail(L"Programm \"" + in.match + L"\" läuft nicht");
            // Bevorzugt: Programm auf ein eigenes, stummes Gerät legen und dieses abgreifen. So ist es nur
            // noch über GDL zu hören und taucht nicht zusätzlich im Systemkanal auf.
            bool routed = false;
            const auto list = devs ? *devs : renderDevices();
            if (chooseSink(in, list)) {
                // Maßgeblich ist der Hauptprozess (Windows speichert die Wahl je Programm). Hilfsprozesse ohne
                // Audio (z. B. Crash-Reporter) lehnt Windows teils mit E_INVALIDARG ab – das ist kein Fehler.
                std::wstring e;
                routed = setAppRenderDevice(in.pid, in.sinkId, e);
                if (routed) {
                    std::wstring ignored;
                    for (std::uint32_t pid : findProcesses(in.match))
                        if (pid != in.pid) setAppRenderDevice(pid, in.sinkId, ignored);
                    logf(L"%ls spielt jetzt auf %ls (nur über GDL hörbar)\n", in.match.c_str(), in.sinkName.c_str());
                }
                if (!routed) {
                    logf(L"Umleiten von %ls nicht möglich (%ls) – greife das Programm direkt ab\n", in.match.c_str(), e.c_str());
                    in.sinkName.clear();
                    in.sinkId.clear();
                }
            }
            if (routed) {
                if (!in.stream.open(in.sinkId, WasapiStream::Mode::Loopback, kRate, 2, bufferMs, err)) return fail(err);
                in.deviceName = in.match + L" → " + in.sinkName;
            } else {
                if (!in.stream.openProcessLoopback(in.pid, kRate, 2, bufferMs, err)) return fail(err);
                in.deviceName = in.match;
            }
        } else {
            std::wstring id;
            WasapiStream::Mode mode = WasapiStream::Mode::Capture;
            if (in.kind == InputSource::Kind::Loopback) {
                mode = WasapiStream::Mode::Loopback;
                id = findDevice(devs ? *devs : renderDevices(), in.match);
                if (id.empty()) return fail(L"Gerät \"" + in.match + L"\" nicht vorhanden");
                // Einspeisungen enthalten eigene Busse: Abgreifen würde rückkoppeln.
                if (isInternFeedName(in.match))
                    return fail(L"\"" + in.match + L"\" ist eine interne Einspeisung – Abgreifen würde rückkoppeln");
                if (usedAsOutput(in.match))
                    return fail(L"\"" + in.match + L"\" ist ein GDL-Ausgang – Abgreifen würde rückkoppeln");
                // Rückkopplungsschutz: nie das Gerät abgreifen, auf dem die Summe selbst landet.
                if (out.running() && (in.match == out.deviceName() || out.deviceName().rfind(in.match + L" (", 0) == 0))
                    return fail(L"\"" + in.match + L"\" ist das Ausgabegerät – Abgreifen würde rückkoppeln");
            } else if (in.kind == InputSource::Kind::Capture) {
                id = findDevice(captureDevices(), in.match);
                if (id.empty()) return fail(L"Mikrofon \"" + in.match + L"\" nicht vorhanden");
            } else {  // Mic 1
                if (wantIn == L"none") {
                    in.missing = false;
                    return true;
                }
                id = wantIn;
                if (!id.empty() && !wantInName.empty()) {
                    // ID gilt nur für einen USB-Anschluss; steckt das Mikro woanders, über den Namen finden.
                    const auto caps = captureDevices();
                    const bool present = std::any_of(caps.begin(), caps.end(), [&](const DeviceInfo& d) { return d.id == id; });
                    if (!present) {
                        const std::wstring byName = findDevice(caps, wantInName);
                        if (!byName.empty()) id = byName;
                    }
                }
            }
            if (!in.stream.open(id, mode, kRate, 2, bufferMs, err)) return fail(err);
            in.deviceName = in.stream.deviceName();
        }
        if (!in.stream.start([p](float* d, std::uint32_t n) { onCapture(*p, d, n); }, err)) return fail(err);
        in.missing = false;
        in.lastError.clear();
        in.active = true;
        return true;
    }

    // Stummes Gerät für ein Programm wählen: GDL-Geräte (Treiber), sonst virtuelle VB-Audio-Geräte.
    // Nie: Ausgabegerät, Windows-Standardgeräte (Systemkanal/Kommunikation), schon vergebene
    // Sammelstellen anderer Programme oder Geräte, die ein anderer Kanal abgreift. Nur unter reopenMutex.
    bool chooseSink(InputSource& self, const std::vector<DeviceInfo>& devs) {
        auto usable = [&](const DeviceInfo& d) {
            const std::wstring& n = d.friendlyName;
            const bool gdl = isGdlDeviceName(n) && !isInternFeedName(n);
            const bool vb = n.find(L"VB-Audio") != std::wstring::npos;
            if (!gdl && !vb) return false;
            // VB-CABLE ist das Chat-Mic-Kabel ("CABLE Input" und "CABLE In 16ch" landen beide auf
            // "CABLE Output"): nie als Sammelstelle, sonst hört Discord das Programm mit.
            if (n.rfind(L"CABLE ", 0) == 0) return false;
            if (d.defaultConsole || d.defaultCommunications) return false;
            if (out.running() && n == out.deviceName()) return false;
            if (usedAsOutput(n)) return false;
            for (const auto& other : inputs) {
                if (other.get() == &self || other->binding.empty()) continue;
                if (other->kind == InputSource::Kind::App && other->sinkId == d.id) return false;
                if (other->kind == InputSource::Kind::Loopback && (n == other->match || n.rfind(other->match + L" (", 0) == 0)) return false;
            }
            return true;
        };
        for (const auto& d : devs)
            if (d.id == self.sinkId && usable(d)) return true;  // bisherige Sammelstelle behalten
        // Steht das Programm schon auf einem passenden Gerät (z. B. von Hand im Lautstärkemixer), dieses nehmen.
        const std::wstring current = self.pid ? getAppRenderDevice(self.pid) : std::wstring();
        const DeviceInfo* pick = nullptr;
        for (const auto& d : devs) {
            if (!usable(d)) continue;
            if (d.id == current) {
                pick = &d;
                break;
            }
            if (!pick || (isGdlDeviceName(d.friendlyName) && !isGdlDeviceName(pick->friendlyName))) pick = &d;
        }
        if (!pick) return false;
        self.sinkId = pick->id;
        self.sinkName = pick->friendlyName;
        return true;
    }

    // Programm wieder auf "Standard" setzen (Quelle entfernt).
    static void unroute(InputSource& in) {
        if (in.kind != InputSource::Kind::App || in.sinkId.empty()) return;
        std::wstring e;
        for (std::uint32_t pid : findProcesses(in.match)) setAppRenderDevice(pid, L"", e);
        logf(L"%ls spielt wieder auf dem Windows-Standardgerät\n", in.match.c_str());
        in.sinkId.clear();
        in.sinkName.clear();
    }

    // Belegt für eine Bindung einen Platz (oder liefert den schon belegten) und öffnet die Quelle.
    // -1: unbekannte Bindung oder Pool voll.
    int resolve(const std::string& binding) {
        std::lock_guard lock(reopenMutex);
        for (std::size_t i = 1; i < inputs.size(); ++i) {
            if (inputs[i]->binding == binding) return static_cast<int>(i);
        }
        if (binding == "none") return -1;  // bewusst keine Quelle
        InputSource::Kind kind;
        std::string rest;
        if (binding.rfind("mic:", 0) == 0) {
            kind = InputSource::Kind::Capture;
            rest = binding.substr(4);
        } else if (binding.rfind("loopback:", 0) == 0) {
            kind = InputSource::Kind::Loopback;
            rest = binding.substr(9);
        } else if (binding.rfind("app:", 0) == 0) {
            kind = InputSource::Kind::App;
            rest = binding.substr(4);
        } else if (binding == "player:soundboard") {
            kind = InputSource::Kind::Player;
            rest = "soundboard";
        } else {
            logf(L"Unbekannte Quelle: %ls\n", wide(binding).c_str());
            return -1;
        }
        if (rest.empty() || (kind == InputSource::Kind::App && isOwnProcess(wide(rest)))) return -1;
        for (std::size_t i = 1; i < inputs.size(); ++i) {
            InputSource& in = *inputs[i];
            if (!in.binding.empty()) continue;
            in.binding = binding;
            in.kind = kind;
            in.loopback = kind != InputSource::Kind::Capture && kind != InputSource::Kind::Player;
            in.match = wide(rest);
            in.pid = 0;
            in.sinkId.clear();
            in.sinkName.clear();
            std::wstring e;
            if (state.load() == 0 && openInput(in, e)) {
                logf(L"Quelle verbunden: %ls\n", in.deviceName.c_str());
            } else {
                in.missing = true;  // Watchdog versucht es weiter (Gerät eingesteckt, Programm gestartet)
                if (!e.empty()) in.lastError = e;
            }
            return static_cast<int>(i);
        }
        logf(L"Keine freien Eingänge mehr (%zu belegt) – %ls bleibt still\n", kPoolSize, wide(binding).c_str());
        return -1;
    }

    // Gibt alle Pool-Plätze frei, die der Graph nicht mehr nutzt.
    void release(const std::set<std::string>& used) {
        std::lock_guard lock(reopenMutex);
        for (std::size_t i = 1; i < inputs.size(); ++i) {
            InputSource& in = *inputs[i];
            if (in.binding.empty() || used.count(in.binding)) continue;
            in.active = false;
            in.stream.stop();
            in.reset = true;
            logf(L"Quelle getrennt: %ls\n", wide(in.binding).c_str());
            unroute(in);
            in.binding.clear();
            in.missing = false;
            in.deviceName.clear();
            in.lastError.clear();
            in.pid = 0;
        }
    }

    // Schließt und öffnet alle Streams neu. Die Engine bleibt bestehen (Graph, Fader, Meter).
    bool reopen(std::wstring& err) {
        std::lock_guard lock(reopenMutex);
        closeFeeds();
        for (auto& in : inputs) {
            in->active = false;
            in->stream.stop();
        }
        out.stop();
        for (auto& in : inputs) {
            float drain[512];
            while (in->ring.popBulk(drain) > 0) {
            }
            in->primed = false;
            in->reset = false;
        }
        if (!out.open(wantOut, WasapiStream::Mode::Render, kRate, 2, bufferMs, err)) {
            state = 1;
            lastError = err;
            return false;
        }
        // Windows-Standard ist ein virtuelles Kabel (GAS-Gerät, VoiceMeeter, VB-CABLE): dann das erste echte
        // Wiedergabegerät nehmen. So läuft GAS auch, wenn VoiceMeeter geschlossen ist.
        if (wantOut.empty() && isVirtualCableName(out.deviceName())) {
            const std::wstring gdlDefault = out.deviceName();
            out.stop();
            bool opened = false;
            for (const auto& d : renderDevices()) {
                if (isVirtualCableName(d.friendlyName)) continue;
                std::wstring e2;
                if (out.open(d.id, WasapiStream::Mode::Render, kRate, 2, bufferMs, e2)) {
                    logf(L"Windows-Standard \"%ls\" ist ein virtuelles Gerät – Abhören über \"%ls\"\n", gdlDefault.c_str(), d.friendlyName.c_str());
                    opened = true;
                    break;
                }
            }
            if (!opened) {
                err = L"Kein echtes Wiedergabegerät gefunden: Windows-Standard ist \"" + gdlDefault +
                      L"\" (ein virtuelles Gerät). Bitte Kopfhörer oder Lautsprecher anschließen.";
                state = 1;
                lastError = err;
                return false;
            }
        }
        // Rückkopplungsschutz: die Summe darf nie auf einem GDL-Gerät landen, das wir selbst abgreifen.
        if (isGdlDeviceName(out.deviceName())) {
            out.stop();
            err = L"Ausgabegerät \"" + out.deviceName() + L"\" ist ein GDL-Gerät – das würde eine Rückkopplung erzeugen. "
                  L"Bitte ein echtes Ausgabegerät wählen.";
            state = 1;
            lastError = err;
            return false;
        }
        // Bewusst gewählter VoiceMeeter-Eingang als Monitor: erlaubt, aber ohne laufendes VoiceMeeter
        // kommt dort nichts an. Kein stiller Wechsel – klare Meldung (Status "monitorViaVoicemeeter").
        monitorViaVoicemeeterIdle = isVoicemeeterDevice(out.deviceName()) && !voicemeeterRunning();
        if (monitorViaVoicemeeterIdle)
            logf(L"Achtung: Monitor läuft über \"%ls\", VoiceMeeter ist aber nicht gestartet – kein Ton. Kopfhörer direkt wählen.\n", out.deviceName().c_str());
        target = static_cast<std::size_t>(out.bufferFrames()) * 2 * 2;
        const auto devs = renderDevices();
        for (auto& in : inputs) {
            if (in->binding.empty()) continue;
            std::wstring e;
            const bool ok = openInput(*in, e, &devs);
            if (!ok && in->kind == InputSource::Kind::Mic) logf(L"Mikrofon nicht verfügbar (%ls) – neuer Versuch läuft\n", e.c_str());
        }
        micMissing = mic().missing.load();
        openFeeds(devs);
        if (!out.start([this](float* p, std::uint32_t n) { onRender(p, n); }, err)) {
            for (auto& in : inputs) {
                in->active = false;
                in->stream.stop();
            }
            state = 1;
            lastError = err;
            return false;
        }
        state = 0;
        lastError.clear();
        return true;
    }

    bool lost() const { return out.deviceLost(); }
    bool inputLost(const InputSource& in) const { return in.active && in.stream.deviceLost(); }
    bool inputLost() const { return inputLost(mic()); }

    // Nur das Mikrofon neu öffnen; die Ausgabe läuft ohne Unterbrechung weiter.
    bool reopenInput(std::wstring& err) {
        std::lock_guard lock(reopenMutex);
        const bool ok = openInput(mic(), err);
        micMissing = mic().missing.load();
        return ok;
    }

    // Pool-Quellen, die fehlen oder verloren gingen, erneut öffnen (Gerät eingesteckt, Treiber installiert,
    // Programm gestartet oder neu gestartet). Gibt die Zahl der aktiven zurück.
    int refreshSources() {
        std::lock_guard lock(reopenMutex);
        if (state.load() != 0) return 0;
        int activeCount = 0;
        std::vector<DeviceInfo> devs;
        bool listed = false;
        for (std::size_t i = 1; i < inputs.size(); ++i) {
            InputSource& in = *inputs[i];
            if (in.binding.empty()) continue;
            bool retry = !in.active.load() || in.stream.deviceLost();
            if (!retry && in.kind == InputSource::Kind::App && !processAlive(in.pid)) {
                logf(L"Programm beendet: %ls – warte auf Neustart\n", in.match.c_str());
                retry = true;
            }
            if (retry) {
                if (!listed) {
                    devs = renderDevices();
                    listed = true;
                }
                std::wstring e;
                if (openInput(in, e, &devs)) logf(L"Quelle verbunden: %ls\n", in.deviceName.c_str());
            }
            if (in.active.load()) ++activeCount;
        }
        // Einspeisungen: erscheinen, sobald der GDL-Treiber installiert ist; nach Verlust neu verbinden.
        const bool feedMissing = std::any_of(feeds.begin(), feeds.end(),
                                             [](const auto& f) { return !f->device.empty() && (!f->active.load() || f->stream.deviceLost()); });
        if (feedMissing) openFeeds(listed ? devs : renderDevices());
        return activeCount;
    }

    // Feed-Gerät fordert Daten an (eigener Takt des Treibers): aus dem Ring, sonst Stille.
    void onFeedRender(FeedOutput& f, float* inter, std::uint32_t frames) {
        const std::size_t want = static_cast<std::size_t>(frames) * 2;
        if (!f.primed) f.primed = f.ring.sizeApprox() >= target;
        std::size_t got = 0;
        if (f.primed) {
            while (f.ring.sizeApprox() > target * 3 + want) {  // Taktdrift: Überschuss verwerfen
                float dump[256];
                f.ring.popBulk({dump, std::min<std::size_t>(256, f.ring.sizeApprox() - target - want)});
                ++f.drops;
            }
            got = f.ring.popBulk({inter, want});
            if (got < want) {
                ++f.underruns;
                f.primed = false;
            }
        }
        std::fill(inter + got, inter + want, 0.0f);
    }

    // Feed-Geräte suchen und öffnen (nur wenn der GDL-Treiber installiert ist). Nur unter reopenMutex.
    void openFeeds(const std::vector<DeviceInfo>& devs) {
        for (auto& fp : feeds) {
            FeedOutput& f = *fp;
            if (f.device.empty()) continue;
            if (f.active.load() && !f.stream.deviceLost()) continue;
            f.active = false;
            f.stream.stop();
            if (f.dynamic) {
                // Ein Programm, das GDL nur als stumme Sammelstelle auf dieses Gerät gelegt hat, weicht dem
                // Ausgang (z. B. Chat-Mic auf "CABLE Input"): neu verteilen, chooseSink meidet belegte Ausgänge.
                for (auto& inp : inputs) {
                    InputSource& in = *inp;
                    if (in.kind != InputSource::Kind::App || in.sinkName.empty()) continue;
                    if (!(in.sinkName == f.device || in.sinkName.rfind(f.device + L" (", 0) == 0)) continue;
                    const std::wstring old = in.sinkName;
                    in.sinkId.clear();
                    in.sinkName.clear();
                    std::wstring e;
                    if (openInput(in, e, &devs))
                        logf(L"%ls macht \"%ls\" für einen Ausgang frei\n", in.match.c_str(), old.c_str());
                    else
                        in.missing = true;
                }
                if (auto why = outputRefusal(f.device); !why.empty()) {
                    if (f.lastError != why) logf(L"Geräteausgang abgelehnt: %ls\n", why.c_str());
                    f.lastError = why;
                    continue;
                }
            }
            std::wstring id = findDevice(devs, f.device);
            std::wstring openName = f.device;
            if (id.empty() && !f.dynamic && !f.fallback.empty() && !usedAsOutputByDevice(f.fallback) && outputRefusal(f.fallback).empty()) {
                id = findDevice(devs, f.fallback);
                openName = f.fallback;
            }
            if (id.empty()) {
                f.opened.clear();
                continue;
            }
            std::wstring e;
            FeedOutput* p = &f;
            if (!f.stream.open(id, WasapiStream::Mode::Render, kRate, 2, bufferMs, e) ||
                !f.stream.start([this, p](float* d, std::uint32_t n) { onFeedRender(*p, d, n); }, e)) {
                f.stream.stop();
                logf(L"Ausgang %ls nicht verfügbar: %ls\n", f.device.c_str(), e.c_str());
                continue;
            }
            while (f.ring.sizeApprox() > 0) {  // alte Reste weg; Render-Thread schreibt erst nach active
                float dump[256];
                f.ring.popBulk({dump, 256});
            }
            f.primed = false;
            f.opened = openName;
            f.active = true;
            if (openName != f.device)
                logf(L"%ls ohne GAS-Treiber über %ls verbunden\n", wide(f.binding).c_str(), openName.c_str());
            else
                logf(L"%ls verbunden: %ls\n", f.dynamic ? L"Geräteausgang" : L"Einspeisung", f.device.c_str());
        }
    }

    void closeFeeds() {
        for (auto& fp : feeds) {
            fp->active = false;
            fp->stream.stop();
        }
    }

    static void onCapture(InputSource& in, float* inter, std::uint32_t frames) {
        const std::size_t n = static_cast<std::size_t>(frames) * 2;
        if (in.ring.pushBulk({inter, n}) < n) ++in.drops;
    }

    void pullInput(InputSource& in, std::size_t n) {
        if (in.kind == InputSource::Kind::Player) {
            if (in.active.load(std::memory_order_acquire)) player->render(in.L.data(), in.R.data(), n);
            else {
                std::fill(in.L.begin(), in.L.begin() + static_cast<std::ptrdiff_t>(n), 0.0f);
                std::fill(in.R.begin(), in.R.begin() + static_cast<std::ptrdiff_t>(n), 0.0f);
            }
            return;
        }
        std::size_t got = 0;
        if (in.active.load(std::memory_order_acquire) && in.primed) {
            got = in.ring.popBulk({scratch.data(), n * 2});
            if (got < n * 2) {
                ++in.underruns;
                // Loopback liefert nichts, solange niemand abspielt – dann neu vorpuffern statt zu stottern.
                if (in.loopback && got == 0) in.primed = false;
            }
        }
        std::fill(scratch.begin() + static_cast<std::ptrdiff_t>(got), scratch.begin() + static_cast<std::ptrdiff_t>(n * 2), 0.0f);
        for (std::size_t i = 0; i < n; ++i) {
            in.L[i] = scratch[i * 2];
            in.R[i] = scratch[i * 2 + 1];
        }
    }

    void onRender(float* inter, std::uint32_t frames) {
        for (auto& inp : inputs) {
            InputSource& in = *inp;
            if (in.reset.exchange(false)) {
                while (in.ring.popBulk({scratch.data(), scratch.size()}) > 0) {
                }
                in.primed = false;
            }
            if (!in.active.load(std::memory_order_acquire) || in.kind == InputSource::Kind::Player) continue;
            if (!in.primed) in.primed = in.ring.sizeApprox() >= target;
            if (in.primed) {
                while (in.ring.sizeApprox() > target * 3) {
                    in.ring.popBulk({scratch.data(), std::min<std::size_t>(scratch.size(), in.ring.sizeApprox() - target)});
                    ++in.drops;
                }
            }
        }
        std::uint32_t done = 0;
        while (done < frames) {
            const auto n = static_cast<std::size_t>(std::min<std::uint32_t>(frames - done, kMaxBlock));
            for (auto& in : inputs) pullInput(*in, n);
            ProcessIo io{inPtr.data(), static_cast<int>(inputs.size()), outPtr.data(), static_cast<int>(1 + feeds.size()), n};
            engine.process(io);
            for (std::size_t i = 0; i < n; ++i) {
                inter[(done + i) * 2] = outL[i];
                inter[(done + i) * 2 + 1] = outR[i];
            }
            for (auto& fp : feeds) {
                FeedOutput& f = *fp;
                f.shm.write(f.L.data(), f.R.data(), n);
                if (!f.active.load(std::memory_order_acquire)) continue;
                for (std::size_t i = 0; i < n; ++i) {
                    feedScratch[i * 2] = f.L[i];
                    feedScratch[i * 2 + 1] = f.R[i];
                }
                if (f.ring.pushBulk({feedScratch.data(), n * 2}) < n * 2) ++f.drops;
            }
            done += static_cast<std::uint32_t>(n);
        }
    }
};

}  // namespace

int wmain(int argc, wchar_t** argv) {
    _setmode(_fileno(stdout), _O_U8TEXT);
    setvbuf(stdout, nullptr, _IONBF, 0);  // Protokoll sofort sichtbar, auch umgeleitet in eine Datei
    ComScope com;
    if (!com.ok()) {
        logf(L"COM-Initialisierung fehlgeschlagen\n");
        return 1;
    }
    g_stop = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    SetConsoleCtrlHandler(onConsoleCtrl, TRUE);

    const std::wstring logArg = arg(argc, argv, L"--log", L"");
    if (!logArg.empty() && !openLogFile(logArg.c_str())) std::wprintf(L"Protokolldatei nicht beschreibbar: %ls\n", logArg.c_str());
    const std::wstring micArg = arg(argc, argv, L"--mic", L"default");
    const std::wstring micNameArg = arg(argc, argv, L"--mic-name", L"");
    const std::wstring outArg = arg(argc, argv, L"--out", L"default");
    const auto bufMs = static_cast<std::uint32_t>(std::wcstoul(arg(argc, argv, L"--buffer", L"10").c_str(), nullptr, 10));

    EngineConfig cfg;
    cfg.sampleRate = kRate;
    cfg.maxBlockFrames = kMaxBlock;
    cfg.limits.externalInputs = static_cast<int>(1 + kPoolSize);  // Mic 1 + frei belegbare Quellen
    cfg.limits.externalOutputs = 1 + static_cast<int>(std::size(kFeeds) + kDeviceOutputs);  // Abhören + Einspeisungen + Geräte
    Engine engine(cfg);
    AudioPath audio(engine);
    audio.wantOut = outArg == L"default" ? L"" : outArg;
    audio.wantIn = micArg == L"default" ? L"" : micArg;
    audio.wantInName = micNameArg;
    audio.bufferMs = std::clamp<std::uint32_t>(bufMs, 2, 100);

    std::wstring err;
    PipeServer server;
    if (!server.create(err)) {
        logf(L"Host-Start abgebrochen: %ls\n", err.c_str());
        return 2;
    }
    if (!audio.reopen(err)) {
        // Kein Abbruch: der Watchdog versucht es weiter, die Oberfläche sieht "recovering".
        logf(L"Ausgabegerät nicht verfügbar (%ls) – neuer Versuch läuft\n", err.c_str());
    }

    auto audioStateText = [&]() -> const char* {
        if (audio.state.load() != 0) return "recovering";
        if (audio.monitorViaVoicemeeterIdle.load()) return "monitorNoVoicemeeter";
        return audio.micMissing.load() ? "micMissing" : "running";
    };
    std::map<std::string, int> outputBindings{{"render:default", 0}};
    for (std::size_t i = 0; i < std::size(kFeeds); ++i) outputBindings[kFeeds[i].first] = static_cast<int>(1 + i);
    ipc::CommandHandler handler(engine, {{"capture:default", 0}}, outputBindings);
    handler.resolveInput = [&](const std::string& binding) { return audio.resolve(binding); };
    handler.soundPlayer = audio.player;
    // VST3-Effekte in den Kanalzügen (eigener Plugin-Thread; Abstürze im Audio-Thread werden abgefangen)
    handler.vst = std::make_shared<vst::Manager>(engine, static_cast<double>(kRate), static_cast<int>(kMaxBlock));
    handler.inputsInUse = [&](const std::set<std::string>& used) { audio.release(used); };
    handler.resolveOutput = [&](const std::string& binding) { return audio.resolveOutput(binding); };
    handler.outputsInUse = [&](const std::set<std::string>& used) { audio.releaseOutputs(used); };
    auto refreshInfo = [&] {
        std::lock_guard lock(audio.reopenMutex);
        handler.info.sampleRate = kRate;
        handler.info.bufferFrames = audio.out.bufferFrames();
        handler.info.outputDevice = narrow(audio.out.deviceName());
        handler.info.inputDevice = audio.mic().active ? narrow(audio.mic().deviceName) : std::string();
    };
    refreshInfo();
    handler.snapshotExtras = [&]() {
        return ipc::Json(ipc::Json::Object{
            {"underruns", audio.underruns.load()},
            {"driftCorrections", audio.drops.load()},
            {"outputGlitches", audio.out.stats().discontinuities.load()},
            {"inputGlitches", audio.mic().active ? audio.mic().stream.stats().discontinuities.load() : 0ull},
            {"maxCallbackMicros", audio.out.stats().maxCallbackMicros.load()},
            {"connections", server.connections()},
            {"audio", audioStateText()},
            {"sources", [&] {
                // Welche Eingangsquellen gerade verbunden sind (für die Anzeige am Kanalzug).
                std::lock_guard lock(audio.reopenMutex);
                ipc::Json::Array arr;
                for (const auto& in : audio.inputs) {
                    if (in->binding.empty()) continue;
                    arr.push_back(ipc::Json(ipc::Json::Object{
                        {"binding", in->binding},
                        {"active", in->active.load()},
                        {"device", in->active.load() ? narrow(in->deviceName) : std::string()},
                        {"error", in->active.load() ? std::string() : narrow(in->lastError)},
                    }));
                }
                return ipc::Json(std::move(arr));
            }()},
            {"outputs", [&] {
                // Öffentliche Ausgänge: wohin sie gehen (Treiber oder Ersatzgerät) und ob OBS sie abholt.
                std::lock_guard lock(audio.reopenMutex);
                ipc::Json::Array arr;
                for (const auto& f : audio.feeds) {
                    if (f->dynamic) continue;
                    arr.push_back(ipc::Json(ipc::Json::Object{
                        {"binding", f->binding},
                        {"device", f->active.load() ? narrow(f->opened) : std::string()},
                        {"obs", f->shm.readerActive()},
                    }));
                }
                return ipc::Json(std::move(arr));
            }()},
        });
    };
    handler.infoProvider = [&](ipc::HostInfo&) { refreshInfo(); };
    handler.audioState = [&] { return std::string(audioStateText()); };
    handler.listDevices = [] {
        auto list = [](Flow flow) {
            std::wstring e;
            ipc::Json::Array arr;
            for (const auto& d : enumerateDevices(flow, false, e)) {
                arr.emplace_back(ipc::Json::Object{{"id", narrow(d.id)},
                                                   {"name", narrow(d.friendlyName)},
                                                   {"default", d.defaultConsole},
                                                   {"communications", d.defaultCommunications},
                                                   {"sampleRate", static_cast<std::uint64_t>(d.mixSampleRate)},
                                                   {"channels", static_cast<std::uint64_t>(d.mixChannels)}});
            }
            return ipc::Json(std::move(arr));
        };
        return ipc::Json(ipc::Json::Object{{"render", list(Flow::Render)}, {"capture", list(Flow::Capture)}});
    };
    // Quellen zur Auswahl am Kanalzug: Programme mit Audio-Session, Aufnahme- und Wiedergabegeräte.
    handler.listSources = [&] {
        std::wstring e;
        struct App { std::wstring exe, name; bool active = false; };
        std::vector<App> apps;
        for (const auto& s : enumerateSessions(e)) {
            if (s.systemSounds || s.processId == 0 || s.processPath.empty()) continue;
            const auto slash = s.processPath.find_last_of(L"\\/");
            const std::wstring exe = slash == std::wstring::npos ? s.processPath : s.processPath.substr(slash + 1);
            if (isOwnProcess(exe)) continue;
            auto it = std::find_if(apps.begin(), apps.end(), [&](const App& a) { return _wcsicmp(a.exe.c_str(), exe.c_str()) == 0; });
            if (it == apps.end()) {
                std::wstring name = processDescription(s.processPath);
                if (name.empty()) name = exe.size() > 4 ? exe.substr(0, exe.size() - 4) : exe;
                apps.push_back({exe, name, false});
                it = apps.end() - 1;
            }
            if (s.state == 1) it->active = true;  // AudioSessionStateActive: spielt gerade
        }
        std::sort(apps.begin(), apps.end(), [](const App& a, const App& b) { return _wcsicmp(a.name.c_str(), b.name.c_str()) < 0; });
        ipc::Json::Array appArr;
        for (const auto& a : apps)
            appArr.emplace_back(ipc::Json::Object{{"exe", narrow(a.exe)}, {"name", narrow(a.name)}, {"active", a.active}});
        auto names = [](Flow flow) {
            std::wstring listErr;
            ipc::Json::Array arr;
            for (const auto& d : enumerateDevices(flow, false, listErr)) arr.emplace_back(narrow(d.friendlyName));
            return ipc::Json(std::move(arr));
        };
        return ipc::Json(ipc::Json::Object{{"apps", ipc::Json(std::move(appArr))}, {"capture", names(Flow::Capture)}, {"render", names(Flow::Render)}});
    };
    // Räuspern „auch für Voice“: Mikrofon in Windows stumm (wirkt für Discord & Co.). Nur Endpunkte, die vorher
    // NICHT stumm waren, werden gemerkt und später wieder eingeschaltet. Eine Merkdatei sorgt dafür, dass ein
    // Absturz das Mikrofon nicht stumm zurücklässt (nächster Start schaltet es wieder ein).
    const std::wstring muteMarker = [] {
        wchar_t la[MAX_PATH]{};
        const DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", la, MAX_PATH);
        return n > 0 && n < MAX_PATH ? std::wstring(la) + L"\\GDL Audio Studio\\mic-mute.txt" : std::wstring();
    }();
    std::vector<std::wstring> mutedByUs;
    auto writeMarker = [&] {
        if (muteMarker.empty()) return;
        if (mutedByUs.empty()) { DeleteFileW(muteMarker.c_str()); return; }
        std::FILE* f = nullptr;
        if (_wfopen_s(&f, muteMarker.c_str(), L"w, ccs=UTF-8") == 0 && f) {
            for (const auto& id : mutedByUs) std::fwprintf(f, L"%ls\n", id.c_str());
            std::fclose(f);
        }
    };
    auto unmuteOurs = [&] {
        for (const auto& id : mutedByUs) {
            std::wstring e;
            if (!setEndpointMute(id, false, nullptr, e)) logf(L"Mikrofon wieder einschalten fehlgeschlagen: %ls\n", e.c_str());
        }
        if (!mutedByUs.empty()) logf(L"Mikrofon in Windows wieder an\n");
        mutedByUs.clear();
        writeMarker();
    };
    if (!muteMarker.empty()) {
        std::FILE* f = nullptr;
        if (_wfopen_s(&f, muteMarker.c_str(), L"r, ccs=UTF-8") == 0 && f) {
            wchar_t line[1024];
            while (std::fgetws(line, 1024, f)) {
                std::wstring id = line;
                while (!id.empty() && (id.back() == L'\n' || id.back() == L'\r')) id.pop_back();
                if (!id.empty()) mutedByUs.push_back(id);
            }
            std::fclose(f);
            if (!mutedByUs.empty()) logf(L"Mikrofon war nach Absturz noch stumm – schalte es wieder ein\n");
            unmuteOurs();
        }
    }
    handler.setCaptureMute = [&](bool mute) {
        if (!mute) {
            unmuteOurs();
            return ipc::Json(ipc::Json::Object{{"ok", true}, {"muted", false}});
        }
        // Ziel: das Mikrofon, das GDL nutzt, und das Windows-Standardgerät für Kommunikation (Discord & Co.).
        std::wstring enumErr;
        std::vector<std::wstring> ids;
        const std::wstring micName = audio.mic().active ? audio.mic().deviceName : std::wstring();
        for (const auto& d : enumerateDevices(Flow::Capture, false, enumErr)) {
            if ((!micName.empty() && d.friendlyName == micName) || d.defaultCommunications) ids.push_back(d.id);
        }
        int changed = 0;
        for (const auto& id : ids) {
            if (std::find(mutedByUs.begin(), mutedByUs.end(), id) != mutedByUs.end()) continue;
            bool was = false;
            std::wstring e;
            if (!setEndpointMute(id, true, &was, e)) { logf(L"Mikrofon stumm schalten fehlgeschlagen: %ls\n", e.c_str()); continue; }
            if (!was) { mutedByUs.push_back(id); ++changed; }
        }
        writeMarker();
        if (changed > 0) logf(L"Mikrofon in Windows stumm (Räuspern, %d Gerät(e))\n", changed);
        if (ids.empty())
            return ipc::Json(ipc::Json::Object{{"error", ipc::Json(ipc::Json::Object{{"code", "NO_DEVICE"}, {"message", "Kein Mikrofon gefunden"}})}});
        return ipc::Json(ipc::Json::Object{{"ok", true}, {"muted", true}});
    };
    handler.onDisconnect = [&] { unmuteOurs(); };

    // Absturzsicherung der Aufnahme: Merker-Datei mit dem Ordner der laufenden Aufnahme. Ist sie beim Start
    // noch da, war die Aufnahme nicht sauber beendet: reparieren (und ggf. umwandeln), dann der Oberfläche melden.
    if (!muteMarker.empty()) {
        handler.recordStateFile = std::filesystem::path(muteMarker).parent_path() / L"aufnahme-aktiv.txt";
        std::thread([&handler, stateFile = handler.recordStateFile] {
            auto rep = ipc::Recorder::recover(stateFile);
            if (!rep) return;
            auto u = rep->directory.u8string();
            const std::string dir(u.begin(), u.end());
            logf(L"Aufnahme nach Absturz gerettet: %zu Datei(en), %.0f s%ls\n", rep->files.size(), rep->seconds,
                 rep->error.empty() ? L"" : L" (mit Fehlern)");
            handler.setRecoveryNote(ipc::Json(ipc::Json::Object{{"dir", dir},
                                                                {"files", static_cast<std::uint64_t>(rep->files.size())},
                                                                {"seconds", rep->seconds},
                                                                {"error", rep->error}}));
        }).detach();
    }

    // Reconnect Audio (Kap. 15.1): alle Endpunkte gezielt neu öffnen. Graph, Pegel, Routen bleiben.
    handler.reconnect = [&]() {
        std::lock_guard lock(audio.reopenMutex);
        logf(L"Reconnect Audio angefordert\n");
        std::wstring e;
        if (!audio.reopen(e)) {
            refreshInfo();
            logf(L"Reconnect fehlgeschlagen: %ls\n", e.c_str());
            return ipc::Json(ipc::Json::Object{{"error", ipc::Json(ipc::Json::Object{{"code", "RECONNECT_FAILED"}, {"message", narrow(e)}})}});
        }
        refreshInfo();
        logf(L"Reconnect erfolgreich: %ls\n", audio.out.deviceName().c_str());
        return ipc::Json(ipc::Json::Object{{"ok", true}, {"outputDevice", handler.info.outputDevice}});
    };
    handler.setDevices = [&](const ipc::Json& req) {
        std::lock_guard lock(audio.reopenMutex);
        const std::wstring oldOut = audio.wantOut, oldIn = audio.wantIn, oldInName = audio.wantInName;
        const std::uint32_t oldBuf = audio.bufferMs;
        if (auto o = req.getString("output")) audio.wantOut = *o == "default" ? L"" : wide(*o);
        if (auto i = req.getString("input")) audio.wantIn = *i == "default" ? L"" : wide(*i);
        if (auto i = req.getString("inputName")) audio.wantInName = wide(*i);
        if (auto b = req.getNumber("bufferMs")) audio.bufferMs = static_cast<std::uint32_t>(*b);
        std::wstring e;
        if (!audio.reopen(e)) {
            // Zurück zur vorherigen, funktionierenden Auswahl.
            audio.wantOut = oldOut;
            audio.wantIn = oldIn;
            audio.wantInName = oldInName;
            audio.bufferMs = oldBuf;
            std::wstring e2;
            audio.reopen(e2);
            refreshInfo();
            return ipc::Json(ipc::Json::Object{{"error", ipc::Json(ipc::Json::Object{{"code", "DEVICE_OPEN_FAILED"}, {"message", narrow(e)}})}});
        }
        refreshInfo();
        logf(L"Geräte gewechselt: Ausgabe %ls, Mikrofon %ls, Puffer %u ms\n", audio.out.deviceName().c_str(),
                     audio.mic().active ? audio.mic().deviceName.c_str() : L"(keins)", audio.bufferMs);
        return ipc::Json(ipc::Json::Object{{"ok", true},
                                           {"outputDevice", handler.info.outputDevice},
                                           {"inputDevice", handler.info.inputDevice},
                                           {"bufferFrames", static_cast<std::uint64_t>(handler.info.bufferFrames)}});
    };

    logf(L"GDL-Host läuft\n  Ausgabe: %ls (%u Frames)\n  Mikrofon: %ls\n  Pipe: %ls\n  Beenden mit Strg+C\n",
                 audio.out.deviceName().c_str(), audio.out.bufferFrames(),
                 audio.mic().active ? audio.mic().deviceName.c_str() : L"(keins)", pipeNameForCurrentUser().c_str());

    // Watchdog:
    //  - Ausgabe verloren (Abziehen, Audiodienst-Neustart): jede Sekunde alles neu öffnen.
    //    Kein Wechsel auf ein anderes Gerät (keine stille Ausgabe über Lautsprecher).
    //  - Monitor über einen VoiceMeeter-Eingang: alle 3 s prüfen, ob VoiceMeeter läuft (Status für die Oberfläche).
    //  - Mikrofon verloren oder fehlt: alle 2 s nur das Mikrofon neu öffnen, Ausgabe läuft weiter.
    //    Bewusst kein Wechsel auf ein anderes Mikrofon (sonst wäre unbemerkt ein anderes Mikro offen).
    std::atomic<bool> audioFailed{false};
    std::thread watchdog([&] {
        ComScope threadCom;
        int attempts = 0, micAttempts = 0, tick = 0;
        while (WaitForSingleObject(g_stop, 1000) != WAIT_OBJECT_0) {
            ++tick;
            if (audio.state.load() != 0 || audio.lost()) {
                std::lock_guard lock(audio.reopenMutex);
                if (attempts == 0) logf(L"Ausgabegerät verloren – stelle wieder her\n");
                audio.state = 1;
                ++attempts;
                std::wstring e;
                // Kein stiller Wechsel auf ein anderes Gerät (Masterplan Kap. 3.2): der Monitor bleibt beim
                // gewählten Gerät, bis es zurück ist oder der Benutzer ein anderes wählt.
                if (audio.reopen(e)) {
                    logf(L"Audio wiederhergestellt nach %d Versuch(en): %ls\n", attempts, audio.out.deviceName().c_str());
                    attempts = 0;
                } else if (attempts == 1 || attempts % 10 == 0) {
                    logf(L"Ausgabegerät nicht verfügbar (%ls) – Versuch %d\n", e.c_str(), attempts);
                }
                continue;
            }
            attempts = 0;
            const bool inLost = audio.inputLost();
            if (inLost && micAttempts == 0) {
                logf(L"Mikrofon verloren – warte auf das Gerät\n");
                audio.micMissing = true;
            }
            if ((inLost || audio.micMissing.load()) && (inLost || tick % 2 == 0)) {
                ++micAttempts;
                std::wstring e;
                if (audio.reopenInput(e)) {
                    logf(L"Mikrofon wiederhergestellt nach %d Versuch(en): %ls\n", micAttempts, audio.mic().deviceName.c_str());
                    micAttempts = 0;
                } else if (micAttempts == 1 || micAttempts % 30 == 0) {
                    logf(L"Mikrofon nicht verfügbar (%ls) – Versuch %d\n", e.c_str(), micAttempts);
                }
            } else if (!audio.micMissing.load()) {
                micAttempts = 0;
            }
            // Frei belegte Quellen alle 2 s prüfen: fehlende Geräte/Programme werden verbunden, sobald sie da
            // sind; beendete Programme beim Neustart wieder abgegriffen. Die Ausgabe läuft dabei weiter.
            if (tick % 2 == 1) audio.refreshSources();
            if (tick % 3 == 0) {
                std::lock_guard lock(audio.reopenMutex);
                const bool idle = isVoicemeeterDevice(audio.out.deviceName()) && !voicemeeterRunning();
                if (idle != audio.monitorViaVoicemeeterIdle.exchange(idle))
                    logf(idle ? L"VoiceMeeter beendet – Monitor \"%ls\" ist jetzt stumm\n" : L"VoiceMeeter läuft wieder – Monitor \"%ls\" aktiv\n",
                         audio.out.deviceName().c_str());
            }
        }
    });

    server.run(handler, g_stop, audioFailed);  // Steuer-Thread

    SetEvent(g_stop);
    unmuteOurs();
    watchdog.join();
    for (auto& in : audio.inputs) in->stream.stop();
    audio.closeFeeds();
    audio.out.stop();
    logf(L"Host beendet. Underruns %llu, Drift-Korrekturen %llu, Anfragen %llu%ls\n",
                 static_cast<unsigned long long>(audio.underruns.load()), static_cast<unsigned long long>(audio.drops.load()),
                 static_cast<unsigned long long>(server.requests()), audioFailed ? L"  (GERÄT VERLOREN)" : L"");
    return audioFailed ? 4 : 0;
}
