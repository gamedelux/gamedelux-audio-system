# Treiber-Testumgebung (nur VM)

Grundsatz: **Kein experimenteller Treiber auf dem Haupt-PC.** Keine Testsignierung,
kein Abschalten von Secure Boot oder der Treibersignaturprüfung auf dem Host.

## Einrichtung (Hyper-V)
1. Windows 11 Pro/Enterprise: Hyper-V aktivieren (Neustart des Hosts nötig – bewusst entscheiden).
2. VM Generation 2 mit Windows 11, 4 vCPU, 8 GB RAM, Netzwerk für Remote-Debugging.
3. In der VM: Visual Studio, Windows SDK und passendes WDK gleicher Version installieren.
4. **Snapshot „sauber“** anlegen, bevor irgendetwas am Treiber passiert.
5. Nur in der VM: Secure Boot der VM deaktivieren und `bcdedit /set testsigning on`.
6. Kernel-Debugging per KDNET vom Host aus; Driver Verifier nur in der VM.

## Ablauf je Treiberstand
1. Snapshot zurücksetzen → Treiber installieren (`pnputil /add-driver gdlvad.inf /install`).
2. PCM-Roundtrip-Test: Testsignal auf „GDL Test Render“, Aufnahme von „GDL Test Capture“,
   Vergleich Sample-genau.
3. Sleep/Wake, Gerät deaktivieren/aktivieren, Deinstallation (`pnputil /delete-driver … /uninstall`).
4. Ergebnisse in STATUS.md mit Datum, WDK-Version und VM-Build eintragen.

## Stand auf dem Ziel-PC (2026-12-15)
- Windows 11 Pro 26200, i7-6700K, Virtualisierung im BIOS aktiv, 32 GB RAM.
- Hyper-V per DISM eingeschaltet (Exitcode 3010), Neustart erfolgt.
- C: hat nur ~8 GB frei → VM liegt auf **E:\GDL-VM** (`scripts/create-driver-vm.cmd`).
- Windows-11-ISO muss vom Nutzer offiziell geladen und als `E:\GDL-VM\Win11.iso` abgelegt werden.

## Signatur für den Haupt-PC (später)
Seit April 2026 vertraut Windows 11 kreuzsignierten Kernel-Treibern nicht mehr; nötig ist die
Microsoft-Signatur über das Partner Center (Attestation Signing). Dafür ist ein EV-Code-Signing-
Zertifikat Pflicht. SSL.com bietet ein „Sole Proprietor EV“ für Privatpersonen ohne eingetragene
Firma an (Identitätsprüfung der Person, Schlüssel auf Hardware-Token oder Cloud-HSM). Ob das
Partner Center ein solches Personen-Zertifikat für das Hardware-Programm annimmt, ist vor dem
Kauf zu klären.

## Stand der VM
- VM „GDL-Treiber-Test“ angelegt (`scripts/create-driver-vm.cmd`): Generation 2, 4 vCPU, 8 GB RAM
  (dynamisch 4–12 GB), 80 GB VHDX, vTPM, `Default Switch`, alles unter `E:\GDL-VM`.
- Windows 11 Pro in der VM installiert (vom Nutzer, nicht aktiviert).
- Sicherungspunkt **„sauber“** am 2026-12-15 12:32 angelegt (`scripts/checkpoint-driver-vm.cmd`).
- Zugang aus dem Host per PowerShell Direct: Anmeldedaten gibt der Nutzer selbst in das
  Windows-Anmeldefenster ein; sie werden weder im Repo noch in Skripten gespeichert.

Status: Treiber-Spike nicht begonnen.
