using System.Security.Cryptography;
using System.Text;
using Game.Persistence;
using Game.ZoneCommon;
using MySqlConnector;

namespace Game.AccountServer;

internal sealed class SharedGameTickets
{
    private readonly string _connection;
    public SharedGameTickets(string connection) => _connection = connection;

    private static byte[] Hash(string ticket) => SHA256.HashData(Encoding.ASCII.GetBytes(ticket));

    public async Task<string> IssueAsync(ulong id, CancellationToken ct)
    {
        if (id == 0) return "";
        string ticket = "ticket:" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var conn = new MySqlConnection(_connection);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM game_ticket_gate WHERE id=1 FOR UPDATE";
        if (await cmd.ExecuteScalarAsync(ct) == null) throw new InvalidOperationException("Missing ticket gate migration.");
        cmd.CommandText = "DELETE FROM game_tickets WHERE expires_at <= UTC_TIMESTAMP(6)";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.CommandText = "SELECT COUNT(*) FROM game_tickets";
        if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) >= 8192)
        {
            await tx.CommitAsync(ct);
            return "";
        }
        cmd.CommandText = "INSERT INTO game_tickets(ticket_hash,account_id,expires_at) VALUES(@hash,@id,UTC_TIMESTAMP(6)+INTERVAL 30 SECOND)";
        cmd.Parameters.AddWithValue("@hash", Hash(ticket));
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return ticket;
    }

    public async Task<AuthOutcome> ConsumeAsync(string? ticket, CancellationToken ct)
    {
        if (ticket == null || ticket.Length != 71 || !ticket.StartsWith("ticket:", StringComparison.Ordinal) || !ticket.AsSpan(7).ToString().All(Uri.IsHexDigit)) return new AuthOutcome(AccountResult.InvalidToken);
        await using var conn = new MySqlConnection(_connection);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT account_id FROM game_tickets WHERE ticket_hash=@hash AND expires_at > UTC_TIMESTAMP(6) FOR UPDATE";
        cmd.Parameters.AddWithValue("@hash", Hash(ticket));
        object? value = await cmd.ExecuteScalarAsync(ct);
        if (value == null || value == DBNull.Value) return new AuthOutcome(AccountResult.InvalidToken);
        cmd.CommandText = "DELETE FROM game_tickets WHERE ticket_hash=@hash AND expires_at > UTC_TIMESTAMP(6)";
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return new AuthOutcome(AccountResult.InvalidToken);
        await tx.CommitAsync(ct);
        return new AuthOutcome(AccountResult.Ok, Convert.ToUInt64(value));
    }
}
