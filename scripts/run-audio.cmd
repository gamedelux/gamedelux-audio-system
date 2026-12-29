@echo off
rem Hoerbarer Test: Razer-Mikrofon -> Engine -> Standard-Wiedergabegeraet (8 s, -12 dB).
cd /d "%~dp0.."
if not exist logs mkdir logs
set CLI=build\windows-msvc-release\src\engine\gdl-engine-cli.exe
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Configuration Release -SkipApp > logs\audio-build.log 2>&1
%CLI% passthrough --in "{0.0.1.00000000}.{d2831422-e05f-41ca-9843-4d126cced4a4}" --seconds 8 --gain -12 > logs\passthrough.log 2>&1
echo passthrough exit %errorlevel% >> logs\passthrough.log
%CLI% passthrough --in "{0.0.1.00000000}.{d2831422-e05f-41ca-9843-4d126cced4a4}" --out "{0.0.0.00000000}.{eb10621a-351c-4d77-b322-8494430220f1}" --seconds 1 > logs\passthrough-exclusive.log 2>&1
