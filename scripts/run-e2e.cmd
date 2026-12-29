@echo off
rem Ende-zu-Ende: alles bauen, Host starten, Pipe pruefen, Oberflaeche im Engine-Modus starten.
rem Der Host gibt nur aus, was der Graph auf "Headphones" routet (Standard: kein Mikrofon).
cd /d "%~dp0.."
if not exist logs mkdir logs
taskkill /im GdlAudioStudio.exe >nul 2>&1
taskkill /im gdl-host.exe /f >nul 2>&1
timeout /t 1 /nobreak >nul
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Configuration Release > logs\e2e-build.log 2>&1
echo build exit %errorlevel% > logs\e2e.log
powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Configuration Release > logs\e2e-test.log 2>&1
echo test exit %errorlevel% >> logs\e2e.log
start "GDL Host" /min cmd /c "build\windows-msvc-release\src\host\gdl-host.exe > logs\host.log 2>&1"
timeout /t 3 /nobreak >nul
build\windows-msvc-release\src\engine\gdl-engine-cli.exe hoststatus > logs\hoststatus.log 2>&1
echo hoststatus exit %errorlevel% >> logs\e2e.log
start "" "src\desktop\GdlStudio.App\bin\x64\Release\net10.0-windows10.0.22621.0\GdlAudioStudio.exe"
echo FERTIG %date% %time% >> logs\e2e.log
