@echo off
rem Tests ohne Visual Studio: Desktop-Kern, WinUI-Build-Versuch, Compiler-Suche.
cd /d "%~dp0.."
if not exist logs mkdir logs
set DOTNET_CLI_TELEMETRY_OPTOUT=1
echo START %date% %time% > logs\run2.log

echo === Compiler und Visual Studio > logs\toolchain.log
where cl clang clang-cl g++ gcc ninja cmake >> logs\toolchain.log 2>&1
"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -all -prerelease -products * -format text >> logs\toolchain.log 2>&1
echo === dotnet >> logs\toolchain.log
dotnet --list-sdks >> logs\toolchain.log 2>&1
dotnet workload list >> logs\toolchain.log 2>&1

dotnet run --project tests\desktop\GdlStudio.Core.Tests -c Release > logs\desktop-tests.log 2>&1
echo desktop-tests exit %errorlevel% >> logs\run2.log

dotnet build src\desktop\GdlStudio.App\GdlStudio.App.csproj -c Release -p:Platform=x64 > logs\app-build.log 2>&1
echo app-build exit %errorlevel% >> logs\run2.log
echo FERTIG %date% %time% >> logs\run2.log
