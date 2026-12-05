using System;
using Game.ZoneCommon;
using System.Threading;
using System.Threading.Tasks;

namespace Game.Persistence;

public enum PlayerOwnershipPhase : byte
{
    Released = 0, Reserved = 1, Restoring = 2, Active = 3, Releasing = 4
}

public sealed record PlayerOwnershipSnapshot(ulong CharId, ulong OwnershipEpoch, ulong SaveRevision, Guid TransferId, PlayerOwnershipPhase Phase);

// Caller must establish exclusive offline access before bootstrap, and stop the
// previous producer before releasing. A phase is not evidence of network delivery.
public interface IDurablePlayerOwnershipStore
{
    // The caller must keep the payload immutable for each epoch/revision.
    Task<PlayerSaveResult> SaveOwnedAsync(PlayerState state, Guid transferId, bool release, CancellationToken ct);
    Task<PlayerOwnershipSnapshot?> LoadOwnershipAsync(ulong charId, CancellationToken ct);
    Task<bool> BootstrapReleasedAsync(ulong charId, CancellationToken ct);
    Task<ulong?> ReserveAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, CancellationToken ct);
    Task<bool> TransitionAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, PlayerOwnershipPhase from, PlayerOwnershipPhase to, CancellationToken ct);
}

// Historical commit evidence, not a producer or connection authorization.
public interface IFinalSaveReceiptStore
{
    Task<bool> HasCommittedFinalAsync(PlayerState state, Guid transferId, CancellationToken ct);
}
