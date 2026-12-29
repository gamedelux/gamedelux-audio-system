#pragma once
// Named-Pipe-Server für die Oberfläche: eine Verbindung zur Zeit, zeilenweises JSON,
// Zugriff ausschließlich für den angemeldeten Benutzer (DACL), keine Remote-Clients.

#include "gdl/ipc/command_handler.hpp"

#include <windows.h>

#include <atomic>
#include <string>

namespace gdl::host {

std::wstring currentUserSid();
std::wstring pipeNameForCurrentUser();  // \\.\pipe\GdlAudioStudio.<SID>

class PipeServer {
public:
    PipeServer() = default;
    ~PipeServer();
    PipeServer(const PipeServer&) = delete;
    PipeServer& operator=(const PipeServer&) = delete;

    bool create(std::wstring& error);
    // Läuft, bis stopEvent signalisiert wird. Führt alle Engine-Steuerbefehle auf diesem
    // Thread aus (einziger Steuer-Thread). Meter werden mit ~30 Hz gesendet.
    void run(ipc::CommandHandler& handler, HANDLE stopEvent, const std::atomic<bool>& audioFailed);

    std::uint64_t connections() const noexcept { return connections_; }
    std::uint64_t requests() const noexcept { return requests_; }

private:
    bool writeLine(const std::string& line);
    void serveClient(ipc::CommandHandler& handler, HANDLE stopEvent, const std::atomic<bool>& audioFailed);

    HANDLE pipe_ = INVALID_HANDLE_VALUE;
    HANDLE ioEvent_ = nullptr;
    HANDLE writeEvent_ = nullptr;
    std::uint64_t connections_ = 0;
    std::uint64_t requests_ = 0;
    std::uint64_t meterSeq_ = 0;
};

}  // namespace gdl::host
