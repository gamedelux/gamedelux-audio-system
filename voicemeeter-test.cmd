@echo off
rem Test: laeuft GAS ohne VoiceMeeter? Beendet VoiceMeeter 40 s lang und startet es danach wieder.
cd /d "%~dp0"
set LOG=logs\voicemeeter-test.log
echo === %date% %time% Start === > %LOG%
tasklist | findstr /i voicemeeter >> %LOG%
set VMEXE=
for %%P in (voicemeeter8x64.exe voicemeeter8.exe voicemeeterpro.exe voicemeeter.exe) do (
  tasklist /fi "imagename eq %%P" | find /i "%%P" >nul && if not defined VMEXE set VMEXE=%%P
)
echo laufend: %VMEXE% >> %LOG%
taskkill /im %VMEXE% >> %LOG% 2>&1
timeout /t 3 /nobreak >nul
taskkill /im %VMEXE% /f >> %LOG% 2>&1
echo === %time% VoiceMeeter beendet === >> %LOG%
tasklist | findstr /i voicemeeter >> %LOG%
timeout /t 15 /nobreak >nul
echo === %time% Hoststatus ohne VoiceMeeter === >> %LOG%
build\windows-msvc-release\src\engine\gdl-engine-cli.exe hoststatus >> %LOG% 2>&1
timeout /t 25 /nobreak >nul
echo === %time% VoiceMeeter wieder starten === >> %LOG%
start "" "C:\Program Files (x86)\VB\Voicemeeter\%VMEXE%"
timeout /t 8 /nobreak >nul
tasklist | findstr /i voicemeeter >> %LOG%
echo DONE >> %LOG%
