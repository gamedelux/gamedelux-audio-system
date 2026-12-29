@echo off
rem Baut die WinUI-App neu und startet sie (Demo-Modus, keine Audioausgabe).
cd /d "%~dp0.."
if not exist logs mkdir logs
set DOTNET_CLI_TELEMETRY_OPTOUT=1
taskkill /im GdlAudioStudio.exe >nul 2>&1
timeout /t 2 /nobreak >nul
dotnet build src\desktop\GdlStudio.App\GdlStudio.App.csproj -c Release -p:Platform=x64 > logs\app-build2.log 2>&1
echo app-build exit %errorlevel% > logs\run3.log
for /r "src\desktop\GdlStudio.App\bin\x64\Release" %%f in (GdlAudioStudio.exe) do if exist "%%f" (
  echo start %%f >> logs\run3.log
  start "" "%%f"
  goto :done
)
echo EXE nicht gefunden >> logs\run3.log
:done
