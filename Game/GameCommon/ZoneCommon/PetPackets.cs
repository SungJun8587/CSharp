// PetPackets.cs : 판다 펫 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 영웅 능력치(2044) 다음인 2045~2050을 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class PetPacketType
{
    /// <summary>Zone -> Client: 내 판다 펫 보유 현황(입장 때, 얻거나 장착을 바꿀 때 본인에게).</summary>
    public const ushort Notify = 2045;

    /// <summary>Client -> Zone: 판다 장착/해제 요청.</summary>
    public const ushort EquipReq = 2046;

    /// <summary>Client -> Zone: 판다 구매 요청.</summary>
    public const ushort BuyReq = 2047;

    /// <summary>Zone -> Client: 구매/장착 요청의 결과(본인에게).</summary>
    public const ushort Result = 2048;

    /// <summary>Zone -> Client: 판다가 지면의 먹이(대나무)를 먹고 경험치를 얻었다(본인에게).</summary>
    public const ushort FeedNotify = 2049;

    /// <summary>Zone -> Client: 판다가 몬스터를 공격했다(주변 플레이어에게). 피해는 일반 피해 통지(ZcDamageNotify)가 따로 나간다.</summary>
    public const ushort AttackNotify = 2050;
}

public enum PetOp : byte
{
    Buy = 1,
    Equip = 2,
}

public enum PetOpResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 단계다(또는 펫 시스템이 꺼져 있다)
    NotOwned = 2,       // 갖고 있지 않은 판다는 장착할 수 없다
    AlreadyOwned = 3,   // 이미 갖고 있다
    LevelTooLow = 4,    // 영웅 레벨이 모자란다
    NotEnough = 5,      // 재화가 모자란다
    NotForSale = 6,     // 레벨이 되면 자동 지급되는 단계라 살 수 없다
    PaidOnly = 7,       // 유료 재화 단계는 존 서버가 아니라 결제 서버를 거쳐야 한다
    Dead = 8,           // 사망 중에는 바꿀 수 없다
}

/// <summary>
/// 내 판다 펫 보유 현황. 가진 판다마다 단계, 레벨, 경험치와 다음 레벨까지 필요한 경험치(최대 레벨이면 0)를 담는다.
/// [헤더 4][equipped u8][count u8][pad 2][(tier u8, level u8, pad u16, exp u32, expToNext u32) x MaxEntries]
/// </summary>
public struct ZcPetNotify : IPacket
{
    public const int MaxEntries = PlayerState.MaxPets;
    public const int Size = 8 + MaxEntries * 12;

    public byte Equipped;               // 장착한 단계(0이면 없음)
    public int Count;
    public byte[] Tiers;                // Count 개
    public byte[] Levels;
    public uint[] Exps;
    public uint[] ExpToNexts;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PetPacketType.Notify);
        p.Slice(4, Size - 4).Clear();
        int n = Math.Min(Count, MaxEntries);
        p[4] = Equipped;
        p[5] = (byte)n;
        for (int i = 0; i < n; ++i)
        {
            int o = 8 + i * 12;
            p[o] = Tiers[i];
            p[o + 1] = Levels[i];
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), Exps[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 8), ExpToNexts[i]);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPetNotify v)
    {
        v = default;
        if (p.Length < Size || p[5] > MaxEntries)
            return false;
        int n = p[5];
        v = new ZcPetNotify { Equipped = p[4], Count = n, Tiers = new byte[n], Levels = new byte[n], Exps = new uint[n], ExpToNexts = new uint[n] };
        for (int i = 0; i < n; ++i)
        {
            int o = 8 + i * 12;
            v.Tiers[i] = p[o];
            v.Levels[i] = p[o + 1];
            v.Exps[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 4));
            v.ExpToNexts[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 8));
        }
        return true;
    }
}

/// <summary>판다 장착/해제 요청. [헤더 4][tier u8][pad 3] (tier 0이면 해제)</summary>
public struct ZcPetEquipReq : IPacket
{
    public const int Size = 8;

