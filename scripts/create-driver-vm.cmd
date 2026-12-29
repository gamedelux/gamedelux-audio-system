@echo off
rem Legt die Treiber-Test-VM an. Fragt per UAC nach Administratorrechten.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0create-driver-vm.ps1"
