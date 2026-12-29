// gdl-devsetup – richtet das GDL-Treibergerät ein oder entfernt es (für den Installer).
//
//   gdl-devsetup install PFAD\gdlvad.inf   Gerät ROOT\GdlVirtualAudio anlegen (falls nötig) und Treiber installieren
//   gdl-devsetup remove                     alle GDL-Geräte entfernen und das Treiberpaket aus dem Treiberspeicher löschen
//   gdl-devsetup status                     Geräte und Treiberpaket anzeigen
//
// Ersetzt devcon.exe (Microsoft-Entwicklerwerkzeug, nicht zur Weitergabe gedacht). Benötigt
// Administratorrechte. Rückgabe: 0 = OK, 1 = Fehler, 3010 = OK, Neustart erforderlich.
#include <windows.h>
#include <cfgmgr32.h>
#include <newdev.h>
#include <setupapi.h>

#include <cstdio>
#include <string>
#include <vector>

namespace {

constexpr wchar_t kHardwareId[] = L"ROOT\\GdlVirtualAudio";
// Hardware-ID-Liste (REG_MULTI_SZ): ID, Null, Null.
constexpr wchar_t kHardwareIdList[] = L"ROOT\\GdlVirtualAudio\0";
constexpr wchar_t kInfName[] = L"gdlvad.inf";
// {4d36e96c-e325-11ce-bfc1-08002be10318} – Geräteklasse MEDIA
const GUID kMediaClass = {0x4d36e96c, 0xe325, 0x11ce, {0xbf, 0xc1, 0x08, 0x00, 0x2b, 0xe1, 0x03, 0x18}};

// DiUninstallDevice (newdev.dll, ab Windows 7) zur Laufzeit laden – nicht jede Import-Bibliothek kennt sie.
using FnDiUninstallDevice = BOOL(WINAPI*)(HWND, HDEVINFO, PSP_DEVINFO_DATA, DWORD, PBOOL);
FnDiUninstallDevice diUninstallDevice() {
    HMODULE m = LoadLibraryExW(L"newdev.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    return m ? reinterpret_cast<FnDiUninstallDevice>(reinterpret_cast<void*>(GetProcAddress(m, "DiUninstallDevice"))) : nullptr;
}

std::wstring lastError() {
    const DWORD e = GetLastError();
    wchar_t* msg = nullptr;
    FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, nullptr, e, 0,
                   reinterpret_cast<wchar_t*>(&msg), 0, nullptr);
    std::wstring s = L"0x";
    wchar_t hex[16];
    swprintf(hex, 16, L"%08lX", static_cast<unsigned long>(e));
    s += hex;
    if (msg) {
        s += L" ";
        s += msg;
        LocalFree(msg);
        while (!s.empty() && (s.back() == L'\n' || s.back() == L'\r')) s.pop_back();
    }
    return s;
}

// Ruft fn(devInfoSet, devInfoData) für jedes vorhandene Gerät (auch getrennte) mit unserer Hardware-ID.
template <typename Fn>
int forEachGdlDevice(Fn fn) {
    HDEVINFO set = SetupDiGetClassDevsW(&kMediaClass, nullptr, nullptr, 0);
    if (set == INVALID_HANDLE_VALUE) return -1;
    int count = 0;
    SP_DEVINFO_DATA d{};
    d.cbSize = sizeof(d);
    for (DWORD i = 0; SetupDiEnumDeviceInfo(set, i, &d); ++i) {
        wchar_t ids[1024]{};
        if (!SetupDiGetDeviceRegistryPropertyW(set, &d, SPDRP_HARDWAREID, nullptr, reinterpret_cast<BYTE*>(ids), sizeof(ids) - 4, nullptr))
            continue;
        for (const wchar_t* p = ids; *p; p += wcslen(p) + 1) {
            if (_wcsicmp(p, kHardwareId) == 0) {
                ++count;
                fn(set, d);
                break;
            }
        }
    }
    SetupDiDestroyDeviceInfoList(set);
    return count;
}

// Veröffentlichte Treiberpakete (oemNN.inf), deren Originalname gdlvad.inf ist.
std::vector<std::wstring> publishedInfs() {
    std::vector<std::wstring> out;
    wchar_t windir[MAX_PATH];
    GetWindowsDirectoryW(windir, MAX_PATH);
    const std::wstring pattern = std::wstring(windir) + L"\\INF\\oem*.inf";
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(pattern.c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return out;
    do {
        const std::wstring path = std::wstring(windir) + L"\\INF\\" + fd.cFileName;
        HINF inf = SetupOpenInfFileW(path.c_str(), nullptr, INF_STYLE_WIN4, nullptr);
        if (inf == INVALID_HANDLE_VALUE) continue;
        SP_ORIGINAL_FILE_INFO_W orig{};
        orig.cbSize = sizeof(orig);
        BYTE buf[4096];
        auto* info = reinterpret_cast<PSP_INF_INFORMATION>(buf);
        if (SetupGetInfInformationW(inf, INFINFO_INF_SPEC_IS_HINF, info, sizeof(buf), nullptr) &&
            SetupQueryInfOriginalFileInformationW(info, 0, nullptr, &orig) && _wcsicmp(orig.OriginalInfName, kInfName) == 0) {
            out.push_back(fd.cFileName);
        }
        SetupCloseInfFile(inf);
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return out;
}

int cmdStatus() {
    const int n = forEachGdlDevice([](HDEVINFO set, SP_DEVINFO_DATA& d) {
        ULONG status = 0, problem = 0;
        wchar_t name[256] = L"?";
        SetupDiGetDeviceRegistryPropertyW(set, &d, SPDRP_FRIENDLYNAME, nullptr, reinterpret_cast<BYTE*>(name), sizeof(name), nullptr) ||
            SetupDiGetDeviceRegistryPropertyW(set, &d, SPDRP_DEVICEDESC, nullptr, reinterpret_cast<BYTE*>(name), sizeof(name), nullptr);
        const bool present = CM_Get_DevNode_Status(&status, &problem, d.DevInst, 0) == CR_SUCCESS;
        std::wprintf(L"Gerät: %ls – %ls\n", name,
                     !present ? L"nicht angeschlossen" : (problem ? L"FEHLER (Problemcode)" : L"OK"));
        if (present && problem) std::wprintf(L"  Problemcode %lu\n", problem);
    });
    if (n <= 0) std::wprintf(L"Gerät: nicht vorhanden\n");
    const auto infs = publishedInfs();
    for (const auto& i : infs) std::wprintf(L"Treiberpaket: %ls\n", i.c_str());
    if (infs.empty()) std::wprintf(L"Treiberpaket: nicht installiert\n");
    return 0;
}

int cmdInstall(const std::wstring& infArg) {
    wchar_t inf[MAX_PATH];
    if (!GetFullPathNameW(infArg.c_str(), MAX_PATH, inf, nullptr) || GetFileAttributesW(inf) == INVALID_FILE_ATTRIBUTES) {
        std::wprintf(L"INF nicht gefunden: %ls\n", infArg.c_str());
        return 1;
    }
    // Gerät nur anlegen, wenn es noch keins gibt (wiederholte Installation = Aktualisierung).
    if (forEachGdlDevice([](HDEVINFO, SP_DEVINFO_DATA&) {}) <= 0) {
        HDEVINFO set = SetupDiCreateDeviceInfoList(&kMediaClass, nullptr);
        if (set == INVALID_HANDLE_VALUE) {
            std::wprintf(L"Geräteliste: %ls\n", lastError().c_str());
            return 1;
        }
        SP_DEVINFO_DATA d{};
        d.cbSize = sizeof(d);
        const bool ok =
            SetupDiCreateDeviceInfoW(set, L"MEDIA", &kMediaClass, nullptr, nullptr, DICD_GENERATE_ID, &d) &&
            SetupDiSetDeviceRegistryPropertyW(set, &d, SPDRP_HARDWAREID, reinterpret_cast<const BYTE*>(kHardwareIdList),
                                              sizeof(kHardwareIdList) + sizeof(wchar_t)) &&
            SetupDiCallClassInstaller(DIF_REGISTERDEVICE, set, &d);
        const std::wstring err = ok ? L"" : lastError();
        SetupDiDestroyDeviceInfoList(set);
        if (!ok) {
            std::wprintf(L"Gerät anlegen fehlgeschlagen: %ls\n", err.c_str());
            return 1;
        }
        std::wprintf(L"Gerät %ls angelegt\n", kHardwareId);
    }
    BOOL reboot = FALSE;
    if (!UpdateDriverForPlugAndPlayDevicesW(nullptr, kHardwareId, inf, INSTALLFLAG_FORCE, &reboot)) {
        std::wprintf(L"Treiberinstallation fehlgeschlagen: %ls\n", lastError().c_str());
        return 1;
    }
    std::wprintf(L"Treiber installiert%ls\n", reboot ? L" – Neustart erforderlich" : L"");
    return reboot ? 3010 : 0;
}

int cmdRemove() {
    bool reboot = false;
    int failed = 0;
    const auto uninstall = diUninstallDevice();
    forEachGdlDevice([&](HDEVINFO set, SP_DEVINFO_DATA& d) {
        BOOL needReboot = FALSE;
        // Fallback: SetupDiRemoveDevice entfernt das Gerät ohne Unterknoten-Behandlung.
        const BOOL ok = uninstall ? uninstall(nullptr, set, &d, 0, &needReboot) : SetupDiRemoveDevice(set, &d);
        if (ok) {
            std::wprintf(L"Gerät entfernt\n");
            reboot = reboot || needReboot;
        } else {
            std::wprintf(L"Gerät entfernen fehlgeschlagen: %ls\n", lastError().c_str());
            ++failed;
        }
    });
    for (const auto& oem : publishedInfs()) {
        if (SetupUninstallOEMInfW(oem.c_str(), SUOI_FORCEDELETE, nullptr)) {
            std::wprintf(L"Treiberpaket %ls gelöscht\n", oem.c_str());
        } else {
            std::wprintf(L"Treiberpaket %ls löschen fehlgeschlagen: %ls\n", oem.c_str(), lastError().c_str());
            ++failed;
        }
    }
    if (failed) return 1;
    return reboot ? 3010 : 0;
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    const std::wstring cmd = argc > 1 ? argv[1] : L"";
    if (cmd == L"install" && argc > 2) return cmdInstall(argv[2]);
    if (cmd == L"remove") return cmdRemove();
    if (cmd == L"status") return cmdStatus();
    std::wprintf(L"gdl-devsetup install PFAD\\gdlvad.inf | remove | status\n");
    return 1;
}
