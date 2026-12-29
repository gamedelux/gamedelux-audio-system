@echo off
rem Passiver Audiotest: nimmt 5 s vom Standard-Wiedergabegeraet (Loopback) durch die Engine auf.
rem Es wird nichts abgespielt und keine Einstellung geaendert.
cd /d "%~dp0.."
if not exist logs mkdir logs
set CLI=build\windows-msvc-release\src\engine\gdl-engine-cli.exe
%CLI% record --loopback --file logs\loopback.wav --seconds 5 > logs\record.log 2>&1
echo record exit %errorlevel% >> logs\record.log
