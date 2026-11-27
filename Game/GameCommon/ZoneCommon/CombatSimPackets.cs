// CombatSimPackets.cs : 관리 도구의 전투력 시험 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 계급(2068~2070) 다음인 2071~2072를 쓴다. 입력을 바꿔 보는 시험은 서버의 AdminCommands 가 꺼져 있으면 Disabled 로 거절하고, 내 현재 값만 보는 UseCurrent 는 항상 답한다.
// 요청은 입력(레벨, 판다 단계/레벨, 계급, 부위별 장비 단계, 낀 장신구 종류/단계, 스킬 수)과 선택적 가중치를 보내고, 응답은 실제로 쓴 입력과 단계별 능력치, 항목별 전투력을 돌려준다.
// UseCurrent 면 서버가 영웅의 현재 값(지금 전투력을 만든 값)을 입력으로 쓰고 서버 가중치를 쓴다. 캐릭터는 바뀌지 않는다(읽기 전용).
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class CombatSimPacketType
{
    /// <summary>Client -> Zone: 전투력 시험 요청.</summary>
    public const ushort Req = 2071;

    /// <summary>Zone -> Client: 전투력 시험 결과(요청자에게만).</summary>
    public const ushort Res = 2072;
}

/// <summary>전투력 항목별 점수 묶음(가중치를 곱한 값, 버리기 전)과 합계. 와이어에서 6 x f64 + u32 = 52 바이트.</summary>
public struct CombatSimTerms
{
    public const int Size = 52;
    public double Offense, Defense, Hp, Mp, Regen, Skill;
    public uint Total;

    internal readonly void Write(Span<byte> p)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(p, Offense);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(8), Defense);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(16), Hp);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(24), Mp);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(32), Regen);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(40), Skill);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(48), Total);
    }

    internal static CombatSimTerms Read(ReadOnlySpan<byte> p) => new CombatSimTerms
    {
        Offense = BinaryPrimitives.ReadDoubleLittleEndian(p),
        Defense = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(8)),
        Hp = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(16)),
        Mp = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(24)),
        Regen = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(32)),
        Skill = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(40)),
        Total = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(48)),
    };
}

/// <summary>
/// 전투력 시험 요청. [헤더 4][flags u8][petTier u8][rank u8][pad 1][level u32][petLevel u32][skillCount u32][가중치 6 x f64][장비 단계 u8 x 5(부위별, 0 = 안 입음)][장신구 종류 u8][장신구 단계 u8(0 = 안 낌)][pad 1]
/// flags: 1 = UseCurrent(입력을 서버가 영웅의 현재 값으로 채운다), 2 = HasWeights(가중치 덮어쓰기. 순서: 공격, 방어, 체력, MP, 회복, 스킬)
/// </summary>
public struct ZcCombatSimReq : IPacket
{
    public const int Size = 76;
    public const byte FlagUseCurrent = 1, FlagHasWeights = 2;
    static int IPacket.PacketSize => Size;

    public byte Flags, PetTier, Rank;
    public byte AccKind, AccTier;                   // 낀 장신구(단계 0 이면 종류는 0 으로 본다)
    public byte[]? Equip;                           // 부위별 입은 단계(EquipData.Slots 칸, null 이면 모두 0)
    public uint Level, PetLevel, SkillCount;
    public double Offense, Defense, Hp, Mp, Regen, Skill;

    public readonly bool UseCurrent => (Flags & FlagUseCurrent) != 0;
    public readonly bool HasWeights => (Flags & FlagHasWeights) != 0;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, CombatSimPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Flags; p[5] = PetTier; p[6] = Rank;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Level);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), PetLevel);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), SkillCount);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(20), Offense);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(28), Defense);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(36), Hp);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(44), Mp);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(52), Regen);
        BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(60), Skill);
        if (Equip != null)
            Equip.AsSpan(0, Math.Min(Equip.Length, ZcEquipNotify.Slots)).CopyTo(p.Slice(68));
        p[73] = AccKind; p[74] = AccTier;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcCombatSimReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcCombatSimReq
        {
            Flags = p[4], PetTier = p[5], Rank = p[6],
            Level = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            PetLevel = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            SkillCount = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
            Offense = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(20)),
            Defense = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(28)),
            Hp = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(36)),
            Mp = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(44)),
            Regen = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(52)),
            Skill = BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(60)),
            AccKind = p[73], AccTier = p[74],
            Equip = p.Slice(68, ZcEquipNotify.Slots).ToArray(),
        };
        return true;
    }
}

/// <summary>한 단계의 영웅 능력치(전투력에 들어가는 것 중 단계마다 달라지는 값).</summary>
public struct CombatSimStage
{
    public int MaxHp, Attack, Defense, MaxMp;
}

