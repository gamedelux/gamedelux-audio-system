@echo off
rem Bringt die aktuelle Version auf diesen PC: Setup bauen und als Update installieren (nur Mischpult,
rem GAS-OBS-Plugin, keine Treiber - VB-CABLE nur im sichtbaren Setup). Windows fragt nach Admin-Rechten.
cd /d "%~dp0"
if not exist logs mkdir logs
echo === Setup bauen === > logs\update-pc.log
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -NoRestart >> logs\update-pc.log 2>&1
if errorlevel 1 (echo SETUP_FAIL >> logs\update-pc.log & exit /b 1)
echo SETUP_OK >> logs\update-pc.log
echo === Installieren === >> logs\update-pc.log
rem GAS und Audio-Host beenden, sonst kann das Setup gdl-host.exe nicht ersetzen (Zugriff verweigert)
powershell -NoProfile -Command "try { [Threading.EventWaitHandle]::OpenExisting('Local\GdlAudioStudio.Exit').Set() | Out-Null } catch {}"
timeout /t 8 /nobreak > nul
taskkill /im GdlAudioStudio.exe /f > nul 2>&1
taskkill /im gdl-host.exe /f > nul 2>&1
timeout /t 2 /nobreak > nul
start "" /wait "%~dp0artifacts\GameDeLux-Audio-System-Setup.exe" /SILENT /NORESTART /SUPPRESSMSGBOXES /COMPONENTS="app,obsplugin" /LOG="%~dp0logs\setup-install.log"
echo INSTALL_EXIT=%ERRORLEVEL% >> logs\update-pc.log
rem Gleiche AppId wie frueher: das Update landet im bisherigen Ordner (auch "GDL Audio Studio").
set "GASEXE=%ProgramFiles%\GDL Audio Studio\GdlAudioStudio.exe"
if not exist "%GASEXE%" set "GASEXE=%ProgramFiles%\GameDeLux Audio System\GdlAudioStudio.exe"
echo APP=%GASEXE% >> logs\update-pc.log
if exist "%GASEXE%" start "" "%GASEXE%"
echo DONE >> logs\update-pc.log
