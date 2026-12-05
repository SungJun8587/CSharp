using System;
using Core.Util;
#if USE_MYSQL
using MySqlConnector;
#endif

namespace Game.GatewayServer;

internal static class GatewayStartupGuard
{
    // Persistent claim, deliberately not a lease. Never expire or release automatically.
    public static bool TryClaim(string connectionString)
    {
#if USE_MYSQL
        string owner = Guid.NewGuid().ToString("N");
        try
        {
            using var connection = new MySqlConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandTimeout = 10;
            command.CommandText = "INSERT INTO gateway_startup_guard (id, owner_id, claimed_at) VALUES (1, @owner, UTC_TIMESTAMP(6))";
            command.Parameters.AddWithValue("@owner", owner);
            if (command.ExecuteNonQuery() != 1) return false;
            LogManager.Info("[GatewayStartupGuard] claimed owner={0}; manual recovery required before next start.", owner);
            return true;
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            LogManager.Error("[GatewayStartupGuard] existing claim; stop all previous writers and verify recovery before clearing it.");
            return false;
        }
        catch (Exception ex)
        {
            LogManager.Error("[GatewayStartupGuard] claim failed: {0}; inspect database before retrying.", ex.GetType().Name);
            return false;
        }
#else
        LogManager.Error("[GatewayStartupGuard] MySQL support is required.");
        return false;
#endif
    }
}
