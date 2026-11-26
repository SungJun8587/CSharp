// PowerInfoPackets.cs : 전투력 정보 패킷(유저용 전투력 창). Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 전투력 미리보기(2073~2074) 다음인 2075~2076을 쓴다. 내 캐릭터만 읽는 읽기 전용이라 관리 명령(AdminCommands)과 무관하게 항상 처리한다.
// 응답은 지금 전투력, 출처별 전투력(기본/레벨/판다/장비/계급 단계마다 쌓은 값), 항목별 점수(공격/방어/체력/MP/회복/스킬), 지금 더 강해질 수 있는 길(전투력이 오르는 것만, 큰 순서)을 담는다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class PowerInfoPacketType
{
    /// <summary>Client -> Zone: 전투력 정보 요청.</summary>
    public const ushort Req = 2075;

    /// <summary>Zone -> Client: 전투력 정보(요청자에게만).</summary>
    public const ushort Res = 2076;
}

public enum PowerPathKind : byte
{
    HeroLevel = 1,      // 영웅이 한 레벨 오르면 (arg 0)
    PetLevel = 2,       // 장착한 판다가 한 레벨 오르면 (arg = 판다 단계)
    PetEquip = 3,       // 가진 다른 판다를 장착하면 (arg = 판다 단계)
    Rank = 4,           // 다음 계급으로 진급하면 (arg = 그 계급 번호)
}

public enum PowerInfoResult : byte
{
    Ok = 0,
    Unknown = 1,        // 영웅을 찾을 수 없다
}

/// <summary>전투력 정보 요청. [헤더 4][pad 4]</summary>
public struct ZcPowerInfoReq : IPacket
{
    public const int Size = 8;
    static int IPacket.PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PowerInfoPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPowerInfoReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}

/// <summary>전투력이 오르는 길 하나. Delta 는 그렇게 했을 때 달라지는 전투력(항상 양수).</summary>
public struct PowerInfoPath
{
    public const int Size = 8;
    public byte Kind, Arg;
    public int Delta;
}

/// <summary>
/// 전투력 정보. 실패(Result != Ok)면 나머지는 0 이다.
/// [헤더 4][result u8][count u8][pad 2][current u32][단계별 전투력 5 x u32(기본, + 레벨 배율, + 판다, + 장비, + 계급 = 최종. 스킬 점수는 뺀 값)]
/// [지금 항목 52(6 x f64 + total u32)][길 5 x (kind u8, arg u8, pad 2, delta i32)]
/// 스킬이 준 점수는 current - 최종 단계 값이다(합이 current 와 같다).
/// </summary>
public struct ZcPowerInfoRes : IPacket
{
    public const int Stages = 5;
    public const int MaxPaths = 5;
    public const int Size = 12 + Stages * 4 + CombatSimTerms.Size + MaxPaths * PowerInfoPath.Size;
    static int IPacket.PacketSize => Size;

    public byte Result, Count;
    public uint Current;
    public uint Stage0, Stage1, Stage2, Stage3, Stage4;
    public CombatSimTerms Terms;
    public PowerInfoPath[]? Paths;          // Count 개만 쓴다(null 이면 0개)

    public readonly uint[] StagePowers() => new[] { Stage0, Stage1, Stage2, Stage3, Stage4 };

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PowerInfoPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        int n = Paths == null ? 0 : Math.Min(Math.Min((int)Count, Paths.Length), MaxPaths);
        p[4] = Result; p[5] = (byte)n;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Current);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Stage0);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), Stage1);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(20), Stage2);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(24), Stage3);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(28), Stage4);
        Terms.Write(p.Slice(32));
        for (int i = 0; i < n; ++i)
        {
            Span<byte> e = p.Slice(84 + i * PowerInfoPath.Size, PowerInfoPath.Size);
            e[0] = Paths![i].Kind; e[1] = Paths[i].Arg;
            BinaryPrimitives.WriteInt32LittleEndian(e.Slice(4), Paths[i].Delta);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPowerInfoRes v)
    {
        v = default;
        if (p.Length < Size || p[5] > MaxPaths)
            return false;
        v = new ZcPowerInfoRes
        {
            Result = p[4], Count = p[5], Current = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            Stage0 = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)), Stage1 = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
            Stage2 = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20)), Stage3 = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(24)),
            Stage4 = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
            Terms = CombatSimTerms.Read(p.Slice(32)),
        };
        v.Paths = new PowerInfoPath[v.Count];
        for (int i = 0; i < v.Count; ++i)
        {
            ReadOnlySpan<byte> e = p.Slice(84 + i * PowerInfoPath.Size, PowerInfoPath.Size);
            v.Paths[i] = new PowerInfoPath { Kind = e[0], Arg = e[1], Delta = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(4)) };
        }
        return true;
    }
}
