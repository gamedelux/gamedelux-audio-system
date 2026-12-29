@echo off
rem Schaltet die Treiber-Test-VM hart aus (wenn sie auf normales Herunterfahren nicht reagiert).
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0.."
powershell -NoProfile -Command "Stop-VM -Name GDL-Treiber-Test -TurnOff -Force; Get-VM -Name GDL-Treiber-Test | Format-List Name,State" > logs\turnoff-vm.log 2>&1
