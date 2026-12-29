// gdl-engine-cli: kleinster echter Signalpfad durch die GDL-Engine über WASAPI.
//
//   gdl-engine-cli devices [--all]
//   gdl-engine-cli sessions
//   gdl-engine-cli watch [--seconds N]
//   gdl-engine-cli tone [--out ID] [--seconds N] [--freq HZ] [--level DB]
//   gdl-engine-cli passthrough [--in ID] [--out ID] [--seconds N] [--gain DB] [--buffer MS]
//   gdl-engine-cli record (--loopback [--from ID] | --in ID) --file PFAD [--seconds N]
//   gdl-engine-cli hoststatus       (fragt einen laufenden gdl-host über die Named Pipe ab)
//
// Ohne ID wird das Windows-Standardgerät verwendet. Das Werkzeug ändert niemals
// Standardgeräte oder Systemeinstellungen.

#include "gdl/engine/db.hpp"
#include "gdl/engine/engine.hpp"
#include "gdl/engine/spsc_ring.hpp"
#include "gdl/engine/test_signal.hpp"
#include "gdl/engine/wav_writer.hpp"
#include "gdl/engine/win/wasapi.hpp"

#include <fcntl.h>
#include <io.h>
#include <windows.h>

#include <algorithm>
#include <chrono>
#include <cstdio>
#include <cwchar>
#include <map>
#include <string>
#include <thread>
#include <vector>

using namespace gdl::engine;
using namespace gdl::engine::win;

namespace {

constexpr std::uint32_t kRate = 48000;
constexpr std::size_t kMaxBlock = 4096;

struct Args {
    std::wstring command;
    std::map<std::wstring, std::wstring> opts;
    bool has(const wchar_t* k) const { return opts.contains(k); }
    std::wstring str(const wchar_t* k, std::wstring def = L"") const {
        auto it = opts.find(k);
        return it == opts.end() ? def : it->second;
    }
    double num(const wchar_t* k, double def) const {
        auto it = opts.find(k);
        return it == opts.end() || it->second.empty() ? def : std::wcstod(it->second.c_str(), nullptr);
    }
};

Args parse(int argc, wchar_t** argv) {
    Args a;
    if (argc > 1) a.command = argv[1];
    for (int i = 2; i < argc; ++i) {
        std::wstring k = argv[i];
        if (k.rfind(L"--", 0) != 0) continue;
        std::wstring v;
        if (i + 1 < argc && std::wstring(argv[i + 1]).rfind(L"--", 0) != 0) v = argv[++i];
        a.opts[k.substr(2)] = v;
    }
    return a;
}

std::wstring dbText(float lin) {
    wchar_t b[32];
    const float db = linearToDb(lin);
    if (std::isinf(db)) return L"  -inf";
    std::swprintf(b, 32, L"%6.1f", static_cast<double>(db));
    return b;
}

int usage() {
    std::wprintf(
        L"GameDeLux Audio System (GAS) – Engine-Werkzeug\n\n"
        L"  devices [--all]                 Wiedergabe- und Aufnahmegeräte auflisten\n"
        L"  sessions                        Audio-Sessions (Apps) auflisten\n"
        L"  watch [--seconds N]             Hotplug-/Standardgeräte-Ereignisse beobachten\n"
        L"  tone [--out ID] [--seconds N] [--freq HZ] [--level DB]\n"
        L"                                  Testton über Engine-Graph ausgeben (Standard -20 dBFS)\n"
        L"  passthrough [--in ID] [--out ID] [--seconds N] [--gain DB] [--buffer MS]\n"
        L"                                  Mikrofon -> Kanal -> Master -> Ausgang (Kopfhörer verwenden!)\n"
        L"  record (--loopback [--from ID] | --in ID) --file PFAD [--seconds N]\n"
        L"                                  Aufnahme durch die Engine in 32-Bit-Float-WAV\n"
        L"  hoststatus                      Laufenden GDL-Host über die Named Pipe abfragen\n"
        L"  appmeter (--exe DATEI.exe | --device NAME) [--seconds N]\n"
        L"                                  Pegel messen, der beim Abgreifen eines Programms/Wiedergabegeräts ankommt\n"
        L"  cabletest                       GDL-Treiber: Ton in jede Einspeisung, Pegel am Aufnahmegerät messen\n"
        L"  approute --exe DATEI.exe [--device NAME | --reset]\n"
        L"                                  Ausgabegerät eines Programms anzeigen/setzen (wie Windows-Lautstärkemixer)\n");
    return 2;
}

void printDevices(Flow flow, bool all) {
    std::wstring err;
    auto list = enumerateDevices(flow, all, err);
    std::wprintf(L"\n%ls\n", flow == Flow::Render ? L"== Wiedergabegeräte ==" : L"== Aufnahmegeräte ==");
    if (!err.empty()) std::wprintf(L"  Fehler: %ls\n", err.c_str());
    for (const auto& d : list) {
        std::wprintf(L"  %ls%ls %ls\n      id=%ls  mix=%u Hz/%u ch  state=%u\n", d.defaultConsole ? L"[Standard]" : L"",
                     d.defaultCommunications ? L"[Kommunikation]" : L"", d.friendlyName.c_str(), d.id.c_str(),
                     d.mixSampleRate, d.mixChannels, d.state);
    }
}

// Engine mit einem Eingang und einem Master-Ausgang.
struct SimpleChain {
    Engine engine;
    Uuid input, master, route;
    std::vector<float> inL, inR, outL, outR;
    const float* inPtr[2];
    float* outPtr[2];

