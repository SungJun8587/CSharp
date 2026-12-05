-- Registry only; not an authorization grant or lease. Never delete/reset epochs.
CREATE TABLE IF NOT EXISTS producer_identity (
    server_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL PRIMARY KEY,
    instance_epoch BIGINT UNSIGNED NOT NULL,
    instance_id CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    UNIQUE KEY uq_producer_instance (instance_id)
) ENGINE=InnoDB;
