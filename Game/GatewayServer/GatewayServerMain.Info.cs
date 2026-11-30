// GatewayServerMain.Info.cs : 관리 도구의 서버 목록 보기(ServerListPackets.cs). Gateway 의 설정/상태와 연결된 존 서버의 주소/상태를 읽기 전용으로 돌려준다.
using System;
using System.Collections.Generic;
using System.Net;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;

namespace Game.GatewayServer;

public sealed partial class GatewayServerMain
{
    private long _startedMs;                    // Start 를 부른 시각(Environment.TickCount64). 가동 시간 계산용

    /// <summary>
    /// 서버 목록 요청에 답한다. AdminCommands 가 꺼져 있거나 로그인을 마치지 않은 연결은 Result 만 담아 거절한다.
    /// 존 서버 주소는 그 존 서버가 Gateway 로 맺은 연결에서 본 주소다(존 서버는 접속을 받지 않으므로 포트는 보낸 쪽 포트).
    /// </summary>
    private bool HandleServerList(GatewayClientSession client, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < GwServerListReq.Size)
            return false;
        if (!_options.AdminCommands) { client.SendPacket(new GwServerListRes { Result = ServerListResult.Disabled }); return true; }
        if (!client.IsLoggedIn) { client.SendPacket(new GwServerListRes { Result = ServerListResult.NotLoggedIn }); return true; }
        client.SendPacket(BuildServerList());
        return true;
    }

    internal GwServerListRes BuildServerList()
    {
        GatewayOptions o = _options;
        List<ZoneNode> nodes = _router.Snapshot();
        nodes.Sort((a, b) => a.ZoneId.CompareTo(b.ZoneId));
        long now = TimeUtil.MonotonicNowMillis();
        int n = Math.Min(nodes.Count, GwServerListRes.MaxEntries);
        GwServerListEntry[] zones = new GwServerListEntry[n];
        for (int i = 0; i < n; ++i)
        {
            ZoneNode z = nodes[i];
            IPEndPoint? ep = z.Session?.RemoteEndPoint;
            zones[i] = new GwServerListEntry
            {
                ZoneId = z.ZoneId, Kind = (byte)z.Kind, Name = z.ServerName,
                Ip = ep?.Address.ToString() ?? "", Port = (ushort)(ep?.Port ?? 0),
                Active = (uint)Math.Max(0, z.Active), Capacity = z.Capacity, Reported = z.Reported,
                LastTickUs = z.LastTick, MaxTickUs = z.MaxTick, HeartbeatAgeMs = (uint)Math.Max(0, Math.Min(uint.MaxValue, now - z.LastHeartbeat)),
            };
        }
        IPEndPoint? cep = ClientEndPoint, zep = ZoneEndPoint;
        byte flags = 0;
        if (o.RequireAccountAuth) flags |= GwServerListRes.FlagAccountAuth;
        if (_zoneAuthKey != null) flags |= GwServerListRes.FlagZoneAuth;
        if (nodes.Count > n) flags |= GwServerListRes.FlagTruncated;
        return new GwServerListRes
        {
            Result = ServerListResult.Ok, Flags = flags,
            ClientPort = (uint)(cep?.Port ?? o.ClientPort), MaxClients = (uint)Math.Max(0, o.MaxClientSessions), Clients = (uint)ClientCount,
            ZonePort = (uint)(zep?.Port ?? o.ZonePort), MaxZoneSessions = (uint)Math.Max(0, o.MaxZoneSessions), ZoneSessions = (uint)nodes.Count,
            UptimeSec = (uint)Math.Max(0, Math.Min(uint.MaxValue, (Environment.TickCount64 - _startedMs) / 1000)),
            HeartbeatTimeoutMs = o.HeartbeatTimeoutMs, ClientMaxPacketsPerSec = o.ClientMaxPacketsPerSec,
            ServerUnix = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Name = "Gateway", ClientIp = o.ClientBindIp, ZoneIp = o.ZoneBindIp, Zones = zones,
        };
    }
}
