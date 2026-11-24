// PetData.cs : 판다 펫 데이터(서버 구동 시 로드되는 불변 데이터)와 플레이어가 가진 펫 상태(PlayerPets)
using System;
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>판다 펫 규칙 상수. 표(기획 데이터)가 아니라 코드에 두는 값들이다.</summary>
public static class PetRules
{
    public const int MaxTier = 5;                       // 단계 수(1~5). 캐릭터마다 단계별로 한 마리씩 가진다
    public const uint MaxLevelCap = 255;                // 레벨 표 행 수의 절대 상한(저장/패킷이 1바이트)
    public const uint MaxHeroBonusPermille = 500;       // 영웅 기본 능력치 대비 보정 상한(1000분율). 표 값이 이를 넘으면 로드를 거부한다
    public const uint MaxStatPercent = 100000;          // 판다 공격력 배율 상한(%)

    public const float EatRange = 6.0f;                 // 장착한 판다가 먹이를 먹으러 갈 수 있는 영웅과의 최대 거리(units)
    public const uint FeedIntervalMs = 200;             // 먹이 검사 간격(존 논리 시간). 이 간격마다 지면의 먹이 목록만 훑는다
    public const float RunSpeed = 8.0f;                 // 판다가 먹이까지 달리는 속도(units/sec). 먹는 연출이 도착하기까지의 시간 계산에만 쓴다
    public const uint MaxArriveMs = 1500;               // 도착 시간의 상한(연출 시간)
    public const float AttackRange = 10.0f;             // 판다가 몬스터를 공격할 수 있는 영웅과 몬스터 사이의 최대 거리(units)
    public const float OwnerEatRange = 12.0f;           // 소유권 시간 중 처치자의 판다가 먹을 수 있는 거리(units). 원거리로 잡아도 처치자가 먹이로 갈 시간을 준다
    public const uint FeedRecheckMs = 400;              // 먹을 판다가 없는 먹이를 다시 검사하기까지의 간격(ms). 먹이마다 따로 센다
    public const uint HitWindupMs = 220;                // 판다 공격 통지 뒤 구르기 시작까지의 예비동작 시간(클라이언트 연출과 같은 값)
    public const float RollSpeed = 14.0f;               // 판다가 대상에게 구르는 속도(units/sec). 피해가 연출의 충돌 순간에 맞게 적용되도록 지연 계산에만 쓴다
    public const uint HitDelayMaxMs = 900;              // 통지에서 피해 적용까지의 상한(ms)
    public const uint TargetKeepMs = 4000;              // 영웅이 몬스터와 싸운 뒤 판다가 그 몬스터를 계속 노리는 시간(ms)
}

/// <summary>판다 한 단계의 정의. 기획 데이터의 PetTier 시트에 대응한다.</summary>
public sealed class PetTierTemplate
{
    public uint Tier;                   // 1~PetRules.MaxTier
    public string Name = string.Empty;
    public uint UnlockLevel;            // 영웅이 이 레벨 이상이어야 얻거나 살 수 있다
    public uint PriceCurrencyId;        // 구매 재화(Price 0이면 0)
    public uint Price;                  // 0이면 UnlockLevel 에 이르면 무료로 지급된다
    public uint Attack;                 // 판다 자신의 공격력(레벨 1, 배율 100%). 영웅 공격력에는 더해지지 않는다
    public uint AttackIntervalMs;       // 판다가 굴러서 공격하는 간격(ms)
    public uint HpBonusPermille;        // 판다 최대 레벨에서 영웅 최대 체력에 더해지는 비율(1000분율)
    public uint DefenseBonusPermille;   // 판다 최대 레벨에서 영웅 방어력에 더해지는 비율(1000분율)

    public bool IsFree => Price == 0;
}

/// <summary>
/// 판다 펫 데이터. 단계 표(PetTier), 레벨 표(PetLevel: 필요 경험치, 판다 공격력 배율, 영웅 보정 진행도), 먹이 표(PetFood: 아이템 ID -> 경험치)로 이루어진다.
/// 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.
/// </summary>
public sealed class PetData
{
    public sealed class LevelRow
    {
        public uint Level;              // 1부터 연속
        public uint ExpToNext;          // 이 레벨에서 다음 레벨까지 필요한 경험치. 마지막(최대) 레벨은 0
        public uint StatPercent;        // 판다 공격력 배율(%). 레벨 1은 100
        public uint BonusPermille;      // 영웅 보정 진행도(1000분율). 최대 레벨은 1000, 줄어들지 않는다
    }

    private readonly PetTierTemplate?[] _tiers = new PetTierTemplate?[PetRules.MaxTier + 1];
    private readonly List<LevelRow> _levels = new List<LevelRow>();
    private readonly Dictionary<uint, uint> _food = new Dictionary<uint, uint>();
    private int _tierCount;

