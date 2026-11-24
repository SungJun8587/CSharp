# Game — MMORPG 필드 전투 서버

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
  GameViewer/              전투 뷰어(클라이언트)
  XlsxConverter/           기획 엑셀 → JSON/코드 생성 도구
  AccountTests/            계정/로그인, 존 서버 등록 인증, 존 입력 큐, 뷰어 세션 시험 (MySQL 없이)
  TravelTests/             존 이동/재접속 상태 유지 통합 시험
  Persistence.MySql.Tests/ 실제 MySQL 저장소 시험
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

| 시험 | 명령 |
|---|---|
| 계정/통합 (MySQL 없이) | `dotnet run --project AccountTests` |
| 저장소 왕복, 바뀐 표만 쓰기, 배치, 동시 배치 (실제 MySQL) | `dotnet run --project Persistence.MySql.Tests` |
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

계정 로그인으로 시험하려면 `ZoneServers_Account.bat` 실행 → `GameViewer_Account.bat` 실행 순서로 한다. `gatewayserver_account_config.json`의 `AuthSecret`과 `GameDB`는 운영 전에 반드시 바꾼다(`GameDB`를 비우면 계정이 메모리에만 있어 빠른 시험용으로 쓸 수 있다).

### Windows 일괄 실행 (`ZoneServers_All.bat`)

- 존 0~10을 **콘솔 창 하나**에서 모두 돌린다. `/G`를 주면 Gateway를 먼저 열고, 창에서 아무 키나 누르거나 Ctrl+C를 누르면 모두 종료한다.
- 일부만 열려면 먼저 `SET ZONES=1 2 6`처럼 지정한다.
- 존 서버는 Gateway로 나가는 연결만 맺으므로 한 PC에서 여러 개를 띄워도 포트가 겹치지 않는다.
- 존 구성: 존 1~10은 존마다 몬스터 5종류가 나오고 입장 지점마다 몬스터 무리가 추가로 배치된다. **존 0은 시험장**으로 모든 일반 몬스터 3마리씩, 모든 보스 1마리씩이 나온다. 지형은 `GameData/ZoneRule.json`의 `Terrain`이 가리키는 1~10번 존의 장애물이다.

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

손으로 쓴 패킷 번호(참고): 결투 2030~2031, 경험치 2032, 재화 2033, 지형 2034~2035, 스킬북 2036~2039, 소모품 2040~2042, 전투력 2043, 영웅 능력치 2044.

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

- `Drop` 표(몬스터별 확률 1000분율, 수량 범위)로 몬스터가 죽을 때 지면 아이템 엔티티를 만든다(`ItemIds.Base` 대역, 스폰 통지의 entityType=3, templateId=아이템 ID, hp=maxHp=수량).
- 처치자(플레이어)가 `DropOwnerMs` 동안 먼저 줍고, `DropLifetimeMs`가 지나면 사라진다. 존당 `MaxGroundItems`가 상한이고 소환 몬스터는 드롭하지 않는다.
- 가방(`Inventory`)은 존 서버 메모리에 있다가 존을 떠날 때 Gateway로 넘어가 저장된다(`MaxInventorySlots`종류, 종류당 `MaxItemStack`).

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
- 현재 데이터: 존 1은 안전 존, 존 2~9는 결투만, 존 10은 자유 PvP.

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
| 뷰어 | 경험치바 아래 전투력 알약(값이 오르면 반짝이며, 누르면 영웅 정보 창이 열린다), 정보 패널의 영웅 줄, 영웅 정보 창 |
| 비교 | 랭킹/입장 조건 같은 비교에는 서버의 `ZonePlayer.CombatPower`를 쓴다 |

### 7-12. 영웅 정보 창 (뷰어)

`HeroWindow`(기본 키 `C`, 오른쪽 위 독의 "영웅" 단추, 전투력 알약)는 읽기 전용 창이다.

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
- 환경설정의 '물약' 탭에서 체력·마나 자동 사용을 각각 켜고 끄며 기준(최대치의 10~90%)을 정한다.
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
- 판다 단계 구매(`PetTier`의 `PriceCurrencyId`/`Price`)는 골드(1)와 레드 다이아(3)를 존에서 받고, 블루 다이아(2)는 `PaidOnly`로 거절한다.
- 상점 상품은 `Shop` 표(`ShopData`)가 정한다: 아이템, 수량, 재화, 가격, 하루 구매 한도(0 = 무제한). 한도는 한국 표준시(KST) 날짜 기준으로 날이 바뀌면 다시 차고, 구매 기록은 `player_shop_buy`에 저장된다(`PlayerState` 상점 구매 블록).
- 구매 요청 `ZcShopBuyReq`(2051)는 가방 자리 확인 -> 재화 차감 -> 구매 기록 -> 알림 -> 저장 순으로 처리하고 결과를 `ZcShopBuyRes`(2052)로 돌려준다.
- 경험치 물약: 영웅 경험치 물약(1101, `HeroExp`), 판다 경험치 물약(1102, `PetExp`). 최대 레벨이거나 장착한 판다가 없으면 `NoEffect`로 소모하지 않으며 재사용 대기 그룹 3을 함께 쓴다.
- 뷰어의 전투 화면은 골드, 블루 다이아, 레드 다이아를 0이어도 항상 지갑 알약으로 보여 준다.

