@echo off
powershell.exe -NoProfile -File "%~dp0Open-BZMP.ps1" -Share %*
set "result=%errorlevel%"
pause
exit /b %result%
