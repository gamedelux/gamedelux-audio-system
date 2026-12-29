#include "gdl/ipc/sound_player.hpp"

#include "gdl/ipc/media_encode.hpp"

#include <algorithm>
#include <cmath>
#include <cstdio>

#ifdef _WIN32
#include <windows.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#endif

namespace gdl::ipc {

namespace {

constexpr int kFadeOutMs = 10;
constexpr int kFadeInSamples = 96;  // 2 ms gegen Knackser am Anfang

float dbToGain(float db) { return db <= -90.0f ? 0.0f : std::pow(10.0f, db / 20.0f); }

// Beliebige Kanalzahl → Stereo (Mono verdoppelt, Mehrkanal: L/R plus Mitte/Surround anteilig)
std::vector<float> toStereo(const std::vector<float>& in, std::uint16_t channels) {
    if (channels == 2) return in;
    const std::size_t frames = channels ? in.size() / channels : 0;
    std::vector<float> out(frames * 2);
    for (std::size_t f = 0; f < frames; ++f) {
        const float* p = &in[f * channels];
        if (channels == 1) {
            out[f * 2] = out[f * 2 + 1] = p[0];
        } else {
            float l = p[0], r = p[1];
            if (channels >= 3) { l += 0.7071f * p[2]; r += 0.7071f * p[2]; }  // Mitte
            for (std::uint16_t c = 4; c < channels; ++c) (c % 2 == 0 ? l : r) += 0.5f * p[c];
            out[f * 2] = l;
            out[f * 2 + 1] = r;
        }
    }
    return out;
}

// Kubische Hermite-Interpolation (Catmull-Rom) – für Soundeffekte völlig ausreichend, ohne Aliasing-Kanten
std::vector<float> resample(const std::vector<float>& in, std::uint32_t from, std::uint32_t to) {
    if (from == to || from == 0) return in;
    const std::size_t n = in.size() / 2;
    const double step = static_cast<double>(from) / to;
    const auto outN = static_cast<std::size_t>(std::floor(static_cast<double>(n) / step));
    std::vector<float> out(outN * 2);
    auto at = [&](std::ptrdiff_t i, int c) {
        i = std::clamp<std::ptrdiff_t>(i, 0, static_cast<std::ptrdiff_t>(n) - 1);
        return in[static_cast<std::size_t>(i) * 2 + static_cast<std::size_t>(c)];
    };
    for (std::size_t k = 0; k < outN; ++k) {
        const double x = static_cast<double>(k) * step;
        const auto i = static_cast<std::ptrdiff_t>(x);
        const float t = static_cast<float>(x - static_cast<double>(i));
        for (int c = 0; c < 2; ++c) {
            const float p0 = at(i - 1, c), p1 = at(i, c), p2 = at(i + 1, c), p3 = at(i + 2, c);
            const float a = -0.5f * p0 + 1.5f * p1 - 1.5f * p2 + 0.5f * p3;
            const float b = p0 - 2.5f * p1 + 2.0f * p2 - 0.5f * p3;
            const float cc = -0.5f * p0 + 0.5f * p2;
            out[k * 2 + static_cast<std::size_t>(c)] = ((a * t + b) * t + cc) * t + p1;
        }
    }
    return out;
}

#ifdef _WIN32
template <class T> void releaseCom(T*& p) { if (p) { p->Release(); p = nullptr; } }

bool decodeMf(const std::filesystem::path& path, std::vector<float>& data, std::uint32_t& rate, std::uint16_t& channels, double maxSeconds,
              std::string& error) {
    const bool comInit = SUCCEEDED(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
    if (FAILED(MFStartup(MF_VERSION, MFSTARTUP_LITE))) {
        error = "Media Foundation nicht verfügbar";
        if (comInit) CoUninitialize();
        return false;
    }
    IMFSourceReader* reader = nullptr;
    IMFMediaType* type = nullptr;
    IMFMediaType* current = nullptr;
    bool ok = false;
    HRESULT hr = MFCreateSourceReaderFromURL(path.wstring().c_str(), nullptr, &reader);
    if (FAILED(hr)) {
        error = "Datei lässt sich nicht öffnen oder das Format wird nicht unterstützt";
    } else {
        reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_ALL_STREAMS), FALSE);
        reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), TRUE);
        MFCreateMediaType(&type);
        type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
        type->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_Float);
        hr = reader->SetCurrentMediaType(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), nullptr, type);
        if (SUCCEEDED(hr)) hr = reader->GetCurrentMediaType(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), &current);
        if (FAILED(hr)) {
            error = "Keine Tonspur gefunden";
        } else {
            channels = static_cast<std::uint16_t>(MFGetAttributeUINT32(current, MF_MT_AUDIO_NUM_CHANNELS, 0));
            rate = MFGetAttributeUINT32(current, MF_MT_AUDIO_SAMPLES_PER_SECOND, 0);
            ok = channels > 0 && rate > 0;
            if (!ok) error = "Unbekanntes Tonformat";
            const auto maxSamples = static_cast<std::uint64_t>(maxSeconds * rate) * channels;
            while (ok) {
                DWORD flags = 0;
                IMFSample* sample = nullptr;
                hr = reader->ReadSample(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), 0, nullptr, &flags, nullptr, &sample);
                if (FAILED(hr)) { error = "Lesefehler beim Dekodieren"; ok = false; break; }
                if (sample) {
                    IMFMediaBuffer* buf = nullptr;
                    if (SUCCEEDED(sample->ConvertToContiguousBuffer(&buf))) {
                        BYTE* p = nullptr;
                        DWORD len = 0;
                        if (SUCCEEDED(buf->Lock(&p, nullptr, &len))) {
                            const auto* f = reinterpret_cast<const float*>(p);
                            data.insert(data.end(), f, f + len / sizeof(float));
                            buf->Unlock();
                        }
                        releaseCom(buf);
                    }
                    releaseCom(sample);
                }
                if (data.size() > maxSamples) {
                    char b[96];
                    std::snprintf(b, sizeof b, "Datei zu lang fürs Soundboard (höchstens %.0f Minuten)", maxSeconds / 60.0);
                    error = b;
                    ok = false;
                    break;
                }
                if (flags & MF_SOURCE_READERF_ENDOFSTREAM) break;
            }
        }
    }
    releaseCom(current);
    releaseCom(type);
    releaseCom(reader);
    MFShutdown();
    if (comInit) CoUninitialize();
    return ok;
}
#endif

}  // namespace

