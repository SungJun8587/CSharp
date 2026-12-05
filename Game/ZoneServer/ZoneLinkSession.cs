// ZoneLinkSession.cs : 존 서버가 Gateway로 맺는 서버 간 연결 세션(클라이언트 측 세션).
using System;
using System.Net.Sockets;
using System.Threading;
using Core.Net;
using Game.Generated;

namespace Game.ZoneServer;

/// <summary>
/// 프레이밍만 알고, 연결/종료/패킷 처리는 ZoneServerMain에 위임한다.
/// 패킷 처리가 false(프로토콜 위반)를 돌려주면 연결을 끊고 링크 스레드가 재접속한다.
/// </summary>
public sealed class ZoneLinkSession : PacketSession
{
    private readonly ZoneServerMain _server;
    internal readonly int SecondaryIndex;
    internal int ChallengeAnswered;
    internal int Registered;
    internal long RegisterRequestId;
    internal int HeartbeatIntervalMs = (int)ProtocolConst.DefaultHeartbeatIntervalMs;
    internal bool IsRegistered => Volatile.Read(ref Registered) != 0;

    public ZoneLinkSession(ZoneServerMain server, int secondaryIndex = -1) : base(RecvUnitBytes)
    {
        _server = server;
        SecondaryIndex = secondaryIndex;
    }

    protected override void OnConnected() => _server.OnLinkConnected(this);

    protected override void OnDisconnected(CloseReason reason) => _server.OnLinkDisconnected(this);

    protected override void OnConnectFailed(SocketError error) => _server.OnLinkDisconnected(this);

    protected override int MaxRecvPacketSize => ProtocolConst.MaxServerPacketBytes;

    private const int RecvUnitBytes = 2048;     // 수신 버퍼 용량 32KB >= 서버 간 패킷 상한

    protected override void OnRecvPacket(ReadOnlySpan<byte> packet)
    {
        if (!_server.OnGatewayPacket(this, packet))
            Disconnect(CloseReason.ProtocolError);
    }
}
