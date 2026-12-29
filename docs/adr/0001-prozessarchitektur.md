# ADR 0001 – Prozessarchitektur: Engine im Host, UI getrennt

Status: angenommen · Datum: 2026-12-14

## Kontext
Audio darf bei einem UI-Neustart oder -Absturz nicht abreißen. Benutzer-Audiositzungen
(WASAPI-Sessions, Prozess-Loopback, Standardgeräte) gehören zur interaktiven Sitzung des
Nutzers; ein Session-0-Dienst sieht diese nicht zuverlässig.

## Entscheidung
* `src/engine`: C++20-Bibliothek, plattformneutraler Kern (Graph, Mix, Meter) plus
  Windows-Backend (WASAPI/MMDevice). Keine UI-Abhängigkeit.
* `src/host`: eigener Prozess in der Benutzersitzung (Autostart pro Benutzer, Tray), besitzt
  Engine und Geräte. Kein Windows-Dienst in Session 0.
* `src/desktop`: WinUI-3-Oberfläche (C#/.NET, MVVM). Verbindet sich per Named Pipe mit dem
  Host; Meter über Shared Memory. Beendet oder startet die UI neu, läuft Audio weiter.
* `src/ipc`: versioniertes Protokoll, Pipe-ACL nur für den aktuellen Benutzer-SID,
  Validierung jedes Befehls vor dem Graph-Commit, Revisionsnummern gegen veraltete Änderungen.
* `src/driver`: schlanker Kernel-Treiber nur für PCM-Transport virtueller Endpunkte; DSP
  ausschließlich im User-Mode.

## Konsequenzen
* Zwischen Engine und UI ist jede Interaktion ein serialisierbarer Befehl (testbar, fuzzbar).
* Bis Host und IPC existieren, läuft die UI ausdrücklich im Demo-Modus (siehe ADR 0004).
* Die Engine ist ohne UI über `gdl-engine-cli` testbar.
