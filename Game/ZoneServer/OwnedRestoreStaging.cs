using System;
using System.Collections.Generic;
using Game.ZoneCommon;

namespace Game.ZoneServer;

/// <summary>Zone-thread only. Staged snapshots are immutable wire copies. No implicit eviction or activation.</summary>
public sealed class OwnedRestoreStaging
{
    private readonly int _capacity;
    private readonly Dictionary<ulong, byte[]> _entries = new();
    private readonly Dictionary<ulong, ulong> _authorizedClients = new();

    public OwnedRestoreStaging(int capacity = 4096)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public int Count => _entries.Count;
    public bool Contains(ulong charId) => _entries.ContainsKey(charId);

    public bool TryStage(ZoneOwnedRestore request, out ZoneOwnedRestoreAck ack)
    {
        ack = default;
        PlayerState state = request.State;
        if (state == null || state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision != 0 || state.Interim || request.TransferId == Guid.Empty) return false;
        Span<byte> bytes = stackalloc byte[ZoneOwnedRestore.PacketSize];
        request.Write(bytes);
        if (_entries.TryGetValue(state.CharId, out byte[]? existing))
        {
            if (!bytes.SequenceEqual(existing)) return false;
        }
        else
        {
            if (_entries.Count >= _capacity) return false;
            _entries.Add(state.CharId, bytes.ToArray());
        }
        ack = new ZoneOwnedRestoreAck { CharId = state.CharId, OwnershipEpoch = state.OwnershipEpoch, TransferId = request.TransferId };
        return true;
    }
    /// <summary>Retains the staged snapshot; authorization alone never admits a player.</summary>
    public bool TryAuthorize(ZoneOwnedActivate request, out ZoneOwnedActivateAck ack)
    {
        ack = default;
        if (request.ClientSessionId == 0 || !_entries.TryGetValue(request.CharId, out byte[]? bytes) || !ZoneOwnedRestore.TryRead(bytes, out ZoneOwnedRestore restore)) return false;
        if (restore.State.OwnershipEpoch != request.OwnershipEpoch || restore.TransferId != request.TransferId) return false;
        if (_authorizedClients.TryGetValue(request.CharId, out ulong clientId) && clientId != request.ClientSessionId) return false;
        _authorizedClients[request.CharId] = request.ClientSessionId;
        ack = new ZoneOwnedActivateAck { CharId = request.CharId, OwnershipEpoch = request.OwnershipEpoch, TransferId = request.TransferId, ClientSessionId = request.ClientSessionId };
        return true;
    }

    public bool TryGetAuthorized(ZoneOwnedActivate request, out ZoneOwnedRestore restore)
    {
        restore = default;
        if (!_authorizedClients.TryGetValue(request.CharId, out ulong clientId) || clientId != request.ClientSessionId || !_entries.TryGetValue(request.CharId, out byte[]? bytes)) return false;
        if (!ZoneOwnedRestore.TryRead(bytes, out ZoneOwnedRestore decoded) || decoded.State.OwnershipEpoch != request.OwnershipEpoch || decoded.TransferId != request.TransferId) return false;
        restore = decoded;
        return true;
    }
}
