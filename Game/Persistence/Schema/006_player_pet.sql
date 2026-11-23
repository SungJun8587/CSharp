-- 캐릭터가 가진 판다 펫. 005 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 펫은 캐릭터 단위다(아이템/재화/스킬과 같다). 캐릭터마다 단계(tier 1~5)별로 한 마리까지 가지며, 레벨과 경험치는 마리마다 따로다.

CREATE TABLE IF NOT EXISTS player_pet (
    char_id   BIGINT UNSIGNED NOT NULL,
    tier      TINYINT UNSIGNED NOT NULL,                     -- 판다 단계 1~5 (GameData 의 PetTier 표)
    level     TINYINT UNSIGNED NOT NULL,                     -- 판다 레벨 1~ (PetLevel 표)
    exp       INT UNSIGNED    NOT NULL DEFAULT 0,            -- 현재 레벨에서 쌓은 경험치
    equipped  TINYINT(1)      NOT NULL DEFAULT 0,            -- 1이면 장착(캐릭터당 한 마리)
    PRIMARY KEY (char_id, tier)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
