using System;
using System.Globalization;
using Core.Util;
#if USE_MYSQL
using MySqlConnector;
#endif

namespace Game.GatewayServer;

internal static class GatewayNamespaceAllocator
{
    public static bool TryAllocate(string connectionString, out string? value)
    {
        value = null;
#if USE_MYSQL
        try
        {
            using var connection = new MySqlConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandTimeout = 10;
            command.CommandText = "INSERT INTO gateway_namespace_history (allocated_at) VALUES (UTC_TIMESTAMP(6))";
            if (command.ExecuteNonQuery() != 1)
                return false;
            long id = command.LastInsertedId;
            if (id <= 0 || id > int.MaxValue)
                return false;
            value = id.ToString(CultureInfo.InvariantCulture);
            LogManager.Info("[GatewayNamespaceAllocator] allocated namespace={0}", value);
            return true;
        }
        catch (Exception ex)
        {
            LogManager.Error("[GatewayNamespaceAllocator] allocation failed: {0}", ex.GetType().Name);
            return false;
        }
#else
        return false;
#endif
    }
}
