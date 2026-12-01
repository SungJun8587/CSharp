// AccessoryRows.cs : Accessory.json(장신구표)과 AccessoryDrop.json(장신구 드롭표)의 행 형식과 서버가 쓰는 장신구 데이터.
// GameData/Equip.xlsx 의 Accessory / AccessoryDrop 시트를 변환기가 JSON 으로 만든다(이 파일 자체는 손으로 쓴 행 형식이다).
// 장신구는 종류(Kind 0 반지, 1 목걸이, 2 귀걸이, 3 부적, 4 징표, 5 발찌) x 단계(Tier 1~6) 한 칸마다 효과를 준다. 캐릭터는 한 칸에 한 종류, 한 단계만 낄 수 있다.
// 효과는 열 단위다: 능력치 보너스(Attack/Defense/Hp/Mp Permille, 천분율)는 장비와 같은 경로로 영웅 능력치(전투력 포함)에 더해지고,
// 획득 보너스(Exp/Merit Permille)는 몬스터 처치 보상에만 곱해지며 전투력에는 들어가지 않는다. 새 효과(예: 이동 속도)는 열을 더해 넣는다.
using System;
using System.Collections.Generic;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed class AccessoryRow
{
    public const string FileName = "Accessory.json";

    public uint Kind { get; set; }                  // 종류 번호(0 반지, 1 목걸이, 2 귀걸이, 3 부적, 4 징표, 5 발찌)
    public uint Tier { get; set; }                  // 단계(1~6)
    public string Name { get; set; } = string.Empty;
    public uint AttackPermille { get; set; }        // 능력치 보너스(천분율). 같은 종류에서 단계가 오르면 같거나 더 큰 값이다
    public uint DefensePermille { get; set; }
    public uint HpPermille { get; set; }
    public uint MpPermille { get; set; }
    public uint ExpPermille { get; set; }           // 몬스터 처치 경험치에 더해지는 몫(천분율, 100 = +10%)
    public uint MeritPermille { get; set; }         // 몬스터 처치 공적치에 더해지는 몫(천분율)
    public uint SpeedPermille { get; set; }         // 이동 속도 보너스(천분율, 50 = +5%). 영웅의 기본 속도에 곱해지며 이동속도 버프는 그 위에 겹친다
}

public sealed class AccessoryTable
{
    public List<AccessoryRow> Accessory { get; set; } = new List<AccessoryRow>();
}

/// <summary>장신구 데이터. 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다. Accessory.json 이 없거나 행이 없으면(Enabled 가 거짓) 장신구 기능이 꺼진다.</summary>
public sealed class AccessoryData
{
    public const int Kinds = 6;                     // 반지, 목걸이, 귀걸이, 부적, 징표, 발찌(발찌는 표에 행이 있어야 쓴다)
    public const int MaxTier = 6;                   // 일반(1) ~ 신화(6)
    public const uint MaxStatPermille = 10000;
    public const uint MaxRatePermille = 1000;       // 획득 보너스의 상한(+100%)
    public const uint MaxSpeedPermilleLimit = 500;  // 이동 속도 보너스의 상한(+50%). 서버 시작 때 AOI 시야 검증이 이 값을 전제로 최고 속도를 계산한다
    public const ulong CombatLockMs = 5000;         // 마지막 전투 행동(때리거나 맞음) 뒤 이만큼이 지나야 장신구를 바꿀 수 있다

    private readonly AccessoryRow?[,] _rows = new AccessoryRow?[Kinds, MaxTier + 1];
    private int _count;
    private uint _maxSpeedPermille;

    /// <summary>표에서 가장 큰 이동 속도 보너스(천분율). 영웅이 낼 수 있는 최고 속도 검증에 쓴다.</summary>
    public uint MaxSpeedPermille => _maxSpeedPermille;

    public bool Enabled => _count > 0;
    public int Count => _count;

