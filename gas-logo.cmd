@echo off
rem Neues GAS-Logo fuer alle Verknuepfungen setzen (Desktop, Startmenue, Taskleiste) - ohne Adminrechte
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\gas-icon-fix.ps1"
timeout /t 8 >nul
