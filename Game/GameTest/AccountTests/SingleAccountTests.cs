using System;
using System.Threading;
using System.Threading.Tasks;
using Core.Net;
using Game.GatewayServer;
using Game.ZoneCommon;

namespace Game.AccountTests;

internal static class SingleAccountTests
{
    public static void Run()
    {
        {
            using GatewayServerMain gateway = new GatewayServerMain();
            bool started = gateway.Start(new GatewayOptions
            {
                ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0,
                SingleAccountSession = true, RequireAccountAuth = true, AuthSecret = "test-secret-0123456789abcdef", PasswordIterations = 1000, GameDataDir = ""
            });
            Program.Check("single account gateway starts", started);
            if (!started) return;
            using ClientService service = new ClientService(gateway.ClientEndPoint!, () => new TestClient(), new NetServiceOptions { MaxSessionCount = 8 });
            TestClient Connect() => (TestClient)service.ConnectAsync().GetAwaiter().GetResult();
            GwAuthRes Auth(TestClient client, ushort type) => client.Auth(type, () =>
            {
                byte[] packet = new byte[GwAccountCredentials.Size];
                new GwAccountCredentials { Name = "single_01", Password = "password1" }.Write(packet, type);
                return packet;
            });
            TestClient a = Connect();
            TestClient b = Connect();
            Program.Check("single account register", Auth(a, AccountPacketType.RegisterReq).Result == AccountResult.Ok);
            Task<GwAuthRes> first = Task.Run(() => Auth(a, AccountPacketType.LoginReq));
            Task<GwAuthRes> second = Task.Run(() => Auth(b, AccountPacketType.LoginReq));
            Task.WaitAll(first, second);
            bool aWins = first.Result.Result == AccountResult.Ok;
            bool bWins = second.Result.Result == AccountResult.Ok;
            Program.Check("exactly one simultaneous account login", aWins != bWins && (aWins ? second.Result.Result : first.Result.Result) == AccountResult.Busy);
            if (aWins == bWins) return;
            TestClient winner = aWins ? a : b;
            TestClient loser = aWins ? b : a;
            string token = aWins ? first.Result.Token : second.Result.Token;
            GwAuthRes TokenLogin() => loser.Auth(AccountPacketType.TokenLoginReq, () =>
            {
                byte[] packet = new byte[GwTokenLoginReq.Size];
                new GwTokenLoginReq { Token = token }.Write(packet);
                return packet;
            });
            Program.Check("duplicate token login rejected", TokenLogin().Result == AccountResult.Busy);
            winner.Disconnect(CloseReason.Local);
            GwAuthRes retry = default;
            for (int i = 0; i < 20; ++i)
            {
                Thread.Sleep(100);
                retry = TokenLogin();
                if (retry.Result != AccountResult.Busy) break;
            }
            Program.Check("account released on disconnect", retry.Result == AccountResult.Ok);
        }
    }
}
