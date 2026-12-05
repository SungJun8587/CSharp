// 실제 소켓으로 Gateway(계정 인증 켬)에 붙어 가입 -> 로그인 -> 캐릭터 -> 캐릭터 로그인 흐름과 거부 경로를 시험한다. 존 서버는 필요 없다.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Core.Net;
using Game.GatewayServer;
using Game.Generated;
using Game.Persistence;
using Game.ZoneCommon;

namespace Game.AccountTests;

internal sealed class TestClient : PacketSession
{
    public TestClient() : base(1024) { }
    protected override int MaxRecvPacketSize => ProtocolConst.MaxClientPacketBytes;
    private readonly object _lock = new object();
    private readonly List<byte[]> _rx = new List<byte[]>();
    protected override void OnDisconnected(CloseReason reason) { }
    protected override void OnRecvPacket(ReadOnlySpan<byte> packet) { lock (_lock) _rx.Add(packet.ToArray()); }

    public void Tx<T>(T p) where T : struct, IPacket { byte[] b = new byte[T.PacketSize]; p.Write(b); Send(b); }

    public byte[]? Take(ushort type, int timeoutMs = 6000)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            lock (_lock)
                for (int i = 0; i < _rx.Count; ++i)
                    if (PacketIO.ReadType(_rx[i]) == type) { byte[] r = _rx[i]; _rx.RemoveAt(i); return r; }
            if (Environment.TickCount64 > end) return null;
            System.Threading.Thread.Sleep(5);
        }
    }

    public GwAuthRes Auth(ushort reqType, Func<byte[]> send)
    {
        byte[] b = send(); Send(b);
        byte[]? r = Take(AccountPacketType.AuthRes);
        return r != null && GwAuthRes.TryRead(r, out GwAuthRes v) ? v : new GwAuthRes { Result = (AccountResult)255 };
    }
}

internal static class GatewayTests
{
    private static byte[] Cred(ushort type, string name, string pw) { byte[] b = new byte[GwAccountCredentials.Size]; new GwAccountCredentials { Name = name, Password = pw }.Write(b, type); return b; }
    private static byte[] Tok(string t) { byte[] b = new byte[GwTokenLoginReq.Size]; new GwTokenLoginReq { Token = t }.Write(b); return b; }

    private static GwLoginRes? Login(TestClient c, ulong charId)
    {
        c.Tx(new GwLoginReq { CharId = charId });
        byte[]? r = c.Take((ushort)GatewayPacketType.GwLoginRes);
        return r != null && GwLoginRes.TryRead(r, out GwLoginRes v) ? v : null;
    }

    private static GwCharCreateRes? Create(TestClient c, string name, uint hero)
    {
        c.Tx(new GwCharCreateReq { Name = name, HeroId = hero });
        byte[]? r = c.Take(AccountPacketType.CharCreateRes);
        return r != null && GwCharCreateRes.TryRead(r, out GwCharCreateRes v) ? v : null;
    }

    private static GwCharListRes? List(TestClient c)
    {
        c.Tx(new GwCharListReq());
        byte[]? r = c.Take(AccountPacketType.CharListRes);
        return r != null && GwCharListRes.TryRead(r, out GwCharListRes v) ? v : null;
    }

    /// <summary>실행 파일 위치에서 위로 올라가며 GameData/Hero.json 이 있는 폴더를 찾는다(없으면 null).</summary>
    private static string? FindGameDataDir()
    {
        for (string? d = AppContext.BaseDirectory; d != null; d = System.IO.Path.GetDirectoryName(d))
        {
            string c = System.IO.Path.Combine(d, "GameData");
            if (System.IO.File.Exists(System.IO.Path.Combine(c, "Hero.json")))
                return c;
        }
        return null;
    }

