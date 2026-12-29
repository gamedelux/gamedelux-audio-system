# ADR 0007 – Virtueller Audiotreiber auf Basis von SysVAD

Status: vorgeschlagen (Spike ausstehend) · Datum: 2026-12-14

## Kontext
Eigene virtuelle Wiedergabe- und Aufnahmegeräte (GDL Game, GDL Stream …) ohne VB-Cable oder
Voicemeeter erfordern einen Kernel-Audiotreiber (PortCls/WaveRT). Ohne gültige Signatur lädt
Windows 11 mit Secure Boot keinen Treiber.

## Entscheidung
* Basis: Microsoft SysVAD aus `microsoft/Windows-driver-samples` (Lizenz MS-PL; Lizenzhinweise
  in `LICENSES/` übernehmen).
* Treiber transportiert nur PCM zwischen Render-Endpunkt (Apps spielen hinein) und
  User-Mode-Engine bzw. von der Engine zum Capture-Endpunkt (OBS/Discord nehmen auf).
  Schnittstelle: geteilter Ringpuffer + IOCTL mit Größenprüfung, Zugriff nur für den Host.
* Bei Engine-Ausfall liefert der Treiber Stille, blockiert nie.
* Entwicklung und Tests **ausschließlich in einer Hyper-V-VM mit Snapshot**; Testsignierung
  nur dort. Auf dem Haupt-PC keine Testsignierung, kein Abschalten von Secure Boot.
* Auslieferung nur mit Microsoft-Signatur (Attestation Signing über das Hardware-Dashboard im
  Partner Center) – Release-Gate. Die aktuellen Konto- und Zertifikatsvoraussetzungen werden
  vor dem Spike auf learn.microsoft.com/windows-hardware/drivers/dashboard/ geprüft und hier
  mit Datum eingetragen.

## Spike-Ziele
1. Ein Render-/Capture-Paar, PCM-Roundtrip mit Testsignal nachgewiesen (Bit-genau bei 48 kHz).
2. Mehrere Endpunkte, stabile Geräte-IDs, Friendly Names.
3. PnP, Sleep/Wake, Deinstallation, Driver Verifier – alles in der VM.

## Risiken
Signaturkosten/-dauer (Partner-Center-Konto, Zertifikat), Kernel-Stabilität,
Kompatibilität mit Anti-Cheat-Software in Spielen (zu prüfen).
