#include "com_util.hpp"

#include <audioclient.h>
#include <avrt.h>
#include <propkeydef.h>
#include <functiondiscoverykeys_devpkey.h>
#include <ks.h>
#include <ksmedia.h>
#include <mmdeviceapi.h>
#if __has_include(<audioclientactivationparams.h>)
#include <audioclientactivationparams.h>
#else
// MinGW-w64 liefert den Header (noch) nicht mit; Definitionen wie im Windows SDK (10.0.20348+).
typedef enum AUDIOCLIENT_ACTIVATION_TYPE {
    AUDIOCLIENT_ACTIVATION_TYPE_DEFAULT = 0,
    AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK = 1
} AUDIOCLIENT_ACTIVATION_TYPE;
typedef enum PROCESS_LOOPBACK_MODE {
    PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE = 0,
    PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE = 1
} PROCESS_LOOPBACK_MODE;
typedef struct AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS {
    DWORD TargetProcessId;
    PROCESS_LOOPBACK_MODE ProcessLoopbackMode;
} AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS;
typedef struct AUDIOCLIENT_ACTIVATION_PARAMS {
    AUDIOCLIENT_ACTIVATION_TYPE ActivationType;
    union {
        AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS ProcessLoopbackParams;
    };
} AUDIOCLIENT_ACTIVATION_PARAMS;
#define VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK L"VAD\\Process_Loopback"
#endif

#include "gdl/engine/win/wasapi.hpp"

#include <algorithm>
#include <chrono>
#include <cstring>

namespace gdl::engine::win {

namespace {

// Abschluss-Handler für ActivateAudioInterfaceAsync. Muss agil sein (IAgileObject),
// sonst verlangt Windows ein Marshalling, das im MTA nicht vorhanden ist.
class ActivateHandler final : public IActivateAudioInterfaceCompletionHandler, public IAgileObject {
public:
    ActivateHandler() : done_(CreateEventW(nullptr, TRUE, FALSE, nullptr)) {}
    ~ActivateHandler() {
        if (done_) CloseHandle(done_);
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override {
        if (!out) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IActivateAudioInterfaceCompletionHandler)) {
            *out = static_cast<IActivateAudioInterfaceCompletionHandler*>(this);
        } else if (riid == __uuidof(IAgileObject)) {
            *out = static_cast<IAgileObject*>(this);
        } else {
            *out = nullptr;
            return E_NOINTERFACE;
        }
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&refs_)); }
    ULONG STDMETHODCALLTYPE Release() override {
        const LONG r = InterlockedDecrement(&refs_);
        if (r == 0) delete this;
        return static_cast<ULONG>(r);
    }
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation* op) override {
        HRESULT activated = E_FAIL;
        IUnknown* unk = nullptr;
        const HRESULT hr = op->GetActivateResult(&activated, &unk);
        result_ = FAILED(hr) ? hr : activated;
        if (SUCCEEDED(result_) && unk) {
            unk->QueryInterface(__uuidof(IAudioClient), reinterpret_cast<void**>(client_.put()));
            if (!client_) result_ = E_NOINTERFACE;
        }
        if (unk) unk->Release();
        SetEvent(done_);
        return S_OK;
    }
    HANDLE done() const noexcept { return done_; }
    HRESULT result() const noexcept { return result_; }
    ComPtr<IAudioClient>& client() noexcept { return client_; }

private:
    LONG refs_ = 1;
    HANDLE done_;
    HRESULT result_ = E_PENDING;
    ComPtr<IAudioClient> client_;
};

}  // namespace

struct WasapiStream::Impl {
    ComPtr<IMMDevice> device;
    ComPtr<IAudioClient> client;
    ComPtr<IAudioRenderClient> render;
    ComPtr<IAudioCaptureClient> capture;
    HandleGuard audioEvent;
    HandleGuard stopEvent;
    std::vector<float> scratch;  // nur für Capture-Pakete mit Stille, vorab angelegt
};

WasapiStream::WasapiStream() : impl_(std::make_unique<Impl>()) {}
WasapiStream::~WasapiStream() { stop(); }

bool WasapiStream::open(const std::wstring& deviceId, Mode mode, std::uint32_t sampleRate, std::uint16_t channels,
                        std::uint32_t bufferMs, std::wstring& error) {
    stop();
    impl_ = std::make_unique<Impl>();
    mode_ = mode;
    sampleRate_ = sampleRate;
    channels_ = channels;
    deviceLost_ = false;

    ComPtr<IMMDeviceEnumerator> en;
    HRESULT hr = CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator), en.putVoid());
    if (FAILED(hr)) {
        error = L"MMDeviceEnumerator: " + describeHresult(hr);
        return false;
    }
    const EDataFlow flow = mode == Mode::Capture ? eCapture : eRender;
    if (deviceId.empty()) {
        hr = en->GetDefaultAudioEndpoint(flow, eConsole, impl_->device.put());
    } else {
        hr = en->GetDevice(deviceId.c_str(), impl_->device.put());
    }
    if (FAILED(hr)) {
        error = L"Gerät nicht gefunden: " + describeHresult(hr);
        return false;
    }
    {
        ComPtr<IPropertyStore> props;
        if (SUCCEEDED(impl_->device->OpenPropertyStore(STGM_READ, props.put()))) {
            PROPVARIANT v;
            PropVariantInit(&v);
            if (SUCCEEDED(props->GetValue(PKEY_Device_FriendlyName, &v)) && v.vt == VT_LPWSTR) deviceName_ = v.pwszVal;
            PropVariantClear(&v);
        }
    }

    hr = impl_->device->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, impl_->client.putVoid());
    if (FAILED(hr)) {
        error = L"IAudioClient: " + describeHresult(hr);
        return false;
    }
    DWORD flags = AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    if (mode == Mode::Loopback) flags |= AUDCLNT_STREAMFLAGS_LOOPBACK;
    return initClient(flags, bufferMs, error);
}

