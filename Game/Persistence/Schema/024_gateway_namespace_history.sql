-- Apply once on the authoritative world primary. Never truncate, delete or reseed.
CREATE TABLE IF NOT EXISTS gateway_namespace_history (
    id INT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
    allocated_at DATETIME(6) NOT NULL
) ENGINE=InnoDB;
