using System;
using System.Net;

namespace Game.ZoneCommon;

public static class SecurityPolicy
{
    // Length is a minimum policy, not a proof of entropy.
    public static bool IsStrongSecret(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length >= 32;
    public static bool IsLoopback(string? value) => IPAddress.TryParse(value, out IPAddress? address) && IPAddress.IsLoopback(address);
}