    /// <summary>단계를 추가한다. 단계가 범위 밖이거나 이미 있으면 false.</summary>
    public bool AddTier(PetTierTemplate t)
    {
        if (t.Tier < 1 || t.Tier > PetRules.MaxTier || _tiers[t.Tier] != null)
            return false;
        _tiers[t.Tier] = t;
        ++_tierCount;
        return true;
    }

    /// <summary>레벨 행을 추가한다. 레벨은 1부터 순서대로 하나씩 더해야 한다. 어긋나면 false.</summary>
    public bool AddLevel(LevelRow row)
    {
        if (row.Level != (uint)_levels.Count + 1)
            return false;
        _levels.Add(row);
        return true;
    }

    /// <summary>먹이를 추가한다. 아이템 ID가 0이거나 이미 있으면 false.</summary>
    public bool AddFood(uint itemId, uint exp) => itemId != 0 && _food.TryAdd(itemId, exp);

    public int TierCount => _tierCount;
    public int FoodCount => _food.Count;

    /// <summary>정의된 단계가 하나라도 있는지. 없으면 펫 시스템 전체가 꺼진다.</summary>
    public bool Enabled => _tierCount != 0 && _levels.Count != 0;

    /// <summary>펫 최대 레벨(= 레벨 행 수). 행이 없으면 0.</summary>
    public uint MaxLevel => (uint)_levels.Count;

    public PetTierTemplate? FindTier(uint tier) => tier >= 1 && tier <= PetRules.MaxTier ? _tiers[tier] : null;

    /// <summary>그 레벨에서 다음 레벨까지 필요한 경험치. 최대 레벨이거나 범위 밖이면 0.</summary>
    public uint ExpToNext(uint level) => level >= 1 && level <= _levels.Count ? _levels[(int)level - 1].ExpToNext : 0;

    /// <summary>레벨을 1..MaxLevel 범위로 보정한다. 행이 없으면 1.</summary>
    public uint ClampLevel(uint level) => _levels.Count == 0 ? 1 : Math.Clamp(level, 1u, (uint)_levels.Count);

    /// <summary>먹이 아이템의 경험치. 먹이가 아니면 0.</summary>
    public uint FoodExp(uint itemId) => _food.TryGetValue(itemId, out uint e) ? e : 0;

    public bool IsFood(uint itemId) => _food.ContainsKey(itemId);

    /// <summary>판다 자신의 공격력(단계 기본 공격력 x 레벨 배율). 정의되지 않은 단계는 0.</summary>
    public int AttackOf(uint tier, uint level)
    {
        PetTierTemplate? t = FindTier(tier);
        if (t == null || _levels.Count == 0)
            return 0;
        long v = (long)t.Attack * _levels[(int)ClampLevel(level) - 1].StatPercent / 100;
        return (int)Math.Min(v, int.MaxValue);
    }

    /// <summary>
    /// 영웅 능력치에 판다 보정을 더한다(MaxHp, Defense 만). 보정 = 영웅 값 x 단계 보정 비율 x 레벨 진행도. 공격력, 사거리, 속도에는 영향이 없다.
    /// 정의되지 않은 단계(0 포함)는 그대로 돌려준다.
    /// </summary>
    public CombatStats ApplyHeroBonus(CombatStats s, uint tier, uint level)
    {
        PetTierTemplate? t = FindTier(tier);
        if (t == null || _levels.Count == 0)
            return s;
        long progress = _levels[(int)ClampLevel(level) - 1].BonusPermille;
        s.MaxHp = AddPermille(s.MaxHp, (long)t.HpBonusPermille * progress / 1000);
        s.Defense = AddPermille(s.Defense, (long)t.DefenseBonusPermille * progress / 1000);
        return s;
    }

    private static int AddPermille(int v, long permille) => (int)Math.Min((long)int.MaxValue, v + (long)v * permille / 1000);