    private static bool Dips(AccessoryRow lo, AccessoryRow hi)
        => hi.AttackPermille < lo.AttackPermille || hi.DefensePermille < lo.DefensePermille || hi.HpPermille < lo.HpPermille || hi.MpPermille < lo.MpPermille
            || hi.ExpPermille < lo.ExpPermille || hi.MeritPermille < lo.MeritPermille || hi.SpeedPermille < lo.SpeedPermille;

    /// <summary>장신구 한 칸을 더한다. 범위를 벗어난 종류/단계, 빈 이름, 큰 값, 같은 칸의 중복, 효과가 하나도 없는 행, 같은 종류에서 단계가 오르는데 효과가 줄어드는 경우는 거절.</summary>
    public bool Add(AccessoryRow r)
    {
        if (r.Kind >= Kinds || r.Tier < 1 || r.Tier > MaxTier || r.Name.Length == 0
            || r.AttackPermille > MaxStatPermille || r.DefensePermille > MaxStatPermille || r.HpPermille > MaxStatPermille || r.MpPermille > MaxStatPermille
            || r.ExpPermille > MaxRatePermille || r.MeritPermille > MaxRatePermille || r.SpeedPermille > MaxSpeedPermilleLimit
            || (r.AttackPermille | r.DefensePermille | r.HpPermille | r.MpPermille | r.ExpPermille | r.MeritPermille | r.SpeedPermille) == 0)
            return false;
        int k = (int)r.Kind, t = (int)r.Tier;
        if (_rows[k, t] != null)
            return false;
        AccessoryRow? lower = t > 1 ? _rows[k, t - 1] : null, upper = t < MaxTier ? _rows[k, t + 1] : null;
        if ((lower != null && Dips(lower, r)) || (upper != null && Dips(r, upper)))
            return false;
        _rows[k, t] = r;
        ++_count;
        if (r.SpeedPermille > _maxSpeedPermille)
            _maxSpeedPermille = r.SpeedPermille;
        return true;
    }

    public AccessoryRow? Find(uint kind, uint tier) => kind < Kinds && tier >= 1 && tier <= MaxTier ? _rows[kind, tier] : null;

    /// <summary>이 종류/단계를 낄 수 있는지(표에 있는 칸이어야 한다).</summary>
    public bool CanWear(uint kind, uint tier) => Find(kind, tier) != null;

    /// <summary>낀 장신구가 주는 능력치 보너스(공격/방어/체력/MP)를 영웅 능력치에 더한다. 안 끼었거나 표에 없는 칸이면 그대로 돌려준다.</summary>
    public CombatStats ApplyHeroBonus(CombatStats s, uint kind, uint tier) => ApplyHeroBonus(s, kind, tier, 0, null);

    /// <summary>위와 같고 장신구 묶음의 강화 레벨 보너스를 능력치(공격/방어/체력/MP) 보너스에 곱한다. 획득/속도 보너스에는 곱하지 않는다(AOI 시야 검증이 속도 상한을 전제로 한다).</summary>
    public CombatStats ApplyHeroBonus(CombatStats s, uint kind, uint tier, uint enhanceLevel, EnhanceData? table)
    {
        AccessoryRow? r = tier == 0 ? null : Find(kind, tier);
        if (r == null)
            return s;
        uint boost = table != null ? table.BonusOf(enhanceLevel) : 0u;
        s.Attack = CombatStats.AddPermille(s.Attack, EnhanceData.Scale(r.AttackPermille, boost));
        s.Defense = CombatStats.AddPermille(s.Defense, EnhanceData.Scale(r.DefensePermille, boost));
        s.MaxHp = CombatStats.AddPermille(s.MaxHp, EnhanceData.Scale(r.HpPermille, boost));
        s.MaxMp = CombatStats.AddPermille(s.MaxMp, EnhanceData.Scale(r.MpPermille, boost));
        return s;
    }

