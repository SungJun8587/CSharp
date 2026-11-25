-- 우편함. 008 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 캐릭터마다 우편이 최대 10통(PlayerState.MaxMails). 시각은 유닉스 초(UTC)이며 사람이 볼 때는 FROM_UNIXTIME(received_at) 처럼 바꿔 본다.
-- kind 1 = 패키지 우편(rewards = "패키지번호;패키지번호"), 2 = 단품 우편(rewards = "아이템번호,수량;아이템번호,수량"). 둘은 섞을 수 없다.

CREATE TABLE IF NOT EXISTS player_mail (
    char_id      BIGINT UNSIGNED NOT NULL,
    mail_id      INT UNSIGNED    NOT NULL,                  -- 캐릭터 안에서 겹치지 않는 우편 번호
    kind         TINYINT UNSIGNED NOT NULL,                 -- 1 패키지, 2 단품
    is_read      TINYINT(1)      NOT NULL DEFAULT 0,
    title        VARCHAR(64)     NOT NULL,                  -- UTF-8 48 바이트까지
    body         VARCHAR(256)    NOT NULL,                  -- UTF-8 192 바이트까지
    rewards      VARCHAR(160)    NOT NULL,                  -- 보상(위 설명의 모양)
    received_at  INT UNSIGNED    NOT NULL,                  -- 받은 일시
    expire_at    INT UNSIGNED    NOT NULL DEFAULT 0,        -- 받을 수 있는 기한(0 이면 무제한)
    claimed_at   INT UNSIGNED    NOT NULL DEFAULT 0,        -- 보상을 받은 일시(0 이면 아직 안 받음)
    PRIMARY KEY (char_id, mail_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