    /// <summary>
    /// 값 범위와 참조를 검사한다. 첫 번째 오류만 설명으로 돌려준다.
    /// 검사 항목: 단계는 1부터 연속, 유료 단계의 구매 재화는 Currency 표에 있어야 하고 무료 단계는 재화를 적지 않는다, 영웅 보정은 상한 이하,
    /// 레벨은 1~255개·1레벨 배율 100·배율/진행도가 줄지 않음·최대 레벨의 진행도 1000·마지막이 아닌 레벨의 필요 경험치 1 이상·마지막은 0, 먹이 경험치 1 이상.
    /// </summary>
    public bool Validate(CurrencyData currencies, out string error)
    {
        error = string.Empty;
        if (_tierCount == 0 && _levels.Count == 0 && _food.Count == 0)
            return true;            // 표가 없으면 펫 시스템을 쓰지 않는다
        if (_tierCount == 0 || _levels.Count == 0)
        {
            error = "pet: PetTier and PetLevel must both have rows";
            return false;
        }

        for (uint tier = 1; tier <= (uint)PetRules.MaxTier; ++tier)
        {
            PetTierTemplate? t = _tiers[tier];
            if (t == null)
            {
                if (tier <= (uint)_tierCount) { error = $"pet tier {tier}: tiers must be consecutive from 1"; return false; }
                continue;
            }
            if (tier > (uint)_tierCount) { error = $"pet tier {tier}: tiers must be consecutive from 1"; return false; }
            if (string.IsNullOrEmpty(t.Name)) { error = $"pet tier {tier}: name is required"; return false; }
            if (t.UnlockLevel < 1) { error = $"pet tier {tier}: unlockLevel must be >= 1"; return false; }
            if (t.AttackIntervalMs < 1) { error = $"pet tier {tier}: attackIntervalMs must be >= 1"; return false; }
            if (t.HpBonusPermille > PetRules.MaxHeroBonusPermille || t.DefenseBonusPermille > PetRules.MaxHeroBonusPermille)
            {
                error = $"pet tier {tier}: hero bonus must be <= {PetRules.MaxHeroBonusPermille} permille";
                return false;
            }
            if (t.Price == 0 && t.PriceCurrencyId != 0) { error = $"pet tier {tier}: a free tier must not name a currency"; return false; }
            if (t.Price != 0 && currencies.MaxOf(t.PriceCurrencyId) == 0) { error = $"pet tier {tier}: unknown currency {t.PriceCurrencyId}"; return false; }
        }

        if (_levels.Count > PetRules.MaxLevelCap) { error = $"pet: at most {PetRules.MaxLevelCap} levels"; return false; }
        for (int i = 0; i < _levels.Count; ++i)
        {
            LevelRow r = _levels[i];
            bool last = i == _levels.Count - 1;
            if (i == 0 && r.StatPercent != 100) { error = "pet level 1: statPercent must be 100"; return false; }
            if (r.StatPercent < 100 || r.StatPercent > PetRules.MaxStatPercent) { error = $"pet level {r.Level}: statPercent must be 100..{PetRules.MaxStatPercent}"; return false; }
            if (r.BonusPermille > 1000) { error = $"pet level {r.Level}: bonusPermille must be 0..1000"; return false; }
            if (i > 0 && (r.StatPercent < _levels[i - 1].StatPercent || r.BonusPermille < _levels[i - 1].BonusPermille))
            {
                error = $"pet level {r.Level}: statPercent and bonusPermille must not decrease";
                return false;
            }
            if (!last && r.ExpToNext < 1) { error = $"pet level {r.Level}: expToNext must be >= 1"; return false; }
            if (last && r.ExpToNext != 0) { error = $"pet level {r.Level}: the last level must have expToNext 0"; return false; }
            if (last && r.BonusPermille != 1000) { error = $"pet level {r.Level}: the last level must have bonusPermille 1000"; return false; }
        }

        foreach (KeyValuePair<uint, uint> f in _food)
            if (f.Value < 1) { error = $"pet food {f.Key}: exp must be >= 1"; return false; }
        return true;
    }
}

/// <summary>
/// 플레이어(캐릭터) 한 명이 가진 펫. 단계(1~MaxTier)마다 독립된 한 마리(레벨/경험치)이고, 장착은 한 마리만 한다. 경험치는 장착한 판다만 얻는다.
/// 힙 할당 없이 고정 배열로 들고 있다. 존 스레드에서만 접근한다.
/// </summary>
public sealed class PlayerPets
{
    public struct Slot
    {
        public byte Level;      // 0이면 갖고 있지 않다
        public uint Exp;        // 현재 레벨에서 쌓은 경험치. 최대 레벨이면 0
    }

    private readonly Slot[] _slots = new Slot[PetRules.MaxTier + 1];

    /// <summary>장착한 단계. 0이면 장착한 판다가 없다.</summary>
    public byte Equipped { get; private set; }

    /// <summary>가진 판다 수.</summary>
    public int OwnedCount { get; private set; }

    public bool Owns(uint tier) => tier >= 1 && tier <= PetRules.MaxTier && _slots[tier].Level != 0;

    /// <summary>그 단계 판다의 레벨. 없으면 0.</summary>
    public uint LevelOf(uint tier) => tier >= 1 && tier <= PetRules.MaxTier ? _slots[tier].Level : 0u;

