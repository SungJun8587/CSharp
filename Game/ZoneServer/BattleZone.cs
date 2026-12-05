// BattleZone.cs : 전투 존. FieldZone에 입장/퇴장, 클라이언트 패킷 처리, 통지 패킷 송신을 얹는다.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using ProtoCancel = Game.Generated.SkillCancelReason;
using CoreCancel = Game.ZoneCore.SkillCancelReason;

namespace Game.ZoneServer;

/// <summary>
/// 존 스레드 하나가 이 객체의 모든 상태를 다룬다. 외부 스레드는 Post()로 HandleXxx를 넘긴다.
/// 클라이언트에게 가는 모든 패킷은 존 스레드에서 만들어져 <see cref="IZoneLink"/>로 나간다.
/// </summary>
public sealed partial class BattleZone : FieldZone<ZoneEntity>
{
    private readonly IZoneLink _link;
    private readonly Vec2 _spawnPos;
    private readonly HeroData _heroes;
    private readonly MonsterSystem _monsters;
    private readonly BossSystem? _bosses;
    private readonly BossData? _bossData;
    private readonly DropSystem _drops;
    private readonly LevelData _levels;
    private readonly CurrencyData _currencies;
    private readonly ConsumableData _consumables;

    private bool IsNoSlotItem(uint itemId) => _consumables.Find(itemId)?.NoSlot == true;
    private readonly CombatPowerData _combatPower;
    private readonly PetData _pets;
    private readonly NpcData _npcs;
    private readonly ShopData _shop;

