// IZoneLink.cs : 전투 존이 Gateway로 패킷을 내보내는 경로.
using System;
using Game.ZoneCommon;

namespace Game.ZoneServer;

/// <summary>
/// 존이 쓰는 송신 경로. 구현체(ZoneServerMain)는 Gateway 연결이 없거나 끊겨 있으면 조용히 버린다.
/// 존 스레드에서 호출되므로 블로킹하면 안 된다.
/// </summary>
public interface IZoneLink
{
    /// <summary>Gateway에 서버 간 패킷(헤더 포함)을 보낸다.</summary>
    void SendToGateway(ReadOnlySpan<byte> packet);

    /// <summary>Gateway에 보내고, 연결이 없거나 보내지 못했으면 false. 잃으면 안 되는 상태(퇴장 상태)를 보낼 때 쓴다. 기본 구현은 항상 성공으로 본다.</summary>
    bool TrySendToGateway(ReadOnlySpan<byte> packet)
    {
        SendToGateway(packet);
        return true;
    }

    // Active player saves must use the same route as client control traffic.
    bool TrySendClientState(ulong clientSessionId, ReadOnlySpan<byte> packet) => TrySendToGateway(packet);

    bool TrySendState(ulong clientSessionId, in ZoneStateSave save)
    {
        Span<byte> packet = stackalloc byte[ZoneStateSave.PacketSize];
        save.Write(packet);
        return TrySendClientState(clientSessionId, packet);
    }

    // Recovery is currently restricted to the single configured Gateway endpoint.
    bool TryRetryState(in ZoneStateSave save)
    {
        Span<byte> packet = stackalloc byte[ZoneStateSave.PacketSize];
        save.Write(packet);
        return TrySendToGateway(packet);
    }

    // Owned final saves must stay bound to the original authenticated Gateway.
    // Implementations without ownership-aware routing must fail closed.
    bool TrySendOwnedFinal(ulong sessionId, in ZoneOwnedSave save) => false;

    bool TryRetryOwnedFinal(in ZoneOwnedSave save) => false;

    // Server-to-server response addressed to the gateway owning this client.
    void SendClientControl(ulong clientSessionId, ReadOnlySpan<byte> packet) => SendToGateway(packet);

    // Called on the zone thread after a client leaves.
    void ReleaseClientRoute(ulong clientSessionId) { }

    /// <summary>클라이언트 한 명에게 패킷(헤더 포함)을 중계한다.</summary>
    void SendToClient(ulong clientSessionId, ReadOnlySpan<byte> packet);

    /// <summary>같은 패킷을 여러 클라이언트에게 중계한다. 수신자가 많으면 구현체가 나눠 보낸다.</summary>
    void SendToClients(ReadOnlySpan<ulong> clientSessionIds, ReadOnlySpan<byte> packet);
}
