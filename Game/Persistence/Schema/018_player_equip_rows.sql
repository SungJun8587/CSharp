-- 장비/장신구를 행으로 저장하고(player_equip) 부위별 강화(player_enhance)를 더한다. 017 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
--
-- player_equip: 한 줄이 장비 부위(category 1: slot 0 무기 / 1 갑옷 / 2 투구 / 3 신발 / 4 장갑) 또는 장신구 종류(category 2: slot 0 반지 / 1 목걸이 / 2 귀걸이 / 3 부적 / 4 징표 / 5 발찌)다.
--   worn_tier 는 입은(낀) 단계 1~6(0 = 안 입음, 장신구는 한 번에 하나만 끼므로 category 2 에서 worn_tier > 0 인 행은 최대 하나), owned_mask 는 갖고 있는 단계의 비트(1 << 단계, 1~6)다.
--   입은 것도 갖고 있는 것도 없는 칸은 행이 없다(행이 없으면 비어 있음으로 읽는다).
-- player_enhance: 부위 6칸(slot 0~4 장비, 5 장신구 묶음)의 강화 레벨(level)과 연속 실패 횟수(fail_streak, 성공률 보정/보장에 쓴다). 강화하지 않은 부위는 행이 없다.
--
-- 이전 버전은 players 의 equip_worn / equip_owned / acc_worn / acc_owned 열에 같은 값을 넣었다. 그 열이 있으면 아래에서 한 번 옮겨 담는다.
-- 장비는 늘기만 하고 줄지 않으므로(보유 비트는 지워지지 않는다) 이 캐릭터의 행이 하나도 없을 때만 옮겨도 다시 실행했을 때 지운 것이 되살아나지 않는다.
-- 옛 열은 이 버전에서 읽지도 쓰지도 않는다. 새 서버가 한 릴리스 동안 문제없이 돌고 나면 직접 지운다(ALTER TABLE players DROP COLUMN equip_worn, DROP COLUMN equip_owned, DROP COLUMN acc_worn, DROP COLUMN acc_owned).
-- 서버를 올리기 전에 이 파일을 먼저 실행해야 한다(실행하지 않으면 기존 캐릭터의 장비가 비어 보인다).

CREATE TABLE IF NOT EXISTS player_equip (
    char_id     BIGINT UNSIGNED  NOT NULL,
    category    TINYINT UNSIGNED NOT NULL,                  -- 1 = 장비 부위, 2 = 장신구 종류
    slot        TINYINT UNSIGNED NOT NULL,
    worn_tier   TINYINT UNSIGNED NOT NULL DEFAULT 0,        -- 입은(낀) 단계 1~6, 0 = 안 입음
    owned_mask  TINYINT UNSIGNED NOT NULL DEFAULT 0,        -- 갖고 있는 단계 비트(1 << 단계)
    PRIMARY KEY (char_id, category, slot)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS player_enhance (
    char_id      BIGINT UNSIGNED  NOT NULL,
    slot         TINYINT UNSIGNED NOT NULL,                 -- 0~4 장비 부위, 5 장신구 묶음
    level        TINYINT UNSIGNED NOT NULL DEFAULT 0,       -- 강화 레벨
    fail_streak  TINYINT UNSIGNED NOT NULL DEFAULT 0,       -- 연속 실패 횟수(성공하면 0)
    PRIMARY KEY (char_id, slot)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- 장비 5부위: equip_worn / equip_owned 는 부위 순서로 1바이트씩이다.
SET @sql = (SELECT IF(COUNT(*) = 1,
    'INSERT IGNORE INTO player_equip (char_id, category, slot, worn_tier, owned_mask) SELECT p.char_id, 1, n.i - 1, ASCII(SUBSTRING(p.equip_worn, n.i, 1)), ASCII(SUBSTRING(p.equip_owned, n.i, 1)) FROM players p JOIN (SELECT 1 AS i UNION SELECT 2 UNION SELECT 3 UNION SELECT 4 UNION SELECT 5) n WHERE NOT EXISTS (SELECT 1 FROM player_equip e WHERE e.char_id = p.char_id) AND (ASCII(SUBSTRING(p.equip_worn, n.i, 1)) > 0 OR ASCII(SUBSTRING(p.equip_owned, n.i, 1)) > 0)',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'equip_worn');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;

-- 장신구 6종류: acc_owned 는 종류 순서로 1바이트씩, acc_worn 은 [낀 종류][낀 단계]다(단계 0 = 안 낌).
-- 위 문장이 이미 이 캐릭터의 장비 행을 만들었을 수 있으므로 장신구는 category 2 행만 보고 판단한다.
SET @sql = (SELECT IF(COUNT(*) = 1,
    'INSERT IGNORE INTO player_equip (char_id, category, slot, worn_tier, owned_mask) SELECT p.char_id, 2, n.i - 1, IF(ASCII(SUBSTRING(p.acc_worn, 2, 1)) > 0 AND ASCII(SUBSTRING(p.acc_worn, 1, 1)) = n.i - 1, ASCII(SUBSTRING(p.acc_worn, 2, 1)), 0), ASCII(SUBSTRING(p.acc_owned, n.i, 1)) FROM players p JOIN (SELECT 1 AS i UNION SELECT 2 UNION SELECT 3 UNION SELECT 4 UNION SELECT 5 UNION SELECT 6) n WHERE NOT EXISTS (SELECT 1 FROM player_equip e WHERE e.char_id = p.char_id AND e.category = 2) AND (ASCII(SUBSTRING(p.acc_owned, n.i, 1)) > 0 OR (ASCII(SUBSTRING(p.acc_worn, 2, 1)) > 0 AND ASCII(SUBSTRING(p.acc_worn, 1, 1)) = n.i - 1))',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'acc_worn');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;