    /// <summary>현재 유닉스 시각(초). 상점 일일 한도의 날짜 경계에 쓰며 시험에서 바꿀 수 있다.</summary>
    public Func<long> UnixSeconds { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private FastRandom _rewardRng;                 // 보상 굴림 전용(존 스레드). 테스트는 SetRewardSeed 로 수열을 고정한다
    private readonly Dictionary<ulong, ZonePlayer> _sessionToPlayer = new Dictionary<ulong, ZonePlayer>();
    private readonly List<ulong> _recipients = new List<ulong>(256);     // 브로드캐스트 수신자 세션 ID 모음 (재사용으로 힙 할당 방지)
    private readonly Action<ZoneEntity> _addRecipientFn;
    private readonly Action<ZoneEntity> _combatVisitFn;
    private ZoneEntity? _combatOther;
    private bool _combatOtherVisited;
    private int _playerCount;

    // 존 이동/재접속 상태 유지: Gateway가 보관했다가 입장 직전에 돌려주는 상태를 입장 때 적용한다.
    private const long RestoreTtlMs = 15000;                // 복원 상태가 입장을 기다리는 최대 시간
    private const long RestoreSweepIntervalMs = 1000;       // 만료된 복원 상태를 청소하는 최소 간격
    private long _nextRestoreSweepMs;
    private const float GateReach = 6.0f;                   // 관문 안쪽 가장자리로 인정하는 깊이(뷰어는 3에서 반응한다. 지연을 감안해 넉넉히)
    private readonly OwnedRestoreStaging _ownedRestores = new();
    private readonly Dictionary<ulong, PendingRestore> _pendingRestores = new Dictionary<ulong, PendingRestore>();
    private readonly Dictionary<ulong, string> _pendingNames = new Dictionary<ulong, string>();       // 입장 직전에 Gateway가 알려 준 캐릭터 이름(입장 때 꺼낸다)
    private const int MaxPendingNames = 4096;
    private List<ZoneGateLink> _gates = new List<ZoneGateLink>();
    private float _minX, _minY, _maxX = 1000.0f, _maxY = 1000.0f;

    private readonly struct PendingRestore
    {
        public readonly PlayerState State;
        public readonly long ExpireMs;
        public PendingRestore(PlayerState state, long expireMs) { State = state; ExpireMs = expireMs; }
    }

    public BattleZone(FieldZoneConfig config, IZoneLink link, Vec2 spawnPos, HeroData? heroData, MonsterData? monsterData,
        MonsterSystemConfig monsterConfig, BossData? bossData = null, DropData? dropData = null, LevelData? levelData = null, CurrencyData? currencyData = null, ConsumableData? consumableData = null, CombatPowerData? combatPowerData = null, PetData? petData = null, ShopData? shopData = null, NpcData? npcData = null)
        : base(config)
    {
        _combatPower = (combatPowerData ?? new CombatPowerData()).Clone();
        _pets = petData ?? new PetData();
        _shop = shopData ?? new ShopData();
        _npcs = npcData ?? new NpcData();
        _currencies = currencyData ?? new CurrencyData();
        _consumables = consumableData ?? new ConsumableData();
        _rewardRng = new FastRandom();
        _levels = levelData ?? new LevelData();
        _link = link;
        _spawnPos = spawnPos;
        _heroes = heroData ?? HeroData.MakeDefault();
        _monsters = new MonsterSystem(this, monsterData, monsterConfig);
        _monsters.SetSkillData(_heroes);        // 몬스터 스킬(Monster 시트의 SkillId)은 영웅과 같은 스킬 시트를 쓴다
        _bossData = bossData;
        if (bossData != null)
        {
            _bosses = new BossSystem(this, _monsters, bossData, _heroes, monsterData);
            _monsters.SetBossSystem(_bosses);
        }

        _equipDropRng = new Random(unchecked((int)ZoneId * 17 + 3));
        _accessoryDropRng = new Random(unchecked((int)ZoneId * 19 + 5));
        _drops = new DropSystem(this, dropData);
        _drops.TrackPredicate = _pets.IsFood;         // 판다 먹이는 지면 전체가 아니라 이 목록으로 찾는다
        _petVisitFn = PetVisit;
        _addRecipientFn = AddRecipient;
        _combatVisitFn = CombatVisit;
    }

    /// <summary>이 존에서 나가는 관문과 존 영역을 정한다. 구동 전에 부른다. 관문이 없으면 존 이동 상태 유지는 체력/가방만 한다.</summary>
    public void SetGateLinks(List<ZoneGateLink> gates, float minX, float minY, float maxX, float maxY)
    {
        _gates = gates;
        _minX = minX; _minY = minY; _maxX = maxX; _maxY = maxY;
    }

    /// <summary>
    /// Gateway가 보낸 보관 상태를 받아 둔다(존 스레드). 같은 캐릭터의 다음 입장 한 번에만 쓰이고, RestoreTtlMs 안에 입장하지 않으면 버린다.
    /// 입장 요청(ZoneEnterReq)보다 먼저 도착한다(같은 연결, 같은 입력 큐 순서).
    /// </summary>
    public int RemoveOwnedRestores(ZoneLinkSession source)
    {
        return _ownedRestores.RemoveSource(source);
    }

    public bool TryCancelOwnedRestore(ZoneOwnedCancel request, ZoneLinkSession source)
    {
        if (FindEntity(request.CharId) != null || _sessionToPlayer.ContainsKey(request.ClientSessionId) || _pendingFinalStates.ContainsKey(request.CharId) || _ownedFinalStates.ContainsKey(request.CharId) || _orphanStates.ContainsKey(request.CharId)) return false;
        if (!_ownedRestores.TryCancel(request, source)) return false;
        // A duplicate cancel must not remove a name belonging to a later staged transfer.
        if (!_ownedRestores.Contains(request.CharId))
            _pendingNames.Remove(request.CharId);
        return true;
    }

    public bool TryStageOwnedRestore(ZoneOwnedRestore request, out ZoneOwnedRestoreAck ack, ZoneLinkSession source)
    {
        ack = default;
        ulong charId = request.State.CharId;
        if ((charId & MonsterIds.Base) != 0 || FindEntity(charId) != null || (_pendingFinalStates.ContainsKey(charId) || _ownedFinalStates.ContainsKey(charId)) || _orphanStates.ContainsKey(charId) || _pendingRestores.ContainsKey(charId)) return false;
        return _ownedRestores.TryStage(request, out ack, source);
    }

    // Authorization is not admission. Keep the staged snapshot until a fenced enter path exists.
    public bool TryAuthorizeOwnedRestore(ZoneOwnedActivate request, out ZoneOwnedActivateAck ack, ZoneLinkSession source)
    {
        ack = default;
        if (FindEntity(request.CharId) != null || _sessionToPlayer.ContainsKey(request.ClientSessionId) || (_pendingFinalStates.ContainsKey(request.CharId) || _ownedFinalStates.ContainsKey(request.CharId)) || _orphanStates.ContainsKey(request.CharId) || _pendingRestores.ContainsKey(request.CharId)) return false;
        return _ownedRestores.TryAuthorize(request, out ack, source);
    }

    public void HandleRestore(PlayerState state)
    {
        if (_ownedRestores.Contains(state.CharId)) return;
        long now = TimeUtil.MonotonicNowMillis();
        if (_pendingRestores.Count != 0 && now >= _nextRestoreSweepMs)       // 만료 청소는 1초에 한 번만(입장이 몰릴 때 매번 전체를 훑지 않는다)
        {
            _nextRestoreSweepMs = now + RestoreSweepIntervalMs;
            List<ulong>? expired = null;
            foreach (KeyValuePair<ulong, PendingRestore> kv in _pendingRestores)
                if (kv.Value.ExpireMs <= now)
                    (expired ??= new List<ulong>()).Add(kv.Key);
            if (expired != null)
                foreach (ulong id in expired)
                    _pendingRestores.Remove(id);
        }
        _pendingRestores[state.CharId] = new PendingRestore(state, now + RestoreTtlMs);
    }

    /// <summary>Gateway가 보낸 입장 캐릭터 이름을 받아 둔다(존 스레드). 입장 요청에서 한 번 꺼내 쓴다.</summary>
    public void HandleCharName(ulong charId, string name)
    {
        if (_pendingNames.Count >= MaxPendingNames)
            _pendingNames.Clear();          // 입장 요청이 오지 않은 이름이 쌓이는 비정상 경로의 방어(정상에서는 입장마다 비워진다)
        _pendingNames[charId] = name;
    }

    /// <summary>입장하는 캐릭터의 복원 상태를 꺼낸다(없거나 만료됐으면 null).</summary>
    private PlayerState? TakeRestore(ulong charId)
    {
        if (!_pendingRestores.Remove(charId, out PendingRestore r))
            return null;
        return r.ExpireMs > TimeUtil.MonotonicNowMillis() ? r.State : null;
    }

    /// <summary>입장을 거부할 때 받아 둔 상태를 Gateway에 돌려보내 잃지 않게 한다(다음 입장이나 저장에 쓰인다). 받아 둔 상태가 없으면 아무것도 하지 않는다.</summary>
    private void ReturnRestore(ulong clientSessionId, ulong charId)
    {
        PlayerState? restore = TakeRestore(charId);
        if (restore != null && restore.OwnershipEpoch == 0)
            TrySendClientState(clientSessionId, new ZoneStateSave { State = restore });
    }

    /// <summary>관문으로 들어온 도착 지점이 유효한지(이 존, 영역 안, 장애물 위가 아님)를 보고 시작 위치를 정한다.</summary>
    private Vec2 ResolveStartPos(PlayerState? restore)
    {
        if (restore == null || restore.ArrivalZone != ZoneId + 1u)
            return _spawnPos;
        float x = Math.Clamp(restore.ArrivalX, _minX + 1.0f, _maxX - 1.0f);
        float y = Math.Clamp(restore.ArrivalY, _minY + 1.0f, _maxY - 1.0f);
        Vec2 p = new Vec2(x, y);
        BlockMap? bm = BlockMap;
        return bm != null && bm.IsBlocked(p) ? _spawnPos : p;
    }

    /// <summary>입장할 수 있는 최소 영웅 레벨(ZoneRule.MinLevel). 0이면 제한 없음. Gateway가 먼저 막지만, 존도 자기 규칙으로 한 번 더 거른다. 구동 전에 정한다.</summary>
    public uint EntryMinLevel;

    /// <summary>입장 정원. 0이면 제한 없음. 정원은 Gateway가 먼저 막지만, 존도 자기 정원을 넘는 입장은 거부한다. 구동 전에 정한다.</summary>
    public uint Capacity;

    /// <summary>요청 빈도 제한을 쓸지. 구동 전에 정한다. 끄면 위반 점수도 쌓지 않는다(테스트/부하 측정용).</summary>
    public bool GuardEnabled = true;

    /// <summary>요청 빈도 제한 규칙. 구동 전에 조정한다.</summary>
    public RequestLimits Limits { get; } = new RequestLimits();

    /// <summary>송수신/위반 카운터.</summary>
    public ZoneMetrics Metrics { get; } = new ZoneMetrics();

    /// <summary>보상 난수 시드를 고정한다(테스트용). 구동 전에 부른다.</summary>
    public void SetRewardSeed(ulong seed) => _rewardRng = new FastRandom(seed);

    /// <summary>스폰된 몬스터 수 (관측용).</summary>
    public int MonsterCount => _monsters.MonsterCount;

    /// <summary>드롭/지면 아이템 시스템 (현황 조회와 GM 드롭용).</summary>
    public DropSystem Drops => _drops;

    /// <summary>현재 플레이어 수. 하트비트 스레드가 읽으므로 원자적으로 갱신한다.</summary>
    public uint PlayerCount => (uint)Volatile.Read(ref _playerCount);

    /// <summary>입장 위치.</summary>
    public Vec2 SpawnPos => _spawnPos;

    // ------------------------------------------------------------------------------------------------
    // 구동 전 검사/배치
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 영웅/몬스터/보스 데이터가 이 존 설정(영역, AOI 시야, 사거리)과 맞는지 검사한다. Start() 전에 호출한다.
    /// 입장 위치가 영역 안인지, 영웅 공격/스킬 사거리가 AOI 보장 시야 안인지, 몬스터/보스 데이터가 유효한지를 본다.
    /// </summary>
    public bool ValidateMonsters(out string error)
    {
        if (!_heroes.Validate(out error))
            return false;
        if (!IsInBounds(_spawnPos))
        {
            error = "player spawn position is outside the zone bounds";
            return false;
        }
        if (IsBlocked(_spawnPos))
        {
            error = "player spawn position is inside an obstacle";
            return false;
        }

        if (!ValidateSkillShop(out error))
            return false;

        float monsterSpeed = _monsters.GetMaxSpawnSpeed();
        // 이동속도 버프를 받은 영웅이 낼 수 있는 최고 속도로 검사한다(위치 허용 오차가 속도에 비례해 늘어난다).
        float buffMul = (1.0f + _heroes.GetMaxSpeedBuffPercent() * 0.01f) * (1.0f + Accessories.MaxSpeedPermille * 0.001f);     // 이동속도 버프와 발찌가 겹친 최고 배율
        float viewRange = GetGuaranteedViewRange();

        foreach (KeyValuePair<uint, HeroTemplate> pair in _heroes.Heroes)
        {
            HeroTemplate hero = pair.Value;
            float reachSpeed = Math.Max(hero.Speed * buffMul, monsterSpeed);
            if (!IsAttackRangeSupported(hero.Stats.AttackRange, reachSpeed))
            {
                error = $"hero {hero.Id}: attack reach (range {hero.Stats.AttackRange:F1}) exceeds the guaranteed AOI view range {viewRange:F1}";
                return false;
            }
            foreach (uint skillId in hero.Skills)
            {
                SkillTemplate? skill = _heroes.FindSkill(skillId);
                if (skill != null && !IsAttackRangeSupported(skill.Range + skill.Radius, reachSpeed))
                {
                    error = $"hero {hero.Id} skill {skill.Id}: range + radius ({skill.Range + skill.Radius:F1}) exceeds the guaranteed AOI view range {viewRange:F1}";
                    return false;
                }
            }
        }

        float heroMaxSpeed = _heroes.GetMaxSpeed() * buffMul;
        if (!_monsters.Validate(out error, heroMaxSpeed))
            return false;
        if (_bosses != null && !_bosses.Validate(out error, heroMaxSpeed))
            return false;

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// 영웅 스킬의 개방 조건이 재화/레벨 데이터와 맞는지 구동 전에 검사한다. 어긋나면 해당 스킬이 구매/지급되지 않은 채 런타임에 조용히 거부되기 때문이다.
    /// 유료 스킬은 존 서버가 차감할 수 있는 재화(표에 있고 유료가 아님)와 상한 이하의 가격이어야 하고, 개방 레벨은 최대 레벨 이하여야 한다(레벨 표가 있을 때).
    /// </summary>
    private bool ValidateSkillShop(out string error)
    {
        error = string.Empty;
        uint maxLevel = _levels.MaxLevel;
        foreach (KeyValuePair<uint, HeroTemplate> pair in _heroes.Heroes)
        {
            HeroTemplate hero = pair.Value;
            foreach (KeyValuePair<uint, SkillUnlock> u in hero.Unlocks)
            {
                SkillUnlock unlock = u.Value;
                if (maxLevel != 0 && unlock.UnlockLevel > maxLevel)
                {
                    error = $"hero {hero.Id} skill {u.Key}: unlockLevel {unlock.UnlockLevel} exceeds the max level {maxLevel}";
                    return false;
                }
                if (unlock.IsFree)
                    continue;
                uint max = _currencies.MaxOf(unlock.PriceCurrencyId);
                if (max == 0 || _currencies.IsPaid(unlock.PriceCurrencyId))
                {
                    error = $"hero {hero.Id} skill {u.Key}: price currency {unlock.PriceCurrencyId} must be a non-paid currency in the Currency table";
                    return false;
                }
                if (unlock.Price > max)
                {
                    error = $"hero {hero.Id} skill {u.Key}: price {unlock.Price} exceeds the currency's max amount {max}";
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>스폰 테이블대로 몬스터를 배치한다. Start() 전에 한 번 호출한다.</summary>
    public uint SpawnMonsters() => _monsters.SpawnAll();

    /// <summary>틱 스레드를 멈추고 몬스터 시스템과 보스 시스템의 연결을 뗀다.</summary>
    public void Shutdown()
    {
        Stop();
        _monsters.SetBossSystem(null);
    }

    // ------------------------------------------------------------------------------------------------
    // Gateway 요청 (존 스레드에서 호출)
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 입장 요청을 처리한다. 입장 응답을 AddEntity()보다 먼저 보낸다. AddEntity()가 AOI 진입 통지로 스폰 패킷을 보내므로,
    /// 순서를 바꾸면 클라이언트가 입장 성공 응답보다 스폰 패킷을 먼저 받는다. heroId 0은 기본 영웅.
    /// </summary>
    public bool CanAcceptStagedEntry(ulong charId, ulong sessionId)
    {
        return charId != 0 && (charId & MonsterIds.Base) == 0 && !_ownedRestores.Contains(charId) && !(_pendingFinalStates.ContainsKey(charId) || _ownedFinalStates.ContainsKey(charId)) && !_orphanStates.ContainsKey(charId) && FindEntity(charId) == null && !_sessionToPlayer.ContainsKey(sessionId);
    }

    // Preflight only: no entity creation until the owned save/release path is wired.
    public bool CanAcceptOwnedEntry(ZoneOwnedActivate request, ZoneLinkSession source, uint heroId = 0)
    {
        if (request.CharId == 0 || (request.CharId & MonsterIds.Base) != 0 || request.ClientSessionId == 0) return false;
        if (FindEntity(request.CharId) != null || _sessionToPlayer.ContainsKey(request.ClientSessionId) || (_pendingFinalStates.ContainsKey(request.CharId) || _ownedFinalStates.ContainsKey(request.CharId)) || _orphanStates.ContainsKey(request.CharId) || _pendingRestores.ContainsKey(request.CharId)) return false;
        if (Capacity != 0 && (uint)_sessionToPlayer.Count >= Capacity) return false;
        if (_heroes.Resolve(heroId) == null || !_ownedRestores.TryGetAuthorized(request, out var restore, source)) return false;
        return EntryMinLevel == 0 || (restore.State.Level != 0 ? restore.State.Level : 1u) >= EntryMinLevel;
    }

    // Explicit owned admission: the authenticated Gateway must have committed Active first.
    internal bool TryReplayOwnedEntry(ZoneOwnedEnter entry, ZoneLinkSession source)
    {
        if (!_sessionToPlayer.TryGetValue(entry.ClientSessionId, out var player) || player.IsLeaving ||
            player.OwnedEntryReceipt is not ZoneOwnedEnterAck ack || !ack.Matches(entry)) return false;
        if (!source.SendPacket(ack))
            throw new InvalidOperationException("Owned entry replay ACK could not be queued.");
        SendOwnedEntrySnapshot(player, source!);
        return true;
    }

    public void HandleOwnedEnter(ZoneOwnedEnter enter, ZoneLinkSession source)
    {
        var request = new ZoneOwnedActivate { CharId = enter.CharId, OwnershipEpoch = enter.OwnershipEpoch, TransferId = enter.TransferId, ClientSessionId = enter.ClientSessionId };
        var res = new ZoneEnterRes { CharId = enter.CharId, ClientSessionId = enter.ClientSessionId };
        HeroTemplate? hero = _heroes.Resolve(enter.HeroId);
        if (hero == null || !CanAcceptOwnedEntry(request, source, enter.HeroId) || !_ownedRestores.TryGetAuthorized(request, out var restore, source))
        {
            source.SendPacket(new ZoneOwnedEnterAck { Entry = enter, Reason = (byte)ZoneEnterResult.ZoneError });
            return;
        }
        _pendingNames.TryGetValue(enter.CharId, out string? name);
        try
        {
            CreateEnteredPlayer(res, hero, restore.State, name, enter.TransferId, enter, source);
        }
        catch (Exception ex)
        {
            LogManager.Error("[BattleZone] owned entry exception. charId={0}, epoch={1}, error={2}", enter.CharId, enter.OwnershipEpoch, ex.GetType().Name);
            // Roll back only a pre-commit entity with the exact staged authorization.
            // Once authorization is consumed, entry may have been exposed: fence instead.
            if (_ownedRestores.TryGetAuthorized(request, out _, source) &&
                !_sessionToPlayer.ContainsKey(enter.ClientSessionId) &&
                FindEntity(enter.CharId) is ZonePlayer partial &&
                partial.ClientSessionId == enter.ClientSessionId &&
                partial.OwnershipEpoch == enter.OwnershipEpoch &&
                partial.TransferId == enter.TransferId)
            {
                partial.MarkLeaving();
                if (!RemoveEntity(partial.Id))
                    throw new InvalidOperationException("Owned pre-commit rollback failed.", ex);
                // The session and player count have not yet been registered.
            }
            // Only an intact staged authorization and absence of a registered entity
            // allow the normal cancellation handshake. Never release ownership here.
            if (FindEntity(enter.CharId) == null && !_sessionToPlayer.ContainsKey(enter.ClientSessionId) &&
                _ownedRestores.TryGetAuthorized(request, out _, source))
            {
                source.SendPacket(new ZoneOwnedEnterAck { Entry = enter, Reason = (byte)ZoneEnterResult.ZoneError });
                return;
            }
            throw;
        }
    }

    public void HandleEnter(ulong clientSessionId, ulong charId, uint heroId = 0)
    {
        ZoneEnterRes res = new ZoneEnterRes
        {
            ClientSessionId = clientSessionId,
            CharId = charId,
            SpawnX = _spawnPos.X,
            SpawnY = _spawnPos.Y,
        };

        // 0은 "공격자/대상 없음", 최상위 비트는 몬스터 ID 대역이라 플레이어 ID로 쓸 수 없다.
        if (charId == 0 || (charId & MonsterIds.Base) != 0)
        {
            SendEnterRes(res, ZoneEnterResult.InvalidCharId);
            return;
        }

        if (_ownedRestores.Contains(charId))
        {
            _pendingNames.Remove(charId);
            SendEnterRes(res, ZoneEnterResult.ZoneError);
            return;
        }

        _pendingNames.Remove(charId, out string? charName);          // 입장이 거부돼도 받아 둔 이름은 여기서 비운다
        HeroTemplate? hero = _heroes.Resolve(heroId);
        if (hero == null)
        {
            ReturnRestore(clientSessionId, charId);
            SendEnterRes(res, ZoneEnterResult.InvalidHero);
            return;
        }

        if ((_pendingFinalStates.ContainsKey(charId) || _ownedFinalStates.ContainsKey(charId)) || FindEntity(charId) != null || _sessionToPlayer.ContainsKey(clientSessionId))
        {
            SendEnterRes(res, ZoneEnterResult.DuplicateEntity);
            return;
        }

        if (Capacity != 0 && (uint)_sessionToPlayer.Count >= Capacity)
        {
            LogThrottle.Warning("battlezone.zone-full", 1000, "[BattleZone] enter rejected: zone is full. zoneId={0}, capacity={1}, charId={2}", ZoneId, Capacity, charId);
            ReturnRestore(clientSessionId, charId);
            SendEnterRes(res, ZoneEnterResult.ZoneFull);
            return;
        }

        // 존 이동/재접속: Gateway가 보관했던 상태가 있으면 입장 위치/체력/MP/가방에 반영한다.
        PlayerState? restore = TakeRestore(charId);
        if (EntryMinLevel != 0 && (restore != null && restore.Level != 0 ? restore.Level : 1u) < EntryMinLevel)
        {
            // 입장은 거부하지만 캐릭터 상태는 잃지 않는다: 받아 둔 상태를 Gateway에 돌려보내 다음 입장(다른 존)에 쓰게 한다.
            if (restore != null && restore.OwnershipEpoch == 0)
                TrySendClientState(clientSessionId, new ZoneStateSave { State = restore });
            SendEnterRes(res, ZoneEnterResult.LevelTooLow);
            return;
        }
        CreateEnteredPlayer(res, hero, restore, charName, Guid.Empty);
    }

    // Shared construction path. Owned admission must not call this until its final-save lifecycle is wired.
    private void CreateEnteredPlayer(ZoneEnterRes res, HeroTemplate hero, PlayerState? restore, string? charName, Guid transferId, ZoneOwnedEnter? ownedEntry = null, ZoneLinkSession? source = null)
    {
        ulong charId = res.CharId;
        ulong clientSessionId = res.ClientSessionId;
        Vec2 startPos = ResolveStartPos(restore);
        res.SpawnX = startPos.X;
        res.SpawnY = startPos.Y;

        if (!ownedEntry.HasValue) SendEnterRes(res, ZoneEnterResult.Ok);

        ZonePlayer player = new ZonePlayer(charId, clientSessionId, this, hero.Id);
        player.TransferId = transferId;
        player.OwnershipEpoch = restore?.OwnershipEpoch ?? 0;
        player.SaveRevision = restore?.SaveRevision ?? 0;
        player.Name = charName ?? "";
        player.Inventory.NoSlot = IsNoSlotItem;                 // 일반 물약 등은 가방 칸을 차지하지 않는다(복원 전에 연결해야 복원 때도 칸을 세지 않는다)
        player.SetSpawnPos(_spawnPos);              // 죽으면 존의 기본 리스폰 위치에서 부활한다
        player.SetStartPos(startPos);
        player.SetSpeed(hero.Speed);
        uint level = 1;
        uint exp = 0;
        if (restore != null && restore.Level != 0)
        {
            level = _levels.ClampLevel(restore.Level);
            exp = level >= _levels.MaxLevel ? 0 : Math.Min(restore.Exp, _levels.ExpToNext(level) - 1);       // 표가 바뀌어 넘치는 값은 보정한다
        }
        player.Level = level;
        player.Exp = exp;
        RestoreShopBuys(player, restore);
        RestorePackages(player, restore);
        RestoreAttendance(player, restore);
        RestoreGrowth(player, restore);
        RestoreMails(player, restore);
        RestoreEnhance(player, restore);                    // 강화 레벨도 능력치에 곱해지므로 능력치보다 먼저 복원한다
        RestoreEquip(player, restore);                      // 장비 보너스도 능력치에 들어가므로 능력치보다 먼저 복원한다
        RestoreAccessory(player, restore);                  // 장신구 능력치 보너스도 마찬가지다
        RestoreQuests(player, restore);                     // 퀘스트 진행(상태 목표는 입장 직후 QuestOnEnter 가 현재 상태로 맞춘다)
        RestoreRank(player, restore);                       // 계급 보너스도 능력치에 들어가므로 능력치보다 먼저 복원한다
        RestorePets(player, restore);                       // 장착한 판다의 영웅 보정이 능력치에 들어가므로 능력치보다 먼저 복원한다
        player.SetCombatStats(HeroStatsOf(player, hero));
        player.SetSpeed(HeroSpeedOf(player, hero));         // 발찌의 이동 속도 보너스(입장 전이라 알릴 필요가 없다)
        if (restore != null)
        {
            player.SetBagStep(restore.BagStep);                 // 가방 칸 수를 먼저 맞춘 뒤 아이템을 복원한다
            if (restore.HasVitals && restore.HeroId == hero.Id)
                player.RestoreVitals(restore.Hp, restore.Mp);       // 다른 영웅으로 바꿔 들어오면 체력 비율이 의미가 없으니 가득 채운 채 시작한다
            foreach (KeyValuePair<uint, uint> w in restore.Wallet)
            {
                uint max = _currencies.MaxOf(w.Key);       // 표에서 사라진 재화는 버리고, 상한이 줄었으면 상한으로 보정한다
                if (max != 0)
                    player.Wallet[w.Key] = Math.Min(w.Value, max);
            }
            foreach (KeyValuePair<uint, uint> it in restore.Items)
                player.Inventory.TryAdd(it.Key, it.Value, out _);
        }
        RestoreSkills(player, hero, restore);

        if (AddEntity(player) == null)
        {
            if (ownedEntry.HasValue)
            {
                source!.SendPacket(new ZoneOwnedEnterAck { Entry = ownedEntry.Value, Reason = (byte)ZoneEnterResult.ZoneError });
                return;
            }
            // 사전 검사를 통과했는데도 실패한 비정상 경로 — 이미 성공 응답을 보냈으므로 추방 통지로 정정한다.
            ZoneKickNotify kick = new ZoneKickNotify { ClientSessionId = clientSessionId, Reason = (byte)ZoneKickReason.ZoneError };
            SendClientControl(clientSessionId, kick);
            if (restore != null && restore.OwnershipEpoch == 0)
                TrySendClientState(clientSessionId, new ZoneStateSave { State = restore });     // 받아 둔 상태는 잃지 않게 돌려보낸다
            return;
        }

        if (ownedEntry.HasValue)
        {
            var entry = ownedEntry.Value;
            var authorization = new ZoneOwnedActivate { CharId = entry.CharId, OwnershipEpoch = entry.OwnershipEpoch, TransferId = entry.TransferId, ClientSessionId = entry.ClientSessionId };
            // Zone-thread serialization: retain the immutable restore until AddEntity succeeds.
            if (!_ownedRestores.TryConsumeAuthorized(authorization, out _, source!))
                throw new InvalidOperationException("Owned entry authorization disappeared after entity creation.");
            _pendingNames.Remove(charId);
        }

        _sessionToPlayer.Add(clientSessionId, player);
        Interlocked.Increment(ref _playerCount);
        if (ownedEntry.HasValue)
        {
            var ack = new ZoneOwnedEnterAck { Entry = ownedEntry.Value, Success = 1, SpawnX = res.SpawnX, SpawnY = res.SpawnY };
            player.OwnedEntryReceipt = ack;
            if (!source!.SendPacket(ack))
                throw new InvalidOperationException("Owned entry ACK could not be queued after commit.");
        }
        if (ownedEntry.HasValue)
        {
            AutoAttendance(player);
            TouchGrowth(player);
            QuestOnEnter(player);
            SendOwnedEntrySnapshot(player, source!);
            return;
        }
        SendStat(player);
        SendExp(player, 0, false);
        SendSkillBook(player);
        SendPetBook(player);
        SendRank(player);
        if (player.Name.Length != 0) SendPacket(player, new ZcPlayerNameNotify { EntityId = player.Id, Name = player.Name, Rank = ShownRank(player) });       // 내 닉네임(자기 스폰 통지가 오지 않거나 클라이언트가 목록 없이 바로 들어온 경우에도 보이게)
        SendEquip(player);
        SendAccessory(player);
        SendHeroStats(player);
        RefreshCombatPower(player, true);
        SendInventory(player);
        foreach (uint cid in _currencies.CurrencyIds)
            SendCurrency(player, cid, 0);
        SendShopState(player);
        AutoAttendance(player);              // 그날 첫 접속이면 출석 보상을 자동으로 받는다(현황 통지보다 먼저)
        SendAttendanceState(player);
        TouchGrowth(player);                 // 이벤트를 처음 보면 시작일을 정하고, 오늘 접속일을 센다(기간이 끝난 이벤트의 남은 보상은 우편으로 정산)
        SendGrowthState(player);
        SendEnhanceState(player);
        SendMailBox(player);
        QuestOnEnter(player);
        SendDuel(player, DuelState.ZoneRules, 0, 0, RuleFlags);     // 이 존의 PvP/결투 규칙을 알린다(화면 표시용)
        SendTerrainIfChanged(player);
    }

    // Replay current state only; never repeat entry rewards or quest progression.
    private ZonePlayer? _strictSnapshotPlayer;
    private ZoneLinkSession? _strictSnapshotSource;

    private void SendOwnedEntrySnapshot(ZonePlayer player, ZoneLinkSession source)
    {
        if (_strictSnapshotPlayer != null)
            throw new InvalidOperationException("Nested owned entry snapshot.");
        _strictSnapshotPlayer = player;
        _strictSnapshotSource = source;
        try
        {
            SendOwnedEntrySnapshotCore(player);
        }
        finally
        {
            _strictSnapshotPlayer = null;
            _strictSnapshotSource = null;
        }
    }

    private void SendOwnedEntrySnapshotCore(ZonePlayer player)
    {
        // AddEntity emits initial AOI notifications before the owned admission ACK.
        // Replay after the ACK, when Gateway has confirmed the client route.
        // Only send to this player; never trigger AOI enter callbacks again.
        SendPacket(player, new ZcAoiResetNotify { SelfId = player.Id });
        SendSpawn(player, player);
        base.ForEachInAoi(player, entity => SendSpawn(player, entity));
        SendStat(player);
        SendExp(player, 0, false);
        SendSkillBook(player);
        SendPetBook(player);
        SendRank(player);
        if (player.Name.Length != 0) SendPacket(player, new ZcPlayerNameNotify { EntityId = player.Id, Name = player.Name, Rank = ShownRank(player) });       // 내 닉네임(자기 스폰 통지가 오지 않거나 클라이언트가 목록 없이 바로 들어온 경우에도 보이게)
        SendEquip(player);
        SendAccessory(player);
        SendHeroStats(player);
        RefreshCombatPower(player, true);
        SendInventory(player);
        foreach (uint cid in _currencies.CurrencyIds)
            SendCurrency(player, cid, 0);
        SendShopState(player);
        SendAttendanceState(player);
        SendGrowthState(player);
        SendEnhanceState(player);
        SendMailBox(player);
        SendQuestNotify(player);
        SendDuel(player, DuelState.ZoneRules, 0, 0, RuleFlags);     // 이 존의 PvP/결투 규칙을 알린다(화면 표시용)
        SendTerrainIfChanged(player);
    }

    private void SendEnterRes(ZoneEnterRes res, ZoneEnterResult result)
    {
        res.Success = (byte)(result == ZoneEnterResult.Ok ? 1 : 0);
        res.Reason = (byte)result;
        SendClientControl(res.ClientSessionId, res);
    }

    /// <summary>퇴장 요청(연결 종료 포함). 엔티티 제거 시 AOI 이탈 통지로 주변 플레이어에게 디스폰이 나간다.</summary>
    public void HandleLeave(ulong clientSessionId, ulong charId)
    {
        if (!_sessionToPlayer.TryGetValue(clientSessionId, out ZonePlayer? player) || player.Id != charId)
            return;

        DuelOnLeft(player);

        // 떠나는 순간의 상태를 Gateway에 맡긴다. 다음 입장(다른 존으로 넘어가는 경우 포함)에서 돌려받는다.
        PlayerState state = SnapshotOf(player);

        // 제거 중 AOI 이탈 통지로 이 플레이어 본인에게 이웃 수만큼 디스폰이 나가지 않도록 먼저 표시한다.
        player.MarkLeaving();
        _sessionToPlayer.Remove(clientSessionId);
        try
        {
            if (RemoveEntity(charId))
                Interlocked.Decrement(ref _playerCount);

            SendLeaveState(clientSessionId, state, player.TransferId);
        }
        finally
        {
            _link.ReleaseClientRoute(clientSessionId);
        }
    }

    /// <summary>
    /// 떠나는 플레이어의 최종 상태를 Gateway 에 보낸다. 연결이 없어 못 보내면 재등록 뒤 보내도록 쥐고 있는다(다른 존에서 더 새로운 상태가
    /// 생기지 않았다면 FlushOrphanStates 가 보낸다). 추방은 연결이 끊긴 동안에도 일어날 수 있어 이 경로가 필요하다.
    /// </summary>
    private void SendLeaveState(ulong clientSessionId, PlayerState state, Guid transferId)
    {
        if (transferId != Guid.Empty)
        {
            QueueOwnedFinal(clientSessionId, state, transferId);
            return;
        }
        if (state.OwnershipEpoch != 0)
        {
            _pendingFinalStates.Add(state.CharId, (state, NowMs + FinalRetryMs));
            _link.TrySendState(clientSessionId, new ZoneStateSave { State = state });
            return;
        }
        ZoneStateSave save = new ZoneStateSave { State = state };
        if (!_link.TrySendState(clientSessionId, save))
            _orphanStates[state.CharId] = (state, NowMs + OrphanStateTtlMs);
    }

    /// <summary>주기 저장 간격(ms). 존 서버가 비정상 종료되어도 잃는 진행은 이 시간 안쪽이다.</summary>
    private const ulong AutoSaveIntervalMs = 30_000;

    private const ulong AutoSaveSliceMs = 1_000;                                        // 저장을 이 간격의 조각으로 나눠 한 틱에 몰리지 않게 한다
    private const ulong AutoSaveSlices = AutoSaveIntervalMs / AutoSaveSliceMs;
    private ulong _nextAutoSaveMs;
    private ulong _autoSaveSlice;                                                       // 다음에 저장할 조각 번호(0 ~ AutoSaveSlices-1)

    /// <summary>
    /// 마지막 저장 뒤 진행(경험치/재화/아이템/스킬)이 바뀐 플레이어의 상태를 Gateway에 보낸다. 퇴장 때만 저장하면 존 서버가 죽을 때 그 사이 진행이 사라진다.
    /// 간격이 지났을 때만 플레이어를 훑고, 바뀐 플레이어만 보낸다.
    /// </summary>
    private void AutoSave()
    {
        ulong now = NowMs;
        if (now < _nextAutoSaveMs)
            return;
        _nextAutoSaveMs = now + AutoSaveSliceMs;
        FlushOrphanStates();
        ulong slice = _autoSaveSlice;
        _autoSaveSlice = (slice + 1) % AutoSaveSlices;

        // 플레이어 ID 로 조각을 정해, 조각마다 일부만 저장한다. 바뀐 플레이어는 늦어도 AutoSaveIntervalMs 안에 한 번 저장된다.
        foreach (ZonePlayer p in _sessionToPlayer.Values)
        {
            if (p.SaveDirty && !p.IsLeaving && p.Id % AutoSaveSlices == slice)
                SaveNow(p);
        }
    }

    /// <summary>플레이어의 체력/MP/가방과, 관문 안쪽에서 떠나는 경우의 도착 지점을 담는다. 죽어 있으면 체력은 가져가지 않는다(부활/입장 때 가득 채움).</summary>
    public void HandleSaveAck(ZoneStateSaveAck ack)
    {
        if (_pendingFinalStates.TryGetValue(ack.CharId, out var final) && final.State.OwnershipEpoch == ack.OwnershipEpoch && final.State.SaveRevision == ack.SaveRevision)
        {
            _pendingFinalStates.Remove(ack.CharId);
            return;
        }
        if (FindEntityBase(ack.CharId) is not ZonePlayer player || player.IsLeaving || ack.OwnershipEpoch == 0 || ack.SaveRevision == 0)
            return;
        if (player.TransferId == Guid.Empty && player.OwnershipEpoch == ack.OwnershipEpoch && player.LastSentSaveRevision == ack.SaveRevision && player.SaveRevision == ack.SaveRevision && player.LastSentMutationRevision == player.MutationRevision)
            player.SaveDirty = false;
    }

    // Zone thread only; validate the live client route before accepting a durable receipt.
    public void HandleOwnedSaveAck(ZoneOwnedSaveAck ack, Func<ulong, bool> ownsRoute)
    {
        if (ack.Release || FindEntityBase(ack.CharId) is not ZonePlayer player || player.IsLeaving) return;
        if (player.TransferId == Guid.Empty || player.TransferId != ack.TransferId || player.OwnershipEpoch != ack.OwnershipEpoch) return;
        if (!ownsRoute(player.ClientSessionId)) return;
        if (player.LastSentSaveRevision == ack.SaveRevision && player.SaveRevision == ack.SaveRevision && player.LastSentMutationRevision == player.MutationRevision)
            player.SaveDirty = false;
    }

    private PlayerState SnapshotOf(ZonePlayer player)
    {
        PlayerState st = new PlayerState { CharId = player.Id, HeroId = player.HeroId, HasVitals = player.IsAlive, Hp = player.Hp, Mp = player.Mp, Level = player.Level, Exp = player.Exp, Rank = player.Rank, Merit = player.Merit, BagStep = player.BagStep };
        st.Wallet.EnsureCapacity(Math.Min(player.Wallet.Count, PlayerState.MaxCurrencies));
        foreach (KeyValuePair<uint, uint> w in player.Wallet)
        {
            if (st.Wallet.Count >= PlayerState.MaxCurrencies)
                break;
            st.Wallet.Add(w);
        }
        st.Skills.EnsureCapacity(Math.Min(player.Skills.Count, PlayerState.MaxSkills));
        foreach (KeyValuePair<uint, byte> sk in player.Skills)
        {
            if (st.Skills.Count >= PlayerState.MaxSkills)
                break;
            st.Skills.Add(sk);
        }
        player.Inventory.CopyTo(st.Items, PlayerState.MaxItems);
        SnapshotPets(player, st);
        SnapshotShopBuys(player, st);
        SnapshotPackages(player, st);
        SnapshotAttendance(player, st);
        SnapshotGrowth(player, st);
        SnapshotEnhance(player, st);
        SnapshotMails(player, st);
        SnapshotQuests(player, st);
        player.Equip.CopyTo(st.Equip, 0);
        player.EquipOwned.CopyTo(st.EquipOwned, 0);
        st.AccKind = player.AccKind;
        st.AccTier = player.AccTier;
        player.AccOwned.CopyTo(st.AccOwned, 0);
        if (player.IsAlive)
        {
            ZoneGateLink? g = ZoneLinkTable.Find(_gates, player.Pos, _minX, _minY, _maxX, _maxY, GateReach);
            if (g != null)
            {
                st.ArrivalZone = g.TargetZone + 1u;
                st.ArrivalX = g.TargetX;
                st.ArrivalY = g.TargetY;
            }
        }
        st.OwnershipEpoch = player.OwnershipEpoch;
        if (player.OwnershipEpoch != 0)
            player.SaveRevision = checked(player.SaveRevision + 1);
        st.SaveRevision = player.SaveRevision;
        return st;
    }

    /// <summary>끊긴 연결 동안 보관한 상태를 재등록 뒤에도 보낼 수 있는 시간(ms). 지나면 Gateway 가 더 새로운 상태를 가졌을 수 있어 버린다.</summary>
    private const ulong OrphanStateTtlMs = 60_000;

    private readonly Dictionary<ulong, (PlayerState State, ulong ExpireMs)> _orphanStates = new();
    private const ulong FinalRetryMs = 5_000;
    private readonly Dictionary<ulong, (PlayerState State, ulong NextRetryMs)> _pendingFinalStates = new();

    private readonly Dictionary<ulong, (ZoneOwnedSave Save, ulong NextRetryMs)> _ownedFinalStates = new();

    private void QueueOwnedFinal(ulong sessionId, PlayerState state, Guid transferId)
    {
        state.Interim = false;
        ZoneOwnedSave save = new ZoneOwnedSave { State = state, TransferId = transferId, Release = true };
        _ownedFinalStates.Add(state.CharId, (save, NowMs + FinalRetryMs));
        try { _link.TrySendOwnedFinal(sessionId, save); }
        catch (Exception ex)
        {
            LogThrottle.Warning("battlezone.owned-final-send", 2000, "[BattleZone] final send failed; snapshot retained. charId={0}, error={1}", state.CharId, ex.GetType().Name);
        }
    }

    public bool HandleOwnedFinalAck(ZoneOwnedSaveAck ack)
    {
        if (!_ownedFinalStates.TryGetValue(ack.CharId, out var pending) || !pending.Save.MatchesAck(ack)) return false;
        return _ownedFinalStates.Remove(ack.CharId);
    }

    private void RetryOwnedFinalStates()
    {
        using var lease = ListPool<ulong>.Lease();
        foreach (var entry in _ownedFinalStates)
            if (entry.Value.NextRetryMs <= NowMs) lease.Value.Add(entry.Key);
        foreach (ulong id in lease.Value)
        {
            var entry = _ownedFinalStates[id];
            _ownedFinalStates[id] = (entry.Save, NowMs + FinalRetryMs);
            try { _link.TryRetryOwnedFinal(entry.Save); }
            catch (Exception ex)
            {
                LogThrottle.Warning("battlezone.owned-final-retry", 2000, "[BattleZone] final retry failed. charId={0}, error={1}", id, ex.GetType().Name);
            }
        }
    }

    private void RetryFinalStates()
    {
        RetryOwnedFinalStates();
        if (_pendingFinalStates.Count == 0) return;
        using var dueLease = ListPool<ulong>.Lease();
        List<ulong> due = dueLease.Value;
        foreach (var entry in _pendingFinalStates)
            if (entry.Value.NextRetryMs <= NowMs) due.Add(entry.Key);
        foreach (ulong id in due)
        {
            var entry = _pendingFinalStates[id];
            _pendingFinalStates[id] = (entry.State, NowMs + FinalRetryMs);
            _link.TryRetryState(new ZoneStateSave { State = entry.State });
        }
    }

    /// <summary>
    /// 등록이 성공한 뒤 호출한다(존 스레드). 연결이 끊긴 사이 내보낸 플레이어의 마지막 상태를 Gateway 에 보낸다.
    /// 그 사이 같은 캐릭터가 이 존에 다시 들어와 있으면 더 새로운 상태가 있으므로 보내지 않는다.
    /// </summary>
    public void FlushOrphanStates()
    {
        RetryFinalStates();
        if (_orphanStates.Count == 0)
            return;
        using var completedLease = ListPool<ulong>.Lease();
        List<ulong> completed = completedLease.Value;
        foreach (KeyValuePair<ulong, (PlayerState State, ulong ExpireMs)> kv in _orphanStates)
        {
            if (FindEntity(kv.Key) != null || _link.TryRetryState(new ZoneStateSave { State = kv.Value.State }))
                completed.Add(kv.Key);
        }
        foreach (ulong id in completed)
            _orphanStates.Remove(id);
    }

    /// <summary>
    /// Gateway와 새로 등록되었을 때 호출한다. 이전 연결에서 입장했던 플레이어를 모두 내보낸다.
    /// (Gateway가 재시작했다면 세션 ID가 무효이고, 정리하지 않으면 같은 캐릭터의 재입장이 DuplicateEntity로 거부된다)
    /// </summary>
    /// <returns>내보낸 플레이어 수</returns>
    // Zone-thread only. Preserve unrelated players and their duels.
    public uint HandleGatewaySessionReset(IReadOnlyList<ulong> sessionIds)
    {
        uint removed = 0;
        foreach (ulong sessionId in sessionIds)
        {
            if (!_sessionToPlayer.TryGetValue(sessionId, out ZonePlayer? player)) continue;
            try
            {
                if (!player.IsLeaving)
                {
                    if (player.TransferId != Guid.Empty)
                    {
                        // A send exception may occur after the final snapshot was retained.
                        if (!_ownedFinalStates.TryGetValue(player.Id, out var pending))
                        {
                            PlayerState state = SnapshotOf(player);
                            state.ArrivalZone = 0;
                            QueueOwnedFinal(sessionId, state, player.TransferId);
                        }
                        else if (pending.Save.TransferId != player.TransferId || pending.Save.State.OwnershipEpoch != player.OwnershipEpoch)
                            throw new InvalidOperationException("Conflicting pending owned final state");
                    }
                    else
                    {
                        PlayerState state = SnapshotOf(player);
                        state.ArrivalZone = 0;
                        state.Interim = true;
                        _orphanStates[player.Id] = (state, NowMs + OrphanStateTtlMs);
                    }
                    player.MarkLeaving();
                }
                DuelOnLeft(player);
                // Retain the session mapping until removal returns; the host retries failures.
                if (RemoveEntity(player.Id))
                {
                    Interlocked.Decrement(ref _playerCount);
                    ++removed;
                }
                _sessionToPlayer.Remove(sessionId);
            }
            catch (Exception ex)
            {
                LogManager.Error("[BattleZone] gateway reset player failed. charId={0}, error={1}", player.Id, ex.GetType().Name);
            }
        }
        return removed;
    }

    public uint HandleGatewayReset()
    {
        if (_sessionToPlayer.Count == 0)
            return 0;

        using var charIdsLease = ListPool<ulong>.Lease();
        List<ulong> charIds = charIdsLease.Value;
        ulong expireMs = NowMs + OrphanStateTtlMs;
        foreach (ZonePlayer p in _sessionToPlayer.Values)
        {
            // 연결이 없으면 저장 패킷이 버려지므로, 마지막 상태를 쥐고 있다가 재등록 뒤 보낸다.
            if (!p.IsLeaving)
            {
                PlayerState st = SnapshotOf(p);
                st.ArrivalZone = 0;
                if (p.TransferId != Guid.Empty)
                    QueueOwnedFinal(p.ClientSessionId, st, p.TransferId);
                else
                {
                    st.Interim = true;
                    _orphanStates[p.Id] = (st, expireMs);
                }
            }
            p.MarkLeaving();
            charIds.Add(p.Id);
        }
        _sessionToPlayer.Clear();

        // 진행 중인 결투도 정리한다. 남겨 두면 같은 캐릭터가 다시 들어와도 결투 중으로 거부된다.
        _duelOf.Clear();
        _duels.Clear();

        uint removed = 0;
        foreach (ulong id in charIds)
        {
            if (RemoveEntity(id))
                ++removed;
        }
        Volatile.Write(ref _playerCount, 0);
        return removed;
    }

    /// <summary>
    /// Gateway가 중계한 클라이언트 패킷(헤더 포함) 한 건을 처리한다. 크기는 중계 단계에서 검증됐다.
    /// 종류별 빈도 제한(GuardEnabled)을 먼저 적용하고, 버려진 요청이나 비정상 패킷은 위반 점수를 올린다.
    /// 점수가 한계에 이르면 이 패킷 처리가 끝난 뒤 추방한다(처리 도중에 엔티티를 지우지 않기 위해).
    /// </summary>
    public void HandleClientPacket(ulong clientSessionId, ReadOnlySpan<byte> packet)
    {
        if (!_sessionToPlayer.TryGetValue(clientSessionId, out ZonePlayer? player))
            return;
        if (packet.Length < PacketIO.HeaderSize)
            return;

        ZonePacketType type = (ZonePacketType)PacketIO.ReadType(packet);
        RequestKind kind = Classify(type);
        Metrics.CountIn(kind, packet.Length);

        try
        {
            if (GuardEnabled && !player.Guard.TryTake(kind, NowMs, Limits))
            {
                Metrics.CountDropped();
                Penalize(player, Limits.DroppedWeight);
                return;
            }

            switch (type)
            {
                case ZonePacketType.ZcMoveReq:
                {
                    if (!AcceptParsedRequest(player, ZcMoveReq.TryRead(packet, out ZcMoveReq req)))
                        return;
                    // NaN/Inf는 위치 검증과 AOI 셀 계산을 오염시키므로 입구에서 거른다.
                    if (!float.IsFinite(req.PosX) || !float.IsFinite(req.PosY) || !float.IsFinite(req.DestX) || !float.IsFinite(req.DestY))
                    {
                        Reject(player, Limits.NonFiniteWeight);
                        return;
                    }
                    RequestMove(player, new Vec2(req.PosX, req.PosY), new Vec2(req.DestX, req.DestY));
                    break;
                }
                case ZonePacketType.ZcAttackReq:
                {
                    if (!AcceptParsedRequest(player, ZcAttackReq.TryRead(packet, out ZcAttackReq req)))
                        return;
                    RequestAttack(player, req.TargetId);
                    break;
                }
                case ZonePacketType.ZcSkillReq:
                    HandleSkillReq(player, packet);
                    break;
                case ZonePacketType.ZcPickupReq:
                    HandlePickup(player, packet);
                    break;
                case ZonePacketType.ZcChatReq:
                    HandleChat(player, packet);
                    break;
                case (ZonePacketType)ItemPacketType.UseReq:
                    HandleItemUse(player, packet);
                    break;
                case (ZonePacketType)SkillBookPacketType.BuyReq:
                    HandleSkillBuy(player, packet);
                    break;
                case (ZonePacketType)SkillBookPacketType.EquipReq:
                    HandleSkillEquip(player, packet);
                    break;
                case (ZonePacketType)PetPacketType.BuyReq:
                    HandlePetBuy(player, packet);
                    break;
                case (ZonePacketType)PetPacketType.EquipReq:
                    HandlePetEquip(player, packet);
                    break;
                case (ZonePacketType)NpcPacketType.GiftReq:
                    HandleNpcGift(player, packet);
                    break;
                case (ZonePacketType)RankPacketType.PromoteReq:
                    HandleRankPromote(player, packet);
                    break;
                case (ZonePacketType)EquipPacketType.WearReq:
                    HandleEquipWear(player, packet);
                    break;
                case (ZonePacketType)AccessoryPacketType.WearReq:
                    HandleAccessoryWear(player, packet);
                    break;
                case (ZonePacketType)ShopPacketType.BuyReq:
                    HandleShopBuy(player, packet);
                    break;
                case (ZonePacketType)AttendancePacketType.Req:
                    HandleAttendance(player, packet);
                    break;
                case (ZonePacketType)AttendancePacketType.StateReq:
                    HandleAttendanceStateReq(player, packet);
                    break;
                case (ZonePacketType)GrowthPacketType.Req:
                    HandleGrowth(player, packet);
                    break;
                case (ZonePacketType)GrowthPacketType.StateReq:
                    HandleGrowthStateReq(player, packet);
                    break;
                case (ZonePacketType)EnhancePacketType.Req:
                    HandleEnhance(player, packet);
                    break;
                case (ZonePacketType)EnhancePacketType.StateReq:
                    HandleEnhanceStateReq(player, packet);
                    break;
                case (ZonePacketType)EnhancePacketType.UpgradeReq:
                    HandleUpgrade(player, packet);
                    break;
                case (ZonePacketType)BagPacketType.ExpandReq:
                    HandleBagExpand(player, packet);
                    break;
                case (ZonePacketType)PackagePacketType.Req:
                    HandlePackage(player, packet);
                    break;
                case (ZonePacketType)PackagePacketType.StateReq:
                    HandleShopStateReq(player, packet);
                    break;
                case (ZonePacketType)QuestPacketType.Req:
                    HandleQuest(player, packet);
                    break;
                case (ZonePacketType)AdminPacketType.Req:
                    HandleAdmin(player, packet);
                    break;
                case (ZonePacketType)ServerInfoPacketType.Req:
                    HandleServerInfo(player, packet);
                    break;
                case (ZonePacketType)CombatSimPacketType.Req:
                    HandleCombatSim(player, packet);
                    break;
                case (ZonePacketType)PowerPreviewPacketType.Req:
                    HandlePowerPreview(player, packet);
                    break;
                case (ZonePacketType)PowerInfoPacketType.Req:
                    HandlePowerInfo(player, packet);
                    break;
                case (ZonePacketType)MailPacketType.ListReq:
                    HandleMailList(player, packet);
                    break;
                case (ZonePacketType)MailPacketType.Req:
                    HandleMail(player, packet);
                    break;
                case (ZonePacketType)MailPacketType.SendReq:
                    HandleMailSend(player, packet);
                    break;
                case (ZonePacketType)TerrainPacketType.Req:
                    HandleTerrainReq(player, packet);
                    break;
                case (ZonePacketType)DuelPacketType.Req:
                    HandleDuel(player, packet);
                    break;
                case (ZonePacketType)TeleportPacketType.Req:
                    HandleTeleport(player, packet);
                    break;
                case ZonePacketType.ZcPingReq:
                {
                    // 왕복 시간 측정. 존 입력 큐를 거쳐 오므로 존 스레드가 밀려 있으면 그만큼 길게 측정된다(의도).
                    if (!AcceptParsedRequest(player, ZcPingReq.TryRead(packet, out ZcPingReq req)))
                        return;
                    ZcPongNotify pong = new ZcPongNotify { Seq = req.Seq, ClientMs = req.ClientMs, ServerTimeMs = NowMs };
                    SendPacket(player, pong);
                    break;
                }
                default:
                    Reject(player, Limits.UnknownTypeWeight);
                    break;
            }
        }
        finally
        {
            if (player.KickPending)
                Kick(player, ZoneKickReason.RateLimited);
        }
    }

    private static RequestKind Classify(ZonePacketType type) => type switch
    {
        ZonePacketType.ZcMoveReq => RequestKind.Move,
        ZonePacketType.ZcAttackReq => RequestKind.Attack,
        ZonePacketType.ZcSkillReq => RequestKind.Skill,
        ZonePacketType.ZcPickupReq => RequestKind.Pickup,
        ZonePacketType.ZcPingReq => RequestKind.Ping,
        ZonePacketType.ZcChatReq => RequestKind.Chat,
        (ZonePacketType)ItemPacketType.UseReq or (ZonePacketType)TeleportPacketType.Req => RequestKind.Item,
        (ZonePacketType)DuelPacketType.Req => RequestKind.Duel,
        (ZonePacketType)SkillBookPacketType.BuyReq or (ZonePacketType)SkillBookPacketType.EquipReq => RequestKind.Purchase,
        (ZonePacketType)PetPacketType.BuyReq or (ZonePacketType)PetPacketType.EquipReq => RequestKind.Purchase,       // 구매/장착은 Purchase 묶음의 빈도 제한을 나눠 쓴다
        (ZonePacketType)ShopPacketType.BuyReq or (ZonePacketType)BagPacketType.ExpandReq or (ZonePacketType)AdminPacketType.Req or (ZonePacketType)CombatSimPacketType.Req or (ZonePacketType)ServerInfoPacketType.Req or (ZonePacketType)PowerPreviewPacketType.Req or (ZonePacketType)PowerInfoPacketType.Req or (ZonePacketType)NpcPacketType.GiftReq or (ZonePacketType)RankPacketType.PromoteReq or (ZonePacketType)EquipPacketType.WearReq or (ZonePacketType)AccessoryPacketType.WearReq => RequestKind.Purchase,
        (ZonePacketType)MailPacketType.ListReq or (ZonePacketType)MailPacketType.Req or (ZonePacketType)MailPacketType.SendReq => RequestKind.Purchase,       // 우편도 Purchase 묶음
        (ZonePacketType)PackagePacketType.Req or (ZonePacketType)PackagePacketType.StateReq => RequestKind.Purchase,     // 패키지/상점 상태도 Purchase 묶음
        (ZonePacketType)AttendancePacketType.Req or (ZonePacketType)AttendancePacketType.StateReq => RequestKind.Purchase,
        (ZonePacketType)EnhancePacketType.Req or (ZonePacketType)EnhancePacketType.StateReq or (ZonePacketType)EnhancePacketType.UpgradeReq => RequestKind.Purchase,
        (ZonePacketType)GrowthPacketType.Req or (ZonePacketType)GrowthPacketType.StateReq => RequestKind.Purchase,     // 성장 이벤트도 Purchase 묶음
        (ZonePacketType)QuestPacketType.Req => RequestKind.Quest,          // 퀘스트 요청은 자기 묶음(대화/창 열기가 잦아 구매와 나누었다)
        _ => RequestKind.Other,
    };

    /// <summary>읽을 수 없거나 비정상 값이어서 버린 요청. 센 뒤 위반 점수를 올린다.</summary>
    // Keep parser-specific validation and malformed-request accounting in one path.
    private bool AcceptParsedRequest(ZonePlayer player, bool parsed)
    {
        if (!parsed)
            Reject(player, Limits.MalformedWeight);
        return parsed;
    }

    private void Reject(ZonePlayer player, double weight)
    {
        Metrics.CountMalformed();
        Penalize(player, weight);
    }

    /// <summary>위반 점수를 올린다. 한계에 이르면 현재 패킷 처리가 끝난 뒤 추방하도록 표시한다.</summary>
    private void Penalize(ZonePlayer player, double weight)
    {
        if (GuardEnabled && player.Guard.AddViolation(weight, NowMs, Limits))
            player.KickPending = true;
    }

    /// <summary>위반 누적으로 플레이어를 존에서 내보낸다. Gateway에 추방을 알리고(클라이언트는 존 소실 통지를 받는다) 존에서 제거한다.</summary>
    private void Kick(ZonePlayer player, ZoneKickReason reason)
    {
        player.KickPending = false;
        Metrics.CountKick();
        LogManager.Warning("[BattleZone] player kicked. zoneId={0}, charId={1}, reason={2}, score={3:F1}", ZoneId, player.Id, reason, player.Guard.Score);

        ZoneKickNotify kick = new ZoneKickNotify { ClientSessionId = player.ClientSessionId, Reason = (byte)reason };
        SendClientControl(player.ClientSessionId, kick);

        HandleLeave(player.ClientSessionId, player.Id);
    }

    /// <summary>
    /// 채팅 요청. 채널별 수신자: Say는 내 시야(AOI) 안 플레이어와 본인, Zone은 존의 모든 플레이어, Whisper는 대상과 본인.
    /// 본문은 검증/정리한 문자열을 다시 인코딩해 보내므로 클라이언트가 보낸 바이트를 그대로 퍼뜨리지 않는다.
    /// 거부는 요청한 본인에게만 알리며, 형식 위반(없는 채널, 잘못된 본문)은 위반 점수도 올린다.
    /// </summary>
    private void HandleChat(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!AcceptParsedRequest(player, ZcChatReq.TryRead(packet, out ZcChatReq req)))
            return;

        ChatChannel channel = (ChatChannel)req.Channel;
        if (channel != ChatChannel.Say && channel != ChatChannel.Zone && channel != ChatChannel.Whisper)
        {
            SendChatReject(player, req.Channel, ChatRejectReason.UnknownChannel);
            Reject(player, Limits.MalformedWeight);
            return;
        }
        if (!ChatText.TryNormalize(req.Text, out string text))
        {
            SendChatReject(player, req.Channel, ChatRejectReason.InvalidText);
            Reject(player, Limits.MalformedWeight);
            return;
        }

        ZonePlayer? target = null;
        if (channel == ChatChannel.Whisper)
        {
            target = FindEntityBase(req.TargetId) as ZonePlayer;
            if (target == null || ReferenceEquals(target, player) || target.IsLeaving)
            {
                SendChatReject(player, req.Channel, ChatRejectReason.NoTarget);
                return;
            }
        }
        else if (channel == ChatChannel.Zone)
        {
            ulong now = NowMs;
            if (now < player.ChatZoneReadyMs)
            {
                SendChatReject(player, req.Channel, ChatRejectReason.Cooldown);
                return;
            }
            player.ChatZoneReadyMs = now + GameConsts.ChatZoneCooldownMs;
        }

        ZcChatNotify notify = new ZcChatNotify { Channel = req.Channel, SenderId = player.Id, TargetId = target?.Id ?? 0UL, Text = text };
        Span<byte> buf = stackalloc byte[ZcChatNotify.Size];
        notify.Write(buf);
        Metrics.CountChat();

        switch (channel)
        {
            case ChatChannel.Say:
                BroadcastAround(player, buf);
                break;
            case ChatChannel.Zone:
                _recipients.Clear();
                foreach (ZonePlayer p in _sessionToPlayer.Values)
                    if (!p.IsLeaving)
                        _recipients.Add(p.ClientSessionId);
                FlushRecipients(buf);
                break;
            default:
                SendToPlayer(target!, buf);
                SendToPlayer(player, buf);      // 보낸 사람에게도 에코해서 화면에 같은 모양으로 남게 한다
                break;
        }
    }

    private void SendChatReject(ZonePlayer to, byte channel, ChatRejectReason reason)
    {
        Metrics.CountChatReject();
        ZcChatRejectNotify msg = new ZcChatRejectNotify { Channel = channel, Reason = (byte)reason };
        SendPacket(to, msg);
    }

    /// <summary>스킬 시전 요청. 영웅이 가진 스킬인지 확인한 뒤 CastSkill에 맡긴다. 좌표/ID는 모두 클라이언트 값이다.</summary>
    private void HandleSkillReq(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!AcceptParsedRequest(player, ZcSkillReq.TryRead(packet, out ZcSkillReq req)))
            return;
        if (!float.IsFinite(req.X) || !float.IsFinite(req.Y))
        {
            Reject(player, Limits.NonFiniteWeight);
            return;
        }

        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        SkillTemplate? skill = hero != null ? _heroes.FindHeroSkill(hero, req.SkillId) : null;
        if (skill == null || !IsEquipped(player, skill.Id))
        {
            SendSkillReject(player, req.SkillId, SkillRejectReason.UnknownSkill);
            return;
        }

        CastSkill(player, skill, req.TargetId, new Vec2(req.X, req.Y), ref player.SkillReadyAt(req.SkillId));
    }

    /// <summary>
    /// 줍기 요청. 검증(사망/존재/소유권/거리) -> 가방 자리 -> 획득 순이며, 거부는 요청한 본인에게만 알린다.
    /// 성공하면 지면 아이템이 사라지고(주변 플레이어에게 디스폰) 본인에게 획득 통지가 나간다.
    /// </summary>
    private void HandlePickup(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!AcceptParsedRequest(player, ZcPickupReq.TryRead(packet, out ZcPickupReq req)))
            return;

        if (player.IsLeaving)
        {
            // 존을 떠나는 중이면 이미 최종 상태가 저장됐다. 여기서 주우면 지면에서는 사라지고 가방에는 남지 않는다.
            SendPickupReject(player, req.EntityId, PickupRejectReason.Dead);
            return;
        }

        PickupResult result = _drops.ValidatePickup(player, req.EntityId, out GroundItem? item);
        if (result != PickupResult.Ok)
        {
            SendPickupReject(player, req.EntityId, result switch
            {
                PickupResult.OutOfRange => PickupRejectReason.OutOfRange,
                PickupResult.NotOwner => PickupRejectReason.NotOwner,
                PickupResult.Dead => PickupRejectReason.Dead,
                _ => PickupRejectReason.NotFound,
            });
            return;
        }

        if (_pets.IsFood(item!.ItemId))
        {
            // 판다 먹이는 장착한 판다만 먹는다. 영웅이 주워 가방 칸을 차지하게 두지 않는다(존재 여부를 구분하지 않는 NotFound).
            SendPickupReject(player, req.EntityId, PickupRejectReason.NotFound);
            return;
        }

        if (!player.Inventory.TryAdd(item.ItemId, item.Count, out _))
        {
            SendPickupReject(player, req.EntityId, PickupRejectReason.InventoryFull);
            return;
        }

        _drops.Consume(item);
        Metrics.CountPicked();
        player.SaveDirty = true;

        SendItemGain(player, item.ItemId, item.Count);
        QuestCount(player, QuestData.Kind.Pickup, item.ItemId, item.Count);
    }

    private void SendPickupReject(ZonePlayer to, ulong entityId, PickupRejectReason reason)
    {
        Metrics.CountPickupReject();
        ZcPickupRejectNotify n = new ZcPickupRejectNotify { EntityId = entityId, Reason = (byte)reason };
        SendPacket(to, n);
    }

    /// <summary>본인에게 체력/MP 현황을 보낸다. MP를 쓰지 않는 영웅(MaxMp 0)에게는 보내지 않는다.</summary>
    private void SendStat(ZonePlayer player)
    {
        if (player.MaxMp <= 0)
            return;

        ZcStatNotify n = new ZcStatNotify { Hp = player.Hp, MaxHp = player.CombatStats.MaxHp, Mp = player.Mp, MaxMp = player.MaxMp };
        SendPacket(player, n);
    }

    /// <summary>
    /// 본인에게 영웅 능력치를 보낸다(영웅 정보 창용). 레벨 배율이 적용된 기본 능력치이며 버프는 들어 있지 않다. 입장 때와 레벨 업 때 부른다.
    /// </summary>
    private void SendHeroStats(ZonePlayer player)
    {
        CombatStats s = player.CombatStats;
        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        SendPacket(player, new ZcHeroStatsNotify
        {
            MaxHp = s.MaxHp,
            MaxMp = s.MaxMp,
            Attack = s.Attack,
            Defense = s.Defense,
            HpRegen = s.HpRegen,
            MpRegen = s.MpRegen,
            AttackIntervalMs = s.AttackIntervalMs,
            AttackRange = s.AttackRange,
            Speed = hero != null ? HeroSpeedOf(player, hero) : 0.0f,
        });
    }

    /// <summary>
    /// 전투력을 다시 계산해 본인에게 알린다. 입장 때는 force 로 항상 보내고, 그 밖에는 값이 바뀐 경우에만 보낸다.
    /// 능력치(레벨)나 보유 스킬이 바뀐 직후에 부른다. 상태 효과는 전투력에 들어가지 않으므로 버프 때는 부를 필요가 없다.
    /// </summary>
    private void RefreshCombatPower(ZonePlayer player, bool force)
    {
        uint cp = _combatPower.Calculate(player.CombatStats, player.Skills.Count);
        if (!force && cp == player.CombatPower)
            return;

        player.CombatPower = cp;
        SendPacket(player, new ZcCombatPowerNotify { CombatPower = cp });
    }

    /// <summary>본인에게 재화 한 종류의 보유량을 보낸다.</summary>
    private void SendCurrency(ZonePlayer player, uint currencyId, uint gained)
    {
        player.Wallet.TryGetValue(currencyId, out uint amount);
        SendPacket(player, new ZcCurrencyNotify { CurrencyId = currencyId, Amount = amount, Gained = gained });
    }

    /// <summary>몬스터 처치 보상 재화를 준다. 줄마다 확률을 굴리고 수량은 범위에서 고른다. 보유 상한을 넘는 만큼은 버린다. 존 스레드에서만 부른다.</summary>
    private void GrantCurrency(ZonePlayer player, uint monsterId)
    {
        foreach (CurrencyData.Reward r in _currencies.RewardsOf(monsterId))
        {
            if (r.ChancePermille < 1000 && _rewardRng.Next(1000) >= (int)r.ChancePermille)
                continue;

            uint gained = AddCurrency(player, r.CurrencyId, (uint)_rewardRng.NextInt64(r.MinAmount, (long)r.MaxAmount + 1));
            if (gained != 0)
                SendCurrency(player, r.CurrencyId, gained);
        }
    }

    /// <summary>재화를 더한다(보유 상한을 넘는 만큼은 버린다). 실제로 늘어난 양을 돌려주고, 알림은 호출한 쪽이 보낸다. 몬스터 보상/패키지/퀘스트 보상이 같이 쓴다.</summary>
    private uint AddCurrency(ZonePlayer player, uint currencyId, uint amount)
    {
        player.Wallet.TryGetValue(currencyId, out uint have);
        uint after = (uint)Math.Min((ulong)have + amount, _currencies.MaxOf(currencyId));
        // A reward must not reduce an existing balance, even if a configured cap was lowered.
        if (after <= have)
            return 0;
        player.Wallet[currencyId] = after;
        player.SaveDirty = true;
        return after - have;
    }

    /// <summary>재화를 쓸 수 있는지의 판정(존 서버는 Currency 표의 유료가 아닌 재화만 차감한다. 유료 재화는 결제 서버 거래로만 바뀐다).</summary>
    private enum SpendCheck { Ok, Unknown, PaidOnly, NotEnough }

    private SpendCheck CheckSpend(ZonePlayer player, uint currencyId, ulong cost)
    {
        if (_currencies.MaxOf(currencyId) == 0)
            return SpendCheck.Unknown;
        if (_currencies.IsPaid(currencyId))
            return SpendCheck.PaidOnly;
        player.Wallet.TryGetValue(currencyId, out uint have);
        return have < cost ? SpendCheck.NotEnough : SpendCheck.Ok;
    }

    /// <summary>재화를 뺀다. 잔액이 충분한지(그리고 존 서버가 차감할 수 있는 재화인지)는 호출한 쪽이 먼저 확인했어야 한다. 알림은 호출한 쪽이 보낸다.</summary>
    private static void SpendCurrency(ZonePlayer player, uint currencyId, ulong cost)
    {
        player.Wallet.TryGetValue(currencyId, out uint have);
        player.Wallet[currencyId] = (uint)(have > cost ? have - cost : 0);
        player.SaveDirty = true;
    }

    /// <summary>본인에게 레벨/경험치 현황을 보낸다. 레벨 표가 없으면 보내지 않는다.</summary>
    private void SendExp(ZonePlayer player, uint gained, bool levelUp)
    {
        if (_levels.MaxLevel == 0)
            return;

        bool max = player.Level >= _levels.MaxLevel;
        ZcExpNotify n = new ZcExpNotify
        {
            Level = (ushort)player.Level,
            Flags = (byte)((levelUp ? ZcExpNotify.FlagLevelUp : 0) | (max ? ZcExpNotify.FlagMaxLevel : 0)),
            Exp = player.Exp,
            ExpToNext = _levels.ExpToNext(player.Level),
            Gained = gained,
        };
        SendPacket(player, n);
        if (levelUp)
            SendGrowthState(player);            // 레벨 목표를 채웠을 수 있다(받기 버튼/빨간 점 갱신)
    }

    /// <summary>
    /// 경험치를 준다. 필요량을 채우면 레벨이 오르고(여러 번 가능), 오를 때마다 능력치를 레벨 배율로 다시 계산해 체력/MP를 가득 채운다.
    /// 최대 레벨이면 경험치는 쌓지 않는다. 존 스레드에서만 부른다.
    /// </summary>
    private void GrantExp(ZonePlayer player, uint amount)
    {
        if (_levels.MaxLevel == 0 || amount == 0 || player.Level >= _levels.MaxLevel)
            return;

        ulong exp = (ulong)player.Exp + amount;
        uint level = player.Level;
        while (level < _levels.MaxLevel && exp >= _levels.ExpToNext(level))
        {
            exp -= _levels.ExpToNext(level);
            ++level;
        }
        bool up = level != player.Level;
        player.Level = level;
        player.Exp = level >= _levels.MaxLevel ? 0 : (uint)exp;
        player.SaveDirty = true;

        if (up)
            ApplyLevelChange(player);
        SendExp(player, amount, up);
    }

    /// <summary>
    /// 레벨이 바뀐 뒤의 갱신: 무료 판다/스킬 지급, 레벨 배율 능력치(체력/MP 가득), 영웅 정보, 전투력. 레벨 업과 운영 명령(레벨 지정)이 함께 쓴다.
    /// 레벨이 내려가도 이미 지급된 판다/스킬은 회수하지 않는다.
    /// </summary>
    private void ApplyLevelChange(ZonePlayer player)
    {
        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        bool newPets = GrantFreePets(player);           // 능력치 계산에 들어가므로 먼저 지급한다(장착한 판다가 없던 경우 새 판다를 장착한다)
        if (hero != null && ChangeStats(player.Id, HeroStatsOf(player, hero), true))
        {
            ZcHealNotify h = new ZcHealNotify { EntityId = player.Id, Amount = 0, Hp = player.Hp, MaxHp = player.CombatStats.MaxHp };
            BroadcastPacket(player, h);         // 주변 플레이어의 체력 막대가 새 최대 체력을 쓰도록 알린다
        }
        if (hero != null && GrantFreeSkills(player, hero))
        {
            SendSkillBook(player);              // 레벨이 되어 새로 개방된 무료 스킬
            SaveNow(player);
        }
        if (newPets)
        {
            SendPetBook(player);                // 레벨이 되어 새로 지급된 무료 판다
            SaveNow(player);
        }
        SendHeroStats(player);                  // 영웅 정보 창이 새 레벨의 능력치를 보이도록 알린다
        RefreshCombatPower(player, false);      // 레벨 배율과 새 스킬이 모두 반영된 뒤에 한 번만 계산한다
    }

    // ------------------------------------------------------------------------------------------------
    // 스폰/디스폰 (ZonePlayer가 AOI 통지에서 호출)
    // ------------------------------------------------------------------------------------------------

    /// <summary>시야에 들어온 엔티티의 현재 상태를 해당 플레이어에게 보낸다.</summary>
    public void SendSpawn(ZonePlayer to, ZoneEntity about)
    {
        ZcSpawnNotify n = new ZcSpawnNotify
        {
            EntityId = about.Id,
            EntityType = (byte)about.Type,
            PosX = about.Pos.X,
            PosY = about.Pos.Y,
            DestX = about.Dest.X,
            DestY = about.Dest.Y,
            Speed = about.Speed,
            Moving = (byte)(about.IsMoving ? 1 : 0),
            Hp = about.Hp,
            MaxHp = about.CombatStats.MaxHp,
            Dead = (byte)(about.IsAlive ? 0 : 1),
        };
        if (about is ZonePlayer ap)
            n.TemplateId = ap.HeroId;
        else if (about is GroundItem gi)
            n.TemplateId = gi.ItemId;       // 지면 아이템: templateId = 아이템 ID, hp = maxHp = 수량
        else
            n.TemplateId = about is Monster m && _monsters.IsAiMonster(about) ? m.Template.Id : 0;

        SendPacket(to, n);
        if (about is ZonePlayer named && named.Name.Length != 0)
            SendPacket(to, new ZcPlayerNameNotify { EntityId = named.Id, Name = named.Name, Rank = ShownRank(named) });       // 스폰 바로 뒤에 이름
    }

    /// <summary>시야에서 벗어난 엔티티를 해당 플레이어에게 알린다.</summary>
    public void SendDespawn(ZonePlayer to, ZoneEntity about)
    {
        ZcDespawnNotify n = new ZcDespawnNotify { EntityId = about.Id };
        SendPacket(to, n);
    }

    // ------------------------------------------------------------------------------------------------
    // FieldZone 통지 -> 패킷
    // ------------------------------------------------------------------------------------------------

    protected override void OnEntityRemoved(ZoneEntity entity)
    {
        _drops.OnRemoved(entity);
        _monsters.OnRemoved(entity);
    }

    protected override void OnEntityMoveStarted(ZoneEntity entity)
    {
        ZcMoveNotify n = new ZcMoveNotify
        {
            EntityId = entity.Id,
            StartX = entity.Pos.X,
            StartY = entity.Pos.Y,
            DestX = entity.Dest.X,
            DestY = entity.Dest.Y,
            Speed = entity.Speed,
            ServerTimeMs = NowMs,
        };
        BroadcastPacket(entity, n);
    }

    protected override void OnEntityMoveStopped(ZoneEntity entity, bool arrived)
    {
        ZcStopNotify n = new ZcStopNotify { EntityId = entity.Id, PosX = entity.Pos.X, PosY = entity.Pos.Y, Arrived = (byte)(arrived ? 1 : 0) };
        BroadcastPacket(entity, n);
    }

    protected override void OnEntityTeleported(ZoneEntity entity)
    {
        ZcStopNotify stop = new ZcStopNotify { EntityId = entity.Id, PosX = entity.Pos.X, PosY = entity.Pos.Y, Arrived = 0 };
        BroadcastPacket(entity, stop);

        ZcCorrectPosNotify correct = new ZcCorrectPosNotify { Reason = (byte)CorrectPosReason.Teleported, PosX = entity.Pos.X, PosY = entity.Pos.Y };
        SendPacketToEntity(entity, correct);
    }

    protected override void OnMoveRejected(ZoneEntity entity, MoveResult reason)
    {
        CorrectPosReason code = reason switch
        {
            MoveResult.OutOfBounds => CorrectPosReason.OutOfBounds,
            MoveResult.Immobile => CorrectPosReason.Immobile,
            MoveResult.Dead => CorrectPosReason.Dead,
            MoveResult.Blocked => CorrectPosReason.Blocked,
            MoveResult.Stunned => CorrectPosReason.Stunned,
            MoveResult.Rooted => CorrectPosReason.Rooted,
            _ => CorrectPosReason.PositionMismatch,
        };
        if (reason == MoveResult.PositionMismatch && entity is ZonePlayer offender)
            Penalize(offender, Limits.MismatchWeight);
        ZcCorrectPosNotify n = new ZcCorrectPosNotify { Reason = (byte)code, PosX = entity.Pos.X, PosY = entity.Pos.Y };
        SendPacketToEntity(entity, n);
    }

    protected override void OnEntityDamaged(ZoneEntity? attacker, ZoneEntity victim, int damage)
    {
        ZcDamageNotify n = new ZcDamageNotify
        {
            AttackerId = attacker?.Id ?? 0,
            TargetId = victim.Id,
            Damage = damage,
            Hp = victim.Hp,
            MaxHp = victim.CombatStats.MaxHp,
        };
        BroadcastCombatPacket(victim, attacker, n);
        if (attacker is ZonePlayer fighter)
            fighter.CombatUntilMs = NowMs + AccessoryData.CombatLockMs;       // 장신구 교체 제한(전투 중 금지): 때리거나 맞은 때부터 한동안
        if (victim is ZonePlayer struck)
            struck.CombatUntilMs = NowMs + AccessoryData.CombatLockMs;
        PetOnDamaged(attacker, victim);
        _monsters.OnDamaged(attacker, victim, damage);
    }

    protected override void OnEntityDied(ZoneEntity victim, ZoneEntity? killer)
    {
        ZcDeathNotify n = new ZcDeathNotify { EntityId = victim.Id, KillerId = killer?.Id ?? 0 };
        BroadcastCombatPacket(victim, killer, n);
        DuelOnDied(victim);
        if (victim is Monster dead && _monsters.IsAiMonster(victim))
            _drops.OnMonsterDied(dead, killer);
        if (victim is Monster slain && !slain.IsSummoned && killer is ZonePlayer killerPlayer)
        {
            uint monsterExp = _levels.ExpOf(slain.Template.Id);
            GrantExp(killerPlayer, AccessoryData.Boost(monsterExp, Accessories.ExpPermille(killerPlayer.AccKind, killerPlayer.AccTier), ref killerPlayer.ExpBonusCarry));       // 부적 등 낀 장신구의 경험치 보너스(공적치는 원래 경험치로 계산한다)
            GrantCurrency(killerPlayer, slain.Template.Id);
            GrantMerit(killerPlayer, slain, monsterExp);
            GrantEquipDrops(killerPlayer, slain);
            GrantAccessoryDrops(killerPlayer, slain);
            QuestCount(killerPlayer, QuestData.Kind.Kill, slain.Template.Id);
        }
        _monsters.OnDied(victim);
    }

    protected override void OnEntityRespawned(ZoneEntity entity)
    {
        ulong now = NowMs;
        ZcRespawnNotify n = new ZcRespawnNotify
        {
            EntityId = entity.Id,
            PosX = entity.Pos.X,
            PosY = entity.Pos.Y,
            Hp = entity.Hp,
            MaxHp = entity.CombatStats.MaxHp,
            InvulnerableMs = IsInvulnerable(entity) && entity.InvulnerableUntilMs > now ? (uint)(entity.InvulnerableUntilMs - now) : 0,
        };
        BroadcastPacket(entity, n);
        _monsters.OnRespawned(entity);
    }

    protected override void OnEntityHealed(ZoneEntity entity, int amount)
    {
        ZcHealNotify n = new ZcHealNotify { EntityId = entity.Id, Amount = amount, Hp = entity.Hp, MaxHp = entity.CombatStats.MaxHp };
        BroadcastPacket(entity, n);
    }

    protected override void OnEntityHealedBy(ZoneEntity source, ZoneEntity target, int healed) => _monsters.OnHealedBy(source, target, healed);

    protected override void OnEntityStatChanged(ZoneEntity entity)
    {
        if (entity is ZonePlayer p)
            SendStat(p);
    }

    protected override void OnSkillHit(ZoneEntity caster, SkillTemplate skill, ZoneEntity victim) => _monsters.OnSkillHit(caster, skill, victim);

    protected override void OnAttackRejected(ZoneEntity attacker, ulong targetId, AttackResult reason)
    {
        AttackRejectReason code = reason switch
        {
            // 대상 없음과 사거리 밖은 구분하지 않는다(엔티티 존재 여부 비노출)
            AttackResult.TargetNotFound => AttackRejectReason.OutOfRange,
            AttackResult.OutOfRange => AttackRejectReason.OutOfRange,
            AttackResult.AttackerDead => AttackRejectReason.AttackerDead,
            AttackResult.TargetDead => AttackRejectReason.TargetDead,
            AttackResult.TargetInvulnerable => AttackRejectReason.TargetInvulnerable,
            AttackResult.NoLineOfSight => AttackRejectReason.NoLineOfSight,
            AttackResult.Casting => AttackRejectReason.Casting,
            AttackResult.Stunned => AttackRejectReason.Stunned,
            _ => AttackRejectReason.InvalidTarget,
        };
        ZcAttackRejectNotify n = new ZcAttackRejectNotify { TargetId = targetId, Reason = (byte)code };
        SendPacketToEntity(attacker, n);
    }

    protected override void OnSkillCast(ZoneEntity caster, SkillTemplate skill, ulong targetId, Vec2 center, uint hitCount)
    {
        ZcSkillNotify n = new ZcSkillNotify { CasterId = caster.Id, SkillId = skill.Id, TargetId = targetId, X = center.X, Y = center.Y, HitCount = hitCount };
        BroadcastPacket(caster, n);
        if (caster is ZonePlayer casterPlayer)
            QuestCount(casterPlayer, QuestData.Kind.UseSkill, skill.Id);
    }

    protected override void OnSkillCastStarted(ZoneEntity caster, SkillTemplate skill, ulong targetId, Vec2 center)
    {
        ZcSkillCastNotify n = new ZcSkillCastNotify { CasterId = caster.Id, SkillId = skill.Id, TargetId = targetId, X = center.X, Y = center.Y, CastTimeMs = skill.CastTimeMs };
        BroadcastPacket(caster, n);
    }

    protected override void OnSkillCastCancelled(ZoneEntity caster, SkillTemplate skill, CoreCancel reason)
    {
        ProtoCancel code = reason switch
        {
            CoreCancel.Moved => ProtoCancel.Moved,
            CoreCancel.Died => ProtoCancel.Died,
            CoreCancel.OutOfRange => ProtoCancel.OutOfRange,
            CoreCancel.NoLineOfSight => ProtoCancel.NoLineOfSight,
            CoreCancel.Stunned => ProtoCancel.Stunned,
            _ => ProtoCancel.InvalidTarget,
        };
        ZcSkillCancelNotify n = new ZcSkillCancelNotify { CasterId = caster.Id, SkillId = skill.Id, Reason = (byte)code };
        BroadcastPacket(caster, n);
    }

    protected override void OnProjectileLaunched(ZoneEntity caster, SkillTemplate skill, uint projectileId, ulong targetId, Vec2 from, Vec2 to, uint flightMs)
    {
        ZcProjectileNotify n = new ZcProjectileNotify
        {
            ProjectileId = projectileId,
            CasterId = caster.Id,
            SkillId = skill.Id,
            TargetId = targetId,
            X0 = from.X,
            Y0 = from.Y,
            X1 = to.X,
            Y1 = to.Y,
            FlightMs = flightMs,
        };
        BroadcastPacket(caster, n);
    }

    protected override void OnProjectileImpact(ZoneEntity caster, SkillTemplate skill, uint projectileId, Vec2 center, uint hitCount)
    {
        ZcSkillImpactNotify n = new ZcSkillImpactNotify { ProjectileId = projectileId, CasterId = caster.Id, SkillId = skill.Id, X = center.X, Y = center.Y, HitCount = hitCount };
        BroadcastPacket(caster, n);
    }

    protected override void OnStatusApplied(ZoneEntity entity, StatusTemplate status, ulong casterId)
    {
        ZcStatusNotify n = new ZcStatusNotify { EntityId = entity.Id, StatusId = status.Id, CasterId = casterId, DurationMs = status.DurationMs, Applied = 1 };
        BroadcastPacket(entity, n);
    }

    /// <summary>사망으로 풀린 경우는 사망 통지가 대신하므로 보내지 않는다.</summary>
    protected override void OnStatusEnded(ZoneEntity entity, uint statusId, StatusEndReason reason)
    {
        if (reason == StatusEndReason.Died)
            return;
        ZcStatusNotify n = new ZcStatusNotify { EntityId = entity.Id, StatusId = statusId, Applied = 0 };
        BroadcastPacket(entity, n);
    }

    protected override void OnSkillRejected(ZoneEntity caster, SkillTemplate skill, SkillResult reason)
    {
        SkillRejectReason code = reason switch
        {
            SkillResult.CasterDead => SkillRejectReason.CasterDead,
            SkillResult.Cooldown => SkillRejectReason.Cooldown,
            SkillResult.OutOfRange => SkillRejectReason.OutOfRange,
            SkillResult.NoLineOfSight => SkillRejectReason.NoLineOfSight,
            SkillResult.Casting => SkillRejectReason.Casting,
            SkillResult.Stunned => SkillRejectReason.Stunned,
            SkillResult.NotEnoughMp => SkillRejectReason.NotEnoughMp,
            _ => SkillRejectReason.InvalidTarget,
        };
        SendSkillReject(caster, skill.Id, code);
    }

    private void SendSkillReject(ZoneEntity to, uint skillId, SkillRejectReason reason)
    {
        ZcSkillRejectNotify n = new ZcSkillRejectNotify { SkillId = skillId, Reason = (byte)reason };
        SendPacketToEntity(to, n);
    }

    protected override StatusTemplate? FindStatusTemplate(uint statusId) => _heroes.FindStatus(statusId);

    protected override void OnUpdate(uint dtMs)
    {
        // 단계마다 예외를 따로 격리한다: 한 단계가 계속 예외를 던져도 나머지(특히 맨 끝의 주기 저장)가 멈추지 않는다.
        try { base.OnUpdate(dtMs); }
        catch (Exception e) { LogUpdateFailure("field", e); }
        try { _monsters.Update(); }
        catch (Exception e) { LogUpdateFailure("monsters", e); }
        try { DuelUpdate(); }
        catch (Exception e) { LogUpdateFailure("duel", e); }
        try { PetUpdate(); }
        catch (Exception e) { LogUpdateFailure("pets", e); }
        try { QuestUpdate(); }
        catch (Exception e) { LogUpdateFailure("quests", e); }
        try { AutoSave(); }
        catch (Exception e) { LogUpdateFailure("autosave", e); }
    }

    private void LogUpdateFailure(string step, Exception e)
        => LogThrottle.Error("battlezone.update-failed." + step, 1000, "[BattleZone] exception in update step. zoneId={0}, step={1}, what={2}", ZoneId, step, e);

    protected override uint GetRespawnDelayMs(ZoneEntity victim)
        => _monsters.IsAiMonster(victim) ? _monsters.GetRespawnDelayMs(victim) : base.GetRespawnDelayMs(victim);

    protected override Vec2 GetRespawnPos(ZoneEntity entity)
    {
        Vec2 pos = default;
        return _monsters.GetRespawnPos(entity, ref pos) ? pos : base.GetRespawnPos(entity);
    }

    // ------------------------------------------------------------------------------------------------
    // 송신 도우미
    // ------------------------------------------------------------------------------------------------

    // 패킷 구조체를 직렬화해서 보내는 도우미. 버퍼는 이 메서드 안에서 stackalloc으로 잡고 구조체마다 JIT가 따로 만들므로 할당이 없다.
    // 이미 직렬화한 한 장을 여러 곳에 보내는 경우(채팅)만 아래 Span 버전을 직접 쓴다.

    private void SendPacket<T>(ZonePlayer to, in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        SendToPlayer(to, buf);
    }

    private void SendPacketToEntity<T>(ZoneEntity to, in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        SendToEntity(to, buf);
    }

    private void BroadcastPacket<T>(ZoneEntity about, in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        BroadcastAround(about, buf);
    }

    private void BroadcastCombatPacket<T>(ZoneEntity victim, ZoneEntity? other, in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        BroadcastCombat(victim, other, buf);
    }

    private bool TrySendClientState<T>(ulong clientSessionId, in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        return _link.TrySendClientState(clientSessionId, buf);
    }

    private bool TrySendPacketToGateway<T>(in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        return _link.TrySendToGateway(buf);
    }

    internal bool TryGetRouteCharacter(ulong sessionId, out ulong charId)
    {
        charId = 0;
        if (!_sessionToPlayer.TryGetValue(sessionId, out ZonePlayer? player)) return false;
        charId = player.Id;
        return true;
    }

    internal bool HasClientRoute(ulong sessionId, ulong charId) => _sessionToPlayer.TryGetValue(sessionId, out ZonePlayer? player) && player.Id == charId;

    private void SendClientControl<T>(ulong sessionId, in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        _link.SendClientControl(sessionId, buf);
    }

    private void SendPacketToGateway<T>(in T packet) where T : struct, IPacket
    {
        Span<byte> buf = stackalloc byte[T.PacketSize];
        packet.Write(buf);
        _link.SendToGateway(buf);
    }

    private void SendToPlayer(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (ReferenceEquals(_strictSnapshotPlayer, player))
        {
            if (player.IsLeaving || _link is not ZoneServerMain host ||
                _strictSnapshotSource == null ||
                !host.TrySendOwnedSnapshotPacket(_strictSnapshotSource, player.ClientSessionId, packet))
                throw new InvalidOperationException("Owned entry snapshot packet could not be queued on the original link.");
            Metrics.CountOut(packet.Length);
            return;
        }
        if (player.IsLeaving)
            return;

        Metrics.CountOut(packet.Length);
        _link.SendToClient(player.ClientSessionId, packet);
    }

    /// <summary>엔티티가 플레이어면 해당 클라이언트로 패킷을 보낸다. 플레이어가 아니면 무시한다.</summary>
    private void SendToEntity(ZoneEntity target, ReadOnlySpan<byte> packet)
    {
        if (target is ZonePlayer p)
            SendToPlayer(p, packet);
    }

    /// <summary>엔티티 본인과 시야(AOI) 안 플레이어 전원에게 같은 패킷을 멀티캐스트 중계 하나로 보낸다.</summary>
    private void BroadcastAround(ZoneEntity entity, ReadOnlySpan<byte> packet)
    {
        // 시야에 플레이어가 없는 몬스터(복귀 중 이동/회복, 외딴 곳의 부활 등)는 알릴 대상이 없으니 AOI를 훑지 않는다.
        if (HasNoObserver(entity))
            return;

        _recipients.Clear();
        AddRecipient(entity);
        base.ForEachWatcherInAoi(entity, _addRecipientFn);   // 타입 있는 오버로드는 호출마다 람다를 만들므로 베이스를 직접 부른다
        FlushRecipients(packet);
    }

    /// <summary>
    /// 피해자 본인과 시야 안 플레이어 전원에게 보내고, 전투 상대(공격자/처치자)가 그 시야에 없었으면 따로 보낸다.
    /// 사거리가 시야보다 길거나 AOI 히스테리시스로 서로 보이지 않아도 공격자가 결과를 받도록 보장한다.
    /// </summary>
    private void BroadcastCombat(ZoneEntity victim, ZoneEntity? other, ReadOnlySpan<byte> packet)
    {
        _recipients.Clear();
        AddRecipient(victim);
        _combatOther = other;
        _combatOtherVisited = other == null || ReferenceEquals(other, victim);     // 자기 자신이 상대면 이미 수신자다
        base.ForEachWatcherInAoi(victim, _combatVisitFn);
        if (!_combatOtherVisited)
            AddRecipient(other!);
        _combatOther = null;
        FlushRecipients(packet);
    }

    private void CombatVisit(ZoneEntity neighbor)
    {
        if (ReferenceEquals(neighbor, _combatOther))
            _combatOtherVisited = true;
        AddRecipient(neighbor);
    }

    /// <summary>이 엔티티의 변화를 볼 플레이어가 없다고 확실하면 true. AI 몬스터는 시야 안 플레이어 수를 이미 세고 있다.</summary>
    private bool HasNoObserver(ZoneEntity entity)
        => entity is Monster m && _monsters.IsAiMonster(entity) && m.NearPlayers == 0;

    private void AddRecipient(ZoneEntity target)
    {
        if (target is ZonePlayer p)
            _recipients.Add(p.ClientSessionId);
    }

    private void FlushRecipients(ReadOnlySpan<byte> packet)
    {
        if (_recipients.Count == 0)
            return;
        Metrics.CountBroadcast(_recipients.Count, packet.Length);
        _link.SendToClients(CollectionsMarshal.AsSpan(_recipients), packet);
    }
}