/// <summary>
/// 전투력 시험 결과. 실패(Result != Ok)면 나머지는 0 이다.
/// [헤더 4][result u8][petTier u8][rank u8][pad 1][level u32][petLevel u32][skillCount u32][interval u32][hpRegen i32][mpRegen i32]
/// [단계 5 x (maxHp, attack, defense, maxMp i32)(기본, 레벨 배율, + 판다, + 장비·장신구, + 계급 = 최종)][쓴 가중치 6 x f64][시험 항목 52][지금 항목 52][쓴 장비 단계 u8 x 5][쓴 장신구 종류 u8][쓴 장신구 단계 u8][pad 1]
/// 입력 칸은 실제로 쓴 값이다(UseCurrent 면 영웅의 현재 값). "지금"은 서버 가중치와 실제 능력치로 낸 값이라 영웅이 받은 전투력과 같다.
/// </summary>
public struct ZcCombatSimRes : IPacket
{
    public const int Size = 4 + 4 + 12 + 12 + 80 + 48 + CombatSimTerms.Size * 2 + 8;
    static int IPacket.PacketSize => Size;

    public byte Result, PetTier, Rank;
    public byte AccKind, AccTier;                   // 실제로 쓴 장신구
    public byte[]? Equip;                           // 실제로 쓴 부위별 장비 단계(EquipData.Slots 칸)
    public uint Level, PetLevel, SkillCount, AttackIntervalMs;
    public int HpRegen, MpRegen;
    public CombatSimStage Base, Scaled, WithPet, WithEquip, Final;
    public double WOffense, WDefense, WHp, WMp, WRegen, WSkill;
    public CombatSimTerms Simulated, Current;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, CombatSimPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = PetTier; p[6] = Rank;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Level);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), PetLevel);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), SkillCount);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(20), AttackIntervalMs);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(24), HpRegen);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(28), MpRegen);
        int o = 32;
        foreach (CombatSimStage st in new[] { Base, Scaled, WithPet, WithEquip, Final })
        {
            BinaryPrimitives.WriteInt32LittleEndian(p.Slice(o), st.MaxHp);
            BinaryPrimitives.WriteInt32LittleEndian(p.Slice(o + 4), st.Attack);
            BinaryPrimitives.WriteInt32LittleEndian(p.Slice(o + 8), st.Defense);
            BinaryPrimitives.WriteInt32LittleEndian(p.Slice(o + 12), st.MaxMp);
            o += 16;
        }
        foreach (double w in new[] { WOffense, WDefense, WHp, WMp, WRegen, WSkill })
        {
            BinaryPrimitives.WriteDoubleLittleEndian(p.Slice(o), w);
            o += 8;
        }
        Simulated.Write(p.Slice(o));
        Current.Write(p.Slice(o + CombatSimTerms.Size));
        o += CombatSimTerms.Size * 2;
        if (Equip != null)
            Equip.AsSpan(0, Math.Min(Equip.Length, ZcEquipNotify.Slots)).CopyTo(p.Slice(o));
        p[o + 5] = AccKind; p[o + 6] = AccTier;
        return Size;
    }

    private static CombatSimStage ReadStage(ReadOnlySpan<byte> p, int at) => new CombatSimStage
    {
        MaxHp = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(at)),
        Attack = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(at + 4)),
        Defense = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(at + 8)),
        MaxMp = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(at + 12)),
    };

    private static double ReadW(ReadOnlySpan<byte> p, int at) => BinaryPrimitives.ReadDoubleLittleEndian(p.Slice(at));

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcCombatSimRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v.Result = p[4]; v.PetTier = p[5]; v.Rank = p[6];
        v.Level = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8));
        v.PetLevel = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12));
        v.SkillCount = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16));
        v.AttackIntervalMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20));
        v.HpRegen = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(24));
        v.MpRegen = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(28));
        v.Base = ReadStage(p, 32); v.Scaled = ReadStage(p, 48); v.WithPet = ReadStage(p, 64); v.WithEquip = ReadStage(p, 80); v.Final = ReadStage(p, 96);
        v.WOffense = ReadW(p, 112); v.WDefense = ReadW(p, 120); v.WHp = ReadW(p, 128); v.WMp = ReadW(p, 136); v.WRegen = ReadW(p, 144); v.WSkill = ReadW(p, 152);
        int o = 160;
        v.Simulated = CombatSimTerms.Read(p.Slice(o));
        v.Current = CombatSimTerms.Read(p.Slice(o + CombatSimTerms.Size));
        o += CombatSimTerms.Size * 2;
        v.Equip = p.Slice(o, ZcEquipNotify.Slots).ToArray();
        v.AccKind = p[o + 5]; v.AccTier = p[o + 6];
        return true;
    }
}
