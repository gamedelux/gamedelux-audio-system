@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-driver.ps1" %*