### 7-18. 관리 도구 (치트)

재화/아이템 지급, 영웅·판다 레벨 변경, 상점 구매 초기화 같은 운영·시험용 기능이다. 서버 코드는 `BattleZone.Admin.cs` 한 파일에 모여 있다.

- 패킷: `ZcAdminReq`(2053, op/set/arg/value)와 `ZcAdminRes`(2054, op/result/value). `AdminPackets.cs`(서버)와 `AdminPacket.cs`(뷰어)는 손으로 쓴 파일이고 두 쪽 시험이 enum 값을 같이 고정한다.
- 캐릭터 이름(닉네임): 계정 저장소가 정한 이름을 Gateway가 로그인 때 기억했다가 존 입장마다 `ZoneCharName`(1102, charId + 이름 32바이트)으로 입장 요청 바로 앞에 존 서버에 보낸다(상태 복원 패킷과 같은 순서 규칙). 존 서버는 `ZonePlayer.Name`에 담고, 다른 플레이어가 그 플레이어를 보게 될 때(스폰 통지 바로 뒤) `ZcPlayerNameNotify`(2055, entityId + 이름 32바이트)를 보낸다. 이름은 서버가 정하므로 클라이언트가 속일 수 없다. 두 패킷은 `PlayerNamePackets.cs`(서버)와 `PlayerNamePacket.cs`(뷰어)에 손으로 쓴 파일이다.
- 서버 설정 `AdminCommands`(`zoneserver_config.json`)가 켜져 있을 때만 동작한다. 기본값은 꺼짐이며, 꺼져 있으면 모든 요청이 `Disabled`로 거절된다. 실행한 명령은 Warning 로그로 남는다.
- 명령: 재화(더하기/빼기/지정), 아이템, 영웅 레벨·경험치, 판다 지급·레벨·경험치(`arg` = 단계, 0이면 장착한 판다), 상점 구매 초기화. 값은 재화 최대치/아이템 최대 스택으로 잘리고(아주 큰 더하기도 넘치지 않는다), `set`은 0 이상만 받는다.
- 능력치를 다시 계산하며 체력을 채우는 명령(영웅 레벨·경험치, 판다)은 사망 중에는 `Dead`로 거절한다. 재화/아이템/상점 초기화는 사망 중에도 된다. 저장은 성공한 명령마다 한 번이다.
- 아이템 ID는 가방이 ID만 담으므로 존재 여부를 검사하지 않는다(모르는 ID는 가방 칸을 차지한다).
- 뷰어는 `AdminTool`(`GameViewer.json` 또는 `--admin`)이 켜져 있을 때만 오른쪽 위 단추 줄에 '관리' 단추를 보이고, 관리 창(영웅/재화/아이템/판다/기타 탭)에서 값을 단추로 정해 요청을 보낸다. 재화/판다 탭은 데이터 표(Currency, PetTier, PetLevel)에 있는 재화/단계/레벨을 모두 단추(아이콘)로 늘어놓고, 고른 것에만 실행 단추가 켜진다. 결과는 창 아래에 글로 나온다.

### 7-19. 방어와 몬스터 스탯 설계
- **방어는 퍼센트다**: 피해 = 공격 × K / (K + 방어), `K = GameConsts.DefenseConstant`(Definitions.xlsx `Const` 시트, 200). 방어가 K와 같으면 피해가 절반이고, 아무리 높아도 피해가 0이 되지는 않는다(최소 `MinDamage`). 기본 공격(`FieldZoneBase.CalcDamage`), 스킬(`SkillRules.CalcSkillDamage`), 판다 공격이 모두 `SkillRules.Mitigate` 하나를 쓴다. 상태 효과의 Dot 피해는 방어를 받지 않는다. 뷰어 데모(`DemoDirector`)도 같은 식이다.
- 감산식이 아니므로 클래스 방어 차이가 피해를 0으로 만들지 못한다(레벨 50에서 전사 약 37%, 마법사 약 9% 감소).
- 몬스터마다 레벨 구간(존 z의 일반 몬스터 = 5z-4~5z, 보스는 존 평균+1)을 두고, 같은 레벨 영웅 스탯(기본 × Level.json StatPercent)을 기준으로 값을 산출한다.
- 방어 = 피해 감소율 5~25%(보스 30%)에 해당하는 값, HP = 영웅 평균 공격력 × (1-감소율) × 처치 타수(4.5+2.0r, 보스 70), 공격력 = 영웅 평균 HP / 영웅 사망 타수(21-3r, 보스 20; 레벨 8 미만은 완화) / (1-영웅 평균 감소율). r은 존 안에서의 순서(0~1).
- 경험치 = 해당 레벨 필요 경험치 / (10+5L) 마리 × (0.85+0.35r), 보스 ×8. 골드·드랍·리스폰·이동 속도는 그대로다.

