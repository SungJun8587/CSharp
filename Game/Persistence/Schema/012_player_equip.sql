-- 캐릭터 장비. 011 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다(열이 이미 있으면 아무것도 하지 않는다). 새 데이터베이스는 001 + 이 파일을 실행한다.
-- equip_worn: 부위(무기/갑옷/투구/신발/장갑) 순서로 입은 단계 1바이트씩(0 = 비어 있음). equip_owned: 부위별로 갖고 있는 단계의 비트(1 << 단계, 단계 1~6) 1바이트씩.
-- 기존 캐릭터는 모두 0(장비 없음)으로 시작한다.

SET @sql = (SELECT IF(COUNT(*) = 0,
    'ALTER TABLE players ADD COLUMN equip_worn BINARY(5) NOT NULL DEFAULT 0x0000000000 AFTER merit, ADD COLUMN equip_owned BINARY(5) NOT NULL DEFAULT 0x0000000000 AFTER equip_worn',
    'DO 0')
    FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'players' AND COLUMN_NAME = 'equip_worn');
PREPARE st FROM @sql;
EXECUTE st;
DEALLOCATE PREPARE st;
