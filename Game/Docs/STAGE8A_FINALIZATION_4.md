# Stage 8A Finalization 4/5 — fault review

Static inspection only; no runtime fault injection. Added five negative/positive ACK assertions to existing TestOwnedSavePacket (both interim and release). No production code or schema changed.

| Scenario | Source evidence | Runtime status |
|---|---|---|
| Duplicate entry / cancellation | TravelTests TestOwnedRestoreStaging, TestOwnedEntryCancellationFence, TestOwnedActivation | Not run |
| AOI cleanup | TestAoiCellDifference; BattleZone removal paths | Not run; cell difference is not full cleanup test |
| Gateway disconnect | ZoneServerMain RetryGatewayResets; BattleZone HandleGatewaySessionReset | Not run |
| Final ACK loss | CompleteOwnedSaveAsync retires before ACK; RetryOwnedFinalStates | Not run |
| Duplicate / stale save | TestOwnedFinalPayloadIdentity, TestOwnedSessionBinding, TestOwnedSavePacket | Not run |
| Offline recovery | OwnershipRecoveryTests fake store commit reply loss and CAS rejection | Not run |

Known unresolved risks: normal HandleLeave removes session mapping before RemoveEntity and queues final state only after removal; an exception can lose the final snapshot. Gateway reset cleanup is in memory; replacement links cannot replay owned finals. Do not claim crash recovery or production readiness. These need runtime verification and defect resolution before release. Producer activation remains deferred to Stage 8B.

Build blockers: dotnet and pwsh absent; upgraded Core dependencies still missing in reconstructed tree (DurableOperationJournal.cs, OperationLedger.cs, Core.Tests.csproj, compatible WriteBehindWorker). No bypass. No live database operations performed.

Run Tools/Verify-Stage8A.ps1 -Configuration Release after restoring compatible Core; optionally -IncludeMySql with a fresh empty dedicated test database. Live fault tests require isolated servers and DB; verify exact persisted payload and ownership, no duplicate active entities, and no false ACK on failed commit. Finalization 5 packages the candidate and records unresolved gates, not a certified release.
