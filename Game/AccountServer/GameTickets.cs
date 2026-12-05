using System.Security.Cryptography;
using Game.Persistence;
using Game.ZoneCommon;

namespace Game.AccountServer;

internal sealed class GameTickets
{
    private readonly object _sync = new();
    private readonly Dictionary<string, (ulong Id, long Expiry)> _entries = new();
    public bool TryIssue(ulong id, out string ticket)
    {
        lock (_sync)
        {
            long now = Environment.TickCount64;
            foreach (string key in _entries.Where(x => x.Value.Expiry <= now).Select(x => x.Key).ToArray())
                _entries.Remove(key);
            ticket = "";
            if (id == 0 || _entries.Count >= 8192) return false;
            ticket = "ticket:" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _entries.Add(ticket, (id, now + 30000));
            return true;
        }
    }
    public AuthOutcome Consume(string? ticket)
    {
        lock (_sync)
        {
            if (ticket == null || !_entries.Remove(ticket, out var entry)) return new AuthOutcome(AccountResult.InvalidToken);
            return entry.Expiry <= Environment.TickCount64 ? new AuthOutcome(AccountResult.TokenExpired) : new AuthOutcome(AccountResult.Ok, entry.Id);
        }
    }
}
