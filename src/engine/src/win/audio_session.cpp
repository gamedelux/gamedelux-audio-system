#include "com_util.hpp"

#include <audiopolicy.h>
#include <shlwapi.h>
#include <propkeydef.h>
#include <functiondiscoverykeys_devpkey.h>
#include <mmdeviceapi.h>
#include <tlhelp32.h>
#include <winver.h>

#include "gdl/engine/win/wasapi.hpp"

#include <iterator>
#include <map>
#include <vector>

namespace gdl::engine::win {

namespace {

std::wstring processPath(DWORD pid) {
    HandleGuard proc(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
    if (!proc.get()) return {};
    wchar_t buf[MAX_PATH * 2];
    DWORD size = static_cast<DWORD>(std::size(buf));
    if (!QueryFullProcessImageNameW(proc.get(), 0, buf, &size)) return {};
    return std::wstring(buf, size);
}

// Anzeigenamen wie "@%SystemRoot%\System32\AudioSrv.Dll,-202" in lesbaren Text auflösen.
std::wstring resolveIndirect(const std::wstring& text) {
    if (text.empty() || text[0] != L'@') return text;
    wchar_t buf[256];
    if (SUCCEEDED(SHLoadIndirectString(text.c_str(), buf, static_cast<UINT>(std::size(buf)), nullptr))) return buf;
    return text;
}

}  // namespace

std::vector<SessionInfo> enumerateSessions(std::wstring& error) {
    std::vector<SessionInfo> result;
    ComPtr<IMMDeviceEnumerator> en;
    HRESULT hr = CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator), en.putVoid());
    if (FAILED(hr)) {
        error = L"MMDeviceEnumerator: " + describeHresult(hr);
        return result;
    }
    ComPtr<IMMDeviceCollection> devices;
    hr = en->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, devices.put());
    if (FAILED(hr)) {
        error = L"EnumAudioEndpoints: " + describeHresult(hr);
        return result;
    }
    UINT deviceCount = 0;
    devices->GetCount(&deviceCount);
    for (UINT d = 0; d < deviceCount; ++d) {
        ComPtr<IMMDevice> dev;
        if (FAILED(devices->Item(d, dev.put()))) continue;
        std::wstring devName;
        {
            ComPtr<IPropertyStore> props;
            if (SUCCEEDED(dev->OpenPropertyStore(STGM_READ, props.put()))) {
                PROPVARIANT v;
                PropVariantInit(&v);
                if (SUCCEEDED(props->GetValue(PKEY_Device_FriendlyName, &v)) && v.vt == VT_LPWSTR) devName = v.pwszVal;
                PropVariantClear(&v);
            }
        }
        ComPtr<IAudioSessionManager2> mgr;
        if (FAILED(dev->Activate(__uuidof(IAudioSessionManager2), CLSCTX_ALL, nullptr, mgr.putVoid()))) continue;
        ComPtr<IAudioSessionEnumerator> sessions;
        if (FAILED(mgr->GetSessionEnumerator(sessions.put()))) continue;
        int count = 0;
        sessions->GetCount(&count);
        for (int i = 0; i < count; ++i) {
            ComPtr<IAudioSessionControl> ctl;
            if (FAILED(sessions->GetSession(i, ctl.put()))) continue;
            ComPtr<IAudioSessionControl2> ctl2;
            if (FAILED(ctl->QueryInterface(__uuidof(IAudioSessionControl2), ctl2.putVoid()))) continue;
            SessionInfo info;
            info.deviceName = devName;
            DWORD pid = 0;
            ctl2->GetProcessId(&pid);
            info.processId = pid;
            info.systemSounds = ctl2->IsSystemSoundsSession() == S_OK;
            AudioSessionState state = AudioSessionStateInactive;
            ctl->GetState(&state);
            info.state = static_cast<int>(state);
            CoMem<wchar_t> display, ident;
            if (SUCCEEDED(ctl->GetDisplayName(display.put())) && display.get()) info.displayName = resolveIndirect(display.get());
            if (SUCCEEDED(ctl2->GetSessionIdentifier(ident.put())) && ident.get()) info.sessionIdentifier = ident.get();
            if (pid != 0) info.processPath = processPath(pid);
            result.push_back(std::move(info));
        }
    }
    return result;
}

std::wstring processDescription(const std::wstring& imagePath) {
    if (imagePath.empty()) return {};
    DWORD dummy = 0;
    const DWORD size = GetFileVersionInfoSizeW(imagePath.c_str(), &dummy);
    if (size == 0) return {};
    std::vector<BYTE> data(size);
    if (!GetFileVersionInfoW(imagePath.c_str(), 0, size, data.data())) return {};
    struct Lang { WORD lang, codepage; }* langs = nullptr;
    UINT len = 0;
    if (!VerQueryValueW(data.data(), L"\\VarFileInfo\\Translation", reinterpret_cast<void**>(&langs), &len) || len < sizeof(Lang)) return {};
    for (UINT i = 0; i < len / sizeof(Lang); ++i) {
        wchar_t key[64];
        swprintf(key, std::size(key), L"\\StringFileInfo\\%04x%04x\\FileDescription", langs[i].lang, langs[i].codepage);
        wchar_t* text = nullptr;
        UINT tlen = 0;
        if (VerQueryValueW(data.data(), key, reinterpret_cast<void**>(&text), &tlen) && text && tlen > 1) return std::wstring(text);
    }
    return {};
}

std::uint32_t findRootProcess(const std::wstring& exeName) {
    HandleGuard snap(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
    if (snap.get() == INVALID_HANDLE_VALUE || !snap.get()) return 0;
    std::map<DWORD, std::pair<DWORD, bool>> procs;  // pid -> (parent, Name passt)
    PROCESSENTRY32W pe{};
    pe.dwSize = sizeof(pe);
    for (BOOL ok = Process32FirstW(snap.get(), &pe); ok; ok = Process32NextW(snap.get(), &pe)) {
        procs[pe.th32ProcessID] = {pe.th32ParentProcessID, _wcsicmp(pe.szExeFile, exeName.c_str()) == 0};
    }
    std::uint32_t best = 0;
    ULONGLONG bestStart = ~0ULL;
    for (const auto& [pid, info] : procs) {
        if (!info.second) continue;
        auto parent = procs.find(info.first);
        if (parent != procs.end() && parent->second.second) continue;  // Unterprozess desselben Programms
        HandleGuard h(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
        ULONGLONG start = ~0ULL - 1;
        if (h.get()) {
            FILETIME c{}, e{}, k{}, u{};
            if (GetProcessTimes(h.get(), &c, &e, &k, &u)) start = (static_cast<ULONGLONG>(c.dwHighDateTime) << 32) | c.dwLowDateTime;
        }
        if (start < bestStart) {
            bestStart = start;
            best = pid;
        }
    }
    return best;
}

bool processAlive(std::uint32_t processId) {
    if (processId == 0) return false;
    HandleGuard h(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, processId));
    if (!h.get()) return false;
    DWORD code = 0;
    return GetExitCodeProcess(h.get(), &code) && code == STILL_ACTIVE;
}

}  // namespace gdl::engine::win
