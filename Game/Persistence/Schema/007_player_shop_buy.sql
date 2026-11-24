-- 상점 일일 구매 기록. 006 까지 적용한 데이터베이스용이며 여러 번 실행해도 안전하다. 새 데이터베이스는 001 + 이 파일을 실행한다.
-- 일일 구매 한도가 있는 상품만 남고, buy_day 가 오늘이 아닌 행은 다음 구매 때 지워진다. day 는 KST 기준 일 번호(유닉스 초 + 9시간) / 86400.

CREATE TABLE IF NOT EXISTS player_shop_buy (
    char_id     BIGINT UNSIGNED NOT NULL,
    product_id  INT UNSIGNED    NOT NULL,                    -- GameData 의 Shop 표 상품 ID
    buy_day     INT UNSIGNED    NOT NULL,                    -- 구매한 날(KST 일 번호)
    cnt         INT UNSIGNED    NOT NULL,                    -- 그 날 산 횟수
    PRIMARY KEY (char_id, product_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
