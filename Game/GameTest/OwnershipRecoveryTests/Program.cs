using Game.Persistence;
using Game.ZoneCommon;

internal static class Program
{
    private const string Confirm = "OFFLINE_CHECKPOINT_LOSS_ACCEPTED";
    private static readonly PlayerOwnershipSnapshot Expected = new(1, 2, 3, Guid.NewGuid(), PlayerOwnershipPhase.Active);
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS: " + name);
    }
    private static async Task Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    public static async Task Main()
    {
        foreach (var phase in new[] { PlayerOwnershipPhase.Active, PlayerOwnershipPhase.Releasing })
        {
            var expected = Expected with { Phase = phase };
            var store = new Store { Current = expected };
            var manager = new OwnershipRecoveryManager(store);
            Check(await manager.RecoverOfflineAsync(expected, Confirm, default) == OwnershipRecoveryResult.Released, "release " + phase);
            Check(store.Current == (expected with { Phase = PlayerOwnershipPhase.Released }), "identity preserved");
            Check(await manager.RecoverOfflineAsync(expected, Confirm, default) == OwnershipRecoveryResult.AlreadyReleased && store.Writes == 1, "replay");
        }
        foreach (var current in new PlayerOwnershipSnapshot?[] { null, Expected with { OwnershipEpoch = 9 }, Expected with { SaveRevision = 9 }, Expected with { TransferId = Guid.NewGuid() }, Expected with { Phase = PlayerOwnershipPhase.Reserved } })
        {
            var store = new Store { Current = current };
            Check(await new OwnershipRecoveryManager(store).RecoverOfflineAsync(Expected, Confirm, default) == OwnershipRecoveryResult.Conflict && store.Writes == 0, "identity conflict");
        }
        var guard = new Store { Current = Expected };
        var m = new OwnershipRecoveryManager(guard);
        foreach (var invalid in new[] { Expected with { CharId = 0 }, Expected with { OwnershipEpoch = 0 }, Expected with { TransferId = Guid.Empty }, Expected with { Phase = PlayerOwnershipPhase.Released } })
            await Throws<ArgumentException>(() => m.RecoverOfflineAsync(invalid, Confirm, default));
        await Throws<InvalidOperationException>(() => m.RecoverOfflineAsync(Expected, "wrong", default));
        await Throws<OperationCanceledException>(() => m.RecoverOfflineAsync(Expected, Confirm, new CancellationToken(true)));
        Check(guard.Reads == 0 && guard.Writes == 0, "guard before IO");
        guard.FailRead = true;
        await Throws<IOException>(() => m.RecoverOfflineAsync(Expected, Confirm, default));
        Check(guard.Writes == 0, "read failure no write");
        guard.FailRead = false;
        guard.Reject = true;
        Check(await m.RecoverOfflineAsync(Expected, Confirm, default) == OwnershipRecoveryResult.Conflict && guard.Current == Expected, "CAS rejection");
        guard.Reject = false;
        guard.LoseReply = true;
        await Throws<IOException>(() => m.RecoverOfflineAsync(Expected, Confirm, default));
        Check(await m.RecoverOfflineAsync(Expected, Confirm, default) == OwnershipRecoveryResult.AlreadyReleased, "commit reply lost then retry");
    }
    private sealed class Store : IDurablePlayerOwnershipStore, IOfflineOwnershipRecoveryStore
    {
        public PlayerOwnershipSnapshot? Current;
        public int Reads, Writes;
        public bool FailRead, Reject, LoseReply;
        public Task<PlayerOwnershipSnapshot?> LoadOwnershipAsync(ulong charId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); Reads++;
            if (FailRead) throw new IOException("read fault");
            return Task.FromResult(Current);
        }
        public Task<bool> RecoverCheckpointAsync(PlayerOwnershipSnapshot expected, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); Writes++;
            if (Reject || Current != expected) return Task.FromResult(false);
            Current = expected with { Phase = PlayerOwnershipPhase.Released };
            if (LoseReply) throw new IOException("reply lost");
            return Task.FromResult(true);
        }
        public Task<PlayerSaveResult> SaveOwnedAsync(PlayerState state, Guid transferId, bool release, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> BootstrapReleasedAsync(ulong charId, CancellationToken ct) => throw new NotSupportedException();
        public Task<ulong?> ReserveAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TransitionAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, PlayerOwnershipPhase from, PlayerOwnershipPhase to, CancellationToken ct) => throw new NotSupportedException();
    }
}
