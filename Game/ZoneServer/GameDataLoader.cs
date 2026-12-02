// GameDataLoader.cs : 게임 데이터(JSON) 폴더에서 영웅/몬스터/보스/차단 맵을 읽는다.
using System;
using System.Collections.Generic;
using System.IO;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

/// <summary>
/// XlsxConverter가 만든 JSON을 읽어 ZoneCore 데이터 객체로 옮긴다.
/// 파일 형식(알 수 없는 키/enum 이름)은 JsonTableLoader이, 값 범위는 생성된 Table.Validate가, 서로 간의 참조는 각 데이터의 Validate가 검사한다.
/// 실패하면 원인을 로그로 남기고 null/false를 돌려준다.
/// </summary>
public static class GameDataLoader
{
    /// <summary>차단 맵 셀 한 변의 길이(서버와 봇이 같은 값을 써야 같은 판정이 된다).</summary>
    public const float BlockCellSize = BlockMap.DefaultCellSize;

    private static bool ReadTable<TTable>(string dir, string fileName, out TTable? table, Action<TTable, List<string>> validate) where TTable : class
    {
        string path = Path.Combine(dir, fileName);
        if (!JsonTableLoader.TryLoadFile(path, out table, out string error))
        {
            LogManager.Error("[GameData] load failed. {0}", error);
            return false;
        }

        List<string> errors = new List<string>();
        validate(table!, errors);
        if (errors.Count > 0)
        {
            foreach (string e in errors)
                LogManager.Error("[GameData] {0}: {1}", path, e);
            table = null;
            return false;
        }
        return true;
    }

    internal enum ReadResult { Missing, Ok, Failed }

    /// <summary>파일이 없으면 Missing(오류 아님), 있는데 읽기/검증에 실패하면 Failed.</summary>
    internal static ReadResult ReadOptional<TTable>(string dir, string fileName, out TTable? table, Action<TTable, List<string>> validate) where TTable : class
    {
        table = null;
        if (!File.Exists(Path.Combine(dir, fileName)))
        {
            LogManager.Info("[GameData] {0} not found. treated as empty. dir={1}", fileName, dir);
            return ReadResult.Missing;
        }
        return ReadTable(dir, fileName, out table, validate) ? ReadResult.Ok : ReadResult.Failed;
    }

    /// <summary>
    /// 선택 파일을 읽어 load 에 넘긴다. 파일이 없으면 load 를 부르지 않고 true(빈 데이터로 둔다).
    /// 읽기/검증에 실패했거나 load 가 false 를 돌려주면 false.
    /// </summary>
    private static bool LoadOptional<TTable>(string dir, string fileName, Action<TTable, List<string>> validate, Func<TTable, bool> load) where TTable : class
    {
        ReadResult read = ReadOptional(dir, fileName, out TTable? table, validate);
        return read != ReadResult.Failed && (read == ReadResult.Missing || load(table!));
    }

    /// <summary>템플릿 등록 결과를 확인한다. 중복이면 로그를 남기고 false.</summary>
    private static bool Registered(bool added, string kind, uint id)
    {
        if (!added)
            LogManager.Error("[GameData] duplicate {0} id. id={1}", kind, id);
        return added;
    }

