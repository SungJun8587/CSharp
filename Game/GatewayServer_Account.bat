@ECHO OFF
chcp 65001 >nul
CD /D "%~dp0"
SET EXE=Bin\Release\Game.GatewayServer.exe
IF NOT EXIST "%EXE%" SET EXE=Bin\Debug\Game.GatewayServer.exe
IF NOT EXIST "%EXE%" (
    ECHO [GatewayServer_Account] Game.GatewayServer.exe not found in Bin\Release or Bin\Debug. Build Game.sln first.
    PAUSE
    EXIT /B 1
)
ECHO [GatewayServer_Account] account auth ON  (config: Config\gatewayserver_account_config.json)
"%EXE%" --config "Config\gatewayserver_account_config.json" %*
SET RC=%ERRORLEVEL%
ECHO.
ECHO [GatewayServer_Account] exit code=%RC%
PAUSE
EXIT /B %RC%

:: ---- 아래는 설명(주석)이며 EXIT /B 이후라 실행되지 않는다. ----
:: GatewayServer_Account.bat [옵션...]
:: [설명]
::  - 계정 로그인(RequireAccountAuth)을 켠 Gateway 를 실행한다. 설정은 Config\gatewayserver_account_config.json 이고, GatewayServer.bat 과 다른 점은 아래 키뿐이다.
::      RequireAccountAuth = true            : 계정 로그인 -> 캐릭터 선택/만들기 -> 존 입장 순서를 강제
::      AuthSecret                           : 재접속 토큰 서명 비밀(16자 이상). 운영 전에 반드시 바꿀 것(바꾸면 발급된 토큰이 모두 무효)
::      SchemaDir = Persistence/Schema       : 시작할 때 아직 적용하지 않은 스키마(NNN_이름.sql)를 자동 적용
::  - GameDB(MySQL 연결 문자열)의 Password 를 고칠 것. 비워 두면 계정/캐릭터가 메모리에만 있어 Gateway 를 끄면 사라진다(빠른 시험용).
::  - 클라이언트는 GameViewer\GameViewer_Account.bat (또는 GameViewer --account) 로 접속한다.
::  - 존 서버를 함께 띄우려면 ZoneServers_Account.bat.
::  - 비밀번호가 평문으로 실리므로 클라이언트 포트는 TLS 또는 안전한 망에서만 연다.
::  - 나머지 옵션(--client-port 등)은 GatewayServer.bat 의 설명과 같다.
::  종료: Ctrl+C
