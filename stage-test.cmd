@echo off
rem Startet die veroeffentlichte Setup-Version (wie in der VM installiert) zum Vergleich.
taskkill /f /im GdlAudioStudio.exe >nul 2>&1
taskkill /f /im gdl-host.exe >nul 2>&1
start "" "E:\GDL-Build\installer-stage\app\GdlAudioStudio.exe"
