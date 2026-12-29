# Erste Tests auf dem Windows-PC

Alles hier ist **ohne Treiberinstallation** und ohne Änderungen an Windows-Einstellungen
möglich. `gdl-engine-cli` ändert keine Standardgeräte.

## 1. Umgebung und Build
```powershell
.\bootstrap.ps1          # prüft VS, SDK, CMake, Ninja, .NET 10 – installiert nichts
.\build.ps1 -Configuration Release
.\test.ps1  -Configuration Release
```
Fehler bitte vollständig kopieren und mir geben, insbesondere vom ersten WinUI-Build.

## 2. Geräte und Apps
```powershell
$cli = ".\build\windows-msvc-release\src\engine\gdl-engine-cli.exe"
& $cli devices            # aktive Wiedergabe- und Aufnahmegeräte mit IDs
& $cli devices --all      # inkl. deaktivierter/abgesteckter
& $cli sessions           # Apps mit Audio-Session (PID, Pfad)
& $cli watch --seconds 30 # währenddessen USB-Headset ab-/anstecken
```

## 3. Ausgabe über den Engine-Graph (Testton)
Lautstärke vorher niedrig stellen. Standard: 1 kHz bei -20 dBFS, 5 s.
```powershell
& $cli tone
& $cli tone --out "<Geräte-ID aus devices>" --freq 440 --level -24 --seconds 3
```
Erwartung: Ton hörbar, Master-Meter ≈ -20 dBFS Peak / -23 dBFS RMS, `Glitches 0`.

## 4. Aufnahme durch die Engine (Loopback) und Prüfung mit ffprobe
Musik oder ein Video abspielen, dann:
```powershell
& $cli record --loopback --file loopback.wav --seconds 5
ffprobe -hide_banner loopback.wav
```
Erwartung: `pcm_f32le, 48000 Hz, stereo`, Dauer ≈ 5 s, Meter zeigen Pegel.

## 5. Mikrofon → Kanal → Master → Kopfhörer
**Nur mit Kopfhörern** (sonst Rückkopplung).
```powershell
& $cli passthrough --in "<Mikrofon-ID>" --out "<Kopfhörer-ID>" --seconds 15 --gain -6
```
Notieren: Puffergrößen, Stream-Latenz, Underruns, Drift-Korrekturen, max. Callback-Zeit.

## 6. Oberfläche
`build\…\GdlAudioStudio.exe` bzw. aus Visual Studio starten (Projekt `GdlStudio.App`, x64).
Erwartung: orangefarbenes Demo-Banner, Kanalzüge, Master-Sektion rechts, Fat Channel/Matrix
unten, Theme-Wechsel oben rechts. Bitte prüfen: 1920×1080, 2560×1440, 4K, Skalierung 125/150/200 %.
