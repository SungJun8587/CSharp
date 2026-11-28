-- 캐릭터 퀘스트(임무). 013 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 한 줄이 퀘스트 하나다. done = 0 이면 진행 중(progress 는 목표 번호 1~8 의 진행을 u16 로 이어 붙인 16바이트, 작은 바이트 먼저), done = 1 이면 끝낸 퀘스트다.
-- quest_day 는 받은 날(진행 중) 또는 끝낸 날(완료)의 KST 일 번호(1970-01-01 이후 일 수)이며, 일일 퀘스트가 오늘 받았는지/끝냈는지 가르는 데 쓴다.
-- 기존 캐릭터는 퀘스트 없이 시작하며 접속하면 첫 걸음(튜토리얼)이 자동으로 시작된다.

CREATE TABLE IF NOT EXISTS player_quest (
    char_id    BIGINT UNSIGNED   NOT NULL,
    quest_id   SMALLINT UNSIGNED NOT NULL,                   -- GameData 의 Quest 표 퀘스트 ID
    done       TINYINT(1)        NOT NULL DEFAULT 0,
    quest_day  SMALLINT UNSIGNED NOT NULL DEFAULT 0,         -- 받은 날 / 끝낸 날(KST 일 번호)
    progress   BINARY(16)        NOT NULL,                   -- 목표 1~8 의 진행(u16 x 8). 끝낸 퀘스트는 0
    PRIMARY KEY (char_id, quest_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
