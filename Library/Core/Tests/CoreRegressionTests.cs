using Core.Util;
using Core.Redis;
using Core.Net;
using Core.Gfx;
using Core.Ui;
using Xunit;

namespace Core.Tests;

public class CoreRegressionTests
{
    [Fact]
    public void LeaseReturnsOnlyOnce()
    {
        var pool = new ObjectPool<object>(() => new object());
        var lease = pool.Lease();
        var original = lease.Value;
        lease.Dispose();
        lease.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { _ = lease.Value; });
        Assert.Same(original, pool.Rent());
        Assert.NotSame(original, pool.Rent());
    }

    [Fact]
    public void OldPermitCannotCloseCircuit()
    {
        long now = 0;
        var breaker = new CircuitBreaker(1, 100, () => now);
        Assert.True(breaker.TryAllow(out var old));
        Assert.True(breaker.TryAllow(out var failed));
        breaker.OnFailure(failed);
        now = 100;
        Assert.True(breaker.TryAllow(out var probe));
        breaker.OnSuccess(old);
        Assert.Equal(CircuitState.HalfOpen, breaker.State);
        breaker.OnSuccess(probe);
        Assert.Equal(CircuitState.Closed, breaker.State);
    }

    [Fact]
    public void SendQueueClosePreservesInflightAccounting()
    {
        var queue = new SendQueue();
        queue.Init(100);
        Assert.Equal(SendQueue.EnqueueResult.Queued, queue.Enqueue(SendBufferManager.Create(new byte[10]), out bool start));
        Assert.True(start);
        Assert.Equal(SendQueue.EnqueueResult.Queued, queue.Enqueue(SendBufferManager.Create(new byte[20]), out start));
        Assert.False(start);
        var batch = new List<SendBuffer>();
        Assert.Equal(1, queue.DequeueBatch(batch, 1, 100, out int bytes, out _));
        queue.Close();
        queue.Close();
        Assert.Equal(10L, queue.PendingBytes);
        queue.Complete(bytes);
        Assert.Equal(0L, queue.PendingBytes);
        Assert.Equal(SendQueue.EnqueueResult.Rejected, queue.Enqueue(SendBufferManager.Create(new byte[1]), out _));
        Assert.Equal(0L, queue.PendingBytes);
    }

    [Fact]
    public void ReceiveBufferRejectsWriteWithoutStorage()
    {
        var buffer = new RecvBuffer();
        Assert.False(buffer.OnWrite(1));
        Assert.Equal(0, buffer.DataSize);
    }

    [Fact]
    public void SendBatchRespectsByteLimit()
    {
        var queue = new SendQueue();
        queue.Init(100);
        queue.Enqueue(SendBufferManager.Create(new byte[6]), out _);
        queue.Enqueue(SendBufferManager.Create(new byte[6]), out _);
        var batch = new List<SendBuffer>();
        Assert.Equal(1, queue.DequeueBatch(batch, 10, 10, out int bytes, out _));
        Assert.Equal(6, bytes);
        queue.Complete(bytes);
        queue.Close();
        Assert.Equal(0L, queue.PendingBytes);
    }

    [Fact]
    public void FragmentedRedisHeader()
    {
        var parser = new RedisParser();
        byte[] data = System.Text.Encoding.ASCII.GetBytes("+" + new string('a', 20000) + "\r\n");
        for (int i = 0; i < data.Length; i++)
        {
            Assert.True(parser.Feed(data.AsSpan(i, 1)));
            var result = parser.TryParse(out var value);
            if (i < data.Length - 1) Assert.Equal(RedisParseResult.NeedMoreData, result);
            else
            {
                Assert.Equal(RedisParseResult.Success, result);
                Assert.Equal(20000, value!.StrVal.Length);
            }
        }
        Assert.Equal(0, parser.PendingBytes);
    }

    [Fact]
    public void RedisRejectsOversizedArray()
    {
        var parser = new RedisParser();
        Assert.True(parser.Feed(System.Text.Encoding.ASCII.GetBytes($"*{RedisParser.MaxTotalValues}\r\n")));
        Assert.Equal(RedisParseResult.ProtocolError, parser.TryParse(out _));
    }

    [Fact]
    public void TokenCannotBeReplayed()
    {
        var signer = new AuthTokenSigner(new byte[32]);
        var cache = new NonceCache();
        string token = signer.Issue("player", 2000);
        Assert.Equal(TokenStatus.Ok, signer.Verify(token, 1000, out string account, cache));
        Assert.Equal("player", account);
        Assert.Equal(TokenStatus.Replayed, signer.Verify(token, 1000, out _, cache));
        Assert.Throws<ArgumentException>(() => signer.Issue(new string('x', 2000), 2000));
    }

    [Fact]
    public void TimerDoesNotFireEarlyOrAfterCancellation()
    {
        var wheel = new TimerWheel(0, 10);
        int fired = 0;
        wheel.Schedule(15, () => fired++);
        var canceled = wheel.Schedule(20, () => fired++);
        Assert.True(wheel.Cancel(canceled));
        wheel.Advance(19);
        Assert.Equal(0, fired);
        wheel.Advance(20);
        Assert.Equal(1, fired);
    }

    [Fact]
    public void HandleGenerationRejectsStaleHandle()
    {
        var table = new HandleTable<string>(1, 1);
        var old = table.Add("old");
        Assert.True(table.Remove(old));
        var current = table.Add("new");
        Assert.False(table.TryGet(old, out _));
        Assert.True(table.TryGet(current, out var value));
        Assert.Equal("new", value);
    }

    [Fact]
    public void VertexBufferMatchesExpectedLayout()
    {
        var model = new GltfModel { VertexCount = 1, Positions = new[] { 1f, 2f, 3f }, Normals = new[] { 4f, 5f, 6f }, Uvs = new[] { 7f, 8f }, JointIds = new[] { 9f, 10f, 11f, 12f }, Weights = new[] { 13f, 14f, 15f, 16f } };
        var buffer = new float[GltfModel.VertexStride];
        model.WriteVertexBuffer(buffer);
        Assert.Equal(Enumerable.Range(1, 16).Select(x => (float)x).ToArray(), buffer);
        Assert.Equal(buffer, model.BuildVertexBuffer());
    }

    [Fact]
    public void UiCloseAllAllowsReentrantClose()
    {
        var manager = new UiManager();
        var first = new UiWindow("a", "A", 100, 100);
        var second = new UiWindow("b", "B", 100, 100);
        manager.Show(first);
        manager.Show(second);
        manager.WindowToggled += (window, open) => { if (!open && ReferenceEquals(window, second)) manager.Close(first); };
        manager.CloseAll();
        Assert.Equal(0, manager.OpenCount);
    }
}
