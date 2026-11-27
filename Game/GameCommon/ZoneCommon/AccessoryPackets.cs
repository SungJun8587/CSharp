// AccessoryPackets.cs : 장신구 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 2081~2084이다(2080 다음). Gateway는 2000 이상을 해석하지 않고 중계한다.
// 장신구는 한 칸에 한 종류만 낀다. 이름과 효과는 서버가 판정하는 값(Accessory.json)이라 여기에는 "낀 종류/단계"와 종류별 "갖고 있는 단계"만 싣는다.
using System;
using Game.Generated;

namespace Game.ZoneCommon;

public static class AccessoryPacketType
{
    /// <summary>Zone -> Client: 내 장신구 현황(입장 때, 지급/장착 때).</summary>
    public const ushort Notify = 2081;

    /// <summary>Client -> Zone: 갖고 있는 장신구를 끼겠다는 요청(종류, 단계).</summary>
    public const ushort WearReq = 2082;

    /// <summary>Zone -> Client: 장착 요청 결과(본인에게). 성공하면 ZcAccessoryNotify 가 따로 온다.</summary>
    public const ushort WearRes = 2083;

    /// <summary>Zone -> Client: 처치 보상으로 장신구를 새로 얻었다(본인에게). 장신구 현황(ZcAccessoryNotify)이 먼저 온다.</summary>
    public const ushort GainNotify = 2084;
}

public enum AccessoryWearResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 종류/단계이거나 장신구 표가 꺼져 있다
    NotOwned = 2,       // 갖고 있지 않은 장신구
    Dead = 3,           // 사망 중에는 바꿀 수 없다
    AlreadyWorn = 4,    // 이미 끼고 있다
    InCombat = 5,       // 전투 중에는 바꿀 수 없다(마지막 전투 행동 뒤 AccessoryData.CombatLockMs 가 지나야 한다)
}

/// <summary>내 장신구 현황. [헤더 4][낀 종류 u8][낀 단계 u8, 0 = 안 낌][pad 2][갖고 있는 단계 비트 u8 x 6(종류별, 비트 1 &lt;&lt; 단계)][pad 2]</summary>
public struct ZcAccessoryNotify : IPacket
{
    public const int Size = 16;
    public const int Kinds = 6;

    public byte Kind, Tier;
    public byte O0, O1, O2, O3, O4, O5;

    public static int PacketSize => Size;

    public static ZcAccessoryNotify From(byte kind, byte tier, byte[] owned)
    {
        return new ZcAccessoryNotify
        {
            Kind = kind, Tier = tier,
            O0 = owned[0], O1 = owned[1], O2 = owned[2], O3 = owned[3], O4 = owned[4], O5 = owned[5],
        };
    }

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccessoryPacketType.Notify);
        p.Slice(4, Size - 4).Clear();
        p[4] = Kind; p[5] = Tier;
        p[8] = O0; p[9] = O1; p[10] = O2; p[11] = O3; p[12] = O4; p[13] = O5;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAccessoryNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAccessoryNotify { Kind = p[4], Tier = p[5], O0 = p[8], O1 = p[9], O2 = p[10], O3 = p[11], O4 = p[12], O5 = p[13] };
        return true;
    }
}

/// <summary>장신구 장착 요청. [헤더 4][kind u8][tier u8][pad 2]</summary>
public struct ZcAccessoryWearReq : IPacket
{
    public const int Size = 8;

    public byte Kind, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccessoryPacketType.WearReq);
        p.Slice(4, Size - 4).Clear();
        p[4] = Kind;
        p[5] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAccessoryWearReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAccessoryWearReq { Kind = p[4], Tier = p[5] };
        return true;
    }
}

/// <summary>장신구 장착 결과. [헤더 4][result u8][kind u8][tier u8][pad 1]</summary>
public struct ZcAccessoryWearRes : IPacket
{
    public const int Size = 8;

    public byte Result, Kind, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccessoryPacketType.WearRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result;
        p[5] = Kind;
        p[6] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAccessoryWearRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAccessoryWearRes { Result = p[4], Kind = p[5], Tier = p[6] };
        return true;
    }
}

/// <summary>처치 보상으로 얻은 장신구. [헤더 4][kind u8][tier u8][pad 2]</summary>
public struct ZcAccessoryGainNotify : IPacket
{
    public const int Size = 8;

    public byte Kind, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccessoryPacketType.GainNotify);
        p.Slice(4, Size - 4).Clear();
        p[4] = Kind;
        p[5] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAccessoryGainNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAccessoryGainNotify { Kind = p[4], Tier = p[5] };
        return true;
    }
}
