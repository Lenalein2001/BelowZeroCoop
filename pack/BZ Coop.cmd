@echo off
powershell.exe -NoProfile -File "%~dp0Switch-BZ.ps1" Coop %*
set "result=%errorlevel%"
pause
exit /b %result%
