//***************************************************************************
// CombatSimPacket.cs : 관리 도구의 전투력 시험 패킷. 서버의 CombatSimPackets.cs 와 같은 레이아웃이다(번호 2071~2072).
// 요청은 입력(레벨, 판다 단계/레벨, 계급, 부위별 장비 단계, 낀 장신구 종류/단계, 스킬 수)과 선택적 가중치를 보내고, 응답은 실제로 쓴 입력과 단계별 능력치, 항목별 전투력을 돌려준다.
// UseCurrent 면 서버가 영웅의 현재 값(지금 전투력을 만든 값)을 입력으로 채운다(항상 답한다). 입력을 바꿔 보는 시험은 서버의 AdminCommands 가 꺼져 있으면 Disabled 로 거절한다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>전투력 시험 입력. Weights 순서: 공격, 방어, 체력, MP, 회복, 스킬(null 이면 서버 가중치).</summary>
    public sealed class CombatSimInput
    {
        public bool UseCurrent;
        public uint Level, PetTier, PetLevel, Rank, SkillCount;
        public uint[] Equip = new uint[ZcEquipNotify.Slots];          // 부위별 입은 단계(0 = 안 입음)
        public uint AccKind, AccTier;                               // 낀 장신구(단계 0 = 안 낌, 이때 종류는 쓰지 않는다)
        public double[] Weights;
    }

    /// <summary>전투력 시험 요청(Client -> Zone, 2071). [헤더 4][flags u8][petTier u8][rank u8][pad 1][level u32][petLevel u32][skillCount u32][가중치 6 x f64][장비 단계 u8 x 5][장신구 종류 u8][장신구 단계 u8][pad 1]</summary>
    public static class ZcCombatSimReq
    {
        public const ushort Type = 2071;
        public const int Size = 76;
        public const byte FlagUseCurrent = 1, FlagHasWeights = 2;

        public static byte[] ToBytes(CombatSimInput q)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            byte flags = (byte)((q.UseCurrent ? FlagUseCurrent : 0) | (q.Weights != null ? FlagHasWeights : 0));
            w.U8(flags); w.U8((byte)Math.Min(255u, q.PetTier)); w.U8((byte)Math.Min(255u, q.Rank)); w.U8(0);
            w.U32(q.Level); w.U32(q.PetLevel); w.U32(q.SkillCount);
            for (int i = 0; i < 6; ++i) w.U64(unchecked((ulong)BitConverter.DoubleToInt64Bits(q.Weights != null ? q.Weights[i] : 0.0)));
            for (int i = 0; i < ZcEquipNotify.Slots; ++i) w.U8((byte)Math.Min(255u, q.Equip != null && i < q.Equip.Length ? q.Equip[i] : 0u));
            w.U8((byte)Math.Min(255u, q.AccKind)); w.U8((byte)Math.Min(255u, q.AccTier)); w.U8(0);
            return w.Finish();
        }
    }

    /// <summary>한 단계의 영웅 능력치.</summary>
    public struct CombatSimStage { public int MaxHp, Attack, Defense, MaxMp; }

    /// <summary>항목별 전투력 점수(가중치를 곱한 값, 버리기 전)와 합계. 순서: 공격, 방어, 체력, MP, 회복, 스킬.</summary>
    public sealed class CombatSimTerms
    {
        public readonly double[] Terms = new double[6];
        public uint Total;
        public double Sum { get { double s = 0; for (int i = 0; i < 6; ++i) s += Terms[i]; return s; } }
    }

    /// <summary>
    /// 전투력 시험 결과(Zone -> Client, 2072). 실패(Result != 0)면 나머지는 0.
    /// [헤더 4][result u8][petTier u8][rank u8][pad 1][level u32][petLevel u32][skillCount u32][interval u32][hpRegen i32][mpRegen i32]
    /// [단계 5 x (maxHp, attack, defense, maxMp i32)(기본, 레벨 배율, + 판다, + 장비·장신구, + 계급 = 최종)][쓴 가중치 6 x f64][시험 항목 6 x f64 + total u32][지금 항목 6 x f64 + total u32][쓴 장비 단계 u8 x 5][쓴 장신구 종류 u8][쓴 장신구 단계 u8][pad 1]
    /// </summary>
    public sealed class ZcCombatSimRes
    {
        public const ushort Type = 2072;
        public const int Size = 272;

        public byte Result, PetTier, Rank;
        public byte AccKind, AccTier;                                       // 실제로 쓴 장신구
        public readonly byte[] Equip = new byte[ZcEquipNotify.Slots];        // 실제로 쓴 부위별 장비 단계
        public uint Level, PetLevel, SkillCount, AttackIntervalMs;
        public int HpRegen, MpRegen;
        public CombatSimStage Base, Scaled, WithPet, WithEquip, Final;
        public readonly double[] Weights = new double[6];
        public CombatSimTerms Simulated = new CombatSimTerms(), Current = new CombatSimTerms();

        private static CombatSimStage Stage(PacketReader r) { CombatSimStage s; s.MaxHp = r.I32(); s.Attack = r.I32(); s.Defense = r.I32(); s.MaxMp = r.I32(); return s; }
        private static double F64(PacketReader r) { return BitConverter.Int64BitsToDouble(unchecked((long)r.U64())); }
        private static void Terms(PacketReader r, CombatSimTerms t) { for (int i = 0; i < 6; ++i) t.Terms[i] = F64(r); t.Total = r.U32(); }

        public static ZcCombatSimRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcCombatSimRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcCombatSimRes p = new ZcCombatSimRes();
            p.Result = r.U8(); p.PetTier = r.U8(); p.Rank = r.U8(); r.U8();
            p.Level = r.U32(); p.PetLevel = r.U32(); p.SkillCount = r.U32(); p.AttackIntervalMs = r.U32(); p.HpRegen = r.I32(); p.MpRegen = r.I32();
            p.Base = Stage(r); p.Scaled = Stage(r); p.WithPet = Stage(r); p.WithEquip = Stage(r); p.Final = Stage(r);
            for (int i = 0; i < 6; ++i) p.Weights[i] = F64(r);
            Terms(r, p.Simulated); Terms(r, p.Current);
            for (int i = 0; i < ZcEquipNotify.Slots; ++i) p.Equip[i] = r.U8();
            p.AccKind = r.U8(); p.AccTier = r.U8();
            return p;
        }
    }
}
