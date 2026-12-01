-- 성장 이벤트(누적 접속일/레벨 목표) 기록. 016 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 한 줄이 이벤트 하나다. 이벤트를 한 번도 보지 않은 캐릭터는 행이 없다.
-- start_day 는 이벤트를 처음 본 날, last_day 는 접속일을 마지막으로 센 날(둘 다 KST 일 번호, 1970-01-01 이후 일 수)이다.
-- claimed_mask 는 받은 보상 비트(보상 번호 No 의 비트는 No-1)이고 최고 비트(0x80000000)는 기간이 끝나 남은 보상을 우편으로 정산했다는 표시다.

CREATE TABLE IF NOT EXISTS player_growth (
    char_id      BIGINT UNSIGNED NOT NULL,
    event_id     INT UNSIGNED    NOT NULL,                   -- GameData 의 Growth 표 이벤트 ID
    start_day    INT UNSIGNED    NOT NULL,                   -- 이벤트를 처음 본 날(KST 일 번호)
    days_done    INT UNSIGNED    NOT NULL,                   -- 누적 접속일(기간 안에서만 센다)
    last_day     INT UNSIGNED    NOT NULL,                   -- 접속일을 마지막으로 센 날(KST 일 번호)
    claimed_mask INT UNSIGNED    NOT NULL,                   -- 받은 보상 비트
    PRIMARY KEY (char_id, event_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
