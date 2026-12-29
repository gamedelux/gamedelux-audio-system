@echo off
cd /d "%~dp0"
if not exist logs mkdir logs
taskkill /im GdlAudioStudio.exe /f >nul 2>&1
taskkill /im gdl-host.exe /f >nul 2>&1
echo === build === > logs\e2e2.log
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Configuration Release >> logs\e2e2.log 2>&1
echo BUILD_EXIT=%ERRORLEVEL% >> logs\e2e2.log
echo === test === >> logs\e2e2.log
powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Configuration Release >> logs\e2e2.log 2>&1
echo TEST_EXIT=%ERRORLEVEL% >> logs\e2e2.log
set APPEXE=%~dp0src\desktop\GdlStudio.App\bin\x64\Release\net10.0-windows10.0.22621.0\GdlAudioStudio.exe
echo APP=%APPEXE% >> logs\e2e2.log
start "" "%APPEXE%"
timeout /t 8 /nobreak >nul
build\windows-msvc-release\src\engine\gdl-engine-cli.exe hoststatus >> logs\e2e2.log 2>&1
echo HOSTSTATUS_EXIT=%ERRORLEVEL% >> logs\e2e2.log
echo DONE >> logs\e2e2.log