    /// <summary>낀 장신구의 이동 속도 보너스(천분율, 없으면 0).</summary>
    public uint SpeedPermille(uint kind, uint tier) => tier == 0 ? 0u : Find(kind, tier)?.SpeedPermille ?? 0u;

    /// <summary>영웅 기본 속도에 낀 장신구의 이동 속도 보너스를 곱한 속도(안 끼었거나 보너스가 없으면 그대로).</summary>
    public float SpeedOf(float baseSpeed, uint kind, uint tier)
    {
        uint p = SpeedPermille(kind, tier);
        return p == 0 ? baseSpeed : baseSpeed * (1000u + p) * 0.001f;
    }

    /// <summary>낀 장신구의 경험치 보너스(천분율, 없으면 0).</summary>
    public uint ExpPermille(uint kind, uint tier) => tier == 0 ? 0u : Find(kind, tier)?.ExpPermille ?? 0u;

    /// <summary>낀 장신구의 공적치 보너스(천분율, 없으면 0).</summary>
    public uint MeritPermille(uint kind, uint tier) => tier == 0 ? 0u : Find(kind, tier)?.MeritPermille ?? 0u;

    /// <summary>
    /// 값에 천분율 보너스를 더해 돌려준다. 보너스는 정수로 떨어지지 않으므로(예: 경험치 6 의 +8% = 0.48) 나머지(천분의 몇)를 carry 에 쌓았다가 다음 번에 더한다:
    /// 반올림하면 작은 값에서 보너스가 사라지고 올림하면 부풀기 때문에, 여러 번 받은 합이 정확히 (값 x 보너스) 가 되도록 한다. 값이 0 이거나 보너스가 0 이면 그대로(carry 도 그대로).
    /// 오버플로 없이 uint 로 자른다.
    /// </summary>
    public static uint Boost(uint value, uint permille, ref uint carry)
    {
        if (value == 0 || permille == 0)
            return value;
        ulong t = (ulong)value * permille + carry;
        carry = (uint)(t % 1000UL);
        ulong v = (ulong)value + t / 1000UL;
        return v > uint.MaxValue ? uint.MaxValue : (uint)v;
    }
}

/// <summary>AccessoryDrop.json(장신구 드롭표)의 행. 몬스터를 잡으면 행마다 독립적으로 ChancePermille(1000분율)로 굴려 맞으면 처치자가 그 장신구를 갖게 된다.</summary>
public sealed class AccessoryDropRow : ITierDropRow
{
    public const int MaxPerKill = 16;               // 한 번 잡아서 얻을 수 있는 장신구 수의 상한
    public const uint AnyKind = 255;                // Kind 에 쓰면 처치자가 그 단계를 아직 갖지 않은 종류 중 하나를 무작위로 고른다(표에 있는 종류만)

    public uint MonsterId { get; set; }
    public uint Kind { get; set; }                  // 종류 번호(0~5) 또는 AnyKind
    public uint Tier { get; set; }                  // 단계(1~6)
    public uint ChancePermille { get; set; }        // 1..1000

    uint ITierDropRow.Group => Kind;
}

/// <summary>몬스터별 장신구 드롭. 로드가 끝나면 바꾸지 않으며 존들이 같이 쓴다. 행 규칙과 검증은 TierDropData 와 같다(종류 0~5 또는 AnyKind, 단계 1~6, 확률 1..1000).</summary>
public sealed class AccessoryDropData : TierDropData<AccessoryDropRow>
{
    public AccessoryDropData() : base(AccessoryData.Kinds, AccessoryData.MaxTier, AccessoryDropRow.AnyKind) { }

    /// <summary>몬스터 참조와, 장신구 표가 켜져 있으면 그 칸이 표에 있는지 검사한다. 틀리면 이유를 돌려준다.</summary>
    public bool Validate(MonsterData monsters, AccessoryData accessories, out string error)
        => ValidateCore(monsters, accessories.Enabled, accessories.CanWear, "accessory", "kind", "Accessory", out error);
}
