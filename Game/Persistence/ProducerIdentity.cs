using System;
using System.Threading;
using System.Threading.Tasks;

namespace Game.Persistence;

// Identity is not authentication. Only a trusted, exclusive provisioning authority
// may advance a generation; never expose this operation to a zone packet handler.
public sealed record ProducerIdentity(Guid ServerId, ulong InstanceEpoch, Guid InstanceId)
{
    public void Validate()
    {
        if (ServerId == Guid.Empty || InstanceEpoch == 0 || InstanceId == Guid.Empty)
            throw new ArgumentException("Invalid producer identity.");
    }
}

public interface IProducerIdentityStore
{
    // expectedEpoch=0 provisions a new logical server. Reuse instanceId on retry.
    Task<ProducerIdentity?> AdvanceProducerAsync(Guid serverId, ulong expectedEpoch, Guid instanceId, CancellationToken ct);
    Task<bool> IsCurrentProducerAsync(ProducerIdentity identity, CancellationToken ct);
}
