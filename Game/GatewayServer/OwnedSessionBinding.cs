using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Game.Persistence;
using Game.ZoneCommon;

namespace Game.GatewayServer;

// Local authorization metadata only. Never reconstruct it from an incoming save.
public sealed class OwnedSessionBinding
{
    public GatewayZoneSession Session { get; }
    public PlayerOwnershipSnapshot Ownership { get; }

    public OwnedSessionBinding(GatewayZoneSession session, PlayerOwnershipSnapshot ownership)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(ownership);
        if (ownership.CharId == 0 || ownership.OwnershipEpoch == 0 || ownership.TransferId == Guid.Empty || ownership.Phase != PlayerOwnershipPhase.Reserved || ownership.SaveRevision != 0) throw new ArgumentException("Expected a reserved ownership snapshot.");
        Session = session;
        Ownership = ownership;
    }

    private readonly object _saveGate = new();
    private ulong _finalRevision;
    private byte[]? _finalPayload;
    private Task<bool>? _finalTask;

    // Serialize admission, not database I/O. Finalization drains all earlier admitted saves.
    public Task<bool> SubmitSave(WriteBehindPlayerStore store, ZoneOwnedSave save)
    {
        lock (_saveGate)
        {
            if (!Matches(Session, save)) return Task.FromResult(false);
            if (!save.Release)
            {
                if (_finalRevision != 0) return Task.FromResult(false);
                return store.EnqueueOwnedAsync(save.State, save.TransferId, false);
            }
            if (_finalRevision != 0 && _finalRevision != save.State.SaveRevision) return Task.FromResult(false);
            // Freeze the first final payload, not just its revision. A retry with different
            // contents must never receive an ACK for the original committed snapshot.
            byte[] payload = new byte[ZoneOwnedSave.PacketSize];
            save.Write(payload);
            if (_finalPayload != null && !payload.AsSpan().SequenceEqual(_finalPayload)) return Task.FromResult(false);
            _finalPayload ??= payload;
            _finalRevision = save.State.SaveRevision;
            if (_finalTask != null && (!_finalTask.IsCompleted || (_finalTask.IsCompletedSuccessfully && _finalTask.Result))) return _finalTask;
            // FlushCharacter is synchronous; never execute it on the network receive thread.
            if (!ZoneOwnedSave.TryRead(_finalPayload, out ZoneOwnedSave frozen)) return Task.FromResult(false);
            PlayerState snapshot = frozen.State;
            Guid transferId = frozen.TransferId;
            _finalTask = Task.Run(async () =>
            {
                // Only this previously authorized, frozen payload may query commit evidence.
                // Do not replay a write when the historical commit is already proven.
                if (await store.HasCommittedFinalAsync(snapshot, transferId, CancellationToken.None).ConfigureAwait(false)) return true;
                if (store.IsFaulted) return false;
                return await store.FinalizeOwnedAsync(snapshot, transferId, 2000, CancellationToken.None).ConfigureAwait(false);
            });
            return _finalTask;
        }
    }

    public bool IsCommittedFinal(GatewayZoneSession session, ZoneOwnedSave save)
    {
        lock (_saveGate)
        {
            if (!save.Release || !Matches(session, save) || _finalPayload == null || _finalTask == null || !_finalTask.IsCompletedSuccessfully || !_finalTask.Result) return false;
            byte[] payload = new byte[ZoneOwnedSave.PacketSize];
            save.Write(payload);
            return payload.AsSpan().SequenceEqual(_finalPayload);
        }
    }

    public bool Matches(GatewayZoneSession session, ZoneOwnedSave save)
    {
        return ReferenceEquals(Session, session) && save.State != null && save.State.CharId == Ownership.CharId && save.State.OwnershipEpoch == Ownership.OwnershipEpoch && save.State.SaveRevision != 0 && save.TransferId == Ownership.TransferId && save.State.Interim != save.Release;
    }
}

