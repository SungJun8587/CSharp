// BattleZone.Pets.cs : 판다 펫. 보유/장착/구매, 영웅 능력치 보정, 지면의 먹이(대나무)를 먹고 경험치를 얻는 판정. 모두 서버가 정하며 클라이언트 요청은 검증한다.
// 규칙: 무료 단계(Price 0)는 영웅이 UnlockLevel 에 이르면 자동 지급하고(NPC 가 주는 단계는 NPC 에게서 받고), 나머지는 UnlockLevel 이상에서 구매한다(존 서버는 유료 재화를 쓰지 않는다).
// 장착한 판다 한 마리만 영웅 능력치(MaxHp/Defense)를 보정하고 경험치를 얻는다. 판다 공격력은 영웅 공격력에 더해지지 않고, 영웅이 싸우는 몬스터를 판다가 따로 때린다(피해 출처는 영웅).
// 먹이: 먹이 표(PetFood)의 아이템이 지면에 생기면 DropSystem.Tracked 에 올라가고, PetRules.FeedIntervalMs 마다 그 목록만 훑는다.
//   소유권 시간 중에는 처치자의 판다만(OwnerEatRange 안), 지난 뒤에는 EatRange 안의 가장 가까운 플레이어(무적 포함)의 판다가 먹는다. 영웅은 먹이를 줍지 못한다(줍기 요청은 NotFound 로 거부).
using System;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private ulong _nextPetFeedMs;
    private readonly System.Collections.Generic.List<ZonePlayer> _petFighters = new System.Collections.Generic.List<ZonePlayer>();    // 노리는 몬스터가 있는 플레이어만(없으면 틱 비용 0)
    private bool _petDealing;                       // 판다 피해를 적용하는 중(그 피해가 노리는 시한을 다시 늘리지 않게)
    private GroundItem? _feedFood;                  // 지금 먹이를 먹을 판다를 찾는 지면 아이템 (방문 콜백 상태)
    private ZonePlayer? _feedBest;
    private float _feedBestSq;
    private readonly Action<ZoneEntity> _petVisitFn;
    // SendPetBook 용 임시 배열(패킷은 SendPacket 안에서 바로 직렬화되므로 존 스레드에서 재사용해도 안전하다)
    private readonly byte[] _bookTiers = new byte[ZcPetNotify.MaxEntries], _bookLevels = new byte[ZcPetNotify.MaxEntries];
    private readonly uint[] _bookExps = new uint[ZcPetNotify.MaxEntries], _bookNeed = new uint[ZcPetNotify.MaxEntries];

    /// <summary>레벨 배율에 장착한 판다의 영웅 보정, 장비 보너스, 계급 보너스를 더한 영웅 능력치. 입장, 레벨 업, 판다 장착/레벨 업, 진급 때 같은 식으로 구한다.</summary>
    private CombatStats HeroStatsOf(ZonePlayer player, HeroTemplate hero)
    {
        uint tier = player.Pets.Equipped;
        return StatsFor(hero, player.Level, tier, tier != 0 ? player.Pets.LevelOf(tier) : 0u, player.Rank, player.Equip, player.AccKind, player.AccTier, player.EnhanceLevel);
    }

    /// <summary>입력만으로 영웅 능력치를 구한다(캐릭터 상태를 읽지 않는다). 실제 경로(HeroStatsOf)와 관리 도구의 전투력 시험이 같이 쓴다.</summary>
    private CombatStats StatsFor(HeroTemplate hero, uint level, uint petTier, uint petLevel, uint rank, ReadOnlySpan<byte> equip, byte accKind, byte accTier, ReadOnlySpan<byte> enhance = default) => StatsStaged(hero, level, petTier, petLevel, rank, equip, accKind, accTier, out _, out _, out _, enhance);

    /// <summary>StatsFor 와 같은 계산이며 중간 단계도 돌려준다: scaled = 레벨 배율 뒤, withPet = 판다 보정 뒤. 반환값은 장비와 계급 보너스까지 더한 최종 값.</summary>
    private CombatStats StatsStaged(HeroTemplate hero, uint level, uint petTier, uint petLevel, uint rank, ReadOnlySpan<byte> equip, byte accKind, byte accTier, out CombatStats scaled, out CombatStats withPet, ReadOnlySpan<byte> enhance = default)
        => StatsStaged(hero, level, petTier, petLevel, rank, equip, accKind, accTier, out scaled, out withPet, out _, enhance);

    /// <summary>위와 같고 장비와 장신구 보너스를 더한 뒤의 값(withEquip)도 돌려준다. 최종 = withEquip 에 계급 보너스를 더한 값.</summary>
    private CombatStats StatsStaged(HeroTemplate hero, uint level, uint petTier, uint petLevel, uint rank, ReadOnlySpan<byte> equip, byte accKind, byte accTier, out CombatStats scaled, out CombatStats withPet, out CombatStats withEquip, ReadOnlySpan<byte> enhance = default)
    {
        scaled = _levels.Scale(hero.Stats, level);
        withPet = petTier != 0 ? _pets.ApplyHeroBonus(scaled, petTier, petLevel) : scaled;
        withEquip = Accessories.ApplyHeroBonus(Equips.ApplyHeroBonus(withPet, equip, enhance, Enhance), accKind, accTier, enhance.Length > EnhanceData.AccessorySlot ? enhance[EnhanceData.AccessorySlot] : 0u, Enhance);
        return Ranks.ApplyHeroBonus(withEquip, rank);
    }

    /// <summary>입장 때 저장된 판다를 복원한다. 표에서 사라진 단계는 버리고, 레벨/경험치는 표에 맞게 보정한 뒤 무료 단계를 지급한다.</summary>
    private void RestorePets(ZonePlayer player, PlayerState? restore)
    {
        player.Pets.Clear();
        if (!_pets.Enabled)
            return;
        if (restore != null)
        {
            foreach (PetRecord r in restore.Pets)
                player.Pets.Restore(_pets, r.Tier, r.Level, r.Exp);
            player.Pets.Equip(restore.EquippedPet);         // 갖고 있지 않은 단계면 무시된다
        }
        GrantFreePets(player);
    }

    /// <summary>영웅 레벨이 된 무료 단계를 지급한다. 장착한 판다가 없으면 새로 받은 판다를 장착한다. 바뀐 게 있으면 true.</summary>
    private bool GrantFreePets(ZonePlayer player)
    {
        if (!_pets.Enabled)
            return false;
        bool changed = false;
        for (uint tier = 1; tier <= (uint)PetRules.MaxTier; ++tier)
        {
            PetTierTemplate? t = _pets.FindTier(tier);
            if (t == null || !t.IsFree || _npcs.IsGiftTier(tier) || player.Level < t.UnlockLevel || !player.Pets.Add(tier))        // NPC 가 주는 단계는 NPC 를 만나야 받는다
                continue;
            if (player.Pets.Equipped == 0)
                player.Pets.Equip(tier);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// 장착/레벨 변화로 달라진 영웅 능력치를 반영한다. 값이 그대로면 아무것도 보내지 않는다.
    /// 체력은 채우지 않는다(최대 체력이 줄면 현재 체력이 최대 체력으로 깎인다). 존 스레드에서만 부른다.
    /// </summary>
    /// <summary>레벨 외의 원인(판다 장착/레벨, 계급)으로 영웅 능력치가 바뀌었으면 다시 적용하고 알린다. 바뀐 게 없으면 아무것도 보내지 않는다.</summary>
    private void ApplyHeroStats(ZonePlayer player)
    {
        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        if (hero == null)
            return;
        bool speedChanged = ApplyHeroSpeed(player, hero);          // 발찌: 능력치(전투력)와 따로 이동 속도만 바뀐다
        CombatStats now = HeroStatsOf(player, hero), cur = player.CombatStats;
        if (now.MaxHp == cur.MaxHp && now.MaxMp == cur.MaxMp && now.Defense == cur.Defense && now.Attack == cur.Attack)
        {
            if (speedChanged)
                SendHeroStats(player);
            return;
        }

        if (ChangeStats(player.Id, now, false))
            BroadcastPacket(player, new ZcHealNotify { EntityId = player.Id, Amount = 0, Hp = player.Hp, MaxHp = player.CombatStats.MaxHp });
        SendHeroStats(player);
        RefreshCombatPower(player, false);
    }

    /// <summary>내 판다 보유 현황을 본인에게 보낸다. 펫 표가 없으면 보내지 않는다.</summary>
    private void SendPetBook(ZonePlayer player)
    {
        if (!_pets.Enabled)
            return;
        byte[] tiers = _bookTiers, levels = _bookLevels;
        uint[] exps = _bookExps, need = _bookNeed;
        Array.Clear(tiers); Array.Clear(levels); Array.Clear(exps); Array.Clear(need);
        int n = 0;
        for (uint tier = 1; tier <= (uint)PetRules.MaxTier && n < tiers.Length; ++tier)
        {
            if (!player.Pets.Owns(tier))
                continue;
            uint level = player.Pets.LevelOf(tier);
            tiers[n] = (byte)tier;
            levels[n] = (byte)level;
            exps[n] = player.Pets.ExpOf(tier);
            need[n] = _pets.ExpToNext(level);
            ++n;
        }
        SendPacket(player, new ZcPetNotify { Equipped = player.Pets.Equipped, Count = n, Tiers = tiers, Levels = levels, Exps = exps, ExpToNexts = need });
    }

    /// <summary>저장 상태에 판다를 담는다(단계 순).</summary>
    private static void SnapshotPets(ZonePlayer player, PlayerState st)
    {
        for (uint tier = 1; tier <= (uint)PlayerState.MaxPets; ++tier)
            if (player.Pets.Owns(tier))
                st.Pets.Add(new PetRecord((byte)tier, (byte)player.Pets.LevelOf(tier), player.Pets.ExpOf(tier)));
        st.EquippedPet = player.Pets.Equipped;
    }

    private void SendPetOpResult(ZonePlayer player, PetOp op, PetOpResult result, byte tier)
        => SendPacket(player, new ZcPetResNotify { Op = (byte)op, Result = (byte)result, Tier = tier });

    private void HandlePetBuy(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcPetBuyReq.TryRead(packet, out ZcPetBuyReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        PetOpResult r = BuyPet(player, req.Tier, out uint currencyId);
        SendPetOpResult(player, PetOp.Buy, r, req.Tier);
        if (r != PetOpResult.Ok)
            return;

        SendCurrency(player, currencyId, 0);
        SendPetBook(player);
        ApplyHeroStats(player);
        SaveNow(player);
    }

    private PetOpResult BuyPet(ZonePlayer player, uint tier, out uint currencyId)
    {
        currencyId = 0;
        PetTierTemplate? t = _pets.Enabled ? _pets.FindTier(tier) : null;
        if (t == null)
            return PetOpResult.Unknown;
        if (!player.IsAlive)
            return PetOpResult.Dead;
        if (player.Pets.Owns(tier))
            return PetOpResult.AlreadyOwned;
        if (t.IsFree)
            return PetOpResult.NotForSale;
        if (player.Level < t.UnlockLevel)
            return PetOpResult.LevelTooLow;
        SpendCheck sc = CheckSpend(player, t.PriceCurrencyId, t.Price);
        if (sc != SpendCheck.Ok)
            return sc == SpendCheck.PaidOnly ? PetOpResult.PaidOnly : sc == SpendCheck.NotEnough ? PetOpResult.NotEnough : PetOpResult.Unknown;

        SpendCurrency(player, t.PriceCurrencyId, t.Price);
        player.Pets.Add(tier);
        if (player.Pets.Equipped == 0)
            player.Pets.Equip(tier);        // 처음 가진 판다는 바로 장착한다
        currencyId = t.PriceCurrencyId;
        return PetOpResult.Ok;
    }

    private void HandlePetEquip(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcPetEquipReq.TryRead(packet, out ZcPetEquipReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        PetOpResult r = !_pets.Enabled ? PetOpResult.Unknown
            : !player.IsAlive ? PetOpResult.Dead
            : req.Tier != 0 && !player.Pets.Owns(req.Tier) ? PetOpResult.NotOwned
            : PetOpResult.Ok;
        if (r == PetOpResult.Ok && player.Pets.Equipped != req.Tier)
        {
            player.Pets.Equip(req.Tier);
            player.SaveDirty = true;
            SendPetOpResult(player, PetOp.Equip, r, req.Tier);
            SendPetBook(player);
            ApplyHeroStats(player);
            SaveNow(player);
            return;
        }
        SendPetOpResult(player, PetOp.Equip, r, req.Tier);
    }

    /// <summary>
    /// 지면의 먹이를 훑어 판다가 먹게 한다. 먹이 목록(DropSystem.Tracked)이 비어 있으면 바로 끝나고, 있어도 FeedIntervalMs 마다 한 번만 훑는다.
    /// 목록은 뒤에서부터 돈다: 먹은 먹이는 목록에서 마지막 항목과 자리를 바꿔 내려가는데, 마지막 항목은 이미 처리했으므로 건너뛰는 일이 없다.
    /// </summary>
    private void PetUpdate()
    {
        if (_petFighters.Count != 0)
            PetAttackUpdate();
        PetFeedUpdate();
    }

    /// <summary>
    /// 영웅이 몬스터와 싸우면(영웅이 때리거나 맞으면) 그 몬스터를 판다가 TargetKeepMs 동안 노린다. 이 훅은 모든 피해 통지에서 부르므로 가볍게 끝난다.
    /// 판다 자신이 준 피해는 시한을 늘리지 않는다: 영웅이 떠나면 판다도 곧 멈춘다.
    /// </summary>
    private void PetOnDamaged(ZoneEntity? attacker, ZoneEntity victim)
    {
        if (_petDealing)
            return;
        ZonePlayer? owner;
        ZoneEntity foe;
        if (attacker is ZonePlayer a && victim is Monster)
        {
            owner = a;
            foe = victim;
        }
        else if (victim is ZonePlayer v && attacker is Monster)
        {
            owner = v;
            foe = attacker;
        }
        else
            return;
        if (owner.Pets.Equipped == 0)
            return;
        ulong now = NowMs;
        // 영웅이 때린 대상이 우선이다. 맞기만 한 경우(여러 마리에게 맞아도)에는 지금 노리는 대상이 유효하면 그대로 두고 시한만 늘려, 판다가 이리저리 옮겨 다니지 않게 한다.
        bool heroHit = ReferenceEquals(attacker, owner);
        if (heroHit || owner.PetTargetId == 0 || now >= owner.PetTargetUntilMs || owner.PetTargetId == foe.Id)
            owner.PetTargetId = foe.Id;
        owner.PetTargetUntilMs = now + PetRules.TargetKeepMs;
        if (!owner.PetFighting)
        {
            owner.PetFighting = true;
            _petFighters.Add(owner);
        }
    }

    /// <summary>
    /// 노리는 몬스터가 있는 플레이어의 판다가 공격한다. 피해는 영웅을 출처로 적용해 처치 보상, 드롭 소유권, 몬스터 위협이 영웅에게 간다.
    /// 판다 공격은 몬스터에게만 향한다(영웅 대 영웅이나 결투에는 쓰지 않는다). 목록은 뒤에서부터 돌며 조건이 끝난 플레이어는 마지막 항목과 자리를 바꿔 뺀다.
    /// </summary>
    private void PetAttackUpdate()
    {
        ulong now = NowMs;
        for (int i = _petFighters.Count - 1; i >= 0; --i)
        {
            if (i >= _petFighters.Count)
                continue;
            ZonePlayer p = _petFighters[i];
            Monster? target = null;
            bool keep = !p.IsLeaving && p.IsAlive && p.Pets.Equipped != 0 && now < p.PetTargetUntilMs && ReferenceEquals(FindEntityBase(p.Id), p);
            if (keep)
            {
                target = FindEntityBase(p.PetTargetId) as Monster;
                keep = target != null && target.IsAlive;
            }
            if (!keep && p.PetHitPending && p.IsAlive && !p.IsLeaving && p.Pets.Equipped != 0 && now < p.PetHitDueMs + PetRules.TargetKeepMs)
                keep = true;            // 대상이 방금 죽었어도 날아가던 공격은 아래에서 정리한다
            if (!keep)
            {
                p.PetFighting = false;
                p.PetHitPending = false;
                p.PetTargetId = 0;
                int last = _petFighters.Count - 1;
                _petFighters[i] = _petFighters[last];
                _petFighters.RemoveAt(last);
                continue;
            }
            if (p.PetHitPending)
            {
                if (now >= p.PetHitDueMs)
                    PetResolveHit(p, now);
                continue;
            }
            if (target == null || now < p.PetNextAttackMs)
                continue;
            PetTierTemplate? t = _pets.FindTier(p.Pets.Equipped);
            if (t == null)
                continue;
            float distSq = Vec2.DistanceSq(p.Pos, target.Pos);
            if (distSq > PetRules.AttackRange * PetRules.AttackRange || !CanAttack(p, target))
                continue;

            // 통지를 보내고 피해는 연출의 충돌 순간(예비동작 + 구르는 시간)에 적용한다. 판다가 닿기도 전에 숫자가 먼저 뜨지 않게 한다.
            float roll = MathF.Sqrt(distSq) / PetRules.RollSpeed * 1000f;
            uint delay = (uint)Math.Min(PetRules.HitWindupMs + roll, (float)PetRules.HitDelayMaxMs);
            p.PetNextAttackMs = Math.Max(p.PetNextAttackMs, now) + Math.Max(t.AttackIntervalMs, 1u);
            p.PetHitPending = true;
            p.PetHitTargetId = target.Id;
            p.PetHitTier = t.Tier;
            p.PetHitDueMs = now + delay;
            // 판다는 본인 화면에서만 그린다(다른 플레이어의 판다 표시는 아직 없다): 주변에 방송하지 않고 주인에게만 보낸다.
            SendPacket(p, new ZcPetAttackNotify { OwnerId = p.Id, TargetId = target.Id, Tier = (byte)t.Tier, Damage = (uint)Math.Min(PetDamageOf(p, t, target), int.MaxValue) });
        }
    }

    /// <summary>판다 한 대의 피해량: 판다 공격력에 몬스터 방어를 퍼센트로 적용한 값(최소 피해 보장).</summary>
    private long PetDamageOf(ZonePlayer p, PetTierTemplate t, Monster target)
        => SkillRules.Mitigate(_pets.AttackOf(t.Tier, p.Pets.LevelOf(t.Tier)), target.CombatStats.Defense, FieldConfig.MinDamage);

    /// <summary>날아가던 판다 공격이 닿는다. 그 사이 대상이 죽었거나, 영웅이 죽거나 판다를 해제했거나, 사거리를 벗어났으면 피해를 주지 않는다.</summary>
    private void PetResolveHit(ZonePlayer p, ulong now)
    {
        p.PetHitPending = false;
        PetTierTemplate? t = p.Pets.Equipped == p.PetHitTier ? _pets.FindTier(p.PetHitTier) : null;
        if (t == null || !p.IsAlive || p.IsLeaving || FindEntityBase(p.PetHitTargetId) is not Monster target || !target.IsAlive)
            return;
        float reach = PetRules.AttackRange + 3f;            // 그 사이 움직인 만큼의 여유
        if (Vec2.DistanceSq(p.Pos, target.Pos) > reach * reach || !CanAttack(p, target))
            return;
        int damage = (int)Math.Min(PetDamageOf(p, t, target), int.MaxValue);
        _petDealing = true;
        try { DealDamage(target, p, damage); }
        finally { _petDealing = false; }
    }

    private void PetFeedUpdate()
    {
        System.Collections.Generic.IReadOnlyList<GroundItem> foods = _drops.Tracked;
        if (foods.Count == 0)
            return;
        ulong now = NowMs;
        if (now < _nextPetFeedMs)
            return;
        _nextPetFeedMs = now + PetRules.FeedIntervalMs;

        for (int i = foods.Count - 1; i >= 0; --i)
        {
            if (i >= foods.Count)
                continue;
            GroundItem food = foods[i];
            if (now < food.NextCheckMs)
                continue;           // 먹을 판다가 없던 먹이는 잠시 건너뛴다(먹이가 많고 판다가 멀 때 매번 반경 질의를 하지 않게)
            ZonePlayer? eater = null;
            if (food.OwnerId != 0 && now < food.OwnerUntilMs)
            {
                // 소유권 시간: 처치자의 판다만. 처치자가 존에 없으면 시간이 지나기를 기다린다.
                if (FindEntityBase(food.OwnerId) is ZonePlayer owner && CanFeed(owner, food, PetRules.OwnerEatRange))
                    eater = owner;
            }
            else
            {
                _feedFood = food;
                _feedBest = null;
                _feedBestSq = PetRules.EatRange * PetRules.EatRange;
                ForEachPlayerInRadius(food.Pos, PetRules.EatRange, _petVisitFn);
                eater = _feedBest;
                _feedFood = null;
                _feedBest = null;
            }
            if (eater == null || !Feed(eater, food))
                food.NextCheckMs = now + PetRules.FeedRecheckMs;
        }
    }

    private void PetVisit(ZoneEntity e)
    {
        if (e is not ZonePlayer p || _feedFood == null || !CanFeed(p, _feedFood, PetRules.EatRange))
            return;
        float d = Vec2.DistanceSq(p.Pos, _feedFood.Pos);
        if (d <= _feedBestSq)
        {
            _feedBest = p;
            _feedBestSq = d;
        }
    }

    /// <summary>이 플레이어의 판다가 이 먹이를 지금 먹을 수 있는지(살아 있음, 장착한 판다가 최대 레벨이 아님, 먹는 거리 안).</summary>
    private bool CanFeed(ZonePlayer player, GroundItem food, float range)
        => player.IsAlive && !player.IsLeaving && player.Pets.CanEat(_pets)
            && Vec2.DistanceSq(player.Pos, food.Pos) <= range * range;

    /// <summary>판다가 먹이를 먹는다(먹었으면 true; 경험치를 못 올리면 false): 경험치를 올리고, 먹이를 지면에서 치우고, 본인에게 알린다. 레벨이 오르면 영웅 능력치를 다시 반영한다.</summary>
    private bool Feed(ZonePlayer player, GroundItem food)
    {
        uint tier = player.Pets.Equipped;
        uint exp = (uint)Math.Min((ulong)_pets.FoodExp(food.ItemId) * food.Count, uint.MaxValue);     // 먹이 한 덩이(수량 n)는 n 개 몫
        Vec2 at = food.Pos;
        float dist = MathF.Sqrt(Vec2.DistanceSq(player.Pos, at));
        if (!player.Pets.AddExp(_pets, exp, out bool up))
            return false;

        _drops.Consume(food);
        player.SaveDirty = true;

        uint level = player.Pets.LevelOf(tier);
        bool max = level >= _pets.MaxLevel;
        SendPacket(player, new ZcPetFeedNotify
        {
            FoodEntityId = food.Id,
            ItemId = food.ItemId,
            Tier = (byte)tier,
            Flags = (byte)((up ? ZcPetFeedNotify.FlagLevelUp : 0) | (max ? ZcPetFeedNotify.FlagMaxLevel : 0)),
            Level = (ushort)level,
            Gained = exp,
            Exp = player.Pets.ExpOf(tier),
            ExpToNext = _pets.ExpToNext(level),
            X = at.X,
            Y = at.Y,
            ArriveMs = (uint)Math.Min(dist / PetRules.RunSpeed * 1000.0f, (float)PetRules.MaxArriveMs),
        });
        if (up)
        {
            ApplyHeroStats(player);
            SaveNow(player);            // 판다 레벨 업은 드물어 바로 저장한다(자동 저장 전에 존이 죽어도 잃지 않는다)
        }
        return true;
    }
}
