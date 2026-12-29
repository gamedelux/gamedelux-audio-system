@echo off
rem Läuft IN der Test-VM. Erster Start: Testmodus an + Neustart. Zweiter Start: Treiber installieren.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0"
title GameDeLux Audio System - Treiber-Test in der VM
bcdedit /enum {current} | findstr /i "testsigning" | findstr /i "Yes Ja" >nul
if errorlevel 1 (
  echo.
  echo Schritt 1 von 2: Testmodus fuer Treiber wird in DIESER VM eingeschaltet ...
  bcdedit /set testsigning on
  echo.
  echo Die VM startet in 20 Sekunden neu.
  echo Danach diese Datei C:\GDL\install-gdlvad.cmd NOCHMAL doppelklicken.
  shutdown /r /t 20
  pause
  exit /b
)
echo.
echo Schritt 2 von 2: Treiber wird installiert ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Import-Certificate -FilePath 'C:\GDL\package.cer' -CertStoreLocation Cert:\LocalMachine\Root | Out-Null; Import-Certificate -FilePath 'C:\GDL\package.cer' -CertStoreLocation Cert:\LocalMachine\TrustedPublisher | Out-Null"
rem Mit dem eigenen Einrichtungsprogramm (wie spaeter im Installer): altes Geraet + Paket weg, neu installieren.
echo --- gdl-devsetup remove --- > C:\GDL\ergebnis.txt
C:\GDL\gdl-devsetup.exe remove >> C:\GDL\ergebnis.txt 2>&1
echo Exitcode: %errorlevel% >> C:\GDL\ergebnis.txt
echo --- gdl-devsetup install --- >> C:\GDL\ergebnis.txt
C:\GDL\gdl-devsetup.exe install "C:\GDL\gdlvad\gdlvad.inf" >> C:\GDL\ergebnis.txt 2>&1
echo Exitcode: %errorlevel% >> C:\GDL\ergebnis.txt
echo --- gdl-devsetup status --- >> C:\GDL\ergebnis.txt
C:\GDL\gdl-devsetup.exe status >> C:\GDL\ergebnis.txt 2>&1
timeout /t 8 /nobreak >nul
powershell -NoProfile -Command "'--- Geraet ---'; Get-PnpDevice -PresentOnly | Where-Object { $_.HardwareID -contains 'ROOT\GdlVirtualAudio' } | Format-Table Status,Class,FriendlyName -AutoSize | Out-String -Width 200; '--- Audiogeraete ---'; Get-PnpDevice -Class AudioEndpoint -PresentOnly | Sort-Object FriendlyName | Format-Table Status,FriendlyName -AutoSize | Out-String -Width 200" >> C:\GDL\ergebnis.txt 2>&1
echo --- Kabeltest (Einspeisung -^> Aufnahmegeraet) --- >> C:\GDL\ergebnis.txt
C:\GDL\gdl-engine-cli.exe cabletest >> C:\GDL\ergebnis.txt 2>&1
type C:\GDL\ergebnis.txt
echo.
echo Fertig. Ergebnis steht auch in C:\GDL\ergebnis.txt
pause
