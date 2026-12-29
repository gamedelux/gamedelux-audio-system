# ADR 0003 – Toolchain und gepinnte Versionen

Status: angenommen · Datum: 2026-12-14 (Versionen an diesem Tag geprüft)

| Komponente | Festlegung | Begründung / Quelle |
|---|---|---|
| C++ | C++20, CMake ≥ 3.25, Ninja | Presets v6, MSVC `/W4 /WX`, GCC/Clang `-Wall -Wextra -Wconversion -Werror` |
| Compiler Release | MSVC (Visual Studio 2022/2026, x64) | offizieller Windows-Toolchain-Pfad |
| Compile-Nachweis CI | MinGW-w64 (GCC 13, posix-Threads) | Linux-Runner baut das WASAPI-Backend für Windows |
| .NET | .NET 10 (LTS, Support bis 14.11.2028) | .NET 8 und 9 sind seit 10.11.2026 außer Support (dotnet.microsoft.com/support/policy) |
| Windows App SDK | 2.4.0 (Stable-Kanal) | learn.microsoft.com/windows/apps/windows-app-sdk/release-channels; ab 2.0 SemVer |
| Ziel-TFM App | net10.0-windows10.0.22621.0, Minimum 10.0.19041.0 | WinUI 3 unpackaged, selbstenthaltene Laufzeit |
| Testframeworks | keine – eigene minimale Runner | offline baubar, keine NuGet-/FetchContent-Abhängigkeit (ADR 0005) |

Vor jedem Release erneut prüfen und hier mit Datum aktualisieren.
