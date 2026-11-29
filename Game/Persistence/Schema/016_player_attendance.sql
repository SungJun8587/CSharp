-- 출석 이벤트(7/15/30일) 기록. 015 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 한 줄이 이벤트 하나다. 한 번도 출석하지 않은 이벤트는 행이 없다.
-- days_done 은 누적 출석 일수(빠진 날이 있어도 줄지 않는다), last_day 는 마지막으로 출석한 날의 KST 일 번호(1970-01-01 이후 일 수)다.

CREATE TABLE IF NOT EXISTS player_attendance (
    char_id    BIGINT UNSIGNED NOT NULL,
    event_id   INT UNSIGNED    NOT NULL,                     -- GameData 의 Attendance 표 이벤트 ID
    days_done  INT UNSIGNED    NOT NULL,                     -- 누적 출석 일수
    last_day   INT UNSIGNED    NOT NULL,                     -- 마지막 출석한 날(KST 일 번호)
    PRIMARY KEY (char_id, event_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
