@echo off
"%~dp0BZModSync.exe" local
set "result=%errorlevel%"
pause
exit /b %result%
