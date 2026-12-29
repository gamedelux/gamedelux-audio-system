#pragma once
// Schreibt einen öffentlichen Ausgang in den gemeinsamen Speicher (gas_feed_shm.h), damit das
// GAS-OBS-Plugin ihn ohne Treiber als Audioquelle abholen kann. Nur Windows.

#include "gas_feed_shm.h"

#include <windows.h>

#include <cstddef>
#include <cstdint>
#include <string>

namespace gdl::host {

// Feste Lage für Leser in anderen Sprachen (C-Plugin, C#-App liest reader_tick_ms bei Byte 128).
static_assert(offsetof(gas_feed_shm, write_pos) == 64);
static_assert(offsetof(gas_feed_shm, host_tick_ms) == 72);
static_assert(offsetof(gas_feed_shm, reader_tick_ms) == 128);
static_assert(offsetof(gas_feed_shm, data) == 192);

class FeedShmWriter {
public:
    FeedShmWriter() = default;
    FeedShmWriter(const FeedShmWriter&) = delete;
    FeedShmWriter& operator=(const FeedShmWriter&) = delete;
    ~FeedShmWriter() { close(); }

    // Legt "Local\GameDeLuxAudio.Feed.<name>" an. false: Bereich nicht verfügbar (Ausgang läuft trotzdem).
    bool open(const std::wstring& name, std::uint32_t sampleRate, std::wstring& err) {
        close();
        const std::wstring full = std::wstring(GAS_SHM_PREFIX) + name;
        map_ = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0,
                                  static_cast<DWORD>(sizeof(gas_feed_shm)), full.c_str());
        if (map_ == nullptr) {
            err = L"CreateFileMapping " + full + L" fehlgeschlagen (" + std::to_wstring(GetLastError()) + L")";
            return false;
        }
        const bool existed = GetLastError() == ERROR_ALREADY_EXISTS;
        auto* p = static_cast<gas_feed_shm*>(MapViewOfFile(map_, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(gas_feed_shm)));
        if (p == nullptr) {
            err = L"MapViewOfFile " + full + L" fehlgeschlagen (" + std::to_wstring(GetLastError()) + L")";
            close();
            return false;
        }
        // Läuft schon ein Host (zweite Instanz), nicht in seinen Ring schreiben.
        if (existed && p->magic == GAS_SHM_MAGIC &&
            GetTickCount64() - static_cast<std::uint64_t>(p->host_tick_ms) < GAS_SHM_HOST_TIMEOUT_MS) {
            UnmapViewOfFile(p);
            err = full + L" wird schon von einem anderen GAS-Host beschrieben";
            close();
            return false;
        }
        p->version = GAS_SHM_VERSION;
        p->sample_rate = sampleRate;
        p->channels = GAS_SHM_CHANNELS;
        p->capacity = GAS_SHM_FRAMES;
        InterlockedExchange64(&p->write_pos, 0);
        MemoryBarrier();
        p->magic = GAS_SHM_MAGIC;
        shm_ = p;
        pos_ = 0;
        return true;
    }

    void close() {
        if (shm_ != nullptr) {
            InterlockedExchange64(&shm_->host_tick_ms, 0);
            UnmapViewOfFile(shm_);
            shm_ = nullptr;
        }
        if (map_ != nullptr) {
            CloseHandle(map_);
            map_ = nullptr;
        }
    }

    bool isOpen() const { return shm_ != nullptr; }

    // Liest gerade jemand (OBS)? Für die Anzeige in GAS.
    bool readerActive() const {
        return shm_ != nullptr && GetTickCount64() - static_cast<std::uint64_t>(shm_->reader_tick_ms) < GAS_SHM_READER_TIMEOUT_MS;
    }

    // Audio-Thread: n Frames getrennter Kanäle anhängen. Keine Sperre, keine Allokation.
    void write(const float* l, const float* r, std::size_t n) {
        if (shm_ == nullptr || n == 0) return;
        constexpr std::uint64_t mask = GAS_SHM_FRAMES - 1;
        float* d = shm_->data;
        for (std::size_t i = 0; i < n; ++i) {
            const std::size_t at = static_cast<std::size_t>((pos_ + i) & mask) * 2;
            d[at] = l[i];
            d[at + 1] = r[i];
        }
        pos_ += n;
        InterlockedExchange64(&shm_->write_pos, static_cast<LONG64>(pos_));  // volle Barriere: Daten vor Position
        const auto now = static_cast<LONG64>(GetTickCount64());
        if (now != lastTick_) {
            lastTick_ = now;
            InterlockedExchange64(&shm_->host_tick_ms, now);
        }
    }

private:
    HANDLE map_ = nullptr;
    gas_feed_shm* shm_ = nullptr;
    std::uint64_t pos_ = 0;
    LONG64 lastTick_ = 0;
};

}  // namespace gdl::host
