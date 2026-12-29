@echo off
powershell.exe -NoProfile -File "%~dp0Install.ps1" %*
set "result=%errorlevel%"
pause
exit /b %result%
