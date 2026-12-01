// EnhanceData.cs : 장비 강화표(Enhance)와 승급표(EquipUpgrade). 서버 구동 때 로드되는 불변 데이터다.
// 강화는 부위 6칸(장비 0~4 = 무기/갑옷/투구/신발/장갑, 5 = 장신구 묶음)마다 레벨 0~MaxLevel 을 올리며 단계(티어)를 바꿔도 이어진다.
// 승급은 같은 부위에서 한 단계 아래 장비를 갖고 있을 때 조각과 골드를 내고 다음 단계 장비를 얻는다(장비 보유 비트만 켜고 아래 단계는 그대로 둔다).
using System;
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>강화 한 단계(현재 레벨 Level-1 에서 Level 로 올리는 시도)의 조건.</summary>
public sealed class EnhanceStep
{
    public uint Level;              // 목표 레벨 1..MaxLevel
    public uint RatePermille;       // 기본 성공률(1..1000)
    public uint StoneItemId;        // 소모하는 강화석(소모품 표의 재료)
    public uint Stones;             // 강화석 개수
    public uint Gold;               // 골드(1번 재화) 비용
    public bool FailDown;           // 실패하면 레벨이 하나 내려간다(Floor 아래로는 내려가지 않는다)
    public uint Floor;              // 하향의 하한 레벨(0..Level-1). FailDown 일 때만 뜻이 있다
    public uint ProtectItemId;      // 하향을 막는 보호권(0이면 쓸 수 없다). FailDown 인 단계에서만 쓴다
    public uint PityStepPermille;   // 연속 실패 1회당 성공률 보정(천분율)
    public uint PityGuarantee;      // 연속 실패가 이 횟수에 이르면 다음 시도는 100%(0이면 보장 없음)
    public uint BonusPermille;      // 이 레벨에 이르렀을 때 부위 능력치에 곱해지는 보너스(누적, 천분율: 100 = +10%)
}

/// <summary>강화표. 비어 있으면 강화 기능이 꺼진다.</summary>
public sealed class EnhanceData
{
    public const int Slots = 6;                 // 장비 5 + 장신구 묶음 1
    public const int AccessorySlot = 5;
    public const uint LimitLevel = 30;          // 표가 가질 수 있는 최대 레벨(상태 와이어의 상한)
    public const uint MaxBonusPermille = 3000;
    public const uint MaxPityGuarantee = 200;
    public const uint GoldCurrencyId = 1;       // 강화 비용 재화(골드)

    private readonly List<EnhanceStep> _levels = new List<EnhanceStep>();

    public bool Enabled => _levels.Count > 0;
    public int MaxLevel => _levels.Count;
    public IReadOnlyList<EnhanceStep> Levels => _levels;

    /// <summary>한 단계를 더한다. 레벨은 1부터 차례로 와야 한다.</summary>
    public bool Add(EnhanceStep l)
    {
        if (l.Level != _levels.Count + 1 || l.Level > LimitLevel)
            return false;
        _levels.Add(l);
        return true;
    }

    /// <summary>목표 레벨(1..MaxLevel)의 조건. 없으면 null.</summary>
    public EnhanceStep? Find(uint level) => level >= 1 && level <= _levels.Count ? _levels[(int)level - 1] : null;

    /// <summary>현재 레벨이 주는 능력치 보너스(천분율). 0 이거나 범위 밖이면 0.</summary>
    public uint BonusOf(uint level) => level >= 1 && level <= _levels.Count ? _levels[(int)level - 1].BonusPermille : 0u;

    /// <summary>천분율 보너스에 강화 보너스(천분율)를 곱한다: permille x (1000 + boost) / 1000, 반올림. boost 가 0 이면 그대로.</summary>
    public static uint Scale(uint permille, uint boost) => boost == 0 ? permille : (uint)(((ulong)permille * (1000UL + boost) + 500UL) / 1000UL);

    /// <summary>실제 성공률(천분율): 기본 + 연속 실패 x 보정(최대 1000), 연속 실패가 보장 횟수에 이르면 1000.</summary>
    public static uint EffectiveRate(EnhanceStep l, uint failStreak)
    {
        if (l.PityGuarantee != 0 && failStreak >= l.PityGuarantee)
            return 1000;
        ulong r = (ulong)l.RatePermille + (ulong)l.PityStepPermille * failStreak;
        return r > 1000 ? 1000u : (uint)r;
    }

    /// <summary>시도 결과를 정한다. roll 은 0..999 의 무작위 값. 성공이면 레벨 +1, 연속 실패 0. 실패면 연속 실패 +1(255 에서 멈춤)이고
    /// FailDown 이면 하한(Floor) 위에 있을 때 레벨이 하나 내려간다(보호하면 내려가지 않는다).</summary>
    public static void Resolve(EnhanceStep l, uint level, uint failStreak, uint roll, bool protect, out uint newLevel, out uint newStreak, out bool success, out bool fell, out bool protectUsed)
    {
        success = roll < EffectiveRate(l, failStreak);
        fell = false; protectUsed = false;
        if (success)
        {
            newLevel = level + 1; newStreak = 0;
            return;
        }
        newLevel = level;
        newStreak = failStreak >= 255 ? 255u : failStreak + 1;
        if (l.FailDown && level > l.Floor)
        {
            if (protect && l.ProtectItemId != 0)
                protectUsed = true;
            else
            {
                newLevel = level - 1;
                fell = true;
            }
        }
    }

