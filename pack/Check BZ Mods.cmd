@echo off
powershell.exe -NoProfile -File "%~dp0Open-BZMP.ps1" -CheckOnly %*
set "result=%errorlevel%"
pause
exit /b %result%
