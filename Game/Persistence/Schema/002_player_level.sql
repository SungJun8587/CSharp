-- 001_players.sql 을 level/exp 열이 생기기 전에 이미 적용한 데이터베이스용 변경. 열이 이미 있으면(새로 만든 데이터베이스) 아무것도 하지 않는다.
-- MySQL 8 에는 ADD COLUMN IF NOT EXISTS 가 없어 information_schema 로 확인한 뒤 실행한다.

SET @sql = (SELECT IF(COUNT(*) = 0,
    'ALTER TABLE players ADD COLUMN level INT UNSIGNED NOT NULL DEFAULT 1 AFTER arrival_y, ADD COLUMN exp INT UNSIGNED NOT NULL DEFAULT 0 AFTER level',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'level');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;
