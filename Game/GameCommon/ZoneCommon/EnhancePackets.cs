// EnhancePackets.cs : 장비 강화/승급 요청, 결과, 현황 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 2103~2108(성장 2099~2102 다음). Gateway는 2000 이상을 해석하지 않고 중계한다. 클라이언트의 GameViewer/Core/Protocol/EnhancePacket.cs 가 같은 레이아웃을 쓴다.
// 서버가 비용 확인, 굴림, 반영, 저장을 모두 한다. 클라이언트는 "이 부위를 강화(보호권 사용 여부)" 또는 "이 부위/종류를 승급"만 보낸다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class EnhancePacketType
{
    /// <summary>Client -> Zone: 강화 현황 요청(내용 없음).</summary>
    public const ushort StateReq = 2103;
    /// <summary>Zone -> Client: 부위 6칸의 강화 레벨과 연속 실패 횟수.</summary>
    public const ushort StateNotify = 2104;
    /// <summary>Client -> Zone: 부위 강화 요청.</summary>
    public const ushort Req = 2105;
    /// <summary>Zone -> Client: 강화 결과.</summary>
    public const ushort Res = 2106;
    /// <summary>Client -> Zone: 승급 요청.</summary>
    public const ushort UpgradeReq = 2107;
    /// <summary>Zone -> Client: 승급 결과.</summary>
    public const ushort UpgradeRes = 2108;
}

/// <summary>강화 결과 코드. 값은 와이어 계약이다.</summary>
public enum EnhanceResult : byte
{
    Ok = 0,             // 시도했다(성공 여부는 결과의 Success)
    Unknown = 1,        // 표가 꺼짐, 없는 부위
    Dead = 2,
    MaxLevel = 3,       // 이미 최대 레벨
    NoStone = 4,        // 강화석 부족
    NoGold = 5,         // 골드 부족
    NoProtect = 6,      // 보호권을 쓰겠다고 했는데 없다(또는 이 단계는 보호가 필요 없다/쓸 수 없다)
    NotOwned = 7,       // 그 부위에 갖고 있는 장비가 없다
}

/// <summary>승급 결과 코드. 값은 와이어 계약이다.</summary>
public enum UpgradeResult : byte
{
    Ok = 0,
    Unknown = 1,        // 표가 꺼짐, 없는 부위/종류, 목표 단계 없음
    Dead = 2,
    NeedLower = 3,      // 한 단계 아래 장비가 없다
    AlreadyOwned = 4,   // 이미 갖고 있다
    NoPiece = 5,        // 조각 부족
    NoGold = 6,         // 골드 부족
}

/// <summary>강화 현황 요청(내용 없음). [헤더 4]</summary>
public struct ZcEnhanceStateReq : IPacket
{
    public const int Size = 4;
    public static int PacketSize => Size;
    public readonly int Write(Span<byte> p) { PacketIO.WriteHeader(p, Size, EnhancePacketType.StateReq); return Size; }
    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEnhanceStateReq v) { v = default; return p.Length >= Size; }
}

/// <summary>강화 현황. [헤더 4][레벨 u8 x6][연속 실패 u8 x6][pad 4]. 부위 순서는 무기/갑옷/투구/신발/장갑/장신구.</summary>
public struct ZcEnhanceNotify : IPacket
{
    public const int Size = 20;
    public const int Slots = 6;

    public byte[] Levels;
    public byte[] Streaks;

    public static int PacketSize => Size;

    public static ZcEnhanceNotify Create() => new ZcEnhanceNotify { Levels = new byte[Slots], Streaks = new byte[Slots] };

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EnhancePacketType.StateNotify);
        p.Slice(4, Size - 4).Clear();
        for (int i = 0; i < Slots; ++i)
        {
            p[4 + i] = Levels != null && i < Levels.Length ? Levels[i] : (byte)0;
            p[10 + i] = Streaks != null && i < Streaks.Length ? Streaks[i] : (byte)0;
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEnhanceNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = Create();
        for (int i = 0; i < Slots; ++i)
        {
            v.Levels[i] = p[4 + i];
            v.Streaks[i] = p[10 + i];
        }
        return true;
    }
}

/// <summary>강화 요청. [헤더 4][slot u8][protect u8][pad 2]. protect 1 이면 실패해도 레벨이 내려가지 않게 보호권을 쓴다(실제로 내려갈 때만 소모).</summary>
public struct ZcEnhanceReq : IPacket
{
    public const int Size = 8;

    public byte Slot;
    public byte Protect;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EnhancePacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Slot; p[5] = Protect;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEnhanceReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcEnhanceReq { Slot = p[4], Protect = p[5] };
        return true;
    }
}

/// <summary>
/// 강화 결과. [헤더 4][result u8][success u8][slot u8][level u8][streak u8][fell u8][protectUsed u8][pad u8][rate u16][pad 2].
/// level/streak 은 처리 뒤 값이고 rate 는 이번 시도에 쓴 성공률(천분율)이다. result 가 Ok 가 아니면 success/fell/protectUsed 는 0 이고 level/streak 은 현재 값이다.
/// </summary>
public struct ZcEnhanceRes : IPacket
{
    public const int Size = 16;

    public byte Result, Success, Slot, Level, Streak, Fell, ProtectUsed;
    public ushort Rate;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EnhancePacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = Success; p[6] = Slot; p[7] = Level; p[8] = Streak; p[9] = Fell; p[10] = ProtectUsed;
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(12), Rate);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcEnhanceRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcEnhanceRes { Result = p[4], Success = p[5], Slot = p[6], Level = p[7], Streak = p[8], Fell = p[9], ProtectUsed = p[10], Rate = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>승급 요청. [헤더 4][category u8][index u8][pad 2]. category 1 = 장비(index 부위 0~4), 2 = 장신구(index 종류 0~5). 목표 단계는 갖고 있는 가장 높은 단계의 다음이다.</summary>
public struct ZcUpgradeReq : IPacket
{
    public const int Size = 8;

    public byte Category, Index;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EnhancePacketType.UpgradeReq);
        p.Slice(4, Size - 4).Clear();
        p[4] = Category; p[5] = Index;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcUpgradeReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcUpgradeReq { Category = p[4], Index = p[5] };
        return true;
    }
}

/// <summary>승급 결과. [헤더 4][result u8][category u8][index u8][tier u8]. tier 는 승급한(또는 시도한) 목표 단계다.</summary>
public struct ZcUpgradeRes : IPacket
{
    public const int Size = 8;

    public byte Result, Category, Index, Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, EnhancePacketType.UpgradeRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = Category; p[6] = Index; p[7] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcUpgradeRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcUpgradeRes { Result = p[4], Category = p[5], Index = p[6], Tier = p[7] };
        return true;
    }
}
