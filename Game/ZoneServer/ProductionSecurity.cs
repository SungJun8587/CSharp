using Game.ZoneCommon;

namespace Game.ZoneServer;

public static class ProductionSecurity
{
    public static bool ValidateZone(ZoneServerOptions o, out string error)
    {
        if (!SecurityPolicy.IsLoopback(o.GatewayIp)) error = "Gateway endpoint must be loopback until secure transport is deployed.";
        else if (!SecurityPolicy.IsStrongSecret(o.AuthSecret)) error = "Zone secret must contain at least 32 characters.";
        else if (o.AdminCommands) error = "Development administrator commands must be disabled.";
        else if (!o.RequestGuardEnabled || o.RegisterTimeoutMs == 0) error = "Request guard and registration timeout must be enabled.";
        else { error = ""; return true; }
        return false;
    }
}