    SimpleChain(const char* inputName, std::uint8_t channels, float masterDb)
        : engine([] {
              EngineConfig c;
              c.sampleRate = kRate;
              c.maxBlockFrames = kMaxBlock;
              c.limits.externalInputs = 1;
              c.limits.externalOutputs = 1;
              return c;
          }()),
          inL(kMaxBlock), inR(kMaxBlock), outL(kMaxBlock), outR(kMaxBlock) {
        GraphModel m;
        NodeDesc in;
        in.id = input = Uuid::generate();
        in.kind = NodeKind::Input;
        in.name = inputName;
        in.channels = channels;
        in.inputBinding = 0;
        NodeDesc ms;
        ms.id = master = Uuid::generate();
        ms.kind = NodeKind::Master;
        ms.name = "Master";
        ms.outputBinding = 0;
        ms.faderDb = masterDb;
        RouteDesc r;
        r.id = route = Uuid::generate();
        r.source = input;
        r.target = master;
        m.nodes = {in, ms};
        m.routes = {r};
        auto res = engine.commit(m);
        if (!res.committed) std::wprintf(L"Graph-Commit fehlgeschlagen\n");
        inPtr[0] = inL.data();
        inPtr[1] = inR.data();
        outPtr[0] = outL.data();
        outPtr[1] = outR.data();
    }

    // Verarbeitet n <= kMaxBlock Frames aus inL/inR nach outL/outR.
    void process(std::size_t n) noexcept {
        ProcessIo io;
        io.inputs = inPtr;
        io.inputCount = 1;
        io.outputs = outPtr;
        io.outputCount = 1;
        io.frames = n;
        engine.process(io);
    }