// No replacement on conflict. Removal requires the exact binding instance.
public sealed class OwnedSessionBindings
{
    private readonly ConcurrentDictionary<ulong, OwnedSessionBinding> _bindings = new();

    private readonly object _receiptGate = new();
    private readonly Dictionary<(ulong, ulong, Guid), (OwnedSessionBinding Binding, long Expires)> _receipts = new();
    private const int MaxReceipts = 4096;

    public bool RetireCommitted(OwnedSessionBinding binding, ZoneOwnedSave save)
    {
        if (!binding.IsCommittedFinal(binding.Session, save)) return false;
        lock (_receiptGate)
        {
            long now = Environment.TickCount64;
            var key = (save.State.CharId, save.State.OwnershipEpoch, save.TransferId);
            if (_receipts.TryGetValue(key, out var existing) && ReferenceEquals(existing.Binding, binding) && existing.Expires > now) return true;
            if (!IsCurrent(binding)) return false;
            foreach (var entry in new List<(ulong, ulong, Guid)>(_receipts.Keys))
            {
                if (_receipts[entry].Expires <= now) _receipts.Remove(entry);
            }
            if (_receipts.Count >= MaxReceipts) return false; // retain active binding on saturation
            _receipts[key] = (binding, now + 120000);
            if (TryRemove(binding)) return true;
            _receipts.Remove(key);
            return false;
        }
    }

    public bool MatchesCommittedFinal(GatewayZoneSession session, ZoneOwnedSave save)
    {
        if (!save.Release || save.State == null) return false;
        lock (_receiptGate)
        {
            return _receipts.TryGetValue((save.State.CharId, save.State.OwnershipEpoch, save.TransferId), out var receipt) && receipt.Expires > Environment.TickCount64 && receipt.Binding.IsCommittedFinal(session, save);
        }
    }

    public bool TryAdd(OwnedSessionBinding binding) => _bindings.TryAdd(binding.Ownership.CharId, binding);

    public bool IsCurrent(OwnedSessionBinding binding) => _bindings.TryGetValue(binding.Ownership.CharId, out var current) && ReferenceEquals(current, binding);

    public bool Matches(GatewayZoneSession session, ZoneOwnedSave save)
    {
        return save.State != null && _bindings.TryGetValue(save.State.CharId, out OwnedSessionBinding? binding) && binding.Matches(session, save);
    }

    public bool TryGetMatching(GatewayZoneSession session, ZoneOwnedSave save, out OwnedSessionBinding? binding)
    {
        binding = null;
        if (save.State == null || !_bindings.TryGetValue(save.State.CharId, out var found) || !found.Matches(session, save)) return false;
        binding = found;
        return true;
    }

    // Local cleanup only: never release durable ownership on a transport failure.
    public int RemoveSession(GatewayZoneSession session)
    {
        lock (_receiptGate)
        {
            foreach (var key in new List<(ulong, ulong, Guid)>(_receipts.Keys))
            {
                if (ReferenceEquals(_receipts[key].Binding.Session, session)) _receipts.Remove(key);
            }
        }
        int removed = 0;
        foreach (OwnedSessionBinding binding in _bindings.Values)
        {
            if (ReferenceEquals(binding.Session, session) && TryRemove(binding)) ++removed;
        }
        return removed;
    }

    // Only after exact staged cancellation, before any entry dispatch.
    public bool RemoveCancelled(GatewayZoneSession session, PlayerOwnershipSnapshot reserved)
    {
        if (!_bindings.TryGetValue(reserved.CharId, out var binding)) return true;
        if (!ReferenceEquals(binding.Session, session) || binding.Ownership != reserved) return false;
        return TryRemove(binding);
    }

    public bool TryRemove(OwnedSessionBinding binding) => _bindings.TryRemove(new KeyValuePair<ulong, OwnedSessionBinding>(binding.Ownership.CharId, binding));
}
