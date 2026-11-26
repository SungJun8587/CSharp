// 존 서버 등록 인증: Gateway(ZoneAuthSecret)가 챌린지-응답을 통과한 연결만 등록을 받는지, 실제 ZoneServerMain 이 같은/다른 비밀로 붙을 때를 시험한다.
using System;
using System.Threading;
using Core.Net;
using Game.GatewayServer;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class ZoneAuthTests
{
    private const string Secret = "zone-secret-0123456789abcdef";

    private static byte[] RegisterReq(uint zoneId)
    {
        byte[] b = new byte[ZoneRegisterReq.Size];
        new ZoneRegisterReq { ProtocolVersion = ProtocolConst.ZoneProtocolVersion, ZoneId = zoneId, Kind = (byte)ZoneKind.Field, Capacity = 10, ServerName = "T" }.Write(b);
        return b;
    }

    private static bool WaitClosed(TestClient c, int ms = 3000)
    {
        long end = Environment.TickCount64 + ms;
        while (c.IsConnected && Environment.TickCount64 < end) Thread.Sleep(20);
        return !c.IsConnected;
    }

    private static byte[]? ReadChallenge(TestClient c) => c.Take(ZoneAuthPacketType.Challenge, 3000);

    public static void Run()
    {
        // 짧은 비밀은 시작 거부
        using (GatewayServerMain weak = new GatewayServerMain())
            Program.Check("존 인증: 짧은 ZoneAuthSecret 이면 Gateway 시작 거부", !weak.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ZoneAuthSecret = "short" }));

        using GatewayServerMain gw = new GatewayServerMain();
        bool ok = gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ZoneAuthSecret = Secret });
        Program.Check("존 인증: Gateway 시작(ZoneAuthSecret)", ok);
        if (!ok) return;

        byte[] key = ZoneAuth.KeyFrom(Secret)!;
        using ClientService svc = new ClientService(gw.ZoneEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 8 });
        TestClient Connect() => (TestClient)svc.ConnectAsync().GetAwaiter().GetResult();

        // 인증 없이 등록 요청 -> 끊김
        TestClient a = Connect();
        Program.Check("존 인증: 연결하면 챌린지가 온다", ReadChallenge(a) is { Length: ZoneAuth.ChallengeSize });
        a.Send(RegisterReq(41));
        Program.Check("존 인증: 인증 없이 등록 요청하면 연결 종료", WaitClosed(a));

        // 틀린 응답 -> 끊김
        TestClient b = Connect();
        byte[]? chB = ReadChallenge(b);
        b.Send(ZoneAuth.BuildAuth(new byte[ZoneAuth.MacBytes]));
        Program.Check("존 인증: 틀린 응답이면 연결 종료", chB != null && WaitClosed(b));

        // 맞는 응답 -> 등록 성공
        TestClient c = Connect();
        byte[]? chC = ReadChallenge(c);
        bool answered = false;
        if (chC != null && ZoneAuth.TryReadChallenge(chC, out ReadOnlySpan<byte> nonceC))
        {
            c.Send(ZoneAuth.BuildAuth(ZoneAuth.ComputeMac(key, nonceC)));
            c.Send(RegisterReq(42));
            answered = true;
        }
        byte[]? res = c.Take((ushort)ZoneServerPacketType.ZoneRegisterRes, 3000);
        Program.Check("존 인증: 맞는 응답 뒤 등록 성공", answered && res != null && ZoneRegisterRes.TryRead(res, out ZoneRegisterRes rr) && rr.Success == 1);

        // 재사용: 다른 연결(다른 챌린지)에 이전 응답을 보내면 거부
        TestClient d = Connect();
        byte[]? chD = ReadChallenge(d);
        byte[] oldMac = chC != null && ZoneAuth.TryReadChallenge(chC, out ReadOnlySpan<byte> n2) ? ZoneAuth.ComputeMac(key, n2) : new byte[ZoneAuth.MacBytes];
        d.Send(ZoneAuth.BuildAuth(oldMac));
        Program.Check("존 인증: 다른 연결의 응답을 재사용하면 거부", chD != null && WaitClosed(d));

        // 실제 ZoneServerMain: 같은 비밀이면 등록되고, 다른 비밀이면 등록되지 않는다
        ushort port = (ushort)gw.ZoneEndPoint!.Port;
        using (ZoneServerMain good = new ZoneServerMain())
        {
            bool started = good.Start(new ZoneServerOptions { ZoneId = 51, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", AuthSecret = Secret, MetricsIntervalMs = 0 });
            long end = Environment.TickCount64 + 6000;
            while (started && !good.IsRegistered && Environment.TickCount64 < end) Thread.Sleep(20);
            Program.Check("존 인증: 같은 비밀의 존 서버는 등록된다", started && good.IsRegistered);
        }
        using (ZoneServerMain bad = new ZoneServerMain())
        {
            bool started = bad.Start(new ZoneServerOptions { ZoneId = 52, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", AuthSecret = "other-secret-0123456789abcdef", MetricsIntervalMs = 0 });
            Thread.Sleep(2500);
            Program.Check("존 인증: 다른 비밀의 존 서버는 등록되지 않는다", started && !bad.IsRegistered);
        }
        using (ZoneServerMain none = new ZoneServerMain())
        {
            bool started = none.Start(new ZoneServerOptions { ZoneId = 53, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", MetricsIntervalMs = 0 });
            Thread.Sleep(2000);
            Program.Check("존 인증: 비밀이 없는 존 서버는 등록되지 않는다", started && !none.IsRegistered);
        }
        gw.Stop();

        // 인증을 끈 Gateway는 옛 방식 그대로(챌린지 없이 등록)
        using GatewayServerMain legacy = new GatewayServerMain();
        bool ls = legacy.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0 });
        if (ls)
        {
            using ClientService svc2 = new ClientService(legacy.ZoneEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
            TestClient l = (TestClient)svc2.ConnectAsync().GetAwaiter().GetResult();
            l.Send(RegisterReq(61));
            byte[]? lr = l.Take((ushort)ZoneServerPacketType.ZoneRegisterRes, 3000);
            Program.Check("존 인증 끔: 챌린지 없이 등록된다", lr != null && ZoneRegisterRes.TryRead(lr, out ZoneRegisterRes lrr) && lrr.Success == 1);
            legacy.Stop();
        }
    }
}
