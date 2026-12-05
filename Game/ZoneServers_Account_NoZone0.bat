@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& '.\Tools\Start-AccountStack.ps1' -Zones (1..10) %*"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
