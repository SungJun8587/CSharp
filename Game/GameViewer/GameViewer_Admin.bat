@ECHO OFF
chcp 65001 >nul
:: 관리(치트) 창을 켠 계정 로그인 모드로 뷰어를 실행한다: 로그인(가입) 화면 -> 캐릭터 선택/만들기 -> 존 입장
:: 전투 화면 오른쪽 위 단추 줄에 빨간 톱니 '관리' 단추가 나온다(재화/아이템/영웅/판다/레벨 치트).
:: 서버의 RequireAccountAuth(GatewayServer_Account.bat) 와 존 서버 설정 Config\zoneserver_config.json 의 "AdminCommands": true 가 모두 켜져 있어야 한다.
:: AdminCommands 가 꺼져 있으면 단추는 보이지만 서버가 명령을 거절한다. 운영 서버에서는 끄고 이 파일을 쓰지 않는다.
:: 옵션은 끝의 %* 로 그대로 전달된다.
::      --user <계정>         : 로그인 화면에 계정 이름을 미리 채움
::      --password <비밀번호> : --user 와 함께 주면 화면 없이 자동 로그인(틀리면 화면에서 다시 입력, 자동 시도는 한 번)
::      --host <addr> --port <n> : Gateway 클라이언트 포트(기본 127.0.0.1:7000)
::  예) GameViewer_Admin.bat --user hero_01
SET DATA=%~dp0..\GameData
:: (위 줄) 서버가 읽는 GameData 폴더(XlsxConverter 출력)로 고치세요. 예) SET DATA=D:\Game\GameData
SET EXE=%~dp0Bin\Release\GameViewer.App.exe
IF NOT EXIST "%EXE%" SET EXE=%~dp0Bin\Debug\GameViewer.App.exe
IF NOT EXIST "%EXE%" (
    ECHO GameViewer.App.exe 가 없습니다. GameViewer.sln 을 먼저 빌드하세요.
    PAUSE
    EXIT /B 1
)
"%EXE%" --config "%~dp0GameViewer.json" --data "%DATA%" --account --admin %*
