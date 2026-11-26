// GameViewer 의 ViewerSession(계정 로그인 흐름)을 실제 Gateway(계정 인증 켬)에 붙여, 뷰어의 패킷 해석/조립이 서버와 맞는지 시험한다.
// 존 서버가 없으므로 입장 요청은 거절되고(ZoneNotFound), 그 직전까지 — 가입, 로그인, 목록, 만들기, 캐릭터 로그인 — 를 확인한다.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Game.GatewayServer;
using VConfig = GameViewer.Core.ViewerConfig;
using VData = GameViewer.Core.Data.GameData;
using VSession = GameViewer.Core.ViewerSession;
using VState = GameViewer.Core.SessionState;

namespace Game.AccountTests;

internal static class ViewerTests
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long Now => Clock.ElapsedMilliseconds + 500_000;

    private static string FindData()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && dir != null; ++i, dir = Path.GetDirectoryName(dir)!)
        {
            string p = Path.Combine(dir, "GameTest", "GameViewer.Tests", "GameData");
            if (Directory.Exists(p)) return p;
            p = Path.Combine(dir, "Game", "GameTest", "GameViewer.Tests", "GameData");
            if (Directory.Exists(p)) return p;
        }
        return "GameData";
    }

    private static bool Pump(VSession s, Func<bool> cond, int ms = 6000)
    {
        long end = Now + ms;
        while (Now < end) { s.Update(Now); if (cond()) return true; Thread.Sleep(5); }
        return false;
    }

    public static Task Run()
    {
        GatewayServerMain gw = new GatewayServerMain();
        bool started = gw.Start(new GatewayOptions
        {
            ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0,
            RequireAccountAuth = true, AuthSecret = "test-secret-0123456789abcdef", PasswordIterations = 1000, MaxCharactersPerAccount = 2, GameDataDir = "",
        });
        Program.Check("뷰어 시험: Gateway 시작", started);
        if (!started) return Task.CompletedTask;
        string data = FindData();
        VConfig Cfg() => new VConfig { Host = "127.0.0.1", Port = gw.ClientEndPoint!.Port, UseAccount = true, ZoneId = 1, HeroId = 1, DataDir = data, ConnectTimeoutMs = 3000 };
        VSession Open(VConfig c) { VSession v = new VSession(c, VData.Load(data, 1)); v.AutoReconnect = false; v.Start(Now); return v; }

        VSession s = Open(Cfg());
        Program.Check("뷰어: 연결하면 로그인 화면을 기다린다", Pump(s, () => s.State == VState.Authenticating));

        // 잘못된 로그인 -> 안내, 화면 유지
        s.Authenticate("nobody1", "whatever1", false, Now);
        Program.Check("뷰어: 없는 계정은 BadCredentials 안내", Pump(s, () => !s.AccountBusy && s.AccountMessage != null) && s.AccountMessageIsError && s.State == VState.Authenticating);

        // 가입 -> 자동 로그인 -> 목록(비어 있음)
        s.Authenticate("viewer01", "password1", true, Now);
        Program.Check("뷰어: 가입하면 이어서 로그인하고 캐릭터 목록이 온다", Pump(s, () => s.State == VState.CharSelect && s.CharsLoaded));
        Program.Check("뷰어: 새 계정의 캐릭터는 0개", s.Chars.Count == 0);

        // 이미 있는 이름으로 다시 가입은 거절(다른 연결)
        VSession dup = Open(Cfg());
        Pump(dup, () => dup.State == VState.Authenticating);
        dup.Authenticate("viewer01", "password1", true, Now);
        Program.Check("뷰어: 이미 있는 계정 이름은 가입 거절", Pump(dup, () => !dup.AccountBusy && dup.AccountMessage != null) && dup.AccountMessageIsError && dup.State == VState.Authenticating);
        dup.Dispose();

        // 캐릭터 만들기(영웅 2) -> 목록에 들어온다 -> 같은 이름은 거절
        Program.Check("뷰어: 캐릭터 만들기 요청", s.CreateChar(2, "용사", Now));
        Program.Check("뷰어: 만든 캐릭터가 목록에 온다", Pump(s, () => s.Chars.Count == 1));
        ulong charId = s.Chars.Count == 1 ? s.Chars[0].CharId : 0;
        Program.Check("뷰어: 캐릭터 번호/영웅/이름/레벨", charId >= 10_000_000_000UL && s.Chars[0].HeroId == 2 && s.Chars[0].Name == "용사" && s.Chars[0].Level >= 1);
        Program.Check("뷰어: 만든 캐릭터를 알려 준다", s.TakeNewChar() == charId);
        s.CreateChar(3, "용사", Now);
        Program.Check("뷰어: 같은 캐릭터 이름은 거절", Pump(s, () => !s.AccountBusy && s.AccountMessageIsError) && s.Chars.Count == 1);
        s.CreateChar(3, "궁수", Now);
        Pump(s, () => s.Chars.Count == 2);
        s.CreateChar(3, "마법사", Now);
        Program.Check("뷰어: 캐릭터 수 한도(2)를 넘으면 거절", Pump(s, () => !s.AccountBusy && s.AccountMessageIsError && s.AccountMessage!.Contains("한도")) && s.Chars.Count == 2);

        // 다른 연결로 같은 계정에 로그인하면 같은 목록이 온다(서버에 저장돼 있다)
        VSession other = Open(Cfg());
        Pump(other, () => other.State == VState.Authenticating);
        other.Authenticate("viewer01", "password1", false, Now);
        Program.Check("뷰어: 다른 연결에서 같은 목록", Pump(other, () => other.CharsLoaded) && other.Chars.Count == 2 && other.Chars[0].CharId == charId);

        // 선택 -> 캐릭터 로그인 성공 -> (존 서버 없음) 입장 거절
        Program.Check("뷰어: 캐릭터 선택", s.SelectChar(s.Chars[0], Now));
        Program.Check("뷰어: 캐릭터 로그인 뒤 입장을 요청한다(존 서버가 없어 거절)", Pump(s, () => s.State == VState.Failed) && s.StatusText.Contains("입장 실패"));
        Program.Check("뷰어: 설정이 고른 캐릭터/영웅을 따른다", s.Config.CharId == charId && s.Config.HeroId == 2 && s.World.SelfId == charId);

        // 같은 캐릭터를 다른 연결에서 고르면 거절되고 목록으로 돌아간다
        Program.Check("뷰어: 접속 중인 캐릭터 선택은 목록으로 돌아온다", other.SelectChar(other.Chars[0], Now) && Pump(other, () => other.State == VState.CharSelect && other.AccountMessage != null && other.AccountMessageIsError) && other.AccountMessage!.Contains("이미 접속"));

        // 토큰 재접속: 연결을 닫고 다시 붙으면 로그인 화면 없이 같은 캐릭터로 로그인을 시도한다
        s.Net.Close();
        Thread.Sleep(600);                                              // 서버가 끊김을 처리해 캐릭터 점유를 풀 시간
        s.ReconnectNow(Now);
        Program.Check("뷰어: 재접속은 토큰으로 인증하고 같은 캐릭터로 로그인한다(로그인 화면 없음)", Pump(s, () => s.State == VState.Failed && s.StatusText.Contains("입장 실패")) && s.HasToken);

        other.Dispose();
        s.Dispose();
        gw.Stop();
        return Task.CompletedTask;
    }
}