bool parsePadMode(const std::string& s, PadMode& out) {
    if (s == "once") out = PadMode::Once;
    else if (s == "toggle") out = PadMode::Toggle;
    else if (s == "loop") out = PadMode::Loop;
    else if (s == "hold") out = PadMode::Hold;
    else return false;
    return true;
}

std::shared_ptr<SoundClip> decodeSoundFile(const std::filesystem::path& path, std::uint32_t rate, std::string& error, double maxSeconds) {
    std::error_code ec;
    if (!std::filesystem::is_regular_file(path, ec)) { error = "Datei nicht gefunden"; return nullptr; }
    std::vector<float> raw;
    std::uint32_t srcRate = 0;
    std::uint16_t channels = 0;
#ifdef _WIN32
    if (!decodeMf(path, raw, srcRate, channels, maxSeconds, error)) return nullptr;
#else
    if (!readWavFile(path, raw, srcRate, channels, error)) return nullptr;
    if (srcRate > 0 && channels > 0 && static_cast<double>(raw.size()) / channels / srcRate > maxSeconds) {
        error = "Datei zu lang fürs Soundboard";
        return nullptr;
    }
#endif
    if (channels == 0 || srcRate == 0) { error = "Unbekanntes Tonformat"; return nullptr; }
    auto clip = std::make_shared<SoundClip>();
    clip->data = resample(toStereo(raw, channels), srcRate, rate);
    clip->frames = clip->data.size() / 2;
    clip->path = path;
    if (clip->frames == 0) { error = "Die Datei enthält keinen Ton"; return nullptr; }
    return clip;
}

bool SoundPlayer::load(const std::string& pad, const std::filesystem::path& path, std::string& error) {
    {
        std::lock_guard lock(mutex_);
        auto it = clips_.find(pad);
        if (it != clips_.end() && it->second->path == path) return true;  // schon geladen
    }
    auto clip = decodeSoundFile(path, rate_, error, maxSeconds);  // ohne Sperre: kann dauern
    if (!clip) return false;
    std::lock_guard lock(mutex_);
    std::uint64_t total = clip->data.size() * sizeof(float);
    for (const auto& [id, c] : clips_)
        if (id != pad) total += c->data.size() * sizeof(float);
    if (total > memoryLimit) {
        error = "Soundboard-Speicher voll – kürzere Dateien nehmen oder Pads leeren";
        return false;
    }
    clips_[pad] = std::move(clip);
    return true;
}

void SoundPlayer::unload(const std::string& pad) {
    std::lock_guard lock(mutex_);
    fadeOutLocked(pad);
    clips_.erase(pad);  // spielende Stimmen halten ihren Klang noch, bis sie ausgeblendet sind
    modes_.erase(pad);
}

bool SoundPlayer::loaded(const std::string& pad) const {
    std::lock_guard lock(mutex_);
    return clips_.count(pad) > 0;
}

void SoundPlayer::fadeOutLocked(const std::string& pad) {
    for (auto& v : voices_)
        if (v.active && v.pad == pad && v.fade == 0) v.fade = static_cast<int>(rate_) * kFadeOutMs / 1000;
}

void SoundPlayer::collectLocked() {
    for (auto& v : voices_)
        if (!v.active && v.clip) v.clip.reset();  // fertige Stimmen hier freigeben, nie im Audio-Thread
}

