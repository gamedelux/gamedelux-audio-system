#include "com_util.hpp"

#include <audioclient.h>
#include <endpointvolume.h>
#include <propkeydef.h>
#include <functiondiscoverykeys_devpkey.h>
#include <mmdeviceapi.h>

#include "gdl/engine/win/wasapi.hpp"

namespace gdl::engine::win {

namespace {

std::wstring defaultId(IMMDeviceEnumerator* en, EDataFlow flow, ERole role) {
    ComPtr<IMMDevice> dev;
    if (FAILED(en->GetDefaultAudioEndpoint(flow, role, dev.put()))) return {};
    CoMem<wchar_t> id;
    if (FAILED(dev->GetId(id.put()))) return {};
    return id.get();
}

std::wstring friendlyName(IMMDevice* dev) {
    ComPtr<IPropertyStore> props;
    if (FAILED(dev->OpenPropertyStore(STGM_READ, props.put()))) return {};
    PROPVARIANT v;
    PropVariantInit(&v);
    std::wstring name;
    if (SUCCEEDED(props->GetValue(PKEY_Device_FriendlyName, &v)) && v.vt == VT_LPWSTR && v.pwszVal) name = v.pwszVal;
    PropVariantClear(&v);
    return name;
}

}  // namespace

std::vector<DeviceInfo> enumerateDevices(Flow flow, bool includeInactive, std::wstring& error) {
    std::vector<DeviceInfo> result;
    ComPtr<IMMDeviceEnumerator> en;
    HRESULT hr = CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator), en.putVoid());
    if (FAILED(hr)) {
        error = L"MMDeviceEnumerator: " + describeHresult(hr);
        return result;
    }
    const EDataFlow df = flow == Flow::Render ? eRender : eCapture;
    const DWORD mask = includeInactive ? (DEVICE_STATE_ACTIVE | DEVICE_STATE_DISABLED | DEVICE_STATE_UNPLUGGED) : DEVICE_STATE_ACTIVE;
    ComPtr<IMMDeviceCollection> col;
    hr = en->EnumAudioEndpoints(df, mask, col.put());
    if (FAILED(hr)) {
        error = L"EnumAudioEndpoints: " + describeHresult(hr);
        return result;
    }
    const std::wstring defConsole = defaultId(en.get(), df, eConsole);
    const std::wstring defComm = defaultId(en.get(), df, eCommunications);

    UINT count = 0;
    col->GetCount(&count);
    for (UINT i = 0; i < count; ++i) {
        ComPtr<IMMDevice> dev;
        if (FAILED(col->Item(i, dev.put()))) continue;
        DeviceInfo info;
        info.flow = flow;
        CoMem<wchar_t> id;
        if (FAILED(dev->GetId(id.put()))) continue;
        info.id = id.get();
        info.friendlyName = friendlyName(dev.get());
        DWORD state = 0;
        dev->GetState(&state);
        info.state = state;
        info.defaultConsole = info.id == defConsole;
        info.defaultCommunications = info.id == defComm;
        if (state == DEVICE_STATE_ACTIVE) {
            ComPtr<IAudioClient> client;
            if (SUCCEEDED(dev->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, client.putVoid()))) {
                CoMem<WAVEFORMATEX> wfx;
                if (SUCCEEDED(client->GetMixFormat(wfx.put())) && wfx.get()) {
                    info.mixSampleRate = wfx->nSamplesPerSec;
                    info.mixChannels = wfx->nChannels;
                }
            }
        }
        result.push_back(std::move(info));
    }
    return result;
}

// --- DeviceWatcher -----------------------------------------------------------

class NotificationClient final : public IMMNotificationClient {
public:
    explicit NotificationClient(DeviceWatcher::Impl* owner) : owner_(owner) {}

    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&refs_)); }
    ULONG STDMETHODCALLTYPE Release() override {
        const LONG r = InterlockedDecrement(&refs_);
        if (r == 0) delete this;
        return static_cast<ULONG>(r);
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override {
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IMMNotificationClient)) {
            *out = static_cast<IMMNotificationClient*>(this);
            AddRef();
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }

    HRESULT STDMETHODCALLTYPE OnDeviceStateChanged(LPCWSTR id, DWORD state) override;
    HRESULT STDMETHODCALLTYPE OnDeviceAdded(LPCWSTR id) override;
    HRESULT STDMETHODCALLTYPE OnDeviceRemoved(LPCWSTR id) override;
    HRESULT STDMETHODCALLTYPE OnDefaultDeviceChanged(EDataFlow flow, ERole role, LPCWSTR id) override;
    HRESULT STDMETHODCALLTYPE OnPropertyValueChanged(LPCWSTR id, const PROPERTYKEY key) override;

    void detach() {
        std::lock_guard lock(mutex_);
        owner_ = nullptr;
    }

