@echo off
rem Startet die IPC-Tests 30-mal hintereinander, um sporadische Abstuerze unter Windows zu finden.
rem Ergebnis: logs\ipc-stress.log (Zusammenfassung) und logs\ipc-stress-N.txt (Ausgabe jedes fehlgeschlagenen Laufs)
cd /d "%~dp0"
if not exist logs mkdir logs
set EXE=%~dp0build\windows-msvc-release\tests\ipc\gdl_ipc_tests.exe
echo === IPC-Stresstest %DATE% %TIME% === > logs\ipc-stress.log
set FAILS=0
for /L %%i in (1,1,30) do (
  "%EXE%" > logs\ipc-stress-run.txt 2>&1
  if errorlevel 1 (
    set /a FAILS+=1
    copy /y logs\ipc-stress-run.txt logs\ipc-stress-%%i.txt > nul
    echo Lauf %%i: FEHLER >> logs\ipc-stress.log
  ) else (
    echo Lauf %%i: ok >> logs\ipc-stress.log
  )
)
del logs\ipc-stress-run.txt 2> nul
echo FERTIG >> logs\ipc-stress.log
