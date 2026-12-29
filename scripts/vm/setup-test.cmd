@echo off
rem Laeuft IN der Test-VM: prueft das Setup wie beim Nutzer (still, ohne Klicks).
rem 1) Entwickler-Treiber entfernen  2) Setup "Vollstaendig" still installieren
rem 3) Geraete + Kabel pruefen       4) GDL starten (ohne Adminrechte) und Host pruefen
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
  exit /b
)
cd /d "%~dp0"
title GameDeLux Audio System - Setup-Test in der VM
set OUT=C:\GDL\setup-ergebnis.txt
set APPDIR=%ProgramFiles%\GameDeLux Audio System
echo === Setup-Test %date% %time% === > "%OUT%"

echo [1/4] Entwickler-Treiber entfernen ...
echo --- Entwickler-Treiber entfernen --- >> "%OUT%"
taskkill /f /im GdlAudioStudio.exe >nul 2>&1
taskkill /f /im gdl-host.exe >nul 2>&1
C:\GDL\gdl-devsetup.exe remove >> "%OUT%" 2>&1

echo [2/4] Setup wird still installiert (Vollstaendig) ...
echo --- Setup --- >> "%OUT%"
C:\GDL\GameDeLux-Audio-System-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TYPE=full /TASKS="desktopicon" /LOG="C:\GDL\setup.log"
set SETUPRC=%errorlevel%
echo Setup-Exitcode: %SETUPRC% >> "%OUT%"
rem Updates landen im bisherigen Ordner (gleiche AppId) - echten Pfad aus der Registry lesen
set "UNKEY=HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F0C2D1E-6B5E-4C1A-9F3D-2D7A8B4E5C10}_is1"
for /f "tokens=2,*" %%a in ('reg query "%UNKEY%" /v InstallLocation 2^>nul ^| find /i "InstallLocation"') do set "APPDIR=%%b"
if "%APPDIR:~-1%"=="\" set "APPDIR=%APPDIR:~0,-1%"
echo Installationsordner: %APPDIR% >> "%OUT%"
for /f "tokens=2,*" %%a in ('reg query "%UNKEY%" /v DisplayVersion 2^>nul ^| find /i "DisplayVersion"') do echo Version: %%b >> "%OUT%"
if not exist "%APPDIR%\GdlAudioStudio.exe" (echo FEHLER: GdlAudioStudio.exe fehlt in %APPDIR% >> "%OUT%") else (echo OK: Programm installiert in %APPDIR% >> "%OUT%")
if exist "%APPDIR%\driver\gdlvad.sys" (echo OK: Treiberdateien installiert >> "%OUT%") else (echo FEHLER: Treiberdateien fehlen >> "%OUT%")
if exist "%PUBLIC%\Desktop\GameDeLux Audio System.lnk" (echo OK: Desktop-Verknuepfung >> "%OUT%") else (if exist "%USERPROFILE%\Desktop\GameDeLux Audio System.lnk" (echo OK: Desktop-Verknuepfung >> "%OUT%") else (echo HINWEIS: keine Desktop-Verknuepfung gefunden >> "%OUT%"))

echo [3/4] Geraete und Kabel pruefen ...
echo --- Treiberstatus --- >> "%OUT%"
"%APPDIR%\driver\gdl-devsetup.exe" status >> "%OUT%" 2>&1
timeout /t 5 /nobreak >nul
echo --- Kabeltest (installierte CLI) --- >> "%OUT%"
"%APPDIR%\gdl-engine-cli.exe" cabletest >> "%OUT%" 2>&1
echo Kabeltest-Exitcode: %errorlevel% >> "%OUT%"

echo [4/4] GameDeLux Audio System starten (normaler Benutzer) ...
echo --- Start --- >> "%OUT%"
explorer.exe "%APPDIR%\GdlAudioStudio.exe"
timeout /t 20 /nobreak >nul
tasklist /fi "imagename eq GdlAudioStudio.exe" | findstr /i GdlAudioStudio >nul && (echo OK: Oberflaeche laeuft >> "%OUT%") || (echo FEHLER: Oberflaeche laeuft nicht >> "%OUT%")
tasklist /fi "imagename eq gdl-host.exe" | findstr /i gdl-host >nul && (echo OK: Audio-Host laeuft >> "%OUT%") || (echo FEHLER: Audio-Host laeuft nicht >> "%OUT%")
echo --- host.log --- >> "%OUT%"
powershell -NoProfile -Command "Get-Content -Tail 25 \"$env:LOCALAPPDATA\GDL Audio Studio\host.log\"" >> "%OUT%" 2>&1
echo --- app.log (Ende) --- >> "%OUT%"
powershell -NoProfile -Command "Get-Content -Tail 15 \"$env:LOCALAPPDATA\GDL Audio Studio\app.log\"" >> "%OUT%" 2>&1

cls
type "%OUT%"
echo.
echo Fertig. Ergebnis steht auch in %OUT%
pause
