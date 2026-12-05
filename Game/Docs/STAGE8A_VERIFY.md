# Stage 8A verification

Apply this cumulative patch over Stage 7D and its compatible upgraded Library/Core.
Run from repository root: `powershell -NoProfile -File Game/Tools/Verify-Stage8A.ps1`.
The wrapper runs existing build/regression checks including viewer and Core, then builds the MySQL test executable without executing it. It clears CORE_DATA_TEST_DB during verification and restores it afterwards.
MySQL tests are destructive: use a separate disposable database only. No recovery SQL is executed by this wrapper. Production ownership guard remains unchanged. Live transfer, partial registration rollback and crash recovery still require validation.