    public byte Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PetPacketType.EquipReq);
        p.Slice(4, Size - 4).Clear();
        p[4] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPetEquipReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPetEquipReq { Tier = p[4] };
        return true;
    }
}

/// <summary>판다 구매 요청. [헤더 4][tier u8][pad 3]</summary>
public struct ZcPetBuyReq : IPacket
{
    public const int Size = 8;

    public byte Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PetPacketType.BuyReq);
        p.Slice(4, Size - 4).Clear();
        p[4] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPetBuyReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPetBuyReq { Tier = p[4] };
        return true;
    }
}

/// <summary>구매/장착 요청의 결과. [헤더 4][op u8][result u8][tier u8][pad 1]</summary>
public struct ZcPetResNotify : IPacket
{
    public const int Size = 8;

    public byte Op;             // PetOp
    public byte Result;         // PetOpResult
    public byte Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PetPacketType.Result);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        p[5] = Result;
        p[6] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPetResNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPetResNotify { Op = p[4], Result = p[5], Tier = p[6] };
        return true;
    }
}

/// <summary>
/// 판다가 먹이를 먹었다. 서버는 이 시점에 먹이를 지면에서 치우고 경험치를 이미 반영했다. 클라이언트는 (X, Y)의 먹이까지 판다가 달려가 ArriveMs 뒤에 먹는 모습을 그린다.
/// [헤더 4][foodEntityId u64][itemId u32][tier u8][flags u8][level u16][gained u32][exp u32][expToNext u32][x f32][y f32][arriveMs u32]
/// </summary>
public struct ZcPetFeedNotify : IPacket
{
    public const int Size = 44;
    public const byte FlagLevelUp = 1;      // 이번에 판다 레벨이 올랐다
    public const byte FlagMaxLevel = 2;     // 판다가 최대 레벨이 되었다(expToNext 는 0)

    public ulong FoodEntityId;              // 먹은 지면 아이템의 엔티티 ID
    public uint ItemId;
    public byte Tier;                       // 먹은 판다 단계
    public byte Flags;
    public ushort Level;                    // 먹은 뒤 판다 레벨
    public uint Gained;                     // 얻은 경험치
    public uint Exp;                        // 먹은 뒤 현재 레벨 경험치
    public uint ExpToNext;                  // 다음 레벨까지 필요한 경험치(최대 레벨이면 0)
    public float X, Y;                      // 먹이 위치
    public uint ArriveMs;                   // 판다가 먹이에 닿기까지의 시간(연출용)

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PetPacketType.FeedNotify);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), FoodEntityId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), ItemId);
        p[16] = Tier;
        p[17] = Flags;
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(18), Level);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(20), Gained);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(24), Exp);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(28), ExpToNext);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(32), X);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(36), Y);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(40), ArriveMs);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPetFeedNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPetFeedNotify
        {
            FoodEntityId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)),
            ItemId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            Tier = p[16],
            Flags = p[17],
            Level = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(18)),
            Gained = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20)),
            Exp = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(24)),
            ExpToNext = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
            X = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(32)),
            Y = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(36)),
            ArriveMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(40)),
        };
        return true;
    }
}

/// <summary>
/// 판다가 몬스터를 공격했다. 연출용이다: 서버는 이 통지 직후 영웅을 출처로 피해를 적용하고, 피해량과 체력은 ZcDamageNotify 가 알린다.
/// [헤더 4][ownerId u64][targetId u64][tier u8][pad 3][damage u32]
/// </summary>
public struct ZcPetAttackNotify : IPacket
{
    public const int Size = 28;

    public ulong OwnerId;                   // 판다 주인(영웅)의 엔티티 ID
    public ulong TargetId;                  // 공격받는 몬스터
    public byte Tier;                       // 공격한 판다 단계
    public uint Damage;                     // 방어력을 뺀 뒤 들어가는 피해(연출 참고용)

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PetPacketType.AttackNotify);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), OwnerId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), TargetId);
        p[20] = Tier;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(24), Damage);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPetAttackNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPetAttackNotify
        {
            OwnerId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)),
            TargetId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)),
            Tier = p[20],
            Damage = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(24)),
        };
        return true;
    }
}
