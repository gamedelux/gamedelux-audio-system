@echo off
rem Baut die Oberfläche (falls nötig nicht neu) und legt Testaufnahmen in logs\ui ab.
cd /d "%~dp0"
if not exist logs mkdir logs
taskkill /im GdlAudioStudio.exe /f >nul 2>&1
if exist logs\ui rmdir /s /q logs\ui
echo === build === > logs\ui-aufnahme.log
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Configuration Release >> logs\ui-aufnahme.log 2>&1
echo BUILD_EXIT=%ERRORLEVEL% >> logs\ui-aufnahme.log
set GAS_SNAPSHOT_DIR=%~dp0logs\ui
set APPEXE=%~dp0src\desktop\GdlStudio.App\bin\x64\Release\net10.0-windows10.0.22621.0\GdlAudioStudio.exe
start "" /wait "%APPEXE%"
echo APP_EXIT=%ERRORLEVEL% >> logs\ui-aufnahme.log
set GAS_SNAPSHOT_DIR=
start "" "%APPEXE%"
echo DONE >> logs\ui-aufnahme.log
