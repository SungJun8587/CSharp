-- Read-only inventory; run against the world database after fencing and journal replay.
SELECT o.char_id, o.ownership_epoch, o.transfer_id, o.phase,
       v.ownership_epoch AS version_epoch, v.save_revision,
       CASE WHEN p.char_id IS NULL OR v.char_id IS NULL
                 OR v.ownership_epoch <> o.ownership_epoch THEN 'INCONSISTENT'
            WHEN o.phase IN (1,2) AND v.save_revision = 0 THEN 'UNEXPOSED_REVIEW'
            WHEN o.phase IN (3,4) THEN 'CHECKPOINT_REVIEW'
            ELSE 'MANUAL_REVIEW' END AS recovery_class
FROM player_ownership o
LEFT JOIN player_save_version v ON v.char_id = o.char_id
LEFT JOIN players p ON p.char_id = o.char_id
WHERE o.phase <> 0 OR v.char_id IS NULL OR p.char_id IS NULL
   OR v.ownership_epoch <> o.ownership_epoch
ORDER BY o.char_id;
