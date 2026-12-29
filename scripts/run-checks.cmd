@echo off
rem Fuehrt Umgebungspruefung, Build, Tests und passive Geraeteabfragen aus.
rem Alle Ausgaben landen in logs\. Es wird kein Ton abgespielt und nichts installiert.
cd /d "%~dp0.."
if not exist logs mkdir logs
echo START %date% %time% > logs\run.log

powershell -NoProfile -ExecutionPolicy Bypass -File bootstrap.ps1 > logs\bootstrap.log 2>&1
echo bootstrap exit %errorlevel% >> logs\run.log

powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Configuration Release > logs\build.log 2>&1
echo build exit %errorlevel% >> logs\run.log

powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Configuration Release > logs\test.log 2>&1
echo test exit %errorlevel% >> logs\run.log

set CLI=build\windows-msvc-release\src\engine\gdl-engine-cli.exe
if exist %CLI% (
  %CLI% devices --all > logs\devices.log 2>&1
  echo devices exit %errorlevel% >> logs\run.log
  %CLI% sessions > logs\sessions.log 2>&1
  echo sessions exit %errorlevel% >> logs\run.log
) else (
  echo CLI nicht gebaut >> logs\run.log
)
echo FERTIG %date% %time% >> logs\run.log
