CREATE TABLE IF NOT EXISTS game_ticket_gate (
    id TINYINT UNSIGNED NOT NULL PRIMARY KEY
) ENGINE=InnoDB;
INSERT IGNORE INTO game_ticket_gate (id) VALUES (1);
CREATE TABLE IF NOT EXISTS game_tickets (
    ticket_hash BINARY(32) NOT NULL PRIMARY KEY,
    account_id BIGINT UNSIGNED NOT NULL,
    expires_at DATETIME(6) NOT NULL,
    KEY ix_game_ticket_expiry (expires_at)
) ENGINE=InnoDB;
