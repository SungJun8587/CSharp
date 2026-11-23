// CombatPowerPackets.cs : 전투력 통지 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 가방/소모품(2040~2042) 다음인 2043을 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class CombatPowerPacketType
{
    /// <summary>Zone -> Client: 내 전투력(본인에게). 입장 때와 값이 바뀔 때(레벨 업, 스킬 획득)에 보낸다.</summary>
    public const ushort Notify = 2043;
}

/// <summary>내 전투력. [헤더 4][combatPower u32]</summary>
public struct ZcCombatPowerNotify : IPacket
{
    public const int Size = 8;
    static int IPacket.PacketSize => Size;
    public uint CombatPower;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, CombatPowerPacketType.Notify);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), CombatPower);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcCombatPowerNotify v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new ZcCombatPowerNotify { CombatPower = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)) };
        return true;
    }
}
