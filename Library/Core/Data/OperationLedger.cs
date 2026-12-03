using System;
using System.Threading;
using System.Threading.Tasks;
using MySqlConnector;

namespace Core.Data;

/// <summary>Deduplicates database-only effects in the same InnoDB transaction.</summary>
public static class OperationLedger
{
    public const string CreateTableSql = "CREATE TABLE IF NOT EXISTS core_operation_ledger (scope VARBINARY(128) NOT NULL, operation_id BINARY(16) NOT NULL, PRIMARY KEY(scope, operation_id)) ENGINE=InnoDB";

    public static async Task<bool> ExecuteAsync(MySqlDb db, string scope, Guid operationId, Func<MySqlConnection, MySqlTransaction, CancellationToken, Task> work, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        if (string.IsNullOrWhiteSpace(scope) || System.Text.Encoding.UTF8.GetByteCount(scope) > 128 || operationId == Guid.Empty) throw new ArgumentException("Invalid operation identity.");
        bool applied = false;
        await db.InTransactionAsync("operation-ledger", async (conn, tx, token) =>
        {
            applied = false;
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO core_operation_ledger(scope, operation_id) VALUES (@scope, @id)";
            cmd.Parameters.AddWithValue("@scope", System.Text.Encoding.UTF8.GetBytes(scope));
            cmd.Parameters.AddWithValue("@id", operationId.ToByteArray());
            try { await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false); }
            catch (MySqlException ex) when (ex.Number == 1062) { return; }
            await work(conn, tx, token).ConfigureAwait(false);
            applied = true;
        }, ct).ConfigureAwait(false);
        return applied;
    }
}
