using Game.GatewayServer;
using Game.ZoneServer;

namespace Game.AccountTests;

public static class SecurityTests
{
    public static void Run()
    {
        var g = new GatewayOptions();
        Program.Check("production rejects defaults", !Game.GatewayServer.ProductionSecurity.ValidateGateway(g, out _));
        g.ClientBindIp = "127.0.0.1";
        g.RequireAccountAuth = true;
        g.AuthSecret = new string('a', 32);
        g.ZoneAuthSecret = new string('b', 32);
        g.MySqlConnectionString = "test-only";
        g.PlayerJournalPath = "test-only";
        Program.Check("production policy accepts local configured gateway", Game.GatewayServer.ProductionSecurity.ValidateGateway(g, out _));
        g.AdminCommands = true;
        Program.Check("production rejects gateway admin", !Game.GatewayServer.ProductionSecurity.ValidateGateway(g, out _));
        g.AdminCommands = false;
        g.ZoneAuthSecret = g.AuthSecret;
        Program.Check("production rejects shared secrets", !Game.GatewayServer.ProductionSecurity.ValidateGateway(g, out _));
        var z = new ZoneServerOptions { AuthSecret = new string('z', 32) };
        Program.Check("production accepts local zone", Game.ZoneServer.ProductionSecurity.ValidateZone(z, out _));
        z.RequestGuardEnabled = false;
        Program.Check("production rejects disabled request guard", !Game.ZoneServer.ProductionSecurity.ValidateZone(z, out _));
    }
}
