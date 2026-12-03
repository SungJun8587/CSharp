using System.Threading;
using System.Threading.Tasks;
namespace Core.Util;
public enum NonceUseResult { Accepted, Rejected, Unavailable }
public interface INonceStore
{
    ValueTask<NonceUseResult> TryUseAsync(string nonce, long expireAtMs, long nowMs, CancellationToken ct);
}
