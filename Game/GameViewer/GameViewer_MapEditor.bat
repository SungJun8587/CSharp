@ECHO OFF
chcp 65001 >nul
:: MapEditor.exe <맵.json> [GameData 폴더] [존 ID]
:: [설명]
::  - 맵 에디터(OpenTK)를 실행한다. 옵션을 모두 생략하면 GameData\Maps\zone1.map.json 을 열고, GameData 폴더는 아래 DATA 를 쓴다.
::  - 첫 인자가 맵 파일이면 그 파일을 연다. 파일이 없으면 새로 만들므로 존 ID 를 둘째 인자로 준다.
::  - 첫 인자가 --로 시작하면 에디터를 열지 않는 도구 모드로 인자를 그대로 넘긴다.
:: [예]
::      GameViewer_MapEditor.bat                                   : GameData\Maps\zone1.map.json 열기
::      GameViewer_MapEditor.bat ..\GameData\Maps\zone2.map.json 2  : 파일이 없으면 존 2 새 맵
::      GameViewer_MapEditor.bat --zone1 ..\GameData              : 존 1 맵과 World.xlsx/Block.json/Spawn.json 행 만들기
::      GameViewer_MapEditor.bat --sample 3 sample3.map.json        : 시험용 맵 만들기
::      GameViewer_MapEditor.bat --atlas sheet.png --out Atlas      : 스프라이트 시트 분리
SET DATA=%~dp0..\GameData
:: (위 줄) 서버가 읽는 GameData 폴더(XlsxConverter 출력)로 고치세요. 예) SET DATA=D:\Game\GameData
SET EXE=%~dp0Bin\Release\MapEditor.exe
IF NOT EXIST "%EXE%" SET EXE=%~dp0Bin\Debug\MapEditor.exe
IF NOT EXIST "%EXE%" (
    ECHO MapEditor.exe 가 없습니다. GameViewer.sln 을 먼저 빌드하세요.
    PAUSE
    EXIT /B 1
)
SET FIRST=%~1
IF "%FIRST%"=="" (
    "%EXE%" "%DATA%\Maps\zone1.map.json" "%DATA%"
    GOTO :END
)
IF "%FIRST:~0,2%"=="--" (
    "%EXE%" %*
    GOTO :END
)
"%EXE%" "%FIRST%" "%DATA%" %2
:END
IF ERRORLEVEL 1 PAUSE
