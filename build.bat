@echo off
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0ci\build-windows.ps1"
exit /b %ERRORLEVEL%
