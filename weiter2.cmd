@echo off
rem Build + Tests + GDL neu starten, Programm-Zuweisungen pruefen, Treiber bauen und in die VM kopieren.
cd /d "%~dp0"
if not exist logs mkdir logs
echo [1/3] Build, Tests, GDL Studio neu starten ...
call run-e2e2.cmd
set CLI=build\windows-msvc-release\src\engine\gdl-engine-cli.exe
timeout /t 5 /nobreak >nul
echo === Zuweisungen === > logs\route.log
for %%a in (Spotify.exe Discord.exe chrome.exe) do (echo --- %%a --- >> logs\route.log & %CLI% approute --exe %%a >> logs\route.log 2>&1)
echo [2/3] Treiber bauen ...
call scripts\build-driver.cmd > logs\treiber-neu.log 2>&1
findstr /c:"error C" logs\driver-errors.log >nul && (echo TREIBER-BUILD FEHLGESCHLAGEN - siehe logs\driver-errors.log & pause & exit /b 1)
echo [3/3] Treiber in die VM kopieren (Windows fragt nach Admin-Rechten) ...
call scripts\push-driver-vm.cmd
