using System;
using System.Diagnostics;
using System.Threading;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    /// <summary>계정 로그인 -> 캐릭터 선택 흐름: 패킷 레이아웃, 입력 검사, 가짜 Gateway 와의 왕복, 토큰 재접속.</summary>
    public static class AccountFlowTests
    {
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static long Now { get { return Clock.ElapsedMilliseconds + 200000; } }

        static ViewerConfig Cfg(int port)
        {
            ViewerConfig c = new ViewerConfig();
            c.Port = port; c.UseAccount = true; c.ZoneId = 1; c.HeroId = 1; c.CharId = 1; c.DataDir = Program.Dir("GameData");
            c.ConnectTimeoutMs = 1500;
            return c;
        }

        static ViewerSession NewSession(ViewerConfig c) { return new ViewerSession(c, GameData.Load(c.DataDir, c.ZoneId)); }

        static bool Pump(ViewerSession s, Func<bool> cond, int ms)
        {
            long end = Now + ms;
            while (Now < end) { s.Update(Now); if (cond()) return true; Thread.Sleep(5); }
            return false;
        }

        static Frame? Expect(FakeGateway gw, ViewerSession s, ushort type, int ms)
        {
            long end = Now + ms;
            while (Now < end) { s.Update(Now); Frame? f = gw.Wait(type, null, 10); if (f.HasValue) return f; }
            return null;
        }

        static string Str(byte[] d, int at, int max)
        {
            int n = 0; while (n < max && d[at + n] != 0) ++n;
            return System.Text.Encoding.UTF8.GetString(d, at, n);
        }

        static byte[] Auth(AccountResult r, string token) { return new GwAuthRes { Result = r, AccountId = r == AccountResult.Ok ? 42UL : 0UL, ExpiresInSec = 43200, Token = token }.ToBytes(); }
        static byte[] List(params CharEntry[] cs) { GwCharListRes l = new GwCharListRes(); l.Chars.AddRange(cs); return l.ToBytes(); }
        static CharEntry Ch(ulong id, uint hero, uint lv, string name) { return new CharEntry { CharId = id, HeroId = hero, Level = lv, Name = name }; }

        // ------------------------------------------------------------------ 패킷

        public static void Packets()
        {
            // 요청: 서버의 AccountPackets.cs 와 같은 크기/자리
            byte[] reg = AccountBuild.Register("alice01", "pw-12345678");
            T.Eq(4 + 32 + 80, reg.Length, "register size"); T.Eq((ushort)20, BitConverter.ToUInt16(reg, 2), "register type");
            T.Eq("alice01", Str(reg, 4, 32), "register name"); T.Eq("pw-12345678", Str(reg, 36, 80), "register password");
            T.Eq((ushort)21, BitConverter.ToUInt16(AccountBuild.Login("a", "b"), 2), "login type");
            byte[] tok = AccountBuild.TokenLogin(new string('x', 150));
            T.Eq(204, tok.Length, "token size"); T.Eq((ushort)22, BitConverter.ToUInt16(tok, 2), "token type");
            byte[] cl = AccountBuild.CharList(); T.Eq(4, cl.Length, "char list req size"); T.Eq((ushort)24, BitConverter.ToUInt16(cl, 2), "char list type");
            byte[] cc = AccountBuild.CharCreate(3, "한글이름");
            T.Eq(40, cc.Length, "create size"); T.Eq(3u, BitConverter.ToUInt32(cc, 4), "create hero"); T.Eq("한글이름", Str(cc, 8, 32), "create name utf8");

            // 응답: 쓰고 다시 읽으면 같고, 필드가 서버가 읽는 위치에 있다
            byte[] ar = Auth(AccountResult.Ok, "TOKEN.value");
            T.Eq(220, ar.Length, "auth res size"); T.Eq((byte)0, ar[4], "auth result @4");
            T.Eq(42UL, BitConverter.ToUInt64(ar, 8), "auth account @8"); T.Eq(43200u, BitConverter.ToUInt32(ar, 16), "auth expires @16"); T.Eq("TOKEN.value", Str(ar, 20, 200), "auth token @20");
            GwAuthRes back = GwAuthRes.Parse(ar);
            T.Check(back.Result == AccountResult.Ok && back.AccountId == 42 && back.Token == "TOKEN.value" && back.ExpiresInSec == 43200, "auth round trip");

            byte[] lr = List(Ch(10000000001UL, 2, 7, "용사"), Ch(10000000002UL, 4, 1, "Bow"));
            T.Eq(8 + 8 * 48, lr.Length, "list res size"); T.Eq((byte)2, lr[5], "list count @5");
            T.Eq(10000000001UL, BitConverter.ToUInt64(lr, 8), "entry charId @8"); T.Eq(2u, BitConverter.ToUInt32(lr, 16), "entry hero"); T.Eq(7u, BitConverter.ToUInt32(lr, 20), "entry level"); T.Eq("용사", Str(lr, 24, 32), "entry name");
            GwCharListRes lb = GwCharListRes.Parse(lr);
            T.Eq(2, lb.Chars.Count, "list count"); T.Eq("Bow", lb.Chars[1].Name, "list 2nd name"); T.Eq(4u, lb.Chars[1].HeroId, "list 2nd hero");

            byte[] cr = new GwCharCreateRes { Result = AccountResult.Ok, Char = Ch(10000000003UL, 3, 1, "신규") }.ToBytes();
            T.Eq(8 + 48, cr.Length, "create res size");
            GwCharCreateRes crb = GwCharCreateRes.Parse(cr);
            T.Check(crb.Result == AccountResult.Ok && crb.Char.CharId == 10000000003UL && crb.Char.Name == "신규", "create res round trip");

            // 개수가 한도를 넘는 목록은 프로토콜 위반
            byte[] bad = (byte[])lr.Clone(); bad[5] = 9;
            bool threw = false; try { GwCharListRes.Parse(bad); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "list count over limit rejected");

            T.Check(AccountPacketType.IsAccount(20) && AccountPacketType.IsAccount(27) && !AccountPacketType.IsAccount(2) && !AccountPacketType.IsAccount(28), "account type range");
        }

        public static void Checks()
        {
            T.Check(AccountText.CheckCredentials("", "x", false) != null, "empty name");
            T.Check(AccountText.CheckCredentials("abcd", "", false) != null, "empty password");
            T.Check(AccountText.CheckCredentials("a", "x", false) == null, "login is left to the server");
            T.Check(AccountText.CheckCredentials("ab", "12345678", true) != null, "register: short name");
            T.Check(AccountText.CheckCredentials("ab cd", "12345678", true) != null, "register: space in name");
            T.Check(AccountText.CheckCredentials("한글이름1", "12345678", true) != null, "register: non-ascii name");
            T.Check(AccountText.CheckCredentials("alice_01", "1234567", true) != null, "register: short password");
            T.Check(AccountText.CheckCredentials("alice_01", "12345678", true) == null, "register: ok");
            T.Check(AccountText.CheckCharName("김") != null && AccountText.CheckCharName("가나다라마바사아자차카타파") != null, "char name length");
            T.Check(AccountText.CheckCharName("용사01") == null && AccountText.CheckCharName("a b") != null && AccountText.CheckCharName("a!") != null, "char name chars");
            for (int i = 0; i <= 16; ++i) T.Check(AccountText.Describe((AccountResult)i).Length > 0 && !AccountText.Describe((AccountResult)i).StartsWith("알 수"), "text for result " + i);

            string err; bool exit;
            ViewerConfig c = ViewerConfig.FromArgs(new string[] { "--user", "alice01", "--password", "secret123" }, out err, out exit);
            T.Check(c != null && c.UseAccount && c.AccountName == "alice01" && c.AccountPassword == "secret123", "cli --user/--password");
            c = ViewerConfig.FromArgs(new string[] { "--account" }, out err, out exit);
            T.Check(c != null && c.UseAccount && c.AccountName.Length == 0, "cli --account");
            c = ViewerConfig.FromArgs(new string[] { }, out err, out exit);
            T.Check(c != null && !c.UseAccount, "account login is off by default");
            T.Check(!new ViewerConfig { AccountPassword = "pw-secret" }.ToJson().Contains("pw-secret"), "password is never written to the config file");
        }

        // ------------------------------------------------------------------ 흐름

        /// <summary>로그인 화면 -> 가입 -> 로그인 -> 목록 -> 만들기 -> 선택 -> 입장.</summary>
        public static void Flow()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = NewSession(Cfg(gw.Port));
                s.Start(Now);
                T.Check(gw.WaitConnected(2000), "connected");
                T.Check(Pump(s, delegate { return s.State == SessionState.Authenticating; }, 2000), "waits at the login screen");
                T.Check(!s.AccountBusy && s.AccountUi, "login screen is idle");
                T.Eq(0, gw.Count(AccountPacketType.LoginReq) + gw.Count((ushort)GatewayPacketType.GwLoginReq), "nothing is sent before the user acts");

                // 입력 검사에 걸리면 보내지 않는다
                T.Check(!s.Authenticate("ab", "short", true, Now) && s.AccountMessageIsError && s.AccountMessage != null, "bad register input is stopped locally");
                T.Eq(0, gw.Count(AccountPacketType.RegisterReq), "nothing sent for bad input");

                // 가입 -> 성공 응답이 오면 이어서 로그인을 보낸다
                T.Check(s.Authenticate("alice01", "pw-12345678", true, Now), "register sent");
                T.Check(s.AccountBusy, "busy while waiting");
                T.Check(!s.Authenticate("alice01", "pw-12345678", false, Now), "second request is refused while busy");
                Frame? reg = Expect(gw, s, AccountPacketType.RegisterReq, 2000);
                T.Check(reg.HasValue, "server got register");
                gw.Send(Auth(AccountResult.NameTaken, ""));
                T.Check(Pump(s, delegate { return !s.AccountBusy; }, 2000), "name taken answered");
                T.Check(s.State == SessionState.Authenticating && s.AccountMessageIsError && s.AccountMessage.Contains("계정 이름"), "taken name is shown, stays on the login screen");

                T.Check(s.Authenticate("alice02", "pw-12345678", true, Now), "register again");
                Expect(gw, s, AccountPacketType.RegisterReq, 2000);
                gw.Send(Auth(AccountResult.Ok, ""));
                Frame? login = Expect(gw, s, AccountPacketType.LoginReq, 2000);
                T.Check(login.HasValue, "login follows a successful register");
                if (login.HasValue) { T.Eq("alice02", Str(login.Value.Data, 4, 32), "login name"); T.Eq("pw-12345678", Str(login.Value.Data, 36, 80), "login password"); }

                gw.Send(Auth(AccountResult.BadCredentials, ""));
                Pump(s, delegate { return !s.AccountBusy; }, 2000);
                T.Check(s.State == SessionState.Authenticating && s.AccountMessage.Contains("맞지 않"), "wrong credentials: message, still on the login screen");

                T.Check(s.Authenticate("alice02", "pw-12345678", false, Now), "retry login");
                Expect(gw, s, AccountPacketType.LoginReq, 2000);
                gw.Send(Auth(AccountResult.Ok, "TOK-1"));
                T.Check(Expect(gw, s, AccountPacketType.CharListReq, 2000).HasValue, "char list requested after login");
                T.Check(s.State == SessionState.CharSelect && s.AccountBusy, "char select, loading the list");
                gw.Send(List(Ch(10000000001UL, 2, 7, "용사")));
                T.Check(Pump(s, delegate { return s.CharsLoaded; }, 2000), "list arrives");
                T.Eq(1, s.Chars.Count, "one character"); T.Eq("용사", s.Chars[0].Name, "character name");
                T.Check(!s.AccountBusy && s.AccountMessage == null, "list loaded, no message");

                // 캐릭터 만들기
                T.Check(!s.CreateChar(3, "a", Now), "short char name stopped locally");
                T.Check(s.CreateChar(3, "신규", Now), "create sent");
                Frame? cc = Expect(gw, s, AccountPacketType.CharCreateReq, 2000);
                T.Check(cc.HasValue, "server got create");
                if (cc.HasValue) { T.Eq(3u, BitConverter.ToUInt32(cc.Value.Data, 4), "create hero"); T.Eq("신규", Str(cc.Value.Data, 8, 32), "create name"); }
                gw.Send(new GwCharCreateRes { Result = AccountResult.CharNameTaken }.ToBytes());
                Pump(s, delegate { return !s.AccountBusy; }, 2000);
                T.Check(s.Chars.Count == 1 && s.AccountMessageIsError, "rejected create adds nothing");
                T.Check(s.CreateChar(3, "신규", Now), "create again");
                Expect(gw, s, AccountPacketType.CharCreateReq, 2000);
                gw.Send(new GwCharCreateRes { Result = AccountResult.Ok, Char = Ch(10000000002UL, 3, 1, "신규") }.ToBytes());
                Pump(s, delegate { return s.Chars.Count == 2; }, 2000);
                T.Check(s.Chars.Count == 2 && s.TakeNewChar() == 10000000002UL && s.TakeNewChar() == 0, "created character is listed and reported once");

                // 선택 -> GwLoginReq(charId) -> 입장은 그 캐릭터의 영웅으로
                T.Check(s.SelectChar(s.Chars[1], Now), "select");
                Frame? gl = Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                T.Check(gl.HasValue, "game login sent");
                if (gl.HasValue) T.Eq(10000000002UL, new PacketReader(gl.Value.Data, 4).U64(), "login uses the chosen character");
                T.Eq(10000000002UL, s.Config.CharId, "config follows the choice"); T.Eq(3u, s.Config.HeroId, "hero follows the character");
                gw.Send(Pk.LoginRes(true, GatewayResult.Ok, 55));
                Frame? enter = Expect(gw, s, (ushort)GatewayPacketType.GwEnterZoneReq, 2000);
                T.Check(enter.HasValue, "enter sent");
                gw.Send(Pk.EnterRes(true, GatewayResult.Ok, 1, 20, 20));
                gw.Send(Pk.Spawn(10000000002UL, EntityType.Player, 20, 20, 20, 20, 6, false, 150, 150, false, 3));
                T.Check(Pump(s, delegate { return s.State == SessionState.InZone && s.World.Self != null; }, 3000), "in zone with the chosen character as self");
                T.Check(!s.AccountUi, "no account screen in the zone");
            }
        }

        /// <summary>로그인 거부(같은 캐릭터가 접속 중)는 목록으로 돌아간다. 기존 방식(UseAccount 끔)은 그대로 CharId 로 로그인한다.</summary>
        public static void LoginRejectedAndLegacy()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = NewSession(Cfg(gw.Port));
                s.Start(Now);
                Pump(s, delegate { return s.State == SessionState.Authenticating; }, 2000);
                s.Authenticate("alice01", "pw-12345678", false, Now);
                Expect(gw, s, AccountPacketType.LoginReq, 2000);
                gw.Send(Auth(AccountResult.Ok, "TOK"));
                Expect(gw, s, AccountPacketType.CharListReq, 2000);
                gw.Send(List(Ch(10000000001UL, 2, 7, "용사")));
                Pump(s, delegate { return s.CharsLoaded; }, 2000);
                s.SelectChar(s.Chars[0], Now);
                Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                gw.Send(Pk.LoginRes(false, GatewayResult.AlreadyLoggedIn, 0));
                T.Check(Pump(s, delegate { return s.State == SessionState.CharSelect && s.AccountMessage != null; }, 2000), "back to the list after a rejected login");
                T.Check(s.AccountMessageIsError && s.AccountMessage.Contains("이미 접속"), "reason is shown");
                T.Check(s.Chars.Count == 1 && !s.AccountBusy, "list kept, input is open again");
                T.Check(s.SelectChar(s.Chars[0], Now), "can choose again");
            }
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerConfig c = Cfg(gw.Port); c.UseAccount = false; c.CharId = 777;
                ViewerSession s = NewSession(c);
                s.Start(Now);
                Frame? gl = Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                T.Check(gl.HasValue && new PacketReader(gl.Value.Data, 4).U64() == 777UL, "legacy: logs in with CharId, no account packets");
                T.Check(!s.AccountUi && gw.Count(AccountPacketType.LoginReq) == 0, "legacy: no account screen");
                gw.Send(Pk.LoginRes(false, GatewayResult.NotLoggedIn, 0));
                Pump(s, delegate { return s.State == SessionState.Failed; }, 2000);
                T.Check(s.State == SessionState.Failed && s.StatusText.Contains("--account"), "legacy: tells the user to run with --account");
            }
        }

        /// <summary>명령행 계정은 화면 없이 로그인하고, 끊긴 뒤에는 토큰으로 다시 인증해 고른 캐릭터로 바로 들어간다. 토큰이 만료되면 로그인 화면으로 돌아간다.</summary>
        public static void TokenReconnect()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerConfig c = Cfg(gw.Port); c.AccountName = "alice01"; c.AccountPassword = "pw-12345678";
                ViewerSession s = NewSession(c);
                s.AutoReconnect = false;
                s.Start(Now);
                Frame? login = Expect(gw, s, AccountPacketType.LoginReq, 2000);
                T.Check(login.HasValue && Str(login.Value.Data, 4, 32) == "alice01", "command line account logs in without the screen");
                gw.Send(Auth(AccountResult.Ok, "TOK-A"));
                Expect(gw, s, AccountPacketType.CharListReq, 2000);
                gw.Send(List(Ch(10000000001UL, 2, 7, "용사")));
                Pump(s, delegate { return s.CharsLoaded; }, 2000);
                s.SelectChar(s.Chars[0], Now);
                Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                gw.Send(Pk.LoginRes(true, GatewayResult.Ok, 55));
                Expect(gw, s, (ushort)GatewayPacketType.GwEnterZoneReq, 2000);
                gw.Send(Pk.EnterRes(true, GatewayResult.Ok, 1, 20, 20));
                gw.Send(Pk.Spawn(10000000001UL, EntityType.Player, 20, 20, 20, 20, 6, false, 150, 150, false, 2));
                T.Check(Pump(s, delegate { return s.State == SessionState.InZone; }, 3000), "in zone");

                // 끊김 -> 재접속: 로그인 화면 없이 토큰으로 인증하고 같은 캐릭터로 로그인
                gw.CloseClient();
                T.Check(Pump(s, delegate { return s.State == SessionState.Disconnected; }, 3000), "disconnect noticed");
                s.ReconnectNow(Now);
                T.Check(gw.WaitConnections(2, 3000), "second connection");
                Frame? tl = Expect(gw, s, AccountPacketType.TokenLoginReq, 2000);
                T.Check(tl.HasValue && Str(tl.Value.Data, 4, 200) == "TOK-A", "reconnect authenticates with the token");
                T.Eq(0, gw.Count(AccountPacketType.LoginReq), "password is not sent again");
                gw.Send(Auth(AccountResult.Ok, ""));                 // 토큰 로그인 응답에는 토큰이 없다: 기존 토큰을 계속 쓴다
                Frame? gl = Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                T.Check(gl.HasValue && new PacketReader(gl.Value.Data, 4).U64() == 10000000001UL, "reconnect logs in the same character without the list");
                T.Eq(0, gw.Count(AccountPacketType.CharListReq), "no list on reconnect");
                gw.Send(Pk.LoginRes(true, GatewayResult.Ok, 56));
                Expect(gw, s, (ushort)GatewayPacketType.GwEnterZoneReq, 2000);
                gw.Send(Pk.EnterRes(true, GatewayResult.Ok, 1, 20, 20));
                gw.Send(Pk.Spawn(10000000001UL, EntityType.Player, 20, 20, 20, 20, 6, false, 150, 150, false, 2));
                T.Check(Pump(s, delegate { return s.State == SessionState.InZone; }, 3000), "back in zone");

                // 캐릭터 바꾸기: 새 연결 -> 토큰 인증 -> 목록(자동 입장 없음)
                s.ReturnToCharSelect(Now);
                T.Check(gw.WaitConnections(3, 3000), "third connection");
                Frame? tl2 = Expect(gw, s, AccountPacketType.TokenLoginReq, 2000);
                T.Check(tl2.HasValue && Str(tl2.Value.Data, 4, 200) == "TOK-A", "keeps using the token when the reply carries none");
                gw.Send(Auth(AccountResult.Ok, ""));
                T.Check(Expect(gw, s, AccountPacketType.CharListReq, 2000).HasValue, "back to the list instead of entering");
                gw.Send(List(Ch(10000000001UL, 2, 8, "용사")));
                Pump(s, delegate { return s.CharsLoaded; }, 2000);
                T.Check(s.State == SessionState.CharSelect && s.Chars[0].Level == 8, "character select again");

                // 토큰 만료: 로그인 화면으로
                gw.CloseClient();
                Pump(s, delegate { return s.State == SessionState.Disconnected; }, 3000);
                s.ReconnectNow(Now);
                gw.WaitConnections(4, 3000);
                Expect(gw, s, AccountPacketType.TokenLoginReq, 2000);
                gw.Send(Auth(AccountResult.TokenExpired, ""));
                T.Check(Pump(s, delegate { return s.State == SessionState.Authenticating && !s.AccountBusy && s.AccountMessage != null; }, 2000), "expired token returns to the login screen");
                T.Check(!s.HasToken, "expired token is dropped");
            }
        }

        /// <summary>존을 바꾸려고 세션을 새로 만들어도(AdoptLogin) 로그인 화면 없이 토큰으로 인증하고 고른 캐릭터로 들어간다.</summary>
        public static void AdoptLoginAcrossSessions()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerConfig c = Cfg(gw.Port);
                ViewerSession a = NewSession(c);
                a.AutoReconnect = false;
                a.Start(Now);
                Pump(a, delegate { return a.State == SessionState.Authenticating; }, 2000);
                a.Authenticate("alice01", "pw-12345678", false, Now);
                Expect(gw, a, AccountPacketType.LoginReq, 2000);
                gw.Send(Auth(AccountResult.Ok, "TOK-Z"));
                Expect(gw, a, AccountPacketType.CharListReq, 2000);
                gw.Send(List(Ch(10000000001UL, 4, 3, "Bow")));
                Pump(a, delegate { return a.CharsLoaded; }, 2000);
                a.SelectChar(a.Chars[0], Now);
                Expect(gw, a, (ushort)GatewayPacketType.GwLoginReq, 2000);
                a.Dispose();

                ViewerSession b = NewSession(c);            // 같은 설정(고른 캐릭터/영웅이 들어 있다)
                b.AdoptLogin(a);
                b.AutoReconnect = false;
                b.Start(Now);
                T.Check(gw.WaitConnections(2, 3000), "new session connects");
                Frame? tl = Expect(gw, b, AccountPacketType.TokenLoginReq, 2000);
                T.Check(tl.HasValue && Str(tl.Value.Data, 4, 200) == "TOK-Z", "adopted token is used");
                T.Eq(0, gw.Count(AccountPacketType.LoginReq), "no password login");
                gw.Send(Auth(AccountResult.Ok, ""));
                Frame? gl = Expect(gw, b, (ushort)GatewayPacketType.GwLoginReq, 2000);
                T.Check(gl.HasValue && new PacketReader(gl.Value.Data, 4).U64() == 10000000001UL, "adopted character is logged in directly");
                T.Eq(4u, b.Config.HeroId, "hero stays with the character");
                b.Dispose();
            }
        }

        /// <summary>자동 로그인 저장 값: 파일 왕복(큰 캐릭터 번호/따옴표), 깨진 파일, 서버/만료 판정, 지우기.</summary>
        public static void SavedLoginStore()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gv-login-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                T.Check(SavedLogin.Load(path) == null, "saved login: no file means none");
                SavedLogin a = new SavedLogin { Server = SavedLogin.ServerKey(" Example.COM ", 7000), Token = "tok\"en\\x", CharId = 10000000001UL, ExpiresAtUnix = 2000000000L };
                T.Check(a.Save(path), "saved login: saves");
                SavedLogin b = SavedLogin.Load(path);
                T.Check(b != null && b.Token == a.Token && b.CharId == 10000000001UL && b.ExpiresAtUnix == 2000000000L && b.Server == "example.com:7000", "saved login: round trip keeps the character id and token exactly");
                T.Check(b.UsableFor("example.com:7000", 1999999999L), "saved login: usable before expiry on the same server");
                T.Check(!b.UsableFor("example.com:7000", 2000000000L), "saved login: not usable at expiry");
                T.Check(!b.UsableFor("other.com:7000", 1L), "saved login: never sent to another server");
                T.Check(new SavedLogin { Server = "s", Token = "t" }.UsableFor("s", long.MaxValue), "saved login: unknown expiry is left to the server");
                T.Check(!new SavedLogin { Server = "s", Token = "" }.UsableFor("s", 1L), "saved login: empty token is unusable");
                System.IO.File.WriteAllText(path, "{ not json");
                T.Check(SavedLogin.Load(path) == null, "saved login: broken file means none");
                System.IO.File.WriteAllText(path, "{\"Server\":\"s\",\"Token\":\"\"}");
                T.Check(SavedLogin.Load(path) == null, "saved login: file without a token means none");
                T.Check(SavedLogin.FromJson("{\"Server\":\"s\",\"Token\":\"t\",\"ExpiresAtUnix\":\"bad\"}") == null, "saved login: malformed expiry rejected");
                System.IO.File.WriteAllText(path, new string('x', 16385));
                T.Check(SavedLogin.Load(path) == null, "saved login: oversized file rejected");
                T.Check(a.Save(path), "saved login: replaces existing file");
                SavedLogin.Delete(path);
                T.Check(!System.IO.File.Exists(path), "saved login: delete removes the file");
                SavedLogin.Delete(path);
            }
            finally { try { System.IO.File.Delete(path); } catch (Exception) { } }
        }

        /// <summary>저장된 로그인으로 시작: 로그인 화면 없이 토큰 인증 -> 마지막 캐릭터로 바로 입장. 그 캐릭터가 거절되면 목록을 받아 와서 고르게 한다.</summary>
        public static void SeededLogin()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerConfig c = Cfg(gw.Port);
                ViewerSession s = NewSession(c);
                s.AutoReconnect = false;
                System.Collections.Generic.List<ulong> chosen = new System.Collections.Generic.List<ulong>();
                int issued = 0;
                s.CharChosen = delegate (ulong id) { chosen.Add(id); };
                s.TokenIssued = delegate (string t, uint sec) { ++issued; };
                s.SeedLogin("TOK-S", 10000000001UL);
                s.SeedLogin("TOK-OTHER", 7UL);                        // 이미 로그인 정보가 있으면 덮어쓰지 않는다
                s.Start(Now);
                Frame? tl = Expect(gw, s, AccountPacketType.TokenLoginReq, 2000);
                T.Check(tl.HasValue && Str(tl.Value.Data, 4, 200) == "TOK-S", "seeded: authenticates with the saved token");
                T.Eq(0, gw.Count(AccountPacketType.LoginReq), "seeded: no password login");
                gw.Send(Auth(AccountResult.Ok, ""));
                Frame? gl = Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                T.Check(gl.HasValue && new PacketReader(gl.Value.Data, 4).U64() == 10000000001UL, "seeded: logs the last character in directly");
                T.Eq(0, gw.Count(AccountPacketType.CharListReq), "seeded: no list on the way in");
                T.Check(chosen.Count == 1 && chosen[0] == 10000000001UL && issued == 0, "seeded: reports the character, no new token");

                // 그 캐릭터가 이미 접속 중이라 거절: 목록을 받아 와서 고르게 한다(목록 없이 멈추지 않는다)
                gw.Send(Pk.LoginRes(false, GatewayResult.AlreadyLoggedIn, 0));
                T.Check(Expect(gw, s, AccountPacketType.CharListReq, 2000).HasValue, "seeded: rejected character falls back to the list request");
                gw.Send(List(Ch(10000000001UL, 2, 7, "용사"), Ch(10000000002UL, 1, 3, "궁수")));
                T.Check(Pump(s, delegate { return s.CharsLoaded; }, 2000) && s.State == SessionState.CharSelect && s.Chars.Count == 2, "seeded: list is shown");
                T.Check(chosen.Count == 2 && chosen[1] == 0UL, "seeded: rejected character is forgotten");
                s.Dispose();
            }
        }

        /// <summary>저장된 토큰이 만료/거절되면 알리고 로그인 화면으로 돌아온다. 비밀번호 로그인에서는 새 토큰을 알린다.</summary>
        public static void SeededTokenRejected()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerConfig c = Cfg(gw.Port);
                ViewerSession s = NewSession(c);
                s.AutoReconnect = false;
                int forgotten = 0;
                s.LoginForgotten = delegate { ++forgotten; };
                s.SeedLogin("TOK-OLD", 10000000001UL);
                s.Start(Now);
                Expect(gw, s, AccountPacketType.TokenLoginReq, 2000);
                gw.Send(Auth(AccountResult.TokenExpired, ""));
                T.Check(Pump(s, delegate { return s.State == SessionState.Authenticating && !s.AccountBusy && s.AccountMessage != null; }, 2000), "rejected seed: back to the login screen");
                T.Check(forgotten == 1 && !s.HasToken, "rejected seed: saved login is forgotten and the token dropped");

                string issuedToken = null; uint issuedSec = 0;
                s.TokenIssued = delegate (string t, uint sec) { issuedToken = t; issuedSec = sec; };
                T.Check(s.Authenticate("alice01", "pw-12345678", false, Now), "rejected seed: password login is possible");
                Expect(gw, s, AccountPacketType.LoginReq, 2000);
                gw.Send(Auth(AccountResult.Ok, "TOK-NEW"));
                T.Check(Pump(s, delegate { return issuedToken != null; }, 2000) && issuedToken == "TOK-NEW" && issuedSec == 43200u, "password login reports the new token and its lifetime");
                s.Dispose();
            }
        }
    }
}
