@echo off
rem Speicher-Schnappschuss der laufenden GAS-Oberflaeche (Lecksuche). Installiert dotnet-gcdump (Microsoft) fuer diesen Benutzer.
cd /d "%~dp0"
if not exist logs mkdir logs
echo === install === > logs\heap.log
dotnet tool update --global dotnet-gcdump >> logs\heap.log 2>&1
set GCD=%USERPROFILE%\.dotnet\tools\dotnet-gcdump.exe
echo === ps === >> logs\heap.log
"%GCD%" ps >> logs\heap.log 2>&1
for /f "tokens=1" %%p in ('tasklist /fi "imagename eq GdlAudioStudio.exe" /fo csv /nh') do set PIDRAW=%%~p
for /f "tokens=2 delims=," %%p in ('tasklist /fi "imagename eq GdlAudioStudio.exe" /fo csv /nh') do set PID=%%~p
echo PID=%PID% >> logs\heap.log
echo === collect === >> logs\heap.log
"%GCD%" collect -p %PID% -o logs\gas.gcdump >> logs\heap.log 2>&1
echo === report === >> logs\heap.log
"%GCD%" report logs\gas.gcdump > logs\heap-report.txt 2>&1
echo DONE >> logs\heap.log
