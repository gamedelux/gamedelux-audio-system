@echo off
rem Testet die neueste GAS-Version in der Test-VM (vom Haupt-PC aus). Fragt nach Admin-Rechten und nach der VM-Anmeldung.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0"
if not exist logs mkdir logs
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\vm-run-test.ps1"
echo.
pause
