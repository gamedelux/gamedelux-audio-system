@echo off
rem Spielt einen Windows-Klang auf dem Windows-Standardgeraet ab (Test: Windows-Ton -> GAS System -> Monitor).
for /l %%i in (1,1,3) do powershell -NoProfile -Command "(New-Object Media.SoundPlayer 'C:\Windows\Media\Ring05.wav').PlaySync()"
