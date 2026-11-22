// Hash64.cs : 값 몇 개를 64비트로 섞는 가벼운 해시(변경 감지용). 암호용이 아니다.
using System;
using System.Runtime.CompilerServices;

namespace Core.Util;

/// <summary>
/// 값을 차례로 넣어 64비트 지문을 만든다. 같은 값을 같은 순서로 넣으면 항상 같고, 다르면 거의 항상 다르다(우연히 같을 확률은 2^-64 정도).
/// 값 목록의 길이도 함께 넣어야(Add(count)) "비어 있음"과 "0 하나"를 구별한다.
/// </summary>
public struct Hash64
{
    private ulong _h;

    public static Hash64 Create() => new Hash64 { _h = 0x9E3779B97F4A7C15UL };

    public ulong Value => _h;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(ulong v)
    {
        ulong x = (_h ^ v) * 0xFF51AFD7ED558CCDUL;
        _h = x ^ (x >> 32);
    }

    public void Add(uint v) => Add((ulong)v);
    public void Add(int v) => Add((ulong)(uint)v);
    public void Add(bool v) => Add(v ? 1UL : 0UL);
    public void Add(float v) => Add((ulong)(uint)BitConverter.SingleToInt32Bits(v));
    public void Add(double v) => Add((ulong)BitConverter.DoubleToInt64Bits(v));
}
