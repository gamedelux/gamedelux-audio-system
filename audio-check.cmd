@echo off
rem Audio-Diagnose: Geraete + welches Programm auf welchem Geraet spielt
cd /d "%~dp0"
if not exist logs mkdir logs
set CLI=%ProgramFiles%\GDL Audio Studio\gdl-engine-cli.exe
if not exist "%CLI%" set CLI=%ProgramFiles%\GameDeLux Audio System\gdl-engine-cli.exe
chcp 65001 >nul
(
echo === Audio-Check %date% %time% ===
echo --- Geraete ---
"%CLI%" devices
echo --- Programme / Sessions ---
"%CLI%" sessions
echo --- Standardgeraete ---
powershell -NoProfile -Command "Get-ItemProperty 'HKCU:\Software\Microsoft\Multimedia\Sound Mapper' -ErrorAction SilentlyContinue | Format-List"
echo DONE
) > logs\audio-check.log 2>&1