private:
    void push(DeviceEvent ev);
    std::mutex mutex_;
    DeviceWatcher::Impl* owner_;
    LONG refs_ = 1;
};

struct DeviceWatcher::Impl {
    ComPtr<IMMDeviceEnumerator> enumerator;
    NotificationClient* client = nullptr;
    std::mutex mutex;
    std::deque<DeviceEvent> events;
};

void NotificationClient::push(DeviceEvent ev) {
    std::lock_guard lock(mutex_);
    if (!owner_) return;
    std::lock_guard inner(owner_->mutex);
    if (owner_->events.size() < 1024) owner_->events.push_back(std::move(ev));
}

HRESULT NotificationClient::OnDeviceStateChanged(LPCWSTR id, DWORD state) {
    push({DeviceEvent::Kind::StateChanged, id ? id : L"", state});
    return S_OK;
}
HRESULT NotificationClient::OnDeviceAdded(LPCWSTR id) {
    push({DeviceEvent::Kind::Added, id ? id : L""});
    return S_OK;
}
HRESULT NotificationClient::OnDeviceRemoved(LPCWSTR id) {
    push({DeviceEvent::Kind::Removed, id ? id : L""});
    return S_OK;
}
HRESULT NotificationClient::OnDefaultDeviceChanged(EDataFlow flow, ERole role, LPCWSTR id) {
    DeviceEvent ev{DeviceEvent::Kind::DefaultChanged, id ? id : L""};
    ev.flow = static_cast<int>(flow);
    ev.role = static_cast<int>(role);
    push(std::move(ev));
    return S_OK;
}
HRESULT NotificationClient::OnPropertyValueChanged(LPCWSTR id, const PROPERTYKEY key) {
    // Formatwechsel und Umbenennungen; andere Schlüssel sind für uns irrelevant.
    if (IsEqualPropertyKey(key, PKEY_AudioEngine_DeviceFormat) || IsEqualPropertyKey(key, PKEY_Device_FriendlyName))
        push({DeviceEvent::Kind::PropertyChanged, id ? id : L""});
    return S_OK;
}

DeviceWatcher::DeviceWatcher() : impl_(std::make_unique<Impl>()) {}
DeviceWatcher::~DeviceWatcher() { stop(); }

bool DeviceWatcher::start(std::wstring& error) {
    if (impl_->client) return true;
    HRESULT hr = CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator),
                                  impl_->enumerator.putVoid());
    if (FAILED(hr)) {
        error = L"MMDeviceEnumerator: " + describeHresult(hr);
        return false;
    }
    impl_->client = new NotificationClient(impl_.get());
    hr = impl_->enumerator->RegisterEndpointNotificationCallback(impl_->client);
    if (FAILED(hr)) {
        impl_->client->detach();
        impl_->client->Release();
        impl_->client = nullptr;
        error = L"RegisterEndpointNotificationCallback: " + describeHresult(hr);
        return false;
    }
    return true;
}

void DeviceWatcher::stop() {
    if (!impl_ || !impl_->client) return;
    impl_->enumerator->UnregisterEndpointNotificationCallback(impl_->client);
    impl_->client->detach();
    impl_->client->Release();
    impl_->client = nullptr;
}

std::vector<DeviceEvent> DeviceWatcher::poll() {
    std::lock_guard lock(impl_->mutex);
    std::vector<DeviceEvent> out(impl_->events.begin(), impl_->events.end());
    impl_->events.clear();
    return out;
}

bool setEndpointMute(const std::wstring& id, bool mute, bool* wasMuted, std::wstring& error) {
    ComPtr<IMMDeviceEnumerator> en;
    HRESULT hr = CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator), en.putVoid());
    if (FAILED(hr)) {
        error = L"MMDeviceEnumerator: " + describeHresult(hr);
        return false;
    }
    ComPtr<IMMDevice> dev;
    hr = en->GetDevice(id.c_str(), dev.put());
    if (FAILED(hr)) {
        error = L"GetDevice: " + describeHresult(hr);
        return false;
    }
    ComPtr<IAudioEndpointVolume> vol;
    hr = dev->Activate(__uuidof(IAudioEndpointVolume), CLSCTX_ALL, nullptr, vol.putVoid());
    if (FAILED(hr)) {
        error = L"IAudioEndpointVolume: " + describeHresult(hr);
        return false;
    }
    BOOL was = FALSE;
    vol->GetMute(&was);
    if (wasMuted) *wasMuted = was != FALSE;
    hr = vol->SetMute(mute ? TRUE : FALSE, nullptr);
    if (FAILED(hr)) {
        error = L"SetMute: " + describeHresult(hr);
        return false;
    }
    return true;
}

}  // namespace gdl::engine::win
