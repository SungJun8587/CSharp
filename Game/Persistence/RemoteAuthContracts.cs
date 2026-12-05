using Game.ZoneCommon;

namespace Game.Persistence;

public sealed record RemoteAuthRequest(string? Name, string? Password, string? Token, string RemoteKey);
public sealed record RemoteAuthResponse(AccountResult Result, ulong AccountId, string Token, uint ExpiresInSec)
{
    public static RemoteAuthResponse From(AuthOutcome value) => new(value.Result, value.AccountId, value.Token, value.ExpiresInSec);
}
