# Roadmap

## GAS CONSOLE V2 (Masterplan Rev. 2)
- [x] Phase A: Ist/Soll-Analyse (`docs/IST_SOLL.md`)
- [x] Phase B: Rebranding, Rollen, Migration, Treiber-Endpunkte (VM-Test offen)
- [x] Phase C: Monitor/Stream Preview, Sidetone, Panic, Reconnect, Oberfläche CONSOLE V2 (Sichtprüfung offen)
- [ ] Phase D: XY-Pad, echte EQ/Dynamics-DSP, Ducking, DIM/Mono am Monitor
- [ ] Phase E: Theme-Editor, Hotkeys, Tray, Soundboard
- [ ] Phase F: Control Deck, OBS-Anbindung, Recorder
- [ ] Phase G: Hardware-Controller, Remote, Analyse
- [ ] Phase H: Updater, Release

# Roadmap

Legende: ✅ umgesetzt und getestet · 🟡 umgesetzt, Test auf Windows-Hardware ausstehend ·
⬜ offen. Alles ohne ✅ ist Zielumfang, nicht fertig.

## Phase 1 – Repository, Toolchain, UI-Shell, kleinster WASAPI-Pfad
- ✅ Repository-Struktur, CMake-Presets, .NET-Projektmappe, ADRs, Lizenzinventar
- ✅ Engine-Kern C++20 mit 29 Unit-Tests (ASan/UBSan, `-Werror`)
- ✅ Desktop-Kern (MVVM, Themes, Faderkennlinie, Matrix, Fat-Channel-Mathematik) mit 19 Tests
- 🟡 PowerShell-Skripte bootstrap/build/test/package (geschrieben, auf Windows auszuführen)
- 🟡 CI-Workflow GitHub Actions (Windows + Linux)
- 🟡 WASAPI-Backend + `gdl-engine-cli` (für Windows kompiliert, nicht auf Hardware gelaufen)
- 🟡 WinUI-3-Mixer-Shell im Demo-Modus mit Input/Subgroup/AUX/FX/VCA-Banks, Master-Sektion,
  Routing-Matrix, Fat Channel, fünf Themes (XAML wohlgeformt, C# syntaktisch geprüft; erster
  echter Build auf Windows ausstehend)
- ⬜ Treiber-Spike in Hyper-V-VM (Signierung und PCM-Transport klären, ADR 0007)

## Phase 2 – Engine MVP
- ✅ Host-Prozess in der Benutzersitzung besitzt Engine und Geräte (⬜ Tray, Autostart)
- ✅ IPC: Named Pipe mit Benutzer-ACL, versioniertes JSON-Protokoll, Revisionen, Fehlercodes, Fuzz-Tests
  (⬜ Meter über Shared Memory statt Pipe)
- ✅ UI im Engine-Modus mit echten Pegeln, UI-Neustart ohne Audio-Unterbrechung (⬜ Geräteauswahl in der UI)
- 🟡 Geräteerkennung + Hotplug-Ereignisse (Code vorhanden), ⬜ automatisches Wiederverbinden
- 🟡 Mic-Capture, Loopback, Ausgabe, Pegel/Fader/Mute (über CLI)

## Phase 3 – Graph
- ✅ Subgroups, VCA, AUX, Pre/Post-Sends, Gruppen-Mute, Mute-Gruppen, Zyklus-/Duplikat-/Doppelpfadprüfung
- ⬜ FX-Return mit Wet/Dry, Solo (PFL/AFL/SIP) mit Solo-Safe über Monitorbus
- ⬜ Mix-minus-Assistent für Chat-Apps, Latenzkompensation

## Phase 4 – Virtueller Treiber
- ⬜ ein Render/Capture-Paar mit PCM-Roundtrip-Nachweis → mehrere Endpunkte
- ⬜ PnP/Power/Uninstall, Driver Verifier (nur VM), Signierung als Release-Gate

## Phase 5 – App-Router und Geräte
- 🟡 Session-Erkennung (PID, Prozesspfad, Anzeigename)
- ⬜ App-Zuordnung über stabile Identität, Prozess-Loopback, adaptives Resampling (ADR 0006)

## Phase 6 – DSP und UI-Finalisierung
- 🟡 EQ-/Dynamics-Kurven in der UI (Mathematik getestet), ⬜ DSP in der Engine
- ⬜ LUFS/True Peak, Sends-on-Fader-Feinschliff, Profile, DPI-Tests 100–200 %, Mini-Mixer, Tray

## Phase 7 – OBS
- ⬜ Virtuelle Capture-Endpunkte als OBS-Quellen, WebSocket 5.x optional, 6-Spur-Test mit ffprobe

## Phase 8 – Zusatzmodule
- ⬜ Soundboard, Automatisierung, MIDI Learn, Stream Deck, Remote, VST3 (MIT), ASIO (Lizenz klären), Network Audio

## Phase 9 – Release
- ⬜ Signierte Pakete, Install/Upgrade/Rollback/Uninstall, Gerätestandards sichern/wiederherstellen, Handbuch
