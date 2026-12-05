-- MANUAL OFFLINE RECOVERY ONLY. Not a schema migration.
-- Stop and fence ALL gateways/zones for this world; replay all durable journals.
-- Verify that this reservation NEVER admitted a player. Back up the database.
-- Set all four values explicitly in the same connection before sourcing this file.
-- @recover_confirm = 'OFFLINE_UNEXPOSED_VERIFIED'
-- @recover_char_id, @recover_epoch, @recover_transfer_id (32 hex digits)
START TRANSACTION;
SELECT ownership_epoch, save_revision INTO @locked_epoch, @locked_revision
FROM player_save_version WHERE char_id = @recover_char_id FOR UPDATE;
UPDATE player_ownership o
JOIN player_save_version v ON v.char_id = o.char_id
JOIN players p ON p.char_id = o.char_id
SET o.phase = 0
WHERE @recover_confirm = 'OFFLINE_UNEXPOSED_VERIFIED'
  AND @recover_char_id > 0 AND @recover_epoch > 0
  AND o.char_id = @recover_char_id AND o.ownership_epoch = @recover_epoch
  AND v.ownership_epoch = @recover_epoch AND v.save_revision = 0
  AND o.transfer_id = @recover_transfer_id AND o.phase IN (1, 2);
SELECT ROW_COUNT() AS recovered_rows;
COMMIT;
SET @recover_confirm = NULL, @recover_char_id = NULL, @recover_epoch = NULL, @recover_transfer_id = NULL, @locked_epoch = NULL, @locked_revision = NULL;
