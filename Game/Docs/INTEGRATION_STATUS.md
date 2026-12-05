# Integrated server source — stage 7D fence retry

This archive overlays the login integrated source and all 16 subsequent stage 7D patches in chronological order. Includes Game, Build and Library/Core; viewer source retained for protocol compatibility, assets not included.

## Safety and completion status
- AccountServer, GatewayServer and ZoneServer source included.
- Multi-Gateway gameplay is isolated staging only. Do not enable against production player data.
- Durable ownership primitives and exact transition retry exist, but live admission, owned save routing, fencing and crash recovery are not integrated end to end.
- Keep the production exclusive Gateway startup guard and ExperimentalOwnershipTransfer rejection enabled.
- No .NET SDK available in packaging environment; compilation and integration tests not performed.
- Before production rollout: build, run existing tests, verify MySQL migrations, implement and test durable ownership admission/release and stale-owner rejection, then validate two-Gateway gameplay and crash recovery before replacing the exclusive guard.

Build from Game using Tools/Verify-Build.ps1 (see STAGE6D.md). See STAGE7D_STAGING_GAMEPLAY.md and STAGE7D_FENCE_RETRY.md for latest changes.
