-- OFFLINE ONLY. Stop/fence all producers and replay all journals before use.
-- Back up DB. Explicitly accept loss of gameplay not present in the durable checkpoint.
-- Set @recover_confirm = 'OFFLINE_CHECKPOINT_LOSS_ACCEPTED', @recover_char_id,
-- @recover_epoch, @recover_revision (including zero), @recover_transfer_id,
-- @recover_phase (3 or 4) in the same dedicated connection.
-- Never use on a live world. Does not release the gateway startup guard.
SET @locked_epoch = NULL, @locked_revision = NULL;
START TRANSACTION;
SELECT ownership_epoch, save_revision INTO @locked_epoch, @locked_revision
FROM player_save_version WHERE char_id = @recover_char_id FOR UPDATE;
UPDATE player_ownership o
JOIN player_save_version v ON v.char_id = o.char_id
JOIN players p ON p.char_id = o.char_id
SET o.phase = 0
WHERE @recover_confirm = 'OFFLINE_CHECKPOINT_LOSS_ACCEPTED'
  AND @recover_char_id > 0 AND @recover_epoch > 0
  AND @recover_revision IS NOT NULL AND @recover_phase IN (3,4)
  AND @locked_epoch = @recover_epoch AND @locked_revision = @recover_revision
  AND o.char_id = @recover_char_id AND o.ownership_epoch = @recover_epoch
  AND v.ownership_epoch = @recover_epoch AND v.save_revision = @recover_revision
  AND o.transfer_id = @recover_transfer_id AND o.phase = @recover_phase;
SET @recovered_rows = ROW_COUNT();
COMMIT;
SELECT @recovered_rows AS recovered_rows;
SET @recover_confirm = NULL, @recover_char_id = NULL, @recover_epoch = NULL,
    @recover_revision = NULL, @recover_transfer_id = NULL, @recover_phase = NULL,
    @locked_epoch = NULL, @locked_revision = NULL, @recovered_rows = NULL;
