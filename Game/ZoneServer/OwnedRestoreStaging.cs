using System;
using System.Collections.Generic;
using Game.ZoneCommon;

namespace Game.ZoneServer;

/// <summary>Zone-thread only. Staged snapshots are immutable wire copies. No implicit eviction or activation.</summary>
public sealed class OwnedRestoreStaging
{
    private readonly int _capacity;
    private readonly Dictionary<ulong, byte[]> _entries = new();
    private readonly Dictionary<ulong, object> _sources = new();
    private readonly Dictionary<ulong, ulong> _authorizedClients = new();

    public OwnedRestoreStaging(int capacity = 4096)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    private bool MatchesSource(ulong charId, object? source) => _sources.TryGetValue(charId, out object? owner) ? ReferenceEquals(owner, source) : source == null;

    public int Count => _entries.Count;
    public bool Contains(ulong charId) => _entries.ContainsKey(charId);

    // Only unadmitted snapshots are stored here. Never release durable DB ownership here.
    public int RemoveSource(object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        List<ulong> removed = new();
        foreach (var entry in _sources)
        {
            if (ReferenceEquals(entry.Value, source)) removed.Add(entry.Key);
        }
        foreach (ulong charId in removed)
        {
            _entries.Remove(charId);
            _authorizedClients.Remove(charId);
            _sources.Remove(charId);
        }
        foreach (var key in new List<(ulong, ulong, Guid, ulong)>(_cancelled.Keys))
            if (ReferenceEquals(_cancelled[key], source)) _cancelled.Remove(key);
        return removed.Count;
    }

    private readonly Dictionary<(ulong, ulong, Guid, ulong), object> _cancelled = new();

    public bool TryCancel(ZoneOwnedCancel request, object source)
    {
        var key = (request.CharId, request.OwnershipEpoch, request.TransferId, request.ClientSessionId);
        if (_cancelled.TryGetValue(key, out var previous)) return ReferenceEquals(previous, source);
        if (_cancelled.Count >= _capacity || !MatchesSource(request.CharId, source) || !_entries.TryGetValue(request.CharId, out var bytes) || !ZoneOwnedRestore.TryRead(bytes, out var restore)) return false;
        if (restore.State.OwnershipEpoch != request.OwnershipEpoch || restore.TransferId != request.TransferId) return false;
        if (_authorizedClients.TryGetValue(request.CharId, out var client) && client != request.ClientSessionId) return false;
        _cancelled.Add(key, source);
        _entries.Remove(request.CharId);
        _authorizedClients.Remove(request.CharId);
        _sources.Remove(request.CharId);
        return true;
    }

    public bool TryStage(ZoneOwnedRestore request, out ZoneOwnedRestoreAck ack, object? source = null)
    {
        ack = default;
        PlayerState state = request.State;
        if (state == null || state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision != 0 || state.Interim || request.TransferId == Guid.Empty) return false;
        foreach (var key in _cancelled.Keys)
            if (key.Item1 == state.CharId && key.Item2 == state.OwnershipEpoch && key.Item3 == request.TransferId) return false;
        Span<byte> bytes = stackalloc byte[ZoneOwnedRestore.PacketSize];
        request.Write(bytes);
        if (_entries.TryGetValue(state.CharId, out byte[]? existing))
        {
            if (!MatchesSource(state.CharId, source) || !bytes.SequenceEqual(existing)) return false;
        }
        else
        {
            if (_entries.Count >= _capacity) return false;
            _entries.Add(state.CharId, bytes.ToArray());
            if (source != null) _sources.Add(state.CharId, source);
        }
        ack = new ZoneOwnedRestoreAck { CharId = state.CharId, OwnershipEpoch = state.OwnershipEpoch, TransferId = request.TransferId };
        return true;
    }
    /// <summary>Retains the staged snapshot; authorization alone never admits a player.</summary>
    public bool TryAuthorize(ZoneOwnedActivate request, out ZoneOwnedActivateAck ack, object? source = null)
    {
        ack = default;
        if (!MatchesSource(request.CharId, source) || request.ClientSessionId == 0 || !_entries.TryGetValue(request.CharId, out byte[]? bytes) || !ZoneOwnedRestore.TryRead(bytes, out ZoneOwnedRestore restore)) return false;
        if (restore.State.OwnershipEpoch != request.OwnershipEpoch || restore.TransferId != request.TransferId) return false;
        if (_authorizedClients.TryGetValue(request.CharId, out ulong clientId) && clientId != request.ClientSessionId) return false;
        _authorizedClients[request.CharId] = request.ClientSessionId;
        ack = new ZoneOwnedActivateAck { CharId = request.CharId, OwnershipEpoch = request.OwnershipEpoch, TransferId = request.TransferId, ClientSessionId = request.ClientSessionId };
        return true;
    }

    public bool TryGetAuthorized(ZoneOwnedActivate request, out ZoneOwnedRestore restore, object? source = null)
    {
        restore = default;
        if (!MatchesSource(request.CharId, source) || !_authorizedClients.TryGetValue(request.CharId, out ulong clientId) || clientId != request.ClientSessionId || !_entries.TryGetValue(request.CharId, out byte[]? bytes)) return false;
        if (!ZoneOwnedRestore.TryRead(bytes, out ZoneOwnedRestore decoded) || decoded.State.OwnershipEpoch != request.OwnershipEpoch || decoded.TransferId != request.TransferId) return false;
        restore = decoded;
        return true;
    }

    /// <summary>Consumes an exact authorization once on the zone thread. Caller must establish durable Active ownership before calling.</summary>
    public bool TryConsumeAuthorized(ZoneOwnedActivate request, out ZoneOwnedRestore restore, object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!TryGetAuthorized(request, out restore, source)) return false;
        _entries.Remove(request.CharId);
        _authorizedClients.Remove(request.CharId);
        _sources.Remove(request.CharId);
        return true;
    }

}
