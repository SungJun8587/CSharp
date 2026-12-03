-- Opt-in protocol. No automatic migration of existing ownership.
CREATE TABLE IF NOT EXISTS player_ownership (
    char_id BIGINT UNSIGNED NOT NULL PRIMARY KEY,
    ownership_epoch BIGINT UNSIGNED NOT NULL,
    transfer_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    phase TINYINT UNSIGNED NOT NULL,
    UNIQUE KEY uq_player_transfer (transfer_id)
) ENGINE=InnoDB;
