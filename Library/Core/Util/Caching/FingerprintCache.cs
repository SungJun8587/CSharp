// FingerprintCache.cs : "마지막으로 저장에 성공한 상태의 지문"을 키별로 기억해 바뀐 구역만 저장하게 돕는다.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Core.Util;

/// <summary>
/// 키(캐릭터 등)마다 구역(표)별 지문 배열을 기억한다. 저장하기 전에 <see cref="Changed"/> 로 어느 구역이 바뀌었는지 보고,
/// 저장이 커밋된 뒤에만 <see cref="Commit"/> 으로 새 지문을 기록한다(실패한 저장은 기록하지 않아 다음에 다시 보낸다).
/// 오래 쓰이지 않은 항목은 ttl 이 지나면 지운다(로그아웃한 캐릭터가 쌓이지 않게. 지워져도 다음 저장이 그 캐릭터를 통째로 한 번 더 쓸 뿐이다).
/// 항목이 maxEntries 를 넘으면 가장 오래된 것부터 90% 가 되도록 지운다(한꺼번에 비우지 않아 전체 재저장 부하가 몰리지 않는다).
/// 주의: 같은 키를 동시에 저장하지 않는다는 전제다(순서가 뒤바뀌어 기록되면 건너뛰면 안 되는 저장을 건너뛸 수 있다).
/// DB 를 이 프로세스 밖에서 고쳤다면 <see cref="Clear"/> 나 <see cref="Remove"/> 로 비워 다음 저장이 다시 쓰게 한다.
/// </summary>
public sealed class FingerprintCache<TKey> where TKey : notnull
{
    private sealed class Entry
    {
        public ulong[] Hashes = Array.Empty<ulong>();
        public long LastUsedMs;
    }

    private readonly ConcurrentDictionary<TKey, Entry> _map = new ConcurrentDictionary<TKey, Entry>();
    private readonly int _sections;
    private readonly int _maxEntries;
    private readonly long _ttlMs;
    private readonly Func<long> _clock;
    private int _count;                    // ConcurrentDictionary.Count 는 모든 잠금을 잡아 비싸므로 따로 센다(대략 값)
    private long _lastSweepMs;
    private int _sweeping;

    /// <param name="sections">구역 수(1~32).</param>
    /// <param name="maxEntries">항목 수 상한.</param>
    /// <param name="ttlMs">이 시간(ms) 동안 쓰이지 않은 항목은 지운다. 0 이하면 시간으로는 지우지 않는다.</param>
    /// <param name="clock">단조 시계(ms). null 이면 TimeUtil.MonotonicNowMillis.</param>
    public FingerprintCache(int sections, int maxEntries = 200_000, long ttlMs = 30 * 60_000, Func<long>? clock = null)
    {
        if (sections < 1 || sections > 32) throw new ArgumentOutOfRangeException(nameof(sections));
        if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        _sections = sections;
        _maxEntries = maxEntries;
        _ttlMs = ttlMs;
        _clock = clock ?? TimeUtil.MonotonicNowMillis;
        _lastSweepMs = _clock();
    }

    public int Count => Volatile.Read(ref _count);

    /// <summary>바뀐 구역을 비트로 돌려준다(구역 i 가 바뀌었으면 1u &lt;&lt; i). 기록이 없으면 모든 구역이 바뀐 것이다. 바뀐 것이 없으면 항목의 사용 시각을 갱신한다(접속 중인 캐릭터가 지워지지 않게).</summary>
    public uint Changed(TKey key, ulong[] hashes)
    {
        if (hashes.Length != _sections) throw new ArgumentException("expected " + _sections + " hashes", nameof(hashes));
        uint all = _sections == 32 ? uint.MaxValue : (1u << _sections) - 1;
        if (!_map.TryGetValue(key, out Entry? e))
            return all;
        ulong[] last = e.Hashes;
        uint mask = 0;
        for (int i = 0; i < _sections; ++i)
            if (last[i] != hashes[i])
                mask |= 1u << i;
        if (mask == 0)
            Volatile.Write(ref e.LastUsedMs, _clock());
        return mask;
    }

    /// <summary>저장이 커밋됐을 때 지문을 기록한다(복사해 둔다).</summary>
    public void Commit(TKey key, ulong[] hashes)
    {
        if (hashes.Length != _sections) throw new ArgumentException("expected " + _sections + " hashes", nameof(hashes));
        long now = _clock();
        Entry e = new Entry { Hashes = (ulong[])hashes.Clone(), LastUsedMs = now };
        bool added = false;
        _map.AddOrUpdate(key, _ => { added = true; return e; }, (_, _) => { added = false; return e; });       // 지우기와 겹쳐도 개수가 어긋나지 않게 추가 여부를 한 번에 판정한다
        if (added)
            Interlocked.Increment(ref _count);

        if (Volatile.Read(ref _count) > _maxEntries || (_ttlMs > 0 && now - Volatile.Read(ref _lastSweepMs) >= Math.Max(1, _ttlMs / 4)))
            Sweep(now);
    }

    /// <summary>오래된 항목을 지운다. 동시에 한 스레드만 돈다.</summary>
    private void Sweep(long now)
    {
        if (Interlocked.CompareExchange(ref _sweeping, 1, 0) != 0)
            return;
        try
        {
            Volatile.Write(ref _lastSweepMs, now);
            if (_ttlMs > 0)
                foreach (KeyValuePair<TKey, Entry> kv in _map)
                    if (now - Volatile.Read(ref kv.Value.LastUsedMs) >= _ttlMs && _map.TryRemove(kv.Key, out _))
                        Interlocked.Decrement(ref _count);

            if (Volatile.Read(ref _count) > _maxEntries)
            {
                List<KeyValuePair<TKey, long>> all = new List<KeyValuePair<TKey, long>>(_map.Count);
                foreach (KeyValuePair<TKey, Entry> kv in _map)
                    all.Add(new KeyValuePair<TKey, long>(kv.Key, Volatile.Read(ref kv.Value.LastUsedMs)));
                all.Sort((a, b) => a.Value.CompareTo(b.Value));
                int target = (int)((long)_maxEntries * 9 / 10);
                for (int i = 0; i < all.Count && Volatile.Read(ref _count) > target; ++i)
                    if (_map.TryRemove(all[i].Key, out _))
                        Interlocked.Decrement(ref _count);
            }
        }
        finally
        {
            Volatile.Write(ref _sweeping, 0);
        }
    }

    public void Remove(TKey key)
    {
        if (_map.TryRemove(key, out _))
            Interlocked.Decrement(ref _count);
    }

    public void Clear()
    {
        _map.Clear();
        Volatile.Write(ref _count, 0);
    }
}
