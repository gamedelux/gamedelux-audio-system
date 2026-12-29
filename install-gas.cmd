@echo off
rem Installiert das zuletzt gebaute Setup (artifacts) als Update - ohne neu zu bauen. Windows fragt nach Admin-Rechten.
cd /d "%~dp0"
if not exist logs mkdir logs
echo === Installieren %date% %time% === > logs\install-gas.log
rem GAS und Audio-Host beenden, sonst kann das Setup gdl-host.exe nicht ersetzen (Zugriff verweigert)
powershell -NoProfile -Command "try { [Threading.EventWaitHandle]::OpenExisting('Local\GdlAudioStudio.Exit').Set() | Out-Null } catch {}"
timeout /t 8 /nobreak > nul
taskkill /im GdlAudioStudio.exe /f > nul 2>&1
taskkill /im gdl-host.exe /f > nul 2>&1
timeout /t 2 /nobreak > nul
start "" /wait "%~dp0artifacts\GameDeLux-Audio-System-Setup.exe" /SILENT /NORESTART /SUPPRESSMSGBOXES /COMPONENTS="app,obsplugin" /LOG="%~dp0logs\setup-install.log"
echo INSTALL_EXIT=%ERRORLEVEL% >> logs\install-gas.log
set "GASEXE=%ProgramFiles%\GDL Audio Studio\GdlAudioStudio.exe"
if not exist "%GASEXE%" set "GASEXE=%ProgramFiles%\GameDeLux Audio System\GdlAudioStudio.exe"
if exist "%GASEXE%" start "" "%GASEXE%"
echo DONE >> logs\install-gas.log
