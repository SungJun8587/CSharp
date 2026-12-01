// BattleZone.Admin.cs : 운영/시험용 치트(관리) 명령 모음. 재화, 아이템, 영웅 레벨/경험치, 판다, 상점 구매 기록을 바로 바꾼다.
// 모든 치트는 이 파일에만 둔다. 클라이언트 관리 창이 ZcAdminReq 를 보내고, 존의 AdminEnabled(설정 AdminCommands, 기본 꺼짐)가 켜져 있을 때만 처리한다.
// 꺼져 있으면 아무것도 바꾸지 않고 Disabled 로 답한다. 결과(ZcAdminRes)는 요청자에게만 가며, 바뀐 값은 해당 통지(재화/가방/경험치/판다 등)를 다시 보내고 즉시 저장한다.
// 값: Set 이면 지정, 아니면 더하기(음수 가능). 재화/아이템은 0 미만이 되지 않고 상한(재화 MaxAmount, 아이템 MaxItemStack)에서 멈춘다. 저장은 성공한 명령마다 한 번. 존 스레드에서만 부른다.
using System;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>true 면 관리 명령(ZcAdminReq)을 처리한다. 운영 서버에서는 꺼 둔다.</summary>
    public bool AdminEnabled { get; set; }

    private void HandleAdmin(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcAdminReq.TryRead(packet, out ZcAdminReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        long value = 0;
        AdminResult r = !AdminEnabled ? AdminResult.Disabled
            : player.IsLeaving ? AdminResult.Dead
            : RunAdmin(player, req, out value);
        if (r == AdminResult.Ok && player.SaveDirty)
            SaveNow(player);                            // 저장은 명령마다 한 번만(레벨 변경이 안에서 이미 저장했으면 건너뛴다)
        if (AdminEnabled)
            LogManager.Warning("[BattleZone] admin. zoneId={0}, charId={1}, op={2}, set={3}, arg={4}, value={5}, result={6}", ZoneId, player.Id, req.Op, req.Set, req.Arg, req.Value, r);
        SendPacket(player, new ZcAdminRes { Op = req.Op, Result = (byte)r, Value = value });
    }

    private AdminResult RunAdmin(ZonePlayer player, in ZcAdminReq q, out long value)
    {
        value = 0;
        AdminOp op = (AdminOp)q.Op;
        if (!player.IsAlive && op is AdminOp.HeroLevel or AdminOp.HeroExp or AdminOp.PetGive or AdminOp.PetLevel or AdminOp.PetExp or AdminOp.Rank or AdminOp.Equip)
            return AdminResult.Dead;                    // 능력치를 다시 계산하며 체력을 채우므로 사망 중에는 거절한다(재화/아이템/상점은 사망 중에도 된다)
        switch (op)
        {
            case AdminOp.Currency: return AdminCurrency(player, q.Arg, q.Set, q.Value, out value);
            case AdminOp.Item: return AdminItem(player, q.Arg, q.Set, q.Value, out value);
            case AdminOp.HeroLevel: return AdminLevel(player, q.Set, q.Arg, q.Value, out value);
            case AdminOp.HeroExp: return AdminExp(player, q.Value, out value);
            case AdminOp.PetGive: return AdminPetGive(player, q.Arg, out value);
            case AdminOp.PetLevel: return AdminPetLevel(player, q.Arg, q.Value, out value);
            case AdminOp.PetExp: return AdminPetExp(player, q.Arg, q.Value, out value);
            case AdminOp.Rank: return AdminRank(player, q.Arg, q.Value, out value);
            case AdminOp.Merit: return AdminMerit(player, q.Set, q.Value, out value);
            case AdminOp.Equip: return AdminEquip(player, q.Arg, q.Value, out value);
            case AdminOp.EquipGive: return AdminEquipGive(player, q.Arg, q.Value, out value);
            case AdminOp.ShopReset:
                player.ShopBuys.Clear();
                player.SaveDirty = true;
                return AdminResult.Ok;
            default: return AdminResult.BadArg;
        }
    }

    private AdminResult AdminCurrency(ZonePlayer player, uint id, bool set, long v, out long value)
    {
        value = 0;
        if (!_currencies.Has(id))
            return AdminResult.Unknown;
        if (set && v < 0)
            return AdminResult.BadArg;
        player.Wallet.TryGetValue(id, out uint have);
        if (!player.Wallet.ContainsKey(id) && player.Wallet.Count >= PlayerState.MaxCurrencies)
            return AdminResult.Full;
        long next = AdminTarget(have, set, v, _currencies.MaxOf(id));
        player.Wallet[id] = (uint)next;
        player.SaveDirty = true;
        SendCurrency(player, id, next > have ? (uint)(next - have) : 0u);
        value = next;
        return AdminResult.Ok;
    }

    private AdminResult AdminItem(ZonePlayer player, uint id, bool set, long v, out long value)
    {
        value = 0;
        if (id == 0 || (set && v < 0))
            return AdminResult.BadArg;
        uint have = player.Inventory.GetCount(id);
        long next = AdminTarget(have, set, v, GameConsts.MaxItemStack);
        if (next > have && !player.Inventory.TryAdd(id, (uint)(next - have), out _))
            return AdminResult.Full;
        if (next < have)
            player.Inventory.TryRemove(id, (uint)(have - next), out _);
        player.SaveDirty = true;
        SendInventory(player);
        value = player.Inventory.GetCount(id);
        return AdminResult.Ok;
    }

    private AdminResult AdminLevel(ZonePlayer player, bool set, uint exp, long v, out long value)
    {
        value = player.Level;
        if (_levels.MaxLevel == 0)
            return AdminResult.NoEffect;
        long target = set ? v : SaturatingAdd(player.Level, v);
        if (target < 1)
            return AdminResult.BadArg;
        uint old = player.Level;
        player.Level = _levels.ClampLevel((uint)Math.Min(target, uint.MaxValue));
        uint toNext = _levels.ExpToNext(player.Level);
        player.Exp = toNext == 0 ? 0 : Math.Min(exp, toNext - 1);       // 레벨과 함께 그 레벨 안의 경험치도 정한다(필요량을 넘지 않게). 최대 레벨은 0
        player.SaveDirty = true;
        ApplyLevelChange(player);
        SendExp(player, 0, player.Level > old);
        value = player.Level;
        return AdminResult.Ok;
    }

    private AdminResult AdminExp(ZonePlayer player, long amount, out long value)
    {
        value = player.Exp;
        if (amount == 0 || amount > uint.MaxValue || amount < -(long)uint.MaxValue)
            return AdminResult.BadArg;
        if (_levels.MaxLevel == 0 || player.Level >= _levels.MaxLevel)
            return AdminResult.NoEffect;
        if (amount > 0)
            GrantExp(player, (uint)amount);
        else
        {
            uint cut = (uint)(-amount);                                 // 줄이기: 지금 레벨 안에서 0 까지만(레벨은 내려가지 않는다)
            player.Exp = player.Exp > cut ? player.Exp - cut : 0;
            player.SaveDirty = true;
            SendExp(player, 0, false);
        }
        value = player.Exp;
        return AdminResult.Ok;
    }

    private AdminResult AdminPetGive(ZonePlayer player, uint tier, out long value)
    {
        value = 0;
        if (!_pets.Enabled || _pets.FindTier(tier) == null)
            return AdminResult.Unknown;
        if (!player.Pets.Add(tier))
            return AdminResult.NoEffect;                // 이미 갖고 있다
        if (player.Pets.Equipped == 0)
            player.Pets.Equip(tier);
        value = player.Pets.LevelOf(tier);
        PetChanged(player);
        return AdminResult.Ok;
    }

    /// <summary>value 의 아래 16 비트가 레벨, 그 위가 그 레벨 안의 경험치다(경험치 0 이면 value 가 곧 레벨이라 예전 요청과 같다).</summary>
    private AdminResult AdminPetLevel(ZonePlayer player, uint tier, long packed, out long value)
    {
        value = 0;
        long level = packed & 0xFFFF, exp = packed >> 16;
        if (level < 1 || exp < 0)
            return AdminResult.BadArg;
        if (!_pets.Enabled)
            return AdminResult.Unknown;
        if (!player.Pets.SetLevel(_pets, tier, (uint)level, (uint)Math.Min(exp, uint.MaxValue)))
            return AdminResult.Unknown;                 // 갖고 있지 않은 판다
        value = player.Pets.LevelOf(tier);
        PetChanged(player);
        return AdminResult.Ok;
    }

    /// <summary>tier 0 이면 장착한 판다에게, 아니면 그 단계의 판다에게 경험치를 준다. 음수면 줄인다(지금 레벨 안에서 0 까지만).</summary>
    private AdminResult AdminPetExp(ZonePlayer player, uint tier, long amount, out long value)
    {
        value = 0;
        if (!_pets.Enabled || amount == 0 || amount > uint.MaxValue || amount < -(long)uint.MaxValue)
            return AdminResult.BadArg;
        if (tier == 0)
            tier = player.Pets.Equipped;
        bool ok = amount > 0 ? player.Pets.AddExp(_pets, tier, (uint)amount, out _) : player.Pets.SubExp(_pets, tier, (uint)(-amount));
        if (!ok)
            return AdminResult.NoEffect;                // 갖고 있지 않거나(장착한 판다가 없음 포함) 최대 레벨
        value = player.Pets.ExpOf(tier);
        PetChanged(player);
        return AdminResult.Ok;
    }

    /// <summary>계급을 번호로 맞춘다(승급/강등, 레벨/공적치 조건 없음). alignMerit 가 1 이면 공적치도 그 계급의 필요치로 맞춘다. 표가 꺼져 있거나 바뀐 게 없으면 NoEffect, 표에 없는 번호는 BadArg.</summary>
    private AdminResult AdminRank(ZonePlayer player, uint alignMerit, long rank, out long value)
    {
        value = player.Rank;
        if (rank < 0 || rank > byte.MaxValue || (Ranks.Enabled && rank >= Ranks.Count))
            return AdminResult.BadArg;
        RankRow? row = Ranks.Enabled ? Ranks.Find((uint)rank) : null;
        if (row == null)
            return AdminResult.NoEffect;                // 계급표가 꺼진 서버
        bool align = (alignMerit & 1) != 0;
        if (rank == player.Rank && (!align || player.Merit == row.Merit))
            return AdminResult.NoEffect;

        player.Rank = (byte)rank;
        if (align)
            player.Merit = row.Merit;
        player.SaveDirty = true;
        ApplyRankChange(player);
        value = player.Rank;
        return AdminResult.Ok;
    }

    /// <summary>공적치를 지정하거나 더한다(0 미만이 되지 않고 uint 상한에서 멈춘다). 계급은 바꾸지 않는다.</summary>
    private AdminResult AdminMerit(ZonePlayer player, bool set, long v, out long value)
    {
        value = player.Merit;
        if (!Ranks.Enabled)
            return AdminResult.NoEffect;
        uint next = (uint)AdminTarget(player.Merit, set, v, uint.MaxValue);
        if (next == player.Merit)
            return AdminResult.NoEffect;
        player.Merit = next;
        player.SaveDirty = true;
        SendRank(player);
        value = next;
        return AdminResult.Ok;
    }

    /// <summary>
    /// 전투력 시험(읽기 전용): 입력으로 영웅 능력치를 단계별로 구하고 항목별 전투력을 계산해 돌려준다. 캐릭터는 바뀌지 않는다.
    /// UseCurrent 면 입력을 영웅의 현재 값으로 채우고 서버 가중치를 쓴다(내 값을 읽기만 하므로 AdminCommands 가 꺼져 있어도 답한다). 아니면 요청의 값을 검사해 쓰며 관리 명령이 켜져 있어야 한다(범위 밖이면 BadArg).
    /// </summary>
    /// <summary>구동할 때 정한 설정값(서버 설정 보기에 쓴다). 없으면 그 칸은 0 으로 답한다.</summary>
    public ZoneRuntimeInfo? RuntimeInfo { get; set; }

    private readonly long _startedTick = Environment.TickCount64;

    /// <summary>서버 설정 보기(읽기 전용): 이 존 서버의 설정과 지금 상태(인원, 몬스터 수, 가동 시간)를 돌려준다. 관리 명령이 꺼져 있으면 Disabled 만 답한다.</summary>
    private void HandleServerInfo(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcServerInfoReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        SendPacket(player, BuildServerInfo());
    }

    internal ZcServerInfoRes BuildServerInfo()
    {
        if (!AdminEnabled)
            return new ZcServerInfoRes { Result = (byte)ServerInfoResult.Disabled, Name = "" };
        ZoneRuntimeInfo r = RuntimeInfo ?? new ZoneRuntimeInfo();
        return new ZcServerInfoRes
        {
            Result = (byte)ServerInfoResult.Ok, Kind = r.ZoneKind,
            Flags = (byte)((_allowPvp ? ZcServerInfoRes.FlagPvp : 0) | (_allowDuel ? ZcServerInfoRes.FlagDuel : 0) | (GuardEnabled ? ZcServerInfoRes.FlagGuard : 0) | ZcServerInfoRes.FlagAdmin),
            ZoneId = ZoneId, Capacity = Capacity, Players = PlayerCount, Monsters = (uint)Math.Max(0, MonsterCount), EntryMinLevel = EntryMinLevel,
            TickMs = r.TickIntervalMs, MonsterThinkMs = r.MonsterThinkIntervalMs, MaxMonsters = r.MaxMonsterCount, RespawnDelayMs = r.RespawnDelayMs,
            RespawnInvulnMs = r.RespawnInvulnMs, MetricsMs = r.MetricsIntervalMs,
            UptimeSec = (uint)Math.Min((long)uint.MaxValue, Math.Max(0L, (Environment.TickCount64 - _startedTick) / 1000)),
            MinX = _minX, MinY = _minY, MaxX = _maxX, MaxY = _maxY, CellSize = r.CellSize, SpawnX = SpawnPos.X, SpawnY = SpawnPos.Y,
            Name = r.ServerName, ServerUnix = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
    }

    private void HandleCombatSim(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcCombatSimReq.TryRead(packet, out ZcCombatSimReq q))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        ZcCombatSimRes res = default;
        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        res.Result = (byte)(!AdminEnabled && !q.UseCurrent ? AdminResult.Disabled : hero == null ? AdminResult.Unknown : RunCombatSim(player, hero, q, ref res));
        SendPacket(player, res.Result == (byte)AdminResult.Ok ? res : new ZcCombatSimRes { Result = res.Result });
    }

    private AdminResult RunCombatSim(ZonePlayer player, HeroTemplate hero, in ZcCombatSimReq q, ref ZcCombatSimRes res)
    {
        uint level = q.Level, petTier = q.PetTier, petLevel = q.PetLevel, rank = q.Rank, skills = q.SkillCount;
        byte[] equip = new byte[EquipData.Slots];
        byte accKind = q.AccTier == 0 ? (byte)0 : q.AccKind, accTier = q.AccTier;
        byte[] enhance = new byte[EnhanceData.Slots];          // 시험은 강화 없이 구한다(현재 값 사용이면 아래에서 캐릭터의 강화 레벨을 쓴다)
        if (q.Equip != null)
            Array.Copy(q.Equip, equip, Math.Min(q.Equip.Length, equip.Length));
        if (q.UseCurrent)
        {
            Array.Copy(player.Equip, equip, equip.Length);
            Array.Copy(player.EnhanceLevel, enhance, enhance.Length);
            accKind = player.AccKind; accTier = player.AccTier;
            level = player.Level;
            petTier = player.Pets.Equipped;
            petLevel = petTier != 0 ? player.Pets.LevelOf(petTier) : 0u;
            rank = player.Rank;
            skills = (uint)player.Skills.Count;
        }
        else if (level < 1 || level > _levels.MaxLevel
            || petTier > PetRules.MaxTier || (petTier != 0 && (_pets.FindTier(petTier) == null || petLevel < 1 || petLevel > _pets.MaxLevel))
            || (Ranks.Enabled ? rank >= (uint)Ranks.Count : rank != 0)
            || skills > MaxSimSkills || !SimEquipOk(equip, accKind, accTier))
            return AdminResult.BadArg;
        if (petTier == 0)
            petLevel = 0;

        CombatPowerData weights = _combatPower;
        if (q.HasWeights && !q.UseCurrent)
        {
            weights = new CombatPowerData
            {
                OffenseWeight = q.Offense, DefenseWeight = q.Defense, MaxHpWeight = q.Hp, MaxMpWeight = q.Mp, RegenWeight = q.Regen, SkillWeight = q.Skill,
            };
            if (!weights.Validate(out _))
                return AdminResult.BadArg;
        }

        CombatStats fin = StatsStaged(hero, level, petTier, petLevel, rank, equip, accKind, accTier, out CombatStats scaled, out CombatStats withPet, out CombatStats withEquip, enhance);
        // 전투력의 입력은 SetCombatStats 가 보정한 값이다. 회복량/간격은 단계와 무관하게 영웅 기본 그대로다.
        static CombatSimStage St(in CombatStats s) => new CombatSimStage { MaxHp = s.MaxHp, Attack = s.Attack, Defense = s.Defense, MaxMp = s.MaxMp };
        res.PetTier = (byte)petTier; res.Rank = (byte)rank; res.Level = level; res.PetLevel = petLevel; res.SkillCount = skills;
        res.AttackIntervalMs = fin.AttackIntervalMs; res.HpRegen = fin.HpRegen; res.MpRegen = fin.MpRegen;
        res.Base = St(hero.Stats); res.Scaled = St(scaled); res.WithPet = St(withPet); res.WithEquip = St(withEquip); res.Final = St(fin);
        res.Equip = equip; res.AccKind = accKind; res.AccTier = accTier;
        res.WOffense = weights.OffenseWeight; res.WDefense = weights.DefenseWeight; res.WHp = weights.MaxHpWeight;
        res.WMp = weights.MaxMpWeight; res.WRegen = weights.RegenWeight; res.WSkill = weights.SkillWeight;
        res.Simulated = Terms(weights.Explain(fin, (int)skills));
        res.Current = Terms(_combatPower.Explain(player.CombatStats, player.Skills.Count));
        return AdminResult.Ok;
    }

    private const uint MaxSimSkills = 10000;

    /// <summary>시험 입력의 장비/장신구가 표에 있는 칸인지(0 = 안 입음은 늘 받는다). 표가 꺼져 있으면 입은 것이 없어야 한다.</summary>
    private bool SimEquipOk(byte[] equip, byte accKind, byte accTier)
    {
        for (int s = 0; s < equip.Length; ++s)
            if (!Equips.CanWear((uint)s, equip[s]))
                return false;
        return accTier == 0 ? accKind == 0 : Accessories.CanWear(accKind, accTier);
    }

    private static CombatSimTerms Terms(in CombatPowerData.Breakdown b) => new CombatSimTerms
    {
        Offense = b.Offense, Defense = b.Defense, Hp = b.Hp, Mp = b.Mp, Regen = b.Regen, Skill = b.Skill, Total = b.Total,
    };

    /// <summary>판다 상태가 바뀐 뒤: 현황 통지, 영웅 능력치 보정. 저장은 HandleAdmin 이 한 번 한다.</summary>
    private void PetChanged(ZonePlayer player)
    {
        player.SaveDirty = true;
        SendPetBook(player);
        ApplyHeroStats(player);
    }

    /// <summary>지정이면 v, 더하기면 have + v 를 0..max 로 보정한다. 더하기는 넘침 없이 계산한다(v 가 아주 크면 상한에 멈춘다).</summary>
    private static long AdminTarget(long have, bool set, long v, long max) => Math.Clamp(set ? v : SaturatingAdd(have, v), 0L, max);

    private static long SaturatingAdd(long a, long b) => b > 0 && a > long.MaxValue - b ? long.MaxValue : b < 0 && a < long.MinValue - b ? long.MinValue : a + b;
}