    void printMeter(double t) {
        auto mm = engine.takeMeter(master);
        auto mi = engine.takeMeter(input);
        if (!mm || !mi) return;
        std::wprintf(L"  t=%5.1fs  In %ls dB  Master L %ls R %ls dBFS (RMS L %ls)  Clips %u\n", t,
                     dbText(mi->peakPre).c_str(), dbText(mm->peakL).c_str(), dbText(mm->peakR).c_str(),
                     dbText(mm->rmsL).c_str(), mm->clipCount);
    }
};

void printStream(const wchar_t* label, const WasapiStream& s) {
    std::wprintf(L"%ls: %ls  Puffer %u Frames (%.1f ms), Stream-Latenz %.1f ms\n", label, s.deviceName().c_str(),
                 s.bufferFrames(), 1000.0 * s.bufferFrames() / s.sampleRate(), s.streamLatencyMs());
}

void printStats(const wchar_t* label, const WasapiStream& s) {
    std::wprintf(L"%ls: Callbacks %llu, Frames %llu, Glitches %llu, max. Callback %llu us%ls\n", label,
                 static_cast<unsigned long long>(s.stats().callbacks.load()),
                 static_cast<unsigned long long>(s.stats().frames.load()),
                 static_cast<unsigned long long>(s.stats().discontinuities.load()),
                 static_cast<unsigned long long>(s.stats().maxCallbackMicros.load()), s.deviceLost() ? L"  GERÄT VERLOREN" : L"");
}

int cmdTone(const Args& a) {
    const double seconds = a.num(L"seconds", 5);
    const double freq = a.num(L"freq", 1000);
    const float level = static_cast<float>(std::min(a.num(L"level", -20), -3.0));
    SimpleChain chain("Testsignal", 2, 0.0f);
    SineGenerator gen(kRate, freq, level);

    WasapiStream out;
    std::wstring err;
    if (!out.open(a.str(L"out"), WasapiStream::Mode::Render, kRate, 2, 20, err)) {
        std::wprintf(L"Ausgabe: %ls\n", err.c_str());
        return 1;
    }
    printStream(L"Ausgabe", out);
    std::wprintf(L"Testton %.0f Hz bei %.1f dBFS für %.1f s\n", freq, static_cast<double>(level), seconds);
    auto cb = [&](float* inter, std::uint32_t frames) {
        std::uint32_t done = 0;
        while (done < frames) {
            const auto n = static_cast<std::size_t>(std::min<std::uint32_t>(frames - done, kMaxBlock));
            gen.renderStereo(chain.inL.data(), chain.inR.data(), n);
            chain.process(n);
            for (std::size_t i = 0; i < n; ++i) {
                inter[(done + i) * 2] = chain.outL[i];
                inter[(done + i) * 2 + 1] = chain.outR[i];
            }
            done += static_cast<std::uint32_t>(n);
        }
    };
    if (!out.start(cb, err)) {
        std::wprintf(L"Start: %ls\n", err.c_str());
        return 1;
    }
    const auto t0 = std::chrono::steady_clock::now();
    while (out.running()) {
        std::this_thread::sleep_for(std::chrono::milliseconds(250));
        const double t = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
        chain.printMeter(t);
        if (t >= seconds) break;
    }
    out.stop();
    printStats(L"Ausgabe", out);
    return out.deviceLost() ? 1 : 0;
}

int cmdPassthrough(const Args& a) {
    const double seconds = a.num(L"seconds", 10);
    const float gain = static_cast<float>(a.num(L"gain", 0));
    const auto bufMs = static_cast<std::uint32_t>(a.num(L"buffer", 10));
    SimpleChain chain("Mic", 1, gain);
    SpscRing<float> ring(kRate * 2);  // 1 s Stereo-Puffer zwischen den Geräteuhren
    std::atomic<std::uint64_t> underruns{0}, drops{0};

    WasapiStream in, out;
    std::wstring err;
    if (!in.open(a.str(L"in"), WasapiStream::Mode::Capture, kRate, 2, bufMs, err)) {
        std::wprintf(L"Eingang: %ls\n", err.c_str());
        return 1;
    }
    if (!out.open(a.str(L"out"), WasapiStream::Mode::Render, kRate, 2, bufMs, err)) {
        std::wprintf(L"Ausgang: %ls\n", err.c_str());
        return 1;
    }
    printStream(L"Eingang", in);
    printStream(L"Ausgang", out);
    std::wprintf(L"HINWEIS: Kopfhörer verwenden. Über Lautsprecher entsteht Rückkopplung.\n");

    // Zielfüllstand: zwei Ausgabeperioden. Drift wird vorerst durch Verwerfen
    // überschüssiger Samples ausgeglichen; adaptives Resampling folgt (Phase 5).
    const std::size_t target = static_cast<std::size_t>(out.bufferFrames()) * 2 * 2;
    std::vector<float> scratch(kMaxBlock * 2);

    auto capCb = [&](float* inter, std::uint32_t frames) {
        const std::size_t n = static_cast<std::size_t>(frames) * 2;
        if (ring.pushBulk({inter, n}) < n) ++drops;
    };
    // Vorlauf: Bis der Ring einmal den Zielfüllstand erreicht hat, Stille ausgeben.
    // Das ist kein Underrun, sondern der Start zweier unabhängiger Geräteuhren.
    bool primed = false;
    auto outCb = [&](float* inter, std::uint32_t frames) {
        if (!primed) {
            if (ring.sizeApprox() < target) {
                std::fill(inter, inter + static_cast<std::size_t>(frames) * 2, 0.0f);
                return;
            }
            primed = true;
        }
        while (ring.sizeApprox() > target * 3) {
            ring.popBulk({scratch.data(), std::min<std::size_t>(scratch.size(), ring.sizeApprox() - target)});
            ++drops;
        }
        std::uint32_t done = 0;
        while (done < frames) {
            const auto n = static_cast<std::size_t>(std::min<std::uint32_t>(frames - done, kMaxBlock));
            const std::size_t got = ring.popBulk({scratch.data(), n * 2});
            if (got < n * 2) {
                std::fill(scratch.begin() + static_cast<std::ptrdiff_t>(got), scratch.begin() + static_cast<std::ptrdiff_t>(n * 2), 0.0f);
                ++underruns;
            }
            for (std::size_t i = 0; i < n; ++i) {
                chain.inL[i] = scratch[i * 2];
                chain.inR[i] = scratch[i * 2 + 1];
            }
            chain.process(n);
            for (std::size_t i = 0; i < n; ++i) {
                inter[(done + i) * 2] = chain.outL[i];
                inter[(done + i) * 2 + 1] = chain.outR[i];
            }
            done += static_cast<std::uint32_t>(n);
        }
    };
    if (!in.start(capCb, err) || !out.start(outCb, err)) {
        std::wprintf(L"Start: %ls\n", err.c_str());
        return 1;
    }
    const auto t0 = std::chrono::steady_clock::now();
    while (in.running() && out.running()) {
        std::this_thread::sleep_for(std::chrono::milliseconds(250));
        const double t = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
        chain.printMeter(t);
        if (t >= seconds) break;
    }
    in.stop();
    out.stop();
    printStats(L"Eingang", in);
    printStats(L"Ausgang", out);
    std::wprintf(L"Underruns %llu, Drift-Korrekturen/Überläufe %llu\n", static_cast<unsigned long long>(underruns.load()),
                 static_cast<unsigned long long>(drops.load()));
    return (in.deviceLost() || out.deviceLost()) ? 1 : 0;
}

int cmdRecord(const Args& a) {
    const double seconds = a.num(L"seconds", 5);
    const std::wstring file = a.str(L"file");
    if (file.empty()) return usage();
    const bool loopback = a.has(L"loopback");
    SimpleChain chain(loopback ? "System Capture" : "Input", 2, 0.0f);
    SpscRing<float> ring(kRate * 4);
    std::atomic<std::uint64_t> overflows{0};

    WasapiStream in;
    std::wstring err;
    const auto mode = loopback ? WasapiStream::Mode::Loopback : WasapiStream::Mode::Capture;
    if (!in.open(loopback ? a.str(L"from") : a.str(L"in"), mode, kRate, 2, 20, err)) {
        std::wprintf(L"Eingang: %ls\n", err.c_str());
        return 1;
    }
    printStream(loopback ? L"Loopback" : L"Eingang", in);
    WavWriter wav;
    if (!wav.open(file, kRate, 2)) {
        std::wprintf(L"Datei kann nicht geschrieben werden: %ls\n", file.c_str());
        return 1;
    }
    std::vector<float> outInter(kMaxBlock * 2);
    auto cb = [&](float* inter, std::uint32_t frames) {
        std::uint32_t done = 0;
        while (done < frames) {
            const auto n = static_cast<std::size_t>(std::min<std::uint32_t>(frames - done, kMaxBlock));
            for (std::size_t i = 0; i < n; ++i) {
                chain.inL[i] = inter[(done + i) * 2];
                chain.inR[i] = inter[(done + i) * 2 + 1];
            }
            chain.process(n);
            for (std::size_t i = 0; i < n; ++i) {
                outInter[i * 2] = chain.outL[i];
                outInter[i * 2 + 1] = chain.outR[i];
            }
            if (ring.pushBulk({outInter.data(), n * 2}) < n * 2) ++overflows;
            done += static_cast<std::uint32_t>(n);
        }
    };
    if (!in.start(cb, err)) {
        std::wprintf(L"Start: %ls\n", err.c_str());
        return 1;
    }
    if (loopback) std::wprintf(L"Loopback liefert nur Daten, während auf dem Gerät etwas wiedergegeben wird.\n");
    std::vector<float> chunk(kMaxBlock * 2);
    const auto t0 = std::chrono::steady_clock::now();
    auto lastMeter = t0;
    while (in.running()) {
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
        std::size_t got;
        while ((got = ring.popBulk(chunk)) > 0) wav.write({chunk.data(), got - got % 2});
        const auto now = std::chrono::steady_clock::now();
        if (now - lastMeter >= std::chrono::milliseconds(250)) {
            lastMeter = now;
            chain.printMeter(std::chrono::duration<double>(now - t0).count());
        }
        if (std::chrono::duration<double>(now - t0).count() >= seconds) break;
    }
    in.stop();
    std::size_t got;
    while ((got = ring.popBulk(chunk)) > 0) wav.write({chunk.data(), got - got % 2});
    const auto frames = wav.framesWritten();
    const bool closed = wav.close();
    printStats(loopback ? L"Loopback" : L"Eingang", in);
    std::wprintf(L"Geschrieben: %ls, %llu Frames (%.2f s), Überläufe %llu%ls\n", file.c_str(),
                 static_cast<unsigned long long>(frames), static_cast<double>(frames) / kRate,
                 static_cast<unsigned long long>(overflows.load()), closed ? L"" : L"  SCHREIBFEHLER");
    return closed && !in.deviceLost() ? 0 : 1;
}

// Eine Anfrage an den Host senden und genau eine Antwortzeile lesen (Meter-Ereignisse überspringen).
std::string hostRequest(HANDLE pipe, const std::string& line) {
    std::string out = line + "\n";
    DWORD n = 0;
    if (!WriteFile(pipe, out.data(), static_cast<DWORD>(out.size()), &n, nullptr)) return {};
    std::string buf;
    char chunk[4096];
    while (true) {
        auto pos = buf.find('\n');
        if (pos != std::string::npos) {
            std::string reply = buf.substr(0, pos);
            buf.erase(0, pos + 1);
            if (reply.find("\"event\"") == std::string::npos) return reply;
            continue;
        }
        if (!ReadFile(pipe, chunk, sizeof chunk, &n, nullptr) || n == 0) return {};
        buf.append(chunk, n);
    }
}

int cmdHostStatus() {
    const std::wstring name = hostPipeName();
    // Der Host öffnet beim Start erst die Geräte; bis zu 10 s auf die Pipe warten.
    bool available = false;
    for (int i = 0; i < 40 && !available; ++i) {
        available = WaitNamedPipeW(name.c_str(), 250) != FALSE;
        if (!available) Sleep(250);
    }
    if (!available) {
        std::wprintf(L"Kein GDL-Host erreichbar (%ls). Läuft gdl-host, und ist die Oberfläche geschlossen?\n", name.c_str());
        return 1;
    }
    HANDLE pipe = CreateFileW(name.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
    if (pipe == INVALID_HANDLE_VALUE) {
        std::wprintf(L"Verbindung abgelehnt: %ls\n", describeHresult(static_cast<long>(HRESULT_FROM_WIN32(GetLastError()))).c_str());
        return 1;
    }
    for (const char* req : {R"({"v":1,"id":1,"cmd":"hello"})", R"({"v":1,"id":2,"cmd":"getSnapshot"})",
                            R"({"v":1,"id":3,"cmd":"setFader","node":"00000000-0000-4000-8000-000000000000","db":0})"}) {
        const std::string reply = hostRequest(pipe, req);
        std::wprintf(L"> %hs\n< %hs\n", req, reply.c_str());
        if (reply.empty()) {
            CloseHandle(pipe);
            return 1;
        }
    }
    CloseHandle(pipe);
    return 0;
}

int cmdSessions() {
    std::wstring err;
    auto list = enumerateSessions(err);
    if (!err.empty()) std::wprintf(L"Fehler: %ls\n", err.c_str());
    static const wchar_t* states[] = {L"inaktiv", L"aktiv", L"abgelaufen"};
    for (const auto& s : list) {
        std::wprintf(L"  PID %-6u %-10ls %ls%ls\n      Gerät: %ls\n      Pfad: %ls\n", s.processId,
                     states[std::clamp(s.state, 0, 2)], s.systemSounds ? L"[Systemklänge] " : L"", s.displayName.c_str(),
                     s.deviceName.c_str(), s.processPath.c_str());
    }
    std::wprintf(L"%zu Sessions\n", list.size());
    return 0;
}

// Misst, was beim Abgreifen tatsächlich ankommt (Process Loopback bzw. Geräte-Loopback), alle 0,5 s.
int cmdAppMeter(const Args& a) {
    const std::wstring exe = a.str(L"exe", L"");
    const std::wstring dev = a.str(L"device", L"");
    const double seconds = a.num(L"seconds", 6);
    WasapiStream st;
    std::wstring err;
    bool ok = false;
    if (!exe.empty()) {
        const std::uint32_t pid = findRootProcess(exe);
        std::wprintf(L"Programm %ls: Hauptprozess PID %u\n", exe.c_str(), pid);
        if (pid == 0) return 1;
        ok = st.openProcessLoopback(pid, 48000, 2, 20, err);
    } else if (!dev.empty()) {
        std::wstring e2;
        std::wstring id;
        for (const auto& d : enumerateDevices(Flow::Render, false, e2))
            if (d.friendlyName == dev || d.friendlyName.rfind(dev + L" (", 0) == 0) id = d.id;
        std::wprintf(L"Gerät %ls: %ls\n", dev.c_str(), id.empty() ? L"NICHT GEFUNDEN" : id.c_str());
        if (id.empty()) return 1;
        ok = st.open(id, WasapiStream::Mode::Loopback, 48000, 2, 20, err);
    } else {
        return usage();
    }
    if (!ok) {
        std::wprintf(L"Öffnen fehlgeschlagen: %ls\n", err.c_str());
        return 1;
    }
    std::atomic<float> peak{0.0f};
    std::atomic<std::uint64_t> frames{0};
    if (!st.start([&](float* d, std::uint32_t n) {
            float p = peak.load(std::memory_order_relaxed);
            for (std::uint32_t i = 0; i < n * 2; ++i) p = std::max(p, std::fabs(d[i]));
            peak.store(p, std::memory_order_relaxed);
            frames += n;
        }, err)) {
        std::wprintf(L"Start fehlgeschlagen: %ls\n", err.c_str());
        return 1;
    }
    const auto t0 = std::chrono::steady_clock::now();
    while (std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count() < seconds) {
        std::this_thread::sleep_for(std::chrono::milliseconds(500));
        std::wprintf(L"  Spitze %ls dBFS   Frames gesamt %llu\n", dbText(peak.exchange(0.0f)).c_str(),
                     static_cast<unsigned long long>(frames.load()));
    }
    st.stop();
    return 0;
}

// Prüft die virtuellen Kabel des GAS-Treibers: 1-kHz-Ton (-20 dBFS) auf "GAS INTERN …" abspielen und
// gleichzeitig am zugehörigen Aufnahmegerät messen. Erwartet etwa -20 dBFS Spitze.
int cmdCableTest() {
    struct Cable { const wchar_t* feed; const wchar_t* capture; };
    const Cable cables[] = {
        {L"GAS INTERN STREAM", L"GAS STREAM OUT"},
        {L"GAS INTERN RECORDING", L"GAS RECORDING OUT"},
        {L"GAS INTERN CHAT MIC", L"GAS CHAT MIC OUT"},
        {L"GAS INTERN VOD", L"GAS VOD OUT"},
        {L"GAS INTERN AUX 1", L"GAS AUX 1 OUT"},
        {L"GAS INTERN AUX 2", L"GAS AUX 2 OUT"},
        {L"GAS INTERN AUX 3", L"GAS AUX 3 OUT"},
        {L"GAS INTERN AUX 4", L"GAS AUX 4 OUT"},
        {L"GAS INTERN AUX 5", L"GAS AUX 5 OUT"},
    };
    auto find = [](Flow flow, const std::wstring& name) {
        std::wstring e;
        for (const auto& d : enumerateDevices(flow, false, e))
            if (d.friendlyName == name || d.friendlyName.rfind(name + L" (", 0) == 0) return d.id;
        return std::wstring();
    };
    int failed = 0;
    for (const auto& cb : cables) {
        const std::wstring feedId = find(Flow::Render, cb.feed), capId = find(Flow::Capture, cb.capture);
        std::wprintf(L"%ls -> %ls\n", cb.feed, cb.capture);
        if (feedId.empty() || capId.empty()) {
            std::wprintf(L"  FEHLT: %ls\n", feedId.empty() ? cb.feed : cb.capture);
            ++failed;
            continue;
        }
        WasapiStream out, in;
        std::wstring err;
        std::atomic<float> peak{0.0f};
        std::atomic<std::uint64_t> frames{0};
        double phase = 0.0;
        if (!in.open(capId, WasapiStream::Mode::Capture, 48000, 2, 20, err) ||
            !in.start([&](float* d, std::uint32_t n) {
                float p = peak.load(std::memory_order_relaxed);
                for (std::uint32_t i = 0; i < n * 2; ++i) p = std::max(p, std::fabs(d[i]));
                peak.store(p, std::memory_order_relaxed);
                frames += n;
            }, err) ||
            !out.open(feedId, WasapiStream::Mode::Render, 48000, 2, 20, err) ||
            !out.start([&](float* d, std::uint32_t n) {
                for (std::uint32_t i = 0; i < n; ++i) {
                    const float v = 0.1f * static_cast<float>(std::sin(phase));
                    phase += 2.0 * 3.14159265358979 * 1000.0 / 48000.0;
                    d[i * 2] = v;
                    d[i * 2 + 1] = v;
                }
            }, err)) {
            std::wprintf(L"  Fehler: %ls\n", err.c_str());
            ++failed;
            continue;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(800));
        peak = 0.0f;  // Einschwingen ignorieren
        std::this_thread::sleep_for(std::chrono::milliseconds(2000));
        const float p = peak.load();
        out.stop();
        in.stop();
        const bool ok = p > 0.05f && p < 0.2f;  // -20 dBFS ± ~6 dB
        std::wprintf(L"  Spitze am Aufnahmegerät %ls dBFS (%llu Frames) – %ls\n", dbText(p).c_str(),
                     static_cast<unsigned long long>(frames.load()), ok ? L"OK" : L"FEHLER");
        if (!ok) ++failed;
    }
    std::wprintf(failed == 0 ? L"ALLE KABEL OK\n" : L"%d Kabel fehlerhaft\n", failed);
    return failed == 0 ? 0 : 1;
}

int cmdAppRoute(const Args& a) {
    const std::wstring exe = a.str(L"exe", L"");
    if (exe.empty()) return usage();
    const auto pids = findProcesses(exe);
    if (pids.empty()) {
        std::wprintf(L"%ls läuft nicht\n", exe.c_str());
        return 1;
    }
    std::wstring e;
    auto nameOf = [&](const std::wstring& id) {
        if (id.empty()) return std::wstring(L"Standard");
        for (const auto& d : enumerateDevices(Flow::Render, false, e))
            if (d.id == id) return d.friendlyName;
        return id;
    };
    const bool reset = a.opts.count(L"reset") > 0;
    const std::wstring dev = a.str(L"device", L"");
    if (reset || !dev.empty()) {
        std::wstring id;
        if (!reset) {
            for (const auto& d : enumerateDevices(Flow::Render, false, e))
                if (d.friendlyName == dev || d.friendlyName.rfind(dev + L" (", 0) == 0) id = d.id;
            if (id.empty()) {
                std::wprintf(L"Gerät %ls nicht gefunden\n", dev.c_str());
                return 1;
            }
        }
        const std::uint32_t root = findRootProcess(exe);
        int okCount = 0;
        for (std::uint32_t pid : pids) {
            std::wstring err;
            const bool ok = setAppRenderDevice(pid, id, err);
            okCount += ok ? 1 : 0;
            std::wprintf(L"  PID %-6u%ls setzen: %ls\n", pid, pid == root ? L" (Haupt)" : L"", ok ? L"OK" : err.c_str());
        }
        if (okCount == 0) return 1;
    }
    for (std::uint32_t pid : pids) std::wprintf(L"  PID %-6u -> %ls\n", pid, nameOf(getAppRenderDevice(pid)).c_str());
    return 0;
}

int cmdWatch(const Args& a) {
    DeviceWatcher watcher;
    std::wstring err;
    if (!watcher.start(err)) {
        std::wprintf(L"Fehler: %ls\n", err.c_str());
        return 1;
    }
    const double seconds = a.num(L"seconds", 30);
    std::wprintf(L"Beobachte Geräteereignisse für %.0f s (Gerät an-/abstecken) ...\n", seconds);
    static const wchar_t* kinds[] = {L"HINZUGEFÜGT", L"ENTFERNT", L"ZUSTAND", L"STANDARD", L"EIGENSCHAFT"};
    const auto t0 = std::chrono::steady_clock::now();
    while (std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count() < seconds) {
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
        for (const auto& e : watcher.poll()) {
            std::wprintf(L"  %-12ls state=%u flow=%d role=%d  %ls\n", kinds[static_cast<int>(e.kind)], e.newState, e.flow,
                         e.role, e.deviceId.c_str());
        }
    }
    return 0;
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    _setmode(_fileno(stdout), _O_U8TEXT);
    ComScope com;
    if (!com.ok()) {
        std::wprintf(L"COM-Initialisierung fehlgeschlagen\n");
        return 1;
    }
    const Args a = parse(argc, argv);
    if (a.command == L"devices") {
        printDevices(Flow::Render, a.has(L"all"));
        printDevices(Flow::Capture, a.has(L"all"));
        return 0;
    }
    if (a.command == L"sessions") return cmdSessions();
    if (a.command == L"appmeter") return cmdAppMeter(a);
    if (a.command == L"cabletest") return cmdCableTest();
    if (a.command == L"approute") return cmdAppRoute(a);
    if (a.command == L"watch") return cmdWatch(a);
    if (a.command == L"tone") return cmdTone(a);
    if (a.command == L"passthrough") return cmdPassthrough(a);
    if (a.command == L"record") return cmdRecord(a);
    if (a.command == L"hoststatus") return cmdHostStatus();
    return usage();
}
