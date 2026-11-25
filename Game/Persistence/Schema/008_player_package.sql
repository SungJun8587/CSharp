-- 패키지 상품 구매 기록. 007 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 행이 있으면 그 패키지를 산 것이다(캐릭터마다 한 번). claimed_mask 의 비트 n-1 은 패키지 보상 번호 n 을 받았다는 뜻이다.

CREATE TABLE IF NOT EXISTS player_package (
    char_id       BIGINT UNSIGNED NOT NULL,
    package_id    INT UNSIGNED    NOT NULL,                  -- GameData 의 Package 표 패키지 ID
    claimed_mask  INT UNSIGNED    NOT NULL,                  -- 받은 보상의 비트 마스크(PackageReward 표의 No - 1 번 비트)
    PRIMARY KEY (char_id, package_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
