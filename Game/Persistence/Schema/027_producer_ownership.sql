CREATE TABLE IF NOT EXISTS player_ownership_producer (
 char_id BIGINT UNSIGNED NOT NULL PRIMARY KEY,
 server_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 instance_epoch BIGINT UNSIGNED NOT NULL,
 instance_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS player_final_receipt_producer (
 char_id BIGINT UNSIGNED NOT NULL,
 ownership_epoch BIGINT UNSIGNED NOT NULL,
 transfer_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 save_revision BIGINT UNSIGNED NOT NULL,
 server_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 instance_epoch BIGINT UNSIGNED NOT NULL,
 instance_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 PRIMARY KEY (char_id, ownership_epoch, transfer_id, save_revision)
) ENGINE=InnoDB;
