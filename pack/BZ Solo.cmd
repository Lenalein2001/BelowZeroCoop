@echo off
powershell.exe -NoProfile -File "%~dp0Switch-BZ.ps1" Solo %*
set "result=%errorlevel%"
pause
exit /b %result%
