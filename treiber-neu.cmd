@echo off
rem Treiber neu bauen und in die VM kopieren (danach in der VM C:\GDL\install-gdlvad.cmd).
cd /d "%~dp0"
if not exist logs mkdir logs
echo Treiber wird gebaut ...
call scripts\build-driver.cmd > logs\treiber-neu.log 2>&1
echo DRIVER_EXIT=%ERRORLEVEL% >> logs\treiber-neu.log
findstr /c:"error C" logs\driver-errors.log >nul && (echo BUILD FEHLGESCHLAGEN - siehe logs\driver-errors.log & pause & exit /b 1)
echo Kopiere in die VM ...
call scripts\push-driver-vm.cmd
