#pragma once
// Protokoll des Hosts: Konsole und – mit --log – eine eigene UTF-8-Datei mit Zeitstempel.
// Eigene Datei, damit das Protokoll weiterläuft, auch wenn der Prozess, der den Host
// gestartet hat (und seine Ausgabe las), nicht mehr existiert.
#include <cstdarg>
#ifdef _WIN32
#include <share.h>
#endif
#include <cstdio>
#include <ctime>
#include <mutex>

namespace gdl::host {

inline std::FILE*& logFile() {
    static std::FILE* f = nullptr;
    return f;
}

inline std::mutex& logMutex() {
    static std::mutex m;
    return m;
}

inline bool openLogFile(const wchar_t* path) {
#ifdef _WIN32
    // _wfsopen mit _SH_DENYWR: andere Programme dürfen das Protokoll im Betrieb lesen
    // (_wfopen_s würde die Datei exklusiv sperren).
    std::FILE* f = _wfsopen(path, L"w, ccs=UTF-8", _SH_DENYWR);
    if (!f) return false;
    logFile() = f;
    return true;
#else
    (void)path;
    return false;
#endif
}

inline void logf(const wchar_t* fmt, ...) {
    std::lock_guard lock(logMutex());
    va_list args;
    va_start(args, fmt);
    va_list copy;
    va_copy(copy, args);
    std::vfwprintf(stdout, fmt, args);
    va_end(args);
    if (std::FILE* f = logFile()) {
        const std::time_t now = std::time(nullptr);
        std::tm tmv{};
#ifdef _WIN32
        localtime_s(&tmv, &now);
#else
        localtime_r(&now, &tmv);
#endif
        wchar_t stamp[32];
        std::wcsftime(stamp, 32, L"%Y-%m-%d %H:%M:%S ", &tmv);
        std::fputws(stamp, f);
        std::vfwprintf(f, fmt, copy);
        std::fflush(f);
    }
    va_end(copy);
}

}  // namespace gdl::host
