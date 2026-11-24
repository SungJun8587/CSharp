// AdminPackets.cs : 운영/시험용 관리 패킷(클라이언트 관리 창 <-> 존). Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 상점(2051~2052) 다음인 2053~2054를 쓴다. 존의 AdminCommands 설정이 꺼져 있으면 요청은 Disabled 로 거절된다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class AdminPacketType
{
    /// <summary>Client -> Zone: 관리 명령 요청.</summary>
    public const ushort Req = 2053;

    /// <summary>Zone -> Client: 관리 명령 결과(요청자에게만).</summary>
    public const ushort Res = 2054;
}

public enum AdminOp : byte
{
    Currency = 1,       // arg = 재화 ID, value = 수량
    Item = 2,           // arg = 아이템 ID, value = 수량
    HeroLevel = 3,      // value = 레벨(지정만 의미가 있다. 더하기면 현재 레벨에 더한다), arg = 그 레벨 안의 경험치(필요량 미만으로 보정, 0 이면 처음부터)
    HeroExp = 4,        // value = 경험치(양수면 더하고 음수면 줄인다. 줄이기는 지금 레벨 안에서 0 까지만)
    PetGive = 5,        // arg = 판다 단계
    PetLevel = 6,       // arg = 판다 단계, value = 레벨(아래 16 비트) | 그 레벨 안의 경험치 << 16 (경험치는 필요량 미만으로 보정, 0 이면 value 가 곧 레벨)
    PetExp = 7,         // arg = 판다 단계(0 이면 장착한 판다), value = 경험치(양수면 더하고 음수면 줄인다. 줄이기는 지금 레벨 안에서 0 까지만)
    ShopReset = 8,      // 상점 일일 구매 기록을 지운다
}

public enum AdminResult : byte
{
    Ok = 0,
    Disabled = 1,       // 이 서버는 관리 명령을 받지 않는다
    BadArg = 2,         // 모르는 명령이거나 값이 맞지 않는다
    Unknown = 3,        // 없는 재화/판다 단계, 갖고 있지 않은 판다
    Full = 4,           // 지갑/가방에 자리가 없다
    NoEffect = 5,       // 효과가 없다(최대 레벨 등)
    Dead = 6,           // 사망 중에는 쓸 수 없다
}

/// <summary>관리 명령 요청. Set 이면 value 로 지정하고 아니면 value 를 더한다(음수 가능). [헤더 4][op u8][set u8][pad 2][arg u32][value i64]</summary>
public struct ZcAdminReq : IPacket
{
    public const int Size = 20;

    public byte Op;
    public bool Set;
    public uint Arg;
    public long Value;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AdminPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        p[5] = (byte)(Set ? 1 : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Arg);
        BinaryPrimitives.WriteInt64LittleEndian(p.Slice(12), Value);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAdminReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAdminReq { Op = p[4], Set = p[5] != 0, Arg = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Value = BinaryPrimitives.ReadInt64LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>관리 명령 결과. Value 는 바뀐 뒤의 값(재화 보유량, 아이템 수량, 영웅/판다 레벨, 경험치). [헤더 4][op u8][result u8][pad 2][value i64]</summary>
public struct ZcAdminRes : IPacket
{
    public const int Size = 16;

    public byte Op;
    public byte Result;     // AdminResult
    public long Value;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AdminPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        p[5] = Result;
        BinaryPrimitives.WriteInt64LittleEndian(p.Slice(8), Value);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAdminRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAdminRes { Op = p[4], Result = p[5], Value = BinaryPrimitives.ReadInt64LittleEndian(p.Slice(8)) };
        return true;
    }
}
