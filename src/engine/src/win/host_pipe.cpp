#include <windows.h>
#include <sddl.h>

#include "gdl/engine/win/wasapi.hpp"

#include <vector>

namespace gdl::engine::win {

std::wstring currentUserSid() {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return {};
    DWORD size = 0;
    GetTokenInformation(token, TokenUser, nullptr, 0, &size);
    std::vector<BYTE> buf(size);
    std::wstring result;
    if (size && GetTokenInformation(token, TokenUser, buf.data(), size, &size)) {
        auto* user = reinterpret_cast<TOKEN_USER*>(buf.data());
        LPWSTR sid = nullptr;
        if (ConvertSidToStringSidW(user->User.Sid, &sid)) {
            result = sid;
            LocalFree(sid);
        }
    }
    CloseHandle(token);
    return result;
}

std::wstring hostPipeName() { return L"\\\\.\\pipe\\GdlAudioStudio." + currentUserSid(); }

}  // namespace gdl::engine::win
