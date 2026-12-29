@echo off
rem Schaltet Hyper-V ein (ohne Neustart). Fragt per UAC nach Administratorrechten.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0"
echo === Hyper-V einschalten === > logs\hyperv-enable.log
dism /online /enable-feature /featurename:Microsoft-Hyper-V-All /all /norestart >> logs\hyperv-enable.log 2>&1
echo EXIT=%ERRORLEVEL% >> logs\hyperv-enable.log
echo (3010 = erfolgreich, Neustart erforderlich) >> logs\hyperv-enable.log
echo DONE >> logs\hyperv-enable.log
