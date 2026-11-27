-- 캐릭터 장신구. 012 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다(열이 이미 있으면 아무것도 하지 않는다). 새 데이터베이스는 001 + 012 + 이 파일을 실행한다.
-- acc_worn: 낀 장신구의 종류 1바이트 + 단계 1바이트(단계 0 = 안 낌). acc_owned: 종류(반지/목걸이/귀걸이/부적/징표/발찌)별로 갖고 있는 단계의 비트(1 << 단계, 단계 1~6) 1바이트씩.
-- 기존 캐릭터는 모두 0(장신구 없음)으로 시작한다.

SET @sql = (SELECT IF(COUNT(*) = 0,
    'ALTER TABLE players ADD COLUMN acc_worn BINARY(2) NOT NULL DEFAULT 0x0000 AFTER equip_owned, ADD COLUMN acc_owned BINARY(6) NOT NULL DEFAULT 0x000000000000 AFTER acc_worn',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'acc_worn');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;
