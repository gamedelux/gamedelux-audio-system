@echo off
cd /d "%~dp0"
echo === edition === > logs\hyperv.log
powershell -NoProfile -Command "(Get-CimInstance Win32_OperatingSystem) | Select-Object Caption,Version,BuildNumber | Format-List" >> logs\hyperv.log 2>&1
echo === cpu/virtualisierung === >> logs\hyperv.log
powershell -NoProfile -Command "Get-CimInstance Win32_Processor | Select-Object Name,VirtualizationFirmwareEnabled,SecondLevelAddressTranslationExtensions | Format-List" >> logs\hyperv.log 2>&1
powershell -NoProfile -Command "Get-CimInstance Win32_ComputerSystem | Select-Object HypervisorPresent,TotalPhysicalMemory | Format-List" >> logs\hyperv.log 2>&1
echo === speicher === >> logs\hyperv.log
powershell -NoProfile -Command "Get-PSDrive -PSProvider FileSystem | Select-Object Name,@{n='FreiGB';e={[math]::Round($_.Free/1GB)}} | Format-Table -AutoSize" >> logs\hyperv.log 2>&1
echo === hyper-v feature (ohne admin evtl. nicht lesbar) === >> logs\hyperv.log
dism /online /get-featureinfo /featurename:Microsoft-Hyper-V-All >> logs\hyperv.log 2>&1
echo DONE >> logs\hyperv.log
