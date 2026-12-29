@echo off
rem Ein Doppelklick fuer alles: Build + Tests + GDL Studio neu starten, Spotify messen,
rem Treiber bauen und in die VM kopieren. Protokoll: logs\weiter.log
cd /d "%~dp0"
if not exist logs mkdir logs
echo [1/4] Build, Tests, GDL Studio neu starten ...
call run-e2e2.cmd
echo [2/4] Spotify messen (Spotify sollte gerade spielen) ...
set CLI=build\windows-msvc-release\src\engine\gdl-engine-cli.exe
echo === Sessions === > logs\spotify.log
%CLI% sessions >> logs\spotify.log 2>&1
echo === Programm-Abgriff Spotify === >> logs\spotify.log
%CLI% appmeter --exe Spotify.exe --seconds 5 >> logs\spotify.log 2>&1
echo === Geraete-Abgriff Voicemeeter AUX Input === >> logs\spotify.log
%CLI% appmeter --device "Voicemeeter AUX Input" --seconds 5 >> logs\spotify.log 2>&1
echo === Prozesse === >> logs\spotify.log
powershell -NoProfile -Command "Get-CimInstance Win32_Process -Filter \"Name='Spotify.exe'\" | ForEach-Object { '{0} {1} {2}' -f $_.ProcessId, $_.ParentProcessId, $_.CommandLine }" >> logs\spotify.log 2>&1
echo DONE >> logs\spotify.log
echo [3/4] Treiber bauen ...
call scripts\build-driver.cmd > logs\weiter-driver.log 2>&1
echo DRIVER_EXIT=%ERRORLEVEL% >> logs\weiter-driver.log
echo [4/4] Treiber in die VM kopieren (Windows fragt nach Admin-Rechten) ...
call scripts\push-driver-vm.cmd
echo Fertig.