bool WasapiStream::openProcessLoopback(std::uint32_t processId, std::uint32_t sampleRate, std::uint16_t channels,
                                       std::uint32_t bufferMs, std::wstring& error) {
    stop();
    impl_ = std::make_unique<Impl>();
    mode_ = Mode::Loopback;
    sampleRate_ = sampleRate;
    channels_ = channels;
    deviceLost_ = false;
    deviceName_.clear();

    AUDIOCLIENT_ACTIVATION_PARAMS params{};
    params.ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
    params.ProcessLoopbackParams.TargetProcessId = processId;
    params.ProcessLoopbackParams.ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
    PROPVARIANT pv;
    PropVariantInit(&pv);
    pv.vt = VT_BLOB;
    pv.blob.cbSize = sizeof(params);
    pv.blob.pBlobData = reinterpret_cast<BYTE*>(&params);

    auto* handler = new ActivateHandler();
    IActivateAudioInterfaceAsyncOperation* op = nullptr;
    HRESULT hr = ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, __uuidof(IAudioClient), &pv, handler, &op);
    if (FAILED(hr)) {
        handler->Release();
        error = L"Programm-Abgriff nicht verfügbar: " + describeHresult(hr);
        return false;
    }
    const DWORD w = WaitForSingleObject(handler->done(), 5000);
    if (op) op->Release();
    if (w != WAIT_OBJECT_0) {
        handler->Release();
        error = L"Programm-Abgriff: Zeitüberschreitung beim Aktivieren";
        return false;
    }
    hr = handler->result();
    if (SUCCEEDED(hr)) impl_->client = handler->client();
    handler->Release();
    if (FAILED(hr) || !impl_->client) {
        error = L"Programm-Abgriff: " + describeHresult(hr);
        return false;
    }
    // Der virtuelle Abgriff kennt kein Mischformat; das gewünschte Format wird direkt übergeben.
    const DWORD flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM;
    return initClient(flags, bufferMs, error);
}

bool WasapiStream::initClient(unsigned long flags, std::uint32_t bufferMs, std::wstring& error) {
    const std::uint16_t channels = channels_;
    const std::uint32_t sampleRate = sampleRate_;
    const Mode mode = mode_;
    HRESULT hr = S_OK;
    WAVEFORMATEXTENSIBLE fmt{};
    fmt.Format.wFormatTag = WAVE_FORMAT_EXTENSIBLE;
    fmt.Format.nChannels = channels;
    fmt.Format.nSamplesPerSec = sampleRate;
    fmt.Format.wBitsPerSample = 32;
    fmt.Format.nBlockAlign = static_cast<WORD>(channels * 4);
    fmt.Format.nAvgBytesPerSec = sampleRate * fmt.Format.nBlockAlign;
    fmt.Format.cbSize = sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX);
    fmt.Samples.wValidBitsPerSample = 32;
    fmt.dwChannelMask = channels == 1 ? SPEAKER_FRONT_CENTER : (SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT);
    fmt.SubFormat = KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;

    const REFERENCE_TIME duration = static_cast<REFERENCE_TIME>(bufferMs) * 10000;
    hr = impl_->client->Initialize(AUDCLNT_SHAREMODE_SHARED, flags, duration, 0, &fmt.Format, nullptr);
    if (FAILED(hr)) {
        error = L"IAudioClient::Initialize: " + describeHresult(hr);
        return false;
    }

    impl_->audioEvent.reset(CreateEventW(nullptr, FALSE, FALSE, nullptr));
    impl_->stopEvent.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (!impl_->audioEvent.get() || !impl_->stopEvent.get()) {
        error = L"CreateEvent fehlgeschlagen";
        return false;
    }
    hr = impl_->client->SetEventHandle(impl_->audioEvent.get());
    if (FAILED(hr)) {
        error = L"SetEventHandle: " + describeHresult(hr);
        return false;
    }

    UINT32 frames = 0;
    impl_->client->GetBufferSize(&frames);
    bufferFrames_ = frames;
    REFERENCE_TIME latency = 0;
    impl_->client->GetStreamLatency(&latency);
    latencyMs_ = static_cast<double>(latency) / 10000.0;

    if (mode == Mode::Render) {
        hr = impl_->client->GetService(__uuidof(IAudioRenderClient), impl_->render.putVoid());
    } else {
        hr = impl_->client->GetService(__uuidof(IAudioCaptureClient), impl_->capture.putVoid());
    }
    if (FAILED(hr)) {
        error = L"GetService: " + describeHresult(hr);
        return false;
    }
    impl_->scratch.assign(static_cast<std::size_t>(frames) * channels * 2, 0.0f);
    return true;
}

