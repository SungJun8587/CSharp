using System;
using Core.Util;
using Game.ZoneCommon;

namespace Game.GatewayServer;

public static class ProductionSecurity
{
    public static bool ValidateGateway(GatewayOptions o, out string error)
    {
        // Native TLS is not available yet. Require a local trusted transport endpoint.
        if (!SecurityPolicy.IsLoopback(o.ClientBindIp) || !SecurityPolicy.IsLoopback(o.ZoneBindIp)) error = "Both listeners must bind to loopback until secure transport is deployed.";
        else if (!o.RequireAccountAuth) error = "Account authentication is required.";
        else if (o.AdminCommands) error = "Development administrator commands must be disabled.";
        else if (!SecurityPolicy.IsStrongSecret(o.ZoneAuthSecret) || (string.IsNullOrEmpty(global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "Account.Endpoint")) ? !SecurityPolicy.IsStrongSecret(o.AuthSecret) || string.Equals(o.AuthSecret, o.ZoneAuthSecret, StringComparison.Ordinal) : !SecurityPolicy.IsStrongSecret(global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "Account.GatewayKey") ?? "") || string.Equals(global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "Account.GatewayKey"), o.ZoneAuthSecret, StringComparison.Ordinal))) error = "Separate account and zone secrets of at least 32 characters are required.";
        else if (string.IsNullOrWhiteSpace(o.MySqlConnectionString) || o.PlayerStore != null || o.AccountStore != null) error = "MySQL is required; test store overrides are forbidden.";
        else if (string.IsNullOrWhiteSpace(o.PlayerJournalPath)) error = "Player journal is required.";
        else if (o.PasswordIterations < PasswordHasher.DefaultIterations) error = "Password hash iterations are below the default.";
        else if (o.ClientMaxPacketsPerSec == 0 || o.ClientMaxSendQueueBytes == 0 || o.ClientIdleTimeoutMs <= 0) error = "Client resource limits must be enabled.";
        else { error = ""; return true; }
        return false;
    }
}
