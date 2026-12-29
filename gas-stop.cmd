@echo off
rem GAS sauber beenden (auch aus dem Infobereich), Sitzung wird gespeichert. Notfalls nach 8 s erzwingen.
if not exist "%~dp0logs" mkdir "%~dp0logs"
powershell -NoProfile -Command "try { [Threading.EventWaitHandle]::OpenExisting('Local\GdlAudioStudio.Exit').Set() | Out-Null; 'EXIT_SIGNAL' } catch { 'KEIN_SIGNAL' }" > "%~dp0logs\gas-stop.log" 2>&1
timeout /t 8 /nobreak > nul
taskkill /im GdlAudioStudio.exe /f >> "%~dp0logs\gas-stop.log" 2>&1
tasklist /fi "imagename eq GdlAudioStudio.exe" >> "%~dp0logs\gas-stop.log" 2>&1
tasklist /fi "imagename eq gdl-host.exe" >> "%~dp0logs\gas-stop.log" 2>&1
echo DONE >> "%~dp0logs\gas-stop.log"