    public static Task Run()
    {
        GatewayServerMain gw = new GatewayServerMain();
        bool started = gw.Start(new GatewayOptions
        {
            ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0,
            RequireAccountAuth = true, AuthSecret = "test-secret-0123456789abcdef", PasswordIterations = 1000, MaxCharactersPerAccount = 2, GameDataDir = "",
        });
        Program.Check("Gateway 시작(계정 인증 켬)", started);
        if (!started) return Task.CompletedTask;
        using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 8 });
        TestClient Connect() => (TestClient)svc.ConnectAsync().GetAwaiter().GetResult();

        TestClient a = Connect();
        Program.Check("인증 전 캐릭터 로그인은 NotLoggedIn", Login(a, 10_000_000_001UL)?.Reason == (byte)GatewayResult.NotLoggedIn);
        Program.Check("인증 전 캐릭터 목록/만들기는 NotAuthenticated", List(a)?.Result == AccountResult.NotAuthenticated && Create(a, "Nobody", 1)?.Result == AccountResult.NotAuthenticated);

        GwAuthRes reg = a.Auth(AccountPacketType.RegisterReq, () => Cred(AccountPacketType.RegisterReq, "alice_01", "password1"));
        Program.Check("가입 성공", reg.Result == AccountResult.Ok && reg.AccountId != 0);
        Program.Check("가입만으로는 로그인되지 않는다", List(a)?.Result == AccountResult.NotAuthenticated);
        Program.Check("가입 이름 중복", a.Auth(AccountPacketType.RegisterReq, () => Cred(AccountPacketType.RegisterReq, "ALICE_01", "password1")).Result == AccountResult.NameTaken);
        Program.Check("틀린 비밀번호", a.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "alice_01", "wrongpass")).Result == AccountResult.BadCredentials);
        GwAuthRes login = a.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "alice_01", "password1"));
        Program.Check("로그인 성공 + 토큰", login.Result == AccountResult.Ok && login.AccountId == reg.AccountId && login.Token.Length > 20 && login.ExpiresInSec > 0);
        Program.Check("이미 로그인한 연결에서 다른 계정 로그인은 거부", a.Auth(AccountPacketType.RegisterReq, () => Cred(AccountPacketType.RegisterReq, "bobby_1", "password1")).Result == AccountResult.AlreadyAuthenticated
            && a.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "bobby_1", "password1")).Result == AccountResult.AlreadyAuthenticated);

        Program.Check("캐릭터 만들기 성공", Create(a, "용사", 1) is { Result: AccountResult.Ok } c1 && c1.Char.CharId >= InMemoryAccountStore.FirstCharId && c1.Char.Name == "용사" && c1.Char.HeroId == 1);
        GwCharCreateRes? second = Create(a, "Archer", 2);
        Program.Check("두 번째 캐릭터까지, 세 번째는 한도", second?.Result == AccountResult.Ok && Create(a, "Mage", 3)?.Result == AccountResult.CharLimit);
        Program.Check("이름 중복 / 형식 오류", Create(a, "용사", 1)?.Result is AccountResult.CharNameTaken or AccountResult.CharLimit && Create(a, "a b", 1)?.Result == AccountResult.InvalidCharName);
        GwCharListRes? list = List(a);
        Program.Check("캐릭터 목록", list != null && list.Value.Result == AccountResult.Ok && list.Value.Chars!.Length == 2 && list.Value.Chars[0].Name == "용사" && list.Value.Chars[1].Name == "Archer" && list.Value.Chars[0].Level == 1);
        // 응답을 받자마자 다음 요청을 보내도 Busy 로 거절되지 않는다(응답 전에 처리 중 표시를 푼다)
        int busyCount = 0;
        for (int i = 0; i < 300; ++i)
            if (List(a)?.Result != AccountResult.Ok) ++busyCount;
        Program.Check("응답 직후 연달아 보내는 계정 요청(300회)이 Busy 로 거절되지 않는다", busyCount == 0);
        ulong mine = list!.Value.Chars![0].CharId, mine2 = list.Value.Chars[1].CharId;

        // 다른 계정(두 번째 연결)은 남의 캐릭터로 로그인할 수 없다
        TestClient b = Connect();
        Program.Check("다른 계정 가입", b.Auth(AccountPacketType.RegisterReq, () => Cred(AccountPacketType.RegisterReq, "bobby_1", "password1")).Result == AccountResult.Ok);
        b.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "bobby_1", "password1"));
        Program.Check("남의 캐릭터로 로그인 거부", Login(b, mine)?.Reason == (byte)GatewayResult.InvalidCharId);
        Program.Check("존재하지 않는 캐릭터/0 로그인 거부", Login(b, 10_000_099_999UL)?.Reason == (byte)GatewayResult.InvalidCharId && Login(b, 0)?.Reason == (byte)GatewayResult.InvalidCharId);

        Program.Check("자기 캐릭터로 로그인 성공", Login(a, mine) is { Success: 1 });
        Program.Check("이미 캐릭터로 로그인한 연결은 재로그인 불가", Login(a, mine2)?.Reason == (byte)GatewayResult.AlreadyLoggedIn);

        // 같은 계정의 다른 연결(토큰 재접속)에서 이미 접속 중인 캐릭터는 중복 로그인 불가
        TestClient a2 = Connect();
        Program.Check("토큰 재접속 성공", a2.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token)).Result == AccountResult.Ok);
        Program.Check("접속 중인 캐릭터의 중복 로그인 거부, 다른 캐릭터는 가능", Login(a2, mine)?.Reason == (byte)GatewayResult.AlreadyLoggedIn && Login(a2, mine2) is { Success: 1 });
        TestClient bad = Connect();
        Program.Check("변조된 토큰 거부", bad.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token + "x")).Result == AccountResult.InvalidToken);

        // 연결이 끊기면 캐릭터가 풀려 다시 로그인할 수 있다
        a.Disconnect(CloseReason.Local);
        System.Threading.Thread.Sleep(300);
        TestClient a3 = Connect();
        a3.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "alice_01", "password1"));
        Program.Check("끊긴 뒤 같은 캐릭터로 다시 로그인", Login(a3, mine) is { Success: 1 });

        // 요청 겹침: 한 연결에서 비밀번호 로그인을 연달아 보내면 처리 중 요청은 Busy 로 거절되지만 둘 다 응답은 온다
        TestClient d = Connect();
        byte[] req = Cred(AccountPacketType.LoginReq, "alice_01", "password1");
        d.Send(req); d.Send(req);
        int n = 0, ok = 0, busy = 0;
        for (int i = 0; i < 2; ++i)
        {
            byte[]? r = d.Take(AccountPacketType.AuthRes, 4000);
            if (r != null && GwAuthRes.TryRead(r, out GwAuthRes v)) { ++n; if (v.Result == AccountResult.Ok) ++ok; else if (v.Result == AccountResult.Busy) ++busy; }
        }
        Program.Check("연속 요청: 둘 다 응답이 오고 처리 중이었다면 Busy", n == 2 && ok >= 1 && ok + busy == 2);

        // 크기가 모자란 계정 패킷은 프로토콜 위반으로 연결을 끊는다
        TestClient e = Connect();
        byte[] shortPkt = new byte[8]; PacketIO.WriteHeader(shortPkt, shortPkt.Length, AccountPacketType.LoginReq);
        e.Send(shortPkt);
        System.Threading.Thread.Sleep(300);
        Program.Check("잘린 계정 패킷은 연결 종료", !e.IsConnected);

        // 로그인 요청 겹침: 한 연결에서 서로 다른 캐릭터로 로그인을 연달아 보내면 하나만 성공하고, 연결이 끊기면 두 캐릭터 모두 다시 로그인할 수 있다(_chars 누수 없음)
        a3.Disconnect(CloseReason.Local);
        a2.Disconnect(CloseReason.Local);
        System.Threading.Thread.Sleep(300);
        TestClient o = Connect();
        o.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token));
        o.Tx(new GwLoginReq { CharId = mine });
        o.Tx(new GwLoginReq { CharId = mine2 });
        int loginOk = 0, loginRes = 0;
        for (int i = 0; i < 2; ++i)
        {
            byte[]? r = o.Take((ushort)GatewayPacketType.GwLoginRes, 4000);
            if (r != null && GwLoginRes.TryRead(r, out GwLoginRes v)) { ++loginRes; if (v.Success == 1) ++loginOk; }
        }
        Program.Check("겹친 캐릭터 로그인: 응답은 둘 다 오고 성공은 하나뿐", loginRes == 2 && loginOk == 1);
        o.Disconnect(CloseReason.Local);
        System.Threading.Thread.Sleep(300);
        TestClient o2 = Connect();
        o2.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token));
        Program.Check("겹침 뒤 끊으면 두 캐릭터 모두 다시 로그인 가능(등록 누수 없음)", Login(o2, mine) is { Success: 1 });
        TestClient o3 = Connect();
        o3.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token));
        Program.Check("  (다른 캐릭터도)", Login(o3, mine2) is { Success: 1 });
        o2.Disconnect(CloseReason.Local);
        o3.Disconnect(CloseReason.Local);
        System.Threading.Thread.Sleep(300);

        // 로그인 도중 끊기: 로그인 요청 직후 연결을 끊는 일을 반복해도 캐릭터가 잠기지 않는다
        for (int i = 0; i < 30; ++i)
        {
            TestClient r1 = Connect();
            r1.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token));
            r1.Tx(new GwLoginReq { CharId = mine });
            r1.Disconnect(CloseReason.Local);
        }
        // 서버가 끊김을 처리하는 데는 시간이 걸린다(부하에 따라 다름). 누수라면 영원히 잠기므로 잠시 다시 시도해도 구별된다.
        GwLoginRes? afterRes = null;
        for (int i = 0; i < 20 && afterRes is not { Success: 1 }; ++i)
        {
            System.Threading.Thread.Sleep(250);
            TestClient after = Connect();
            after.Auth(AccountPacketType.TokenLoginReq, () => Tok(login.Token));
            afterRes = Login(after, mine);
            if (afterRes is not { Success: 1 }) after.Disconnect(CloseReason.Local);
        }
        Program.Check("로그인 도중 끊기를 반복해도 캐릭터가 잠기지 않는다", afterRes is { Success: 1 });

        gw.Stop();

        // 유휴 제한: 연결만 열고 아무것도 보내지 않으면 끊긴다
        GatewayServerMain idleGw = new GatewayServerMain();
        bool idleStarted = idleGw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientIdleTimeoutMs = 600 });
        Program.Check("Gateway 시작(유휴 제한 600ms)", idleStarted);
        if (idleStarted)
        {
            using ClientService svc3 = new ClientService(idleGw.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
            TestClient idle = (TestClient)svc3.ConnectAsync().GetAwaiter().GetResult();
            long until = Environment.TickCount64 + 6000;
            while (idle.IsConnected && Environment.TickCount64 < until) System.Threading.Thread.Sleep(50);
            Program.Check("아무것도 보내지 않는 연결은 유휴 제한으로 끊긴다", !idle.IsConnected);
            idleGw.Stop();
        }

        // 영웅 ID 검사: GameData/Hero.json(존 서버와 같은 로더)에 없는 영웅으로는 캐릭터를 만들 수 없다
        string? heroDir = FindGameDataDir();
        if (heroDir != null)
        {
            GatewayServerMain hg = new GatewayServerMain();
            bool hs = hg.Start(new GatewayOptions
            {
                ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0,
                RequireAccountAuth = true, AuthSecret = "test-secret-0123456789abcdef", PasswordIterations = 1000, GameDataDir = heroDir,
            });
            Program.Check("Gateway 시작(GameData 영웅 목록)", hs);
            if (hs)
            {
                using ClientService svc4 = new ClientService(hg.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
                TestClient h = (TestClient)svc4.ConnectAsync().GetAwaiter().GetResult();
                h.Auth(AccountPacketType.RegisterReq, () => Cred(AccountPacketType.RegisterReq, "hero_t1", "password1"));
                h.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "hero_t1", "password1"));
                Program.Check("GameData 에 없는 영웅으로는 캐릭터를 만들 수 없다", Create(h, "NoSuch", 999)?.Result == AccountResult.InvalidHero);
                Program.Check("GameData 에 있는 영웅(1)은 만들 수 있다", Create(h, "RealOne", 1)?.Result == AccountResult.Ok);
                hg.Stop();
            }
        }

        // 인증을 끈 Gateway: 계정 패킷은 Disabled, 옛 방식(charId 만) 로그인은 그대로 된다
        GatewayServerMain legacy = new GatewayServerMain();
        bool ls = legacy.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0 });
        Program.Check("Gateway 시작(계정 인증 끔)", ls);
        if (ls)
        {
            using ClientService svc2 = new ClientService(legacy.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 4 });
            TestClient l = (TestClient)svc2.ConnectAsync().GetAwaiter().GetResult();
            Program.Check("인증 끔: 계정 요청은 Disabled", l.Auth(AccountPacketType.LoginReq, () => Cred(AccountPacketType.LoginReq, "alice_01", "password1")).Result == AccountResult.Disabled);
            Program.Check("인증 끔: charId 만으로 로그인(옛 방식)", Login(l, 77) is { Success: 1 });
            legacy.Stop();
        }

        // 비밀이 없거나 짧으면 시작하지 않는다
        GatewayServerMain weak = new GatewayServerMain();
        Program.Check("인증을 켰는데 AuthSecret 이 짧으면 시작 거부", !weak.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, RequireAccountAuth = true, AuthSecret = "short" }));
        return Task.CompletedTask;
    }
}
