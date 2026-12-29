@echo off
cd /d "%~dp0.."
echo === devcon/devgen/pnputil === > logs\wdk-tools2.log
dir /s /b "E:\GDL-Build\packages\devcon.exe" "E:\GDL-Build\packages\devgen.exe" >> logs\wdk-tools2.log 2>&1
dir /s /b "C:\Program Files (x86)\Windows Kits\10\Tools\devcon.exe" >> logs\wdk-tools2.log 2>&1
pnputil /? | findstr /i "add-device remove-device" >> logs\wdk-tools2.log 2>&1
echo === Zertifikat === >> logs\wdk-tools2.log
powershell -NoProfile -Command "Get-ChildItem Cert:\CurrentUser\PrivateCertStore | Format-List Subject,Thumbprint,NotAfter" >> logs\wdk-tools2.log 2>&1
dir /b "src\driver\gdlvad\x64\Release" >> logs\wdk-tools2.log 2>&1
echo DONE >> logs\wdk-tools2.log
