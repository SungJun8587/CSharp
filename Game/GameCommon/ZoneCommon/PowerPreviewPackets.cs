// PowerPreviewPackets.cs : 전투력 미리보기 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 전투력 시험(2071~2072) 다음인 2073~2074를 쓴다.
// 요청은 "무엇을 바꾸면 전투력이 얼마나 달라지는지"를 묻는다. 읽기 전용이고 내 캐릭터만 대상이라 관리 명령(AdminCommands)과 무관하게 항상 처리한다.
// 지금은 판다만 있다(Kind.Pets): 가진 판다마다 "장착하면", "한 레벨 오르면" 달라지는 전투력을 한 번에 돌려준다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class PowerPreviewPacketType
{
    /// <summary>Client -> Zone: 전투력 미리보기 요청.</summary>
    public const ushort Req = 2073;

    /// <summary>Zone -> Client: 전투력 미리보기 결과(요청자에게만).</summary>
    public const ushort Res = 2074;
}

public enum PowerPreviewKind : byte
{
    Pets = 1,       // 가진 판다마다 장착/레벨 업 때의 전투력 변화
}

public enum PowerPreviewResult : byte
{
    Ok = 0,
    BadKind = 1,    // 모르는 종류
    Unknown = 2,    // 영웅을 찾을 수 없거나 판다 표가 꺼져 있다
}

/// <summary>전투력 미리보기 요청. [헤더 4][kind u8][pad 3]</summary>
public struct ZcPowerPreviewReq : IPacket
{
    public const int Size = 8;
    static int IPacket.PacketSize => Size;

    public byte Kind;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PowerPreviewPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Kind;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPowerPreviewReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPowerPreviewReq { Kind = p[4] };
        return true;
    }
}

/// <summary>한 판다의 미리보기. EquipDelta = 이 판다를 지금 장착하면, LevelDelta = 이 판다를 장착한 채 한 레벨 오르면 달라지는 전투력(지금 값과의 차이, 음수 가능).</summary>
public struct PowerPreviewPet
{
    public const int Size = 12;
    public const byte FlagMaxLevel = 1;     // 최대 레벨이라 오를 레벨이 없다(LevelDelta = EquipDelta)

    public byte Tier, Flags;
    public int EquipDelta, LevelDelta;
}

/// <summary>
/// 전투력 미리보기 결과. 실패(Result != Ok)면 나머지는 0 이다.
/// [헤더 4][result u8][kind u8][count u8][pad 1][current u32][(tier u8, flags u8, pad 2, equipDelta i32, levelDelta i32) x MaxEntries]
/// current 는 같은 계산으로 낸 지금 전투력이라 영웅이 받은 전투력과 같다.
/// </summary>
public struct ZcPowerPreviewRes : IPacket
{
    public const int MaxEntries = PlayerState.MaxPets;
    public const int Size = 12 + MaxEntries * PowerPreviewPet.Size;
    static int IPacket.PacketSize => Size;

    public byte Result, Kind, Count;
    public uint Current;
    public PowerPreviewPet[]? Pets;         // Count 개만 쓴다(null 이면 0개)

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PowerPreviewPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        int n = Pets == null ? 0 : Math.Min(Math.Min((int)Count, Pets.Length), MaxEntries);
        p[4] = Result; p[5] = Kind; p[6] = (byte)n;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Current);
        for (int i = 0; i < n; ++i)
        {
            Span<byte> e = p.Slice(12 + i * PowerPreviewPet.Size, PowerPreviewPet.Size);
            e[0] = Pets![i].Tier; e[1] = Pets[i].Flags;
            BinaryPrimitives.WriteInt32LittleEndian(e.Slice(4), Pets[i].EquipDelta);
            BinaryPrimitives.WriteInt32LittleEndian(e.Slice(8), Pets[i].LevelDelta);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPowerPreviewRes v)
    {
        v = default;
        if (p.Length < Size || p[6] > MaxEntries)
            return false;
        v = new ZcPowerPreviewRes { Result = p[4], Kind = p[5], Count = p[6], Current = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)) };
        v.Pets = new PowerPreviewPet[v.Count];
        for (int i = 0; i < v.Count; ++i)
        {
            ReadOnlySpan<byte> e = p.Slice(12 + i * PowerPreviewPet.Size, PowerPreviewPet.Size);
            v.Pets[i] = new PowerPreviewPet { Tier = e[0], Flags = e[1], EquipDelta = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(4)), LevelDelta = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(8)) };
        }
        return true;
    }
}
