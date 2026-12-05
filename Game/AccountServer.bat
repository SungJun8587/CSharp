@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"
set "EXE=Bin\Release\Game.AccountServer.exe"
if not exist "%EXE%" set "EXE=AccountServer\bin\Release\Game.AccountServer.exe"
if not exist "%EXE%" set "EXE=Bin\Debug\Game.AccountServer.exe"
if not exist "%EXE%" set "EXE=AccountServer\bin\Debug\Game.AccountServer.exe"
if not exist "%EXE%" (
    echo [AccountServer] Build Game.AccountServer.csproj first.
    exit /b 1
)
if not exist "AccountServer\appsettings.json" (
    echo [AccountServer] Missing AccountServer\appsettings.json
    exit /b 1
)
"%EXE%" --contentRoot "%CD%\AccountServer" %*
exit /b %ERRORLEVEL%
