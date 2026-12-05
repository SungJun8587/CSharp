using System;
using System.Globalization;
using System.Threading;

namespace Game.GatewayServer;

// Optional process-incarnation namespace. Operators must allocate distinct namespaces.
internal sealed class GatewaySessionIds
{
    private uint _namespace;
    private long _sequence;
    private bool _configured;

    // Called once before any network service starts.
    public bool Configure(string? value)
    {
        if (_configured) return false;
        uint prefix = 0;
        if (!string.IsNullOrEmpty(value) && (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out prefix) || prefix == 0 || prefix > int.MaxValue)) return false;
        _namespace = prefix;
        _configured = true;
        return true;
    }

    public ulong Next()
    {
        if (_namespace == 0) return 0;
        long sequence = Interlocked.Increment(ref _sequence);
        if (sequence <= 0 || sequence > uint.MaxValue) throw new InvalidOperationException("Gateway session namespace exhausted.");
        return ((ulong)_namespace << 32) | (uint)sequence;
    }
}
