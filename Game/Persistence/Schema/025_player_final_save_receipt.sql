-- Historical proof only. Do not infer live ownership from this table.
CREATE TABLE IF NOT EXISTS player_final_save_receipt (
    char_id BIGINT UNSIGNED NOT NULL,
    ownership_epoch BIGINT UNSIGNED NOT NULL,
    transfer_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    save_revision BIGINT UNSIGNED NOT NULL,
    hash_version SMALLINT UNSIGNED NOT NULL,
    payload_hash BINARY(32) NOT NULL,
    committed_at TIMESTAMP(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
    PRIMARY KEY (char_id, ownership_epoch, transfer_id, save_revision)
) ENGINE=InnoDB;
