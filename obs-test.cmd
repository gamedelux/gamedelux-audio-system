@echo off
rem Prueft das GAS-OBS-Plugin unter Windows (Attrappe von obs.dll, echter Host-Schreiber, 1 kHz Sinus).
rem Laeuft neben einem laufenden GAS (eigener Testausgang). Ergebnis: logs\obs-test.log
cd /d "%~dp0"
if not exist logs mkdir logs
"%~dp0build\windows-msvc-release\tests\obs\gas_obs_plugin_test.exe" > logs\obs-test.log 2>&1
echo EXIT=%ERRORLEVEL% >> logs\obs-test.log
