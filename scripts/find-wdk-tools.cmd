@echo off
cd /d "%~dp0.."
echo === stampinf === > logs\wdk-tools.log
dir /s /b "E:\GDL-Build\packages\stampinf.exe" >> logs\wdk-tools.log 2>&1
echo === bin-Ordner === >> logs\wdk-tools.log
dir /b "E:\GDL-Build\packages\Microsoft.Windows.WDK.x64.10.0.28000.3231\c\bin" >> logs\wdk-tools.log 2>&1
dir /b "E:\GDL-Build\packages\Microsoft.Windows.WDK.x64.10.0.28000.3231\c\bin\10.0.28000.0" >> logs\wdk-tools.log 2>&1
echo === WDK-Paket Wurzel === >> logs\wdk-tools.log
dir /b "E:\GDL-Build\packages\Microsoft.Windows.WDK.x64.10.0.28000.3231" >> logs\wdk-tools.log 2>&1
findstr /n /i "stampinf" "E:\GDL-Build\packages\Microsoft.Windows.WDK.x64.10.0.28000.3231\c\build\10.0.28000.0\WindowsDriver.common.targets" >> logs\wdk-tools.log 2>&1
findstr /s /n /i "StampInfPath WDKBinRoot WindowsSdkBinPath" "E:\GDL-Build\packages\Microsoft.Windows.WDK.x64.10.0.28000.3231\build\native\*.props" >> logs\wdk-tools.log 2>&1
echo DONE >> logs\wdk-tools.log
