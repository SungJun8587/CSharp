// NpcPackets.cs : NPC 선물 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 우편(2060~2065) 다음인 2066~2067을 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// NPC 의 위치와 대사는 데이터(Npc.json)에 있고 클라이언트도 같은 표를 읽는다. 서버가 판정하는 것은 "선물 받기"뿐이다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class NpcPacketType
{
    /// <summary>Client -> Zone: NPC 에게 선물(판다) 받기 요청.</summary>
    public const ushort GiftReq = 2066;

    /// <summary>Zone -> Client: 선물 받기 결과(본인에게).</summary>
    public const ushort GiftRes = 2067;
}

public enum NpcGiftResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 NPC 이거나 이 존의 NPC 가 아니다(또는 줄 선물이 없다)
    TooFar = 2,         // NPC 에게서 너무 멀다
    Dead = 3,           // 사망 중에는 받을 수 없다
    LevelTooLow = 4,    // 영웅 레벨이 모자란다
    AlreadyOwned = 5,   // 이미 갖고 있다
}

/// <summary>NPC 선물 받기 요청. [헤더 4][npcId u32]</summary>
public struct ZcNpcGiftReq : IPacket
{
    public const int Size = 8;

    public uint NpcId;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, NpcPacketType.GiftReq);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), NpcId);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcNpcGiftReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcNpcGiftReq { NpcId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)) };
        return true;
    }
}

/// <summary>NPC 선물 받기 결과. [헤더 4][npcId u32][result u8][tier u8][pad 2] (tier = 받은 판다 단계, 실패하면 0)</summary>
public struct ZcNpcGiftRes : IPacket
{
    public const int Size = 12;

    public uint NpcId;
    public byte Result;
    public byte Tier;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, NpcPacketType.GiftRes);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), NpcId);
        p[8] = Result;
        p[9] = Tier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcNpcGiftRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcNpcGiftRes { NpcId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)), Result = p[8], Tier = p[9] };
        return true;
    }
}
