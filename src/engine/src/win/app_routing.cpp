// Ausgabegerät pro Programm festlegen – dasselbe, was Windows unter "App-Lautstärke und
// Geräteeinstellungen" speichert. Windows bietet dafür keine öffentliche API; genutzt wird die
// interne WinRT-Fabrik "Windows.Media.Internal.AudioPolicyConfig" (Schnittstelle ab Windows 10 21H2),
// wie sie auch EarTrumpet verwendet. Fehlt sie oder ändert Microsoft sie, liefert setAppRenderDevice
// false mit Fehlertext – es wird nichts geraten und nichts abgestürzt (QueryInterface prüft die IID).
#include "gdl/engine/win/wasapi.hpp"

#include <windows.h>
#include <inspectable.h>
#include <mmdeviceapi.h>
#include <tlhelp32.h>

#include <string>
#include <vector>

#include "com_util.hpp"

namespace gdl::engine::win {
namespace {

// {ab3d4648-e242-459f-b02f-541c70306324} – IAudioPolicyConfigFactory (Windows 10 21H2 und neuer)
const IID kIidPolicyFactory21H2 = {0xab3d4648, 0xe242, 0x459f, {0xb0, 0x2f, 0x54, 0x1c, 0x70, 0x30, 0x63, 0x24}};

// Methodentabelle: IInspectable, 19 hier nicht genutzte Einträge, dann die drei Persist-Methoden.
struct IAudioPolicyConfigFactory : public IInspectable {
    virtual HRESULT STDMETHODCALLTYPE u00() = 0;
    virtual HRESULT STDMETHODCALLTYPE u01() = 0;
    virtual HRESULT STDMETHODCALLTYPE u02() = 0;
    virtual HRESULT STDMETHODCALLTYPE u03() = 0;
    virtual HRESULT STDMETHODCALLTYPE u04() = 0;
    virtual HRESULT STDMETHODCALLTYPE u05() = 0;
    virtual HRESULT STDMETHODCALLTYPE u06() = 0;
    virtual HRESULT STDMETHODCALLTYPE u07() = 0;
    virtual HRESULT STDMETHODCALLTYPE u08() = 0;
    virtual HRESULT STDMETHODCALLTYPE u09() = 0;
    virtual HRESULT STDMETHODCALLTYPE u10() = 0;
    virtual HRESULT STDMETHODCALLTYPE u11() = 0;
    virtual HRESULT STDMETHODCALLTYPE u12() = 0;
    virtual HRESULT STDMETHODCALLTYPE u13() = 0;
    virtual HRESULT STDMETHODCALLTYPE u14() = 0;
    virtual HRESULT STDMETHODCALLTYPE u15() = 0;
    virtual HRESULT STDMETHODCALLTYPE u16() = 0;
    virtual HRESULT STDMETHODCALLTYPE u17() = 0;
    virtual HRESULT STDMETHODCALLTYPE u18() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetPersistedDefaultAudioEndpoint(UINT32 processId, EDataFlow flow, ERole role, HSTRING deviceId) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPersistedDefaultAudioEndpoint(UINT32 processId, EDataFlow flow, ERole role, HSTRING* deviceId) = 0;
    virtual HRESULT STDMETHODCALLTYPE ClearAllPersistedApplicationDefaultEndpoints() = 0;
};

using FnRoGetActivationFactory = HRESULT(WINAPI*)(HSTRING, REFIID, void**);
using FnWindowsCreateString = HRESULT(WINAPI*)(PCNZWCH, UINT32, HSTRING*);
using FnWindowsDeleteString = HRESULT(WINAPI*)(HSTRING);
using FnWindowsGetStringRawBuffer = PCWSTR(WINAPI*)(HSTRING, UINT32*);

template <typename Fn>
Fn procAddress(HMODULE m, const char* name) {
    return reinterpret_cast<Fn>(reinterpret_cast<void*>(GetProcAddress(m, name)));
}

struct Combase {
    FnRoGetActivationFactory getFactory = nullptr;
    FnWindowsCreateString create = nullptr;
    FnWindowsDeleteString del = nullptr;
    FnWindowsGetStringRawBuffer raw = nullptr;
    bool ok = false;
    Combase() {
        HMODULE m = LoadLibraryExW(L"combase.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!m) return;
        getFactory = procAddress<FnRoGetActivationFactory>(m, "RoGetActivationFactory");
        create = procAddress<FnWindowsCreateString>(m, "WindowsCreateString");
        del = procAddress<FnWindowsDeleteString>(m, "WindowsDeleteString");
        raw = procAddress<FnWindowsGetStringRawBuffer>(m, "WindowsGetStringRawBuffer");
        ok = getFactory && create && del && raw;
    }
};

const Combase& combase() {
    static const Combase c;
    return c;
}

class HString {
public:
    explicit HString(const std::wstring& s) {
        if (!s.empty()) combase().create(s.c_str(), static_cast<UINT32>(s.size()), &h_);
    }
    ~HString() {
        if (h_) combase().del(h_);
    }
    HString(const HString&) = delete;
    HString& operator=(const HString&) = delete;
    HSTRING get() const { return h_; }

private:
    HSTRING h_ = nullptr;
};

// Fabrik einmal je Thread holen (WinRT-Objekt im aktuellen COM-Apartment).
IAudioPolicyConfigFactory* factory(std::wstring& err) {
    if (!combase().ok) {
        err = L"combase.dll ohne WinRT-Funktionen";
        return nullptr;
    }
    HString cls(L"Windows.Media.Internal.AudioPolicyConfig");
    void* p = nullptr;
    const HRESULT hr = combase().getFactory(cls.get(), kIidPolicyFactory21H2, &p);
    if (FAILED(hr) || !p) {
        err = L"App-Geräteauswahl von Windows nicht verfügbar: " + describeHresult(hr);
        return nullptr;
    }
    return static_cast<IAudioPolicyConfigFactory*>(p);
}

constexpr wchar_t kMmdevPrefix[] = L"\\\\?\\SWD#MMDEVAPI#";
constexpr wchar_t kRenderSuffix[] = L"#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

}  // namespace

bool setAppRenderDevice(std::uint32_t processId, const std::wstring& deviceId, std::wstring& err) {
    IAudioPolicyConfigFactory* f = factory(err);
    if (!f) return false;
    // Leere ID = zurück auf "Standard" (Windows-Standardgerät).
    HString id(deviceId.empty() ? std::wstring() : std::wstring(kMmdevPrefix) + deviceId + kRenderSuffix);
    HRESULT hr = f->SetPersistedDefaultAudioEndpoint(processId, eRender, eMultimedia, id.get());
    if (SUCCEEDED(hr)) hr = f->SetPersistedDefaultAudioEndpoint(processId, eRender, eConsole, id.get());
    f->Release();
    if (FAILED(hr)) {
        err = L"Ausgabegerät für Prozess " + std::to_wstring(processId) + L" nicht gesetzt: " + describeHresult(hr);
        return false;
    }
    return true;
}

std::wstring getAppRenderDevice(std::uint32_t processId) {
    std::wstring err;
    IAudioPolicyConfigFactory* f = factory(err);
    if (!f) return {};
    HSTRING h = nullptr;
    std::wstring out;
    if (SUCCEEDED(f->GetPersistedDefaultAudioEndpoint(processId, eRender, eMultimedia, &h)) && h) {
        UINT32 len = 0;
        const wchar_t* s = combase().raw(h, &len);
        out.assign(s ? s : L"", len);
        combase().del(h);
        const std::wstring pre = kMmdevPrefix, suf = kRenderSuffix;
        if (out.rfind(pre, 0) == 0) out = out.substr(pre.size());
        if (out.size() >= suf.size() && out.compare(out.size() - suf.size(), suf.size(), suf) == 0) out.resize(out.size() - suf.size());
    }
    f->Release();
    return out;
}

std::vector<std::uint32_t> findProcesses(const std::wstring& exeName) {
    std::vector<std::uint32_t> pids;
    HandleGuard snap(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
    if (snap.get() == INVALID_HANDLE_VALUE || !snap.get()) return pids;
    PROCESSENTRY32W pe{};
    pe.dwSize = sizeof(pe);
    for (BOOL ok = Process32FirstW(snap.get(), &pe); ok; ok = Process32NextW(snap.get(), &pe))
        if (_wcsicmp(pe.szExeFile, exeName.c_str()) == 0) pids.push_back(pe.th32ProcessID);
    return pids;
}

}  // namespace gdl::engine::win
