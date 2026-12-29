# GameDeLux Audio System (GAS)

Native Audio-Routing-Software für Windows 11 im Stil eines digitalen Mischpults – Subgroups,
VCA, AUX-Busse, Routing-Matrix, eigene virtuelle Audiogeräte und OBS-Kompatibilität.
Ein Projekt von GAMEDELUX. Offline nutzbar, kein Konto, Deutsch und Englisch.

> Aktueller Stand und was davon tatsächlich getestet ist: **[STATUS.md](STATUS.md)**.
> Gesamtplan: [docs/roadmap.md](docs/roadmap.md).

## Aufbau

| Pfad | Inhalt |
|---|---|
| `src/engine` | C++20-Echtzeit-Engine: Routing-Graph, Mix, VCA, Meter; WASAPI-Backend; `gdl-engine-cli` |
| `src/desktop/GdlStudio.Core` | plattformneutrale UI-Logik (MVVM, Themes, Skalen, Sitzungsmodell) |
| `src/desktop/GdlStudio.App` | WinUI-3-Oberfläche |
| `src/host`, `src/ipc` | Host-Prozess und IPC (Phase 2) |
| `src/driver` | virtueller Audiotreiber auf SysVAD-Basis (Phase 4, nur VM) |
| `tests/` | Engine- und Desktop-Tests (ohne Fremdabhängigkeiten) |
| `docs/adr/` | Architekturentscheidungen |

## Schnellstart (Windows)

```powershell
.\bootstrap.ps1                       # Umgebung prüfen
.\build.ps1 -Configuration Release    # Engine, Desktop-Kern, Tests, App
.\test.ps1  -Configuration Release    # alle Unit-Tests
```
Danach: [docs/windows-testanleitung.md](docs/windows-testanleitung.md).

Voraussetzungen: Visual Studio 2022/2026 mit „Desktopentwicklung mit C++“ und
„WinUI-Anwendungsentwicklung“, Windows SDK, CMake ≥ 3.25, Ninja, .NET SDK 10.

## Entwicklung unter Linux (Engine- und Desktop-Kern)

```bash
cmake --preset linux-asan && cmake --build --preset linux-asan && ctest --preset linux-asan
cmake --preset mingw-cross && cmake --build --preset mingw-cross    # Windows-Compile-Nachweis
dotnet run --project tests/desktop/GdlStudio.Core.Tests -c Release
```

## Sicherheitsgrundsätze
Keine Treiberinstallation auf dem Haupt-PC, keine Testsignierung, kein Abschalten von Secure Boot.
Treiberarbeit ausschließlich in einer VM mit Snapshot ([docs/treiber-testumgebung.md](docs/treiber-testumgebung.md)).
Die App benötigt keine Adminrechte; das Werkzeug `gdl-engine-cli` ändert keine Standardgeräte.

## OBS und Discord ohne eigenen Treiber

- **OBS:** Das Setup installiert das GAS-Plugin für OBS. In OBS eine Quelle „GAS Audio (GameDeLux Audio
  System)“ hinzufügen und den Ausgang wählen (Stream, VOD, Recording, Chat Mic, AUX 1–5).
- **Discord & Co.:** Das Setup bietet VB-CABLE von VB-Audio an (Donationware, vb-cable.com; wird von der
  offiziellen Seite geladen). GAS legt Chat Mic automatisch auf „CABLE Input“; in Discord „CABLE Output“
  als Mikrofon wählen.

## Lizenz

GPL-3.0-or-later, Copyright (C) 2026 Shaduckster (GAMEDELUX). Details: [LICENSE.md](LICENSE.md),
Lizenztext: [COPYING](COPYING), Fremdkomponenten: [LICENSES/THIRD_PARTY.md](LICENSES/THIRD_PARTY.md).

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/) – beantragt. Rollen, Datenschutz und Ablauf:
[docs/code-signing-policy.md](docs/code-signing-policy.md).
