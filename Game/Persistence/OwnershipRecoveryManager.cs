using System;
using System.Threading;
using System.Threading.Tasks;

namespace Game.Persistence;

// Offline administration only. The caller must maintain exclusive access
// throughout the operation. This interface does not establish fencing.
public interface IOfflineOwnershipRecoveryStore
{
    Task<bool> RecoverCheckpointAsync(PlayerOwnershipSnapshot expected, CancellationToken ct);
}

public enum OwnershipRecoveryResult
{
    Released,
    AlreadyReleased,
    Conflict
}

public sealed class OwnershipRecoveryManager
{
    private readonly IDurablePlayerOwnershipStore _reader;
    private readonly IOfflineOwnershipRecoveryStore _writer;

    public OwnershipRecoveryManager(IDurablePlayerOwnershipStore store)
    {
        _reader = store ?? throw new ArgumentNullException(nameof(store));
        _writer = store as IOfflineOwnershipRecoveryStore ?? throw new ArgumentException("Offline recovery is not supported by this store.", nameof(store));
    }

    public static void Validate(PlayerOwnershipSnapshot expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (expected.CharId == 0 || expected.OwnershipEpoch == 0 || expected.TransferId == Guid.Empty ||
            expected.Phase is not (PlayerOwnershipPhase.Active or PlayerOwnershipPhase.Releasing))
        {
            throw new ArgumentException("Invalid interrupted checkpoint identity.", nameof(expected));
        }
    }

    // Confirmation is an operator attestation, NOT proof of fencing.
    // All producers must remain stopped, journals replayed and DB backed up.
    public async Task<OwnershipRecoveryResult> RecoverOfflineAsync(PlayerOwnershipSnapshot expected, string confirmation, CancellationToken ct)
    {
        Validate(expected);
        if (!string.Equals(confirmation, "OFFLINE_CHECKPOINT_LOSS_ACCEPTED", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Explicit offline checkpoint confirmation required.");
        }
        ct.ThrowIfCancellationRequested();
        PlayerOwnershipSnapshot? current = await _reader.LoadOwnershipAsync(expected.CharId, ct).ConfigureAwait(false);
        if (current == expected && await _writer.RecoverCheckpointAsync(expected, ct).ConfigureAwait(false))
        {
            return OwnershipRecoveryResult.Released;
        }
        current = await _reader.LoadOwnershipAsync(expected.CharId, ct).ConfigureAwait(false);
        if (current == (expected with { Phase = PlayerOwnershipPhase.Released }))
        {
            return OwnershipRecoveryResult.AlreadyReleased;
        }
        return OwnershipRecoveryResult.Conflict;
    }
}
