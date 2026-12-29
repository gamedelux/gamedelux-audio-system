# ADR 0006 – WASAPI-Format, Taktung und Clock-Drift (Zwischenstand)

Status: angenommen für Phase 1–2, wird in Phase 5 ersetzt · Datum: 2026-12-14

## Entscheidung
* Shared Mode, ereignisgesteuert (`AUDCLNT_STREAMFLAGS_EVENTCALLBACK`), Thread mit MMCSS
  „Pro Audio“ und hoher Priorität.
* Format intern float32 / 48 kHz / Stereo; Windows konvertiert per
  `AUTOCONVERTPCM | SRC_DEFAULT_QUALITY` vom Mix-Format des Geräts.
* Loopback signalisiert ohne laufende Wiedergabe keine Ereignisse → Wartezeit mit 20-ms-Timeout.
* Geräteverlust (`AUDCLNT_E_DEVICE_INVALIDATED`, Audiodienst-Neustart) beendet den Stream
  sauber und setzt `deviceLost`; das erneute Öffnen übernimmt der Host (Phase 2).
* **Drift zwischen unabhängigen Geräteuhren** wird vorerst über einen SPSC-Ring mit
  Füllstandsregelung ausgeglichen (Überschuss verwerfen, Mangel mit Stille füllen, beides
  gezählt). Das ist hörbar, wenn es greift.

## Nachfolge (Phase 5)
Adaptives Resampling pro unabhängig getaktetem Gerät (Füllstand → PI-Regler → Resampling-
Verhältnis), Messung p95/p99 Callback-Zeit und Latenz per Loopback.
Exclusive Mode und IAudioClient3 (kleinere Shared-Mode-Perioden) als Option.
