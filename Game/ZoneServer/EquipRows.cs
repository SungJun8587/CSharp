// EquipRows.cs : Equip.json(장비표)의 행 형식과 서버가 쓰는 장비 데이터. GameData/Equip.xlsx 의 Equip 시트를 변환기가 Equip.json 으로 만든다(이 파일 자체는 손으로 쓴 행 형식이다).
// 장비는 부위(Slot 0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑) x 단계(Tier 1~6) 한 칸마다 능력치 보너스(천분율)를 준다.
// 보너스는 영웅의 레벨 배율을 거친 능력치(판다 보정 뒤)에 더해지므로 영웅마다 자기 기본값에 비례해 커진다. 영웅별로 표를 따로 두지 않는다.
// 단계 이름은 일반 / 고급 / 희귀 / 영웅 / 전설 / 신화(Name 은 "고급 투구" 같은 장비 이름이며 클라이언트가 같은 표에서 읽어 보여 준다).
using System;
using System.Collections.Generic;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed class EquipRow
{
    public const string FileName = "Equip.json";

    public uint Slot { get; set; }                  // 부위 번호(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑)
    public uint Tier { get; set; }                  // 단계(1~6)
    public string Name { get; set; } = string.Empty;
    public uint AttackPermille { get; set; }        // 이 장비가 주는 능력치 보너스(천분율). 같은 부위에서 단계가 오르면 같거나 더 큰 값이다
    public uint DefensePermille { get; set; }
    public uint HpPermille { get; set; }
    public uint MpPermille { get; set; }
}

public sealed class EquipTable
{
    public List<EquipRow> Equip { get; set; } = new List<EquipRow>();
}

/// <summary>장비 데이터. 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다. Equip.json 이 없으면 내장 기본표(EquipDefaults)로 채워지고, 파일은 있는데 행이 없으면(Enabled 가 거짓) 장비 기능이 꺼진다.</summary>
public sealed class EquipData
{
    public const int Slots = 5;                     // 무기, 갑옷, 투구, 신발, 장갑
    public const int MaxTier = 6;                   // 일반(1) ~ 신화(6)
    private const uint MaxPermille = 10000;

    private readonly EquipRow?[,] _rows = new EquipRow?[Slots, MaxTier + 1];
    private int _count;

    public bool Enabled => _count > 0;
    public int Count => _count;

    /// <summary>장비 한 칸을 더한다. 범위를 벗어난 부위/단계, 빈 이름, 큰 보너스, 같은 칸의 중복, 같은 부위에서 단계가 오르는데 보너스가 줄어드는 경우는 거절.</summary>
    public bool Add(EquipRow r)
    {
        if (r.Slot >= Slots || r.Tier < 1 || r.Tier > MaxTier || r.Name.Length == 0
            || r.AttackPermille > MaxPermille || r.DefensePermille > MaxPermille || r.HpPermille > MaxPermille || r.MpPermille > MaxPermille)
            return false;
        int s = (int)r.Slot, t = (int)r.Tier;
        if (_rows[s, t] != null)
            return false;
        EquipRow? lower = t > 1 ? _rows[s, t - 1] : null, upper = t < MaxTier ? _rows[s, t + 1] : null;
        if (lower != null && (r.AttackPermille < lower.AttackPermille || r.DefensePermille < lower.DefensePermille || r.HpPermille < lower.HpPermille || r.MpPermille < lower.MpPermille))
            return false;
        if (upper != null && (r.AttackPermille > upper.AttackPermille || r.DefensePermille > upper.DefensePermille || r.HpPermille > upper.HpPermille || r.MpPermille > upper.MpPermille))
            return false;
        _rows[s, t] = r;
        ++_count;
        return true;
    }

    public EquipRow? Find(uint slot, uint tier) => slot < Slots && tier >= 1 && tier <= MaxTier ? _rows[slot, tier] : null;

