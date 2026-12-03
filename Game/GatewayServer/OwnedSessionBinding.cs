using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

    public bool Matches(GatewayZoneSession session, ZoneOwnedSave save)
    {
        return ReferenceEquals(Session, session) && save.State != null && save.State.CharId == Ownership.CharId && save.State.OwnershipEpoch == Ownership.OwnershipEpoch && save.State.SaveRevision != 0 && save.TransferId == Ownership.TransferId && save.State.Interim != save.Release;
    }
}

// No replacement on conflict. Removal requires the exact binding instance.
public sealed class OwnedSessionBindings
{
    private readonly ConcurrentDictionary<ulong, OwnedSessionBinding> _bindings = new();

    public bool TryAdd(OwnedSessionBinding binding) => _bindings.TryAdd(binding.Ownership.CharId, binding);

    public bool Matches(GatewayZoneSession session, ZoneOwnedSave save)
    {
        return save.State != null && _bindings.TryGetValue(save.State.CharId, out OwnedSessionBinding? binding) && binding.Matches(session, save);
    }

    public bool TryRemove(OwnedSessionBinding binding) => _bindings.TryRemove(new KeyValuePair<ulong, OwnedSessionBinding>(binding.Ownership.CharId, binding));
}
