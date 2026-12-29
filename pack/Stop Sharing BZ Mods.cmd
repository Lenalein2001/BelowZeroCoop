@echo off
"%~dp0BZModSync.exe" unshare
set "result=%errorlevel%"
pause
exit /b %result%