    /// <summary>이 부위에 이 단계를 장착할 수 있는지(0 = 해제는 항상 가능, 아니면 표에 있는 칸이어야 한다).</summary>
    public bool CanWear(uint slot, uint tier) => slot < Slots && (tier == 0 || Find(slot, tier) != null);

    /// <summary>
    /// 장착한 장비(부위별 단계, 0 = 비어 있음)가 주는 보너스를 영웅 능력치에 더한다(공격/방어/체력/MP). 부위마다 따로 더하지 않고 천분율을 모아 한 번에
    /// 더한다. 표에 없는 칸은 건너뛰고, 표가 꺼져 있으면 그대로 돌려준다.
    /// </summary>
    public CombatStats ApplyHeroBonus(CombatStats s, ReadOnlySpan<byte> worn) => ApplyHeroBonus(s, worn, default, null);

    /// <summary>위와 같고 부위마다 강화 레벨(enhance[부위])의 보너스를 그 부위 보너스에 곱한다(+10% = x1.1). 강화표가 없거나 enhance 가 비어 있으면 곱하지 않는다.</summary>
    public CombatStats ApplyHeroBonus(CombatStats s, ReadOnlySpan<byte> worn, ReadOnlySpan<byte> enhance, EnhanceData? table)
    {
        if (_count == 0)
            return s;
        long atk = 0, def = 0, hp = 0, mp = 0;
        for (int slot = 0; slot < worn.Length && slot < Slots; ++slot)
        {
            EquipRow? r = Find((uint)slot, worn[slot]);
            if (r == null)
                continue;
            uint boost = table != null && slot < enhance.Length ? table.BonusOf(enhance[slot]) : 0u;
            atk += EnhanceData.Scale(r.AttackPermille, boost);
            def += EnhanceData.Scale(r.DefensePermille, boost);
            hp += EnhanceData.Scale(r.HpPermille, boost);
            mp += EnhanceData.Scale(r.MpPermille, boost);
        }
        s.Attack = CombatStats.AddPermille(s.Attack, atk);
        s.Defense = CombatStats.AddPermille(s.Defense, def);
        s.MaxHp = CombatStats.AddPermille(s.MaxHp, hp);
        s.MaxMp = CombatStats.AddPermille(s.MaxMp, mp);
        return s;
    }
}

/// <summary>DropGroup 표의 장비 행(Kind 3)을 몬스터에 풀어 만든 행. 몬스터를 잡으면 행마다 독립적으로 ChancePermille(1000분율)로 굴려 맞으면 처치자가 그 장비를 갖게 된다.</summary>
public sealed class EquipDropRow : ITierDropRow
{
    public const int MaxPerKill = 16;               // 한 번 잡아서 얻을 수 있는 장비 수의 상한(행이 이보다 많아도 앞에서부터 이만큼만 준다)
    public const uint AnySlot = 255;                // Slot 에 쓰면 처치자가 그 단계를 아직 갖지 않은 부위 중 하나를 무작위로 고른다

    public uint MonsterId { get; set; }
    public uint Slot { get; set; }                  // 부위 번호(0~4) 또는 AnySlot
    public uint Tier { get; set; }                  // 단계(1~6)
    public uint ChancePermille { get; set; }        // 1..1000

    uint ITierDropRow.Group => Slot;
}

/// <summary>몬스터별 장비 드롭. 로드가 끝나면 바꾸지 않으며 존들이 같이 쓴다. 행 규칙과 검증은 TierDropData 와 같다(부위 0~4 또는 AnySlot, 단계 1~6, 확률 1..1000).</summary>
public sealed class EquipDropData : TierDropData<EquipDropRow>
{
    public EquipDropData() : base(EquipData.Slots, EquipData.MaxTier, EquipDropRow.AnySlot) { }

    /// <summary>몬스터 참조와, 장비 표가 켜져 있으면 장비 칸이 표에 있는지 검사한다. 틀리면 이유를 돌려준다.</summary>
    public bool Validate(MonsterData monsters, EquipData equips, out string error)
        => ValidateCore(monsters, equips.Enabled, equips.CanWear, "equip", "slot", "Equip", out error);
}
