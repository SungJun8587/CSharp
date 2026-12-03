-- Apply before deploying the new server. Existing characters start at epoch/revision zero.
CREATE TABLE IF NOT EXISTS player_save_version (
    char_id BIGINT UNSIGNED NOT NULL,
    ownership_epoch BIGINT UNSIGNED NOT NULL DEFAULT 0,
    save_revision BIGINT UNSIGNED NOT NULL DEFAULT 0,
    PRIMARY KEY (char_id)
) ENGINE=InnoDB;
