@echo off
rem VB-CABLE (kostenlos, signiert von VB-Audio) aus dem Download-Ordner pruefen und installieren.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\vbcable-install.ps1
