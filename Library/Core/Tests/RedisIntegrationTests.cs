using Core.Redis;
using Core.Util;
using Xunit;

namespace Core.Tests;

public sealed class RedisIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task SharedNonceCanOnlyBeConsumedOnce()
    {
        string host = Environment.GetEnvironmentVariable("CORE_TEST_REDIS_HOST") ?? throw new InvalidOperationException("Set CORE_TEST_REDIS_HOST for integration tests.");
        ushort port = ushort.Parse(Environment.GetEnvironmentVariable("CORE_TEST_REDIS_PORT") ?? "6379");
        var queue = new JobQueue();
        try
        {
            using var service = new RedisService(queue);
            Assert.True(service.Init(new[] { new RedisNode(1, host, port) }, 2));
            string prefix = "core:test:" + Guid.NewGuid().ToString("N") + ":";
            var first = new RedisNonceStore(service, prefix);
            var second = new RedisNonceStore(service, prefix);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var results = await Task.WhenAll(first.TryUseAsync("nonce", now + 30000, now, default).AsTask(), second.TryUseAsync("nonce", now + 30000, now, default).AsTask());
            Assert.Single(results, x => x == NonceUseResult.Accepted);
            Assert.Single(results, x => x == NonceUseResult.Rejected);
        }
        finally { queue.Close(true); }
    }
}
