-- 가방 확장 단계. 014 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다(열이 이미 있으면 아무것도 하지 않는다). 새 데이터베이스는 001 + 이 파일을 실행한다.
-- bag_step 0 = 처음 칸 수(GameConsts.BaseInventorySlots). 한 단계마다 BagExpandSlots 칸이 늘어난다. 기존 캐릭터는 0 으로 시작한다.

SET @sql = (SELECT IF(COUNT(*) = 0,
    'ALTER TABLE players ADD COLUMN bag_step TINYINT UNSIGNED NOT NULL DEFAULT 0 AFTER merit',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'bag_step');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;
