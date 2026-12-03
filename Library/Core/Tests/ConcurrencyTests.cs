using Core.Util;
using Xunit;

namespace Core.Tests;

public class ConcurrencyTests
{
    [Fact]
    public async Task QueueMpmcDoesNotLoseOrDuplicateItems()
    {
        const int count = 20000;
        var queue = new LockFreeQueue<int>(256);
        var seen = new int[count];
        int consumed = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var producers = Enumerable.Range(0, 4).Select(p => Task.Factory.StartNew(() =>
        {
            for (int i = p; i < count; i += 4)
            {
                while (!queue.TryEnqueue(i)) { timeout.Token.ThrowIfCancellationRequested(); Thread.Yield(); }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        var consumers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            while (Volatile.Read(ref consumed) < count)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (!queue.TryDequeue(out int item)) { Thread.Yield(); continue; }
                Assert.InRange(item, 0, count - 1);
                Interlocked.Increment(ref seen[item]);
                Interlocked.Increment(ref consumed);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        await Task.WhenAll(producers.Concat(consumers)).WaitAsync(TimeSpan.FromSeconds(25));
        Assert.All(seen, n => Assert.Equal(1, n));
    }

    [Fact]
    public async Task JobQueueExecutesSerially()
    {
        var queue = new JobQueue();
        int active = 0, overlap = 0, completed = 0;
        const int count = 2000;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Parallel.For(0, count, _ => Assert.True(queue.Push(() =>
            {
                if (Interlocked.Increment(ref active) != 1) Interlocked.Increment(ref overlap);
                Thread.SpinWait(100);
                Interlocked.Decrement(ref active);
                if (Interlocked.Increment(ref completed) == count) done.TrySetResult();
            })));
            await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(0, overlap);
        }
        finally { queue.Close(true); }
    }

    [Fact]
    public void WorkersCanRequestStopConcurrently()
    {
        var pool = new WorkerPool(2);
        using var barrier = new Barrier(2);
        int returned = 0;
        Action work = () =>
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(5))) return;
            if (!pool.Stop(true, 1000)) Interlocked.Increment(ref returned);
        };
        Assert.True(pool.Post(work));
        Assert.True(pool.Post(work));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref returned) == 2, 10000));
        Assert.True(pool.Stop(true, 5000));
        Assert.False(pool.Post(() => { }));
        pool.Dispose();
    }
}
