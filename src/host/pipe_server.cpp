#include "pipe_server.hpp"
#include "host_log.hpp"

#include "gdl/engine/win/wasapi.hpp"

#include <sddl.h>

#include <cstdio>
#include <vector>

namespace gdl::host {

namespace {
constexpr std::size_t kMaxLine = 1u << 20;
constexpr DWORD kMeterIntervalMs = 33;
constexpr DWORD kWriteTimeoutMs = 1000;
}  // namespace

std::wstring currentUserSid() { return engine::win::currentUserSid(); }
std::wstring pipeNameForCurrentUser() { return engine::win::hostPipeName(); }

PipeServer::~PipeServer() {
    if (pipe_ != INVALID_HANDLE_VALUE) CloseHandle(pipe_);
    if (ioEvent_) CloseHandle(ioEvent_);
    if (writeEvent_) CloseHandle(writeEvent_);
}

bool PipeServer::create(std::wstring& error) {
    const std::wstring sid = currentUserSid();
    if (sid.empty()) {
        error = L"Benutzer-SID konnte nicht ermittelt werden";
        return false;
    }
    // Nur der aktuelle Benutzer erhält Zugriff; geschützte DACL ohne Vererbung.
    const std::wstring sddl = L"D:P(A;;GA;;;" + sid + L")";
    PSECURITY_DESCRIPTOR sd = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &sd, nullptr)) {
        error = L"Sicherheitsbeschreibung konnte nicht erstellt werden";
        return false;
    }
    SECURITY_ATTRIBUTES sa{sizeof(sa), sd, FALSE};
    pipe_ = CreateNamedPipeW(pipeNameForCurrentUser().c_str(),
                             PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE,
                             PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS, 1, 64 * 1024,
                             64 * 1024, 0, &sa);
    LocalFree(sd);
    if (pipe_ == INVALID_HANDLE_VALUE) {
        const DWORD e = GetLastError();
        error = e == ERROR_ACCESS_DENIED ? L"Ein anderer GDL-Host läuft bereits für diesen Benutzer"
                                         : L"CreateNamedPipe fehlgeschlagen (" + std::to_wstring(e) + L")";
        return false;
    }
    ioEvent_ = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    writeEvent_ = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    return ioEvent_ && writeEvent_;
}

bool PipeServer::writeLine(const std::string& line) {
    std::string data = line;
    data.push_back('\n');
    OVERLAPPED ov{};
    ov.hEvent = writeEvent_;
    ResetEvent(writeEvent_);
    DWORD written = 0;
    if (!WriteFile(pipe_, data.data(), static_cast<DWORD>(data.size()), &written, &ov)) {
        if (GetLastError() != ERROR_IO_PENDING) return false;
        // Liest die Oberfläche nicht mehr, wird die Verbindung getrennt statt zu blockieren.
        if (WaitForSingleObject(writeEvent_, kWriteTimeoutMs) != WAIT_OBJECT_0) {
            CancelIoEx(pipe_, &ov);
            GetOverlappedResult(pipe_, &ov, &written, TRUE);
            return false;
        }
        if (!GetOverlappedResult(pipe_, &ov, &written, FALSE)) return false;
    }
    return written == data.size();
}

void PipeServer::run(ipc::CommandHandler& handler, HANDLE stopEvent, const std::atomic<bool>& audioFailed) {
    while (WaitForSingleObject(stopEvent, 0) != WAIT_OBJECT_0 && !audioFailed) {
        OVERLAPPED ov{};
        ov.hEvent = ioEvent_;
        ResetEvent(ioEvent_);
        bool connected = ConnectNamedPipe(pipe_, &ov) != FALSE;
        const DWORD err = GetLastError();
        if (!connected && err == ERROR_PIPE_CONNECTED) {
            connected = true;
        } else if (!connected && err == ERROR_IO_PENDING) {
            HANDLE waits[2] = {stopEvent, ioEvent_};
            while (true) {
                const DWORD w = WaitForMultipleObjects(2, waits, FALSE, 250);
                if (w == WAIT_OBJECT_0 || audioFailed) {
                    CancelIoEx(pipe_, &ov);
                    return;
                }
                if (w == WAIT_OBJECT_0 + 1) {
                    DWORD dummy = 0;
                    connected = GetOverlappedResult(pipe_, &ov, &dummy, FALSE) != FALSE;
                    break;
                }
            }
        }
        if (!connected) {
            DisconnectNamedPipe(pipe_);
            continue;
        }
        ++connections_;
        logf(L"Oberfläche verbunden (Verbindung %llu)\n", static_cast<unsigned long long>(connections_));
        serveClient(handler, stopEvent, audioFailed);
        handler.metersSubscribed = false;
        if (handler.onDisconnect) handler.onDisconnect();
        FlushFileBuffers(pipe_);
        DisconnectNamedPipe(pipe_);
        logf(L"Oberfläche getrennt\n");
    }
}

void PipeServer::serveClient(ipc::CommandHandler& handler, HANDLE stopEvent, const std::atomic<bool>& audioFailed) {
    std::string pending;
    char buf[8192];
    OVERLAPPED ov{};
    ov.hEvent = ioEvent_;
    bool readPending = false;
    DWORD lastMeter = GetTickCount();

    while (!audioFailed) {
        if (!readPending) {
            ResetEvent(ioEvent_);
            DWORD got = 0;
            if (ReadFile(pipe_, buf, sizeof buf, &got, &ov)) {
                SetEvent(ioEvent_);  // sofort fertig: im nächsten Schritt abholen
            } else if (GetLastError() != ERROR_IO_PENDING) {
                return;  // Client weg
            }
            readPending = true;
        }

        const DWORD now = GetTickCount();
        const DWORD elapsed = now - lastMeter;
        const DWORD timeout = elapsed >= kMeterIntervalMs ? 0 : kMeterIntervalMs - elapsed;
        HANDLE waits[2] = {stopEvent, ioEvent_};
        const DWORD w = WaitForMultipleObjects(2, waits, FALSE, timeout);
        if (w == WAIT_OBJECT_0) {
            CancelIoEx(pipe_, &ov);
            return;
        }
        if (w == WAIT_OBJECT_0 + 1) {
            DWORD got = 0;
            readPending = false;
            if (!GetOverlappedResult(pipe_, &ov, &got, FALSE) || got == 0) return;
            pending.append(buf, got);
            std::size_t pos;
            while ((pos = pending.find('\n')) != std::string::npos) {
                std::string line = pending.substr(0, pos);
                pending.erase(0, pos + 1);
                if (!line.empty() && line.back() == '\r') line.pop_back();
                if (line.empty()) continue;
                ++requests_;
                if (!writeLine(handler.handle(line))) return;
            }
            if (pending.size() > kMaxLine) {
                writeLine(R"({"v":1,"ok":false,"error":{"code":"TOO_LARGE","message":"Nachricht zu groß"}})");
                return;
            }
        }
        if (GetTickCount() - lastMeter >= kMeterIntervalMs) {
            lastMeter = GetTickCount();
            if (handler.metersSubscribed && !writeLine(handler.meterEvent(++meterSeq_))) {
                if (readPending) CancelIoEx(pipe_, &ov);
                return;
            }
        }
    }
    if (readPending) CancelIoEx(pipe_, &ov);
}

}  // namespace gdl::host
