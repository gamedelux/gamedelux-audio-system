// Instanziiert die benötigten GUIDs/PROPERTYKEYs genau einmal.
#include <initguid.h>

#include "com_util.hpp"

#include <propkeydef.h>
#include <functiondiscoverykeys_devpkey.h>
#include <ks.h>
#include <ksmedia.h>
#include <mmdeviceapi.h>

#include "gdl/engine/win/wasapi.hpp"

#include <cstdio>

namespace gdl::engine::win {

ComScope::ComScope() {
    const HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    // RPC_E_CHANGED_MODE: Thread ist bereits STA (z. B. UI); COM ist dann nutzbar,
    // darf aber nicht von uns wieder abgebaut werden.
    ok_ = SUCCEEDED(hr) || hr == RPC_E_CHANGED_MODE;
    uninit_ = SUCCEEDED(hr);
}

ComScope::~ComScope() {
    if (uninit_) CoUninitialize();
}

namespace {
// FormatMessage kennt die WASAPI-Fehlercodes nicht; hier verständliche Texte.
const wchar_t* audioClientError(long hr) {
    switch (static_cast<unsigned long>(hr)) {
        case 0x88890001: return L"Audioclient nicht initialisiert";
        case 0x88890002: return L"Audioclient bereits initialisiert";
        case 0x88890004: return L"Gerät wurde entfernt oder deaktiviert";
        case 0x88890008: return L"Format wird vom Gerät nicht unterstützt";
        case 0x8889000A: return L"Gerät wird exklusiv von einer anderen Anwendung verwendet (z. B. Voicemeeter, ASIO-Treiber oder ein Spiel im Exklusivmodus)";
        case 0x88890010: return L"Windows-Audiodienst läuft nicht";
        case 0x88890017: return L"Exklusivmodus ist für dieses Gerät in den Windows-Soundeinstellungen nicht erlaubt";
        case 0x88890019: return L"Puffergröße passt nicht zur Geräteperiode";
        case 0x88890020: return L"Puffergröße außerhalb des erlaubten Bereichs";
        case 0x88890021: return L"Gerät wird bereits von einer anderen Audiositzung verwendet";
        default: return nullptr;
    }
}
}  // namespace

std::wstring describeHresult(long hr) {
    if (const wchar_t* known = audioClientError(hr)) {
        wchar_t code[16];
        std::swprintf(code, 16, L"0x%08lX", static_cast<unsigned long>(hr));
        return std::wstring(code) + L" (" + known + L")";
    }
    wchar_t* text = nullptr;
    const DWORD n = FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
                                   nullptr, static_cast<DWORD>(hr), 0, reinterpret_cast<wchar_t*>(&text), 0, nullptr);
    wchar_t code[16];
    std::swprintf(code, 16, L"0x%08lX", static_cast<unsigned long>(hr));
    std::wstring result = code;
    if (n && text) {
        std::wstring msg(text, n);
        while (!msg.empty() && (msg.back() == L'\n' || msg.back() == L'\r' || msg.back() == L' ')) msg.pop_back();
        result += L" (" + msg + L")";
    }
    if (text) LocalFree(text);
    return result;
}

}  // namespace gdl::engine::win