    /// <summary>Hero.json(필수) + Status.json/Skill.json/HeroSkill.json(있으면)을 읽는다.</summary>
    public static HeroData? LoadHeroes(string dir)
    {
        if (!ReadTable(dir, HeroRow.FileName, out HeroTable? heroes, (t, e) => t.Validate(e)))
            return null;

        HeroData data = new HeroData();
        foreach (HeroRow r in heroes!.Hero)
        {
            HeroTemplate h = new HeroTemplate
            {
                Id = r.Id,
                Name = r.Name,
                Speed = (float)r.Speed,
            };
            h.Stats.MaxHp = r.MaxHp;
            h.Stats.Attack = r.Attack;
            h.Stats.Defense = r.Defense;
            h.Stats.AttackRange = (float)r.AttackRange;
            h.Stats.AttackIntervalMs = r.AttackIntervalMs;
            h.Stats.MaxMp = r.MaxMp;
            h.Stats.HpRegen = r.HpRegen;
            h.Stats.MpRegen = r.MpRegen;
            if (!Registered(data.AddHero(h), "hero", r.Id))
                return null;
        }

        if (!LoadOptional(dir, StatusRow.FileName, (t, e) => t.Validate(e), (StatusTable statuses) =>
            {
                foreach (StatusRow r in statuses!.Status)
                {
                    StatusTemplate t = new StatusTemplate
                    {
                        Id = r.Id,
                        Name = r.Name,
                        Kind = r.Kind,
                        Target = r.Target,
                        DurationMs = r.DurationMs,
                        TickMs = r.TickMs,
                        DamagePercent = r.DamagePercent,
                        FlatDamage = r.FlatDamage,
                        AttackPercent = r.AttackPercent,
                        DefensePercent = r.DefensePercent,
                        SpeedPercent = r.SpeedPercent,
                        HealPercent = r.HealPercent,
                        FlatHeal = r.FlatHeal,
                    };
                    if (!Registered(data.AddStatus(t), "status", r.Id))
                        return false;
                }
                return true;
            }))
            return null;

        if (!LoadOptional(dir, SkillRow.FileName, (t, e) => t.Validate(e), (SkillTable skills) =>
            {
                foreach (SkillRow r in skills!.Skill)
                {
                    SkillTemplate s = new SkillTemplate
                    {
                        Id = r.Id,
                        Name = r.Name,
                        Shape = r.Shape,
                        DamagePercent = r.DamagePercent,
                        FlatDamage = r.FlatDamage,
                        Range = (float)r.Range,
                        Radius = (float)r.Radius,
                        CooldownMs = r.CooldownMs,
                        MaxTargets = r.MaxTargets,
                        CastTimeMs = r.CastTimeMs,
                        ProjectileSpeed = (float)r.ProjectileSpeed,
                        StatusId = r.StatusId,
                        Target = r.Target,
                        HealPercent = r.HealPercent,
                        FlatHeal = r.FlatHeal,
                        Angle = (float)r.Angle,
                        MpCost = r.MpCost,
                        ThreatBonusPercent = r.ThreatBonusPercent,
                        TauntMs = r.TauntMs,
                        KnockbackDistance = (float)r.KnockbackDistance,
                    };
                    if (!Registered(data.AddSkill(s), "skill", r.Id))
                        return false;
                }

                ReadResult linkRead = ReadOptional(dir, HeroSkillRow.FileName, out HeroSkillTable? links, (t, e) => t.Validate(e));
                if (linkRead == ReadResult.Failed)
                    return false;
                if (linkRead == ReadResult.Ok)
                {
                    foreach (HeroSkillRow r in links!.HeroSkill)
                    {
                        if ((r.Price > 0 && r.PriceCurrencyId == 0) || !data.AssignSkill(r.HeroId, r.SkillId, r.UnlockLevel, r.PriceCurrencyId, r.Price, r.Slot))
                        {
                            LogManager.Error("[GameData] hero-skill link rejected (unknown hero/skill, duplicate, more than {0} skills, a price without a currency, a shop skill with a fixed slot, or a bad/duplicate fixed slot). heroId={1}, skillId={2}",
                                GameConsts.MaxHeroSkills, r.HeroId, r.SkillId);
                            return false;
                        }
                    }
                }
                else
                {
                    LogManager.Warning("[GameData] {0} has skills but {1} is missing: no hero can use them.", SkillRow.FileName, HeroSkillRow.FileName);
                }
                return true;
            }))
            return null;

        if (!data.Validate(out string error))
        {
            LogManager.Error("[GameData] hero validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. heroes={0}, skills={1}, statuses={2}", data.HeroCount, data.SkillCount, data.StatusCount);
        return data;
    }

    /// <summary>Monster.json + Spawn.json(둘 다 필수)을 읽는다.</summary>
    public static MonsterData? LoadMonsters(string dir)
    {
        if (!ReadTable(dir, MonsterRow.FileName, out MonsterTable? monsters, (t, e) => t.Validate(e)))
            return null;
        if (!ReadTable(dir, SpawnRow.FileName, out SpawnTable? spawns, (t, e) => t.Validate(e)))
            return null;

        MonsterData data = new MonsterData();
        foreach (MonsterRow r in monsters!.Monster)
        {
            MonsterTemplate t = new MonsterTemplate
            {
                Id = r.Id,
                Name = r.Name,
                Speed = (float)r.Speed,
                AggroRange = (float)r.AggroRange,
                LeashRange = (float)r.LeashRange,
                RespawnMs = r.RespawnMs,
                AssistRange = (float)r.AssistRange,
                SkillId = r.SkillId,
            };
            t.Stats.MaxHp = r.MaxHp;
            t.Stats.Attack = r.Attack;
            t.Stats.Defense = r.Defense;
            t.Stats.AttackRange = (float)r.AttackRange;
            t.Stats.AttackIntervalMs = r.AttackIntervalMs;
            if (!Registered(data.AddMonster(t), "monster", r.Id))
                return null;
        }

        foreach (SpawnRow r in spawns!.Spawn)
        {
            data.AddSpawn(new SpawnEntry
            {
                ZoneId = r.ZoneId,
                MonsterId = r.MonsterId,
                Count = r.Count,
                X = (float)r.X,
                Y = (float)r.Y,
                Radius = (float)r.Radius,
            });
        }

        if (!data.Validate(out string error))
        {
            LogManager.Error("[GameData] validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. monsters={0}, spawns={1}", data.MonsterCount, data.Spawns.Count);
        return data;
    }

    /// <summary>DropGroup.json(드롭 그룹표)과 Monster 표의 DropGroupId 로 몬스터별 아이템 드롭(택일 + 독립)을 만든다. 그룹이 없으면 드롭 없는 데이터(빈 테이블). 형식, 그룹 참조, 몬스터 참조가 틀리면 null.</summary>
    public static DropData? LoadDrops(string dir, MonsterData monsters)
    {
        DropData data = new DropData();
        DropGroupSet? groups = DropGroupSet.Load(dir, out string gerror);
        if (groups == null)
        {
            LogManager.Error("[GameData] drop group failed. {0}", gerror);
            return null;
        }
        foreach (KeyValuePair<uint, List<DropGroupRow>> m in groups.ByMonster())
            foreach (DropGroupRow r in m.Value)
            {
                DropEntry entry = new DropEntry { ItemId = r.RefId, ChancePermille = r.ChancePermille, MinCount = r.MinCount, MaxCount = r.MaxCount, Rolls = r.Rolls };
                if (r.Kind == DropGroupKind.ItemPick)
                    data.AddPick(m.Key, entry);
                else if (r.Kind == DropGroupKind.ItemEach)
                    data.Add(m.Key, entry);
            }

        if (!data.Validate(monsters, out string error))
        {
            LogManager.Error("[GameData] drop validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. drops={0}", data.EntryCount);
        return data;
    }

    /// <summary>
    /// Level.json(레벨 표)과 MonsterExp.json(몬스터 경험치)을 읽는다. 둘 다 선택이며, 없으면 레벨 없는 데이터(MaxLevel 0)를 돌려준다.
    /// 몬스터 경험치의 몬스터 ID가 Monster 표에 없으면 실패한다. 형식이 틀리면 null.
    /// </summary>
    /// <summary>전투력 가중치 파일 이름. 생성 코드 표가 아니라 손으로 쓴 JSON 객체 하나다.</summary>
    public const string CombatPowerFileName = "CombatPower.json";

    /// <summary>전투력 가중치를 읽는다. 파일이 없으면 기본 가중치, 있는데 형식이 틀리거나 값이 범위를 벗어나면 null(구동 중단).</summary>
    public static CombatPowerData? LoadCombatPower(string dir)
    {
        ReadResult read = ReadOptional(dir, CombatPowerFileName, out CombatPowerData? data, (t, e) =>
        {
            if (!t.Validate(out string error))
                e.Add(error);
        });
        if (read == ReadResult.Failed)
            return null;
        return data ?? new CombatPowerData();
    }

    public static LevelData? LoadLevels(string dir, MonsterData monsters)
    {
        LevelData data = new LevelData();
        if (!LoadOptional(dir, LevelRow.FileName, (t, e) => { }, (LevelTable levels) =>
            {
                foreach (LevelRow r in levels!.Level)
                {
                    if (!data.AddLevel(new LevelData.Row { Level = r.Level, ExpToNext = r.ExpToNext, StatPercent = r.StatPercent }))
                    {
                        LogManager.Error("[GameData] level rows must be consecutive from 1. level={0}", r.Level);
                        return false;
                    }
                }
                if (!data.Validate(out string error))
                {
                    LogManager.Error("[GameData] level validation failed. {0}", error);
                    return false;
                }
                return true;
            }))
            return null;

        if (!LoadOptional(dir, MonsterExpRow.FileName, (t, e) => t.Validate(e), (MonsterExpTable exps) =>
            {
                foreach (MonsterExpRow r in exps!.MonsterExp)
                {
                    if (monsters.FindMonster(r.MonsterId) == null)
                    {
                        LogManager.Error("[GameData] MonsterExp: unknown monster id. id={0}", r.MonsterId);
                        return false;
                    }
                    if (!data.AddMonsterExp(r.MonsterId, r.Exp))
                    {
                        LogManager.Error("[GameData] MonsterExp: duplicate monster id. id={0}", r.MonsterId);
                        return false;
                    }
                }
                return true;
            }))
            return null;

        LogManager.Info("[GameData] loaded. levels={0}, monsterExp={1}", data.MaxLevel, data.MonsterExpCount);
        return data;
    }

    /// <summary>
    /// PetTier.json(단계), PetLevel.json(레벨), PetFood.json(먹이)을 읽는다. 셋 다 선택이며, 모두 없으면 펫 시스템이 꺼진 데이터를 돌려준다.
    /// 구매 재화는 재화 표에 있어야 한다. 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static PetData? LoadPets(string dir, CurrencyData currencies)
    {
        PetData data = new PetData();

        if (!LoadOptional(dir, PetTierRow.FileName, (t, e) => { }, (PetTierTable tiers) =>
            {
                foreach (PetTierRow r in tiers!.PetTier)
                {
                    PetTierTemplate t = new PetTierTemplate
                    {
                        Tier = r.Tier, Name = r.Name, UnlockLevel = r.UnlockLevel, PriceCurrencyId = r.PriceCurrencyId, Price = r.Price,
                        Attack = r.Attack, AttackIntervalMs = r.AttackIntervalMs, HpBonusPermille = r.HpBonusPermille, DefenseBonusPermille = r.DefenseBonusPermille,
                    };
                    if (!data.AddTier(t))
                    {
                        LogManager.Error("[GameData] PetTier: tier out of range or duplicate. tier={0}", r.Tier);
                        return false;
                    }
                }
                return true;
            }))
            return null;

        if (!LoadOptional(dir, PetLevelRow.FileName, (t, e) => { }, (PetLevelTable levels) =>
            {
                foreach (PetLevelRow r in levels!.PetLevel)
                {
                    if (!data.AddLevel(new PetData.LevelRow { Level = r.Level, ExpToNext = r.ExpToNext, StatPercent = r.StatPercent, BonusPermille = r.BonusPermille }))
                    {
                        LogManager.Error("[GameData] pet level rows must be consecutive from 1. level={0}", r.Level);
                        return false;
                    }
                }
                return true;
            }))
            return null;

        if (!LoadOptional(dir, PetFoodRow.FileName, (t, e) => { }, (PetFoodTable foods) =>
            {
                foreach (PetFoodRow r in foods!.PetFood)
                {
                    if (!data.AddFood(r.ItemId, r.Exp))
                    {
                        LogManager.Error("[GameData] PetFood: itemId is 0 or duplicate. itemId={0}", r.ItemId);
                        return false;
                    }
                }
                return true;
            }))
            return null;

        if (!data.Validate(currencies, out string error))
        {
            LogManager.Error("[GameData] pet validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. petTiers={0}, petLevels={1}, petFood={2}", data.TierCount, data.MaxLevel, data.FoodCount);
        return data;
    }

    /// <summary>
    /// Currency.json(재화 정의)과 MonsterCurrency.json(몬스터 처치 보상)을 읽는다. 둘 다 선택이며, 없으면 재화 없는 데이터를 돌려준다.
    /// 보상의 몬스터 ID는 Monster 표에 있어야 한다. 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static CurrencyData? LoadCurrencies(string dir, MonsterData monsters)
    {
        CurrencyData data = new CurrencyData();
        if (!LoadOptional(dir, CurrencyRow.FileName, (t, e) => { }, (CurrencyTable currencies) =>
            {
                foreach (CurrencyRow r in currencies!.Currency)
                    if (!data.AddCurrency(new CurrencyData.Currency { Id = r.Id, Name = r.Name, MaxAmount = r.MaxAmount, Paid = r.Paid }))
                    {
                        LogManager.Error("[GameData] Currency: id is zero or duplicated. id={0}", r.Id);
                        return false;
                    }
                return true;
            }))
            return null;

        if (!LoadOptional(dir, MonsterCurrencyRow.FileName, (t, e) => { }, (MonsterCurrencyTable rewards) =>
            {
                foreach (MonsterCurrencyRow r in rewards!.MonsterCurrency)
                {
                    if (monsters.FindMonster(r.MonsterId) == null)
                    {
                        LogManager.Error("[GameData] MonsterCurrency: unknown monster id. id={0}", r.MonsterId);
                        return false;
                    }
                    data.AddReward(new CurrencyData.Reward { MonsterId = r.MonsterId, CurrencyId = r.CurrencyId, MinAmount = r.MinAmount, MaxAmount = r.MaxAmount, ChancePermille = r.ChancePermille });
                }
                return true;
            }))
            return null;

        if (!data.Validate(out string error))
        {
            LogManager.Error("[GameData] currency validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. currencies={0}, monsterRewards={1}", data.CurrencyCount, data.RewardCount);
        return data;
    }

    /// <summary>
    /// Consumable.json(소모품 효과)을 읽는다. 선택이며, 없으면 소모품 없는 데이터를 돌려준다.
    /// 상태 효과 ID는 Status 표에 있어야 하고 해로운 상태(Dot/Stun/Root)는 쓸 수 없다. 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static ConsumableData? LoadConsumables(string dir, HeroData heroes)
    {
        ConsumableData data = new ConsumableData();
        if (!LoadOptional(dir, ConsumableRow.FileName, (t, e) => { }, (ConsumableTable table) =>
            {
                foreach (ConsumableRow r in table!.Consumable)
                {
                    ConsumableTemplate t = new ConsumableTemplate
                    {
                        ItemId = r.Id, Name = r.Name, HpHeal = r.HpHeal, MpHeal = r.MpHeal,
                        StatusId = r.StatusId, HotStatusId = r.HotStatusId, HeroExp = r.HeroExp, PetExp = r.PetExp, CooldownMs = r.CooldownMs, CooldownGroup = r.CooldownGroup, Teleport = r.Teleport, Material = r.Material, NoSlot = r.NoSlot,
                    };
                    if (!Registered(data.Add(t), "consumable", r.Id))
                        return false;
                }
                return true;
            }))
            return null;

        if (!data.Validate(heroes, out string error))
        {
            LogManager.Error("[GameData] consumable validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. consumables={0}", data.Count);
        return data;
    }

    /// <summary>
    /// Rank.json(계급표)과 RankRule.json(공적치 규칙)을 읽는다. 둘 다 선택이며 없으면 계급 기능이 꺼진다. 계급 번호가 0부터 이어지고 레벨/공적치/보너스가 줄지 않아야 한다.
    /// 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static RankData? LoadRanks(string dir, LevelData? levels = null)
    {
        RankData data = new RankData();
        if (!LoadOptional(dir, RankRow.FileName, (t, e) => { }, (RankTable table) =>
            {
                foreach (RankRow r in table!.Rank)
                {
                    if (levels != null && levels.MaxLevel != 0 && r.MinLevel > levels.MaxLevel)
                    {
                        LogManager.Error("[GameData] Rank: MinLevel is above the max level, so the rank can never be reached. rank={0}, minLevel={1}", r.Rank, r.MinLevel);
                        return false;
                    }
                    if (!data.Add(r))
                    {
                        LogManager.Error("[GameData] Rank: rows must be numbered 0.. in order, named, with the first rank free and level/merit/bonus never decreasing. rank={0}", r.Rank);
                        return false;
                    }
                }
                return true;
            }))
            return null;
        ReadResult ruleRead = ReadOptional(dir, RankRuleRow.FileName, out RankRuleTable? rules, (t, e) => { });
        if (ruleRead == ReadResult.Failed)
            return null;
        if (ruleRead == ReadResult.Ok && rules!.RankRule.Count > 0 && !data.SetRule(rules.RankRule[0].MeritExpDivisor, rules.RankRule[0].BossMeritMultiplier))
        {
            LogManager.Error("[GameData] RankRule: MeritExpDivisor must be 1 or more and BossMeritMultiplier 1..10000");
            return null;
        }
        LogManager.Info("[GameData] loaded. ranks={0}", data.Count);
        return data;
    }

    /// <summary>Equip.json(장비표)을 읽는다. 파일이 없으면 내장 기본표(EquipDefaults)를 쓴다. 형식이 틀리거나 검증에 실패하면 null.</summary>
    public static EquipData? LoadEquips(string dir)
    {
        EquipData data = new EquipData();
        ReadResult read = ReadOptional(dir, EquipRow.FileName, out EquipTable? table, (t, e) => { });
        if (read == ReadResult.Failed)
            return null;
        if (read == ReadResult.Ok)
        {
            foreach (EquipRow r in table!.Equip)
            {
                if (!data.Add(r))
                {
                    LogManager.Error("[GameData] Equip: slot 0..4, tier 1..6, named, no duplicates, bonuses 0..10000 and never decreasing as the tier rises. slot={0}, tier={1}", r.Slot, r.Tier);
                    return null;
                }
            }
        }
        if (read == ReadResult.Missing)
        {
            // 파일이 없어도 장비 기능은 켠다: 내장 기본표(EquipDefaults)를 쓴다. 파일을 두면 그 표가 우선한다.
            foreach (EquipRow r in EquipDefaults.Rows())
                data.Add(r);
            LogManager.Warning("[GameData] Equip.json not found; using the built-in equipment table. dir={0}", dir);
        }
        else if (data.Count == 0)
            LogManager.Warning("[GameData] Equip.json is empty; the equipment feature is off (give/equip admin commands answer NoData). dir={0}", dir);
        LogManager.Info("[GameData] loaded. equips={0}", data.Count);
        return data;
    }

    /// <summary>DropGroup.json 의 장비 행(Kind 3)을 몬스터별 장비 드롭으로 만든다. 그룹이 없으면 빈 데이터(아무것도 떨어뜨리지 않음). 몬스터 ID가 Monster 표에 없거나 장비 칸이 Equip 표에 없으면 null.</summary>
    public static EquipDropData? LoadEquipDrops(string dir, MonsterData monsters, EquipData equips)
        => LoadTierDrops(dir, DropGroupKind.Equip, new EquipDropData(), (m, r) => new EquipDropRow { MonsterId = m, Slot = r.RefId, Tier = r.Tier, ChancePermille = r.ChancePermille },
            "equip drop: slot 0..4 or 255, tier 1..6, chancePermille 1..1000", d => (d.Validate(monsters, equips, out string error), error), "equip", "equipDrops");

    /// <summary>Accessory.json(장신구표)을 읽는다. 선택이며 없거나 행이 없으면 장신구 기능이 꺼진다. 형식이 틀리거나 검증에 실패하면 null.</summary>
    public static AccessoryData? LoadAccessories(string dir)
    {
        AccessoryData data = new AccessoryData();
        ReadResult read = ReadOptional(dir, AccessoryRow.FileName, out AccessoryTable? table, (t, e) => { });
        if (read == ReadResult.Missing)
        {
            LogManager.Warning("[GameData] Accessory.json not found; the accessory feature is off. dir={0}", dir);
            return data;
        }
        if (read == ReadResult.Failed)
            return null;
        foreach (AccessoryRow r in table!.Accessory)
        {
            if (!data.Add(r))
            {
                LogManager.Error("[GameData] Accessory: kind 0..5, tier 1..6, named, no duplicates, at least one effect, stats 0..10000, exp/merit 0..1000 and never decreasing as the tier rises. kind={0}, tier={1}", r.Kind, r.Tier);
                return null;
            }
        }
        if (data.Count == 0)
            LogManager.Warning("[GameData] Accessory.json is empty; the accessory feature is off. dir={0}", dir);
        LogManager.Info("[GameData] loaded. accessories={0}", data.Count);
        return data;
    }

    /// <summary>DropGroup.json 의 장신구 행(Kind 4)을 몬스터별 장신구 드롭으로 만든다. 그룹이 없으면 빈 데이터. 몬스터 ID가 Monster 표에 없거나 장신구 칸이 Accessory 표에 없으면 null.</summary>
    public static AccessoryDropData? LoadAccessoryDrops(string dir, MonsterData monsters, AccessoryData accessories)
        => LoadTierDrops(dir, DropGroupKind.Accessory, new AccessoryDropData(), (m, r) => new AccessoryDropRow { MonsterId = m, Kind = r.RefId, Tier = r.Tier, ChancePermille = r.ChancePermille },
            "accessory drop: kind 0..5 or 255, tier 1..6, chancePermille 1..1000", d => (d.Validate(monsters, accessories, out string error), error), "accessory", "accessoryDrops");

    /// <summary>
    /// 드롭 그룹의 단계 아이템 행(장비/장신구)을 몬스터별 표로 만든다. 그룹이 없으면 빈 데이터. 행 범위가 틀리거나 검증(몬스터/칸 참조)에 실패하면 null.
    /// rowRule 은 행 범위 오류 문장, label/countName 은 로그 이름이다.
    /// </summary>
    private static TData? LoadTierDrops<TRow, TData>(string dir, uint kind, TData data, Func<uint, DropGroupRow, TRow> make, string rowRule,
        Func<TData, (bool Ok, string Error)> validate, string label, string countName)
        where TRow : ITierDropRow where TData : TierDropData<TRow>
    {
        DropGroupSet? groups = DropGroupSet.Load(dir, out string gerror);
        if (groups == null)
        {
            LogManager.Error("[GameData] drop group failed. {0}", gerror);
            return null;
        }
        foreach (KeyValuePair<uint, List<DropGroupRow>> m in groups.ByMonster())
            foreach (DropGroupRow r in m.Value)
            {
                if (r.Kind != kind)
                    continue;
                if (!data.Add(make(m.Key, r)))
                {
                    LogManager.Error("[GameData] {0}. group={1}, ref={2}, tier={3}", rowRule, r.GroupId, r.RefId, r.Tier);
                    return null;
                }
            }
        (bool ok, string error) = validate(data);
        if (!ok)
        {
            LogManager.Error("[GameData] {0} drop validation failed. {1}", label, error);
            return null;
        }
        LogManager.Info("[GameData] loaded. {0}={1}", countName, data.Count);
        return data;
    }

    /// <summary>
    /// Npc.json(NPC 배치와 선물)을 읽는다. 선택이며 없으면 NPC 없이 구동한다. PetGift 의 판다 단계는 PetTier 표에 있어야 한다.
    /// 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static NpcData? LoadNpcs(string dir, PetData pets)
    {
        NpcData data = new NpcData();
        ReadResult read = ReadOptional(dir, NpcRow.FileName, out NpcTable? table, (t, e) => { });
        if (read == ReadResult.Failed)
            return null;
        if (read == ReadResult.Ok)
        {
            foreach (NpcRow r in table!.Npc)
            {
                if (!NpcData.TryParseKind(r.Kind, out NpcKind kind))
                {
                    LogManager.Error("[GameData] Npc: unknown Kind (PetGift|Talk|Shop|Promote). id={0}, kind={1}", r.Id, r.Kind);
                    return null;
                }
                if (!float.IsFinite(r.X) || !float.IsFinite(r.Y))
                {
                    LogManager.Error("[GameData] Npc: position must be finite (거리 검사가 NaN 이면 통과해 버린다). id={0}", r.Id);
                    return null;
                }
                bool gift = kind == NpcKind.PetGift;
                if (gift && pets.FindTier(r.PetTier) == null)
                {
                    LogManager.Error("[GameData] Npc: PetGift needs an existing pet tier. id={0}, tier={1}", r.Id, r.PetTier);
                    return null;
                }
                if (!data.Add(new NpcData.Npc { Id = r.Id, ZoneId = r.ZoneId, X = r.X, Y = r.Y, PetTier = gift ? r.PetTier : 0u, MinLevel = r.MinLevel, Kind = kind }))
                {
                    LogManager.Error("[GameData] Npc: id is 0 or duplicate. id={0}", r.Id);
                    return null;
                }
            }
        }
        if (read == ReadResult.Missing)
            LogManager.Warning("[GameData] {0} is missing in {1}: no NPCs, so free pet tiers are granted by level instead of by the pet npc.", NpcRow.FileName, dir);
        LogManager.Info("[GameData] loaded. npcs={0}", data.Count);
        return data;
    }

    /// <summary>
    /// Attendance.json(출석 이벤트)과 AttendanceReward.json(날짜별 보상)을 읽는다. 모두 선택이며 없으면 이벤트 없음(출석 기능 꺼짐).
    /// 보상은 재화 표의 유료가 아닌 재화 또는 소모품 표의 아이템이어야 하고, 이벤트의 모든 날에 보상이 있어야 한다. 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static AttendanceData? LoadAttendance(string dir, CurrencyData currencies, ConsumableData consumables)
    {
        AttendanceData data = new AttendanceData();
        ReadResult evRead = ReadOptional(dir, AttendanceRow.FileName, out AttendanceTable? events, (t, e) => { });
        ReadResult rwRead = ReadOptional(dir, AttendanceRewardRow.FileName, out AttendanceRewardTable? rewards, (t, e) => { });
        if (evRead == ReadResult.Failed || rwRead == ReadResult.Failed)
            return null;
        if (evRead == ReadResult.Ok)
        {
            foreach (AttendanceRow r in events!.Attendance)
                if (!Registered(data.Add(new AttendanceData.Event { Id = r.Id, Name = r.Name ?? string.Empty, Desc = r.Desc ?? string.Empty, Days = r.Days }), "attendance", r.Id))
                    return null;
        }
        if (rwRead == ReadResult.Ok)
        {
            foreach (AttendanceRewardRow r in rewards!.AttendanceReward)
            {
                AttendanceData.Event? ev = data.Find(r.EventId);
                if (ev == null)
                {
                    LogManager.Error("[GameData] attendance reward refers to an unknown event. eventId={0}, day={1}", r.EventId, r.Day);
                    return null;
                }
                ev.Rewards.Add(new AttendanceData.Reward { Day = r.Day, CurrencyId = r.CurrencyId, ItemId = r.ItemId, Count = r.Count });
            }
        }
        if (!data.Validate(currencies, consumables, GameConsts.MaxItemStack, out string error))
        {
            LogManager.Error("[GameData] attendance validation failed. {0}", error);
            return null;
        }
        LogManager.Info("[GameData] loaded. attendanceEvents={0}", data.Count);
        return data;
    }

    /// <summary>
    /// Growth.json(성장 이벤트)과 GrowthReward.json(목표별 보상)을 읽는다. 모두 선택이며 없으면 이벤트 없음(성장 이벤트 기능 꺼짐).
    /// 보상은 재화 표의 유료가 아닌 재화 또는 소모품 표의 아이템이어야 하고, 레벨 목표는 최대 레벨 이하여야 한다(levels 가 없으면 확인하지 않는다). 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static GrowthData? LoadGrowth(string dir, CurrencyData currencies, ConsumableData consumables, LevelData? levels = null)
    {
        GrowthData data = new GrowthData();
        ReadResult evRead = ReadOptional(dir, GrowthRow.FileName, out GrowthTable? events, (t, e) => { });
        ReadResult rwRead = ReadOptional(dir, GrowthRewardRow.FileName, out GrowthRewardTable? rewards, (t, e) => { });
        if (evRead == ReadResult.Failed || rwRead == ReadResult.Failed)
            return null;
        if (evRead == ReadResult.Ok)
        {
            foreach (GrowthRow r in events!.Growth)
                if (!Registered(data.Add(new GrowthData.Event { Id = r.Id, Name = r.Name ?? string.Empty, Desc = r.Desc ?? string.Empty, Days = r.Days }), "growth", r.Id))
                    return null;
        }
        if (rwRead == ReadResult.Ok)
        {
            foreach (GrowthRewardRow r in rewards!.GrowthReward)
            {
                GrowthData.Event? ev = data.Find(r.EventId);
                if (ev == null)
                {
                    LogManager.Error("[GameData] growth reward refers to an unknown event. eventId={0}, no={1}", r.EventId, r.No);
                    return null;
                }
                ev.Rewards.Add(new GrowthData.Reward { No = r.No, Cond = r.Cond, Target = r.Target, CurrencyId = r.CurrencyId, ItemId = r.ItemId, Count = r.Count });
            }
        }
        if (!data.Validate(currencies, consumables, GameConsts.MaxItemStack, levels != null ? levels.MaxLevel : 0u, out string error))
        {
            LogManager.Error("[GameData] growth validation failed. {0}", error);
            return null;
        }
        LogManager.Info("[GameData] loaded. growthEvents={0}", data.Count);
        return data;
    }

    /// <summary>승급표의 각 행이 가리키는 단계가 장비/장신구 표에 실제로 있는지 확인한다(표끼리의 짝). 어긋나면 false 와 사유.</summary>
    public static bool ValidateUpgradeTargets(EquipUpgradeData upgrades, EquipData? equips, AccessoryData? accessories, out string error)
    {
        foreach (EquipUpgradeRow r in upgrades.Rows)
        {
            bool equip = r.Category == EquipUpgradeRow.CategoryEquip;
            if (equip ? equips == null || !equips.Enabled : accessories == null || !accessories.Enabled)
            {
                error = $"equip upgrade (category {r.Category}, tier {r.Tier}): the {(equip ? "Equip" : "Accessory")} table is missing";
                return false;
            }
            int count = equip ? EquipData.Slots : AccessoryData.Kinds;
            for (uint i = 0; i < count; ++i)
                if (!(equip ? equips!.CanWear(i, r.Tier) : accessories!.CanWear(i, r.Tier)))
                {
                    error = $"equip upgrade (category {r.Category}, tier {r.Tier}): index {i} has no such tier in the {(equip ? "Equip" : "Accessory")} table";
                    return false;
                }
        }
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Enhance.json(강화 단계표)과 EquipUpgrade.json(승급표)을 읽는다. 모두 선택이며 없으면 해당 기능이 꺼진다.
    /// 강화석/보호권/승급 조각은 소모품 표에 있고 Material 표시가 된 아이템이어야 한다. 형식이나 검증이 틀리면 null.
    /// </summary>
    public static (EnhanceData, EquipUpgradeData)? LoadEnhance(string dir, CurrencyData currencies, ConsumableData consumables)
    {
        EnhanceData enhance = new EnhanceData();
        EquipUpgradeData upgrade = new EquipUpgradeData();
        ReadResult enRead = ReadOptional(dir, EnhanceRow.FileName, out EnhanceTable? en, (t, e) => { });
        ReadResult upRead = ReadOptional(dir, EquipUpgradeJsonRow.FileName, out EquipUpgradeTable? up, (t, e) => { });
        if (enRead == ReadResult.Failed || upRead == ReadResult.Failed)
            return null;
        if (enRead == ReadResult.Ok)
        {
            foreach (EnhanceRow r in en!.Enhance)
            {
                EnhanceStep l = new EnhanceStep
                {
                    Level = r.Level, RatePermille = r.RatePermille, StoneItemId = r.StoneItemId, Stones = r.Stones, Gold = r.Gold, FailDown = r.FailDown, Floor = r.Floor,
                    ProtectItemId = r.ProtectItemId, PityStepPermille = r.PityStepPermille, PityGuarantee = r.PityGuarantee, BonusPermille = r.BonusPermille,
                };
                if (!Registered(enhance.Add(l), "enhance", r.Level))
                    return null;
            }
        }
        if (upRead == ReadResult.Ok)
        {
            foreach (EquipUpgradeJsonRow r in up!.EquipUpgrade)
                if (!Registered(upgrade.Add(new Game.ZoneCore.EquipUpgradeRow { Category = r.Category, Tier = r.Tier, PieceItemId = r.PieceItemId, Pieces = r.Pieces, Gold = r.Gold }), "equipUpgrade", r.Category * 16 + r.Tier))
                    return null;
        }
        if (!enhance.Validate(currencies, consumables, GameConsts.MaxItemStack, out string error) || !upgrade.Validate(currencies, consumables, GameConsts.MaxItemStack, out error))
        {
            LogManager.Error("[GameData] enhance validation failed. {0}", error);
            return null;
        }
        LogManager.Info("[GameData] loaded. enhanceLevels={0}, equipUpgrades={1}", enhance.MaxLevel, upgrade.Count);
        return (enhance, upgrade);
    }

    /// <summary>
    /// Shop.json(상점 상품)과 Package.json/PackageReward.json(패키지 상품)을 읽는다. 모두 선택이며 없으면 빈 상점을 돌려준다.
    /// 상품의 가격 재화는 재화 표에 있는 유료가 아닌 재화, 지급 아이템은 소모품 표에 있어야 한다. 패키지는 보상이 재화/소모품이고, levels 가 있으면 보상 레벨이 최대 레벨 이하여야 한다.
    /// 형식이 틀리거나 검증에 실패하면 null.
    /// </summary>
    public static ShopData? LoadShop(string dir, CurrencyData currencies, ConsumableData consumables, LevelData? levels = null)
    {
        ShopData data = new ShopData();
        if (!LoadOptional(dir, ShopRow.FileName, (t, e) => { }, (ShopTable table) =>
            {
                foreach (ShopRow r in table!.Shop)
                {
                    if (!Registered(data.Add(new ShopData.Product { Id = r.Id, ItemId = r.ItemId, Count = r.Count == 0 ? 1u : r.Count, CurrencyId = r.CurrencyId, Price = r.Price, DailyLimit = r.DailyLimit }), "shop product", r.Id))
                        return false;
                }
                return true;
            }))
            return null;

        ReadResult pkgRead = ReadOptional(dir, PackageRow.FileName, out PackageTable? packages, (t, e) => { });
        ReadResult rewardRead = ReadOptional(dir, PackageRewardRow.FileName, out PackageRewardTable? rewards, (t, e) => { });
        if (pkgRead == ReadResult.Failed || rewardRead == ReadResult.Failed)
            return null;
        if (pkgRead == ReadResult.Ok)
        {
            foreach (PackageRow r in packages!.Package)
            {
                if (!Registered(data.AddPackage(new ShopData.Package { Id = r.Id, Name = r.Name ?? string.Empty, Desc = r.Desc ?? string.Empty, CurrencyId = r.CurrencyId, Price = r.Price, MinLevel = r.MinLevel }), "shop package", r.Id))
                    return null;
            }
        }
        if (rewardRead == ReadResult.Ok)
        {
            foreach (PackageRewardRow r in rewards!.PackageReward)
            {
                ShopData.Package? pkg = data.FindPackage(r.PackageId);
                if (pkg == null)
                {
                    LogManager.Error("[GameData] package reward refers to an unknown package. packageId={0}, no={1}", r.PackageId, r.No);
                    return null;
                }
                pkg.Rewards.Add(new ShopData.PackageReward { No = r.No, Level = r.Level, CurrencyId = r.CurrencyId, ItemId = r.ItemId, Count = r.Count });
            }
        }

        if (!data.Validate(currencies, consumables, GameConsts.MaxItemStack, Game.ZoneCommon.PlayerState.MaxShopLimits, out string error)
            || !data.ValidatePackages(currencies, consumables, levels != null ? levels.MaxLevel : 0u, GameConsts.MaxItemStack, Game.ZoneCommon.PlayerState.MaxPackages, out error))
        {
            LogManager.Error("[GameData] shop validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. shopProducts={0}, shopPackages={1}", data.Count, data.PackageCount);
        return data;
    }

    /// <summary>퀘스트 표 검증이 다른 표를 조회하는 함수와 상한을 로드한 표들로 채운다. 아이템은 소모품, 몬스터 드롭, 판다 먹이를 아는 것으로 본다.</summary>
    public static QuestRefs QuestRefsOf(string dir, HeroData heroes, MonsterData monsters, DropData drops, ConsumableData consumables, PetData pets, NpcData npcs, RankData ranks, LevelData levels)
    {
        HashSet<uint> zones = new HashSet<uint>();
        if (ZoneRuleFile.TryLoad(dir, out ZoneRuleFile? rules) && rules != null)
            foreach (var z in rules.ZoneRule)
                zones.Add(z.ZoneId);
        uint maxPetTier = 0;
        for (uint t = 1; t <= (uint)PetRules.MaxTier; ++t)
            if (pets.FindTier(t) != null)
                maxPetTier = t;
        return new QuestRefs
        {
            HasMonster = id => monsters.FindMonster(id) != null,
            HasSkill = id => heroes.FindSkill(id) != null,
            HasNpc = id => npcs.Find(id) != null,
            HasItem = id => consumables.Find(id) != null || drops.DropsItem(id) || pets.IsFood(id),
            HasZone = zones.Contains,
            MaxLevel = levels.MaxLevel,
            MaxRank = ranks.Count == 0 ? 0u : (uint)ranks.Count - 1u,
            MaxPetTier = maxPetTier,
            MaxPetLevel = pets.MaxLevel,
        };
    }

    /// <summary>
    /// Quest.json / QuestObjective.json / QuestReward.json(퀘스트)을 읽는다. 선택이며 Quest.json 이 없으면 퀘스트 없는 데이터를 돌려준다.
    /// 형식이 틀리거나 검증에 실패하면 null. refs 는 NPC/몬스터/스킬/아이템/존 조회와 상한(영웅 최대 레벨 등)이다.
    /// </summary>
    public static QuestData? LoadQuests(string dir, QuestRefs refs, CurrencyData currencies, ConsumableData consumables)
    {
        string questFile = Path.Combine(dir, "Quest.json");
        if (!File.Exists(questFile))
        {
            LogManager.Info("[GameData] Quest.json not found. no quests. dir={0}", dir);
            return new QuestData();
        }
        string objectiveFile = Path.Combine(dir, "QuestObjective.json"), rewardFile = Path.Combine(dir, "QuestReward.json");
        if (!File.Exists(objectiveFile) || !File.Exists(rewardFile))
        {
            LogManager.Error("[GameData] Quest.json needs QuestObjective.json and QuestReward.json. dir={0}", dir);
            return null;
        }
        if (!QuestData.TryParse(File.ReadAllText(questFile), File.ReadAllText(objectiveFile), File.ReadAllText(rewardFile), out QuestData data, out string error)
            || !data.Validate(refs, currencies, consumables, GameConsts.MaxItemStack, out error))
        {
            LogManager.Error("[GameData] quest validation failed. {0}", error);
            return null;
        }
        LogManager.Info("[GameData] loaded. quests={0}", data.Count);
        return data;
    }

    /// <summary>Boss.json/BossPhase.json/BossAction.json을 읽는다. Boss.json이 없으면 보스 없는 데이터를 돌려준다.</summary>
    public static BossData? LoadBosses(string dir, MonsterData monsters, HeroData skills)
    {
        BossData data = new BossData();
        if (!File.Exists(Path.Combine(dir, BossRow.FileName)))
        {
            LogManager.Info("[GameData] {0} not found. no bosses. dir={1}", BossRow.FileName, dir);
            return data;
        }

        if (!ReadTable(dir, BossRow.FileName, out BossTable? bossRows, (t, e) => t.Validate(e))
            || !ReadTable(dir, BossPhaseRow.FileName, out BossPhaseTable? phaseRows, (t, e) => t.Validate(e))
            || !ReadTable(dir, BossActionRow.FileName, out BossActionTable? actionRows, (t, e) => t.Validate(e)))
            return null;

        List<BossTemplate> bosses = new List<BossTemplate>();
        foreach (BossRow r in bossRows!.Boss)
        {
            bosses.Add(new BossTemplate
            {
                Id = r.Id,
                MonsterId = r.MonsterId,
                Name = r.Name,
                EnrageAfterMs = r.EnrageAfterMs,
                EnrageStatusId = r.EnrageStatusId,
            });
        }

        BossTemplate? FindBoss(uint id)
        {
            foreach (BossTemplate b in bosses)
                if (b.Id == id)
                    return b;
            return null;
        }

        static BossPhaseTemplate? FindPhase(BossTemplate boss, uint phase)
        {
            foreach (BossPhaseTemplate p in boss.Phases)
                if (p.Phase == phase)
                    return p;
            return null;
        }

        foreach (BossPhaseRow r in phaseRows!.BossPhase)
        {
            BossTemplate? boss = FindBoss(r.BossId);
            if (boss == null)
            {
                LogManager.Error("[GameData] {0}: unknown BossId. bossId={1}, phase={2}", BossPhaseRow.FileName, r.BossId, r.Phase);
                return null;
            }
            if (FindPhase(boss, r.Phase) != null)
            {
                LogManager.Error("[GameData] {0}: duplicate phase. bossId={1}, phase={2}", BossPhaseRow.FileName, r.BossId, r.Phase);
                return null;
            }
            boss.Phases.Add(new BossPhaseTemplate
            {
                Phase = r.Phase,
                HpBelowPercent = r.HpBelowPercent,
                EnterStatusId = r.EnterStatusId,
                EnterHealPercent = r.EnterHealPercent,
                TransitionMs = r.TransitionMs,
            });
        }

        foreach (BossTemplate boss in bosses)
            boss.Phases.Sort((a, b) => a.Phase.CompareTo(b.Phase));

        foreach (BossActionRow r in actionRows!.BossAction)
        {
            BossTemplate? boss = FindBoss(r.BossId);
            BossPhaseTemplate? phase = boss != null ? FindPhase(boss, r.Phase) : null;
            if (phase == null)
            {
                LogManager.Error("[GameData] {0}: unknown BossId/Phase. bossId={1}, phase={2}, seq={3}", BossActionRow.FileName, r.BossId, r.Phase, r.Seq);
                return null;
            }
            phase.Actions.Add(new BossActionTemplate
            {
                Seq = r.Seq,
                Trigger = r.Trigger,
                Type = r.Type,
                Target = r.Target,
                SkillId = r.SkillId,
                MonsterId = r.MonsterId,
                Count = r.Count,
                SpreadRadius = (float)r.SpreadRadius,
                DelayMs = r.DelayMs,
            });
        }

        foreach (BossTemplate boss in bosses)
        {
            foreach (BossPhaseTemplate phase in boss.Phases)
            {
                // 진입 행동(OnEnter)을 앞에, 그 안에서는 Seq 순서로 둔다. List.Sort는 불안정하므로 (키, Seq, 원래 위치)로 비교한다.
                List<(BossActionTemplate a, int idx)> tmp = new List<(BossActionTemplate, int)>();
                for (int i = 0; i < phase.Actions.Count; ++i)
                    tmp.Add((phase.Actions[i], i));
                tmp.Sort((x, y) =>
                {
                    int kx = x.a.Trigger == EBossTrigger.OnEnter ? 0 : 1;
                    int ky = y.a.Trigger == EBossTrigger.OnEnter ? 0 : 1;
                    if (kx != ky) return kx.CompareTo(ky);
                    int c = x.a.Seq.CompareTo(y.a.Seq);
                    return c != 0 ? c : x.idx.CompareTo(y.idx);
                });
                for (int i = 0; i < tmp.Count; ++i)
                    phase.Actions[i] = tmp[i].a;

                phase.LoopStart = 0;
                while (phase.LoopStart < phase.Actions.Count && phase.Actions[phase.LoopStart].Trigger == EBossTrigger.OnEnter)
                    ++phase.LoopStart;
            }

            if (!data.AddBoss(boss))
            {
                LogManager.Error("[GameData] duplicate boss id or monster id. bossId={0}, monsterId={1}", boss.Id, boss.MonsterId);
                return null;
            }
        }

        if (!data.Validate(monsters, skills, out string error))
        {
            LogManager.Error("[GameData] boss validation failed. {0}", error);
            return null;
        }

        LogManager.Info("[GameData] loaded. bosses={0}", data.BossCount);
        return data;
    }

    /// <summary>Block.json에서 이 존의 차단 맵을 만든다. 파일이 없거나 이 존의 행이 없으면 map은 null이고 true.</summary>
    public static bool LoadBlockMap(string dir, uint zoneId, float minX, float minY, float maxX, float maxY, out BlockMap? map)
    {
        map = null;
        string file = Path.Combine(dir, BlockRow.FileName);
        if (!File.Exists(file))
        {
            LogManager.Info("[GameData] {0} not found. no obstacles. dir={1}", BlockRow.FileName, dir);
            return true;
        }
        return BlockMapFile.Load(file, zoneId, minX, minY, maxX, maxY, BlockCellSize, out map);
    }
}
