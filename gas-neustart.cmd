@echo off
rem Beendet alle GAS-Fenster (auch eine zusaetzlich laufende Entwickler-Version) und startet nur die installierte Version.
cd /d "%~dp0"
if not exist logs mkdir logs
echo %DATE% %TIME% > logs\gas-neustart.log
powershell -NoProfile -Command "try { [Threading.EventWaitHandle]::OpenExisting('Local\GdlAudioStudio.Exit').Set() | Out-Null } catch { }"
timeout /t 8 /nobreak >nul
taskkill /im GdlAudioStudio.exe /f >> logs\gas-neustart.log 2>&1
taskkill /im gdl-host.exe /f >> logs\gas-neustart.log 2>&1
timeout /t 2 /nobreak >nul
set "GASEXE=%ProgramFiles%\GDL Audio Studio\GdlAudioStudio.exe"
if not exist "%GASEXE%" set "GASEXE=%ProgramFiles%\GameDeLux Audio System\GdlAudioStudio.exe"
echo APP=%GASEXE% >> logs\gas-neustart.log
start "" "%GASEXE%"
echo DONE >> logs\gas-neustart.log
