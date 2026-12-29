@echo off
rem Startet die Treiber-Test-VM (falls aus) und öffnet ihr Fenster (Hyper-V braucht dafür Administratorrechte).
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
powershell -NoProfile -Command "if ((Get-VM -Name 'GDL-Treiber-Test').State -ne 'Running') { Start-VM -Name 'GDL-Treiber-Test' }"
start "" "%SystemRoot%\System32\vmconnect.exe" localhost "GDL-Treiber-Test"