### 7-20. 존 입장 최소 레벨
- `ZoneRule`의 `MinLevel`(World.xlsx `ZoneRule` 시트, 0이면 제한 없음). 시험장(존 0)과 존 1은 0이고, 존 z(≥2)는 5(z-1)이다.
- **Gateway가 먼저 거른다**: 입장 요청에서 보관 상태(`_states`, 저장소에서 읽은 것 포함)의 레벨을 보고 모자라면 `GatewayResult.LevelTooLow`로 거부한다. 보관 상태가 없는 새 캐릭터는 1레벨로 본다. 거부해도 보관 상태는 꺼내지 않으므로 잃지 않고, 존 점유도 잡지 않는다.
- **존 서버도 한 번 더 거른다**: `BattleZone.EntryMinLevel`보다 낮으면 `ZoneEnterResult.LevelTooLow`로 거부하며, 받아 둔 상태는 `ZoneStateSave`로 Gateway에 돌려보낸다(Gateway가 규칙 파일을 못 읽은 경우의 안전장치).
- Gateway는 `GameDataDir`의 `ZoneRule.json`을 시작할 때 한 번 읽고(`ZoneRuleFile`, 존 서버와 같은 읽기 코드), 바꾸면 다시 시작한다. 읽지 못하면 경고만 남기고 존 서버가 거른다.
- 뷰어: 존 변경 창에 존마다 필요 레벨을 보여 주고(모자라면 빨간 "Lv N 필요"), 서버에 붙은 실행은 모자라는 존을 고르면 이동하지 않고 로그를 남긴다. 서버가 거부하면 "레벨이 부족합니다"로 알린다. 데모(서버 없음)는 제한이 없다.

## 8. GameData 검증

서버는 시작할 때 GameData를 검증하므로 다음을 지킨다. `GameData/`는 이 조건을 맞춘 샘플이다.

- 스킬/보스가 쓰는 상태 효과 ID는 모두 Status 표에 있어야 한다.
- 영웅 스킬의 `MpCost`는 그 영웅의 `MaxMp` 이하여야 하고, 몬스터·보스가 쓰는 스킬의 `MpCost`는 0이어야 한다.
- `Level`은 1부터 빠짐없이 이어져야 하고, 배율은 100 이상 100000 이하이며 줄어들지 않는다. `MonsterExp`의 몬스터 ID는 Monster 표에 있어야 한다.
- 재화 2 "블루 다이아"는 `Paid`(유료) 재화다. 결제로만 얻으므로 몬스터 보상이 될 수 없고(검증이 막는다) 존 서버가 차감하지도 않는다(스킬 구매 가격으로 못 쓴다). 보유량은 지갑에 0으로 시작하고, 쌓고 쓰는 길은 이후 Gateway/DB 거래(계정 지갑)로만 연다.
- `MonsterCurrency`의 몬스터 ID는 Monster 표에, 재화 ID는 Currency 표에 있어야 한다. `1 <= MinAmount <= MaxAmount <= 그 재화의 MaxAmount`, 확률은 1~1000이며, 같은 몬스터가 같은 재화를 두 줄 갖지 않는다.
- Boss 표가 있으면 BossAction 표(비어 있어도)도 있어야 한다.
- 스폰 중심은 장애물(Block) 안에 있으면 안 된다.

---

## 9. 전투 뷰어(GameViewer) 연동

- 뷰어는 Gateway 클라이언트 포트에 접속해 로그인, 존 입장, 이동/공격/스킬을 같은 와이어 프로토콜로 주고받는다.
- 핑 측정(`ZcPingReq` 2021, `ZcPongNotify` 2022)은 존이 응답하며, 응답은 요청한 클라이언트에게만 간다.
- 뷰어 세션(`ViewerSession`)이 이 서버에 실제 소켓으로 붙어 가입/로그인/캐릭터/입장 흐름을 도는지는 `AccountTests/ViewerTests.cs`가 확인한다.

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
