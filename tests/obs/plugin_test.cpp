// Prüft das GAS-OBS-Plugin gegen den echten Host-Schreiber: Sinus rein, lückenlos in OBS raus.
#include "feed_shm_writer.hpp"
#include <obs-module.h>
#include <windows.h>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <thread>
#include <vector>

int main() {
    HMODULE fake = LoadLibraryW(L"obs.dll");
    if (!fake) { std::printf("FEHLER: obs.dll-Attrappe fehlt\n"); return 1; }
    auto* info = reinterpret_cast<obs_source_info*>(GetProcAddress(fake, "g_info"));
    auto* infoSize = reinterpret_cast<size_t*>(GetProcAddress(fake, "g_info_size"));
    auto* left = reinterpret_cast<float*>(GetProcAddress(fake, "g_left"));
    auto* frames = reinterpret_cast<volatile LONG*>(GetProcAddress(fake, "g_frames"));
    auto* feed = reinterpret_cast<char*>(GetProcAddress(fake, "g_feed"));

    gdl::host::FeedShmWriter w;
    std::wstring err;
    if (!w.open(L"selftest", 48000, err)) { std::wprintf(L"FEHLER: %ls\n", err.c_str()); return 1; }

    HMODULE plug = LoadLibraryW(L"gas-obs.dll");
    if (!plug) { std::printf("FEHLER: gas-obs.dll nicht ladbar (%lu)\n", GetLastError()); return 1; }
    auto ver = reinterpret_cast<uint32_t (*)()>(GetProcAddress(plug, "obs_module_ver"));
    auto load = reinterpret_cast<bool (*)()>(GetProcAddress(plug, "obs_module_load"));
    if (!ver || !load || !GetProcAddress(plug, "obs_module_set_pointer")) { std::printf("FEHLER: Exporte fehlen\n"); return 1; }
    std::printf("obs_module_ver = %u.%u\n", ver() >> 24, (ver() >> 16) & 0xff);
    if (!load()) { std::printf("FEHLER: obs_module_load false\n"); return 1; }
    std::printf("Quelle '%s', Name '%s', Strukturgröße %zu\n", info->id, info->get_name(nullptr), *infoSize);
    if (!(info->output_flags & OBS_SOURCE_AUDIO)) { std::printf("FEHLER: kein Audio-Flag\n"); return 1; }

    std::strcpy(feed, "selftest");
    void* src = info->create(nullptr, reinterpret_cast<obs_source_t*>(1));
    if (!src) { std::printf("FEHLER: create\n"); return 1; }

    // 1,5 s Sinus 1 kHz in 10-ms-Blöcken, im Echtzeittakt
    const double f = 1000.0, rate = 48000.0;
    std::vector<float> l(480), r(480);
    std::uint64_t pos = 0;
    for (int b = 0; b < 150; ++b) {
        for (int i = 0; i < 480; ++i) {
            l[i] = static_cast<float>(std::sin(2 * M_PI * f * static_cast<double>(pos + i) / rate));
            r[i] = -l[i];
        }
        w.write(l.data(), r.data(), 480);
        pos += 480;
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
        if (b == 140 && !w.readerActive()) { std::printf("FEHLER: Leser-Lebenszeichen fehlt\n"); return 1; }
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(60));
    info->destroy(src);

    const LONG n = *frames;
    std::printf("Empfangen: %ld Frames\n", n);
    if (n < 48000) { std::printf("FEHLER: zu wenig Frames\n"); return 1; }
    // Lückenlos: aufeinanderfolgende Samples müssen exakt dem Sinus folgen (Phase aus dem ersten Wert)
    double maxErr = 0;
    const double step = 2 * M_PI * f / rate;
    double phase = std::asin(std::fmax(-1.0, std::fmin(1.0, left[0])));
    if (left[1] < left[0]) phase = M_PI - phase;
    for (LONG i = 0; i < n; ++i) maxErr = std::fmax(maxErr, std::fabs(left[i] - std::sin(phase + step * i)));
    std::printf("Max. Abweichung vom Sinus: %.6f\n", maxErr);
    if (maxErr > 1e-3) { std::printf("FEHLER: Lücke oder Sprung im Signal\n"); return 1; }
    std::printf("PLUGIN_TEST_OK\n");
    return 0;
}