    /// <summary>표를 검사한다: 레벨 1..N 연속, 성공률 1..1000, 강화석과 보호권이 소모품 표에 있음, 개수와 골드 범위, 하한 범위, 보호권은 FailDown 단계에서만, 보정/보장 범위, 보너스는 줄지 않음.</summary>
    public bool Validate(CurrencyData currencies, ConsumableData consumables, uint maxItemStack, out string error)
    {
        uint lastBonus = 0;
        foreach (EnhanceStep l in _levels)
        {
            string w = $"enhance level {l.Level}: ";
            if (l.RatePermille < 1 || l.RatePermille > 1000) { error = w + "ratePermille must be 1..1000"; return false; }
            if (consumables.Find(l.StoneItemId)?.Material != true) { error = w + $"stone item {l.StoneItemId} must be a Material item in the Consumable table"; return false; }
            if (l.Stones < 1 || l.Stones > maxItemStack) { error = w + "stones must be 1..maxItemStack"; return false; }
            if (l.Gold > currencies.MaxOf(GoldCurrencyId) || currencies.IsPaid(GoldCurrencyId)) { error = w + "gold exceeds the currency cap"; return false; }
            if (l.Floor >= l.Level) { error = w + "floor must be below the level"; return false; }
            if (!l.FailDown && (l.Floor != 0 || l.ProtectItemId != 0)) { error = w + "floor and protect item need failDown"; return false; }
            if (l.ProtectItemId != 0 && consumables.Find(l.ProtectItemId)?.Material != true) { error = w + $"protect item {l.ProtectItemId} must be a Material item in the Consumable table"; return false; }
            if (l.PityStepPermille > 1000 || l.PityGuarantee > MaxPityGuarantee) { error = w + "pity step/guarantee out of range"; return false; }
            if (l.BonusPermille > MaxBonusPermille || l.BonusPermille < lastBonus) { error = w + "bonusPermille must not decrease and stay within the limit"; return false; }
            lastBonus = l.BonusPermille;
        }
        error = string.Empty;
        return true;
    }
}

/// <summary>승급 한 줄: 분류(1 = 장비 부위, 2 = 장신구 종류)의 목표 단계로 올리는 비용.</summary>
public sealed class EquipUpgradeRow
{
    public const uint CategoryEquip = 1, CategoryAccessory = 2;
    public uint Category;
    public uint Tier;               // 목표 단계 2..6(아래 단계 장비를 갖고 있어야 한다)
    public uint PieceItemId;        // 소모하는 조각(소모품 표의 재료)
    public uint Pieces;
    public uint Gold;
}

/// <summary>승급표. 비어 있으면 승급 기능이 꺼진다.</summary>
public sealed class EquipUpgradeData
{
    public const uint MinTier = 2, MaxTier = 6;
    private readonly Dictionary<uint, EquipUpgradeRow> _rows = new Dictionary<uint, EquipUpgradeRow>();
    public bool Enabled => _rows.Count > 0;
    public int Count => _rows.Count;
    public IEnumerable<EquipUpgradeRow> Rows => _rows.Values;

    private static uint Key(uint category, uint tier) => category * 16 + tier;

    public bool Add(EquipUpgradeRow r)
    {
        if ((r.Category != EquipUpgradeRow.CategoryEquip && r.Category != EquipUpgradeRow.CategoryAccessory) || r.Tier < MinTier || r.Tier > MaxTier)
            return false;
        return _rows.TryAdd(Key(r.Category, r.Tier), r);
    }

    public EquipUpgradeRow? Find(uint category, uint tier) => _rows.TryGetValue(Key(category, tier), out EquipUpgradeRow? r) ? r : null;

    public bool Validate(CurrencyData currencies, ConsumableData consumables, uint maxItemStack, out string error)
    {
        foreach (EquipUpgradeRow r in _rows.Values)
        {
            string w = $"equip upgrade (category {r.Category}, tier {r.Tier}): ";
            if (consumables.Find(r.PieceItemId)?.Material != true) { error = w + $"piece item {r.PieceItemId} must be a Material item in the Consumable table"; return false; }
            if (r.Pieces < 1 || r.Pieces > maxItemStack) { error = w + "pieces must be 1..maxItemStack"; return false; }
            if (r.Gold > currencies.MaxOf(EnhanceData.GoldCurrencyId) || currencies.IsPaid(EnhanceData.GoldCurrencyId)) { error = w + "gold exceeds the currency cap"; return false; }
        }
        error = string.Empty;
        return true;
    }
}
