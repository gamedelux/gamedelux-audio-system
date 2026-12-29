@echo off
rem Windows-Audio fuer GAS einstellen (Standardgeraete) und Abhoeren pruefen
cd /d "%~dp0"
if not exist logs mkdir logs
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\audio-fix.ps1"
timeout /t 6 >nul
