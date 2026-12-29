#pragma once
// Windows-Core-Audio-Backend: MMDevice-Enumeration, Hotplug-Ereignisse,
// ereignisgesteuerte WASAPI-Streams (Shared Mode) und Audio-Session-Erkennung.
// Nur unter Windows verfügbar.

#ifndef _WIN32
#error "wasapi.hpp ist nur für Windows-Ziele bestimmt"
#endif

#include <atomic>
#include <cstdint>
#include <deque>
#include <functional>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace gdl::engine::win {

// RAII für COM im Multithreaded Apartment.
class ComScope {
public:
    ComScope();
    ~ComScope();
    ComScope(const ComScope&) = delete;
    ComScope& operator=(const ComScope&) = delete;
    bool ok() const noexcept { return ok_; }

private:
    bool ok_ = false;
    bool uninit_ = false;
};

enum class Flow { Render, Capture };

struct DeviceInfo {
    std::wstring id;  // stabile Endpunkt-ID von Windows
    std::wstring friendlyName;
    Flow flow = Flow::Render;
    std::uint32_t state = 0;  // DEVICE_STATE_*
    bool defaultConsole = false;
    bool defaultCommunications = false;
    std::uint32_t mixSampleRate = 0;
    std::uint16_t mixChannels = 0;
};

std::wstring describeHresult(long hr);

// Listet Endpunkte. Bei Fehler leerer Vektor und Fehlertext in error.
std::vector<DeviceInfo> enumerateDevices(Flow flow, bool includeInactive, std::wstring& error);

// Stummschaltung eines Endpunkts in Windows (wirkt für alle Programme, z. B. Discord).
// wasMuted (optional) erhält den Zustand vorher. false bei Fehler (Text in error).
bool setEndpointMute(const std::wstring& id, bool mute, bool* wasMuted, std::wstring& error);

struct DeviceEvent {
    enum class Kind { Added, Removed, StateChanged, DefaultChanged, PropertyChanged } kind;
    std::wstring deviceId;
    std::uint32_t newState = 0;
    int flow = -1;  // EDataFlow bei DefaultChanged
    int role = -1;  // ERole bei DefaultChanged
};

// Beobachtet Hotplug, Zustands- und Standardgerätewechsel. Ereignisse werden
// gepuffert und vom Steuer-Thread mit poll() abgeholt (nie im Audio-Thread).
class DeviceWatcher {
public:
    DeviceWatcher();
    ~DeviceWatcher();
    bool start(std::wstring& error);
    void stop();
    std::vector<DeviceEvent> poll();

    struct Impl;

private:
    std::unique_ptr<Impl> impl_;
};

struct StreamStats {
    std::atomic<std::uint64_t> callbacks{0};
    std::atomic<std::uint64_t> frames{0};
    std::atomic<std::uint64_t> discontinuities{0};  // Glitches laut WASAPI
    std::atomic<std::uint64_t> silentPackets{0};
    std::atomic<std::uint64_t> maxCallbackMicros{0};
};

class WasapiStream {
public:
    enum class Mode { Render, Capture, Loopback };

    // Render: Callback füllt `interleaved` (frames * channels).
    // Capture/Loopback: Callback erhält die gelesenen Samples.
    using Callback = std::function<void(float* interleaved, std::uint32_t frames)>;

    WasapiStream();
    ~WasapiStream();
    WasapiStream(const WasapiStream&) = delete;
    WasapiStream& operator=(const WasapiStream&) = delete;

    // deviceId leer = Windows-Standardgerät (für Loopback: Standard-Wiedergabegerät).
    // Format wird per AUTOCONVERTPCM auf float32 / sampleRate / channels konvertiert.
    bool open(const std::wstring& deviceId, Mode mode, std::uint32_t sampleRate, std::uint16_t channels,
              std::uint32_t bufferMs, std::wstring& error);
    // Nimmt nur den Ton eines Programms samt Unterprozessen auf (Process Loopback, Windows 10 2004+),
    // unabhängig davon, auf welchem Wiedergabegerät es spielt. Kein Treiber nötig.
    bool openProcessLoopback(std::uint32_t processId, std::uint32_t sampleRate, std::uint16_t channels,
                             std::uint32_t bufferMs, std::wstring& error);
    bool start(Callback cb, std::wstring& error);
    void stop();

    bool running() const noexcept { return running_.load(); }
    bool deviceLost() const noexcept { return deviceLost_.load(); }
    std::uint32_t bufferFrames() const noexcept { return bufferFrames_; }
    double streamLatencyMs() const noexcept { return latencyMs_; }
    std::uint32_t sampleRate() const noexcept { return sampleRate_; }
    std::uint16_t channels() const noexcept { return channels_; }
    const StreamStats& stats() const noexcept { return stats_; }
    const std::wstring& deviceName() const noexcept { return deviceName_; }

    struct Impl;

private:
    void threadMain();
    bool initClient(unsigned long flags, std::uint32_t bufferMs, std::wstring& error);

    std::unique_ptr<Impl> impl_;
    Mode mode_ = Mode::Render;
    std::uint32_t sampleRate_ = 48000;
    std::uint16_t channels_ = 2;
    std::uint32_t bufferFrames_ = 0;
    double latencyMs_ = 0.0;
    std::wstring deviceName_;
    Callback callback_;
    std::thread thread_;
    std::atomic<bool> running_{false};
    std::atomic<bool> deviceLost_{false};
    StreamStats stats_;
};

struct SessionInfo {
    std::uint32_t processId = 0;
    std::wstring processPath;  // stabile Identität: ausführbare Datei, nicht nur PID
    std::wstring displayName;
    std::wstring sessionIdentifier;
    std::wstring deviceName;
    int state = 0;  // AudioSessionState
    bool systemSounds = false;
};

// Benutzer-SID des laufenden Prozesses und Pipe-Name des Hosts (\\.\pipe\GdlAudioStudio.<SID>).
std::wstring currentUserSid();
std::wstring hostPipeName();

// Listet Audio-Sessions auf allen aktiven Wiedergabegeräten.
std::vector<SessionInfo> enumerateSessions(std::wstring& error);

// Lesbarer Programmname aus der Versionsinfo der Datei ("Spotify"); leer, wenn keiner hinterlegt ist.
std::wstring processDescription(const std::wstring& imagePath);

// Hauptprozess eines Programms: läuft mit diesem Dateinamen (z. B. "Discord.exe", ohne Pfad,
// Groß-/Kleinschreibung egal) und wurde nicht von einem gleichnamigen Prozess gestartet.
// Bei mehreren der älteste. 0, wenn das Programm nicht läuft.
std::uint32_t findRootProcess(const std::wstring& exeName);

// true, solange der Prozess läuft.
bool processAlive(std::uint32_t processId);

// Alle laufenden Prozesse mit diesem Dateinamen (z. B. "Spotify.exe").
std::vector<std::uint32_t> findProcesses(const std::wstring& exeName);

// Ausgabegerät eines Programms festlegen, wie unter "App-Lautstärke und Geräteeinstellungen"
// (Windows speichert es dauerhaft je Programm). Leere deviceId = zurück auf Windows-Standard.
bool setAppRenderDevice(std::uint32_t processId, const std::wstring& deviceId, std::wstring& err);
// Aktuell gespeichertes Ausgabegerät eines Programms (Endpunkt-ID), leer = Standard.
std::wstring getAppRenderDevice(std::uint32_t processId);

}  // namespace gdl::engine::win
