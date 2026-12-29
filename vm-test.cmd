@echo off
rem Neueste Version (Setup + Treiber) in die Test-VM kopieren und das VM-Fenster oeffnen.
rem In der VM danach C:\GDL\setup-test.cmd doppelklicken. Fragt einmal nach Admin-Rechten.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0"
if not exist logs mkdir logs
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\push-driver-vm.ps1"
echo PUSH_EXIT=%errorlevel% > logs\vm-test.log
start "" "%SystemRoot%\System32\vmconnect.exe" localhost "GDL-Treiber-Test"
echo VMCONNECT_GESTARTET >> logs\vm-test.log
