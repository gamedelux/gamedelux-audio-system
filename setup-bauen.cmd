@echo off
rem Baut das Setup (App, Host, Treiber) und kopiert es in die Test-VM.
cd /d "%~dp0"
if not exist logs mkdir logs
echo [1/3] Treiber bauen ...
call scripts\build-driver.cmd > logs\setup-treiber.log 2>&1
findstr /c:"error C" logs\driver-errors.log >nul && (echo TREIBER-BUILD FEHLGESCHLAGEN - siehe logs\driver-errors.log & pause & exit /b 1)
echo [2/3] Setup bauen (dauert einige Minuten) ...
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-installer.ps1
if errorlevel 1 (echo SETUP-BUILD FEHLGESCHLAGEN - siehe logs\installer.log & pause & exit /b 1)
echo [3/3] In die VM kopieren (Windows fragt nach Admin-Rechten) ...
call scripts\push-driver-vm.cmd
