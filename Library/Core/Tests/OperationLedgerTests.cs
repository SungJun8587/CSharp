using Core.Data;
using Xunit;

namespace Core.Tests;

public sealed class OperationLedgerTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task RollbackAndConcurrentRetryApplyOnlyOnce()
    {
        string cs = Environment.GetEnvironmentVariable("CORE_DATA_TEST_DB") ?? throw new InvalidOperationException("Set CORE_DATA_TEST_DB.");
        var settings = new MySqlConnector.MySqlConnectionStringBuilder(cs);
        if (!settings.Database.Contains("test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to modify a non-test database.");
        using var db = new MySqlDb(cs, name: "ledger_test");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken ct = timeout.Token;
        string table = "core_test_" + Guid.NewGuid().ToString("N");
        string scope = table;
        Guid id = Guid.NewGuid();
        async Task<int> Sql(string sql, CancellationToken token) => await db.ExecuteOnceAsync("ledger-test", async (conn, t) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return await cmd.ExecuteNonQueryAsync(t);
        }, token);
        await Sql(OperationLedger.CreateTableSql, ct);
        await Sql($"CREATE TABLE {table} (value INT NOT NULL) ENGINE=InnoDB", ct);
        try
        {
            await Sql($"INSERT INTO {table} VALUES (0)", ct);
            async Task Apply(MySqlConnector.MySqlConnection conn, MySqlConnector.MySqlTransaction tx, CancellationToken token)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"UPDATE {table} SET value = value + 1";
                Assert.Equal(1, await cmd.ExecuteNonQueryAsync(token));
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => OperationLedger.ExecuteAsync(db, scope, id, async (conn, tx, token) =>
            {
                await Apply(conn, tx, token);
                throw new InvalidOperationException("Injected before commit");
            }, ct));
            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => OperationLedger.ExecuteAsync(db, scope, id, Apply, ct)));
            Assert.Single(results, applied => applied);
            int value = await db.ExecuteOnceAsync("ledger-read", async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT value FROM {table}";
                return Convert.ToInt32(await cmd.ExecuteScalarAsync(token));
            }, ct);
            Assert.Equal(1, value);
        }
        finally
        {
            await Sql($"DROP TABLE IF EXISTS {table}", CancellationToken.None);
            await Sql($"DELETE FROM core_operation_ledger WHERE scope = '{scope}'", CancellationToken.None);
        }
    }
}
