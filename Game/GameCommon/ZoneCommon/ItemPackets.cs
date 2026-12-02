// ItemPackets.cs : 가방/소모품 사용 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 스킬북(2036~2039) 다음인 2040~2042를 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class ItemPacketType
{
    /// <summary>Client -> Zone: 소모품 사용 요청.</summary>
    public const ushort UseReq = 2040;

    /// <summary>Zone -> Client: 사용 결과(본인에게).</summary>
    public const ushort UseRes = 2041;

    /// <summary>Zone -> Client: 가방 전체 현황(입장 때 본인에게).</summary>
    public const ushort Inventory = 2042;
}

public enum ItemUseResult : byte
{
    Ok = 0,
    NotUsable = 1,      // 사용할 수 있는 아이템이 아니다 (정의 없음)
    NotOwned = 2,       // 가지고 있지 않다
    Cooldown = 3,       // 재사용 대기 중
    Dead = 4,           // 사망 중에는 쓸 수 없다
    NoEffect = 5,       // 지금은 효과가 없다 (체력/MP가 가득 차 있고 거는 상태 효과도 없음)
}

/// <summary>소모품 사용 요청. [헤더 4][itemId u32]</summary>
public struct ZcItemUseReq : IPacket
{
    public const int Size = 8;
    static int IPacket.PacketSize => Size;
    public uint ItemId;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ItemPacketType.UseReq);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), ItemId);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcItemUseReq v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new ZcItemUseReq { ItemId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)) };
        return true;
    }
}

/// <summary>
/// 소모품 사용 결과(본인에게). 성공이면 remaining 은 사용 뒤 보유 수량이고 cooldownMs 는 이 아이템이 속한 재사용 대기 시간이다.
/// Cooldown 으로 거부됐으면 cooldownMs 는 남은 시간이다. 그 밖의 거부에서는 remaining 이 현재 보유 수량, cooldownMs 는 0이다.
/// [헤더 4][result u8][pad 3][itemId u32][remaining u32][cooldownGroup u32][cooldownMs u32]
/// </summary>
public struct ZcItemUseResNotify : IPacket
{
    public const int Size = 24;
    static int IPacket.PacketSize => Size;
    public byte Result;
    public uint ItemId;
    public uint Remaining;
    public uint CooldownGroup;      // 0이면 그룹 없음(이 아이템만 대기)
    public uint CooldownMs;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ItemPacketType.UseRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), ItemId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Remaining);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), CooldownGroup);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(20), CooldownMs);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcItemUseResNotify v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new ZcItemUseResNotify
        {
            Result = p[4],
            ItemId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            Remaining = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            CooldownGroup = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
            CooldownMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20)),
        };
        return true;
    }
}

/// <summary>가방 전체 현황. 아이템 종류마다 (itemId, count). [헤더 4][count u8][bagStep u8][pad 2][(itemId u32, count u32) x MaxEntries]. bagStep 은 가방 확장 단계(칸 수 = BagRules.SlotsAt)다.</summary>
public struct ZcInventoryNotify : IPacket
{
    public const int MaxEntries = (int)GameConsts.MaxInventorySlots + PlayerState.NoSlotReserve;
    public const int Size = 8 + MaxEntries * 8;
    static int IPacket.PacketSize => Size;

    public int Count;
    public byte BagStep;
    public uint[] ItemIds;          // Count 개
    public uint[] Counts;           // Count 개

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ItemPacketType.Inventory);
        p.Slice(4, Size - 4).Clear();
        int n = Math.Min(Count, MaxEntries);
        p[4] = (byte)n;
        p[5] = BagStep;
        for (int i = 0; i < n; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8 + i * 8), ItemIds[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12 + i * 8), Counts[i]);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcInventoryNotify v)
    {
        v = default;
        if (p.Length < Size || p[4] > MaxEntries)
            return false;
        int n = p[4];
        v.Count = n;
        v.BagStep = p[5];
        v.ItemIds = new uint[n];
        v.Counts = new uint[n];
        for (int i = 0; i < n; ++i)
        {
            v.ItemIds[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8 + i * 8));
            v.Counts[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12 + i * 8));
        }
        return true;
    }
}
