CREATE TABLE IF NOT EXISTS world_account_session (
    account_id BIGINT UNSIGNED NOT NULL PRIMARY KEY,
    owner_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL
) ENGINE=InnoDB;
