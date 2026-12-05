using System;
using System.Threading.Tasks;
using Core.Util;
#if USE_MYSQL
using MySqlConnector;
#endif

namespace Game.GatewayServer;

// Account IDs are scoped to the world database, not to the entire installation.
internal sealed class WorldAccountClaims
{
    private readonly string _connectionString;
    public WorldAccountClaims(string connectionString) => _connectionString = connectionString;

    public async Task<bool> TryClaimAsync(ulong accountId, Guid owner)
    {
#if USE_MYSQL
        try
        {
            await using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 5;
            command.CommandText = "INSERT INTO world_account_session (account_id, owner_id) VALUES (@account, @owner)";
            command.Parameters.AddWithValue("@account", accountId);
            command.Parameters.AddWithValue("@owner", owner.ToString("N"));
            return await command.ExecuteNonQueryAsync().ConfigureAwait(false) == 1;
        }
        catch (MySqlException ex) when (ex.Number == 1062) { return false; }
#endif
        throw new InvalidOperationException("World account claims require MySQL.");
    }

    public async Task ReleaseAsync(ulong accountId, Guid owner)
    {
#if USE_MYSQL
        try
        {
            await using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 5;
            command.CommandText = "DELETE FROM world_account_session WHERE account_id=@account AND owner_id=@owner";
            command.Parameters.AddWithValue("@account", accountId);
            command.Parameters.AddWithValue("@owner", owner.ToString("N"));
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { LogManager.Error("[WorldAccountClaims] release failed account={0}: {1}", accountId, ex.GetType().Name); }
#else
        await Task.CompletedTask;
#endif
    }
}
