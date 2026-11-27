// EquipPackets.cs : 장비 현황 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 2077~2080이다(2076 다음). Gateway는 2000 이상을 해석하지 않고 중계한다.
// 장비 이름과 보너스는 서버가 판정하는 값이라 여기에는 부위별 "입은 단계"와 "갖고 있는 단계"만 싣는다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class EquipPacketType
{
    /// <summary>Zone -> Client: 내 장비 현황(입장 때, 지급/장착/해제 때).</summary>
    public const ushort Notify = 2077;

    /// <summary>Client -> Zone: 갖고 있는 장비를 입겠다는 요청(부위, 단계).</summary>
    public const ushort WearReq = 2078;

    /// <summary>Zone -> Client: 장착 요청 결과(본인에게). 성공하면 ZcEquipNotify 가 따로 온다.</summary>
    public const ushort WearRes = 2079;

    /// <summary>Zone -> Client: 처치 보상으로 장비를 새로 얻었다(본인에게). 장비 현황(ZcEquipNotify)이 먼저 온다.</summary>
    public const ushort GainNotify = 2080;
}

public enum EquipWearResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 부위/단계이거나 장비 표가 꺼져 있다
    NotOwned = 2,       // 갖고 있지 않은 장비
    Dead = 3,           // 사망 중에는 바꿀 수 없다
    AlreadyWorn = 4,    // 이미 입고 있다
}

/// <summary>내 장비 현황. [헤더 4][입은 단계 u8 x 5][pad 3][갖고 있는 단계 비트 u8 x 5(비트 1 &lt;&lt; 단계)][pad 3]</summary>
public struct ZcEquipNotify : IPacket
{
    public const int Size = 20;
    public const int Slots = 5;

    public byte E0, E1, E2, E3, E4;
    public byte O0, O1, O2, O3, O4;

    public static int PacketSize => Size;

    public static ZcEquipNotify From(byte[] equip, byte[] owned)
    {
        return new ZcEquipNotify
        {
            E0 = equip[0], E1 = equip[1], E2 = equip[2], E3 = equip[3], E4 = equip[4],
            O0 = owned[0], O1 = owned[1], O2 = owned[2], O3 = owned[3], O4 = owned[4],
        };
    }

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EquipPacketType.Notify);
        p.Slice(4, Size - 4).Clear();
        p[4] = E0; p[5] = E1; p[6] = E2; p[7] = E3; p[8] = E4;
        p[12] = O0; p[13] = O1; p[14] = O2; p[15] = O3; p[16] = O4;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEquipNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcEquipNotify { E0 = p[4], E1 = p[5], E2 = p[6], E3 = p[7], E4 = p[8], O0 = p[12], O1 = p[13], O2 = p[14], O3 = p[15], O4 = p[16] };
        return true;
    }
}

/// <summary>장비 장착 요청. [헤더 4][slot u8][tier u8][pad 2]</summary>
public struct ZcEquipWearReq : IPacket
{
    public const int Size = 8;

    public byte Slot, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EquipPacketType.WearReq);
        p.Slice(4, Size - 4).Clear();
        p[4] = Slot;
        p[5] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEquipWearReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcEquipWearReq { Slot = p[4], Tier = p[5] };
        return true;
    }
}

/// <summary>장비 장착 결과. [헤더 4][result u8][slot u8][tier u8][pad 1]</summary>
public struct ZcEquipWearRes : IPacket
{
    public const int Size = 8;

    public byte Result, Slot, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EquipPacketType.WearRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result;
        p[5] = Slot;
        p[6] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEquipWearRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcEquipWearRes { Result = p[4], Slot = p[5], Tier = p[6] };
        return true;
    }
}

/// <summary>처치 보상으로 얻은 장비. [헤더 4][slot u8][tier u8][pad 2]</summary>
public struct ZcEquipGainNotify : IPacket
{
    public const int Size = 8;

    public byte Slot, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EquipPacketType.GainNotify);
        p.Slice(4, Size - 4).Clear();
        p[4] = Slot;
        p[5] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEquipGainNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcEquipGainNotify { Slot = p[4], Tier = p[5] };
        return true;
    }
}