bool WasapiStream::start(Callback cb, std::wstring& error) {
    if (!impl_->client) {
        error = L"Stream nicht geöffnet";
        return false;
    }
    if (running_) return true;
    callback_ = std::move(cb);

    if (mode_ == Mode::Render) {
        // Vorab mit Stille füllen, damit der Start nicht mit einem Underrun beginnt.
        BYTE* data = nullptr;
        if (SUCCEEDED(impl_->render->GetBuffer(bufferFrames_, &data))) {
            impl_->render->ReleaseBuffer(bufferFrames_, AUDCLNT_BUFFERFLAGS_SILENT);
        }
    }
    ResetEvent(impl_->stopEvent.get());
    const HRESULT hr = impl_->client->Start();
    if (FAILED(hr)) {
        error = L"IAudioClient::Start: " + describeHresult(hr);
        return false;
    }
    running_ = true;
    thread_ = std::thread(&WasapiStream::threadMain, this);
    return true;
}

void WasapiStream::stop() {
    // Auch nach Geräteverlust (Thread bereits beendet) sauber abbauen.
    running_ = false;
    if (impl_->stopEvent.get()) SetEvent(impl_->stopEvent.get());
    if (thread_.joinable()) thread_.join();
    if (impl_->client) impl_->client->Stop();
}

void WasapiStream::threadMain() {
    ComScope com;
    DWORD taskIndex = 0;
    HANDLE mmcss = AvSetMmThreadCharacteristicsW(L"Pro Audio", &taskIndex);
    if (mmcss) AvSetMmThreadPriority(mmcss, AVRT_PRIORITY_HIGH);

    HANDLE waits[2] = {impl_->stopEvent.get(), impl_->audioEvent.get()};
    // Loopback signalisiert ohne laufende Wiedergabe keine Ereignisse; Zeitlimit
    // sorgt dafür, dass der Thread trotzdem regelmäßig prüft.
    const DWORD timeoutMs = 20;

    while (running_) {
        const DWORD w = WaitForMultipleObjects(2, waits, FALSE, timeoutMs);
        if (w == WAIT_OBJECT_0) break;
        const auto t0 = std::chrono::steady_clock::now();

        HRESULT hr = S_OK;
        if (mode_ == Mode::Render) {
            UINT32 padding = 0;
            hr = impl_->client->GetCurrentPadding(&padding);
            if (SUCCEEDED(hr)) {
                const UINT32 avail = bufferFrames_ - padding;
                if (avail > 0) {
                    BYTE* data = nullptr;
                    hr = impl_->render->GetBuffer(avail, &data);
                    if (SUCCEEDED(hr)) {
                        callback_(reinterpret_cast<float*>(data), avail);
                        hr = impl_->render->ReleaseBuffer(avail, 0);
                        stats_.frames += avail;
                        ++stats_.callbacks;
                    }
                }
            }
        } else {
            UINT32 packet = 0;
            while (SUCCEEDED(hr = impl_->capture->GetNextPacketSize(&packet)) && packet > 0) {
                BYTE* data = nullptr;
                UINT32 frames = 0;
                DWORD flags = 0;
                hr = impl_->capture->GetBuffer(&data, &frames, &flags, nullptr, nullptr);
                if (FAILED(hr)) break;
                if (flags & AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY) ++stats_.discontinuities;
                float* samples = reinterpret_cast<float*>(data);
                const std::size_t count = static_cast<std::size_t>(frames) * channels_;
                if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) || !data) {
                    ++stats_.silentPackets;
                    if (count <= impl_->scratch.size()) {
                        std::fill_n(impl_->scratch.begin(), count, 0.0f);
                        samples = impl_->scratch.data();
                    } else {
                        samples = nullptr;
                    }
                }
                if (samples) callback_(samples, frames);
                impl_->capture->ReleaseBuffer(frames);
                stats_.frames += frames;
                ++stats_.callbacks;
            }
        }

        if (hr == AUDCLNT_E_DEVICE_INVALIDATED || hr == AUDCLNT_E_SERVICE_NOT_RUNNING) {
            // Gerät abgezogen / Audiodienst neu gestartet: Host muss neu öffnen.
            deviceLost_ = true;
            running_ = false;
            break;
        }
        const auto us = static_cast<std::uint64_t>(
            std::chrono::duration_cast<std::chrono::microseconds>(std::chrono::steady_clock::now() - t0).count());
        if (us > stats_.maxCallbackMicros.load(std::memory_order_relaxed)) stats_.maxCallbackMicros.store(us);
    }
    if (mmcss) AvRevertMmThreadCharacteristics(mmcss);
}

}  // namespace gdl::engine::win
