-- 캐릭터 계급과 공적치. 009 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다(열이 이미 있으면 아무것도 하지 않는다). 새 데이터베이스는 001 + 이 파일을 실행한다.
-- char_rank 0 = 훈련병(GameData 의 Rank 표 번호). rank 는 MySQL 8 예약어라 char_rank 를 쓴다. 기존 캐릭터는 0/0 으로 시작한다.

SET @sql = (SELECT IF(COUNT(*) = 0,
    'ALTER TABLE players ADD COLUMN char_rank TINYINT UNSIGNED NOT NULL DEFAULT 0 AFTER exp, ADD COLUMN merit INT UNSIGNED NOT NULL DEFAULT 0 AFTER char_rank',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'char_rank');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;
