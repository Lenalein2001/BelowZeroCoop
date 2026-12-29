@echo off
powershell.exe -NoProfile -File "%~dp0Open-BZMP.ps1" %*
set "result=%errorlevel%"
if not "%result%"=="0" pause
exit /b %result%
