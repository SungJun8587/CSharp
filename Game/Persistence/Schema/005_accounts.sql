-- 계정/캐릭터 소유 스키마 (MySQL 8 / InnoDB, utf8mb4). 여러 번 실행해도 안전하다.
-- Persistence.MySql 의 MySqlAccountStore 가 쓴다. 캐릭터의 상태(체력/가방 등)는 001~004 의 players 계열 표가 맡는다.

CREATE TABLE IF NOT EXISTS accounts (
    account_id     BIGINT UNSIGNED NOT NULL AUTO_INCREMENT,
    name           VARCHAR(32)     CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,   -- 소문자로 정규화한 로그인 이름. 대소문자 구분 없이 유일
    password_hash  VARCHAR(255)    CHARACTER SET ascii NOT NULL,                                -- PasswordHasher 형식(pbkdf2-sha256$반복$소금$해시)
    created_at     DATETIME(3)     NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
    PRIMARY KEY (account_id),
    UNIQUE KEY uq_accounts_name (name)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- 캐릭터 ID 는 10^10 부터 매긴다: 계정 없이 charId 로 직접 로그인하던 옛 방식의 작은 ID(players.char_id)와 겹치지 않게 한다.
CREATE TABLE IF NOT EXISTS characters (
    char_id     BIGINT UNSIGNED NOT NULL AUTO_INCREMENT,
    account_id  BIGINT UNSIGNED NOT NULL,
    name        VARCHAR(32)     CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,       -- 대소문자 구분 없이 유일
    hero_id     INT UNSIGNED    NOT NULL,
    created_at  DATETIME(3)     NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
    PRIMARY KEY (char_id),
    UNIQUE KEY uq_characters_name (name),
    KEY ix_characters_account (account_id, char_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 AUTO_INCREMENT=10000000000;
