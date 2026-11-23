// HeroStatsPackets.cs : 내 영웅의 능력치 통지 패킷(영웅 정보 창용). Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 전투력(2043) 다음인 2044를 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class HeroStatsPacketType
{
    /// <summary>Zone -> Client: 내 영웅의 능력치(본인에게). 입장 때와 레벨 업 때 보낸다.</summary>
    public const ushort Notify = 2044;
}

/// <summary>
/// 내 영웅의 능력치. 레벨 배율이 적용된 기본 능력치이며 상태 효과(버프/디버프)는 들어 있지 않다(전투력 계산과 같은 기준).
/// 공격 속도는 공격 간격(ms)으로 보낸다. 현재 체력/MP는 ZcStatNotify/ZcHealNotify 가 따로 알린다.
/// [헤더 4][maxHp i32][maxMp i32][attack i32][defense i32][hpRegen i32][mpRegen i32][attackIntervalMs u32][attackRange f32][speed f32]
/// </summary>
public struct ZcHeroStatsNotify : IPacket
{
    public const int Size = 40;
    static int IPacket.PacketSize => Size;
    public int MaxHp;
    public int MaxMp;
    public int Attack;
    public int Defense;
    public int HpRegen;
    public int MpRegen;
    public uint AttackIntervalMs;
    public float AttackRange;
    public float Speed;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, HeroStatsPacketType.Notify);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(4), MaxHp);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(8), MaxMp);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(12), Attack);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(16), Defense);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(20), HpRegen);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(24), MpRegen);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(28), AttackIntervalMs);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(32), AttackRange);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(36), Speed);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcHeroStatsNotify v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new ZcHeroStatsNotify
        {
            MaxHp = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(4)),
            MaxMp = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(8)),
            Attack = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(12)),
            Defense = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(16)),
            HpRegen = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(20)),
            MpRegen = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(24)),
            AttackIntervalMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
            AttackRange = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(32)),
            Speed = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(36)),
        };
        return true;
    }
}
