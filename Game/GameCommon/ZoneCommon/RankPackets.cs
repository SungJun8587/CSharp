// RankPackets.cs : 계급(공적치, 진급) 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 NPC(2066~2067) 다음인 2068~2070을 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 계급표(Rank.json)는 서버와 클라이언트가 같이 읽는다. 서버가 판정하는 것은 "진급"뿐이고, 공적치는 서버가 처치로 쌓아 알려 준다.
// 다른 플레이어의 계급은 이름 통지(ZcPlayerNameNotify)에 실려 간다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class RankPacketType
{
    /// <summary>Zone -> Client: 내 계급과 공적치(입장 때, 공적치가 쌓일 때, 진급 때).</summary>
    public const ushort Notify = 2068;

    /// <summary>Client -> Zone: NPC 에게 진급 심사 요청.</summary>
    public const ushort PromoteReq = 2069;

    /// <summary>Zone -> Client: 진급 결과(본인에게).</summary>
    public const ushort PromoteRes = 2070;
}

public enum RankPromoteResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 NPC 이거나 이 존의 진급 NPC 가 아니다(또는 계급 표가 없다)
    TooFar = 2,         // NPC 에게서 너무 멀다
    Dead = 3,           // 사망 중에는 받을 수 없다
    LevelTooLow = 4,    // 영웅 레벨이 모자란다
    MeritTooLow = 5,    // 공적치가 모자란다
    MaxRank = 6,        // 더 오를 계급이 없다
}

/// <summary>내 계급/공적치. [헤더 4][rank u8][pad 3][merit u32]</summary>
public struct ZcRankNotify : IPacket
{
    public const int Size = 12;

    public byte Rank;
    public uint Merit;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, RankPacketType.Notify);
        p.Slice(4, Size - 4).Clear();
        p[4] = Rank;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Merit);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcRankNotify v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcRankNotify { Rank = p[4], Merit = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)) };
        return true;
    }
}

/// <summary>진급 심사 요청. [헤더 4][npcId u32]</summary>
public struct ZcRankPromoteReq : IPacket
{
    public const int Size = 8;

    public uint NpcId;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, RankPacketType.PromoteReq);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), NpcId);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcRankPromoteReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcRankPromoteReq { NpcId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)) };
        return true;
    }
}

/// <summary>진급 결과. [헤더 4][npcId u32][result u8][rank u8][pad 2] (rank = 진급 뒤 계급, 실패하면 지금 계급)</summary>
public struct ZcRankPromoteRes : IPacket
{
    public const int Size = 12;

    public uint NpcId;
    public byte Result;
    public byte Rank;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, RankPacketType.PromoteRes);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), NpcId);
        p[8] = Result;
        p[9] = Rank;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcRankPromoteRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcRankPromoteRes { NpcId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)), Result = p[8], Rank = p[9] };
        return true;
    }
}
