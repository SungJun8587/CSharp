﻿# Game — MMORPG 필드 전투 서버

C#(.NET 8)으로 만든 MMORPG 필드 전투 서버입니다. 네트워크/유틸은 `Library/Core`를 씁니다.

**목차**
[1. 폴더 배치](#1-폴더-배치) · [2. 프로젝트 구성](#2-프로젝트-구성) · [3. 빌드와 실행](#3-빌드와-실행) · [4. 운영 전 DB 준비](#4-운영-전-db-준비) · [5. Gateway: 캐릭터 저장](#5-gateway-캐릭터-저장) · [6. Gateway: 계정과 로그인](#6-gateway-계정과-로그인) · [7. 전투 규칙](#7-전투-규칙) · [8. GameData 검증](#8-gamedata-검증) · [9. 뷰어 연동](#9-전투-뷰어gameviewer-연동) · [10. 공용 유틸](#10-공용-유틸-사용-위치) · [11. 구현 참고](#11-구현-참고)

---

## 1. 폴더 배치

`Library/Core`가 `Game`과 **같은 부모 아래**에 있어야 합니다.

```
csharp/
  Library/Core/    Core.Util, Core.Net, Core.Data 등 공용 라이브러리
  Game/            ← 이 폴더 (Game.sln)
```

```
Game/
  Game.sln
  Config/                  gatewayserver_config.json, gatewayserver_account_config.json(계정 로그인용), zoneserver_config.json
  GameData/                기획 엑셀과 XlsxConverter가 만든 JSON (Hero, Monster, Spawn, Skill, Block 등)
  GameCommon/
    Generated/             Game.Generated  생성 행/테이블 클래스(*.gen.cs). 생성 파일만 둔다
                           (Packets.gen.cs, ProtocolTypes.gen.cs는 Game.ZoneCommon이 컴파일)
    ZoneCommon/            Game.ZoneCommon  JsonConfig, MainArgs, PacketSend, ZonePacket(IPacket, PacketIO, 중계 패킷)
    ZoneCore/              Game.ZoneCore    존 틱 루프, AOI, 전투, 차단 맵, 몬스터/보스
  GatewayServer/           Game.GatewayServer
  ZoneServer/              Game.ZoneServer
  Persistence/             Game.Persistence        계정/캐릭터 저장소 인터페이스, 메모리 구현, 쓰기 큐, 스키마(Schema/*.sql)
  Persistence.MySql/       Game.Persistence.MySql  MySQL 구현
  GameViewer/              전투 뷰어(클라이언트). 맵 라이브러리 GameViewer/MapCore 와 맵 에디터 GameViewer/MapEditor 도 여기 있다(GameViewer.sln)
  XlsxConverter/           기획 엑셀 → JSON/코드 생성 도구
  GameTest/                시험 프로젝트 모음. 시험은 모두 여기 있고 GameTest.sln 으로 연다(Game.sln 과 GameViewer.sln 에는 시험이 없다)
    AccountTests/            계정/로그인, 존 서버 등록 인증, 존 입력 큐, NPC/계급, 뷰어 세션 시험 (MySQL 없이)
    TravelTests/             존 이동/재접속 상태 유지 통합 시험
    Persistence.MySql.Tests/ 실제 MySQL 저장소 시험
    MapCore.Tests/           맵 저장/읽기, 충돌 내보내기, 서버 BlockMap 일치
    XlsxConverter.Test/      엑셀 변환기 시험
    GameViewer.Tests/        뷰어 시험(가짜 Gateway 왕복 포함). 시험용 GameData 사본과 cpp_packet_sizes.txt 가 같이 있다
```

폴더 이름과 달리 프로젝트(어셈블리/네임스페이스) 이름은 `Game.*`입니다.

---

## 2. 프로젝트 구성

| 프로젝트 | 역할 |
|---|---|
| Game.Generated | XlsxConverter가 만든 행/테이블 클래스, 상수/열거형 |
| Game.ZoneCore | 존 틱 루프, AOI, 이동/공격/스킬/상태효과/투사체, 차단 맵(A*), 몬스터 AI, 보스 |
| Game.ZoneCommon | JSON 설정, 명령행 인자, 패킷 전송, `IPacket`/`PacketIO`/`ZonePacket`, 생성된 패킷 구조체(와이어 크기는 스키마가 고정) |
| Game.ZoneServer | 전투 존 + Gateway 접속(등록, 하트비트, 재접속, 입장/퇴장/중계) |
| Game.GatewayServer | 클라이언트/존 서버 이중 리슨, 라우터, 정원 관리, 하트비트 감시 |
| Game.Persistence | 계정/캐릭터 소유(`IAccountStore`, `AccountService`)와 캐릭터 상태 저장소(`IPlayerStore`, 메모리 구현, 쓰기 큐 `WriteBehindPlayerStore`), MySQL 스키마. 외부 패키지 없음 |
| Game.Persistence.MySql | `MySqlAccountStore`, `MySqlPlayerStore`(Dapper + `Core.Data`). Gateway가 연결 문자열이 있을 때만 쓴다 |
| Core.Data | `Library/Core/Data`. SQL 빌더, 배치, 연결/재시도/서킷 브레이커, 지표, 스키마 마이그레이션 |
| Game.MapCore | 맵 데이터(지면 타일 층, 오브젝트 층, 충돌 층, 스폰 영역), `.map.json` 저장/읽기, 아틀라스 목록, Block.json/Spawn.json 내보내기. GL/UI 에 의존하지 않는다 |
| Game.MapEditor | OpenTK + OpenGL 3.3 맵 에디터. 청크 타일 렌더러, Y정렬 오브젝트, 충돌 겹쳐 보기, 실행 취소 (7-21) |
| Game.MapCore.Tests | 콘솔 러너. 맵 저장/읽기, 충돌 내보내기, 파일 바꿔 쓰기, 서버 `BlockMap` 과 판정 일치, 카메라/되돌리기 |
| Game.AccountTests | 콘솔 러너. 계정 서비스 단위 시험 + 실제 소켓으로 Gateway에 붙는 통합 시험 + GameViewer `ViewerSession` 흐름 시험 (MySQL 없이) |

### 스키마 파일 (`Persistence/Schema`)

| 파일 | 내용 |
|---|---|
| `001_players.sql` | 캐릭터 상태 저장소(`players`, `player_items` 등) |
| `002_player_level.sql` | level/exp 열 (이 열이 없는 기존 DB용, 한 번) |
| `003_player_currency.sql` | `player_currency` 표 (없는 기존 DB용) |
| `004_player_skill.sql` | `player_skill` 표 (없는 기존 DB용) |
| `005_accounts.sql` | `accounts`, `characters` 표 |

### MySQL 저장소(`MySqlPlayerStore`) 동작

- **저장**: 배치 전체를 트랜잭션 하나로 보낸다(왕복 3번: 시작, 문장 묶음, 커밋).
  - 마지막 커밋과 지문을 비교해 **바뀐 표만** 쓰고, 아무것도 안 바뀐 플레이어는 DB에 가지 않는다.
  - `players`는 다중 행 UPSERT, 재화/스킬/가방은 키 목록 DELETE + 다중 행 INSERT를 한 명령으로 묶는다.
  - 키를 정렬하고 READ COMMITTED로 실행해 교착을 줄이며, 교착/락 대기 초과/연결 끊김은 트랜잭션을 통째로 재시도한다.
- **로드**: 네 표를 한 번에 읽는다.
- **지문 캐시**(`FingerprintCache`): 오래 안 쓴 항목은 시간이 지나면, 상한을 넘으면 오래된 것부터 지운다. DB를 프로세스 밖에서 고쳤다면 `InvalidateSavedCache()`를 부른다. 같은 캐릭터를 동시에 저장하지 않는다는 전제다.
- **DB 장애**: 서킷이 열리면 입장(로드)은 즉시 `ZoneError`로 거절한다. 저장은 실패 횟수에 세지 않고 대기열에 두었다가(캐릭터별로 합쳐져 늘지 않음) 복구되면 내려 쓴다.
- **계정 저장소**: 이름 중복은 UNIQUE 키, 캐릭터 수 한도는 계정 행 잠금으로 지킨다.

### Core.Data 구성

| 구성 요소 | 내용 |
|---|---|
| `SqlBuilder` / `SqlBatch` | 다중 행 INSERT/UPSERT/DELETE 문장(식별자 검사, `스키마.표` 이름 허용). 여러 문장을 파라미터 이름이 겹치지 않게 한 명령으로 묶고 한도에서 나눈다 |
| `MySqlDb` | 연결 대여, 일시적 오류 재시도(`RetryPolicy`), 트랜잭션(격리 수준 지정 가능), `InsertRows`/`UpsertRows`/`ReplaceRows`/`TryInsert`(키 중복이면 false, 거래 ID 같은 멱등 기록용). 대량 작업은 호출마다 `commandTimeoutSec`를 줄 수 있다 |
| 서킷 브레이커 | 접속 실패/끊김이 연속 5번이면 10초 동안 접속 없이 즉시 `CircuitOpenException`. 교착, SQL 오류, 풀 고갈, 명령 시간 초과(느린 쿼리), 취소는 세지 않는다 |
| `DbMetrics` | 작업별 시간 히스토그램 `db_op_ms`, `db_ops_total`/`db_errors_total`/`db_retries_total`/`db_slow_total`/`db_pool_exhausted_total`, `db_circuit_rejected_total`. 작업 이름별 `db_op_ms_<작업>`(최대 64종). 200ms 이상은 작업 이름과 함께 경고 로그 |
| `MigrationRunner` 등 | 스키마 마이그레이션(폴더 또는 어셈블리 내장 스크립트). 문장 시간 초과 `statementTimeoutSec` 기본 300초, 버전 표 이름 지정 가능, 락 이름은 DB+표별 |

### 시험 실행

시험 프로젝트는 모두 `GameTest/`에 있고 `GameTest/GameTest.sln`(시험 6개와 그것이 참조하는 프로젝트)으로 한꺼번에 연다. 시험 출력은 다른 프로젝트처럼 `Bin\<구성>\`에 모인다. 시험이 `GameData`, `Persistence/Schema`, `GameViewer/Assets` 를 찾을 때는 실행 위치에서 위로 올라가며 찾으므로 `GameTest` 밑에 있어도 그대로 동작한다.

| 시험 | 명령 |
|---|---|
| 계정/통합 (MySQL 없이) | `dotnet run --project GameTest/AccountTests` |
| 저장소 왕복, 바뀐 표만 쓰기, 배치, 동시 배치 (실제 MySQL) | `dotnet run --project GameTest/Persistence.MySql.Tests` |
| 뷰어 (Windows 가 아니어도) | `dotnet run --project GameTest/GameViewer.Tests -c Release` |
| 맵 | `dotnet run --project GameTest/MapCore.Tests` |
| 존 이동 통합 | `dotnet run --project GameTest/TravelTests` |
| Core.Data 통합: SqlBatch/UPSERT/교체/교착 재시도/마이그레이션/지표/풀 고갈 | `dotnet run --project ../Library/Core/Demo/DataDemo` |

실제 MySQL 시험은 시험 전용 DB의 연결 문자열을 환경변수 `CORE_DATA_TEST_DB`에 지정한다(DB 이름에 `test`가 없으면 거부). 접속할 수 없으면 서킷 시험만 DB 없이 돈다.

---

## 3. 빌드와 실행

```
dotnet build Game.sln

dotnet run --project GatewayServer -- --config=Config/gatewayserver_config.json
dotnet run --project ZoneServer   -- --config=Config/zoneserver_config.json --zone-id=1
```

### 실행 배치 파일

| 파일 | 용도 |
|---|---|
| `GatewayServer.bat`, `ZoneServer.bat` | Gateway / 존 서버 하나를 실행 |
| `ZoneServers_All.bat [/G]` | 존 서버 여러 개(+Gateway)를 한 콘솔 창에서 실행 |
| `GatewayServer_Account.bat` | **계정 로그인을 켠** Gateway 실행 (`Config/gatewayserver_account_config.json`) |
| `ZoneServers_Account.bat` | 계정 로그인 Gateway + 존 서버 일괄 실행 |
| `GameViewer/GameViewer.bat` | 뷰어 실행 (기본: `CharId`로 바로 로그인) |
| `GameViewer/GameViewer_Account.bat` | 뷰어를 계정 로그인 모드(`--account`)로 실행 |
| `GameViewer/GameViewer_Demo.bat` | 서버 없이 로컬 시뮬레이션 |
| `GameViewer/GameViewer_MapEditor.bat` | 맵 에디터(기본으로 `GameData\Maps\zone1.map.json`을 연다) |

계정 로그인으로 시험하려면 `ZoneServers_Account.bat` 실행 → `GameViewer_Account.bat` 실행 순서로 한다. `gatewayserver_account_config.json`의 `AuthSecret`과 `GameDB`는 운영 전에 반드시 바꾼다(`GameDB`를 비우면 계정이 메모리에만 있어 빠른 시험용으로 쓸 수 있다).

### Windows 일괄 실행 (`ZoneServers_All.bat`)

- 존 0~10을 **콘솔 창 하나**에서 모두 돌린다. `/G`를 주면 Gateway를 먼저 열고, 창에서 아무 키나 누르거나 Ctrl+C를 누르면 모두 종료한다.
- 일부만 열려면 먼저 `SET ZONES=1 2 6`처럼 지정한다.
- 존 서버는 Gateway로 나가는 연결만 맺으므로 한 PC에서 여러 개를 띄워도 포트가 겹치지 않는다.
- 존 구성: 현재 존은 0, 1, 2이다. 존 1, 2는 `Spawn` 표의 서식지에서 몬스터가 나오고, **존 0은 시험장**으로 모든 일반 몬스터 3마리씩, 모든 보스 1마리씩이 나온다. 지형은 `GameData/ZoneRule.json`의 `Terrain`이 가리키는 존의 `Block` 장애물이다(`Terrain` 이 0이면 자기 번호). 존 사이 관문은 `ZoneLink` 표에 있고 현재는 존 0 - 1 - 2 로 이어진다. 관문(`GateRenderer`)은 두 돌기둥(결, 숨 쉬는 룬, 꼭대기 수정)과 그 머리를 잇는 빛의 문미, 기둥 사이에 솟는 빛 장막과 떠오르는 알갱이, 바닥의 겹 고리와 도는 룬 눈금, 바깥 쪽에 띄운 존 이름판으로 그린다. 월드맵/미니맵에는 관문 자리마다 차원의 문 아이콘과 건너편 존 이름이 나온다(존 1의 동쪽 끝 = 존 2, 존 2의 서쪽 끝 = 존 1). 관문마다 그 안쪽에 **차원의 문지기** NPC가 서며(`ZoneGates.Keeper`, ZoneLink에서 자동 생성되어 모든 존이 같은 규칙), 월드맵/미니맵의 차원의 문을 누르면 로그에 "존 N …(으)로 이동합니다"가 뜨고 영웅이 그 문지기에게 걸어간다. 도착하면 대화창이 열리고 [건너간다]를 누르면 건너편 존으로 넘어간다(데모는 어두워지며 관문 도착 지점으로, 서버는 관문 자리에서 그 존으로 재입장; 레벨 제한 존은 막힌다). 집 그림(house_k1~5)에는 오른쪽으로 드리운 그림자·흙 둔덕·밑단 어둠·풀잎이 구워져 있고 몸체 밑단이 땅에 묻혀 있어 땅에 앉아 보인다(`Tools/AddKoreanHouseArt.py`). 그림 기준점(`PivotY` 0.855)을 더 낮춰 집이 땅에 바짝 붙는다(충돌 상자는 기준점 기준이라 그대로다).
- 뷰어 오른쪽 위 창 열기 단추는 5칸 x 3줄 격자다(1줄 영웅·가방·강화·스킬·판다, 2줄 임무·출석·업적·미션·성장, 3줄 상점·우편·치트·환경설정). 단추 말풍선은 아래로 뜨지 않고 그 단추 자리에 겹쳐 뜬다. 업적/미션은 자리만 있고 누르면 준비 중 안내가 나온다. 오른쪽 끝 화살표 손잡이나 `` ` `` 키로 격자 전체가 오른쪽으로 미끄러져 숨고 다시 누르면 나온다. 받침 판은 금빛 이중 테와 모서리 장식 알, 안쪽은 푸른 슬레이트 바닥(사선 무늬, 가장자리 그늘, 아래쪽 푸른 빛)과 단추 자리마다 파인 홈(빈 칸 포함)으로 그리고, 손잡이는 둥근 금 단추 속 화살표다(접혀 있을 땐 숨 쉬듯 빛난다). 단추 그림은 `Assets/dockicons/dock_<이름>.png`(128px, 투명 배경. 독의 둥근 받침 위에 얹는다)를 먼저 쓰고(`DockArt`), 파일이 없으면 코드로 그린 아이콘(`DockIcons`)으로 대신한다. 월드맵을 열면 이 줄은 자동으로 접히고, 맵을 닫아도 접힌 채 둔다(손잡이/` 키로 편다).
- 창 크기 등급(`UiWindowSize`): 세로형(가방, 영웅, 판다, 스킬, 전투력) 420 x 540, 가로형(우편함, 퀘스트, 상점, 출석) 720 x 500이다. 창 안 배치는 창 폭/높이를 따른다(영웅 창은 남는 높이를 구역 사이 간격에 나누고, 전투력 창은 상자와 '강해지는 길' 줄 간격이 늘며, 가로형 창은 오른쪽 상세 칸이 `UiWindowSize.SideX/SideW` 로 정해진다).

### 설정과 보안

| 항목 | 설명 |
|---|---|
| 설정 방식 | JSON 파일 키와 명령행 옵션(`--키=값`). `--dump-config=경로`로 기본값 파일을 만든다 |
| `GameDataDir` | 기본 `GameData`. XlsxConverter가 만든 JSON을 둔다. Hero/Monster/Spawn은 필수, Skill/Status/HeroSkill/Boss*/Block/Drop/Level/MonsterExp/Currency/MonsterCurrency/Consumable은 선택. 빈 문자열이면 데이터 없이(기본 영웅 1명, 몬스터 없음) 뜬다 |
| `ClientMaxPacketsPerSec` | Gateway가 세션당 초당 이 수(기본 120, 0이면 제한 없음)를 넘는 클라이언트를 끊는다. 존 서버의 종류별 빈도 제한(`RequestGuard`) 합계보다 커야 한다 |
| `ClientIdleTimeoutMs` | 기본 300000(0이면 끔). 이 시간 동안 아무것도 보내지 않으면 끊는다. 존 안에서는 뷰어가 핑을 보내므로 로그인/캐릭터 선택 화면에서 오래 가만히 있는 연결만 해당한다 |
| `RequireAccountAuth` | 계정 인증을 켠다(6장). 끄면 charId만으로 로그인하는 임시 방식이라 클라이언트 포트를 외부에 열기 전에 켠다 |
| `ZoneAuthSecret`(Gateway) / `AuthSecret`(존 서버) | 같은 비밀(16자 이상)을 주면 챌린지-응답(HMAC-SHA256)으로 존 서버 연결을 인증한다. 인증을 통과하지 못한 연결은 등록은 물론 어떤 패킷도 처리되지 않는다 |

- `ZoneAuthSecret`을 비우면 인증 없이 등록을 받으므로, 존 포트(`ZonePort`)를 내부망/루프백으로 격리했을 때만 그렇게 둔다(루프백이 아닌 주소에 묶으면 Gateway가 경고를 남긴다).
- 설정 파일에는 비밀이 평문으로 들어가므로 파일 권한을 잠근다.

---

## 4. 운영 전 DB 준비

MySQL 8(InnoDB, utf8mb4)을 쓴다. Gateway만 DB에 접속한다(존 서버는 접속하지 않는다).

### 4-1. 데이터베이스와 계정

```sql
CREATE DATABASE game CHARACTER SET utf8mb4;
CREATE USER 'game'@'%' IDENTIFIED BY '<강한 비밀번호>';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX ON game.* TO 'game'@'%';
```

| 권한 | 용도 |
|---|---|
| `SELECT`, `INSERT`, `UPDATE`, `DELETE` | 계정/캐릭터 저장과 조회 (운영 중 필요한 전부) |
| `CREATE`, `ALTER`, `INDEX` | 시작할 때 스키마를 자동 적용할 때만 필요하다. 스키마를 직접 적용하면 운영 계정에서 뺄 수 있다 |

### 4-2. 스키마 적용

`Persistence/Schema/NNN_이름.sql`을 번호순으로 적용한다. 스크립트는 모두 다시 실행해도 안전하다.

| 방식 | `SchemaDir` 값 | 동작 |
|---|---|---|
| 자동 | `Persistence/Schema` 폴더 경로 또는 `embedded`(실행 파일에 내장) | 시작할 때 아직 적용하지 않은 파일만 번호순으로 적용하고 `schema_version` 표(version, name, checksum, applied_at)에 기록한다 |
| 수동 | 빈 값 | 서버는 스키마를 건드리지 않는다. 스크립트를 직접 실행한다(적용 기록은 남지 않는다) |

자동 적용의 규칙:

- 이미 적용한 파일을 고치면 체크섬이 달라져 서버가 시작하지 않는다. 스키마를 바꿀 때는 새 번호 파일을 추가한다.
- 여러 서버가 동시에 시작해도 `GET_LOCK`으로 한 곳만 적용한다(락 이름에 DB 이름이 들어가 다른 DB와 겹치지 않는다).
- DDL은 롤백되지 않으므로 스크립트가 중간에 실패하면 적용된 부분이 남는다. 그래서 스크립트는 반복 실행에 안전해야 한다.

### 4-3. Gateway 설정 (`gatewayserver_config.json`)

| 키 | 설명 |
|---|---|
| `GameDB` | MySQL 연결 문자열. 비우면 DB 없이 메모리로만 동작한다(재시작하면 계정/캐릭터가 사라지므로 운영에는 쓰지 않는다) |
| `SchemaDir` | 4-2 참고 |
| `SaveFlushIntervalMs`, `SaveBatchSize` | 쓰기 지연 저장의 묶음 주기(기본 1000ms)와 한 번에 저장할 최대 캐릭터 수(기본 100) |
| `RequireAccountAuth` | 켜면 계정 로그인 후 캐릭터 로그인이 강제된다. 클라이언트 포트를 외부에 열려면 켠다 |
| `AuthSecret` | 재접속 토큰 서명 비밀(16자 이상). `RequireAccountAuth`를 켜면 필수다. 바꾸면 발급된 토큰이 모두 무효가 된다 |
| `ZoneAuthSecret` | 존 서버 연결 인증 비밀(16자 이상). 존 서버 설정의 `AuthSecret`과 같은 값으로 맞춘다. 비우면 인증하지 않는다 |
| `AdminCommands` | 켜면 클라이언트 관리 창의 서버 목록 보기(Gateway 설정과 연결된 존 서버의 주소/상태)에 답한다. 기본 꺼짐이며 운영 서버에서는 꺼 둔다 |

연결 문자열 예:

```
Server=127.0.0.1;Port=3306;Database=game;User ID=game;Password=...;MaximumPoolSize=16;ConnectionTimeout=5;DefaultCommandTimeout=10
```

- 기본 연결 제한 시간(15초)과 명령 제한 시간(30초)은 재시도와 곱해져 길어지므로 위 예처럼 줄여 쓴다.
- 커넥션 풀은 MySqlConnector가 연결 문자열 옵션(`MaximumPoolSize` 등)으로 관리한다. 접속자가 늘면 MySQL의 `max_connections`와 함께 조정한다.
- `-p:SkipMySql=true`로 빌드하면 MySQL 지원이 빠진다(NuGet의 Dapper/MySqlConnector가 필요 없다). 그 빌드에서 `GameDB`를 설정하면 Gateway가 시작하지 않는다. 운영 빌드는 이 옵션 없이 만든다. 테스트는 `GatewayOptions.PlayerStore`에 `InMemoryPlayerStore`를 넘겨 DB 없이 돈다.

### 4-4. 점검

- 첫 기동 로그에서 스키마 적용과 DB 연결 성공을 확인한다. 연결 문자열이 틀리면 Gateway가 시작하지 않는다.
- 백업 정책(`mysqldump`, 바이너리 로그 등)을 정해 둔다. 캐릭터 상태는 묶어서 내려 쓰므로 비정상 종료 시 마지막 `SaveFlushIntervalMs` 구간은 유실될 수 있다.

---

## 5. Gateway: 캐릭터 저장

저장은 Gateway가 맡는다. 존 서버는 DB에 접근하지 않는다.

```
존 서버 ─ ZoneStateSave ─▶ Gateway ─┬─ 메모리에 보관(다음 입장에 사용)
 (존을 떠날 때)                      └─ WriteBehindPlayerStore 큐 ─▶ 워커 ─▶ IPlayerStore (MySQL)
```

| 주제 | 동작 |
|---|---|
| 쓰기 | 워커가 `SaveFlushIntervalMs`(기본 1000) 간격으로 최대 `SaveBatchSize`(기본 100)명씩 모아 한 트랜잭션으로 쓴다. 같은 캐릭터의 요청은 최신 하나로 합치고, 패킷 처리 스레드는 DB를 기다리지 않는다 |
| 큐 거부 | 종료 중이라 큐가 받지 못하면(`Enqueue`가 false) Gateway가 charId와 함께 오류 로그를 남긴다 |
| 입장(읽기) | 메모리에 보관한 상태가 없으면 저장소(대기 중인 최신 상태가 있으면 그것)에서 읽어 복원한다. 저장된 적이 없으면 새 캐릭터다. 읽기는 10초 안에 끝나지 않으면 입장을 거절한다 |
| 읽기 실패 | **입장을 거부한다**(`ZoneError`). 빈 상태로 들어가면 나중에 그 상태가 저장돼 DB의 좋은 데이터를 덮어쓰기 때문이다 |
| 쓰기 실패 | 1초부터 30초까지 두 배씩 쉬며 재시도한다. 묶음이 실패하면 한 명씩 나눠 저장해 문제 있는 한 건이 다른 캐릭터를 막지 않게 하고, 한 건이 5번 실패하면 버리고 로그를 남긴다 |
| 존 연결 단절 | 존 서버는 Gateway 연결이 끊기면 플레이어를 내보내면서 마지막 상태를 쥐고 있다가(60초), 재등록에 성공하면 `ZoneStateSave`로 보낸다. 그 사이 같은 캐릭터가 다시 들어와 있으면 더 새로운 상태가 있으므로 버린다 |
| 종료 | Gateway를 끌 때 남은 것을 내려 쓸 때까지 기다린다(최대 10초) |

병목이 되면 Gateway 코드는 그대로 두고 `IPlayerStore` 구현만 "별도 DB 서비스로 보내는 클라이언트"로 바꾼다.

---

## 6. Gateway: 계정과 로그인

`RequireAccountAuth`(기본 꺼짐)를 켜면 아래 순서가 강제된다.

```
계정 로그인 → 캐릭터 목록/만들기 → 캐릭터로 로그인(GwLoginReq) → 존 입장
```

꺼져 있으면 옛 방식(`GwLoginReq`에 charId만, 인증 없음)이라 클라이언트 포트를 외부에 열면 안 된다. 켜면 `AuthSecret`(16자 이상)이 필수이고, 없으면 Gateway가 시작하지 않는다.

### 패킷

손으로 쓴 `AccountPackets.cs`(Gateway 구간 20~27).

| 패킷 | 용도 |
|---|---|
| `GwRegisterReq` | 가입. 로그인 상태를 바꾸지 않는다(가입 뒤 로그인을 따로 보낸다) |
| `GwAccountLoginReq` | 이름 + 비밀번호 로그인 |
| `GwTokenLoginReq` | 재접속 토큰 로그인 |
| `GwAuthRes` | 응답(결과, 계정 ID, 비밀번호 로그인이면 토큰과 유효 시간) |
| `GwCharListReq/Res`, `GwCharCreateReq/Res` | 캐릭터 목록/만들기(영웅 선택 포함) |

한 연결은 한 계정으로만 로그인할 수 있고, 계정 요청은 연결당 하나씩만 처리한다(겹치면 `Busy`).

> **비밀번호가 평문으로 실리므로** 클라이언트 포트는 TLS(`Core.Net.TlsService`)로 열거나 안전한 망에서만 연다.

### 계정 규칙 (`AccountService`)

| 항목 | 규칙 |
|---|---|
| 계정 이름 | 영문/숫자/밑줄 4~16자. 대소문자 구분 없이 유일, 소문자로 저장 |
| 비밀번호 | 8~64자 |
| 캐릭터 이름 | 글자(한글 포함)와 숫자 2~12자. 서버 전체에서 대소문자 구분 없이 유일 |
| 캐릭터 수 | 계정당 `MaxCharactersPerAccount`(기본 5, 최대 8) |
| 비밀번호 저장 | PBKDF2-HMAC-SHA256(`Core.Util.PasswordHasher`). 소금과 반복 횟수가 해시 문자열에 들어 있어, 나중에 횟수를 올리면 로그인 때 새 해시로 바꿔 저장한다 |
| 검증 스레드 | 비밀번호 검증은 느리므로 작업 스레드에서 돌고 패킷 처리 스레드를 막지 않는다 |
| 오류 노출 | 이름이 없는 것과 비밀번호가 틀린 것은 같은 `BadCredentials`이고, 없는 계정도 같은 시간만큼 해시를 계산한다 |

### 시도 제한

- 같은 계정 이름으로 분당 6번, 같은 접속 주소에서 가입/로그인 분당 30번(`AccountOptions`). 넘으면 `TooManyAttempts`.
- 클라이언트 세션당 초당 패킷 제한(`ClientMaxPacketsPerSec`)과는 별개다.

### 재접속 토큰

- 비밀번호 로그인에 성공하면 `AuthTokenSigner`(HMAC-SHA256)로 서명한 토큰(`AuthTokenTtlSec`, 기본 12시간)을 준다.
- 토큰 로그인은 서명/만료와 계정이 아직 있는지를 확인한다. 만료 전까지 여러 번 쓸 수 있다(훔쳐 가면 그동안 쓸 수 있으므로 TLS와 짧은 유효 시간이 방어선이다).
- 서명 비밀을 바꾸면 발급된 토큰이 모두 무효가 된다.

### 캐릭터 로그인

- 계정에 묶인 캐릭터만 로그인할 수 있다(DB에서 소유 확인, 남의 것/없는 것은 `InvalidCharId`). 같은 캐릭터의 중복 접속은 `AlreadyLoggedIn`이다.
- **존 입장의 영웅은 캐릭터를 만들 때 고른 영웅으로 고정**되며 `GwEnterZoneReq`의 영웅 값은 무시한다. 영웅 ID는 `GameDataDir`의 `Hero.json`으로 검사한다(폴더/파일이 없으면 거르지 않고 존 서버가 입장 때 판정).
- 소유 확인에 DB 오류가 나면 입장시키지 않는다(`ZoneError`).

### 저장과 클라이언트

- 저장: `005_accounts.sql`(accounts, characters 표). 캐릭터 ID는 10^10부터 자동 증가해 옛 방식의 작은 charId와 겹치지 않는다. 계정 저장소와 캐릭터 상태 저장소는 같은 `MySqlDb`(연결 풀, 서킷 브레이커)를 쓴다. `GameDB`가 없으면 계정은 메모리에만 있어 Gateway를 끄면 사라진다(경고 로그).
- GameViewer는 `--account`(또는 `UseAccount`)로 로그인/가입 화면 → 캐릭터 목록/만들기 → 입장 흐름을 쓰고, 토큰을 기억해 재접속/존 변경에서는 다시 로그인하지 않는다(`GameViewer/README.txt`의 "계정 로그인").
- BotClient는 아직 옛 방식(charId만)이라 `RequireAccountAuth`를 켠 서버에는 붙지 못한다.

**아직 없는 것**: BotClient의 계정 로그인, 비밀번호 변경/찾기, 계정 정지, 캐릭터 삭제, 유료 재화 지갑.

---

## 7. 전투 규칙

손으로 쓴 패킷 번호(참고): 결투 2030~2031, 경험치 2032, 재화 2033, 지형 2034~2035, 스킬북 2036~2039, 소모품 2040~2042, 전투력 2043, 영웅 능력치 2044, 전투력 미리보기 2073~2074, 전투력 정보 2075~2076.

### 7-1. MP와 재생

- 영웅의 `MaxMp`(0이면 MP 없음)와 스킬의 `MpCost`를 쓴다.
- MP는 시전이 **성공하는 시점**에 깎이며 시전이 취소돼도 돌려주지 않는다. 부족하면 `NotEnoughMp`로 거부한다.
- `HpRegen`/`MpRegen`은 초당 회복량이고 `RegenIntervalMs`(1000) 주기로 적용한다.
- 체력 재생은 피해를 주고받은 뒤 `RegenCombatDelayMs`(5000) 동안 멈춘다. MP 재생은 멈추지 않는다.
- 내 체력/MP는 `ZcStatNotify`로 본인에게만 간다.

### 7-2. 위협(어그로)

- 피해량만큼 쌓이며 스킬의 `ThreatBonusPercent`로 보정한다.
- 치유는 치유량의 `HealThreatPercent`(50)%를, 치유 대상을 어그로 표에 가진 `HealThreatRange`(20) 안 몬스터에게 치유자의 위협으로 더한다.
- `TauntMs`가 있는 스킬은 시전자를 표 맨 위로 올리고 그 시간 동안 대상으로 고정한다. 보스와 복귀 중인 몬스터는 도발되지 않는다.

### 7-3. 밀치기, 끌어당기기, 속박

- `KnockbackDistance` 양수는 밀어내고 음수는 끌어당긴다(기준점은 Area면 중심, 아니면 시전자).
- 장애물에서 멈추고, 끌어당기기는 `PullStopDistance`(1.0)에서 멈춘다. 보스는 면역이다.
- `Root` 상태는 이동만 막는다. 쫓던 몬스터는 포기하거나 집으로 순간이동하지 않고 풀릴 때까지 기다린다.

### 7-4. 경험치와 레벨

| 항목 | 내용 |
|---|---|
| 데이터 | `Level` 표(Hero.xlsx: 레벨별 `ExpToNext`, 능력치 배율 `StatPercent`. 레벨 1은 100, 마지막 레벨은 `ExpToNext` 0)와 `MonsterExp` 표(Monster.xlsx: 몬스터별 처치 경험치) |
| 획득 | 처치자(플레이어)가 얻는다. 소환 몬스터는 주지 않는다. 필요량을 채우면 레벨이 오른다(한 번에 여러 레벨 가능). 최대 레벨에서는 쌓지 않는다 |
| 레벨 업 | MaxHp/MaxMp/Attack/Defense를 `StatPercent`만큼 곱해 다시 계산하고 체력/MP를 가득 채운다. 주변에는 `ZcHealNotify`로 새 최대 체력을 알린다 |
| 통지 | 본인에게 `ZcExpNotify`(2032: level, flags, exp, expToNext, gained)를 입장 때와 경험치를 얻을 때마다 보낸다 |
| 표시 | 화면 왼쪽 위의 영웅/판다 경험치바는 왼쪽 끝에 초상 원판, 오른쪽 끝에 같은 모양의 레벨 원판(숫자는 원 폭에 맞는 크기로 줄여 그리고, 숫자와 LV 글자는 숨 쉬듯 일렁이는 금빛 번짐이 있으며 몇 초에 한 번 반짝임이 스친다)을 두고 막대는 두 원판의 중심 사이에 있다. 영웅 초상은 `Assets/heroicons/hero_<번호>.png`(128px)이며 없으면 3D 모델을 정면으로 한 번 그려 머리·어깨를 잘라 저장한다(`HeroIcons`). 판다 초상은 `Assets/petticons/portrait_<단계>.png`(160px, 테두리 없는 얼굴)이고, 판다 창은 같은 폴더의 `pet_<단계>.png`(160px, 별 개수만큼 별이 박힌 테두리 카드)를 쓴다. 단계 1~5 = 흑백/초록/파랑 수정/보라 하트/금 왕관이며 `Tools/make_pet_icons_from_art.py` 가 그려 온 그림 두 벌(카드, 얼굴)에서 만든다(배경은 투명). 초상이 없으면 카드로 대신한다. 월드맵이 열려 있는 동안 퀘스트 추적창은 숨긴다 |
| 저장 | 레벨/경험치는 체력/MP/가방과 함께 `PlayerState`로 저장돼 존 이동·재접속에서 이어진다. 복원 때 저장된 레벨이 최대 레벨을 넘으면 최대 레벨로, 경험치가 필요량 이상이면 필요량 직전으로 보정한다 |
| 표가 없으면 | 레벨/경험치 기능이 꺼진다(레벨 1 고정, 패킷 없음) |

### 7-5. 재화(골드)

| 항목 | 내용 |
|---|---|
| 데이터 | `Currency` 표(Hero.xlsx: 재화 ID, 이름, 보유 상한 `MaxAmount`, 선택 열 `Paid`)와 `MonsterCurrency` 표(Monster.xlsx: 몬스터별 재화, `MinAmount`~`MaxAmount`, `ChancePermille`) |
| 획득 | 처치자(플레이어)가 줄마다 확률을 굴려 범위 안의 수량을 받는다(한 몬스터가 여러 재화를 줄 수 있다, 소환 몬스터는 주지 않는다). 보유 상한을 넘는 만큼은 버린다 |
| 보관 | 플레이어 지갑(재화 ID → 양, 최대 `PlayerState.MaxCurrencies`=4종). `PlayerState`로 저장돼 존 이동·재접속에서 이어진다. 복원 때 표에서 사라진 재화는 버리고, 상한이 줄었으면 상한으로 보정한다 |
| 통지 | 본인에게 `ZcCurrencyNotify`(2033: currencyId, amount, gained)를 입장 때 정의된 재화마다 하나씩(gained 0), 얻을 때마다 보낸다 |
| 표가 없으면 | 재화 기능이 꺼진다 |
| 샘플 데이터 | 골드(ID 1). 일반 몬스터는 800‰, 보스는 1000‰로 경험치의 50~100%를 준다 |

### 7-6. 드롭과 줍기

- 드롭은 `Monster.xlsx`의 `DropGroup` 시트(`DropGroup.json`)가 정한다. `Monster` 표의 `DropGroupId`가 그룹 하나를 가리키고(비우면 드롭 없음) 같은 그룹을 여러 몬스터가 같이 쓴다. 행의 `Kind`가 종류다.
  - `1` 택일 아이템(`RefId` = 아이템 번호): 한 번의 사망에 그룹의 택일 행 중 최대 하나만 떨어진다. `ChancePermille`는 1000 중 구간이고, 합은 1000 이하이며 모자란 만큼은 아무것도 안 떨어진다. HP/MP 물약과 순간이동 캡슐이 여기에 있어 "없거나, 셋 중 하나만 1개"가 된다.
  - `2` 독립 아이템: 행마다 따로 `ChancePermille`로 `Rolls`번 굴린다(판다 대나무, 퀘스트 재료, 귀환 주문서처럼 택일과 따로 떨어지는 것).
  - `3` 장비(`RefId` = 부위 0~4 또는 255, `Tier` 1~6), `4` 장신구(`RefId` = 종류 0~5 또는 255, `Tier` 1~6): 택일/독립 아이템과 따로 굴리므로 같이 떨어질 수 있다(7-17의 장비/장신구 처치 보상).
  - 로드할 때 행 범위, 종류별 규칙, 택일 합계 1000 이하, 존재하는 그룹/몬스터 참조를 검사한다.
- 아이템은 죽을 때 지면 아이템 엔티티가 된다(`ItemIds.Base` 대역, 스폰 통지의 entityType=3, templateId=아이템 ID, hp=maxHp=수량).
- 처치자(플레이어)가 `DropOwnerMs` 동안 먼저 줍고, `DropLifetimeMs`가 지나면 사라진다. 존당 `MaxGroundItems`가 상한이고 소환 몬스터는 드롭하지 않는다.
- 가방(`Inventory`)은 존 서버 메모리에 있다가 존을 떠날 때 Gateway로 넘어가 저장된다(종류당 `MaxItemStack`). 칸 수(`Inventory.Capacity`)는 캐릭터의 가방 확장 단계가 정한다(7-17의 '가방 확장').

### 7-7. 채팅

| 항목 | 내용 |
|---|---|
| 채널 | **Say**(내 시야 안 + 본인), **Zone**(존 전체, 플레이어마다 `ChatZoneCooldownMs` 쿨다운), **Whisper**(같은 존의 `targetId` + 본인 에코) |
| 본문 | 고정 128바이트 UTF-8 필드(한글 약 42자). 앞뒤 공백을 자른다 |
| 거부 | 비었거나, 제어/서식 문자(줄바꿈, 제로 폭 공백, 방향 전환)가 있거나, 대체 문자(잘못된 UTF-8)가 있으면 `InvalidText` |
| 안전 | 검증한 문자열을 다시 인코딩해 보내므로 클라이언트 바이트를 그대로 퍼뜨리지 않는다. 귓속말 대상이 없거나 자기 자신이거나 몬스터 ID여도 같은 `NoTarget`이라 존재 여부가 새지 않는다 |
| 제한 | 형식 위반(없는 채널, 잘못된 본문)은 위반 점수도 올린다. 종류별 빈도 제한 2/s(버스트 5). 보낸 사람 이름은 싣지 않는다(`senderId`만) |
| 없는 것 | 존을 넘는 채팅(월드/길드/파티), 차단, 금칙어 |

### 7-8. PvP와 결투

**존별 규칙**은 `GameData/ZoneRule.json`(World.xlsx의 `ZoneRule` 시트)에 둔다.

| 키 | 의미 |
|---|---|
| `ZoneId` | 존 번호 |
| `AllowPvp` | 켜진 존은 누구나 서로 공격할 수 있다(자유 PvP). 꺼진 존은 결투로만 싸운다 |
| `AllowDuel` | 꺼진 존은 결투 신청을 `RejectNotAllowed`로 거부한다 |
| `Terrain` | 0이 아니면 그 존 번호의 장애물(Block)을 쓴다 |
| `MinLevel` | 입장할 수 있는 최소 영웅 레벨(0이면 제한 없음). 7-20 참고 |
| `AllMonsterCount`, `AllBossCount` | 0이 아니면 Monster 표의 일반 몬스터/Boss 표의 보스를 모두 그 마릿수씩 칸을 나눠 세운다. 시험장(존 0)은 3과 1이라 Spawn 표에 행이 없다. 칸 배치는 `ZoneServer/AllSpawnLayout.cs`와 뷰어 `GameData`가 같은 규칙으로 계산한다 |

- 행이 없는 존은 `zoneserver_config.json`의 `AllowPvp`(기본 꺼짐)/`AllowDuel`(기본 켜짐)을 쓴다. 형식이 틀리거나 같은 존의 행이 둘이면 그 존 서버는 구동하지 않는다.
- 규칙은 존 서버를 시작할 때 한 번 읽으므로, 바꾸면 그 존 서버를 다시 시작한다.
- 입장 직후 본인에게 `ZcDuelNotify(ZoneRules)`로 규칙을 알린다(`RemainMs` 비트 1 = 자유 PvP, 2 = 결투 가능).
- `AllowPvp`와 `AllowDuel`을 둘 다 끄면 플레이어끼리 싸울 수 없는 **안전 존**이다(몬스터 전투는 그대로).
- 현재 데이터: 존 1은 안전 존, 존 0(시험장)과 존 2는 결투만.

**결투 흐름** (`ZcDuelReq` 2030, 서버는 본인과 상대에게만 `ZcDuelNotify` 2031)

| 단계 | 내용 |
|---|---|
| 신청 | 상대가 `DuelRequestRange`(40) 이내여야 한다. 15초 안에 응답이 없으면 만료된다 |
| 응답 | 수락/거절(신청자 ID), 취소(Cancel) |
| 시작 | 수락하면 3초 카운트다운 뒤 시작한다. 시작부터 끝까지 서로만 `CanAttack`이 참이다(기본 공격과 스킬 범위 공격이 같은 판정을 거치므로 피해·사거리·무적 처리는 몬스터 전투와 같다) |
| 종료 | 한쪽이 쓰러짐(승자 통지), 기권, 상대가 존을 떠남, `DuelLeaveRange`(120) 밖으로 멀어짐, 제한 5분 경과 |
| 제약 | 한 명은 동시에 결투/신청 하나만 가질 수 있다. 쓰러진 쪽은 기존 부활 정책을 따른다. 결투 요청은 종류별 빈도 제한 2/s(버스트 4) |

패킷은 Packet.xlsx가 아니라 `DuelPackets.cs`에 손으로 썼다.

### 7-9. 몬스터 기본 공격

- 몬스터는 기본 공격을 바로 넣지 않고 **예비 동작(시전)**을 거친다.
  - 일반 몬스터: 공격 간격의 30%(250~450ms) 준비한 뒤 한 명을 공격한다.
  - 보스: 700ms 준비한 뒤 앞쪽 부채꼴(110도) 안의 최대 6명을 때리고 1.5 밀어낸다.
- 준비 중에 대상이 사거리 밖으로 피하면 빗나간다.
- 클라이언트에는 `ZcSkillCastNotify`/`ZcSkillNotify`로 전해지며, 스킬 ID는 90000 + 몬스터 ID(데이터 표에 없는 가상 스킬)다.
- 선공 시야(`AggroRange`)는 몬스터 표에서 정한다. `MonsterSystemConfig.BasicAttackWindup`을 끄면 즉시 공격한다.

### 7-10. 스킬 개방, 구매, 장착

영웅이 배울 수 있는 스킬(영웅당 최대 8)과 조건은 `HeroSkill` 표(Hero.xlsx)가 정한다. 칸은 8개다.

| 칸 | 종류 | 규칙 |
|---|---|---|
| 1~6 | **고정 칸** | `Price` 0, `Slot` 1~6인 스킬이 `UnlockLevel`에 이르면 자동 지급되어 그 칸에 들어간다. 옮기거나 뺄 수 없다 |
| 7, 8 | **상점 칸** | `Price`>0(`PriceCurrencyId` 필수), `Slot` 0인 스킬을 `UnlockLevel` 이상에서 사서, 레벨로 열린 칸(`SkillRules.ShopSlotUnlockLevels`, 현재 25/35)에 끼운다. 구매하면 열려 있는 빈 상점 칸에 바로 장착되고, 해제하거나 두 칸을 맞바꿀 수 있다 |

- 같은 고정 칸을 둘이 쓰거나 상점 스킬에 고정 칸이 있으면 로드에 실패한다.
- 보유 스킬과 장착 칸은 `ZonePlayer.Skills`(스킬 ID → 칸, 0은 장착 안 함)에 있고, `PlayerState.Skills`/`PlayerStateWire`의 스킬 블록/`player_skill` 표로 저장·복원된다. 복원 때 무료 스킬은 표대로 다시 지급하고, 상점 스킬의 칸은 열려 있고 겹치지 않을 때만 유지한다.
- **장착 중인 스킬만 시전할 수 있다.** 장착하지 않은 스킬의 `ZcSkillReq`는 `UnknownSkill`로 거부한다.
- 구매는 사망 → 보유 → 무료 스킬 → 레벨 → 재화 순으로 검사한다. 성공하면 재화를 깎고 현황·재화 통지를 보낸 뒤 바로 Gateway로 상태를 저장한다.
- 존 서버는 `Currency` 표에 있는(몬스터 보상으로 얻는) 재화만 쓴다. 결제로 얻는 유료 재화는 존이 바꾸지 않고, 계정 단위 지갑과 거래 장부를 가진 Gateway/DB 트랜잭션으로만 다룰 예정이다.

| 패킷 | 내용 |
|---|---|
| `ZcSkillBookNotify` (2036) | 보유 현황, 칸, 상점 칸 7/8이 열리는 레벨 |
| `ZcSkillBuyReq` (2037) | 구매 요청 |
| `ZcSkillEquipReq` (2038) | 장착 요청 (칸 0은 해제) |
| `ZcSkillOpResNotify` (2039) | 결과 사유 (고정 칸/칸 잠김 포함) |

### 7-11. 전투력

능력치를 가중치로 합쳐 하나의 숫자로 보여 주는 **표시/비교용 값**이며 전투 계산에는 쓰지 않는다(`CombatPowerData`).

```
전투력 = 초당 공격력(공격력 × 1000 / 공격 간격) × OffenseWeight
       + 방어력 × DefenseWeight
       + 최대 체력 × MaxHpWeight
       + 최대 MP × MaxMpWeight
       + (체력 회복 + MP 회복) × RegenWeight
       + 보유 스킬 수 × SkillWeight
```

소수 아래는 버리고 uint 범위로 묶는다.

| 항목 | 내용 |
|---|---|
| 입력 | 레벨 배율이 적용된 기본 능력치(`CombatStats`)와 보유 스킬 수(장착 여부와 무관). 상태 효과(버프/디버프)와 보호막은 넣지 않아 전투 중에 값이 흔들리지 않는다 |
| 가중치 | `GameData/CombatPower.json`(손으로 쓴 JSON 객체 하나. 엑셀 표가 아니므로 XlsxConverter가 건드리지 않는다). 적은 키만 바뀌고 나머지는 기본값(10/5/1/0.5/2/20) |
| 파일 검사 | 파일이 없으면 기본 가중치로 구동한다(Info 로그). 모르는 키, 숫자가 아닌 값, 범위(0~1,000,000) 밖의 값이면 구동하지 않는다 |
| 통지 | 입장 때(항상), 레벨 업 때(능력치와 새 무료 스킬이 반영된 뒤 한 번), 스킬 구매 때 다시 계산해 값이 바뀌었을 때만 본인에게 `ZcCombatPowerNotify`(2043: 전투력 u32)를 보낸다 |
| 뷰어 | 경험치바 아래 전투력 알약(값이 오르면 반짝이며, 누르면 영웅 창의 전투력 탭이 열린다), 정보 패널의 영웅 줄, 영웅 정보 창. 값이 바뀌면 숫자를 0.7초 동안 세어 올리고(내려가도 같다) 알약 아래에 `▲ +N` / `▼ -N`을 2.6초 보인다. 2초 안에 이어진 변화는 한 덩어리로 합친다(레벨 업 뒤 판다 보정 등). 처음 받은 값은 연출하지 않는다 |
| 미리보기 | 판다 창이 열려 있으면 `ZcPowerPreviewReq`(2073: 종류 u8, 지금은 1 = 판다)를 보내고 서버가 `ZcPowerPreviewRes`(2074, `PowerPreviewPackets.cs`)로 가진 판다마다 "지금 장착하면"(`EquipDelta`)과 "장착한 채 한 레벨 오르면"(`LevelDelta`)의 전투력 변화(부호 있는 i32)와 지금 값을 돌려준다. 입력만 바꿔 `StatsFor` → `CombatPowerData.Calculate`로 구하므로 실제로 바꿨을 때의 변화와 같다(시험이 장착/레벨 업 뒤의 실제 값과 맞춰 본다). 내 캐릭터만 읽는 읽기 전용이라 관리 명령(`AdminCommands`)과 무관하게 답하고, 사망 중에도 된다. 뷰어는 전투력이나 판다 현황이 바뀐 뒤 0.4초에 한 번 넘지 않게 다시 묻는다. 판다 카드는 장착 중이면 "다음 레벨 전투력", 보유만 하면 "장착 시 전투력"을 초록 ▲ / 빨강 ▼로 보이고, 최대 레벨/미보유/응답 전에는 줄을 그리지 않는다 |
| 비교 | 랭킹/입장 조건 같은 비교에는 서버의 `ZonePlayer.CombatPower`를 쓴다 |
| 계산 과정 | `CombatPowerData.Explain`이 항목별 점수(가중치를 곱한 값, 버리기 전)를 돌려주고 `Calculate`는 그 합이다. 입력 능력치는 `BattleZone.StatsStaged`(레벨 배율 → 판다 보정 → 장비 보너스 → 계급 보너스)가 만들며, 실제 경로(`HeroStatsOf`)와 관리 도구의 전투력 시험이 같은 함수를 쓴다 |

### 7-11-1. 전투력 창 (뷰어, 유저용)

`PowerView`(영웅 창의 "전투력" 탭의 내용이며, 재화 알약 오른쪽의 전투력 알약을 누르면 그 탭이 열린다. 단독 창 `PowerWindow`는 같은 내용을 감싼 것으로 화면에서는 쓰지 않는다)는 "얼마나 강해졌는지"를 보여 주는 읽기 전용 창이다. 관리 창의 "시험" 탭(입력을 바꿔 보는 도구)과는 다른 창이다.

| 구역 | 내용 |
|---|---|
| 머리 | 영웅 이름, 레벨, 전투력 |
| 출처별 전투력 | 기본, 레벨, 판다, 장비, 계급, 스킬이 전투력에서 차지하는 몫을 쌓은 막대와 범례(값, 비율) |
| 항목별 기여 | 공격, 방어, 체력, MP, 회복, 스킬 점수의 몫(같은 모양) |
| 강해지는 길 | 지금 하면 전투력이 오르는 길을 오르는 양이 큰 순서로 최대 5개: 영웅 레벨 업, 장착한 판다 레벨 업, 가진 다른 판다 장착, 다음 계급 진급. 줄마다 필요한 것(남은 경험치, 진급에 모자란 레벨/공적)을 붙인다 |

- 서버: `ZcPowerInfoReq`(2075)/`ZcPowerInfoRes`(2076, `PowerInfoPackets.cs`, 124바이트). 내 캐릭터만 읽는 읽기 전용이라 `AdminCommands`와 무관하게 항상 답한다. 응답은 지금 전투력, 단계별 전투력 5개(기본, + 레벨 배율, + 판다, + 장비, + 계급 = 최종. `StatsStaged`의 단계와 같고 스킬 점수는 뺀 값), 항목별 점수 6개와 길(종류, 번호, 증가량)을 담는다. 단계 값끼리 빼면 그 단계가 준 몫이 되고, 스킬 몫은 `지금 - 최종 단계`라 합이 지금 전투력과 같다.
- 길의 증가량은 "그것만 바꿨을 때" 같은 식(`StatsFor` → `CombatPowerData.Calculate`)으로 구하므로 실제로 했을 때의 변화와 같다(시험이 레벨/계급/판다 레벨을 실제로 올린 뒤의 값과 맞춰 본다). 단, 레벨 업 때 새로 받는 무료 스킬의 점수는 예측에 넣지 않는다. 오르지 않는 길(같거나 낮아지는 것)은 담지 않는다. 장비는 얻는 경로가 생기면 같은 방식으로 길에 더한다.
- 뷰어: 창이 열려 있을 때 전투력이나 판다/계급 현황이 바뀌면 다시 묻는다(0.4초에 한 번 이하). 길에 붙는 설명(남은 경험치, 진급 조건 충족 여부)은 내가 가진 값(경험치, 공적, 판다 현황, 계급 표)으로 만들고, 같은 입력이면 지난 글자를 그대로 쓴다.
- 전투력 시험(`ZcCombatSimReq`, 2071)의 `UseCurrent`(내 현재 값만 보기)도 관리 명령과 무관하게 답한다. 입력을 바꿔 보는 시험은 계속 `AdminCommands`가 켜져 있어야 한다. 관리 창의 탭 이름은 "시험"이다.

### 7-12. 영웅 정보 창 (뷰어)

`HeroWindow`(기본 키 `C`, 오른쪽 위 독의 "영웅" 단추)는 읽기 전용 창이며 위쪽 탭이 셋이다: **일반**(아래 표의 영웅 정보), **장비**(부위 슬롯 5칸. 슬롯을 누르면 그 부위의 입은 장비 이름·능력치 보너스·다음 단계 보너스가 보이고, 아래에 입은 장비 전체의 합이 나온다, 7-24), **전투력**(7-11-1의 전투력 창 내용). 전투력 알약은 이 창을 전투력 탭으로 연다(그 탭이 이미 열려 있으면 닫는다). 독에는 전투력 단추를 두지 않는다.

| 표시 | 내용 |
|---|---|
| 기본 | 이름, 레벨, 경험치 막대, 전투력, 체력/MP |
| 능력치 | 공격력, 방어력, 공격 속도, 초당 공격력, 사거리, 이동 속도, 체력·MP 회복 |
| 스킬 | 보유 스킬(장착 칸 순서, 마우스를 올리면 스킬 정보) |
| 통계 | 이번 접속의 처치/사망/준 피해/받은 피해 |

- 능력치는 서버가 입장 때와 레벨 업 때 본인에게 보내는 `ZcHeroStatsNotify`(2044, 40바이트)로 받는다: 최대 체력/MP, 공격력, 방어력, 체력/MP 회복(i32), 공격 간격(u32 ms), 사거리/이동 속도(f32).
- 값은 `CombatStats`와 영웅 이동 속도를 그대로 담는다(레벨 배율 적용, 버프 제외 = 전투력의 입력과 같은 값).
- 이 패킷을 받기 전에는 데이터 표의 영웅 기본값을 보이며 "서버 값 대기 중"을 표시한다.
- 체력/MP 현재값과 경험치는 기존 통지(스폰/상태/`ZcExpNotify`)를 읽는다.

### 7-13. 소모품(물약)

**데이터**: `Consumable` 표(Hero.xlsx)

| 열 | 의미 |
|---|---|
| 아이템 ID, 이름 | 식별 |
| `HpHeal`, `MpHeal` | 즉시 회복량 |
| `StatusId` | 본인에게 거는 상태 효과 |
| `CooldownMs` | 재사용 대기 |
| `CooldownGroup` | 대기를 나누는 그룹. 0이면 그 아이템만. 같은 그룹의 소모품은 대기를 공유하며 `CooldownMs`도 같아야 한다 |

**사용 요청** `ZcItemUseReq`(2040)

- 검사 순서: 사망 → 정의 → 보유 → 재사용 대기 → 효과 유무.
- 통과하면 수량을 하나 빼고, 체력(`Heal`, 치유 위협 없음)·MP(`RestoreMp`)를 회복하고, 상태 효과를 본인에게 건 뒤 재사용 대기를 기록한다.
- 거부되면(`ItemUseResult`: NotUsable/NotOwned/Cooldown/Dead/NoEffect) 수량도 재사용 대기도 건드리지 않는다.
- 체력/MP가 가득이고 거는 상태 효과도 없으면 `NoEffect`로 거부해 물약을 낭비하지 않게 한다.
- 수량은 가방과 함께 저장된다. 표가 없으면 소모품 기능이 꺼진다(모든 사용 요청이 NotUsable).
- **칸 없음(`NoSlot`)**: 소모품 표(Hero.xlsx Consumable의 `NoSlot:bool?`)에서 1로 둔 소모품(일반 체력 물약 1001, 일반 마나 물약 1002)은 가방 칸을 차지하지 않는다. `Inventory.NoSlot`(존이 플레이어를 만들 때 소모품 표로 연결하는 판정)이 참인 아이템은 `TryAdd`/`CanAddAll`/우편 수령/상점/줍기/보상 지급이 모두 같은 `Inventory` 함수를 거치므로 칸 계산에서 빠지고(`SlotCount`에도 세지 않는다) 가방이 가득해도 들어간다. 한 종류의 수량 상한(`MaxItemStack`)은 그대로다. 재료/순간이동 캡슐과는 같이 쓸 수 없고, 종류 수는 `ConsumableData.MaxNoSlot`(8) 이하여야 한다. 저장 상태와 가방 통지는 가방 끝 칸 수(42)에 이 여유 자리(`PlayerState.NoSlotReserve` = 8)를 더한 50종까지 담는다(고급 물약은 칸을 쓴다).

**통지**: 본인에게 `ZcItemUseResNotify`(2041: 결과, 아이템, 남은 수량, 그룹, 대기 시간. Cooldown 거부면 남은 시간)와 입장 때 가방 전체 `ZcInventoryNotify`(2042)를 보낸다. 회복/상태 효과는 기존 통지(`ZcHealNotify`/`ZcStatusNotify`/`ZcStatNotify`)로 나간다.

**샘플 데이터** (일반/고급 두 등급)

| 아이템 | 효과 | 그룹 |
|---|---|---|
| 체력 물약 1001 | 즉시 100 회복 + 5초간 매초 지속 회복(Status 18) | 1 |
| 고급 체력 물약 1003 | 즉시 400 회복 + 8초간 지속 회복(Status 19) | 1 |
| 마나 물약 1002 | 200 회복 | 2 (대기 1초) |
| 고급 마나 물약 1005 | 800 회복 + 5초간 공격력 +20%(Status 17) | 2 (대기 1초) |

**뷰어**

- 단축키와 자동 사용 모두 `PotionBar`의 쓰는 순서 정책(일반 먼저 / 고급 먼저 / 위급할 때(최대치의 25% 이하)만 고급)을 따른다.
- 환경설정의 '아이템' 탭에서 체력·마나 물약 자동 사용을 각각 켜고 끄며 기준(최대치의 10~90%)을 정하고, 가까운 아이템 자동 줍기도 여기서 켜고 끈다. 순간이동 캡슐에는 자동 사용 설정이 없다(유저가 직접 누를 때만 쓴다).
- 자동 사용은 기준 이하일 때 같은 요청을 0.7초 이상 간격으로만 보내고, 물약이 없으면 한 번만 알린다(수량/재사용 대기/효과 검사는 서버가 한다).

### 7-14. 시험장 지형 치트

뷰어에서 시험장(존 0)에 있을 때 `F6`(Shift+F6은 이전)을 누르면 자동 전투가 켜지고 지형 1~10이 차례로 바뀐다.

- 서버에 붙었으면 `ZcTerrainReq`(2034)가 존 0 서버로 가서 장애물 맵(`Block.json`의 그 존 번호 행)을 바꾸고(충돌/경로 모두), 존 전원에게 `ZcTerrainNotify`(2035)를 보내 화면이 같은 지형으로 바뀐다.
- 새 장애물 안에 있던 플레이어/몬스터는 가장 가까운 빈자리로 옮겨진다. 바뀐 뒤에 입장한 플레이어도 입장 때 현재 지형을 받는다.
- **존 0 서버만** 켜지며(`ZoneServerMain`이 `TerrainLoader`를 연결) 다른 존은 요청을 무시한다.
- 바꾼 지형은 존 서버를 다시 시작하면 `ZoneRule.Terrain` 값으로 돌아간다.
- 두 패킷은 `Packet.xlsx`가 아닌 손으로 쓴 파일(`TerrainPackets.cs`, 뷰어의 `TerrainPacket.cs`)이다.

### 7-15. 요청 빈도 제한 (`RequestGuard`)

종류별(`RequestKind`) 토큰 버킷으로 넘치는 요청을 버리고 위반 점수를 쌓는다.

| 종류 | 초당 허용 | 버스트 |
|---|---|---|
| 이동 | 20 | 40 |
| 공격, 스킬 | 8 | 16 |
| 줍기 | 10 | 20 |
| 핑 | 2 | 6 |
| 스킬 구매/장착 | 4 | 8 |
| 소모품 사용 | 5 | 10 |
| 퀘스트 | 5 | 10 |
| 채팅 | 2 | 5 |
| 결투 | 2 | 4 |

- 점수가 `ViolationLimit`(60)에 이르면 `ZoneKickNotify(RateLimited)`로 존에서 내보낸다(초당 5점 감소).
- 비정상 값(NaN/Inf, 크기 부족)은 가중치가 크다.
- `RequestGuardEnabled=false`로 끈다.

### 7-16. 지표

`MetricsIntervalMs`(30000, 0이면 끔)마다 `[Metrics]` 한 줄을 남긴다.

- 인원, 몬스터, 지면 아이템 수
- 틱 평균/최대와 지연 구간 분포(1ms·2ms·5ms·10ms·25ms·50ms 경계)
- 수신, 송신, 중계, 팬아웃, 버린 요청, 비정상, 추방, 줍기 수

---

### 7-17. 레드 다이아와 상점

- 레드 다이아(`Currency` ID 3)는 결제와 무관한 일반 재화다. 얻는 곳은 업적, 출석 이벤트, 특정 단계 상품 같은 콘텐츠 보상이며 존 서버가 직접 더하고 뺀다(블루 다이아와 달리 결제 서버를 거치지 않는다).
- 퀘스트 보상(`QuestReward`의 `CurrencyId` 3)으로도 얻는다. 이정표가 되는 본편/서브 퀘스트(성장의 증거, 왕 슬라임 토벌, 아기 판다, 두 번째 땅, 두 번째 땅의 왕 슬라임, 하오에게 소식을, 든든한 동료, 희귀 장비, 상사 진급, 린/죽봉의 연작 마무리 등)에 한 번에 최대 50(대부분 10~30)씩 붙어 있고, 일일 퀘스트에는 없다. 시험이 모든 퀘스트의 레드 다이아 보상이 50 이하인지 확인한다.
- 판다 단계 구매(`PetTier`의 `PriceCurrencyId`/`Price`)는 골드(1)와 레드 다이아(3)를 존에서 받고, 블루 다이아(2)는 `PaidOnly`로 거절한다.
- 상점 상품은 `Shop` 표(`ShopData`)가 정한다: 아이템, 수량, 재화, 가격, 하루 구매 한도(0 = 무제한). 한도는 한국 표준시(KST) 날짜 기준으로 날이 바뀌면 다시 차고, 구매 기록은 `player_shop_buy`에 저장된다(`PlayerState` 상점 구매 블록).
- 구매 요청 `ZcShopBuyReq`(2051)는 가방 자리 확인 -> 재화 차감 -> 구매 기록 -> 알림 -> 저장 순으로 처리하고 결과를 `ZcShopBuyRes`(2052)로 돌려준다.
- 상태 통지: 입장하면 `ZcShopStateNotify`(2059)로 상품별 오늘 남은 구매 수와 산 패키지의 받은 보상 마스크를 보내고, 뷰어는 상점 창을 열 때 `ZcShopStateReq`(2058)로 다시 받는다.
- 패키지(`Package`/`PackageReward` 표, `ShopData.Package`): 캐릭터마다 한 번 산다(`PackageRecord`: 패키지 ID + 받은 보상 마스크, `player_package` 표, 최대 8개). 보상은 `Level` 0이면 구매 즉시, 아니면 영웅이 그 레벨에 닿았을 때 받는다. 보상 하나는 재화(`CurrencyId`) 또는 아이템(`ItemId`)이고 번호(`No`)가 마스크의 비트다. 구매 조건은 최소 레벨과 비유료 재화(골드/레드 다이아)이며 블루 다이아로는 살 수 없다.
- 패키지 요청 `ZcPackageReq`(2056: 구매/하나 받기/모두 받기)는 가방 자리를 한꺼번에 확인한 뒤 전부 지급하거나 전혀 지급하지 않고(재화 보상은 상한까지만 더한다), 결과를 `ZcPackageRes`(2057)로 돌려준다. 성공하면 바로 저장한다.
- **가방 확장**: 가방은 처음 `BaseInventorySlots`(24)칸이고, 레드 다이아(`BagExpandCurrencyId` = 3)를 내고 한 번에 `BagExpandSlots`(6)칸씩 `MaxInventorySlots`(42)칸까지 늘린다(24 -> 30 -> 36 -> 42, 모두 Definitions.xlsx 의 Const 표). n 번째 확장의 비용은 `BagExpandCostBase`(50) x n 이라 50/100/150(합계 300)이다. 규칙은 `BagRules`(`BagPackets.cs`)가 한곳에 둔다: 단계 n 의 칸 수는 `SlotsAt(n)`, 다음 비용은 `CostToNext(n)`(끝에서는 0).
  - 요청 `ZcBagExpandReq`(2089, 내용 없음) -> 사망 중 아님, 마지막 단계 아님, 재화 충분함을 검사하고 -> 재화 차감 -> 단계 +1(`ZonePlayer.SetBagStep`이 `Inventory.Capacity`를 함께 맞춘다) -> 즉시 저장 -> 결과 `ZcBagExpandRes`(2090: 결과, 단계, 칸 수, 다음 비용)와 재화/가방 현황 통지 순이다. 거부(`MaxStep`/`NotEnough`/`Dead`/`Unknown`)는 아무것도 바꾸지 않는다. 요청은 구매(`Purchase`) 묶음의 빈도 제한을 나눠 쓴다.
  - 단계(`PlayerState.BagStep`)는 캐릭터와 함께 저장된다. 상태 패킷에서는 계급 블록의 첫 바이트 뒤(`RankOffset + 1`)에 실리고(크기 불변, 범위를 벗어난 값은 `BagRules.Clamp`), DB 에는 `players.bag_step`(TINYINT UNSIGNED)으로 저장되며 지문의 플레이어 구역에 들어간다. 이 열이 없는 기존 DB는 `Schema/015_player_bag.sql`을 한 번 실행한다(기존 캐릭터는 0 = 24칸). 상태 패킷의 가방 구역과 `ZcInventoryNotify`(2042)는 최대 칸 수(42) + 칸 없음 여유(8) = 50종 크기로 고정이고, 가방 현황 헤더의 둘째 바이트가 단계다.
  - 입장 때 저장된 단계로 칸 수를 먼저 맞춘 뒤 아이템을 복원한다. 한 번 늘린 칸은 줄지 않는다.
  - 뷰어: 가방 창은 460x610(다른 키 큰 창보다 넓고 높다)에 칸 62px, 6열 x 7줄(42칸 = 끝까지 확장한 크기)이고 5줄만 보이며 나머지 줄은 마우스 휠로 넘긴다(격자 오른쪽에 위치 막대, 칸을 키보드로 고르면 그 줄이 보이도록 넘어간다). 처음 24칸은 4줄이라 넘길 일이 없다. 열린 칸 수까지만 쓸 수 있으며 나머지는 잠금 칸으로 보인다. 아래 줄의 `쓴칸/열린칸 확장` 단추를 누르면 비용과 늘어나는 칸 수를 보여 주는 확인창이 뜨고(재화가 모자라면 확인창 없이 부족하다고 알린다), 확인하면 서버에 요청한다. 끝까지 늘리면 단추는 칸 수만 보이고 눌리지 않는다. 열린 칸 수는 서버가 알려 준 단계(`WorldModel.BagStep`)가 정하며, 칸 없음 물약은 칸 격자 아래 '물약 보관' 줄(`UiPotionStrip`)에 "아이콘 수량" 칩으로 모이고(`UiBag.Potions`), 칩을 왼쪽/오른쪽으로 누르면 아이템 번호로 사용을 요청한다(`IItemUseBackend`). 격자 칸은 42 x 6줄에 맞춰 42px이다. 아이템 칸 그림은 `Assets/itemicons/item_<번호>.png`(128px, 투명 배경)가 있으면 그것을 먼저 쓰고(`ItemIcons`), 없으면 코드로 그린다(물약 1001/1002/1003/1005, 영웅/판다 경험치 물약 1101/1102, 귀환 주문서 1004, 순간이동 캡슐 1201, 강화 재료 1301~1312가 그림 파일이다). 바닥 아이템, 줍기 연출, 획득 알림도 같은 그림을 쓴다(`ItemGlyph.Draw`가 그림 파일을 먼저 보고, 없으면 코드로 그린다). 비용과 칸 수 규칙은 뷰어의 `BagRules`(`BagPacket.cs`)가 서버 값을 따라 미리 보여 준다.
- **출석 이벤트**(`Attendance`/`AttendanceReward` 표, Attendance.xlsx, `AttendanceData`): 현재 7일 둘, 15일 둘, 30일 하나로 다섯 이벤트가 있고(표는 최대 6개까지, 같은 일수가 여럿이어도 된다) 이벤트마다 캐릭터당 한 번 끝까지 받는다. 하루(KST 자정 기준)에 이벤트마다 한 번 출석하며 누적 일수라서 빠진 날이 있어도 일수는 줄지도 막히지도 않는다. 날(1~`Days`)마다 보상이 있고(재화 `CurrencyId` 또는 소모품 `ItemId` 중 하나를 `Count` 만큼, 유료가 아닌 재화만, 모든 날에 한 줄 이상), 레드 다이아 보상은 한 번에 50 이하다.
  - **자동 출석**: 입장할 때(`HandleEnter`) 오늘 출석할 수 있는 이벤트 전부에 서버가 먼저 출석해 준다(`AutoAttendance`, 그날 첫 접속). 같은 날 존을 옮기거나 다시 들어와도 `AlreadyToday`라서 두 번 받지 않으며, 우편함까지 가득이면 조용히 넘어가고 창에서 직접 출석할 수 있다. 결과(`ZcAttendanceRes`, `EventId` 0)는 요청 없이 오므로 뷰어는 로그/토스트로 알린다. `BattleZone.AutoCheckIn`으로 끌 수 있다.
  - 이벤트 머리글은 `Attendance` 표의 `Title` 열(비면 `Name`)이고 뷰어가 표에서 직접 읽어 창 위쪽에 보인다. `Name`은 탭 이름이다.
  - 요청 `ZcAttendanceReq`(2093, 이벤트 ID. 0 이면 오늘 출석할 수 있는 이벤트 전부) -> 사망 중 아님, 이벤트 있음, 오늘 할 수 있는 이벤트 있음을 검사하고 -> 아이템 보상이 가방에 다 안 들어가면 보상 전체를 우편(`MailKind.Item`, 30일 보관)으로 보내며(우편함도 가득이면 아무것도 바꾸지 않고 `MailFull`) -> 출석 기록 +1, 보상 지급 -> 즉시 저장 -> 결과 `ZcAttendanceRes`(2094)와 재화/가방/우편/현황 통지. 결과 코드는 `Ok`/`Unknown`/`Dead`/`AlreadyToday`/`Finished`/`MailFull`이다.
  - 보상 한 줄의 검증(재화/아이템 중 하나, 개수, 무료 재화와 상한, 소모품 존재, 가방 상한)은 성장/출석 표가 `RewardRules`(`GameCommon/ZoneCore`)를 함께 쓰고, 한 번에 주는 보상의 재화/아이템 합산은 존이 `RewardBundle`(재사용, 아이템은 들어온 순서)로 한다.
  - 아이템 보상의 "가방 -> 안 되면 우편" 규칙은 퀘스트와 출석이 `TryReserveItems`/`DeliverItems`(`BattleZone.Rewards.cs`)를 같이 쓴다. 재화는 가방 확장/상점/패키지/판다/스킬북이 `CheckSpend`(없는 재화, 유료 재화, 잔액 부족 판정)와 `SpendCurrency`(차감)를 같이 쓰고, 존 서버는 유료 재화를 차감하지 않는다. 표(Quest/Attendance/Package)가 없는 서버는 저장된 기록을 지우지 않고 `RecordKeep`으로 들고 있다가 그대로 돌려준다.
  - 데이터 검증: 퀘스트와 출석은 같은 날/같은 퀘스트 안에서 같은 아이템 보상의 합이 `MaxItemStack` 이하여야 하고, 퀘스트의 장비/장신구 보상은 장비/장신구 표가 실제로 줄 수 있는 것이어야 하며, 한 번에 채워지는 목표(대화/창 열기/지점 도달/지역 진입)의 수량은 1이어야 한다. 아이템 보상을 우편으로 보낼 때도 같은 아이템의 합이 `MaxItemStack`을 넘으면(받을 수 없는 우편이 되므로) 보내지 않고 실패로 돌려준다. 가방 상수는 `PlayerState.MaxItems >= MaxInventorySlots`이고 `(MaxInventorySlots - BaseInventorySlots)`가 `BagExpandSlots`로 나누어떨어져야 하며, 어긋나면 컴파일이 멈춘다(`BagRules`).
  - 현황 `ZcAttendanceNotify`(2092: 서버의 오늘 일 번호와 이벤트별 `EventId`/`DaysDone`/`LastDay`)는 입장할 때와 출석한 뒤에 오고, 뷰어는 출석 창을 열 때 `ZcAttendanceStateReq`(2091)로 다시 받는다. 요청은 `Purchase` 요청 묶음의 속도 제한을 쓴다. 이벤트 표가 없으면 기능이 꺼진다(현황도 보내지 않는다).
  - 기록(`AttendanceRecord`: 이벤트 ID, 누적 일수, 마지막 출석한 날)은 캐릭터와 함께 저장된다(`player_attendance` 표, 최대 6개(`PlayerState.MaxAttendance`), 스키마 `016_player_attendance.sql`). 상태 패킷에서는 퀘스트 블록 뒤 맨 끝의 출석 블록(`PlayerState.AttendanceBlockSize`)에 실리고, 지문은 구역 9(`Attendance`)다. 복원 때 표에 없는 이벤트의 기록은 버리고 일수는 이벤트의 총 일수로 맞춘다.
  - 패킷은 Packet.xlsx가 아니라 `AttendancePackets.cs`에 손으로 썼고(뷰어의 `AttendancePacket.cs`가 같은 레이아웃), 표 행은 `AttendanceRows.cs`다. 뷰어는 그날 첫 접속에서 자동 출석 결과가 오면(또는 받을 출석이 있으면) `AttendanceWindow`를 자동으로 한 번 띄우고, 도크의 [출석] 단추로도 연다. 창 위쪽 탭은 일수별(7일/15일/30일처럼 있는 것만)이고, 같은 일수의 이벤트가 여럿이면 그 탭 아래 서브탭에 이벤트 이름으로 나열된다. 날짜 칸, 진행 막대만 있고 출석 단추는 없다(열면 남은 이벤트 전부에 자동 출석 요청). 이벤트는 표가 정한다: 0개(기능 꺼짐, 탭 없음), 1~4개, 같은 일수가 여럿(7일 둘 + 30일 하나)도 가능하다.
- **성장 이벤트**(`Growth`/`GrowthReward` 표, `GrowthData`, `GrowthRows.cs`): 캐릭터마다 진행하는 목표형 이벤트다. 보상 한 줄은 목표 하나(`Cond` 1 = 누적 접속일, 2 = 레벨, `Target`)와 보상 하나(재화 `CurrencyId` 또는 소모품 `ItemId`, `Count`)이고 `No`(1~31)가 이벤트 안의 보상 번호다. 이벤트는 최대 6개가 동시에 진행되며(`PlayerState.MaxGrowth`), `Days` 가 0 이 아니면 그 일수 동안의 기간 이벤트, 0 이면 기간이 없는 상시 이벤트다. 현재 데이터는 7일 이벤트와 상시 이벤트 하나씩이다.
  - **시작과 접속일**: 캐릭터가 이벤트를 처음 본 입장 때(`TouchGrowth`) 기록(`GrowthRecord`: 이벤트 ID, 시작한 KST 일 번호, 누적 접속일, 마지막으로 센 날, 받은 보상 표시)이 만들어지고 그날이 1일째다. 접속일은 기간 안에서 KST 날마다 한 번만 오른다(입장할 때와 현황 요청 때 `GrowthRules.CanCountToday`로 판정하며, 빠진 날은 채우지 않는다). 기간은 시작한 날이 1일째이고 `Days` 일째가 마지막 날이다(`GrowthRules.IsClosed`/`DaysLeft`).
  - **목표 판정**: `GrowthRules.IsReached(cond, target, daysDone, level)`가 접속일/레벨 목표를 판정한다. 일일 미션과 업적도 같은 판정을 쓰도록 `GrowthRules`로 따로 두었다. `GrowthData.Validate`는 번호 1~31 중복 없음, 알려진 `Cond`, 접속일 목표 <= `Days`(기간 이벤트), 레벨 목표 <= 최대 레벨, 재화/아이템 중 정확히 하나, 유료 재화(블루 다이아) 금지, 재화 상한, 아이템이 소모품 표에 있음, 이벤트 안의 같은 아이템 합 <= `MaxItemStack`을 확인한다.
  - **받기**: 요청 `ZcGrowthReq`(2101, 이벤트 ID, 보상 번호. 0 이면 지금 받을 수 있는 전부) -> 사망 중 아님, 이벤트/보상 있음, 기간이 끝나지 않음, 목표를 채움, 아직 안 받음을 확인하고(`ClaimGrowth`) 재화는 바로 지급, 아이템은 가방에 넣는다. 가방이 가득하면 아이템은 우편으로 가고(`TryReserveItems`/`DeliverItems`, 결과의 `Mailed`), 우편함도 가득이면 `MailFull`로 아무것도 바꾸지 않는다. 결과 `ZcGrowthRes`(2102)는 코드(`GrowthResult`: Ok/Unknown/Dead/BadReward/AlreadyClaimed/NotYet/Closed/Nothing/MailFull)와 받은 개수를 알려 주고, 이어서 현황이 온다. 받기는 `RequestKind.Purchase` 요청 제한 그룹이다.
  - **기간 종료**: 기간이 끝난 이벤트는 받을 수 없다(`Closed`). 받지 못한 보상은 사라지며 늦게 접속해도 소급하거나 우편으로 정산해 주지 않는다. 접속일도 더 오르지 않는다. 뷰어는 끝난 이벤트의 받지 않은 보상 줄을 "기간 종료"로 보여 준다.
  - **현황** `ZcGrowthNotify`(2100: 서버의 오늘 일 번호와 이벤트별 시작일/접속일/마지막 날/받은 표시)는 입장할 때, 받은 뒤, 레벨이 오를 때(`SendExp`), 현황 요청(`ZcGrowthStateReq`, 2099) 때 온다. 레벨은 싣지 않는다(뷰어가 이미 안다). 존 서버는 유료 재화를 지급하지 못하므로 블루 다이아 보상은 표에 둘 수 없고, 골드와 레드 다이아는 된다.
  - 기록은 캐릭터와 함께 저장된다(`player_growth` 표, 스키마 `017_player_growth.sql`). 상태 패킷에서는 출석 블록 뒤 맨 끝의 성장 블록(`PlayerState.GrowthBlockSize`)에 실리고, 지문은 구역 10(`Growth`, 구역 수 13)이다. 복원 때 표에 없는 이벤트의 기록은 버리고 받은 표시는 표의 보상 번호로 줄이며 접속일은 상한으로 맞춘다. 성장 표가 없는 서버는 저장된 기록을 지우지 않고 그대로 돌려준다(`GrowthKeep`).
  - 패킷은 Packet.xlsx가 아니라 `GrowthPackets.cs`에 손으로 썼고(뷰어의 `GrowthPacket.cs`가 같은 레이아웃), 표 행은 `GrowthRows.cs`(`Growth.json`: Id/Name/Title/Desc/Days, `GrowthReward.json`: EventId/No/Cond/Target/CurrencyId/ItemId/Count)다. 뷰어는 표를 데이터에서 직접 읽어(`GrowthEventRow`) `GrowthWindow`의 이벤트 탭과 보상 줄을 만들고, 현황은 `ServerGrowthBackend`가 모델(`UiGrowth`)에 옮긴다. 도크의 [성장] 단추(2줄)에 지금 받을 수 있는 보상 수가 붉은 표시로 뜬다. 창은 이벤트 탭, 머리글 띠와 기간 딱지(남은 기간/상시/종료), 보상 줄(목표, 보상, 진행도, 받기/받음/미달성/기간 종료 딱지), 받은 보상 진행 막대, [모두 받기]로 이루어지고, 받을 수 있는 줄을 누르면 그 보상을 받는다.
- 경험치 물약: 영웅 경험치 물약(1101, `HeroExp`), 판다 경험치 물약(1102, `PetExp`). 최대 레벨이거나 장착한 판다가 없으면 `NoEffect`로 소모하지 않으며 재사용 대기 그룹 3을 함께 쓴다.
- 순간이동 캡슐(1201, `Teleport`): 다른 효과가 없는 소모품이고 `ZcItemUseReq`로는 쓸 수 없다(`NotUsable`). 유저가 직접 눌러야만 쓰며(자동 사용 없음) NPC나 보스 위치를 눌러 이동하는 중에 전투창의 캡슐 칸이나 이동 배너 아래 단추(`순간이동 ×N`, 지도에서 찍은 지점으로 가는 이동에는 없다)를 누르면 그 목적지로 뛴다. 이동 중이 아닐 때 칸을 누르면 안내만 나온다. 요청 `ZcTeleportReq`(2095, 종류 NPC/보스, 아이템, NPC 번호, 보스 위치)는 `RequestKind.Item` 으로 분류된다. 목적지는 서버가 정한다: NPC는 같은 존의 NPC 표 자리(차원의 문지기는 표에 없고 관문마다 뷰어가 세우므로, 번호 `0x40000000 + 존*16 + 관문 순번`에서 이 존의 ZoneLink 관문을 찾아 가장자리 중심에서 1.6 안쪽으로 계산한다), 보스는 요청 위치에서 60 이내로 가장 가까운 이 존의 보스 출현 위치이고, 그 둘레(NPC 2.4, 보스 2.0에서 시작해 넓혀 가며)에서 걸을 수 있는 자리를 찾아 `Teleport`한다. 사망, 보유, 재사용 대기(3초), 기절/속박 중(`Disabled`), 전투 중(`InCombat`, 때리거나 맞은 뒤 `AccessoryData.CombatLockMs`, 장신구 교체와 같은 기준), 목적지, 목적지가 20 안이면 거절(`TooClose`, 걸어가면 되는 거리), 설 자리 검사를 모두 통과해야 캡슐 한 개를 차감하고, 통과하지 못하면 수량과 재사용 대기를 건드리지 않는다. 결과 `ZcTeleportRes`(2096)가 온다. 캡슐은 상점에서 팔지 않고 몬스터 드롭(택일)으로만 얻는다. NPC/보스 위치를 눌러 이동을 시작하면 캡슐이 있어도 묻지 않고 걸어가며, 캡슐을 쓸지는 유저가 칸을 눌러 정한다.
- 뷰어의 전투 화면은 골드, 블루 다이아, 레드 다이아를 0이어도 항상 지갑 알약으로 보여 준다. 세 알약은 같은 너비(7자리 `9,999,999` 까지 한 줄)이고, 그보다 큰 값이면 그 알약만 넓어진다. 알약 안에는 숫자가 놓이는 어두운 홈이 있다.

### 7-18. 관리 도구 (치트)

재화/아이템 지급, 영웅·판다 레벨 변경, 계급/공적치 수정, 상점 구매 초기화, 전투력 계산 시험 같은 운영·시험용 기능이다. 서버 코드는 `BattleZone.Admin.cs` 한 파일에 모여 있다.

- 패킷: `ZcAdminReq`(2053, op/set/arg/value)와 `ZcAdminRes`(2054, op/result/value). `AdminPackets.cs`(서버)와 `AdminPacket.cs`(뷰어)는 손으로 쓴 파일이고 두 쪽 시험이 enum 값을 같이 고정한다.
- 캐릭터 이름(닉네임): 계정 저장소가 정한 이름을 Gateway가 로그인 때 기억했다가 존 입장마다 `ZoneCharName`(1102, charId + 이름 32바이트)으로 입장 요청 바로 앞에 존 서버에 보낸다(상태 복원 패킷과 같은 순서 규칙). 존 서버는 `ZonePlayer.Name`에 담고, 다른 플레이어가 그 플레이어를 보게 될 때(스폰 통지 바로 뒤) `ZcPlayerNameNotify`(2055, entityId + 이름 32바이트 + 계급 1바이트 + 여백 3, 48바이트)를 보낸다. 이름은 서버가 정하므로 클라이언트가 속일 수 없다. 두 패킷은 `PlayerNamePackets.cs`(서버)와 `PlayerNamePacket.cs`(뷰어)에 손으로 쓴 파일이다.
- 서버 설정 `AdminCommands`(`zoneserver_config.json`)가 켜져 있을 때만 동작한다. 기본값은 꺼짐이며, 꺼져 있으면 모든 요청이 `Disabled`로 거절된다. 실행한 명령은 Warning 로그로 남는다.
- 명령: 재화(더하기/빼기/지정), 아이템, 영웅 레벨·경험치, 판다 지급·레벨·경험치(`arg` = 단계, 0이면 장착한 판다), 계급(`Rank`, 9)·공적치(`Merit`, 10), 상점 구매 초기화. 값은 재화 최대치/아이템 최대 스택으로 잘리고(아주 큰 더하기도 넘치지 않는다), `set`은 0 이상만 받는다.
- 계급: `value` = 계급 번호를 지정한다(승급·강등 모두, 레벨/공적치 조건은 보지 않는다). `arg`의 1비트가 켜져 있으면 공적치도 그 계급의 필요치로 맞춘다. 번호가 표에 없거나 음수/255 초과면 `BadArg`, 계급표가 꺼져 있거나 바뀐 게 없으면 `NoEffect`. 진급 NPC와 같은 후처리(`ApplyRankChange`: 계급 통지, 주변 이름 방송, 영웅 능력치 재적용과 전투력 갱신, 저장)를 쓴다. 공적치는 지정하거나 더하며(0 미만이 되지 않고 uint 상한에서 멈춘다) 계급은 바꾸지 않는다.
- 능력치를 다시 계산하며 체력을 채우는 명령(영웅 레벨·경험치, 판다, 계급)은 사망 중에는 `Dead`로 거절한다. 재화/아이템/상점 초기화는 사망 중에도 된다. 저장은 성공한 명령마다 한 번이다.
- **전투력 시험**: `ZcCombatSimReq`(2071)/`ZcCombatSimRes`(2072, `CombatSimPackets.cs`)는 입력(레벨, 판다 단계/레벨, 계급, 부위별 장비 단계 5칸, 낀 장신구 종류/단계, 스킬 수)과 선택적 가중치 6개로 영웅 능력치를 단계별(기본 → 레벨 배율 → 판다 → 장비·장신구 → 계급)로 구하고 항목별 전투력을 돌려준다. 읽기 전용이라 캐릭터를 바꾸지 않고 사망 중에도 된다. `UseCurrent`이면 서버가 영웅의 현재 레벨/장착 판다 단계·레벨/계급/입은 장비/낀 장신구/보유 스킬 수와 서버 가중치를 입력으로 채우고, 응답은 실제로 쓴 입력과 가중치를 담아 돌려준다. 응답에는 서버 가중치와 실제 능력치로 낸 "지금" 항목도 같이 들어 있어 시험 결과와 나란히 비교한다(합계는 영웅이 받은 전투력과 같다). 요청의 가중치는 `CombatPowerData.Validate` 범위(0~1,000,000, 유한)를 지켜야 하고 그 요청에만 적용되는 임시 값이다(서버 가중치는 구동 뒤 바뀌지 않는다). 레벨(1~최대), 판다(단계 0 또는 표에 있는 단계 + 1~최대 레벨), 계급(표가 있으면 표 안, 없으면 0), 장비(부위마다 0 또는 장비표에 있는 단계), 장신구(단계 0 = 안 낌이며 이때 종류는 무시, 아니면 장신구표에 있는 칸), 스킬 수(최대 10000) 범위를 어기면 `BadArg`이다(장비/장신구 표가 꺼진 서버는 입은 것이 없어야 한다). 그래서 "이 장비/장신구를 가졌다면 전투력이 얼마인가"를 캐릭터를 바꾸지 않고 볼 수 있다("지금" 항목은 실제 입은 것 기준 그대로). 장비·장신구 단계는 두 보너스를 함께 더한 값이다. 발찌(이동 속도)와 부적/징표는 능력치를 바꾸지 않아 전투력이 그대로다.
- 아이템 ID는 가방이 ID만 담으므로 존재 여부를 검사하지 않는다(모르는 ID는 가방 칸을 차지한다).
- **서버 설정 보기**: `ZcServerInfoReq`(2097)/`ZcServerInfoRes`(2098, `ServerInfoPackets.cs`)는 클라이언트가 접속한 존 서버의 설정과 지금 상태를 읽기 전용으로 돌려준다: 서버 이름, 존 번호와 종류, 접속 인원/정원, 몬스터 수/최대, 입장 최소 레벨, 가동 시간, 서버 시각(UTC), 틱/몬스터 판단 간격, 부활 대기/무적, 메트릭 주기, 영역/AOI 칸 크기/시작 위치, 자유 PvP/결투/요청 빈도 제한 켜짐 여부. 비밀값(`AuthSecret`)과 서버 주소는 담지 않는다. 설정값은 `ZoneServerMain` 이 구동할 때 `BattleZone.RuntimeInfo` 에 넣고(`ZoneRuntimeInfo`), 인원/몬스터 수/가동 시간은 응답할 때 읽는다. 서버 설정이 드러나므로 `AdminCommands` 가 꺼져 있으면 `Disabled` 만 답하고, `RequestKind.Purchase` 묶음의 빈도 제한을 따른다. 뷰어의 관리 창 '서버 설정' 탭(`IUiServerInfoSource`)은 탭을 열 때와 보는 동안 2초마다 요청해 갱신하고 [새로 고침] 단추가 있다.
- **서버 목록 보기**: 클라이언트는 Gateway 에만 접속하고 존 서버로는 Gateway 가 중계하므로, 접속하는 모든 서버의 주소는 Gateway 가 알려 준다. `GwServerListReq`(28)/`GwServerListRes`(29, `ServerListPackets.cs`)는 Gateway 가 직접 답하며(존으로 중계하지 않는다) Gateway 의 클라이언트/존 포트(바인드 IP:포트), 접속 클라이언트 수/정원, 연결된 존 서버 수/정원, 가동 시간, 서버 시각, 계정 인증/존 서버 인증 켜짐 여부, 하트비트 제한, 클라이언트 초당 패킷 상한과, 연결된 존 서버(최대 12곳)마다 존 번호/종류/이름, 접속 인원/정원, 보고 인원, 마지막/최대 틱, 하트비트 경과, Gateway 가 본 주소(IP와 존 서버가 연결한 쪽 포트)를 읽기 전용으로 돌려준다. 존 서버는 접속을 받지 않고 Gateway 로 연결하므로 그 포트는 보낸 쪽 포트다. 주소가 드러나므로 Gateway 설정 `AdminCommands`(`gatewayserver_config.json`, 기본 꺼짐)가 꺼져 있으면 `Disabled`, 로그인(캐릭터 선택)을 마치지 않은 연결에는 `NotLoggedIn` 만 답한다. 비밀값(`AuthSecret`, `ZoneAuthSecret`)은 담지 않는다. 관리 창 '서버 설정' 탭 위쪽의 고르기 상자(`IUiServerListSource`)에 "게이트웨이 + 연결된 존 서버들"이 IP:포트와 함께 나오고(내가 들어간 존에는 '접속 중' 표시, 처음에는 그 존을 고른다), 고른 서버의 정보가 아래에 나온다. 내가 들어간 존은 위의 서버 설정 보기로 설정 전체를, 다른 존은 Gateway 가 아는 정보(주소, 인원, 틱, 하트비트)만 보인다. 목록은 서버 설정과 같은 주기로 갱신하며 새 결과가 와도 사용자가 고른 서버를 유지하고, 고른 존이 사라지면 접속한 존으로 돌아온다. Gateway 설정이 꺼져 있어도 존 서버의 `AdminCommands` 가 켜져 있으면 접속한 존의 설정은 그대로 보인다.
- 뷰어는 `AdminTool`(`GameViewer.json` 또는 `--admin`)이 켜져 있을 때만 오른쪽 위 단추 줄에 '관리' 단추를 보이고, 관리 창(영웅/재화/아이템/판다/기타/우편/시험/서버 설정 탭)에서 값을 단추로 정해 요청을 보낸다. 영웅 탭 위에는 레벨/경험치/계급/공적치의 현재값 카드가 있다. 아이템 탭에서 '장비' 분류를 고르면 부위 슬롯 5칸과 [지급](부위를 고르고 누를 때마다 낮은 단계부터 한 개씩), 가방, [장착] [해제]가 나온다. 영웅 탭은 '레벨 지정'/'경험치'/'계급'/'공적치' 모드이고, 계급 모드는 고르기 상자(번호, 이름, 필요 레벨/공적치)와 '공적치도 그 계급의 필요치로 맞춤'(기본 켬) 토글, 공적치 모드는 값/수량 칸의 [더하기] [지정]을 쓴다. 전투력 탭은 열 때 영웅의 현재 값(지금 전투력을 만든 레벨/판다/계급/입은 장비/낀 장신구/스킬 수/가중치)을 서버에서 받아 입력 칸의 기본값으로 채우고, 입력(18칸: 레벨, 판다 단계/레벨, 계급, 스킬 수, 가중치 6, 부위별 장비 단계 5, 장신구 종류/단계)을 고르고 값을 바꾸면(레벨/판다/계급/장비 단계/장신구처럼 값이 정해진 입력은 고르기 상자로, 스킬 수와 가중치는 숫자 칸으로 고른다. 장신구 종류는 뷰어의 장신구표에 있는 종류만 나온다) 200ms 간격으로 다시 계산해 항목별 점수(시험/지금/차이)와 단계별 능력치 표를 보여 준다. 가중치는 0.01 단위 정수 칸이며 서버 가중치와 다른 때만 덮어쓰기로 보낸다. [현재 값으로]는 입력과 가중치를 영웅의 값으로 되돌린다. 캐릭터에 적용하는 단추는 없다(실제로 바꾸려면 다른 탭을 쓴다). 재화/판다 탭은 데이터 표(Currency, PetTier, PetLevel)에 있는 재화/단계/레벨을 모두 단추(아이콘)로 늘어놓고, 고른 것에만 실행 단추가 켜진다. 결과는 창 아래에 글로 나온다.
- 단품 우편(`MailKind.Item`)의 보상은 아이템과 재화를 섞을 수 있다. 보상 번호에 `MailRecord.CurrencyFlag`(0x80000000) 비트가 켜져 있으면 나머지 비트가 재화 번호이고 수량이 금액이다(저장 글 `번호,수량`과 우편 패킷 모양은 그대로). 보낼 때 재화 수량은 1 이상 그 재화의 보유 상한 이하여야 하고(표에 없는 재화는 거절), 받을 때는 가방 공간을 아이템만 따져 먼저 보고(재화만 있는 우편은 가방이 가득해도 받는다) 아이템과 재화를 함께 지급한다(보유 상한을 넘는 금액은 버린다). 관리 창 우편 탭의 고르기 상자는 아이템 뒤에 '[재화] 골드/블루 다이아/레드 다이아'를 보여 주고, 같은 재화는 수량을 합치되 그 재화의 상한에서 멈춘다. 우편함 창은 왼쪽 목록(원형 아이콘 틀, 안 읽음 점, 남은 기간 — 3일 이하는 붉은 글씨, '첨부'/'수령' 칩, 선택 줄 금빛 막대, 빈 우편함 안내)과 오른쪽 상세(제목, 상태 칩 '미수령'/'수령 완료', 금빛 가름선, 보낸 사람이 쓴 글, '보상' 카드)로 이루어진다. 보상 카드는 줄마다 등급 테두리 아이콘 칸, 이름(등급 색, 재화는 금색), 수량을 보여 주고 마우스를 올리면 아이템 설명 말풍선이 뜬다. 패키지 우편은 패키지 이름 줄, '받으면 바로 지급' 구역, '레벨 보상 · 상점에서 받음' 구역(`Lv N` 표시)으로 나누고 패키지 설명은 글 쪽에 붙인다. 받은 우편은 줄이 흐려지고 ✓ 가 붙는다. 모델은 `UiMail.Message`(보낸 글)와 `UiMail.Rows`(`UiMailRow`: 구역 제목/보상/패키지 이름)를 가지며, 상세 줄이 없는 우편(로컬 시험 우편)은 첨부 목록(`Items`)으로 줄을 만든다. 이름은 데이터 표로 채운 아이템 카탈로그(`ItemCatalog`)에서 찾고, 같은 카탈로그를 월드 모델이 드랍 알림/지면 아이템 이름에도 쓴다(`WorldModel.UseCatalog`, 접속마다 `SyncData`가 지정).

### 7-19. 방어와 몬스터 스탯 설계
- **방어는 퍼센트다**: 피해 = 공격 × K / (K + 방어), `K = GameConsts.DefenseConstant`(Definitions.xlsx `Const` 시트, 200). 방어가 K와 같으면 피해가 절반이고, 아무리 높아도 피해가 0이 되지는 않는다(최소 `MinDamage`). 기본 공격(`FieldZoneBase.CalcDamage`), 스킬(`SkillRules.CalcSkillDamage`), 판다 공격이 모두 `SkillRules.Mitigate` 하나를 쓴다. 상태 효과의 Dot 피해는 방어를 받지 않는다. 뷰어 데모(`DemoDirector`)도 같은 식이다.
- 감산식이 아니므로 클래스 방어 차이가 피해를 0으로 만들지 못한다(레벨 50에서 전사 약 37%, 마법사 약 9% 감소).
- 몬스터마다 레벨 구간(존 z의 일반 몬스터 = 5z-4~5z, 보스는 존 평균+1)을 두고, 같은 레벨 영웅 스탯(기본 × Level.json StatPercent)을 기준으로 값을 산출한다.
- 방어 = 피해 감소율 5~25%(보스 30%)에 해당하는 값, HP = 영웅 평균 공격력 × (1-감소율) × 처치 타수(4.5+2.0r, 보스 70), 공격력 = 영웅 평균 HP / 영웅 사망 타수(21-3r, 보스 20; 레벨 8 미만은 완화) / (1-영웅 평균 감소율). r은 존 안에서의 순서(0~1).
- 경험치 = 해당 레벨 필요 경험치 / (10+5L) 마리 × (0.85+0.35r), 보스 ×8. 골드·드랍·리스폰·이동 속도는 그대로다.

### 7-20. 존 입장 최소 레벨
- `ZoneRule`의 `MinLevel`(World.xlsx `ZoneRule` 시트, 0이면 제한 없음). 시험장(존 0)과 존 1은 0이고, 존 2는 5이다. `ZoneRule` 에 없는 존은 제한이 없다.
- **Gateway가 먼저 거른다**: 입장 요청에서 보관 상태(`_states`, 저장소에서 읽은 것 포함)의 레벨을 보고 모자라면 `GatewayResult.LevelTooLow`로 거부한다. 보관 상태가 없는 새 캐릭터는 1레벨로 본다. 거부해도 보관 상태는 꺼내지 않으므로 잃지 않고, 존 점유도 잡지 않는다.
- **존 서버도 한 번 더 거른다**: `BattleZone.EntryMinLevel`보다 낮으면 `ZoneEnterResult.LevelTooLow`로 거부하며, 받아 둔 상태는 `ZoneStateSave`로 Gateway에 돌려보낸다(Gateway가 규칙 파일을 못 읽은 경우의 안전장치).
- Gateway는 `GameDataDir`의 `ZoneRule.json`을 시작할 때 한 번 읽고(`ZoneRuleFile`, 존 서버와 같은 읽기 코드), 바꾸면 다시 시작한다. 읽지 못하면 경고만 남기고 존 서버가 거른다.
- 뷰어: 존 변경 창에 존마다 필요 레벨을 보여 주고(모자라면 빨간 "Lv N 필요"), 서버에 붙은 실행은 모자라는 존을 고르면 이동하지 않고 로그를 남긴다. 서버가 거부하면 "레벨이 부족합니다"로 알린다. 데모(서버 없음)는 제한이 없다.

### 7-21. 맵 에디터와 맵 파일

- 맵 파일(`*.map.json`, `Game.MapCore`)은 세 층이다: 지면 타일(칸마다 타일 ID, `TileDef`로 색/스프라이트/차단 여부), 오브젝트(템플릿 이름 + 발밑 기준 월드 좌표 + 배율), 충돌(타일의 차단 + 칸별 추가 차단 + 템플릿이 가진 충돌 모양). 스폰 영역은 `Spawn.json` 한 줄과 같다.
- 좌표는 월드 X = 열 x `TileSize`, 월드 Y = 행 x `TileSize`로 서버의 Block.json/Spawn.json과 같은 월드 좌표다.
- 충돌 모양은 오브젝트 템플릿에 한 번만 정의한다(`Circle`: 중심 오프셋 + 반경, `Rect`: 왼쪽 아래 모서리 오프셋 + 너비/높이). 배치하면 위치와 배율이 적용되어 그대로 Block 행이 된다. 나무는 줄기 쪽 작은 원만 막아 수관 아래로 걸을 수 있다.
- 내보내기(`BlockExport`)는 오브젝트 충돌 -> 차단 타일 순이다. 차단 타일은 가로로 이어진 칸을 세로로 다시 합쳐 가장 적은 Rect로 만든다. 같은 입력은 항상 같은 출력이고, 두 번 내보내도 파일이 같다.
- 파일 바꿔 쓰기: `Block.json`/`Spawn.json`에서 이 존(`ZoneId`)의 행만 새 행으로 바꾼다. 다른 존의 행은 값과 순서 그대로이고, 새 행은 옛 행이 있던 자리(없으면 맨 끝)에 들어간다. 파일의 BOM과 끝 줄바꿈도 그대로다. 맵을 먼저 검증하고(없는 템플릿, 크기 불일치 등) 실패하면 파일을 건드리지 않는다. 존 0은 내보낼 수 없다.
- xlsx 내보내기(기본, `XlsxRows`): 기획 원본이 xlsx이고 시트 이름은 파일 전체에서 유일해야 하므로 `World.xlsx`의 `Block`/`Spawn` 시트에서 이 존의 행만 바꿔 쓴다. 쓴 뒤 XlsxConverter를 돌리면 json이 만들어진다. 외부 패키지 없이 zip + XML로 고치며, 고치는 시트만 다시 쓰고 나머지(다른 시트, 스타일)는 바이트 그대로다. 시트 안에서는 머리글/`#` 설명 행/다른 존의 행이 값·스타일·순서 그대로이고, 새 행은 이 존의 첫 옛 행 자리(없으면 맨 끝)에 같은 열의 기존 셀 스타일로 들어간다. 두 시트는 한 번에 쓰고, 쓰기 전에 `World.xlsx.bak`으로 원본을 복사하며 임시 파일을 거쳐 교체한다. 존 0, 검증에 실패한 맵, 열 수가 다른 시트, 병합 셀/표/조건부 서식이 있는 시트는 파일을 건드리지 않고 거절한다.
- json 직접 내보내기(시험용, `BlockExport.ExportToDirectory`): xlsx를 거치지 않고 Block.json/Spawn.json을 바로 고치므로 XlsxConverter를 다시 돌리면 xlsx 내용으로 덮어쓰인다.
- 검증과 숫자 모양: `MapFile.Validate` 는 빠진 구역(null), 정의 없는 타일 번호, 겹치는 타일 번호, 키와 이름이 다른 템플릿, 없는 템플릿을 쓰는 오브젝트, 맵 밖 스폰을 거절한다. 내보내는 숫자는 json 과 xlsx 모두 소수 4자리까지다(충돌 반경도 4자리로 맞춘다). 맵/아틀라스/표 파일은 `AtomicFile` 이 임시 파일에 쓴 뒤 교체한다.
- 아틀라스: 맵 파일 옆의 `Atlas.json`(`{"Image":"Atlas.png","Sprites":{"tree":{"X":0,"Y":0,"W":64,"H":96}}}`)이 그림 칸에 이름을 붙이고, 템플릿/타일의 `Sprite`가 그 이름을 가리킨다. 없거나 틀리면 색 사각형으로 계속 동작한다.
- 에디터 실행: `dotnet run --project GameViewer/MapEditor -- <맵.json> [GameData 폴더] [존 ID]`(맵 파일이 없으면 존 ID로 400x500 빈 맵을 만든다). 조작: 1 타일 / 2 차단 / 3 오브젝트 / 4 스폰 / 5 선택 / 6 숲, 좌클릭 칠하기/배치, 우클릭 지우기, 가운데 버튼 드래그 또는 Space+좌클릭으로 이동, 휠 확대, `[` `]` 붓 크기(스폰은 반경, 숲은 밀도), PageUp/PageDown 타일/템플릿/몬스터 선택, `-` `=` 스폰 수, G 격자, B 충돌, O 오브젝트, N 반 칸 맞춤, Home 전체 보기, Ctrl+Z/Y 실행 취소/다시, Ctrl+S 저장, Ctrl+E `World.xlsx`로 내보내기, Ctrl+Shift+E json 직접 내보내기. 상태는 창 제목줄에 보인다.
- 칠하기 도형(`TilePaint`): 타일(1)/차단(2) 도구에서 T 로 방식을 돌린다(Shift+T 는 거꾸로): 붓, 선(굵기는 붓 크기), 사각형 테두리/채움, 타원 테두리/채움, 영역 채우기. 선/사각형/타원은 시작 칸에서 끌어 놓을 때 한 번에 적용되고(끄는 동안 덮을 칸이 미리 보인다) 영역 채우기는 누른 칸과 같은 값이 상하좌우로 이어진 곳 전체를 칠한다(차단 도구는 칸별 차단 값을 본다). 우클릭은 기본 바닥/차단 해제로 같은 방식을 쓰며, 모두 한 번의 실행 취소로 묶인다. 칸 계산은 맵 밖을 자르고 중복 없이 번호 순으로 돌려준다.
- 선택 도구(5): 클릭 또는 빈 곳에서 끌어 상자로 고르고(Shift 는 더하기/빼기), 고른 것을 끌어 옮긴다. R 회전(15도, Shift 는 반대), `,` `.` 배율 x0.9 / x1.1, Delete 삭제, Ctrl+D 복제, Ctrl+A 전체 선택, Esc 해제. 선택이 없을 때 R 은 놓을 오브젝트(3번 도구)의 회전을 정한다. 한 동작은 한 번의 실행 취소로 묶인다.
- 회전: 오브젝트의 `Rotation`(도, 시계 방향)은 발밑 기준점 둘레로 그림과 충돌 모양을 함께 돌린다. 서버의 Block.json 은 축에 평행한 Rect 와 원뿐이므로, 원은 중심 오프셋을 돌려 정확히 내고, Rect 는 90도의 배수면 너비/높이를 바꿔 정확히 내며 그 밖의 각도는 회전한 사각형을 감싸는 축 평행 Rect(실제보다 약간 큼)로 낸다. 에디터의 충돌 표시는 내보내는 모양과 똑같다(`ColliderMath`).
- 숲 채우기(6, `ForestFill`): `ScatterWeight` > 0 인 템플릿을 가중치대로 뽑아 사각형 영역에 놓는다. 밀도는 100 제곱 단위당 개수(목표)이고, 반경(`ScatterRadius`, 없으면 너비의 0.3배) x 배율끼리 겹치지 않게 띄우며, 이미 있는 오브젝트와 걸을 수 없는 칸(물, 차단)을 피한다. 배율은 템플릿의 `ScatterScaleMin/Max` 안에서 무작위이고 좌우 뒤집기도 무작위다. 같은 Seed 면 같은 결과이며(채울 때마다 Seed 가 하나씩 늘어난다) 한 번 채운 것은 한 번에 실행 취소된다. 우클릭 드래그는 상자 안의 오브젝트를 지운다.
- 경계 블렌딩(`TileBlend`): 타일 종류의 `Priority` 가 이웃보다 높으면 그 타일이 이웃 칸 안으로 번져 들어온다(같으면 딱 떨어지는 경계, `Blend` 를 끄면 번져 나가지 않는다). 번짐은 칸의 변과 모서리마다 하나씩이고, 모서리는 이미 변 번짐이 덮는 곳이면 넣지 않는다. 번지는 깊이는 격자 점의 값으로 정해 이웃 칸과 이어지고 가장자리가 자연스럽게 흔들린다. `TileBlend` 는 어디에 무엇을 그릴지만 정하므로 뷰어도 같은 계산을 쓴다. 충돌/내보내기에는 영향이 없다(그림만).
- 뷰어 연동: `GameData.Load(dir, zone)` 가 `dir/Maps/zone{지형}.map.json`(지형은 `ZoneRule.Terrain`, 없으면 존 번호)이 있으면 `GameData.Map`/`MapDir` 에 읽어 둔다. 없으면 기존 절차적 지형 그대로이고, 있는데 읽지 못하면 경고만 남기고 기존 지형으로 그린다. 맵 크기가 존 크기와 다르거나, 맵의 충돌 수(`BlockExport.BuildBlocks`)가 `Block.json` 의 그 존 행 수와 다르면(내보내기를 빠뜨린 것) 경고한다. `Atlas.json` 과 그림은 맵 파일 옆(`Maps/`)에 둔다.
- 맵 존의 그리기(`App/Render/MapScene`): 지면은 `MapBaker`(Core, GL/GDI 무관 순수 계산)가 굽는 16x16 칸 청크 비트맵이다. 칸마다 바닥 타일을 깔고 `TileBlend` 대로 번짐을 섞으며, 청크 경계에서 끊기지 않는다(청크를 나눠 구운 것과 한 덩어리로 구운 것이 픽셀까지 같다). 보이는 청크는 프레임당 약 10ms(입장 첫 프레임은 60ms) 안에서 모두 굽고(청크 하나는 약 2ms), 못 구운 곳에는 개요 그림(`MapOverview.DrawRegion`)을 바탕으로 깔아 빈칸이 보이지 않게 한다. 남는 시간에는 화면 바로 바깥 청크를 하나 미리 굽는다. 평소 40개(보이는 수 + 12 와 비교해 큰 쪽, 상한 136개)를 넘으면 이번 프레임에 그리지 않은 오래된 것부터 버리고, 보이는 청크가 120개를 넘을 만큼 멀리 축소하면 청크 대신 개요 그림만 그린다. 오브젝트는 발밑 Y 로 엔티티와 함께 정렬해 그리고(`WorldRenderer` 의 Drawable 종류 4), 회전/뒤집기를 지원하며, `FadeWhenBehind` 템플릿은 영웅이 그림 뒤에 서면 반투명해진다(회전한 것은 생략). 그림이 없으면 에디터와 같은 색 사각형이다. 맵이 있는 존에서는 기존 절차적 지면, 바위/폐허, 나무, 장식, 월드 밖 나무를 그리지 않고 3D 지면 대신 2D 프레임을 그대로 보여 준다(UI 는 GL 위에 그대로 올라간다).
- 미니맵/월드맵: 맵 파일 존은 지형 바탕이 `MapBaker.Overview`(칸당 한 픽셀, 칸의 `TileDef.Color` x 칸별 밝기)를 늘려 그린 맵 그림이다(`App/Render/MapOverview`, 맵마다 한 번만 만든다). 격자, 서식지, 장애물, 캐릭터 표시는 기존 그대로 그 위에 그려진다. 그림이 있는 타일도 대표색은 `TileDef.Color` 이므로 시트 그림의 평균색에 가깝게 정해 둔다.
- 몬스터 아이콘: 월드맵 서식지 한가운데의 몬스터 그림은 `Assets/monstericons/monster_<ID>.png`(96x96)이고, 3D 모델에서 `Tools/make_monster_icons.py`(`ZONE_MONSTERS`)가 만든다. 존에 새 몬스터가 생기면 이 표에 모델을 넣고 다시 만들어야 서식지에 그림이 보인다(없으면 붉은 원만 보인다).
- 미니맵 꾸밈: 이중 금테와 네 모서리의 금 ㄱ자 장식(붉은 보석), 위/아래 가운데 마름모, 가장자리 어둠과 위쪽 유리빛이 바탕에 구워지고, 그 위에 내 둘레로 퍼지는 레이더 파문과 7초마다 지도를 비스듬히 훑는 빛이 움직인다.
- 물약 칸 효과(모두 칸 밖으로 크게 번지지 않아 시야를 가리지 않는다): 자동 사용을 켠 칸은 숨 쉬는 초록 테두리(칸 바로 바깥 한 겹 포함) 위로 밝은 빛줄기 둘이 2.4초에 한 바퀴 돌고 병 위로 비스듬한 빛이 한 번씩 훑는다(재고가 있을 때, 칸 밖 2~3픽셀 넘게 번지지 않는다). 쓸 수 있을 때는 병 속에서 방울이 오르고(고급은 금빛 반짝이도), 쓴 직후 약 0.76초 동안 작은 빛과 고리, 물방울 몇 개, 반짝이 두 개가 칸 가까이에서 터진다.
- 스프라이트 팔레트(에디터 F2): 맵 파일 옆의 `Atlas.json` 의 스프라이트를 오른쪽 패널에 썸네일로 보여 준다(휠로 스크롤, 지금 지정된 것은 노란 테두리). 타일 도구(1)에서 타일 종류를 고르고 스프라이트를 누르면 그 타일의 `Sprite` 가 바뀌고 대표색(`Color`)이 스프라이트의 평균색(투명 제외, `SpriteFit.AverageColor`)으로 갱신된다(미니맵 색). 오브젝트 도구(3)(또는 선택 도구에서 고른 오브젝트의 템플릿)에서는 템플릿의 `Sprite` 가 바뀌고 높이는 그대로 두고 너비가 스프라이트 가로세로 비율에 맞게 바뀐다(`SpriteFit.WidthForHeight`). 우클릭은 지정 해제. 모두 한 번의 실행 취소로 되돌아간다.
- 샘플 맵: `dotnet run --project GameViewer/MapEditor -- --sample <존 ID> <out.map.json> [너비 높이]`(`SampleMap`)는 풀밭/초원 얼룩, 구불구불한 흙길, 돌 광장, 모래 둑이 있는 연못(물은 차단), 집/상자/바위, 길과 광장을 비운 숲 채우기, 스폰 세 곳이 있는 시험 맵을 만든다. 같은 인자면 항상 같은 맵이다. 뷰어에서 확인하려면 표준 존 크기(월드 1000 x 1000, 칸 2)에 맞춰 `-- --sample 1 GameData/Maps/zone1.map.json 500 500` 으로 만들고 `GameViewer --demo --zone 1` 로 실행한다(크기가 다르면 읽을 때 경고가 남는다). 에디터로 열어 고친 뒤 Ctrl+E 로 내보내면 서버와 뷰어의 충돌까지 같은 맵이 된다.
- 아틀라스 자동 자르기: `dotnet run --project GameViewer/MapEditor -- --atlas <시트.png> [--out 폴더] [--gap N] [--min N] [--bg auto|RRGGBB] [--tol N] [--prefix 이름_]`. 투명하지 않은 픽셀(`--bg` 를 주면 배경색과 다른 픽셀)을 8방향으로 이어 붙인 덩어리마다 상자 하나를 찾아 `Atlas.json` 을 만든다(`AtlasSlicer`, 이미지 파일 읽기만 에디터가 한다). `--gap` 은 그만큼 떨어진 조각(나무 줄기와 수관 등)을 한 스프라이트로 합치고 `--min` 보다 내용 픽셀이 적은 덩어리(먼지)는 버린다. 이름은 읽는 순서(위에서 아래, 같은 줄은 왼쪽부터)로 `sprite_001`.. 이며, 템플릿/타일의 `Sprite` 에 쓸 이름으로 json 을 고쳐 쓴다. `--out` 을 주면 그림을 그 폴더에 `Atlas.png` 로 복사한다.
- 존 1 맵(`MapCore/Zone1Map`, `GameData/Maps/zone1.map.json`): 1000 x 1000(칸 2, 500 x 500 칸). 서버 시작점 (100, 100)은 북서쪽 마을(돌 광장, 이끼 지붕 집 2채 중 하나, 우물, 이정표)이고 숲 속 빈터라 스폰이 없다. 북쪽 관문 (500, 0)은 존 0, 동쪽 관문 (1000, 500)은 존 2로 이어지며 두 도착 지점((500, 14), (986, 500)) 둘레는 비어 있다. 도로 여섯 줄(흙길, 폭 약 6.4): 마을 -> 북쪽 관문, 마을 -> 중앙 교차로 -> 동쪽 관문, 교차로 -> 보스 공터, 보스 공터 -> 남쪽, 마을 -> 서쪽 호수, 호수 -> 남서쪽. 남쪽을 가로지르는 강은 물이 걸을 수 없는 타일이고 도로가 지나는 두 곳만 다리(걸을 수 있는 타일)다. 지형(그림은 모두 봄 느낌): 북쪽 숲(군데군데 꽃잎이 깔린 바닥), 마을 서쪽 꽃 핀 초원, 동쪽 바위 고원(연못 하나), 서쪽 호수(모래 둑), 강 건너 남쪽 숲, 중앙은 숲 덩어리와 빈터. 중앙 북쪽 고인돌 둥근 터, 남동쪽 돌무리, 호수 낚시터가 있다.
- 집과 NPC: 존마다 이끼 지붕 집(`house_k5`)은 두 채이고(존 1 은 여기에 잡화 상인 도의 붉은 지붕 집 `house_k1`(140, 131.1)이 하나 더 있다. 상점 가판 그림은 바닥에 붙어 보이지 않아 존 1 에서는 쓰지 않는다), 집마다 문 앞(놓는 점의 아래쪽 3~3.4 단위)에 퀘스트가 연결된 NPC 가 선다. 월드는 y 순서로 그려서 NPC 의 y 가 집의 놓는 점보다 커야 NPC 가 집에 가려지지 않는다. 존 1: 죽림 노인 하오(150, 65.4, 집 (150, 62): 마을 광장 북동쪽 길가로, 훈련교관(60, 124.5)과 떨어져 있다), 대나무 숲지기 린(606, 219, 집 (606, 215.6), 대나무 숲 쉼터). 존 2: 판다 돌보미 담(534, 502, 집 (534, 499), 중앙 야영지), 대나무 장인 죽봉(289, 860, 집 (289, 857), 대나무 숲 쉼터). 집 자리는 `Zone1Map.Houses`/`Zone2Map.Houses` 이고 바닥은 흙으로 깐다.
- 집과 훈련소는 장애물이다: 집(`house_k*`)과 훈련소 그림(`training_yard`/`training_camp`)은 `FadeWhenBehind` 가 아니라서 뒤로 가도 흐려지지 않고, 충돌이 그림 전체(집은 놓는 점에서 위로 10 단위 x 가로 12.8, 훈련소는 그림 가로 0.96배 x 위쪽 끝 근처까지)를 덮어 뒤로 돌아 들어갈 수 없다. 훈련소 안은 걸어 다니는 곳이 아니라 그림이고, 훈련교관은 그림 앞 가장자리 바로 밖(놓는 점 + (0.4, 0.6))에 선다. 나무와 상점 가판은 계속 뒤로 가면 투명해진다.
- 오브젝트 그림자(`MapScene.DrawObject`): 놓는 점 둘레에 발밑 그림자와 오른쪽 아래로 드리우는 그림자를 그린다. 투명해지지 않는 오브젝트(바위, 덤불, 통/상자/가로등 같은 소품)는 그림자의 아랫단이 그림 밑동보다 크게 삐져나오지 않게 그림자를 그림 밑동에 맞춰 올린다(밑동 아래로 그림자가 넓게 보이면 물체가 땅에서 떠 보인다). 나무와 집(`FadeWhenBehind`)은 놓는 점 기준 그대로다. 상점 가판(`shop_*`)과 집(`house_*`)은 이 그림자 대신 그림 밑변을 따라 가로로 넓고 낮은 밑면 그림자(`ShadowStyle.Base`, 그림 너비의 절반 x 높이의 10%)를 깔아 건물이 땅에 붙어 보이게 한다.
- 존 1 스폰: 마을에서 멀수록 센 몬스터(슬라임 1 -> 닭 요괴 25 -> 전령 비둘기 26 -> 박쥐 3 -> 두꺼비 2)가 6마리씩 3무리씩이고, 관문 둘레에 작은 무리 둘(북 슬라임 4, 동 두꺼비 4), 중앙 보스 공터(560, 600, 반지름 48, 가운데 돌 바닥)에 왕 슬라임(101) 한 마리다. 스폰 중심은 걸을 수 있고 둘레 대부분이 트여 있으며 마을과 관문 도착 지점에서 떨어져 있다(시험으로 확인한다).
- 존 1 설치: `dotnet run --project GameViewer/MapEditor -- --zone1 GameData`(`Zone1Map.Install`)가 `Maps/zone1.map.json` 을 저장하고 `World.xlsx` 의 `Block`/`Spawn` 시트와 `Block.json`/`Spawn.json` 의 존 1 행을 바꿔 쓴다(다른 존은 그대로). 같은 코드가 항상 같은 맵을 만들며, `Maps/Atlas.json` 이 있으면 스프라이트 크기를 거기서 읽는다(월드 1 단위 = 24 픽셀). 시험은 서버와 같은 `BlockMap`(여유 0.5, 셀 1.0)으로 시작점에서 두 관문, 보스 공터, 두 다리 건너편까지 길이 이어지는지, 강이 다리 밖에서는 막혀 있는지, 모든 스폰이 걸을 수 있는지 확인한다.
- 맵 그림(아틀라스): `Maps/Atlas.png`/`Atlas.json` 은 `Tools/build_sheet_atlas.py` 가 에셋 시트 한 장(`Tools/atlas_source/art_sheet.png`, 투명 배경)과 시트에 없는 소품(`Tools/atlas_source/props_kept.png`: 우물 `well`, 통 `barrel`, 통나무 `log`, 그루터기 `stump`, 버섯 `mushrooms`, 풀 `tuft`, 항아리 `jar_k1..9`)에서 만든다. 자를 자리와 이름은 `Tools/sheet_atlas_manifest.py` 에 있다(`BOX`/`TILES` = 시트 좌표, `TILE_NAMES`/`SPRITE_NAMES` = 맵 코드가 부르는 이름 -> 그림). 바닥은 128x128 이며 가운데와 반쯤 굴린 복사본을 창 함수로 섞어 이어 붙여도 이음매가 보이지 않고(그림 가장자리의 테두리 줄은 깎는다), 나머지는 투명 배경 스프라이트로 종류별 배율(`SCALE`)로 키워 예전과 비슷한 월드 크기(24픽셀 = 1 단위)가 되게 한다. 같은 그림에 이름이 여러 개 붙을 수 있고(`Atlas.json` 에서 같은 칸을 가리킨다) 이름 앞부분(`pine_`/`tree_`/`bush_`)은 그리기 코드의 바람 흔들림 규칙과 같다. 맵이 부르는 이름: 바닥 `tile_s_*`(존 1 봄: grass/meadow/forest/dirt/stone/petal), `tile_u_*`(존 2 여름: grass/meadow/trail/dirt/stone/forest), 모래/물/다리 `tile_k_sand/water/bridge`; 나무 `tree_s1..6`(연두 잎, 분홍/흰 꽃), `tree_u1..10`(굵은 활엽수, 줄기 흰 나무. 존 2 는 꽃 핀 `tree_u7`(분홍)·`tree_u8`(흰색)을 쓰지 않고 푸른 8종만 심는다), 소나무 `pine_k1..7`(가지가 굽은 나무); 덤불 `bush_s1..7`, `bush_u1..10`, `bush_k1..5`(`bush_s3`, `bush_k3..5` 는 풀 무더기라 걸을 수 있다); 바위 `rock_k1..5`(작은 돌부터 큰 바위); 집 `house_k1..5`; 상점 가판 `shop_*` 6종; 훈련소 `training_yard/camp`; 대나무 `bamboo_a..c`; 소품 `lamp`, `fence_h`, `campfire`, `crate`, `flowers_a/b`, `sign`. 아직 맵이 쓰지 않는 그림도 이름을 붙여 에디터 팔레트에서 쓸 수 있게 해 둔다: 가을 나무 `tree_a1..8`, 바닥 `tile_n_*`, 소품 `prop_bench/bench_bush/brazier/notice/banner/potions`, 돌담 `wall_stone_a/b`. 같은 이름으로 그림만 바꾸면 맵 데이터를 건드리지 않고 교체되지만, 템플릿 크기가 그림 크기에서 정해지므로 시트나 배율을 바꾸면 `python Tools/build_sheet_atlas.py` 로 아틀라스를 다시 만든 뒤 `--zone1 GameData`, `--zone2 GameData` 로 다시 설치해 `zone*.map.json`, `World.xlsx` 의 `Block` 행, `Block.json` 을 같이 바꾼다. `TileDef.Color`(미니맵 색)는 바닥 그림의 평균색이다.
- 존 1 식생 채우기: 북쪽 숲과 가장자리 띠, 중앙/남쪽의 숲 군락은 봄 나무와 덤불을 `ScatterWeight` 대로 섞고, 군락 사이 빈터는 나무 몇 그루와 덤불/꽃, 마을 둘레는 벚꽃 나무와 덤불, 동쪽 고원은 바위와 나무 몇 그루다. 충돌을 바꾸면 `Block.json`과 `World.xlsx` 의 Block 시트도 맵에서 다시 내보낸다(`--zone1`).
- 크기: NPC 는 그림 크기를 키 4.6, 한 변 5.0(월드 단위)로 그리고(`NpcRenderer`; 발 고리/그림자/머리 표식도 같은 배율, 클릭 판정도 맞춘다), 존 2 의 장독/항아리(`jar_k*`)는 3.0배로 그림과 충돌 모양을 키워 쓰고 가판 옆으로 더 벌려 놓는다(`Zone2Map.JarScale`; `Block.json`/`World.xlsx` 도 같이 갱신).
- 월드 바깥(맵 존): 지형이 끊기는 가장자리 너머는 우주다(`MapScene.DrawApron`, `CosmosBackdrop`). 우주는 청크 격자가 아니라 맵의 실제 끝(`WorldWidth/WorldHeight`)에서 시작해 오른쪽/아래 가장자리의 청크 덤(1000 폭 맵은 1024까지 구워진다)을 덮는다. 깊은 남보라 바탕에 색 구름(보라/자홍/청록/푸른빛/호박빛 구슬이 떠돌며 숨 쉰다), 멀리서 천천히 도는 나선 은하(두 팔, 밝은 핵의 맥동), 색 후광과 길게 뻗는 빛살이 숨 쉬는 큰 별, 14초마다 지나가는 긴 꼬리 혜성, 두 줄기 별똥별, 성운(한 장에 구워 시차로 깐다)과 비스듬히 가로지르는 은하수 띠(남보라 가장자리, 연보라 몸통, 따뜻한 중심빛, 어두운 먼지 띠와 별가루; 픽셀 단위로 이음매 없이 한 장 구워 성운과 별 사이 깊이에 깐다), 반짝이는 별과 십자 빛살, 가끔 지나가는 별똥별이 있고, 가장자리에는 안쪽 그늘과 바깥으로 번지는 푸른 테두리 빛, 바깥으로 떠가는 빛 알갱이가 얹힌다. 지형을 거울로 이어 그리지 않는다.
- 하단 단추 효과/소리: 마우스를 올리면 빛줄기가 한 번 훑고 지나가며 올림음(`DockHover`), 누르면 눌림음(`DockPress`), 눌렀다 떼서 실행되면 퍼지는 두 겹 고리와 불꽃 8개 + 실행음(`DockClick`), 접기/펴기 손잡이는 `DockFold` 음이다. `UiDock.OnHover/OnPress/OnClick/OnToggle` 알림을 앱이 받아 소리를 붙인다.
- 존 2 맵(`MapCore/Zone2Map`, `GameData/Maps/zone2.map.json`): 1000 x 1000(칸 2). 존 1 의 동쪽 관문이 이어지는 서쪽 관문(0, 500)의 도착 지점(14, 500) 바로 안쪽에 약초꾼 무(NPC 2, (26, 506))의 막사(모닥불, 가로등, 울타리 친 약초밭, 약초 가판)가 있다. 존 1 과 같은 종류의 타일 8종(그림은 여름 타일 `tile_u_*`, 물/다리만 `tile_k_*`)을 쓰고 지형으로 구역을 나눈다: 서쪽은 꽃 핀 약초 들판, 북쪽/중앙은 풀밭과 숲 군락, 남동쪽은 못 네 개가 있는 어두운 버섯 늪(숲 바닥, 버섯/그루터기/통나무), 북동쪽은 버섯 숲, 동쪽은 바위 언덕. 도로(흙길)는 서쪽 관문 -> 막사 -> 중앙 -> 보스 공터(560, 600)가 중심이고 북동쪽 전망터, 동쪽 바위 언덕, 버섯 늪, 남쪽 숲길, 남서쪽 초원, 막사에서 북서쪽 숲 끝로 가는 갈래가 있다. 북동에서 서쪽으로 흐르는 개울은 걸을 수 없고 도로가 지나는 곳(북쪽 길, 북서쪽 갈래)만 다리다.
- 존 2 들꽃: 서쪽 초원의 꽃은 여름 들꽃 4종을 섞는다(흰 꽃 `flowers_a` 약 35%, 노랑 `flowers_c` 약 35%, 분홍 `flowers_b` 약 17%, 연보라 `flowers_d` 약 12%). 분홍이 많으면 봄 들판처럼 보여 비율을 낮췄다. 색은 `Zone2Map.SummerFlowerMix` 가 꽃 위치로 정하므로 같은 씨앗이면 늘 같다. `flowers_c`/`flowers_d` 그림은 `Tools/AddSummerFlowers.py` 가 분홍 꽃(`flowers_b`)의 꽃잎 색만 돌려 Atlas 아래에 덧붙인다.
- 존 1 들꽃: 빈터/초원/마을 둘레의 꽃은 채운 뒤 위치로 정한 약 3분의 1만 남긴다(`Zone1Map.ThinFlowers`, 분포 모양은 그대로).
- 건물 밑동: 집/가판/훈련소(`house_*`, `shop_*`, `training_*`) 그림은 땅에 떠 보이지 않게 `Tools/BakeBuildingGround.py` 가 Atlas 에 밑동을 구워 넣는다(밑변 위 14픽셀 어둡게, 밑변 아래 여백에 옅은 그림자, 밑변을 따라 짧은 풀 뭉치). 원본은 `Tools/atlas_source/building_originals/` 에 두고 항상 거기서 구우므로 여러 번 돌려도 겹쳐 어두워지지 않는다. 화면에서는 `MapScene` 이 실제 밑동선(그림 높이의 약 95%)에 맞춘 얇고 넓은 그림자를 먼저 깔고 건물이 그 위쪽을 덮는다(그림 맨 아래에 크게 깔면 건물과 그림자가 따로 놀아 떠 보인다).
- 집 바닥 흙: 집(`house_*`)은 밑동 폭만큼만 흙을 깔고(`Zone1Map.StampHouses`), 문 앞에서 NPC 가 서는 곳까지 좁은 길만 잇는다. 흙을 넓게 깔면 집이 흙 받침대 위에 올라간 것처럼 떠 보인다.
- 존 1 식생: 꽃 핀 덤불과 풀 무더기 7종(`bush_s1..7`), 연두 잎 나무와 분홍/흰 꽃 나무(`tree_s1..6`), 바위 `rock_k1..4` 는 봄 숲의 재료다. 소나무(`pine_k1..7`)는 봄에도 푸르므로 숲과 가장자리 띠, 군락에 봄 나무 사이사이 섞는다(가중치를 낮춰 나무 넷 중 하나가 안 되게). 존 2 식생은 `Zone2Map.AddNatureTemplates`(충돌은 줄기/바위 아래쪽의 작은 원, 나무는 `FadeWhenBehind`)의 템플릿으로 가장자리 숲, 숲 군락, 빈터, 버섯 늪, 버섯 숲, 바위 언덕, 막사/보스 공터 둘레 바위가 이것을 쓴다. 아틀라스는 두 존이 같이 쓴다. 맵을 바꾸면 `--zone2 GameData` 로 다시 설치해 `zone2.map.json`, `World.xlsx` 의 존 2 `Block` 행, `Block.json` 을 같이 바꿔야 한다.
- 존 2 바닥: 바닥은 `tile_u_grass/trail/dirt/stone/forest`(풀, 모래빛 길, 마른 흙, 금 간 돌바닥, 어두운 숲 바닥)이고 모래 타일(타일 5)은 `tile_u_trail`, 흙(타일 3)은 `tile_u_dirt` 를 쓴다. 물/다리만 존 1 과 같은 `tile_k_water/bridge` 이다. 서쪽 약초 들판(타일 `meadow`)도 같은 풀 그림을 쓰고 꽃 소품(`flowers_a/b`)은 드문드문 놓아 전체가 초록빛 여름 풀밭이다(`tile_u_meadow` 꽃 핀 풀 그림은 아틀라스에만 남아 있고 쓰지 않는다).
- 존 2 장터 소품: 항아리 9종(`jar_k1..9`)은 작은 원이 충돌이고 `Zone2Map` 의 약초 막사, 중앙 야영지, 숲지기 쉼터에 직접 놓으며 대나무 군락은 이 소품 둘레를 비운다. 상점 가판 6종(`shop_produce/alchemy/general/armory/tavern/cloth`, 가로 약 9~11 단위)은 같은 배율의 그림이다. 한 존에 한 종류만 상점 NPC 바로 뒤에 놓는다: 존 1 은 잡화 상인 뒤의 `shop_general`, 존 2 는 약초꾼 뒤의 `shop_alchemy`(`Zone1Map.AddShop`: 아래쪽 가로 띠 0.8배 x 깊이 3 단위가 충돌, 뒤로 가면 투명). 나머지 네 종류는 아틀라스에만 있고 다른 존이 쓴다. 훈련교관 뒤의 훈련소(`training_yard` 존 1 의 훈련교관 (60, 124.5), `training_camp` 존 2 의 야전 훈련교관 (70, 520))는 건물과 마당이 한 장인 그림이다. 마을 집이 풀밭 위에 떠 보이지 않도록 그림이 서는 바닥(둥근 마름모, 한 타일 여유)의 타일도 흙으로 깐다(`Zone1Map.StampDirt`). 마을 집(`house_*`)도 같아서 몸체 아래 바닥을 흙으로 깐다(`Zone1Map.StampHouses`, 존 1/2 `Install` 이 부르고 물/다리/돌/모래 타일은 그대로 둔다). 충돌은 건물 몸체 뒤쪽 띠 하나이고 마당은 걸어 다니며, 건물 뒤로 가면 투명해진다. 교관은 문 앞 마당에 서고(놓는 점 = 교관 위치 + (-0.4, +5.4), `Zone1Map.TrainingX/Y`, `Zone2Map.TrainingX/Y`) 그림이 덮는 사각형에는 다른 소품과 식생을 놓지 않는다. 존 1 의 (60, 120) 집은 이 훈련소가 대신한다. 집은 목조 기와집 한 종류의 다섯 가지 변형(`house_k1` 붉은 지붕, `house_k2` 주황 지붕, `house_k3` 푸른 지붕, `house_k4` 푸른 지붕(굴뚝 하나), `house_k5` 이끼 낀 녹색 지붕, 가로 약 13.8 단위)이다. 템플릿은 `Zone1Map`(충돌은 몸체 아래쪽 사각형 하나, 지붕 뒤로 가면 투명해진다)에 있어 존 1 과 존 2 의 집(이끼 지붕 집 `house_k5`)이 같이 쓴다.
- 존 2 스폰: `Spawn` 표의 존 2 행(폭탄 괴물 14 / 들비둘기 27 / 꼬마 새 28 / 분홍 슬라임 29 / 독버섯 5 각 6마리씩 두 무리, 둘레 작은 무리 여덟, 보스 공터의 왕 슬라임 101)을 그대로 쓴다. 맵은 모든 스폰 중심이 걸을 수 있고 둘레 대부분이 트여 있으며 관문에서 길이 이어지게 짠다.
- 존 2 대나무 군락(`Zone2Map.AddBambooGrove`): 존 1 의 군락과 다른 곳, 남서쪽 초원 끝(285, 858, 반지름 100 x 56)의 타원 숲이다. 도로 W 의 끝(150, 800)에서 오솔길이 숲을 가로질러 동쪽(400, 818)으로 나가고, 한가운데 쉼터 공터에 대나무 장인 죽봉(NPC 6, `Look` 0 노인, 이야기만 하는 `Talk`)이 서 있다(289, 860). 지역 이름은 "남서쪽 대나무 군락"이고, 뷰어는 이름에 "대나무 군락"이 든 지역을 찍으면 그 안의 NPC 에게 가므로(존 1 의 린과 같다) 이 군락도 찍으면 죽봉에게 간다.
- 죽봉(NPC 6)은 존 2 에서 두 번째 땅에 닿은 뒤(108) 서브 퀘스트 381~383(분홍 슬라임, 들비둘기/꼬마 새, 폭탄 괴물 처치 연작)을 내준다. 존 2 의 군락도 지도에서 찍으면 죽봉에게 간다.
- 존 2 의 NPC: 약초꾼 무(2, 관문 근처), 야전 훈련교관(7, 막사 앞 (70, 526), `Promote` 라서 진급은 여기서도 되지만 진급 퀘스트 321~326 과 일일 퀘스트는 NPC 번호에 묶여 있어 존 1 의 훈련교관(4)에게 받는다. 완료는 NPC 를 거치지 않고 목표를 채우면 바로 된다), 대나무 장인 죽봉(6), 판다 돌보미 담(8, 중앙 야영지 (534, 502), 판다 키우기/레드 다이아 쓰임을 알려 주고 서브 퀘스트 391~392 를 낸다).
- 존 2 지역 이름: 약초 들판, 버섯 늪, 버섯 숲, 바위 언덕, 남서쪽 대나무 군락(미니맵/월드맵에 이름이 보이고 들어서면 알림). 아이콘은 `bamboo` 만 그리고 나머지는 영역과 이름만 보인다.
- 존 2 설치: `dotnet run --project GameViewer/MapEditor -- --zone2 GameData`(`Zone2Map.Install`)가 `Maps/zone2.map.json` 을 저장하고 `World.xlsx` 의 `Block`/`Spawn` 시트와 `Block.json`/`Spawn.json` 의 존 2 행만 바꿔 쓴다(다른 존은 그대로). 같은 코드가 항상 같은 맵을 만든다. 뷰어는 존 2 에 들어가면 `ZoneRule.Terrain`(0 = 자기 번호)에 따라 이 맵 파일을 읽는다.
- 자동 전투의 이동은 나무가 빽빽한 곳을 피하고 길 타일(흙/돌/다리)을 따라가도록 고른다(`RoutePlanner.ScenicStep`: 둘레 밀도 + 길 타일 비용의 A* 안내선을 서버가 받아 주는 직선으로 펴서 경유점으로 쓴다. 대상 선택과 순회 지점도 트인 쪽을 먼저 본다).
- NPC/지점/보스 이동(`BossRush`)의 경로는 `RoutePlanner.FindSafe` 로 짠다: 장애물을 1.0 키운 성긴 격자 경로를 서버 칸 기준(`FineClearR`: 선을 양옆으로 0.04 옮긴 두 선까지)으로 다시 확인해 모퉁이에서 넉넉히 떨어진 길을 쓰고, 확인에 실패하면 서버 칸 기준 경로로 돌아간다. 서버가 구간을 줄여 위치 보정이 같은 자리에서 두 번 넘게 되풀이되면 `Detour` 로 한 번 비켜 선 뒤 다시 간다. 목표에 가까워지는 동안은 시간 제한이 없고(전체 15분 상한), 30초 동안 가까워지지 못하면 "닿지 못해 멈춥니다" 로 끝낸다. 땅을 다시 찍어 이동을 바꿀 때는 '돌진을 멈췄습니다' 로그를 남기지 않는다(보스 돌진/NPC 이동을 멈출 때만 남긴다).
- 충돌은 그림이 아니라 `Block.json` 이 정한다. 뷰어의 자동 전투/경로가 쓰는 `Data.Blocks` 도 같은 파일이므로 에디터에서 xlsx 로 내보낸 뒤 변환한 값이 서버와 뷰어에 모두 적용된다.
- 렌더링: 지면은 32x32 칸 청크로 묶어(칸당 바닥 1장 + 변/모서리 번짐 최대 8장) 보이는 것만 그리고 바뀐 청크만 다시 만든다(번짐은 이웃 칸을 보므로 가장자리 칸이 바뀌면 옆 청크도 다시 만든다). 오브젝트는 발밑 Y 순으로 그린다. 한 셰이더가 정점 색과 아틀라스 텍스처를 모두 처리한다.

### 7-22. NPC와 판다 이야기

월드에 서 있는 NPC와 말을 나누고, 이야기 끝에 선물을 받는다. 지금 선물은 판다(`PetTier`)이고, 존 1의 '죽림 노인 하오'가 아기 판다(1단계)를 준다. 존 1 대나무 군락의 쉼터에는 이야기 NPC '대나무 숲지기 린'(Id 5)이 서서 서브 퀘스트 371~373(처치 연작)을 내준다. 지도(월드맵/미니맵)에서 대나무 군락 안을 찍거나 그 '찾아가기' 목표를 누르면 무조건 린에게 간다(`GameCanvas.RegionNpc`, 다른 지역은 예외 없이 찍은 좌표로 간다).

- 데이터: `World.xlsx`의 `Npc` 시트가 `GameData/Npc.json`(선택)이 된다(비워도 되는 열은 헤더 끝에 `?`). 열은 `Id`, `Name`, `ZoneId`, `X`, `Y`, `Kind`(`PetGift` 판다 선물, `Talk` 이야기만, `Shop` 상인, `Promote` 진급 심사: 7-23), `PetTier`, `MinLevel`, 대사 `Intro`(`|`로 쪽을 나눔)/`Ready`(마지막에 묻는 말)/`TooLow`(`{level}`은 필요한 레벨)/`Done`/`Thanks`, 선택 열 `Title`(이름 아래 칭호, 비우면 종류별 기본)/`Look`(모습 0 노인, 1 상인, 2 교관, 3 약초꾼, 비우면 종류에 따라). 서버와 뷰어가 같은 파일을 읽는다. 서버는 위치/종류/단계/레벨만 쓰고 대사는 뷰어만 쓴다. `PetGift`의 단계는 `PetTier` 표에 있어야 하고 아이디는 겹칠 수 없다(검증이 막는다). `Talk`는 서버가 판정할 일이 없어 선물 요청을 보내면 `Unknown`으로 거절한다.
- NPC는 엔티티가 아니라 데이터다. 뷰어가 `Npcs`를 읽어 그리고(`NpcRenderer`: 모습 일곱(0 노인/1 상인/2 교관/3 약초꾼/4 숲지기/5 죽공예 장인/6 판다 돌보미, `Look` 열로 고르고 비우면 종류에 따라 0~3 중 하나. 그림은 `Assets/npcs/npc_<모습>.png`(전신)와 `npc_<모습>_face.png`(대화창/퀘스트 창 초상)이며 일곱 명이 늘어선 투명 배경 그림 한 장(`Tools/npc_source/npc_sheet.png`)을 `Tools/make_npc_sprites.py` 가 잘라 만든다: 전신은 키 284px, 발밑을 그림 아래에서 16px 위 가운데에 놓고, 초상은 머리 너비 기준 정사각형으로 자른다. 예전 3D 렌더 도구 `Tools/render_npcs.py` 는 더 이상 쓰지 않는다. 그림이 없으면 `NpcArt.cs` 의 코드 그림으로 대신 그린다)을 종류에 따라 고르고 숨 쉬듯 움직이며, 발밑에 종류 색 빛 고리, 머리 위에 이름과 칭호를 담은 이름표와 할 일 표식: 받을 선물/진급은 오르내리는 느낌표·화살표와 반짝임, 레벨 부족은 흐린 점 셋, 상인은 금화, 이야기꾼은 말풍선) 서버는 NPC를 월드에 올리지 않는다. 서버가 판정하는 것은 선물 받기뿐이다.
- 이야기는 존을 넘어 이어진다. 존 1의 하오가 판다를 준 뒤에는 `Done`의 둘째 쪽에서 동쪽 관문 너머 두 번째 땅(존 2)의 '약초꾼 무'를 알려 주고(`Done`은 `|`로 쪽을 나눈다), 존 2의 입장 자리 근처(26, 506)에 서 있는 무는 선물 없이 `Intro` 쪽을 차례로 들려주고 닫는다(`Kind` = `Talk`). 대화창은 선물 NPC가 아니면(`IsPetGift` 가 거짓) 상태와 무관하게 `Intro`를 보여 준다.
- 상점은 두 길이 모두 열려 있다: 오른쪽 위 상점 단추로 언제든 열 수 있고, 존 1 (114, 106)의 상인 '잡화 상인 도'(`Kind` = `Shop`)에게 말을 걸어 이야기 끝의 [상점 열기]로도 연다. 상품과 구매 규칙은 같고(`ShopWindow`, 서버의 구매 판정), 상인 앞에서만 살 수 있게 제한하지 않는다.
- 말 걸기: NPC를 왼쪽 클릭하면 가까우면(`NpcLogic.TalkRange` 4.5) 바로, 멀면 NPC 앞(`StandOff` 3.0)까지 걸어간 뒤 대화창(`NpcDialogWindow`)을 연다. 대화창은 왼쪽에 NPC 초상(상반신, 종류 색 테두리, 칭호 띠), 오른쪽에 글이 한 글자씩 나타나고(`CharMs`; Enter/Space 나 [다음]을 누르면 먼저 그 쪽을 전부 보여 주고 다음 누름이 쪽을 넘긴다) 마지막 쪽에서 [맡는다]/[나중에]를 고른다. 다른 곳을 누르면 걸음을 접고, 8초 안에 못 가면 포기한다.
- 안내: 판다를 받을 수 있게 되면(레벨이 되고 아직 없음) 위쪽 가운데에 "○○가 찾고 있습니다" 배너가 한 번 뜬다(`NpcGuide`, `NpcGuideHud`). 접속했을 때 이미 조건을 갖추고 있어도 한 번 뜬다. 보유 목록을 아직 받지 못했거나 조작할 수 없는 상태면 뜨지 않고, 선물을 받거나 30초가 지나면 닫히며 같은 NPC의 안내는 세션당 한 번이다.
- 자동 이동: 배너를 누르면 보스 돌진(`BossRush`)과 같은 틀로 NPC 앞까지 간다(`BeginNpc`). 장애물을 돌아가고 몬스터와 싸우지 않으며, 아무 키나 클릭이 들어오거나 체력이 위험한데 물약이 없거나 2분이 지나면 멈춘다. 이동 연출(경로 리본, 목표 표식, 배너)도 보스 돌진과 같다. 도착하면 대화창이 열리고, 이동 전에 자동 전투 중이었으면 대화창을 닫을 때 다시 켠다. 이를 위한 단축키는 없다.
- 이야기 상태는 뷰어가 `NpcLogic.State`로 정한다: **받을 수 있음**(레벨이 되고 아직 없음: 이야기 쪽을 넘기며 읽고 마지막 쪽에서 [맡는다]/[나중에]), **레벨 부족**(필요 레벨을 알려 주고 닫기), **이미 받음**(안부 대사). 필요 레벨은 NPC의 `MinLevel`과 판다 단계의 `UnlockLevel` 중 큰 쪽이다.
- 선물 받기: `ZcNpcGiftReq`(2066, npcId)와 `ZcNpcGiftRes`(2067, npcId/result/tier). `NpcPackets.cs`(서버)와 `NpcPacket.cs`(뷰어)가 같은 레이아웃이다. 서버는 이 존의 NPC인지, 사망 여부, 거리(`NpcData.InteractRange` 6), 레벨, 보유 여부를 검사하고 통과하면 판다를 주고(처음 받는 판다는 바로 장착) 결과, 보유 현황, 능력치를 통지하고 즉시 저장한다. 결과 코드는 `NpcGiftResult`(Ok/Unknown/TooFar/Dead/LevelTooLow/AlreadyOwned). 요청 빈도는 구매와 같은 제한을 나눠 쓴다.
- NPC가 주는 판다 단계는 레벨이 되어도 자동 지급하지 않는다(`GrantFreePets`가 건너뛴다). 이미 그 판다를 가진 캐릭터는 그대로 유지된다. `Npc.json`이 없으면 무료 단계는 예전처럼 레벨에서 자동 지급된다.
- 창 열기 단축키는 없다. 영웅/가방/스킬/판다/우편함/상점/환경설정 창은 오른쪽 위 단추로 열고, 상점은 상인 NPC로도 연다.

### 7-23. 계급

영웅은 한국 군대 계급을 가진다. 훈련병(0)에서 시작해 이병~병장(1~4), 하사~원사(5~8), 준위(9), 소위~대위(10~12), 소령~대령(13~15), 준장~대장(16~19)까지 20단계다. 준위는 부사관과 위관 사이의 준사관이다. 계급은 닉네임 앞에 휘장으로 항상 붙고, 계급마다 공격/방어/체력 보너스가 있다.

- 데이터: `Hero.xlsx`의 `Rank`/`RankRule` 시트가 `GameData/Rank.json`/`RankRule.json`(선택)이 된다. 열은 `Rank`(0부터 빠짐없이), `Name`, `MinLevel`(진급에 필요한 레벨), `Merit`(필요한 누적 공적치), `AttackPermille`/`DefensePermille`/`HpPermille`(그 계급의 보너스, 천분율). 레벨/공적치/보너스는 계급이 오를수록 줄지 않고, 첫 계급은 조건과 보너스가 없다. 이병은 레벨 1/공적치 0이라 훈련교관을 만나면 바로 된다. `GameData/RankRule.json`(선택)은 `MeritExpDivisor`(몬스터 경험치를 이 값으로 나눈 만큼이 공적치, 최소 1)와 `BossMeritMultiplier`(보스 배수). 표가 없으면 계급 기능 전체가 꺼진다(통지도 진급도 없다).
- 공적치: 영웅이 몬스터를 쓰러뜨릴 때마다 `max(1, 경험치 / MeritExpDivisor)`를 얻고 보스는 배수가 곱해진다. 경험치 보상이 없는(0) 몬스터는 공적치도 없다. 공적치는 쌓이기만 하고 진급해도 줄지 않는다(누적).
- 진급: 진급 NPC(`Npc.json`의 `Kind` = `Promote`, 기본 데이터는 존 1의 훈련교관)에게 가서 신청한다. 서버(`BattleZone.Rank.cs`)는 이 존의 진급 NPC인지, 사망 여부, 거리(`NpcData.InteractRange`), 다음 계급이 있는지, 레벨, 누적 공적치를 순서대로 검사하고 통과하면 한 계급 올린다. 결과 코드는 `RankPromoteResult`(Ok/Unknown/TooFar/Dead/LevelTooLow/MeritTooLow/MaxRank). 한 번에 한 계급씩만 오른다. 진급하면 즉시 저장하고, 능력치를 다시 계산해 통지하며, 주변(본인 포함)에 이름 통지를 다시 보내 휘장이 바뀌게 한다. 요청 빈도는 구매와 같은 제한을 나눠 쓴다.
- 보너스: `HeroStatsOf`가 레벨 배율과 판다 보너스 다음에 계급 보너스를 더한다(공격/방어/최대 체력).
- 패킷: `ZcRankNotify`(2068, rank/merit; 입장 때와 공적치/계급이 바뀔 때), `ZcRankPromoteReq`(2069, npcId), `ZcRankPromoteRes`(2070, npcId/result/rank). 다른 플레이어의 계급은 이름 통지(2055)가 싣는다. `RankPackets.cs`(서버)와 `RankPacket.cs`(뷰어)가 같은 레이아웃이다.
- 저장: `PlayerState.Rank`(byte)/`Merit`(uint)는 상태 패킷 끝의 8바이트 블록(`RankBlockSize`)과 `players.char_rank`/`merit` 열에 저장된다(계급 번호는 Rank 표의 순서라, 표에 계급을 끼워 넣으면 `Schema/011_rank_junwi.sql` 같은 이전 스크립트로 저장된 번호를 맞춘다)(`rank`는 MySQL 8 예약어라 `char_rank`). 이 열이 없는 기존 DB는 `Schema/010_player_rank.sql`을 한 번 실행한다. 새 캐릭터와 기존 캐릭터 모두 훈련병(0)으로 시작하고, 저장된 값이 표보다 크면 가장 높은 계급으로 맞춘다. 계급표가 없는 서버는 저장된 계급/공적치를 지우지 않고 그대로 들고 있다가 다시 저장한다(설정 실수로 표가 빠져도 데이터가 사라지지 않는다).
- 뷰어: 서버가 알려 준 `Rank` 표로 `NpcLogic.State`가 진급 가능(레벨과 공적치 충족)/조건 부족/최고 계급을 정하고, 대사의 `{now}`(지금 계급), `{rank}`(다음 계급), `{level}`/`{merit}`(그 조건), `{done}`(방금 오른 계급)를 채운다. 진급할 수 있게 되면 NPC 안내 배너가 계급마다 한 번 뜨고 NPC 머리 위에 "!"가 붙는다. 휘장(`RankIcon`, 모양 규칙은 `Core/Logic/RankShape`)은 대한민국 국군 계급장을 따른 방패 휘장이다(`Assets/rankicons`의 그림, 64px와 닉네임 앞 32px 판을 22px로 줄여 그린다): 훈련병은 계급장 없는 회색 방패, 병은 가로 막대 1~4개, 부사관은 금색 무궁화와 갈매기표 1~4개, 준위는 금색 마름모 1개, 위관은 은색 마름모 1~3개, 영관은 은색 무궁화 1~3송이, 장성은 은색 별 1~4개(날개, 대장은 왕관). 그림 파일이 없으면 같은 모양을 도형으로 직접 그린다. 내 이름표(22px), 다른 플레이어 이름표(19px), 파티 목록(20px) 닉네임 앞에 붙고 숲이나 잔디 위에서도 보이도록 뒤에 어두운 그림자 판을 깐다. 영웅 정보 창에는 닉네임과, 계급 휘장/이름/공적치/다음 계급까지의 막대가 있는 계급 칸이 나온다.

### 7-24. 장비

장비는 부위 5칸(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑) x 단계 6(1 일반, 2 고급, 3 희귀, 4 영웅, 5 전설, 6 신화)이다. 장비 이름은 "단계 이름 + 부위"(예: 고급 투구)이고, 카드 색은 1 흰색, 2 초록, 3 파랑, 4 보라, 5 금색, 6 진홍이다(판다 1~5단계와 같은 색, 6단계는 장비 전용).

- 데이터: `GameData/Equip.xlsx`의 `Equip` 시트가 `GameData/Equip.json`(선택)이 된다(기획자는 엑셀만 고친다). 열은 `Slot`, `Tier`, `Name`, `AttackPermille`/`DefensePermille`/`HpPermille`/`MpPermille`(천분율 보너스). 칸마다 한 행이며 같은 부위에서 단계가 오르면 보너스는 줄지 않는다. 영웅별로 표를 따로 두지 않고, 보너스는 영웅의 레벨 배율 능력치에 비례해 더해진다. 파일이 없으면 내장 기본표(`EquipDefaults`, 파일과 같은 값)로 켜지며 시작 때 경고를 남긴다. 파일은 있는데 행이 없으면 장비 기능이 꺼진다(`EquipData.Enabled`; 처치 보상과 장착 요청도 꺼진다). 뷰어도 같은 표(`GameData.Equips`)를 읽어 영웅 창 장비 탭의 능력치를 보여 주며, 파일이 없으면 같은 내장 기본표를 쓴다.
- 부위별 성격: 무기는 공격, 갑옷은 체력(+방어), 투구는 방어(+체력), 신발은 방어와 MP, 장갑은 공격(+체력). 기준 보너스는 단계별 30/60/100/150/210/260‰이고 부위마다 그 비율(무기 공격 100%, 갑옷 방어 60%와 체력 120%, 투구 방어 80%와 체력 40%, 신발 방어 50%와 MP 80%, 장갑 공격 50%와 체력 30%)을 곱한다. 한 벌을 모두 입으면 5단계 공격 +31.5%/방어·체력 +39.9%, 6단계 공격 +39%/방어·체력 +49.4%이다. 6단계는 5단계보다 소폭만 높다.
- 능력치: `StatsStaged`가 레벨 배율, 판다 보정, 장비·장신구 보너스, 계급 보너스 순으로 구한다(장신구는 7-25). 부위마다 따로 더하지 않고 천분율을 모아 한 번에 더한다(`EquipData.ApplyHeroBonus`). 전투력과 전투력 시험의 현재 값은 입고 있는 장비와 낀 장신구를 따른다.
- 보유와 장착: `ZonePlayer.EquipOwned`(부위별로 갖고 있는 단계의 비트)와 `ZonePlayer.Equip`(부위별 장착 단계, 0 = 비어 있음). 둘 다 존 스레드에서만 바꾼다. 입을 수 있는 것은 갖고 있는 장비뿐이다.
- 관리 명령: `AdminOp.EquipGive`(12, arg = 부위, 255 = 한 벌, value = 단계)는 갖게만 하고(이미 갖고 있으면 NoEffect), `AdminOp.Equip`(11, arg = 부위, value = 단계, 0 = 해제, arg 255 + value 0 = 전체 해제)는 갖고 있는 단계만 입는다(없으면 Unknown). 장착이 바뀌면 능력치와 전투력이 바로 다시 계산된다. 뷰어 관리 창의 '장비' 탭은 위에서 아래로 부위 슬롯(입은 장비 아이콘, 누르면 그 부위 선택, '전체'는 한 벌 지급/전체 해제용) - 단계 고르기 상자와 [지급] - 갖고 있는 장비 가방(고른 부위의 장비를 단계 순으로 보여 주고 입고 있는 것에 '착용' 표시, 누르면 선택) - [장착] [해제]를 둔다. [장착]은 가방에서 고른 장비를 그 부위에 입히며 입고 있던 장비는 그것으로 교체된다. [지급]은 지급한 장비를 바로 장착할 수 있게 골라 둔다. 표가 꺼진 서버(Equip.json 은 있는데 행이 없는 경우)에서는 두 명령이 `NoData`로 답한다.
- 현황 통지: 서버는 입장 때와 지급/장착/해제 때 `ZcEquipNotify`(2077, 부위별 입은 단계 5바이트 + 갖고 있는 단계 비트 5바이트)를 본인에게 보낸다. 뷰어는 `WorldModel.MyEquip`/`MyEquipOwned`로 받아 영웅 정보 창(`HeroWindow`)의 "장비" 탭(투구/무기/갑옷/장갑/신발 슬롯 5칸과 부위별 장비 이름 목록, 입은 장비는 그 부위의 아이콘과 단계 색 테두리로 채워지고 빈 칸은 흐린 실루엣)과 관리 창 아이템 탭의 장비 분류가 같은 슬롯 칸(`UiEquipSlot`)으로 그린다. 장비는 따로 창을 두지 않으며 영웅 창의 장비 칸은 보기 전용이다. 가방 창의 장비 탭은 갖고 있는 장비를 칸으로 보여 주고 [장착](더블클릭/우클릭 포함)으로 입힌다(입고 있는 칸은 비활성).
- 저장: 입은 단계와 갖고 있는 단계는 `PlayerState.Equip`/`EquipOwned`(부위 5칸, 바이트)이고 DB 에는 `player_equip` 표의 행(분류 1 = 장비 부위)으로 저장된다(스키마 `018_player_equip_rows.sql`, 아래 7-27). 상태 패킷에서는 계급·장비 블록(`RankBlockSize`)에 실린다. 지문은 구역 11(`Equip`)이다. 입은 것도 갖고 있는 것도 없는 칸은 행이 없다.
- 처치 보상: `DropGroup` 표의 장비 행(`Kind` 3, `RefId` = `Slot` 0~4 또는 255 = 아무 부위, `Tier` 1~6, `ChancePermille` 1~1000)이 몬스터에 풀린다. 행마다 독립적으로 굴리며, 맞으면 처치자가 그 장비를 바로 갖게 된다(지면에 떨어뜨리지 않으므로 소유권 시간/줍기/소멸이 없다). 이미 갖고 있는 부위/단계는 나오지 않는다(255 행은 그 단계를 아직 갖지 않은 부위 중 하나를 고르고, 모두 갖고 있으면 나오지 않는다). 소환수나 처치자가 플레이어가 아닌 경우, 장비 표가 꺼진 서버, 드롭표가 없는 몬스터는 주지 않는다. 한 번 잡아 얻을 수 있는 장비는 최대 16칸이다. 파일이 없으면 장비를 떨어뜨리지 않고, 있는데 값이 틀리거나(몬스터가 없음, Equip 표에 없는 칸) 형식이 틀리면 시작을 막는다. 기본 데이터는 약한 몬스터가 낮은 단계를, 보스가 높은 단계(최고 단계는 마지막 보스)를 낮은 확률로 준다.
- 획득 통지: 얻으면 서버가 `ZcEquipNotify`(현황) 한 번과 얻은 칸마다 `ZcEquipGainNotify`(2080: 부위 u8, 단계 u8)를 보내고 바로 저장한다(현황이 먼저 온다). 뷰어는 `WorldModel.EquipGains`에 쌓고(최대 16, 넘치면 오래된 것부터 버린다) 로그에 "장비 획득"을 남긴다.
- 장착 요청: `ZcEquipWearReq`(2078: 부위 u8, 단계 u8)를 보내면 서버가 갖고 있는 장비만 입히고(그 부위에 입고 있던 것은 벗겨져 갖고 있는 채로 남는다) 능력치와 전투력을 다시 계산해 `ZcEquipNotify`로 알리고 바로 저장한다. 결과는 `ZcEquipWearRes`(2079: 결과 u8, 부위, 단계)로 온다: `Ok`/`Unknown`(없는 칸이거나 장비 표가 꺼짐)/`NotOwned`/`Dead`/`AlreadyWorn`. 관리 명령(`AdminOp.Equip`)과 달리 `AdminCommands`와 무관하게 동작하며(자기 캐릭터가 가진 장비만 입는다) 해제는 없다. 빈도 제한은 구매와 같은 묶음(`Purchase`)을 쓴다.
- 장착 제안: `EquipGainPrompt`(뷰어 Core/Ui)가 프레임마다 획득 큐를 비우고, 얻은 장비가 지금 입은 것보다 단계가 높으면(빈 부위 포함) `EquipGainWindow`를 오른쪽 아래에 띄운다. 전투를 막지 않도록 모달이 아니다. 지금 입은 장비와 바뀌는 보너스(공격력/방어력/체력/MP 증감)를 보여 주고 [장착]은 요청을 보내고 [나중에]/X 는 그냥 닫는다(장비는 그대로 갖고 있고 가방/관리 창에서 입을 수 있다). 한 번에 하나만 묻고, 같은 부위에서 여러 번 얻으면 마지막 것만 묻는다. 묻기 전에 같거나 더 좋은 장비를 입었거나 연결이 끊기면 알아서 닫는다.
- 장비 창과 패키지로 장비를 주는 경로는 이 단계의 범위가 아니다.
- 그림: 장비 부위(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑)와 장신구 종류(5 + 종류: 5 반지, 6 목걸이, 7 귀걸이, 8 부적, 9 징표, 10 발찌)의 아이콘은 `Assets/equipicons/equip_<번호>_<단계>.png`(128px, 투명 배경, 단계 1~6 = 일반 ~ 신화)가 있으면 그것을 먼저 쓰고(`EquipIcons`, `DockIcons.Draw`), 없거나 빈 칸 실루엣(단계 0)이면 코드로 그린다(`EquipArt`). 가방 장비 탭, 장비 창, 영웅 정보 창, 획득 제안 창, 강화 창, 임무 보상이 모두 같은 그림을 쓴다.
- 전투 화면 하단 UI 틀: `Assets/hud/hud_frame.png`(1384x230, 금테 슬레이트 틀)를 화면 아래 가운데에 놓고, 그림의 구멍 자리에 코드로 그린 내용(HP/MP 구슬 액체, 스킬 칸 9개 = 기본 공격 + 스킬 8)을 얹는다. 그림에 없는 자동 전투 단추(왼쪽)와 체력/마나 물약 + 순간이동 캡슐 칸(오른쪽)은 같은 금테/슬레이트 양식으로 `HudFrame` 이 코드로 그린 판 위에 놓는다. 구멍 좌표와 배치는 `HudFrame` 한 곳에 모여 있고, 그리기와 누름/툴팁 판정이 같은 값을 쓴다. 묶음 전체의 배율은 `min(0.5, (화면 폭-400)/묶음 폭)`(오른쪽 아래 미니맵을 비운다)이고, 상태 줄과 시전 막대는 묶음 위쪽에 놓는다. 스킬 칸이 9개라 화면에는 스킬 8개까지 보인다. 그림이 없거나 크기가 다르면 예전 코드 그림 하단 UI로 그린다.
- 전투 화면 왼쪽 위 UI 틀: `Assets/hud/hud_top.png`(2186x199, 알약 사이마다 16px 빈 바탕을 끼워 칸이 서로 떨어져 있다: 원본 `Tools/hud_source/hud_top_base.png` 를 `Tools/widen_hud_top.py` 가 넓힌다. 경험치 막대 구간을 가로로 늘린 그림)를 왼쪽 위에 놓는다(배율 0.26~0.42, 오른쪽 창 단추 판 앞까지만). 위 줄은 영웅 경험치(파랑 유리관), 아래 줄은 판다 경험치(초록)이고 양 끝의 원 구멍에 초상과 레벨을 그린다. 유리관은 그림에 가득 찬 모양이라 빈 만큼을 어두운 색으로 덮고 가운데에 수치를 적는다. 오른쪽의 빈 알약 다섯 칸은 골드/레드/블루 다이아/전투력/도움말이며 아이콘(재화 그림, 전투력 문장 `Assets/hud/combat_power.png`(없으면 코드로 그린 칼 문양), "?")과 숫자(또는 이름)를 코드가 그린다(다른 재화는 보이지 않는다). 좌표는 `HudTopFrame` 한 곳에 있다. 정보 창, 보스 체력바, NPC 안내/돌진 배너는 틀 아래로 내려간다. 그림이 없거나 크기가 다르면 예전 코드 그림 윗줄로 그린다.
- 영웅 초상: `Assets/heroicons/hero_<영웅 번호>.png`(128px, 투명 배경, 1 전사/2 궁수/3 마법사/4 수도사의 머리와 어깨)를 경험치바(틀)의 왼쪽 원 구멍이 쓴다. 파일이 없는 영웅은 3D 모델을 한 번 그려 만든 초상으로 대신한다.
- 창 공통 틀: `Assets/ui/window_frame_0.png`(별 배지)·`window_frame_1.png`(가방 배지) 756x1018 투명 그림(만들기: `Tools/make_window_frame.py`, 원본 `Tools/ui_source/window_frames.png`; 금 테두리와 푸른 보석만 남기고 안쪽은 투명). `UiWindow.Skinned`(호스트가 그림 유무로 설정)이면 모든 창(너비 212 / 높이 190 이상)이 `UiIconKind.WindowFrame`(id = `UiWindow.Variant`)으로 호스트(`WindowFrameArt`)에 틀을 요청한다. 호스트는 그림을 0.5 배로 줄여 모서리(배지·X 단추), 윗줄/아랫줄(가운데 보석), 옆줄로 잘라 창 크기에 맞춰 이어 붙이며 모서리와 보석은 늘리지 않는다. 안쪽 바탕은 `UiWindow` 가 칠하고, 제목은 배지 오른쪽(x 54)에, 닫기 단추는 그림에 구워진 X 자리(오른쪽 위 30x30)에 놓여 올렸을 때의 빛만 그린다. 가방 창은 `Variant = 1`. 틀을 쓰는 창은 지정한 높이보다 `UiWindow.SkinExtraH`(20)만큼 높게 만들어, 아래쪽 단추/칸이 틀의 아래 모서리 장식에 겹치지 않게 한다(안쪽 배치는 그대로). 그림이 없거나 창이 작으면 예전 코드 그림 틀을 쓴다.
- 창 안 위젯 모양(`Core.Ui.UiSkin`): `UiWindow.Skinned` 일 때 틀 그림과 맞춰 코드로 그린다(그림 파일 없음). 고른 탭과 주요 단추(`UiButtonStyle.Primary`)는 금빛, 고르지 않은 탭과 보통 단추는 강철빛, 위험 단추(`Danger`)는 붉은빛(모두 위 광택 + 어두운 바깥 윤곽 + 밝은 안쪽 선, 올리면 밝아지고 누르면 어두워지며 1px 내려간다). 아이템/스킬 칸(`UiDraw.SlotFrame`)은 어두운 바탕에 은빛 테두리(찬 칸은 등급색 테두리와 안쪽 빛), 반투명 `UiPanel` 은 어두운 남빛 바탕에 가는 테두리. 닫기/납작(`Flat`) 단추는 그대로다. 틀 그림이 없으면 예전 모양으로 그린다.
- 글자 앞 아이콘: `Assets/ui/glyphs.png`(64px 칸 8열 x 4줄: 능력치/재화/기록 아이콘과 단추 안 아이콘은 새 아이콘 시트(`Tools/ui_source/icon_sheet.png`, `button_sheet.png`)에서 `Tools/make_ui_art_from_sheets.py` 가 잘라 만들고, 시트에 없는 물약/안내/스킬/계급/경험치/가방은 `Tools/make_glyph_icons.py` 가 코드로 그린다)의 칸 번호가 `UiGlyph`(공격력, 방어력, 공격/이동 속도, 사거리, 초당 공격력, 체력/MP 회복, 체력, MP, 처치, 사망, 총/받은 피해, 전투력, 공적치, 물약, 안내, 정렬, 확장 ...)이고, `UiSkin.Glyph`/`UiGlyphView`/`UiButton.Glyph` 가 `UiIconKind.Glyph` 로 호스트(`GlyphArt`)에 요청한다. 그림이 없으면 `UiSkin.GlyphOn` 이 false 라서 아이콘 자리를 비우지 않고 글만 그린다. 영웅 정보 창(전투력, 공적치, 체력/MP 막대, 능력치 8줄, 기록 4칸)과 가방 창(물약 보관, 안내 칸, 정렬/확장 단추)이 쓴다.
- 단추 바탕 그림: `Assets/ui/btn_steel.png`(보통 단추, 고르지 않은 탭)·`btn_gold.png`(주요 단추, 고른 탭)는 높이 96에 왼쪽 끝 23 | 가운데 늘리는 줄 14 | 오른쪽 끝 23 폭의 세 조각이다(단추 그림 시트에서 글자와 아이콘을 뺀 바탕만 잘라 만든다). `UiSkin.Steel/Gold` 가 `UiIconKind.ButtonFace`(id 0 강철, 1 금빛)로 호스트(`ButtonArt`)에 요청하고, 올림/누름/꺼짐은 그 위에 코드가 덧칠한다. 위험 단추(붉은색)는 그림이 없어 코드로 그린다. 그림이 없으면(`UiSkin.ButtonArtOn` false) 코드로 그린 단추 모양을 쓴다. 영웅 창 스킬 아이콘 중 강타(1), 회전베기(2), 정밀사격(3), 전투 함성(7), 수호의 방패(17)는 같은 시트의 스킬 아이콘으로 바꿨다.
- 오른쪽 위 창 단추 판: `Assets/hud/hud_menu.png`(583x408, 5x3 칸 + 오른쪽 접기 홈)가 있으면 `UiDock.Skinned` 로 칸 자리와 접기 손잡이를 그 그림 좌표(배율 0.5)에 맞춘다. 판 그림은 호스트(`DockFrameArt`)가 `UiIconKind.DockFrame` 요청으로 그리고, 단추 몸통/아이콘/배지는 예전과 같은 코드 그림이다. 접으면 판이 오른쪽으로 미끄러져 사라지고, 판 그림의 오른쪽 홈(금 단추 포함)과 같은 그림이 화면 가장자리에 남아 손잡이가 된다(펴진 상태와 모양이 같다). 그림이 없으면 예전 코드 그림 판을 쓴다.

### 7-25. 장신구

장신구는 칸이 하나뿐이고 종류(0 반지, 1 목걸이, 2 귀걸이, 3 부적, 4 징표, 5 발찌) x 단계 6(1 일반 ~ 6 신화)을 골라 낀다. 종류마다 효과가 다르다.

- 데이터: `GameData/Equip.xlsx`의 `Accessory` 시트가 `GameData/Accessory.json`(선택)이 된다. 열은 `Kind`, `Tier`, `Name`, `AttackPermille`, `DefensePermille`, `HpPermille`, `MpPermille`, `ExpPermille`, `MeritPermille`, `SpeedPermille`이고 모두 천분율(100 = +10%)이다. 효과는 열로 정해지므로 새 효과는 열을 더해 붙인다. 샘플은 반지 = 공격, 목걸이 = 방어+체력, 귀걸이 = MP, 부적 = 경험치, 징표 = 공적치, 발찌 = 이동 속도다. 같은 종류에서 단계가 오르면 값은 줄지 않는다. 표가 없으면 기능이 꺼진다.
- 능력치와 전투력: 반지/목걸이/귀걸이의 공격/방어/체력/MP 보너스는 `StatsStaged`의 레벨 배율, 판다, 장비·장신구, 계급 순서 가운데 장비 단계에서 장비와 함께 더해지고 전투력에 들어간다. 부적(경험치)과 징표(공적치)는 전투력에 영향이 없다.
- 이동 속도(발찌): 낀 장신구의 `SpeedPermille`이 영웅의 기본 속도에 곱해져 엔티티의 기본 속도가 되고(`HeroSpeedOf`, 입장 때와 `ApplyHeroStats`), 이동속도 버프(%)는 그 위에 겹친다(속도 = 영웅 속도 x (1 + 발찌) x (1 + 버프)). 이동 중에 바뀌면 `FieldZoneBase.ChangeBaseSpeed`가 주변과 본인에게 새 속도로 이동을 다시 알려 위치가 어긋나지 않게 하고, 본인에게는 `ZcHeroStatsNotify.Speed`로도 알린다. 능력치가 아니므로 전투력은 그대로다. 보너스는 500(+50%) 이하여야 하고, 서버는 시작할 때 표의 가장 큰 발찌 보너스와 가장 큰 이동속도 버프가 겹친 최고 속도로 AOI 시야와 몬스터/보스 도달 거리를 검증한다(`ValidateMonsters`).
- 보유와 장착: `ZonePlayer.AccOwned`(종류별로 갖고 있는 단계의 비트, `1 << 단계`)와 `AccKind`/`AccTier`(낀 것, 단계 0 = 안 낌). 갖고 있는 것을 끼면 끼고 있던 것은 벗겨져 갖고 있는 채로 남는다.
- 전투 중 교체 금지: 때리거나 맞으면 `CombatUntilMs = NowMs + AccessoryData.CombatLockMs`(5초)가 되고, 그 전에는 `InCombat`이라 장착이 `InCombat`으로 거절된다. 사망 중에도 바꿀 수 없다.
- 보상 비율: 몬스터를 처치하면 경험치와 공적치에 부적/징표의 몫이 더해진다(공적치는 기본 경험치에서 정한 뒤 징표를 곱한다). 소수점 이하는 버리지 않고 플레이어별 이월값(`ExpBonusCarry`/`MeritBonusCarry`, 저장하지 않음)에 쌓았다가 1이 넘으면 얹으므로 작은 값에서도 평균적으로 비율이 맞고 부풀지도 않는다.
- 처치 보상: `DropGroup` 표의 장신구 행(`Kind` 4, `RefId` = 종류 0~5 또는 255 = 아무 종류, `Tier` 1~6, `ChancePermille` 1~1000)이 몬스터에 풀린다.
- 패킷(손으로 쓴 것, Packet.xlsx에서 만들지 않는다. `AccessoryPackets.cs`): `ZcAccessoryNotify`(2081: 낀 종류, 낀 단계, 종류별 갖고 있는 단계 비트 6바이트, 입장 때와 바뀔 때), `ZcAccessoryWearReq`(2082: 종류 u8, 단계 u8), `ZcAccessoryWearRes`(2083: 결과, 종류, 단계), `ZcAccessoryGainNotify`(2084: 종류, 단계). 결과 `AccessoryWearResult`는 0 Ok, 1 Unknown, 2 NotOwned, 3 Dead, 4 AlreadyWorn, 5 InCombat. 요청은 구매 부류(`RequestKind.Purchase`)로 제한한다.
- 저장: 낀 종류/단계와 종류별로 갖고 있는 단계는 `PlayerState.AccKind`/`AccTier`/`AccOwned`이고 DB 에는 `player_equip` 표의 행(분류 2 = 장신구 종류, 낀 종류의 행에 `worn_tier`)으로 저장된다(7-27). 상태 패킷에서는 계급·장비 블록(`RankBlockSize`)의 장신구 8바이트에 실린다. 지문은 장비와 같은 구역 11(`Equip`)이다.
- 뷰어: 장신구는 따로 창 없이 가방의 장비 탭(부위 보기 '장신구')에서 고르고 [장착]하며(전투 중이면 거절 사유를 표시), 영웅 정보 창의 장비 탭이 낀 장신구를 6번째 칸으로 보여 주고 장비 합계에 더한다. 표에 없는 종류는 나오지 않는다. 관리 도구의 전투력 탭은 이 표로 장신구 가정을 고른다(관리 명령의 전투력 시험).

### 7-27. 장비 강화와 승급

강화는 부위 6칸(장비 5 + 장신구 묶음, `EnhanceData.Slots`)마다 레벨 0~10을 올리는 것이다. 장신구는 종류와 단계를 가리지 않고 한 칸으로 묶는다. 강화 레벨은 단계(티어)가 바뀌어도 부위에 남고, 그 부위 장비 보너스(천분율)에 `1000 + 누적 보너스`를 곱한다. 장신구 묶음은 공격/방어/체력/MP 보너스에만 곱하고 경험치/공적치/이동 속도 효과에는 곱하지 않는다. 승급은 같은 부위/종류에서 갖고 있는 가장 높은 단계의 다음 단계(전설, 신화)를 조각과 골드로 얻는 것이다.

- **데이터**(손으로 쓴 표, 서버 `EnhanceRows.cs`, 뷰어 `GameData`): `Enhance.json`은 레벨마다 한 행이다(`Level` 1부터 끊김 없이, `RatePermille` 성공률, `StoneItemId`/`Stones` 재료, `Gold`, `FailDown`/`Floor` 실패 때 하락과 하한, `ProtectItemId` 보호권, `PityStepPermille`/`PityGuarantee` 연속 실패 보정과 보장, `BonusPermille` 누적 능력치 보너스). `EquipUpgrade.json`은 `Category`(1 장비, 2 장신구)와 `Tier`(2~6)마다 `PieceItemId`/`Pieces`/`Gold`를 둔다. 표가 비어 있으면 그 기능이 꺼진다. `Validate`가 재료/보호권 아이템과 재화(골드만), 가방 상한을 확인하고 서버가 시작할 때 실패하면 멈춘다.
- **기본 표**: +1~+5는 하락이 없고 강화석 1/2/3/4/6개, 골드 700~6700, 성공률 100/95/90/80/70%다. +6~+10은 고급 강화석 2/3/4/6/8개, 골드 10700~53300, 성공률 60/50/40/30/20%이고 실패하면 레벨이 -1(하한 +5)이며 보호권(`1303`)으로 막는다. 연속 실패마다 성공률이 5%p 오르고 +6~+10은 6/7/8/9/10회 연속 실패에서 성공이 확정된다(천장).
- **판정**: `EnhanceData.Resolve`가 굴림(0~999)과 연속 실패 횟수로 성공/실패/하락/보호권 사용을 정하고, 존이 비용 확인(강화석, 골드, 보호권) -> 굴림 -> 소모 -> 반영(`ApplyHeroStats`로 능력치와 전투력 다시 계산) -> 저장(`SaveNow`)을 한 번에 한다. 보호권은 실제로 하락을 막았을 때만 소모한다. 하락할 수 없는 구간(`FailDown`이 아니거나 하한 이하)에서 오는 보호 요청은 무시한다(보호권을 요구하지 않는다). 하락할 수 있는데 보호권이 없으면 `NoProtect`다. 굴림은 `BattleZone.EnhanceRoll`로 시험이 고정한다.
- **승급**: `UpgradeOnce`가 갖고 있는 가장 높은 단계 + 1을 목표로 삼는다(없으면 `NeedLower`, 이미 신화면 `AlreadyOwned`, 표나 장비표에 그 칸이 없으면 `Unknown`). 조각과 골드를 내면 그 단계를 갖게 되고(`GiveEquip`/`GiveAccessory`, 입히지는 않는다) 장비 현황/획득 통지를 보낸다. 아래 단계 장비는 남는다.
- **재료**: 강화석(1301), 고급 강화석(1302), 보호권(1303), 전설 조각(1311), 신화 조각(1312)은 `Consumable.json`의 `Material: true` 아이템이다. 가방에 쌓이고 `ZcItemUseReq`로는 쓸 수 없다(`NotUsable`). 몬스터가 떨어뜨리지 않고 데이터 보상으로 푼다. 지금은 성장 이벤트 2(기간 없음)의 레벨 14~45 목표(강화석, 고급 강화석, 보호권, 전설 조각)와 출석 이벤트 2/3(15/30일)의 7/14일, 5/10/20/25/30일 보상에 들어 있고, 임무/업적/패스는 이후에 같은 방식으로 더한다.
- **패킷**(손으로 쓴 것, `EnhancePackets.cs`, 뷰어 `EnhancePacket.cs`가 같은 레이아웃): `ZcEnhanceStateReq`(2103), `ZcEnhanceNotify`(2104: 부위별 레벨 6바이트 + 연속 실패 6바이트, 입장 때와 강화 성공 때), `ZcEnhanceReq`(2105: 부위, 보호권 사용), `ZcEnhanceRes`(2106: 결과, 성공, 부위, 레벨, 연속 실패, 하락, 보호권 사용, 이번 성공률), `ZcUpgradeReq`(2107: 분류, 번호), `ZcUpgradeRes`(2108). 요청은 구매 요청과 같은 속도 제한 그룹(`RequestKind.Purchase`)이다. 결과 코드는 `EnhanceResult`(Ok, Unknown, Dead, MaxLevel, NoStone, NoGold, NoProtect, NotOwned)와 `UpgradeResult`(Ok, Unknown, Dead, NeedLower, AlreadyOwned, NoPiece, NoGold)다.
- **상태와 저장**: 부위별 레벨과 연속 실패는 `ZonePlayer.EnhanceLevel`/`EnhanceFail`, 상태 패킷 맨 끝의 강화 블록(`PlayerState.EnhanceBlockSize`, 성장 블록 뒤)에 실린다. 지문 구역은 12(`Enhance`)이고 구역 수는 13이다. 복원할 때 표가 켜져 있으면 레벨을 표의 최대로 맞추고, 표가 없는 서버는 값을 그대로 들고 있다가 다시 저장한다.
- **DB**(스키마 `018_player_equip_rows.sql`): `player_equip(char_id, category, slot, worn_tier, owned_mask)`는 행 하나가 장비 부위(분류 1) 또는 장신구 종류(분류 2)다. `player_enhance(char_id, slot, level, fail_streak)`는 강화한 부위만 행이 있다. 이전 버전의 `players.equip_worn`/`equip_owned`/`acc_worn`/`acc_owned` 열은 이 스크립트가 한 번 옮겨 담고 서버는 더 이상 읽거나 쓰지 않는다(릴리스 뒤 직접 지운다). 서버를 올리기 전에 이 스크립트를 먼저 실행해야 한다. 저장은 바뀐 구역(장비 11, 강화 12)만 `player_equip`/`player_enhance`를 통째로 갈아 끼운다.
- **뷰어**: 도크의 [강화] 버튼이 `EnhanceWindow`를 연다. [강화] 탭은 부위 6칸의 레벨과 고른 부위의 다음 단계 성공률(연속 실패 보정 포함), 능력치 보너스 변화, 실패 규칙, 필요한 재료와 보유량, 보호권 선택(하락할 수 있는 구간에서만), [강화] 버튼이다. [승급] 탭은 장비 5부위와 장신구 6종류의 가장 높은 단계와 다음 단계 재료/골드, [승급] 버튼이다. 확률과 비용 판정은 서버가 하고 창은 표와 현황으로 미리 계산해 보여 줄 뿐이다. 서버가 없으면 요청은 거절된다(`LocalEnhanceBackend`).

### 7-26. 퀘스트(임무)

튜토리얼, 본편, 서브, 일일 임무의 정의는 `Quest.xlsx`(시트 Quest / QuestObjective / QuestReward) 한 권에 둔다. 변환기가 시트별 JSON(`Quest.json`, `QuestObjective.json`, `QuestReward.json`)으로 내보내고, 행 형식은 `ZoneCore/QuestData.cs` 가 직접 읽는다(`QuestData.TryParse`, 서버 구동은 `GameDataLoader.LoadQuests`). 진행은 서버가 판정하고 저장한다(`ZoneServer/BattleZone.Quest.cs`, 순수 진행 엔진은 `ZoneCore/QuestBook.cs`). 뷰어의 퀘스트 창은 아직 없고, 서버는 아래 패킷으로 현황을 알린다.

- **분류(Category)**: `Tutorial`(첫 걸음 13개, 새 캐릭터가 자동으로 시작하고 건너뛸 수 있다), `Main`(본편 15개: 1장 "죽림의 부름" 101~108, 2장 111~117), `Side`(서브 31개: 판다 펫, 장비/장신구, 계급 진급, 상점/스킬/우편, 사냥, 대나무 숲지기 린의 연작 371~373, 대나무 장인 죽봉의 연작 381~383, 판다 돌보미 담의 연작 391~392), `Daily`(일일 4개, `Repeat=Daily`, KST 자정에 초기화). 표의 퀘스트는 최대 128개다.
- **열리는 조건**: 선행 퀘스트(`PrereqId`)를 끝내고 `MinLevel` 에 이르면 열린다. 튜토리얼은 1~13 한 줄이고 본편은 그 뒤(101 → 108 → 111 → 117)로 이어진다. 일일은 선행이 없고 서브는 선행 없이 레벨만 본다. `GiverNpcId` 가 비면 열리자마자 자동으로 시작하고, `TurnInNpcId` 가 비면 목표를 다 채우는 즉시 완료한다(표의 퀘스트는 모두 이렇다: 받는 것만 NPC 에게서 하고, 목표를 채우면 NPC 에게 가지 않아도 보상이 바로 지급된다. 완료 NPC 를 채우는 퀘스트는 지금 없지만 그 길(NPC 에게 가서 보상을 받는 흐름)은 남아 있다. 가방이 가득 차면 자리가 날 때까지 막혀 있다가 저절로 끝난다). 한 캐릭터가 동시에 진행하는 퀘스트는 최대 16개다. 본편과 튜토리얼은 포기할 수 없고(이야기가 끊긴다) 서브와 일일만 포기한다.
- **목표(QuestObjective)**: 퀘스트마다 1~8개를 번호 순으로 모두 채워야 완료한다. 종류와 판정:
  - 사건을 세는 목표: `Kill`(영웅이나 판다가 잡은 몬스터), `UseSkill`(시전 횟수), `Pickup`, `UseItem`, `BuyItem`(상점에서 산 수량), `BuySkill`(상점 스킬 구매), `TalkNpc`(NPC 근처에서 대화), `OpenWindow`(클라이언트가 창을 열었다고 알린다). 대상 ID 가 0 이면 무엇이든 센다.
  - 위치 목표: `Reach`(좌표 원), `EnterRegion`(지도의 이름 붙은 지역). 서버가 아는 플레이어 위치가 목표의 원 안에 있을 때만 채운다.
  - 상태 목표: `ReachLevel`, `Promote`(계급), `GetPet`(판다 단계), `PetLevel`(판다 레벨), `WearEquip`(해당 단계 이상을 입은 부위 수), `WearAccessory`(해당 단계 이상의 장신구). 서버가 현재 모습으로 맞추며 진행은 줄지 않는다(받기 전에 이룬 것도 받는 순간 채워진다).
  `ZoneId/X/Y/Radius` 는 있으면 월드맵 이동 안내의 목적지이고, 사냥 목표의 안내 지점은 그 몬스터의 서식지(Spawn)와 같다. `Text` 는 목표 한 줄(진행도 (현재/목표)는 화면이 붙인다), `Tip` 은 처음 한 번 보여 주는 도움말이며 `{Key:동작}` 은 플레이어가 지금 설정한 키로 바뀐다(동작 이름은 키 설정의 `BindAction` 과 같다).
- **보상(QuestReward)**: 한 줄에 재화, 소모품, 영웅 경험치(`HeroExp=true`), 장비 한 점(`EquipSlot/EquipTier`), 장신구 한 점(`AccKind/AccTier`) 중 하나를 준다. 장비와 장신구는 갖게만 하고 입히지 않는다. 유료 재화는 줄 수 없다. 아이템 보상이 가방에 안 들어가면 우편(보관 30일)으로 보내고, 우편함도 가득이면 완료하지 않고 `BagFull` 로 알린다(아무것도 바뀌지 않는다). 건너뛰기로 끝낸 첫 걸음은 보상이 없다.
- **경험치 배분**: 튜토리얼 보상(영웅 경험치와 영웅 경험치 물약)은 레벨 5에 필요한 누적 경험치에서 250 이내로 모자라게 짜서 마지막 몇 번의 사냥으로 5레벨이 되고, 레벨 6을 넘기지 않는다. 일일 경험치는 본편보다 작다(성장은 본편이 이끈다).
- **서버 판정**: 클라이언트는 "무엇을 하고 싶다"만 보낸다. 사건 훅(처치/스킬/줍기/사용/구매)은 진행을 세고 표시만 하며, 존 틱이 플레이어마다 상태 목표 동기화, 위치 판정, 자동 시작, 자동 완료(연쇄 포함), 날 바뀜 정리, 알림을 한 곳에서 처리한다(바뀐 플레이어는 즉시, 아니면 0.5초마다 훑는다. 다만 사건/요청으로 표시된 변화, 날 바뀜, 받을 자리가 나기를 기다리는 자동 완료, 남은 위치 목표가 없고 상태 목표가 보는 모습(레벨/계급/판다/장비/장신구)도 그대로면 그 훑기는 건너뛴다). 진행(`QuestBook.Progress`)은 자기 퀘스트 정의를 들고 있어 훑을 때마다 표에서 다시 찾지 않는다. 받기/완료는 사망, NPC 가 이 존에 있는지와 거리, 받는/완료하는 NPC 가 그 퀘스트의 것인지, 선행/레벨/동시 진행 수를 본다.
- **저장**: `PlayerState` 상태 패킷 끝의 퀘스트 블록(진행 중 16 x 20바이트, 끝낸 것 128 x 4바이트 = 836바이트), 지문(`PlayerStateFingerprint` 9번째 구역), MySQL `player_quest` 표(스키마 014)에 저장한다. 날이 지난 일일, 표에서 사라진 퀘스트, 한도를 넘는 기록은 입장 때 버린다. 퀘스트 표가 없는 서버는 받은 기록을 건드리지 않고 그대로 돌려 저장한다.
- **패킷(2085~2088)**: `ZcQuestReq`(받기/완료/포기/건너뛰기/대화/창 열기/현황 요청), `ZcQuestRes`(요청 결과와 서버가 스스로 알리는 시작/완료/건너뜀/일일 만료/목표 달성), `ZcQuestNotify`(진행 중인 퀘스트의 진행과 끝낸 퀘스트 전체, 입장 때와 목록이 바뀔 때), `ZcQuestProgress`(진행 한 줄). 요청은 요청은 자기 종류(`RequestKind.Quest`, 초당 5회/버스트 10)의 빈도 제한을 쓴다.
- **뷰어**: 표는 서버와 같은 JSON 을 `GameData` 가 읽고(`QuestRow`), 현황은 `WorldModel.Quest*` 가 서버가 알려 준 대로 보관한다. `QuestViewBuilder` 가 현황과 표로 목록을 만든다: 완료할 수 있는 것, 진행 중인 것(받은 순), 지금 받을 수 있는 것(표의 순서). "받을 수 있음"은 서버와 같은 규칙(NPC 에게서 받고, 진행 중이거나 오늘 끝낸 것이 아니고, 선행을 끝냈고, 레벨이 된 것)으로 가린다. 퀘스트 창(`QuestWindow`, 독 단추 "퀘스트"(두루마리와 금빛 느낌표 아이콘 `UiIconKind.Quest`)에 완료할 수 있는 수 배지)은 목록 줄마다 진행 막대를, 수량 목표마다 작은 막대를, 보상마다 아이콘(영웅 경험치는 EXP 딱지)을 그려 목표 진행, 보상, 이야기를 보이고 포기(서브/일일)와 첫 걸음 건너뛰기만 한다. 받기와 완료는 NPC 에게서 한다: NPC 를 누르면 대화했음을 서버에 알리고(대화 목표), 그 NPC 가 내줄 퀘스트(완료할 수 있는 것이 먼저, 그 다음 받을 수 있는 것)는 대화창 없이 바로 받고 완료하며 결과는 알림으로 보인다(`QuestQuick`: 본편(Main) 퀘스트의 완료만 마무리 이야기를 보이도록 `QuestNpcWindow`(완료, [다음 퀘스트], 본래 이야기가 있는 NPC 는 [다른 이야기])를 연다). 퀘스트만 처리한 NPC 는 대화창을 열지 않고, 상점/진급/판다 선물처럼 본래 이야기가 있는 NPC 는 처리 뒤에 기존 대화창을 연다. 추적창의 줄이나 퀘스트 창의 진행 중 목표 줄을 누르면 그 목표를 하러 간다: 처치 목표는 지금 보이는 가장 가까운 그 몬스터에게 다가가 공격하고(안 보이면 그 몬스터의 가장 가까운 출현 지점으로 가다가, 가는 도중 보이는 순간 바로 다가가 공격한다. 90초가 지나거나 직접 조작하면 그만둔다), 대화/창 열기 같은 목표는 해당 NPC/창으로 간다. 요청은 하나씩 보내고 답이 올 때까지 같은 종류를 막으며(8초 안에 답이 없으면 실패로 끝낸다), 서버가 스스로 알리는 일(시작/완료/목표 달성/일일 초기화)은 토스트와 로그로 보인다. 창 열기와 대화 목표는 그 목표(그 NPC)가 진행 중일 때만 서버에 알리고, 창 순번은 `QuestData.Windows` 와 같다. 화면 왼쪽(`UiTracker.AtLeft`, 끄면 오른쪽)에는, 위쪽 경험치·판다 막대와 정보 카드(`HudRenderer.LeftStackBottom`), 대상 창, 파티 창(`CombatHud.TargetBottom/PartyBottom`) 바로 아래에서 시작하는 추적창(대상이 생기고 사라지면 부드럽게 옮겨 간다)(`UiTracker`, 라이브러리 `Core.Ui`)이 진행 중인 퀘스트를 최대 5건 보인다: 분류 색 띠와 [분류] 표시가 붙은 퀘스트 이름, 진행 막대, 채우지 못한 목표(진행 (현재/목표)), 목표를 다 채운 것은 완료 NPC 안내. 머리줄을 누르면 접고 펴며, 줄을 누르면, 완료할 수 있는 퀘스트(이 존에 완료 NPC 가 있을 때)는 그 NPC 에게 자동으로 가서(`GoTurnIn`, 이동 배너 위 글 "퀘스트 완료") 도착하면 그 퀘스트의 완료·보상 대화(`QuestNpcWindow`, `UiNpcTalk.FocusQuest`)를 바로 열고, 진행 중인 퀘스트는 안 채운 첫 목표를 바로 한다(`GoObjective`): 창 열기는 그 창을 열고, 구입은 상점, 아이템 사용은 가방, 장비·장신구 착용은 영웅 창을 열며, 대화·진급·판다 받기는 그 NPC 에게 자동으로 가고, 위치가 있는 목표는 그 위치(`QuestGuide.SpotOf`)로 간다. 할 일을 바로 정할 수 없는 목표(위치 없는 처치 등)만 퀘스트 창에서 연다. 머리줄 오른쪽 초록 알약은 완료할 수 있는 수다. 자동 전투 단추와 채팅 줄을 가리지 않도록 아래 한계(`MaxBottom`, 화면 아래에서 210px 위)를 넘는 줄은 "…" 로 줄인다. 도움말(`Tip`)은 진행 중인 퀘스트의 아직 안 채운 목표가 처음 보일 때 화면 위 가운데 카드(`UiManager.Hint`)로 한 번 알리고(`QuestTipQueue`, 5초 간격, 알린 목표는 `settings.json` 의 `QuestTipsSeen` 에 남아 이 PC 에서 다시 알리지 않는다), 퀘스트 창에서는 진행 중인 목표 아래에 계속 보인다. `{Key:동작}` 은 지금 키 설정의 키 이름으로 바뀐다. 가야 할 곳은 퀘스트마다 하나를 고른다(`QuestGuide.SpotOf`): 완료할 수 있으면 완료 NPC, 받을 수 있으면 주는 NPC, 진행 중이면 아직 안 채운 첫 목표 중 지금 존에 지점(`ZoneId/X/Y`)이 있는 것(다른 존으로는 자동으로 가지 않는다). 퀘스트 창의 [가기] 단추와 월드맵의 표시(진행 중과 완료할 수 있는 퀘스트, 누르면 이동)가 같은 지점을 쓴다.
- **검사**: 서버 구동과 시험이 같은 검사를 쓴다(`QuestData.Validate`). 퀘스트 ID 는 저장과 패킷이 u16 이라 65535 이하여야 한다. 분류, 이름/요약/글 길이, 선행(자기 자신, 순환, 선행보다 낮은 레벨에서 열림, 일일 선행 금지, 서브는 NPC 필수), NPC/몬스터/스킬/아이템/재화/존 참조, 종류별 필수 값과 범위(장비 단계 1~6, 판다 레벨 2~최대 레벨 등), 번호 연속, 보상 종류 하나, 재화 상한, 쌓기 한도, Tip 의 키 이름을 본다. 시험(`QuestTests`, `QuestViewTests`)은 실제 표로 사슬의 도달성, 안내 지점이 걸을 수 있는 곳이고 시작 지점에서 길이 있는지, 지역 이름이 맵에 있는지, 창 ID 와 키 이름이 뷰어와 같은지를 확인하고, 진행 엔진(`QuestBook`)의 받기/세기/상태 동기화/위치/일일/건너뛰기/복원과 상태 패킷과 퀘스트 패킷의 직렬화를 확인하고, 뷰어 쪽은 패킷이 서버와 같은 레이아웃/값인지, 목록 계산, 서버 창구의 요청과 답과 알림, 두 창의 동작을 확인한다.

## 8. GameData 검증

서버는 시작할 때 GameData를 검증하므로 다음을 지킨다. `GameData/`는 이 조건을 맞춘 샘플이다.

- 스킬/보스가 쓰는 상태 효과 ID는 모두 Status 표에 있어야 한다.
- 영웅 스킬의 `MpCost`는 그 영웅의 `MaxMp` 이하여야 하고, 몬스터·보스가 쓰는 스킬의 `MpCost`는 0이어야 한다.
- `Level`은 1부터 빠짐없이 이어져야 하고, 배율은 100 이상 100000 이하이며 줄어들지 않는다. `MonsterExp`의 몬스터 ID는 Monster 표에 있어야 한다.
- 재화 2 "블루 다이아"는 `Paid`(유료) 재화다. 결제로만 얻으므로 몬스터 보상이 될 수 없고(검증이 막는다) 존 서버가 차감하지도 않는다(스킬 구매 가격으로 못 쓴다). 보유량은 지갑에 0으로 시작하고, 쌓고 쓰는 길은 이후 Gateway/DB 거래(계정 지갑)로만 연다.
- `MonsterCurrency`의 몬스터 ID는 Monster 표에, 재화 ID는 Currency 표에 있어야 한다. `1 <= MinAmount <= MaxAmount <= 그 재화의 MaxAmount`, 확률은 1~1000이며, 같은 몬스터가 같은 재화를 두 줄 갖지 않는다.
- Boss 표가 있으면 BossAction 표(비어 있어도)도 있어야 한다.
- 스폰 중심은 장애물(Block) 안에 있으면 안 된다.
- `Rank.json`이 있으면 `Rank`는 0부터 빠짐없이 이어지고 `Name`이 있으며, 레벨/공적치/보너스는 줄지 않고 보너스는 10000 이하여야 한다(첫 계급은 조건과 보너스가 없다). `RankRule.json`의 두 값은 1 이상이다.
- `Equip.json`이 있으면 `Slot`은 0~4, `Tier`는 1~6, `Name`이 있고 같은 칸이 겹치지 않으며 보너스는 10000 이하이고 같은 부위에서 단계가 오르면 줄지 않아야 한다.
- `Accessory.json`이 있으면 `Kind`는 0~5, `Tier`는 1~6, `Name`이 있고 같은 칸이 겹치지 않으며 능력치 천분율은 10000 이하, 획득 천분율은 1000 이하, `SpeedPermille`은 500 이하이고 효과가 하나는 있어야 하며 같은 종류에서 단계가 오르면 줄지 않아야 한다. `AccessoryDrop.json`의 `MonsterId`는 Monster 표에 있고 `Kind`는 0~5 또는 255, `ChancePermille`은 1~1000이어야 한다.
- `Npc.json`의 `Kind`는 `PetGift`/`Talk`/`Shop`/`Promote` 중 하나여야 하고(빈 글은 `Talk`, 오타는 시작을 막는다) 위치는 유한한 값이어야 한다. `Rank.json`의 `MinLevel`은 최고 레벨 이하여야 한다. `Promote` NPC 가 있는데 계급표가 없으면 경고만 남기고 진급은 거절한다.
- `Npc.json`이 있으면 `PetGift`의 `PetTier`는 `PetTier` 표에 있고 `Id`는 0이거나 겹치지 않아야 한다.

---

## 9. 전투 뷰어(GameViewer) 연동

- 뷰어는 Gateway 클라이언트 포트에 접속해 로그인, 존 입장, 이동/공격/스킬을 같은 와이어 프로토콜로 주고받는다.
- 핑 측정(`ZcPingReq` 2021, `ZcPongNotify` 2022)은 존이 응답하며, 응답은 요청한 클라이언트에게만 간다.
- 뷰어 세션(`ViewerSession`)이 이 서버에 실제 소켓으로 붙어 가입/로그인/캐릭터/입장 흐름을 도는지는 `GameTest/AccountTests/ViewerTests.cs`가 확인한다.

---

## 10. 공용 유틸 사용 위치

| 영역 | 사용 위치 | 공용 유틸 |
|---|---|---|
| 요청 빈도 제한 | `ZoneServer/RequestGuard` | `TokenBucket`(종류별) |
| 클라이언트 패킷 제한 | Gateway | `SlidingWindowCounter`(최근 1초 창) |
| 반복 로그 | 알 수 없는 패킷/속도 초과, `Zone` 틱 단계 예외, 존 만원 입장 거절, 존 입력 큐 가득 참으로 인한 상태 복원/퇴장 누락, 몬스터 소환 실패 | `LogThrottle`(키별 1초에 한 줄, 억제 횟수 표시) |
| 종료 처리 | `ServerMain.Run` | `ShutdownCoordinator`: Ctrl+C/SIGTERM/SIGQUIT를 받아 `host.Stop()`을 한 번만 실행(제한 20초, 넘으면 기다리지 않고 종료). 실패/시간 초과는 로그로 남긴다 |
| 명령행 | `MainArgs` | `CommandLine`. 읽기 함수가 조회한 키를 기록하고, 옵션을 모두 읽은 뒤 `WarnUnknown()`이 조회되지 않은 옵션(오타)을 경고한다. 실행은 막지 않는다 |
| 게이트웨이 재접속 | `ZoneServerMain.LinkLoop` | `BackoffState`(500ms→5s 지수, 지터 250ms) |
| 패킷 중계 작업 | `ZoneServerMain.RelayJob` | `ObjectPool<T>`(보관 상한 512). 링크 스레드가 가져가고 존 스레드가 돌려준다 |
| 보상 난수 | `BattleZone` | `FastRandom`(존 스레드 전용, 64비트 범위는 `NextInt64`). 테스트는 `SetRewardSeed`로 수열을 고정한다 |
| 쓰기 지연 저장 | `WriteBehindPlayerStore` | `WriteBehindWorker`, `FingerprintCache`, `Hash64` |

**재접속 백오프**: 여러 존 서버가 게이트웨이 재시작 때 같은 순간에 몰리지 않게 한다. 지터를 포함해 상한 5초를 넘기지 않는다(상한에서는 지터가 없다). 백오프는 연결 완료가 아니라 등록 성공 때 되돌리므로, 연결만 받고 바로 끊는 게이트웨이에는 간격이 5초까지 늘어난다.

### 시간 기준

- 서버(Gateway/Zone)의 경과 시간 판정(상태 보관 만료, 하트비트, 재접속 백오프, 복원 TTL, 패킷 속도 제한)은 모두 `TimeUtil.MonotonicNowMillis()` 한 가지 단조 시계를 쓴다.
- 벽시계(`TimeUtil.NowMillis`)는 프로세스 밖과 비교하는 계정 토큰 발급/만료에만 쓴다. 계정 시도 제한과 스윕은 `AccountOptions.MonotonicMs`(단조)를 쓴다.
- 네트워크 계층(`Core.Net`)의 유휴 판정은 자체 시계(`NetClock`)를 쓰며, 서버 시계와 값을 섞어 비교하지 않는다.

### 공용 유틸을 쓰지 않는 곳

| 대상 | 이유 |
|---|---|
| `BlockMap` 경로 탐색 | 희소 가중치 A*(노드 상한 8192, 칸 수 최대 6400만). `GridPathfinder`는 칸당 17바이트를 미리 잡는 밀집 배열이라 큰 맵에는 맞지 않는다. 작은 맵(수십만 칸 이하)에서만 대안이다 |
| 스킬 쿨다운, 상태 효과 | 존 논리 시간(`ulong` ms)과 `ref readyAtMs`, DoT/HoT 틱 따라잡기 로직이 이미 맞물려 있어 `CooldownSet`/`BuffTimerSet`으로 바꾸면 이득 없이 동작만 바뀐다 |
| `TimerHeap<T>` | `ulong` 타이머 ID, 지연 삭제(+압축), 논리 시간 기준 실행이 `Zone` 계약에 들어 있다. `MinHeap`은 BCL `PriorityQueue`보다 느려(약 2배) 바꿀 이유가 없다 |
| Gateway 상태 맵, 설정 로더 | 바꿔도 동작·성능 이득이 없다 |

---

## 11. 구현 참고

- 소켓 I/O는 Core.Net(.NET 비동기)이라 `WorkerThreadCnt` 설정은 읽기만 하고 쓰지 않는다.
- 스폰/부활 위치, 드롭, 보스 난수는 `System.Random`에 존 ID로 시드를 준다(같은 존은 같은 수열). 보상 굴림은 `FastRandom`을 쓴다.
- A* 경로 탐색은 동률일 때 처리 순서에 따라 같은 비용의 다른 경로가 나올 수 있다(경로 길이는 같다).
- 존 서버가 Gateway 패킷을 받을 때 선언된 패킷 크기가 상한을 넘으면, 상한 검사는 패킷이 모두 도착한 뒤에 한다(Core.Net의 프레이밍이 선검사 훅을 제공하지 않는다).
