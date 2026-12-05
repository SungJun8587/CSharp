-- Offline only. Stop/fence every writer and replay all journals before use.
-- Back up the database. This is not an automatic migration.
-- Set @bootstrap_confirm = 'OFFLINE_WRITERS_FENCED';
-- Set @bootstrap_first and @bootstrap_last to an inclusive character ID range.
-- Use a dedicated connection; on any SQL error ROLLBACK and disconnect.
START TRANSACTION;
INSERT INTO player_save_version (char_id)
SELECT p.char_id FROM players p
LEFT JOIN player_ownership o ON o.char_id = p.char_id
LEFT JOIN player_save_version v ON v.char_id = p.char_id
WHERE @bootstrap_confirm = 'OFFLINE_WRITERS_FENCED'
  AND @bootstrap_first > 0 AND @bootstrap_last >= @bootstrap_first
  AND @bootstrap_last - @bootstrap_first <= 9999
  AND p.char_id BETWEEN @bootstrap_first AND @bootstrap_last
  AND o.char_id IS NULL AND v.char_id IS NULL;
INSERT INTO player_ownership (char_id, ownership_epoch, transfer_id, phase)
SELECT p.char_id, 0, REPLACE(UUID(), '-', ''), 0
FROM players p
JOIN player_save_version v ON v.char_id = p.char_id
LEFT JOIN player_ownership o ON o.char_id = p.char_id
WHERE @bootstrap_confirm = 'OFFLINE_WRITERS_FENCED'
  AND @bootstrap_first > 0 AND @bootstrap_last >= @bootstrap_first
  AND @bootstrap_last - @bootstrap_first <= 9999
  AND p.char_id BETWEEN @bootstrap_first AND @bootstrap_last
  AND v.ownership_epoch = 0 AND v.save_revision = 0 AND o.char_id IS NULL;
SELECT ROW_COUNT() AS initialized_rows;
COMMIT;
SET @bootstrap_confirm = NULL, @bootstrap_first = NULL, @bootstrap_last = NULL;
