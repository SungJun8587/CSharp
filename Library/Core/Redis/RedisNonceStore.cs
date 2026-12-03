using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Core.Util;
namespace Core.Redis;
/// <summary>All verifiers must share the same Redis primary and prefix. No automatic retry.</summary>
public sealed class RedisNonceStore : INonceStore
{
    private readonly IRedisCommandSender _sender;
    private readonly string _prefix;
    private readonly TimeSpan _timeout;
    public RedisNonceStore(IRedisCommandSender sender, string prefix = "auth:nonce:", int timeoutMs = 3000)
    {
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        _prefix = string.IsNullOrWhiteSpace(prefix) ? throw new ArgumentException(nameof(prefix)) : prefix;
        _timeout = TimeSpan.FromMilliseconds(Math.Max(1, timeoutMs));
    }
    public async ValueTask<NonceUseResult> TryUseAsync(string nonce, long expireAtMs, long nowMs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(nonce) || expireAtMs <= nowMs) return NonceUseResult.Rejected;
        var completion = new TaskCompletionSource<RedisValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        // PXAT uses Redis wall clock. Requires Redis >= 6.2; clocks must be synchronized.
        try
        {
            if (!_sender.SendCommand(new[] { "SET", _prefix + nonce, "1", "NX", "PXAT", expireAtMs.ToString(CultureInfo.InvariantCulture) }, v => completion.TrySetResult(v)))
                return NonceUseResult.Unavailable;
            var response = await completion.Task.WaitAsync(_timeout, ct).ConfigureAwait(false);
            if (response.Type == RedisType.SimpleString && response.StrVal == "OK") return NonceUseResult.Accepted;
            if (response.IsNull) return NonceUseResult.Rejected;
            return NonceUseResult.Unavailable;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return NonceUseResult.Unavailable; }
    }
}
