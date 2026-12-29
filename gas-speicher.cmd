@echo off
rem Speicher-Analyse der laufenden GAS-Oberflaeche (Objekttypen im verwalteten Speicher)
cd /d "%~dp0"
if not exist logs mkdir logs
set LOG=logs\gcdump.log
echo === GC-Dump %date% %time% === > %LOG%
where dotnet-gcdump >nul 2>&1 || dotnet tool install -g dotnet-gcdump >> %LOG% 2>&1
set PATH=%PATH%;%USERPROFILE%\.dotnet\tools
for /f "tokens=2 delims=," %%p in ('tasklist /fi "imagename eq GdlAudioStudio.exe" /fo csv /nh') do set PID=%%~p
echo PID=%PID% >> %LOG%
if "%PID%"=="" (echo GAS laeuft nicht >> %LOG% & goto :end)
del /q logs\gas.gcdump 2>nul
dotnet-gcdump collect -p %PID% -o logs\gas.gcdump >> %LOG% 2>&1
dotnet-gcdump report logs\gas.gcdump > logs\gcdump-report.txt 2>&1
echo DONE >> %LOG%
:end
