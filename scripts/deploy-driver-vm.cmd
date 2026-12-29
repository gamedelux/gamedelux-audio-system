@echo off
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0.."
if not exist logs mkdir logs
echo [%date% %time%] Start > logs\deploy-vm-start.log
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deploy-driver-vm.ps1" >> logs\deploy-vm-start.log 2>&1
echo [%date% %time%] Ende, Exitcode %errorlevel% >> logs\deploy-vm-start.log
