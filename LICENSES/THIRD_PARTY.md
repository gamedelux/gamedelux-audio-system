# Lizenzinventar

Stand: 2026-12-29. Vor jeder Übernahme von Code und vor jedem Release erneut prüfen.

## Aktuell im Repository enthalten

| Komponente | Ort | Lizenz | Hinweis |
|---|---|---|---|
| Steinberg VST 3 SDK 3.8.1 (nur Hosting-Teile: pluginterfaces, base, public.sdk/source common/hosting/utility) | third_party/vst3sdk | MIT (Copyright Steinberg Media Technologies GmbH) | Lizenztext: LICENSES/Steinberg-VST3-SDK-MIT.txt, wird mit dem Setup ausgeliefert. „VST“ ist eine Marke von Steinberg – Logo nur nach den VST-Usage-Guidelines verwenden |

| libobs-Header aus obs-studio (nur öffentliche Header, kein Code gelinkt) | third_party/libobs | GPL-2.0-or-later (Copyright OBS Project und Mitwirkende) | nur für das GAS-OBS-Plugin; Lizenztext: third_party/libobs/COPYING. Mit GPL-3.0-or-later von GAS vereinbar |
| SysVAD-Treiberbeispiel (Grundlage des eigenen Testtreibers) | src/driver | MS-PL | eigenständiges Programm, nicht mit GAS gelinkt; Copyright- und Lizenzhinweise bleiben erhalten |

Alles andere (Engine, Desktop-Kern, Oberfläche, OBS-Plugin, Tests) ist Eigenentwicklung unter
GPL-3.0-or-later (siehe LICENSE.md).

## Auf Wunsch heruntergeladen (nicht mitgeliefert)

| Komponente | Verwendung | Lizenz | Hinweis |
|---|---|---|---|
| VB-CABLE (VB-Audio, vb-cable.com) | Chat Mic für Discord & Co. ohne eigenen Treiber | Donationware | VB-CABLE is a donationware. Das Setup lädt es nur, wenn die Komponente gewählt ist, von download.vb-audio.com und prüft die Signatur von VB-Audio. Nicht im GAS-Setup enthalten (SignPath: keine proprietären Bestandteile) |

## Laufzeit-/Build-Abhängigkeiten (nicht im Repository)

| Komponente | Verwendung | Lizenz | Hinweis |
|---|---|---|---|
| Windows SDK (Core Audio, MMDevice, AVRT) | Engine-Backend | Microsoft-Lizenzbedingungen | Header/Importbibliotheken, nicht weiterverteilt |
| .NET 10 | Desktop | MIT | |
| Windows App SDK 2.4.0 | WinUI 3 | Microsoft-Lizenzbedingungen (Redistributable) | wird selbstenthalten mit der App ausgeliefert – Weitergabebedingungen vor Release prüfen |

## Geplant – Lizenz geprüft, noch nicht übernommen

| Komponente | Zweck | Lizenz (Stand) | Konsequenz |
|---|---|---|---|
| SysVAD (microsoft/Windows-driver-samples) | Basis virtueller Treiber | MS-PL | Quelltextweitergabe nur unter MS-PL; Copyright-/Lizenzhinweise behalten |
| ASIO SDK | optionales Backend (Phase 8) | GPLv3 oder proprietäre Steinberg-Lizenz | GPLv3 würde die App copyleft machen → für Closed Source proprietäre Lizenz bei Steinberg anfragen |
| RNNoise | Rauschunterdrückung | vor Übernahme prüfen (BSD-artig) | Modell-Lizenz separat prüfen |
| obs-websocket 5.x | OBS-Steuerung (Protokoll) | GPL-2.0 (Plugin) | nur Netzwerkprotokoll, kein Linken |

Quellen: steinbergmedia.github.io/vst3_dev_portal (VST 3 License), Steinberg-Pressemitteilungen
vom 15.10. und 29.10.2025, github.com/microsoft/Windows-driver-samples (LICENSE).
