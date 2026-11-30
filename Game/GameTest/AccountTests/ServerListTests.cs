// 관리 도구의 서버 목록 보기 패킷(GwServerListReq/Res, 28/29): 번호와 크기 고정, 응답 왕복, 실제 Gateway 가 존 서버 주소를 담아 답하는지(AdminCommands 켜짐/꺼짐, 로그인 전), 뷰어가 그 바이트를 같은 배치로 읽는지.
using System;
using Core.Net;
using Game.GatewayServer;
using Game.Generated;
using Game.ZoneCommon;

namespace Game.AccountTests;

internal static class ServerListTests
{
    private static GwServerListRes? Ask(TestClient c, out byte[]? raw)
    {
        c.Tx(new GwServerListReq());
        raw = c.Take(ServerListPacketType.Res);
        return raw != null && GwServerListRes.TryRead(raw, out GwServerListRes v) ? v : null;
    }

    private static void Login(TestClient c, ulong charId)
    {
        c.Tx(new GwLoginReq { CharId = charId });
        c.Take((ushort)GatewayPacketType.GwLoginRes);
    }

    public static void Run()
    {
        Program.Check("서버 목록 패킷: 번호 고정(28/29)과 크기", ServerListPacketType.Req == 28 && ServerListPacketType.Res == 29 && GwServerListReq.Size == 4 && GwServerListRes.Size == 1528 && GwServerListEntry.Size == 112);

        GwServerListEntry[] zs =
        {
            new GwServerListEntry { ZoneId = 1, Kind = 1, Port = 50000, Active = 10, Capacity = 500, Reported = 9, LastTickUs = 1500, MaxTickUs = 9000, HeartbeatAgeMs = 700, Name = "존서버-1", Ip = "192.168.0.10" },
            new GwServerListEntry { ZoneId = 2, Kind = 2, Port = 50001, Name = new string('가', 20), Ip = "fe80::1234:5678:9abc:def0" },
        };
        GwServerListRes a = new GwServerListRes
        {
            Result = ServerListResult.Ok, Flags = GwServerListRes.FlagAccountAuth | GwServerListRes.FlagTruncated, ClientPort = 7000, MaxClients = 5000, Clients = 3, ZonePort = 7100, MaxZoneSessions = 64, ZoneSessions = 2,
            UptimeSec = 4000, HeartbeatTimeoutMs = 15000, ClientMaxPacketsPerSec = 120, ServerUnix = 1796000000UL, Name = "Gateway", ClientIp = "0.0.0.0", ZoneIp = "127.0.0.1", Zones = zs,
        };
        byte[] buf = new byte[GwServerListRes.Size];
        int n = a.Write(buf);
        bool ok = GwServerListRes.TryRead(buf, out GwServerListRes b);
        Program.Check("서버 목록 패킷: 응답 왕복", n == GwServerListRes.Size && ok && b.Result == ServerListResult.Ok && b.Flags == a.Flags && b.ClientPort == 7000 && b.MaxClients == 5000 && b.Clients == 3 && b.ZonePort == 7100
            && b.MaxZoneSessions == 64 && b.ZoneSessions == 2 && b.UptimeSec == 4000 && b.HeartbeatTimeoutMs == 15000 && b.ClientMaxPacketsPerSec == 120 && b.ServerUnix == 1796000000UL
            && b.Name == "Gateway" && b.ClientIp == "0.0.0.0" && b.ZoneIp == "127.0.0.1" && b.Zones!.Length == 2);
        Program.Check("서버 목록 패킷: 존 항목 왕복(IPv6 주소, 글자 경계에서 자른 이름 포함)", b.Zones![0].ZoneId == 1 && b.Zones[0].Port == 50000 && b.Zones[0].Active == 10 && b.Zones[0].Capacity == 500 && b.Zones[0].Reported == 9
            && b.Zones[0].LastTickUs == 1500 && b.Zones[0].MaxTickUs == 9000 && b.Zones[0].HeartbeatAgeMs == 700 && b.Zones[0].Name == "존서버-1" && b.Zones[0].Ip == "192.168.0.10"
            && b.Zones[1].Name == new string('가', 10) && b.Zones[1].Ip == "fe80::1234:5678:9abc:def0");
        Program.Check("서버 목록 패킷: 헤더 크기와 번호", BitConverter.ToUInt16(buf, 0) == GwServerListRes.Size && BitConverter.ToUInt16(buf, 2) == ServerListPacketType.Res);
        GwServerListRes off = new GwServerListRes { Result = ServerListResult.Disabled };
        off.Write(buf);
        GwServerListRes.TryRead(buf, out GwServerListRes d);
        Program.Check("서버 목록 패킷: 거절 응답은 Result 만 담는다", d.Result == ServerListResult.Disabled && d.ClientPort == 0 && d.Zones!.Length == 0 && d.Name == "");
        Program.Check("서버 목록 패킷: 짧은 패킷은 읽지 않는다", !GwServerListRes.TryRead(new byte[GwServerListRes.Size - 1], out _));

        // 실제 Gateway: 존 서버 하나를 등록해 두고 목록을 요청한다
        using GatewayServerMain gw = new GatewayServerMain();
        bool started = gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0, AdminCommands = true });
        Program.Check("서버 목록: Gateway 시작(AdminCommands 켜짐)", started);
        if (!started) return;
        using ClientService zsvc = new ClientService(gw.ZoneEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
        TestClient zone = (TestClient)zsvc.ConnectAsync().GetAwaiter().GetResult();
        byte[] reg = new byte[ZoneRegisterReq.Size];
        new ZoneRegisterReq { ProtocolVersion = ProtocolConst.ZoneProtocolVersion, ZoneId = 42, Kind = (byte)ZoneKind.Field, Capacity = 10, ServerName = "T-서버" }.Write(reg);
        zone.Send(reg);
        byte[]? rr = zone.Take((ushort)ZoneServerPacketType.ZoneRegisterRes, 3000);
        Program.Check("서버 목록: 존 서버 등록", rr != null && ZoneRegisterRes.TryRead(rr, out ZoneRegisterRes reg2) && reg2.Success == 1);

        using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
        TestClient c = (TestClient)svc.ConnectAsync().GetAwaiter().GetResult();
        GwServerListRes? before = Ask(c, out _);
        Program.Check("서버 목록: 로그인 전에는 NotLoggedIn", before != null && before.Value.Result == ServerListResult.NotLoggedIn && before.Value.Zones!.Length == 0);
        Login(c, 77);
        GwServerListRes? r = Ask(c, out byte[]? raw);
        Program.Check("서버 목록: 로그인 뒤에는 Gateway 포트와 연결된 존 서버를 돌려준다", r != null && r.Value.Result == ServerListResult.Ok && r.Value.ClientPort == (uint)gw.ClientEndPoint!.Port && r.Value.ZonePort == (uint)gw.ZoneEndPoint!.Port
            && r.Value.ClientIp == "127.0.0.1" && r.Value.ZoneIp == "127.0.0.1" && r.Value.Clients == 1 && r.Value.ZoneSessions == 1 && r.Value.Zones!.Length == 1);
        GwServerListEntry z = r!.Value.Zones![0];
        Program.Check("서버 목록: 존 항목은 번호, 이름, 정원과 Gateway 가 본 주소를 담는다", z.ZoneId == 42 && z.Name == "T-서버" && z.Capacity == 10 && z.Ip == "127.0.0.1" && z.Port != 0 && (int)z.Port != gw.ZoneEndPoint!.Port && z.Kind == (byte)ZoneKind.Field);

        // 뷰어가 서버가 보낸 실제 바이트를 같은 배치로 읽는다
        GameViewer.Core.Protocol.GwServerListRes v = GameViewer.Core.Protocol.GwServerListRes.Parse(raw!);
        Program.Check("서버 목록: 뷰어가 서버의 바이트를 같은 배치로 읽는다", v.Ok && v.ClientPort == r.Value.ClientPort && v.ZonePort == r.Value.ZonePort && v.Clients == 1 && v.ZoneSessions == 1 && v.Zones.Count == 1
            && v.Zones[0].ZoneId == 42 && v.Zones[0].Name == "T-서버" && v.Zones[0].Ip == "127.0.0.1" && v.Zones[0].Port == z.Port && v.ClientIp == "127.0.0.1" && v.Name == "Gateway" && v.ServerUnix > 1_700_000_000UL);
        Program.Check("서버 목록: 뷰어의 요청 바이트가 서버 요청과 같다", GameViewer.Core.Protocol.GwServerListReq.ToBytes().AsSpan().SequenceEqual(new byte[] { 4, 0, 28, 0 }));
        gw.Stop();

        // AdminCommands 가 꺼진 Gateway(기본)는 로그인한 연결에도 Disabled
        using GatewayServerMain closed = new GatewayServerMain();
        bool cs = closed.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0 });
        Program.Check("서버 목록: Gateway 시작(AdminCommands 꺼짐, 기본)", cs && !new GatewayOptions().AdminCommands);
        if (!cs) return;
        using ClientService svc2 = new ClientService(closed.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
        TestClient c2 = (TestClient)svc2.ConnectAsync().GetAwaiter().GetResult();
        Login(c2, 78);
        GwServerListRes? denied = Ask(c2, out _);
        Program.Check("서버 목록: AdminCommands 가 꺼져 있으면 Disabled 이고 아무것도 담지 않는다", denied != null && denied.Value.Result == ServerListResult.Disabled && denied.Value.ClientPort == 0 && denied.Value.Zones!.Length == 0);
        closed.Stop();
    }
}
