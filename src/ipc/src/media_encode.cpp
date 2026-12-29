#include "gdl/ipc/media_encode.hpp"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>

#ifdef _WIN32
#include <windows.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#endif

namespace gdl::ipc {

namespace {

// Minimaler WAV-Leser für die eigenen Aufnahmedateien (PCM 16/24, Float 32)
struct WavIn {
    std::FILE* f = nullptr;
    std::uint32_t rate = 0;
    std::uint16_t channels = 0, bits = 0;
    bool isFloat = false;
    std::uint64_t dataLeft = 0;
    ~WavIn() { if (f) std::fclose(f); }
    bool open(const std::filesystem::path& p) {
#ifdef _WIN32
        f = _wfopen(p.wstring().c_str(), L"rb");
#else
        f = std::fopen(p.string().c_str(), "rb");
#endif
        if (!f) return false;
        std::array<std::uint8_t, 12> h{};
        if (std::fread(h.data(), 1, 12, f) != 12 || std::memcmp(&h[0], "RIFF", 4) != 0 || std::memcmp(&h[8], "WAVE", 4) != 0) return false;
        for (;;) {
            std::array<std::uint8_t, 8> c{};
            if (std::fread(c.data(), 1, 8, f) != 8) return false;
            const std::uint32_t len = c[4] | (c[5] << 8) | (c[6] << 16) | (static_cast<std::uint32_t>(c[7]) << 24);
            if (std::memcmp(&c[0], "fmt ", 4) == 0) {
                std::array<std::uint8_t, 16> fm{};
                if (len < 16 || std::fread(fm.data(), 1, 16, f) != 16) return false;
                isFloat = (fm[0] | (fm[1] << 8)) == 3;
                channels = static_cast<std::uint16_t>(fm[2] | (fm[3] << 8));
                rate = fm[4] | (fm[5] << 8) | (fm[6] << 16) | (static_cast<std::uint32_t>(fm[7]) << 24);
                bits = static_cast<std::uint16_t>(fm[14] | (fm[15] << 8));
                if (len > 16 && std::fseek(f, static_cast<long>(len - 16 + (len & 1)), SEEK_CUR) != 0) return false;
            } else if (std::memcmp(&c[0], "data", 4) == 0) {
                dataLeft = len;
                return channels > 0 && rate > 0 && (bits == 16 || bits == 24 || (bits == 32 && isFloat));
            } else if (std::fseek(f, static_cast<long>(len + (len & 1)), SEEK_CUR) != 0) {
                return false;
            }
        }
    }
    // liest bis zu frames Frames als float
    std::size_t read(std::vector<float>& out, std::size_t frames) {
        const std::size_t bps = bits / 8, frameBytes = bps * channels;
        std::size_t want = std::min<std::uint64_t>(frames, dataLeft / frameBytes);
        std::vector<std::uint8_t> raw(want * frameBytes);
        want = std::fread(raw.data(), frameBytes, want, f);
        dataLeft -= want * frameBytes;
        out.resize(want * channels);
        for (std::size_t i = 0; i < want * channels; ++i) {
            const std::uint8_t* p = &raw[i * bps];
            if (isFloat) { float v; std::memcpy(&v, p, 4); out[i] = v; }
            else if (bits == 24) out[i] = static_cast<float>(static_cast<std::int32_t>((p[0] << 8) | (p[1] << 16) | (static_cast<std::uint32_t>(p[2]) << 24)) / 2147483648.0);
            else out[i] = static_cast<float>(static_cast<std::int16_t>(p[0] | (p[1] << 8)) / 32768.0);
        }
        return want;
    }
};

}  // namespace

bool readWavFile(const std::filesystem::path& wav, std::vector<float>& interleaved, std::uint32_t& rate, std::uint16_t& channels,
                 std::string& error) {
    WavIn in;
    if (!in.open(wav)) { error = "Keine lesbare WAV-Datei"; return false; }
    rate = in.rate;
    channels = in.channels;
    interleaved.clear();
    std::vector<float> chunk;
    while (in.read(chunk, 48000) > 0) interleaved.insert(interleaved.end(), chunk.begin(), chunk.end());
    return true;
}

#ifdef _WIN32

namespace {
template <class T> void release(T*& p) { if (p) { p->Release(); p = nullptr; } }
std::string hrText(const char* what, HRESULT hr) {
    char b[96];
    std::snprintf(b, sizeof b, "%s (0x%08lX)", what, static_cast<unsigned long>(hr));
    return b;
}
}  // namespace

bool lossyAvailable(LossyCodec codec) {
    MFT_REGISTER_TYPE_INFO out{MFMediaType_Audio, codec == LossyCodec::Mp3 ? MFAudioFormat_MP3 : MFAudioFormat_AAC};
    IMFActivate** acts = nullptr;
    UINT32 n = 0;
    if (FAILED(MFTEnumEx(MFT_CATEGORY_AUDIO_ENCODER, MFT_ENUM_FLAG_ALL, nullptr, &out, &acts, &n))) return false;
    for (UINT32 i = 0; i < n; ++i) acts[i]->Release();
    CoTaskMemFree(acts);
    return n > 0;
}

bool encodeLossy(const std::filesystem::path& wav, const std::filesystem::path& out, LossyCodec codec, std::string& error) {
    WavIn in;
    if (!in.open(wav)) { error = "WAV nicht lesbar"; return false; }
    if (in.channels > 2) { error = "nur Mono/Stereo"; return false; }
    const bool comInit = SUCCEEDED(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
    if (FAILED(MFStartup(MF_VERSION, MFSTARTUP_LITE))) { error = "Media Foundation nicht verfügbar"; if (comInit) CoUninitialize(); return false; }
    IMFAttributes* attr = nullptr;
    IMFSinkWriter* sw = nullptr;
    IMFMediaType* outType = nullptr;
    IMFMediaType* inType = nullptr;
    DWORD stream = 0;
    HRESULT hr = MFCreateAttributes(&attr, 1);
    if (SUCCEEDED(hr)) hr = attr->SetGUID(MF_TRANSCODE_CONTAINERTYPE, codec == LossyCodec::Mp3 ? MFTranscodeContainerType_MP3 : MFTranscodeContainerType_MPEG4);
    std::error_code ec;
    std::filesystem::remove(out, ec);
    if (SUCCEEDED(hr)) hr = MFCreateSinkWriterFromURL(out.wstring().c_str(), nullptr, attr, &sw);
    if (FAILED(hr)) error = hrText("Ausgabedatei", hr);
    if (SUCCEEDED(hr)) hr = MFCreateMediaType(&outType);
    if (SUCCEEDED(hr)) hr = outType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
    if (SUCCEEDED(hr)) hr = outType->SetGUID(MF_MT_SUBTYPE, codec == LossyCodec::Mp3 ? MFAudioFormat_MP3 : MFAudioFormat_AAC);
    if (SUCCEEDED(hr)) hr = outType->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, in.rate);
    if (SUCCEEDED(hr)) hr = outType->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, in.channels);
    if (SUCCEEDED(hr) && codec == LossyCodec::Aac) hr = outType->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
    // MP3 320 kbit/s, AAC 192 kbit/s (höchste Stufe des Windows-AAC-Encoders)
    if (SUCCEEDED(hr)) hr = outType->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, codec == LossyCodec::Mp3 ? 40000 : 24000);
    if (SUCCEEDED(hr)) hr = sw->AddStream(outType, &stream);
    if (FAILED(hr) && error.empty()) error = hrText(codec == LossyCodec::Mp3 ? "MP3-Encoder" : "AAC-Encoder", hr);
    if (SUCCEEDED(hr)) hr = MFCreateMediaType(&inType);
    if (SUCCEEDED(hr)) hr = inType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
    if (SUCCEEDED(hr)) hr = inType->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
    if (SUCCEEDED(hr)) hr = inType->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
    if (SUCCEEDED(hr)) hr = inType->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, in.rate);
    if (SUCCEEDED(hr)) hr = inType->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, in.channels);
    if (SUCCEEDED(hr)) hr = inType->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, 2u * in.channels);
    if (SUCCEEDED(hr)) hr = inType->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 2u * in.channels * in.rate);
    if (SUCCEEDED(hr)) hr = inType->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE);
    if (SUCCEEDED(hr)) hr = sw->SetInputMediaType(stream, inType, nullptr);
    if (FAILED(hr) && error.empty()) error = hrText("Eingangsformat", hr);
    if (SUCCEEDED(hr)) hr = sw->BeginWriting();
    // 100-ms-Blöcke, TPDF-Dither auf 16 Bit
    std::vector<float> buf;
    std::uint32_t seed = 0x9E3779B9u;
    auto rnd = [&] { seed = seed * 1664525u + 1013904223u; return static_cast<double>(seed >> 8) / 16777216.0; };
    LONGLONG time = 0;
    const std::size_t chunk = in.rate / 10;
    while (SUCCEEDED(hr)) {
        const std::size_t frames = in.read(buf, chunk);
        if (frames == 0) break;
        IMFMediaBuffer* mb = nullptr;
        IMFSample* sm = nullptr;
        const DWORD bytes = static_cast<DWORD>(frames * in.channels * 2);
        hr = MFCreateMemoryBuffer(bytes, &mb);
        BYTE* p = nullptr;
        if (SUCCEEDED(hr)) hr = mb->Lock(&p, nullptr, nullptr);
        if (SUCCEEDED(hr)) {
            auto* s16 = reinterpret_cast<std::int16_t*>(p);
            for (std::size_t i = 0; i < frames * in.channels; ++i) {
                float x = std::isfinite(buf[i]) ? std::clamp(buf[i], -1.0f, 1.0f) : 0.0f;
                s16[i] = static_cast<std::int16_t>(std::clamp(std::lrint(x * 32767.0 + rnd() - rnd()), -32768L, 32767L));
            }
            mb->Unlock();
            hr = mb->SetCurrentLength(bytes);
        }
        if (SUCCEEDED(hr)) hr = MFCreateSample(&sm);
        if (SUCCEEDED(hr)) hr = sm->AddBuffer(mb);
        const LONGLONG dur = static_cast<LONGLONG>(frames) * 10'000'000LL / in.rate;
        if (SUCCEEDED(hr)) hr = sm->SetSampleTime(time);
        if (SUCCEEDED(hr)) hr = sm->SetSampleDuration(dur);
        if (SUCCEEDED(hr)) hr = sw->WriteSample(stream, sm);
        time += dur;
        release(sm);
        release(mb);
        if (FAILED(hr) && error.empty()) error = hrText("Kodieren", hr);
    }
    if (SUCCEEDED(hr)) hr = sw->Finalize();
    if (FAILED(hr) && error.empty()) error = hrText("Abschließen", hr);
    release(inType);
    release(outType);
    release(sw);
    release(attr);
    MFShutdown();
    if (comInit) CoUninitialize();
    if (FAILED(hr)) std::filesystem::remove(out, ec);
    return SUCCEEDED(hr);
}

#else

bool lossyAvailable(LossyCodec) { return false; }
bool encodeLossy(const std::filesystem::path& wav, const std::filesystem::path&, LossyCodec, std::string& error) {
    WavIn in;
    error = in.open(wav) ? "MP3/AAC gibt es nur unter Windows" : "WAV nicht lesbar";
    return false;
}

#endif

}  // namespace gdl::ipc
