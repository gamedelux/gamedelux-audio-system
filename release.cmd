@echo off
rem Veroeffentlicht ein Update fuer den eingebauten Updater:
rem   1. Update-Schluessel sicherstellen (beim ersten Mal anlegen; bleibt im Windows-Schluesselspeicher dieses PCs)
rem   2. Setup bauen (der oeffentliche Schluessel steckt danach in der App)
rem   3. Setup signieren und mit gas-update.json in den Update-Ordner legen
rem Aufruf: release [Zielordner] ["Was ist neu"]   Standard-Ziel: %%USERPROFILE%%\OneDrive\GAS-Updates
rem Das Ziel merkt sich %%LOCALAPPDATA%%\GAS-Release\ziel.txt.
cd /d "%~dp0"
if not exist logs mkdir logs
set "TARGET=%~1"
set "NOTES=%~2"
if not exist "%LOCALAPPDATA%\GAS-Release" mkdir "%LOCALAPPDATA%\GAS-Release"
if "%TARGET%"=="" if exist "%LOCALAPPDATA%\GAS-Release\ziel.txt" set /p TARGET=<"%LOCALAPPDATA%\GAS-Release\ziel.txt"
if "%TARGET%"=="" set "TARGET=%USERPROFILE%\OneDrive\GAS-Updates"
> "%LOCALAPPDATA%\GAS-Release\ziel.txt" echo %TARGET%
set "BASE=%LOCALAPPDATA%\GDL-Build"
if exist E:\ set "BASE=E:\GDL-Build"
echo === Update veroeffentlichen nach %TARGET% === > logs\release.log
echo [1/3] Update-Schluessel ...
dotnet run --project tools\gas-release -c Release -- keygen --pub src\desktop\GdlStudio.Core\Update\update-key.pub >> logs\release.log 2>&1
if errorlevel 1 goto fail
echo [2/3] Setup bauen (dauert einige Minuten) ...
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -NoRestart >> logs\release.log 2>&1
if errorlevel 1 goto fail
echo [3/3] Signieren und veroeffentlichen ...
dotnet run --project tools\gas-release -c Release -- publish --setup artifacts\GameDeLux-Audio-System-Setup.exe --app "%BASE%\installer-stage\app\GdlAudioStudio.exe" --target "%TARGET%" --notes "%NOTES%" >> logs\release.log 2>&1
if errorlevel 1 goto fail
echo RELEASE_OK >> logs\release.log
echo Fertig: Update liegt in %TARGET%
exit /b 0
:fail
echo RELEASE_FAIL >> logs\release.log
echo FEHLGESCHLAGEN - siehe logs\release.log
pause
exit /b 1