    /// <summary>그 단계 판다의 현재 레벨 경험치. 없으면 0.</summary>
    public uint ExpOf(uint tier) => tier >= 1 && tier <= PetRules.MaxTier ? _slots[tier].Exp : 0u;

    /// <summary>판다를 새로 얻는다(레벨 1, 경험치 0). 범위 밖 단계거나 이미 갖고 있으면 false.</summary>
    public bool Add(uint tier)
    {
        if (tier < 1 || tier > PetRules.MaxTier || _slots[tier].Level != 0)
            return false;
        _slots[tier] = new Slot { Level = 1, Exp = 0 };
        ++OwnedCount;
        return true;
    }

    /// <summary>저장된 값으로 되돌린다(입장 때). 레벨/경험치는 표에 맞게 보정하고, 레벨 0이거나 단계가 범위 밖이면 무시한다.</summary>
    public bool Restore(PetData data, uint tier, uint level, uint exp)
    {
        if (tier < 1 || tier > PetRules.MaxTier || level == 0 || _slots[tier].Level != 0 || data.FindTier(tier) == null)
            return false;
        uint lv = data.ClampLevel(level);
        uint need = data.ExpToNext(lv);
        _slots[tier] = new Slot { Level = (byte)lv, Exp = need == 0 ? 0 : Math.Min(exp, need - 1) };      // 표가 바뀌어 넘치는 값은 보정한다
        ++OwnedCount;
        return true;
    }

    /// <summary>갖고 있는 판다의 레벨과 그 레벨 안의 경험치를 바로 정한다. 레벨은 표 범위로, 경험치는 그 레벨의 필요량 미만으로 보정한다(최대 레벨은 0). 갖고 있지 않으면 false. 운영/시험용이다.</summary>
    public bool SetLevel(PetData data, uint tier, uint level, uint exp = 0)
    {
        if (!Owns(tier) || level == 0)
            return false;
        uint lv = data.ClampLevel(level), need = data.ExpToNext(lv);
        _slots[tier] = new Slot { Level = (byte)lv, Exp = need == 0 ? 0 : Math.Min(exp, need - 1) };
        return true;
    }

    /// <summary>갖고 있는 판다의 경험치를 줄인다. 지금 레벨 안에서 0 까지만 줄고 레벨은 내려가지 않는다. 갖고 있지 않거나 최대 레벨이거나 amount 가 0 이면 false. 운영/시험용이다.</summary>
    public bool SubExp(PetData data, uint tier, uint amount)
    {
        if (tier < 1 || tier > PetRules.MaxTier || amount == 0 || _slots[tier].Level == 0 || _slots[tier].Level >= data.MaxLevel)
            return false;
        _slots[tier].Exp = _slots[tier].Exp > amount ? _slots[tier].Exp - amount : 0;
        return true;
    }

    /// <summary>장착한다. tier 0이면 해제한다. 갖고 있지 않은 단계는 false.</summary>
    public bool Equip(uint tier)
    {
        if (tier != 0 && !Owns(tier))
            return false;
        Equipped = (byte)tier;
        return true;
    }

    /// <summary>
    /// 장착한 판다에게 경험치를 준다. 필요량을 채우면 레벨이 오른다(여러 번 가능). 최대 레벨이거나 장착한 판다가 없으면 false.
    /// </summary>
    public bool AddExp(PetData data, uint amount, out bool levelUp) => AddExp(data, Equipped, amount, out levelUp);

    /// <summary>지정한 단계의 판다에게 경험치를 준다(운영 명령용). 갖고 있지 않거나 최대 레벨이면 false.</summary>
    public bool AddExp(PetData data, uint tier, uint amount, out bool levelUp)
    {
        levelUp = false;
        if (tier < 1 || tier > PetRules.MaxTier || amount == 0 || _slots[tier].Level == 0 || _slots[tier].Level >= data.MaxLevel)
            return false;

        ulong exp = (ulong)_slots[tier].Exp + amount;
        uint level = _slots[tier].Level;
        while (level < data.MaxLevel && exp >= data.ExpToNext(level))
        {
            exp -= data.ExpToNext(level);
            ++level;
        }
        levelUp = level != _slots[tier].Level;
        _slots[tier].Level = (byte)level;
        _slots[tier].Exp = level >= data.MaxLevel ? 0 : (uint)exp;
        return true;
    }

    /// <summary>장착한 판다가 지금 경험치를 받을 수 있는지(장착 중이고 최대 레벨이 아님).</summary>
    public bool CanEat(PetData data) => Equipped != 0 && _slots[Equipped].Level != 0 && _slots[Equipped].Level < data.MaxLevel;

    /// <summary>모두 비운다(입장 때 복원 전).</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        Equipped = 0;
        OwnedCount = 0;
    }
}
