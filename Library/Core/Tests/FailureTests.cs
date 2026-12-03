using Core.Util;
using Core.Redis;
using Xunit;

namespace Core.Tests;

public sealed class FailureTests
{
    [Fact]
    public void CopiedPermitCanOnlyCompleteOnce()
    {
        var breaker = new CircuitBreaker(2);
        Assert.True(breaker.TryAllow(out var permit));
        var copy = permit;
        breaker.OnFailure(permit);
        breaker.OnFailure(copy);
        Assert.Equal(CircuitState.Closed, breaker.State);
        breaker.OnSuccess(copy);
        Assert.True(breaker.TryAllow(out var next));
        breaker.OnFailure(next);
        Assert.Equal(CircuitState.Open, breaker.State);
    }

    [Fact]
    public void ConcurrentCompletionCountsOnce()
    {
        var breaker = new CircuitBreaker(2);
        Assert.True(breaker.TryAllow(out var permit));
        Parallel.For(0, 1000, _ => breaker.OnFailure(permit));
        Assert.Equal(CircuitState.Closed, breaker.State);
    }

    [Fact]
    public async Task RetryTimeoutIgnoresLateResponse()
    {
        var sender = new FakeSender();
        int callbacks = 0;
        var done = new TaskCompletionSource<RedisValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        RedisRetry.SendCommandWithRetry(sender, null, null, new[] { "GET", "test" }, 0, 0, value =>
        {
            Interlocked.Increment(ref callbacks);
            done.TrySetResult(value);
        }, timeoutMs: 100);
        var result = await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("RETRY_TIMEOUT", result.StrVal);
        sender.Callback?.Invoke(RedisHelper.MakeError("late"));
        Assert.Equal(1, Volatile.Read(ref callbacks));
        Assert.Equal(1, sender.Calls);
    }

    [Fact]
    public async Task PreCanceledRetryDoesNotSend()
    {
        var sender = new FakeSender();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var done = new TaskCompletionSource<RedisValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        RedisRetry.SendCommandWithRetry(sender, null, null, new[] { "INCR", "test" }, 3, 0, value => done.TrySetResult(value), cancellationToken: cancellation.Token);
        Assert.Equal("RETRY_CANCELED", (await done.Task.WaitAsync(TimeSpan.FromSeconds(5))).StrVal);
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public void WriterRejectsSelfFlush()
    {
        WriteBehindWorker<int, int>? worker = null;
        bool rejected = false;
        worker = new WriteBehindWorker<int, int>("test", (_, _) =>
        {
            try { worker!.Flush(1000); }
            catch (InvalidOperationException) { rejected = true; }
        }, (_, _, _) => { }, flushIntervalMs: 10);
        using (worker)
        {
            Assert.True(worker.Enqueue(1, 1));
            Assert.True(worker.FlushWithoutLoss(5000));
            Assert.True(rejected);
        }
        Assert.True(worker.IsFullySaved);
    }

    private sealed class FakeSender : IRedisCommandSender
    {
        public short DefaultNodeId => 1;
        public int Calls;
        public RedisCallback? Callback;
        public bool SendCommand(IReadOnlyList<string> args, RedisCallback? callback)
        {
            Interlocked.Increment(ref Calls);
            Callback = callback;
            return true;
        }
        public bool SendCommand(short nodeId, IReadOnlyList<string> args, RedisCallback? callback) => SendCommand(args, callback);
    }
}
