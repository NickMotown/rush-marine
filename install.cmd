@echo off
rem Mega Man: Rush Marine installer: double-click, or install.cmd -Game "D:\Games\RushMarine" (the folder holding mmassault.mod). The work is install.ps1's.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
if errorlevel 1 (
  echo.
  echo The installation failed: see the lines above and the log they name.
) else (
  echo.
  echo Finished. Start Mega Man: Rush Marine from the Start menu.
)
pause