void SoundPlayer::startVoice(const std::string& pad, std::shared_ptr<SoundClip> clip, float gain, bool loop) {
    collectLocked();
    Voice* slot = nullptr;
    for (auto& v : voices_)
        if (!v.active) { slot = &v; break; }
    if (!slot) {  // alle belegt: die am weitesten fortgeschrittene ersetzen
        slot = &voices_[0];
        for (auto& v : voices_)
            if (v.pos > slot->pos) slot = &v;
    }
    slot->clip = std::move(clip);
    slot->pad = pad;
    slot->pos = 0;
    slot->gain = slot->gainNow = gain;
    slot->loop = loop;
    slot->fade = 0;
    slot->fadeIn = kFadeInSamples;
    slot->active = true;
}

bool SoundPlayer::press(const std::string& pad, const std::filesystem::path& path, float gainDb, PadMode mode, bool exclusive,
                        std::string& error) {
    if (!path.empty() && !load(pad, path, error)) return false;
    std::lock_guard lock(mutex_);
    auto it = clips_.find(pad);
    if (it == clips_.end()) { error = "Pad ist leer"; return false; }
    bool running = false;
    for (const auto& v : voices_)
        if (v.active && v.pad == pad && v.fade == 0) running = true;
    if ((mode == PadMode::Toggle || mode == PadMode::Loop) && running) {
        fadeOutLocked(pad);
        return false;
    }
    if (exclusive)
        for (auto& v : voices_)
            if (v.active && v.fade == 0) v.fade = static_cast<int>(rate_) * kFadeOutMs / 1000;
    fadeOutLocked(pad);  // Einmal/Halten: von vorn
    modes_[pad] = mode;
    startVoice(pad, it->second, dbToGain(gainDb), mode == PadMode::Loop);
    return true;
}

void SoundPlayer::release(const std::string& pad) {
    std::lock_guard lock(mutex_);
    auto m = modes_.find(pad);
    if (m != modes_.end() && m->second == PadMode::Hold) fadeOutLocked(pad);
}

void SoundPlayer::stop(const std::string& pad) {
    std::lock_guard lock(mutex_);
    fadeOutLocked(pad);
}

void SoundPlayer::stopAll() {
    std::lock_guard lock(mutex_);
    for (auto& v : voices_)
        if (v.active && v.fade == 0) v.fade = static_cast<int>(rate_) * kFadeOutMs / 1000;
}

void SoundPlayer::setGain(const std::string& pad, float gainDb) {
    std::lock_guard lock(mutex_);
    for (auto& v : voices_)
        if (v.active && v.pad == pad) v.gain = dbToGain(gainDb);
}

std::vector<PadState> SoundPlayer::playing() const {
    std::lock_guard lock(mutex_);
    std::vector<PadState> out;
    for (const auto& v : voices_) {
        if (!v.active || v.fade > 0 || !v.clip) continue;
        out.push_back({v.pad, static_cast<double>(v.pos) / rate_, static_cast<double>(v.clip->frames) / rate_, v.loop});
    }
    return out;
}

std::uint64_t SoundPlayer::memoryBytes() const {
    std::lock_guard lock(mutex_);
    std::uint64_t total = 0;
    for (const auto& [id, c] : clips_) total += c->data.size() * sizeof(float);
    return total;
}

void SoundPlayer::render(float* left, float* right, std::size_t frames) noexcept {
    std::fill(left, left + frames, 0.0f);
    std::fill(right, right + frames, 0.0f);
    std::unique_lock lock(mutex_, std::try_to_lock);
    if (!lock.owns_lock()) return;  // Steuer-Thread ändert gerade etwas: diesen Block still
    const int fadeLen = static_cast<int>(rate_) * kFadeOutMs / 1000;
    for (auto& v : voices_) {
        if (!v.active || !v.clip) continue;
        const float* d = v.clip->data.data();
        const std::uint64_t len = v.clip->frames;
        for (std::size_t i = 0; i < frames; ++i) {
            if (v.pos >= len) {
                if (v.loop && v.fade == 0) v.pos = 0;
                else { v.active = false; break; }
            }
            v.gainNow += (v.gain - v.gainNow) * 0.002f;  // Pegeländerung ohne Sprung
            float g = v.gainNow;
            if (v.fadeIn > 0) { g *= 1.0f - static_cast<float>(v.fadeIn) / kFadeInSamples; --v.fadeIn; }
            if (v.fade > 0) {
                g *= static_cast<float>(v.fade) / static_cast<float>(fadeLen);
                if (--v.fade == 0) { v.active = false; break; }
            }
            left[i] += d[v.pos * 2] * g;
            right[i] += d[v.pos * 2 + 1] * g;
            ++v.pos;
        }
    }
}

}  // namespace gdl::ipc
