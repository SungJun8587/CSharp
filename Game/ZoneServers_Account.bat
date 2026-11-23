@ECHO OFF
chcp 65001 >nul
CD /D "%~dp0"
:: 계정 로그인을 켠 Gateway(Config\gatewayserver_account_config.json) + 존 서버를 한 콘솔 창에서 모두 띄운다.
:: 존 목록은 밖에서 SET ZONES=1 2 6 처럼 먼저 지정할 수 있다. 종료는 창에서 아무 키나 누르거나 Ctrl+C.
:: 클라이언트는 GameViewer\GameViewer_Account.bat 로 접속한다. 설정 설명은 GatewayServer_Account.bat 아래 주석 참고.
SET GATEWAY_CONFIG=Config\gatewayserver_account_config.json
CALL "%~dp0ZoneServers_All.bat" /G
EXIT /B %ERRORLEVEL%
