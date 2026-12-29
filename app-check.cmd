@echo off
rem Prueft nur, ob die Oberflaeche kompiliert (kein Setup, keine Installation, keine Admin-Rechte).
cd /d "%~dp0"
if not exist logs mkdir logs
echo App wird gebaut ...
dotnet build src\desktop\GdlStudio.App\GdlStudio.App.csproj -c Release -r win-x64 -p:Platform=x64 > logs\app-check.log 2>&1
if errorlevel 1 (echo APP_CHECK_FAIL>> logs\app-check.log) else (echo APP_CHECK_OK>> logs\app-check.log)
