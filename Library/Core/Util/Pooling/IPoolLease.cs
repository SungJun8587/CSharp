using System;
using System.Threading;

namespace Core.Util;

/// <summary>풀에서 빌린 객체의 단일 소유권. Dispose 이후 Value 접근은 금지된다.</summary>
public interface IPoolLease<out T> : IDisposable where T : class
{
    T Value { get; }
}

// 별도 객체나 델리게이트 할당 없이 기존 Lease 구현의 원자적 반환 규칙을 공유한다.
internal static class PoolLease
{
    internal static T Get<T>(ref T? value, string owner) where T : class => Volatile.Read(ref value) ?? throw new ObjectDisposedException(owner);
    internal static T? Take<T>(ref T? value) where T : class => Interlocked.Exchange(ref value, null);
}
