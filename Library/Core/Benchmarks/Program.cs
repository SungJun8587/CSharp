using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Core.Util;
using Core.Redis;
using System.Collections.Concurrent;

BenchmarkSwitcher.FromAssembly(typeof(QueueBenchmarks).Assembly).Run(args);

[MemoryDiagnoser]
public class QueueBenchmarks
{
    private readonly LockFreeQueue<int> _queue = new(1024);
    private readonly ConcurrentQueue<int> _standard = new();

    [Benchmark(Baseline = true)]
    public int ConcurrentQueueRoundTrip()
    {
        _standard.Enqueue(42);
        _standard.TryDequeue(out int value);
        return value;
    }

    [Benchmark]
    public int BoundedQueueRoundTrip()
    {
        _queue.TryEnqueue(42);
        _queue.TryDequeue(out int value);
        return value;
    }
}

[MemoryDiagnoser]
public class PoolBenchmarks
{
    private readonly ObjectPool<object> _pool = new(() => new object());

    [Benchmark(Baseline = true)]
    public void RentReturn()
    {
        var value = _pool.Rent();
        _pool.Return(value);
    }

    [Benchmark]
    public void Lease()
    {
        using var lease = _pool.Lease();
        GC.KeepAlive(lease.Value);
    }
}

[MemoryDiagnoser]
public class ParserBenchmarks
{
    private readonly RedisParser _parser = new();
    private readonly byte[] _data = System.Text.Encoding.ASCII.GetBytes("+" + new string('a', 20000) + "\r\n");

    [Params(1, 1024, 32768)] public int ChunkSize { get; set; }

    [Benchmark]
    public RedisParseResult Parse()
    {
        _parser.Reset();
        RedisParseResult result = RedisParseResult.NeedMoreData;
        for (int i = 0; i < _data.Length; i += ChunkSize)
        {
            _parser.Feed(_data.AsSpan(i, Math.Min(ChunkSize, _data.Length - i)));
            result = _parser.TryParse(out _);
        }
        return result;
    }
}

[MemoryDiagnoser]
public class TimerBenchmarks
{
    [Params(10000, 100000, 1000000)] public int Count { get; set; }
    private static readonly Action Callback = static () => { };

    [Benchmark]
    public int ScheduleAndFire()
    {
        var wheel = new TimerWheel(0, 10);
        for (int i = 0; i < Count; i++) wheel.Schedule(10 + i % 1000, Callback);
        return wheel.Advance(1020);
    }
}

[MemoryDiagnoser]
public class MpmcBenchmarks
{
    [Params(2, 4)] public int Workers { get; set; }
    private const int Items = 10000;

    [Benchmark]
    public void BoundedQueue()
    {
        var queue = new LockFreeQueue<int>(1024);
        Run(value => queue.TryEnqueue(value), () => queue.TryDequeue(out _));
    }

    [Benchmark(Baseline = true)]
    public void StandardQueue()
    {
        var queue = new ConcurrentQueue<int>();
        Run(value => { queue.Enqueue(value); return true; }, () => queue.TryDequeue(out _));
    }

    private void Run(Func<int, bool> enqueue, Func<bool> dequeue)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var tasks = new List<Task>();
        for (int i = 0; i < Workers; i++)
        {
            tasks.Add(Task.Factory.StartNew(() => { for (int j = 0; j < Items; j++) while (!enqueue(j)) { timeout.Token.ThrowIfCancellationRequested(); Thread.Yield(); } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            tasks.Add(Task.Factory.StartNew(() => { for (int j = 0; j < Items; j++) while (!dequeue()) { timeout.Token.ThrowIfCancellationRequested(); Thread.Yield(); } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        }
        Task.WhenAll(tasks).GetAwaiter().GetResult();
    }
}
