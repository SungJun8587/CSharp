using System.Linq;
// ZoneServerMain.cs : 존 서버 본체. 전투 존을 띄우고 Gateway에 접속해 등록/하트비트/입장/중계를 처리한다.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Core.Net;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

/// <summary>
/// 시작 순서: 데이터 로드/검증 → 존 생성 → 존 스레드 시작 → 링크 스레드 시작 → Gateway 접속.
/// Gateway가 아직 떠 있지 않아도 Start()는 성공하며, 링크 스레드가 연결될 때까지 지수 백오프로 재접속한다.
/// 정지 순서: 링크 스레드 → 클라이언트 서비스(세션 종료까지 대기) → 존. 서비스를 존보다 먼저 닫아야 Gateway 패킷이 정지한 존으로 Post되지 않는다.
/// </summary>
public sealed class ZoneServerMain : IZoneLink, Game.ZoneCommon.IServerHost
{
    private const int GatewayResolveTimeoutMs = 3000;   // Gateway 주소 이름 해석 제한 시간
    private const int LinkTickMs = 200;         // 링크 스레드 틱 간격
    private const int ReconnectMinMs = 500;     // 재접속 최소 대기
    private const int ReconnectMaxMs = 5000;    // 재접속 최대 대기(지수 백오프 상한)
    private const int ReconnectJitterMs = 250;  // 게이트웨이 재시작 뒤 여러 존 서버가 같은 순간에 몰리지 않게 대기에 더하는 무작위 폭

    private const int RelayJobPoolMax = 512;       // Core.Util.ObjectPool 은 슬롯 배열을 훑으므로 작게 둔다. 한 틱에 이보다 많이 쌓이는 초과분만 새로 만든다
    private static readonly ObjectPool<RelayJob> s_relayJobs = new ObjectPool<RelayJob>(static () => new RelayJob(), RelayJobPoolMax);

    // Zone-thread only: never fall back to a replacement link for client traffic.
    private readonly Dictionary<ulong, ZoneLinkSession> _clientRoutes = new();
    private readonly Dictionary<ulong, (ZoneLinkSession Link, ulong Epoch, ulong Revision)> _saveReceipts = new();
    private readonly Dictionary<ulong, int> _retryEndpoints = new();
    private readonly object _linkLock = new object();
    private ZoneServerOptions _options = new ZoneServerOptions();
    private BattleZone? _zone;
    private ClientService? _client;
    private volatile SecondaryLink[] _secondary = Array.Empty<SecondaryLink>();
    private bool _discoveryEnabled;
    private Task<IReadOnlyList<IPEndPoint>>? _discoveryTask;
    private long _nextDiscovery;
    private IPEndPoint? _primaryEndpoint;
    private bool _stagingGameplay;
    private readonly Dictionary<(ZoneLinkSession Link, ulong CharId), (PlayerState State, long Expires)> _incomingRestores = new();
    private readonly Dictionary<(ZoneLinkSession Link, ulong CharId), (string Name, long Expires)> _incomingNames = new();
    private sealed class SecondaryLink
    {
        internal IPEndPoint Endpoint = null!;
        internal ClientService? Client;
        internal volatile ZoneLinkSession? Link;
        internal bool Reconnect = true;
        internal long NextConnect;
        internal long NextHeartbeat;
        internal long Deadline;
        internal readonly BackoffState Backoff = new(ReconnectMinMs, ReconnectMaxMs, jitterMs: ReconnectJitterMs);
    }
    private Thread? _linkThread;
    private volatile ZoneLinkSession? _link;    // 현재 연결. 쓰기는 _linkLock 안에서, 읽기(송신 경로)는 락 없이
    private bool _needReconnect;                // 재접속이 필요하다 (_linkLock으로 보호)
    private readonly BackoffState _reconnectBackoff = new BackoffState(ReconnectMinMs, ReconnectMaxMs, jitterMs: ReconnectJitterMs);   // (_linkLock으로 보호)
    private bool _stopRequested;                // (_linkLock으로 보호)
    private ulong _lastRejectedJobs;           // 링크 스레드 전용
    private ulong _lastFailedJobs;
    private byte[]? _authKey;               // Gateway 연결 인증 키(null이면 인증 안 함). Start()에서 정한다
    private readonly PendingRequests<bool> _registerPending = new PendingRequests<bool>(maxPerOwner: 1);   // 등록 응답 대기(연결당 하나). 링크 스레드가 Advance()로 만료시킨다
    private long _duplicateSinceMs;            // 처음 DuplicateZone 으로 거부된 시각(0이면 없음). 등록에 성공하면 비운다
    private int _registerRejected;

    /// <summary>Gateway가 등록을 거부했는가(중복 존 ID, 프로토콜 버전 불일치 등). 거부되면 프로세스를 종료해야 한다.</summary>
    public bool IsRegisterRejected => Volatile.Read(ref _registerRejected) != 0;

    /// <summary>Gateway에 등록이 끝났는가.</summary>
    public bool IsRegistered => _link?.IsRegistered == true;

    /// <summary>전투 존 (Start() 성공 후). 테스트/모니터링용.</summary>
    public BattleZone? Zone => _zone;

    public void Dispose() => Stop();

    // ------------------------------------------------------------------------------------------------
    // 시작/정지
    // ------------------------------------------------------------------------------------------------

    public bool Start(ZoneServerOptions options)
    {
        if (options.ProductionMode && !ProductionSecurity.ValidateZone(options, out string securityError))
        {
            LogManager.Error("[ZoneServerMain] production policy rejected: {0}", securityError);
            return false;
        }
        if (_secondary.Length != 0) return false;
        string extra = global::Game.Configuration.FeatureJson.Text("ZoneServer.Features.json", "MultiGateway.SecondaryGateways") ?? "";
        _stagingGameplay = global::Game.Configuration.FeatureJson.Flag("ZoneServer.Features.json", "MultiGateway.EnableGameplay");
        if (_stagingGameplay && options.ProductionMode) return false;
        var endpoints = new HashSet<IPEndPoint>();
        if (extra.Length != 0)
        {
            if (options.ProductionMode || options.AuthSecret.Length < 32 || !IPAddress.TryParse(options.GatewayIp, out IPAddress? primary) || !IPAddress.IsLoopback(primary)) return false;
            endpoints.Add(new IPEndPoint(primary, options.GatewayPort));
            foreach (string value in extra.Split(','))
            {
                if (!IPEndPoint.TryParse(value, out IPEndPoint? endpoint) || !IPAddress.IsLoopback(endpoint.Address) || endpoint.Port == 0 || !endpoints.Add(endpoint) || endpoints.Count > 8) return false;
            }
            endpoints.Remove(new IPEndPoint(primary, options.GatewayPort));
        }
        _discoveryEnabled = global::Game.Configuration.FeatureJson.Flag("ZoneServer.Features.json", "MultiGateway.EnableDiscovery");
        if (_discoveryEnabled)
        {
            if (options.ProductionMode || options.AuthSecret.Length < 32 || !IPAddress.TryParse(options.GatewayIp, out var primary) || !IPAddress.IsLoopback(primary)) return false;
            try
            {
                foreach (IPEndPoint endpoint in GatewayDiscovery.Load())
                {
                    if (!endpoint.Equals(new IPEndPoint(primary, options.GatewayPort))) endpoints.Add(endpoint);
                }
                if (endpoints.Count > 7) return false;
            }
            catch (Exception ex)
            {
                LogManager.Error("[ZoneServerMain] discovery failed: {0}", ex.GetType().Name);
                return false;
            }
        }
        _options = options;
        if (options.AuthSecret.Length != 0 && options.AuthSecret.Length < ZoneAuth.MinSecretLength)
        {
            LogManager.Error("[ZoneServerMain] AuthSecret must be at least {0} characters.", ZoneAuth.MinSecretLength);
            return false;
        }
        _authKey = ZoneAuth.KeyFrom(options.AuthSecret);
        lock (_linkLock)
        {
            _stopRequested = false;
            _needReconnect = false;
            _reconnectBackoff.Reset();
        }
        _duplicateSinceMs = 0;
        Volatile.Write(ref _registerRejected, 0);

        // 1. 존 생성/구동
        FieldZoneConfig zoneConfig = new FieldZoneConfig();
        zoneConfig.Zone.ZoneId = options.ZoneId;
        zoneConfig.Zone.TickIntervalMs = options.TickIntervalMs;
        zoneConfig.MinX = options.MinX;
        zoneConfig.MinY = options.MinY;
        zoneConfig.MaxX = options.MaxX;
        zoneConfig.MaxY = options.MaxY;
        zoneConfig.CellSize = options.CellSize;
        zoneConfig.RespawnDelayMs = options.RespawnDelayMs;
        // 존별 규칙: 규칙 파일(ZoneRule.json)에 이 존의 행이 있으면 그것을, 없으면 옵션의 기본값을 쓴다. 형식이 틀리면 구동하지 않는다.
        bool allowPvp = options.AllowPvp;
        bool allowDuel = options.AllowDuel;
        ZoneRuleEntry? zoneRule = null;
        uint blockZone = options.ZoneId;        // 장애물을 읽을 존 번호(규칙의 Terrain 이 있으면 그 존의 지형)
        if (options.GameDataDir.Length != 0)
        {
            if (!ZoneRuleTable.TryLoad(options.GameDataDir, options.ZoneId, out ZoneRuleEntry? rule))
            {
                LogManager.Error("[ZoneServerMain] zone rule load failed. dir={0}", options.GameDataDir);
                return false;
            }
            zoneRule = rule;
            if (rule != null)
            {
                allowPvp = rule.AllowPvp;
                allowDuel = rule.AllowDuel;
                if (rule.Terrain != 0) blockZone = rule.Terrain;
            }
        }
        zoneConfig.AllowPvp = allowPvp;
        zoneConfig.RespawnInvulnMs = options.RespawnInvulnMs;

        Vec2 spawnPos = new Vec2(options.SpawnX, options.SpawnY);

        // 기획 데이터. 폴더가 지정됐는데 읽기/검증에 실패하면 구동하지 않는다(데이터 없이 조용히 뜨는 것이 더 위험).
        // 폴더가 비어 있으면 몬스터 없이, 내장 기본 영웅 하나로 구동한다.
        HeroData? heroData = null;
        MonsterData? monsterData = null;
        BossData? bossData = null;
        DropData? dropData = null;
        LevelData? levelData = null;
        CurrencyData? currencyData = null;
        ConsumableData? consumableData = null;
        CombatPowerData? combatPowerData = null;
        PetData? petData = null;
        ShopData? shopData = null;
        AttendanceData? attendanceData = null;
        GrowthData? growthData = null;
        EnhanceData? enhanceData = null;
        EquipUpgradeData? equipUpgradeData = null;
        NpcData? npcData = null;
        RankData? rankData = null;
        EquipData? equipData = null;
        EquipDropData? equipDropData = null;
        AccessoryData? accessoryData = null;
        AccessoryDropData? accessoryDropData = null;
        QuestData? questData = null;
        if (options.GameDataDir.Length != 0)
        {
            heroData = GameDataLoader.LoadHeroes(options.GameDataDir);
            monsterData = GameDataLoader.LoadMonsters(options.GameDataDir);
            if (heroData != null && monsterData != null)
                bossData = GameDataLoader.LoadBosses(options.GameDataDir, monsterData, heroData);
            if (monsterData != null && bossData != null && zoneRule != null && (zoneRule.AllMonsterCount != 0 || zoneRule.AllBossCount != 0))
                LogManager.Info("[ZoneServerMain] all-monster spawn rows added. zoneId={0}, rows={1}", options.ZoneId, AllSpawnLayout.Add(monsterData, bossData, options.ZoneId, zoneRule.AllMonsterCount, zoneRule.AllBossCount));
            if (monsterData != null)
                dropData = GameDataLoader.LoadDrops(options.GameDataDir, monsterData);
            if (monsterData != null)
                levelData = GameDataLoader.LoadLevels(options.GameDataDir, monsterData);
            if (monsterData != null)
                currencyData = GameDataLoader.LoadCurrencies(options.GameDataDir, monsterData);
            if (heroData != null)
                consumableData = GameDataLoader.LoadConsumables(options.GameDataDir, heroData);
            combatPowerData = GameDataLoader.LoadCombatPower(options.GameDataDir);
            if (currencyData != null)
                petData = GameDataLoader.LoadPets(options.GameDataDir, currencyData);
            if (currencyData != null && consumableData != null)
                shopData = GameDataLoader.LoadShop(options.GameDataDir, currencyData, consumableData, levelData);
            if (currencyData != null && consumableData != null)
            {
                attendanceData = GameDataLoader.LoadAttendance(options.GameDataDir, currencyData, consumableData);
                if (attendanceData == null)
                {
                    LogManager.Error("[ZoneServerMain] attendance data load failed. dir={0}", options.GameDataDir);
                    return false;
                }
                growthData = GameDataLoader.LoadGrowth(options.GameDataDir, currencyData, consumableData, levelData);
                if (growthData == null)
                {
                    LogManager.Error("[ZoneServerMain] growth data load failed. dir={0}", options.GameDataDir);
                    return false;
                }
                (EnhanceData, EquipUpgradeData)? enhance = GameDataLoader.LoadEnhance(options.GameDataDir, currencyData, consumableData);
                if (enhance == null)
                {
                    LogManager.Error("[ZoneServerMain] enhance data load failed. dir={0}", options.GameDataDir);
                    return false;
                }
                enhanceData = enhance.Value.Item1;
                equipUpgradeData = enhance.Value.Item2;
            }
            if (petData != null)
                npcData = GameDataLoader.LoadNpcs(options.GameDataDir, petData);
            rankData = GameDataLoader.LoadRanks(options.GameDataDir, levelData);
            equipData = GameDataLoader.LoadEquips(options.GameDataDir);
            if (monsterData != null && equipData != null)
                equipDropData = GameDataLoader.LoadEquipDrops(options.GameDataDir, monsterData, equipData);
            accessoryData = GameDataLoader.LoadAccessories(options.GameDataDir);
            if (monsterData != null && accessoryData != null)
                accessoryDropData = GameDataLoader.LoadAccessoryDrops(options.GameDataDir, monsterData, accessoryData);
            if (equipUpgradeData != null && equipUpgradeData.Enabled && !GameDataLoader.ValidateUpgradeTargets(equipUpgradeData, equipData, accessoryData, out string upgradeError))
            {
                LogManager.Error("[ZoneServerMain] {0}", upgradeError);
                return false;
            }
            if (heroData == null || monsterData == null || bossData == null || dropData == null || levelData == null || currencyData == null || consumableData == null || combatPowerData == null || petData == null || shopData == null || npcData == null || rankData == null || equipData == null || equipDropData == null || accessoryData == null || accessoryDropData == null)
            {
                LogManager.Error("[ZoneServerMain] game data load failed. dir={0}", options.GameDataDir);
                return false;
            }

            QuestRefs questRefs = GameDataLoader.QuestRefsOf(options.GameDataDir, heroData!, monsterData!, dropData!, consumableData!, petData!, npcData!, rankData!, levelData!);
            EquipData equipRef = equipData!;
            AccessoryData accessoryRef = accessoryData!;
            questRefs.HasEquip = (slot, tier) => equipRef.Enabled && equipRef.CanWear(slot, tier);
            questRefs.HasAccessory = (kind, tier) => accessoryRef.Enabled && accessoryRef.CanWear(kind, tier);
            questData = GameDataLoader.LoadQuests(options.GameDataDir, questRefs, currencyData!, consumableData!);
            if (questData == null)
            {
                LogManager.Error("[ZoneServerMain] quest data load failed. dir={0}", options.GameDataDir);
                return false;
            }

            foreach (uint qid in questData.Ids)
            {
                foreach (QuestData.Reward rw in questData.Find(qid)!.Rewards)
                {
                    if ((rw.IsEquip && !equipData!.Enabled) || (rw.IsAccessory && !accessoryData!.Enabled))
                    {
                        LogManager.Warning("[ZoneServerMain] quest {0} gives an equip/accessory reward but that table is missing or empty: the reward is not given.", qid);
                        break;
                    }
                }
            }

            if (!rankData!.Enabled && npcData!.HasKind(NpcKind.Promote))
                LogManager.Warning("[ZoneServerMain] Npc.json has a Promote npc but Rank.json is missing or empty: promotions are refused.");

            // 장애물(Block.json). 파일이 없으면 장애물 없이 구동하고, 있는데 형식이 틀리면 구동하지 않는다.
            if (!GameDataLoader.LoadBlockMap(options.GameDataDir, blockZone, zoneConfig.MinX, zoneConfig.MinY, zoneConfig.MaxX, zoneConfig.MaxY, out BlockMap? blockMap))
            {
                LogManager.Error("[ZoneServerMain] block map load failed. dir={0}", options.GameDataDir);
                return false;
            }
            zoneConfig.BlockMap = blockMap;
        }

        MonsterSystemConfig monsterConfig = new MonsterSystemConfig { ThinkIntervalMs = options.MonsterThinkIntervalMs, MaxMonsters = options.MaxMonsterCount };

        BattleZone zone;
        try
        {
            zone = new BattleZone(zoneConfig, this, spawnPos, heroData, monsterData, monsterConfig, bossData, dropData, levelData, currencyData, consumableData, combatPowerData, petData, shopData, npcData);
            zone.Capacity = options.Capacity;
            zone.Ranks = rankData!;
            if (questData != null)
                zone.Quests = questData;
            if (attendanceData != null)
                zone.Attendance = attendanceData;
            if (growthData != null)
                zone.Growth = growthData;
            if (enhanceData != null)
                zone.Enhance = enhanceData;
            if (equipUpgradeData != null)
                zone.EquipUpgrades = equipUpgradeData;
            zone.Equips = equipData!;
            zone.EquipDrops = equipDropData!;
            if (accessoryData != null)
                zone.Accessories = accessoryData;
            if (accessoryDropData != null)
                zone.AccessoryDrops = accessoryDropData;
            zone.EntryMinLevel = zoneRule != null ? zoneRule.MinLevel : 0;
            zone.GuardEnabled = options.RequestGuardEnabled;
            zone.AdminEnabled = options.AdminCommands;
            zone.RuntimeInfo = new ZoneRuntimeInfo
            {
                ServerName = options.ServerName, ZoneKind = (byte)options.Kind, TickIntervalMs = options.TickIntervalMs, MonsterThinkIntervalMs = options.MonsterThinkIntervalMs,
                MaxMonsterCount = options.MaxMonsterCount, RespawnDelayMs = options.RespawnDelayMs, RespawnInvulnMs = options.RespawnInvulnMs, MetricsIntervalMs = options.MetricsIntervalMs,
                MinX = options.MinX, MinY = options.MinY, MaxX = options.MaxX, MaxY = options.MaxY, CellSize = options.CellSize, SpawnX = options.SpawnX, SpawnY = options.SpawnY,
            };
            if (zone.AdminEnabled)
                LogManager.Warning("[ZoneServer] AdminCommands 가 켜져 있습니다: 접속한 누구나 재화/아이템/레벨을 바꿀 수 있습니다. 운영 서버에서는 꺼야 합니다.");
            zone.SetRules(allowPvp, allowDuel);
            // 시험장(존 0)만 지형 치트를 켠다: 클라이언트가 고른 존 번호의 장애물(Block.json)로 바꾼다.
            if (options.ZoneId == 0 && options.GameDataDir.Length != 0)
            {
                string dataDir = options.GameDataDir;
                float minX = zoneConfig.MinX, minY = zoneConfig.MinY, maxX = zoneConfig.MaxX, maxY = zoneConfig.MaxY;
                zone.TerrainLoader = terrain =>
                {
                    if (!GameDataLoader.LoadBlockMap(dataDir, terrain, minX, minY, maxX, maxY, out BlockMap? m))
                        return null;
                    if (m != null)
                        return m;
                    BlockMap empty = new BlockMap();        // 그 지형에 장애물이 없으면(행 없음) 빈 맵으로 바꾼다
                    return empty.Init(minX, minY, maxX, maxY, GameDataLoader.BlockCellSize) ? empty : null;
                };
            }
        }
        catch (ArgumentException e)
        {
            LogManager.Error("[ZoneServerMain] invalid zone configuration. zoneId={0}, reason={1}", options.ZoneId, e.Message);
            return false;
        }

        // 영웅/몬스터 데이터는 존 영역/AOI 시야와 맞아야 한다(공격 사거리, 선공 거리, 입장 위치). 맞지 않으면 구동하지 않는다.
        if (!zone.ValidateMonsters(out string error))
        {
            LogManager.Error("[ZoneServerMain] game data does not fit the zone. zoneId={0}, reason={1}", options.ZoneId, error);
            zone.Shutdown();
            return false;
        }

        // 존 사이 관문(ZoneLink.json). 없으면 관문 없이 동작하고, 있는데 형식이 틀리면 구동하지 않는다.
        if (options.GameDataDir.Length != 0)
        {
            List<ZoneGateLink>? gates = ZoneLinkTable.Load(options.GameDataDir, options.ZoneId);
            if (gates == null)
            {
                LogManager.Error("[ZoneServerMain] zone link load failed. dir={0}", options.GameDataDir);
                zone.Shutdown();
                return false;
            }
            zone.SetGateLinks(gates, zoneConfig.MinX, zoneConfig.MinY, zoneConfig.MaxX, zoneConfig.MaxY);
        }

        uint spawned = zone.SpawnMonsters();
        LogManager.Info("[ZoneServerMain] monsters spawned. zoneId={0}, count={1}", options.ZoneId, spawned);

        _zone = zone;
        if (!zone.Start())
        {
            _zone = null;
            zone.Shutdown();
            return false;
        }

        // 2. Gateway 접속용 클라이언트 서비스. 세션은 1개이며, 연결이 끊기면 링크 스레드가 새 세션으로 재접속한다.
        // 이름이면 제한 시간(3초)과 동시 해석 수 상한을 두고 해석한다. IPv4 를 우선한다.
        (bool resolved, NetAddress gateway) = NetAddress.TryCreateAsync(options.GatewayIp, options.GatewayPort, GatewayResolveTimeoutMs).GetAwaiter().GetResult();
        if (!resolved)
        {
            LogManager.Error("[ZoneServerMain] invalid gateway address. ip={0}", options.GatewayIp);
            Stop();
            return false;
        }

        // 서버 간 연결은 작은 패킷을 자주 주고받으므로 Nagle을 끄고, 조용히 끊긴 연결을 keep-alive로 감지한다.
        NetServiceOptions netOptions = new NetServiceOptions
        {
            MaxSessionCount = 1,
            NoDelay = true,
            KeepAlive = true,
            Logger = new LogManagerNetLogger(NetLogLevel.Warning, "ZoneLink"),
        };
        _client = new ClientService(gateway.EndPoint, () => new ZoneLinkSession(this), netOptions);

        _primaryEndpoint = gateway.EndPoint;
        foreach (IPEndPoint endpoint in endpoints) AddSecondary(endpoint);

        // 3. 링크 스레드를 먼저 시작해, Start() 직후 첫 연결이 실패해도 재접속이 이어지게 한다.
        lock (_linkLock)
            _needReconnect = true;
        _linkThread = new Thread(LinkLoop) { Name = "ZoneLink", IsBackground = true };
        _linkThread.Start();
        return true;
    }

    public void Stop()
    {
        lock (_linkLock)
        {
            _stopRequested = true;
            Monitor.PulseAll(_linkLock);
        }

        Thread? t = _linkThread;
        _linkThread = null;
        if (t != null && t != Thread.CurrentThread)
            t.Join();

        // The bounded HTTP request never mutates link state itself.
        if (_discoveryTask != null)
        {
            try { _discoveryTask.GetAwaiter().GetResult(); }
            catch (Exception) { }
            _discoveryTask = null;
        }
        ClientService? client = _client;
        _client = null;
        client?.Close();
        foreach (SecondaryLink slot in _secondary) slot.Client?.Close();
        // Keep slot indices stable for any late callbacks; this host is single-use in staging.

        lock (_linkLock)
            _link = null;

        BattleZone? zone = _zone;
        _zone = null;
        zone?.Shutdown();
    }

    // ------------------------------------------------------------------------------------------------
    // 연결 통지 (ZoneLinkSession에서 호출)
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Gateway 연결이 완료되면 호출된다. 이전 연결의 플레이어는 새 연결에서 유효하지 않으므로 등록 요청 전에 정리를 올려
    /// 새 연결의 입장 요청이 입력 큐 순서상 항상 이 정리 뒤에 처리되게 한다.
    /// </summary>
    internal void OnLinkConnected(ZoneLinkSession session)
    {
        if (session.SecondaryIndex >= 0)
        {
            lock (_linkLock)
            {
                SecondaryLink slot = _secondary[session.SecondaryIndex];
                slot.Link = session;
                slot.Reconnect = false;
                slot.Deadline = TimeUtil.MonotonicNowMillis() + 5000;
            }
            return;
        }
        lock (_linkLock)
        {
            _link = session;
            _needReconnect = false;
            
        }

        // 등록 응답이 제한 시간 안에 오지 않으면 연결을 끊는다. 끊으면 OnLinkDisconnected 가 백오프 재접속을 예약한다.
        // (연결은 받아 놓고 응답하지 않는 Gateway 에 영원히 미등록으로 붙어 있지 않게 한다. TCP keep-alive 는 응용 계층 무응답을 못 잡는다)
        // 0 이면 응답 시간 제한을 쓰지 않는다. 대기는 요청을 보내기 전에 걸어 둔다: 응답이 먼저 도착해 아직 걸리지 않은 대기를 놓치면,
        // 이미 등록된 연결을 나중에 타임아웃이 끊게 된다.
        if (_options.RegisterTimeoutMs != 0)
        {
            long ownerId = session.SessionId;
            Volatile.Write(ref session.RegisterRequestId, _registerPending.Register(ownerId, (int)Math.Min(_options.RegisterTimeoutMs, int.MaxValue),
                static _ => { },
                reason =>
                {
                    if (reason != PendingFailure.Timeout)
                        return;
                    LogManager.Warning("[ZoneServerMain] gateway did not answer registration. zoneId={0}, timeoutMs={1}{2}", _options.ZoneId, _options.RegisterTimeoutMs,
                        _authKey != null ? " (AuthSecret is set: the gateway must send a challenge, i.e. have the same ZoneAuthSecret)" : "");
                    session.Disconnect(CloseReason.IdleTimeout);
                }));
        }

        // 인증을 쓰면 Gateway 의 챌린지에 응답한 뒤(HandleChallenge)에 등록 요청을 보낸다.
        if (_authKey == null)
            SendRegisterReq(session);
    }

    /// <summary>
    /// 연결이 끊기거나 연결 시도가 실패하면 호출된다. 현재 연결이 이 세션일 때만 연결을 비운다.
    /// 이미 새 연결이 맺어진 뒤에 늦게 도착한 이전 세션의 종료 통지는 재접속을 일으키지 않는다.
    /// </summary>
    internal void OnLinkDisconnected(ZoneLinkSession session)
    {
        if (session.SecondaryIndex >= 0)
        {
            lock (_linkLock)
            {
                SecondaryLink slot = _secondary[session.SecondaryIndex];
                if (ReferenceEquals(slot.Link, session))
                {
                    slot.Link = null;
                    if (!_stopRequested) PostGatewayReset(session, "secondary link lost");
                }
                Volatile.Write(ref session.Registered, 0);
                if (slot.Link == null && !_stopRequested) slot.Reconnect = true;
            }
            return;
        }
        bool lost = false;
        bool stopping;
        lock (_linkLock)
        {
            if (ReferenceEquals(_link, session))
            {
                Volatile.Write(ref session.Registered, 0);
                _registerPending.CancelOwner(session.SessionId);
                _link = null;
                LogManager.Warning("[ZoneServerMain] gateway link lost. zoneId={0}", _options.ZoneId);
                lost = true;
            }
            stopping = _stopRequested;
            if (lost && !stopping)
                PostGatewayReset(session, "link lost");
            if (_link == null && !stopping)
                _needReconnect = true;
        }
    }

    // Protected by _linkLock; failed reset jobs remain pending until the zone accepts and completes them.
    private readonly Dictionary<ZoneLinkSession, string> _pendingGatewayResets = new();
    private readonly HashSet<ZoneLinkSession> _postedGatewayResets = new();

    private void PostGatewayReset(ZoneLinkSession source, string reason)
    {
        lock (_linkLock)
        {
            _pendingGatewayResets[source] = reason;
            TryPostGatewayReset(source, reason);
        }
    }

    private void RetryGatewayResets()
    {
        lock (_linkLock)
        {
            if (_stopRequested) return;
            foreach (var entry in _pendingGatewayResets.ToArray())
                TryPostGatewayReset(entry.Key, entry.Value);
        }
    }

    // Caller holds _linkLock. Never wait for the zone thread here.
    private void TryPostGatewayReset(ZoneLinkSession source, string reason)
    {
        BattleZone? zone = _zone;
        if (zone == null || !_postedGatewayResets.Add(source))
            return;
        uint zoneId = _options.ZoneId;
        bool posted = zone.PostControl(z =>
        {
            bool completed = false;
            try
            {
                using var sessionsLease = ListPool<ulong>.Lease();
                List<ulong> sessions = sessionsLease.Value;
                foreach (var route in _clientRoutes)
                    if (ReferenceEquals(route.Value, source)) sessions.Add(route.Key);
                BattleZone battle = (BattleZone)z;
                int discarded = battle.RemoveOwnedRestores(source);
                if (discarded != 0) LogManager.Warning("[ZoneServerMain] discarded unadmitted owned restores. zoneId={0}, count={1}; durable ownership unchanged", zoneId, discarded);
                foreach (var key in _incomingRestores.Keys.Where(k => ReferenceEquals(k.Link, source)).ToArray()) _incomingRestores.Remove(key);
                foreach (var key in _incomingNames.Keys.Where(k => ReferenceEquals(k.Link, source)).ToArray()) _incomingNames.Remove(key);
                foreach (ulong sessionId in sessions)
                    if (battle.TryGetRouteCharacter(sessionId, out ulong charId)) _retryEndpoints[charId] = source.SecondaryIndex;
                uint removed = battle.HandleGatewaySessionReset(sessions);
                foreach (ulong sessionId in sessions)
                    if (!battle.TryGetRouteCharacter(sessionId, out _) && _clientRoutes.TryGetValue(sessionId, out var owner) && ReferenceEquals(owner, source))
                        _clientRoutes.Remove(sessionId);
                completed = !_clientRoutes.Values.Any(owner => ReferenceEquals(owner, source));
                sessions.Clear();
                foreach (var receipt in _saveReceipts)
                    if (ReferenceEquals(receipt.Value.Link, source)) sessions.Add(receipt.Key);
                foreach (ulong charId in sessions) _saveReceipts.Remove(charId);
                if (removed != 0)
                    LogManager.Warning("[ZoneServerMain] players removed after gateway link reset. zoneId={0}, count={1}, reason={2}", zoneId, removed, reason);
            }
            catch (Exception ex)
            {
                completed = false;
                LogManager.Error("[ZoneServerMain] gateway reset failed. zoneId={0}, error={1}", zoneId, ex.GetType().Name);
            }
            finally
            {
                lock (_linkLock)
                {
                    _postedGatewayResets.Remove(source);
                    if (completed) _pendingGatewayResets.Remove(source);
                }
            }
        });
        if (!posted)
        {
            _postedGatewayResets.Remove(source);
            LogManager.Warning("[ZoneServerMain] gateway reset not accepted. zoneId={0}", zoneId);
        }
    }

    // ------------------------------------------------------------------------------------------------
    // Gateway 패킷 처리
    // ------------------------------------------------------------------------------------------------

    /// <summary>Gateway에서 온 패킷 하나를 처리한다. 프로토콜 위반이면 false(연결 종료).</summary>
    internal bool OnGatewayPacket(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4 || System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(packet) != packet.Length) return false;
        if (source.SecondaryIndex >= 0) return OnSecondaryPacket(source, packet);
        if (!ReferenceEquals(_link, source)) return false;
        ZoneServerPacketType type = (ZoneServerPacketType)PacketIO.ReadType(packet);
        if (!source.IsRegistered)
        {
            if (type != (ZoneServerPacketType)ZoneAuthPacketType.Challenge && type != ZoneServerPacketType.ZoneRegisterRes) return false;
            if (type == ZoneServerPacketType.ZoneRegisterRes && _authKey != null && Volatile.Read(ref source.ChallengeAnswered) == 0) return false;
        }
        else if (type == (ZoneServerPacketType)ZoneAuthPacketType.Challenge || type == ZoneServerPacketType.ZoneRegisterRes) return false;
        switch (type)
        {
            case (ZoneServerPacketType)ZoneAuthPacketType.Challenge: return HandleChallenge(source, packet);
            case ZoneServerPacketType.ZoneRegisterRes: return HandleRegisterRes(source, packet);
            case ZoneServerPacketType.ZoneEnterReq: return HandleEnterReq(source, packet);
            case ZoneServerPacketType.ZoneLeaveReq: return HandleLeaveReq(source, packet);
            case ZoneServerPacketType.ZoneRelayToZone: return HandleRelayToZone(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.Restore: return HandleStateRestore(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedRestore: return HandleOwnedRestore(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedActivate: return HandleOwnedActivate(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedCancel: return HandleOwnedCancel(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedEnter: return HandleOwnedEnter(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.SaveAck: return HandleSaveAck(source, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedSaveAck: return HandleOwnedSaveAck(source, packet);
            case (ZoneServerPacketType)PlayerNamePacketType.CharName: return HandleCharName(source, packet);
            default:
                LogThrottle.Error("zone.unknown-packet", 5000, "[ZoneServerMain] unknown packet type from gateway: {0}", PacketIO.ReadType(packet));
                return false;
        }
    }

    /// <summary>Gateway의 인증 챌린지에 응답하고 등록 요청을 보낸다. 인증 비밀이 없거나 연결당 두 번째 챌린지면 프로토콜 위반으로 본다.</summary>
    // Secondary links are integrated with the running zone lifecycle, but never admit players.
    private bool OnSecondaryPacket(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        SecondaryLink slot = _secondary[source.SecondaryIndex];
        if (!ReferenceEquals(slot.Link, source)) return false;
        var type = (ZoneServerPacketType)PacketIO.ReadType(packet);
        if (!source.IsRegistered)
        {
            if (type == (ZoneServerPacketType)ZoneAuthPacketType.Challenge) return HandleChallenge(source, packet);
            if (type != ZoneServerPacketType.ZoneRegisterRes || Volatile.Read(ref source.ChallengeAnswered) == 0 || !ZoneRegisterRes.TryRead(packet, out ZoneRegisterRes res) || res.Success == 0) return false;
            lock (_linkLock)
            {
                if (_stopRequested || !ReferenceEquals(slot.Link, source)) return false;
                slot.Backoff.Reset();
                slot.NextHeartbeat = 0;
                Volatile.Write(ref source.HeartbeatIntervalMs, (int)Math.Min(Math.Max(res.HeartbeatIntervalMs, 200u), 30000u));
                Volatile.Write(ref source.Registered, 1);
            }
            LogManager.Info("[ZoneServerMain] staging secondary registered. index={0}", source.SecondaryIndex);
            return true;
        }
        if (_stagingGameplay)
        {
            switch (type)
            {
                case ZoneServerPacketType.ZoneEnterReq: return HandleEnterReq(source, packet);
                case ZoneServerPacketType.ZoneLeaveReq: return HandleLeaveReq(source, packet);
                case ZoneServerPacketType.ZoneRelayToZone: return HandleRelayToZone(source, packet);
                case (ZoneServerPacketType)PlayerStatePacketType.Restore: return HandleStateRestore(source, packet);
                case (ZoneServerPacketType)PlayerStatePacketType.SaveAck: return HandleSaveAck(source, packet);
                case (ZoneServerPacketType)PlayerNamePacketType.CharName: return HandleCharName(source, packet);
                default: return false;
            }
        }
        // Fail closed unless explicitly enabled for staging.
        if (type == ZoneServerPacketType.ZoneEnterReq && ZoneEnterReq.TryRead(packet, out ZoneEnterReq req))
            return source.SendPacket(new ZoneEnterRes { ClientSessionId = req.ClientSessionId, CharId = req.CharId, Success = 0, Reason = (byte)ZoneEnterResult.ZoneError });
        return false;
    }

    // Link thread only after startup. Publish a new array; never reuse an index
    // because outstanding final saves and late callbacks retain that index.
    private void AddSecondary(IPEndPoint endpoint)
    {
        SecondaryLink[] previous = _secondary;
        if (previous.Length >= 7 || endpoint.Equals(_primaryEndpoint)) return;
        foreach (SecondaryLink existing in previous)
        {
            if (existing.Endpoint.Equals(endpoint)) return;
        }
        int index = previous.Length;
        var slot = new SecondaryLink { Endpoint = endpoint };
        slot.Client = new ClientService(endpoint, () => new ZoneLinkSession(this, index), new NetServiceOptions { MaxSessionCount = 1, NoDelay = true, KeepAlive = true });
        var next = new SecondaryLink[index + 1];
        Array.Copy(previous, next, index);
        next[index] = slot;
        _secondary = next;
        LogManager.Info("[ZoneServerMain] discovered secondary endpoint={0}", endpoint);
    }

    private void TickDiscovery(long now)
    {
        if (!_discoveryEnabled) return;
        if (_discoveryTask != null)
        {
            if (!_discoveryTask.IsCompleted) return;
            try
            {
                foreach (IPEndPoint endpoint in _discoveryTask.GetAwaiter().GetResult()) AddSecondary(endpoint);
            }
            catch (Exception ex)
            {
                LogManager.Warning("[ZoneServerMain] discovery refresh failed: {0}", ex.GetType().Name);
            }
            finally
            {
                _discoveryTask = null;
                _nextDiscovery = now + 5000;
            }
        }
        if (now >= _nextDiscovery) _discoveryTask = Task.Run(GatewayDiscovery.Load);
    }

    private void TickSecondary(long now)
    {
        foreach (SecondaryLink slot in _secondary)
        {
            bool connect = false;
            ZoneLinkSession? timeout = null;
            ZoneLinkSession? heartbeat = null;
            lock (_linkLock)
            {
                if (_stopRequested) return;
                ZoneLinkSession? link = slot.Link;
                if (slot.Reconnect && now >= slot.NextConnect)
                {
                    slot.Reconnect = false;
                    slot.NextConnect = now + (int)slot.Backoff.OnFail(now);
                    connect = true;
                }
                else if (link != null && !link.IsRegistered && now >= slot.Deadline) timeout = link;
                else if (link != null && link.IsRegistered && now >= slot.NextHeartbeat)
                {
                    slot.NextHeartbeat = now + Volatile.Read(ref link.HeartbeatIntervalMs);
                    heartbeat = link;
                }
            }
            if (connect && slot.Client?.ConnectOneMoreSession() != true)
            {
                lock (_linkLock) { if (!_stopRequested && slot.Link == null) slot.Reconnect = true; }
            }
            timeout?.Disconnect(CloseReason.IdleTimeout);
            if (heartbeat != null && ReferenceEquals(slot.Link, heartbeat) && !heartbeat.SendPacket(new ZoneHeartbeat { ZoneId = _options.ZoneId, UserCount = _zone?.PlayerCount ?? 0 }))
                heartbeat.Disconnect(CloseReason.ProtocolError);
        }
    }

    private bool HandleChallenge(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        byte[]? key = _authKey;
        if (key == null)
        {
            LogManager.Error("[ZoneServerMain] gateway requires authentication but AuthSecret is not set. zoneId={0}", _options.ZoneId);
            return false;
        }
        if (!ZoneAuth.TryReadChallenge(packet, out ReadOnlySpan<byte> challenge) || Interlocked.Exchange(ref source.ChallengeAnswered, 1) != 0)
            return false;

        if (!source.Send(ZoneAuth.BuildAuth(ZoneAuth.ComputeMac(key, challenge)))) return false;
        SendRegisterReq(source);
        return true;
    }

    /// <summary>등록 응답. 성공하면 하트비트를 시작하고, 거부되면 프로세스 종료를 요청한다.</summary>
    private bool HandleRegisterRes(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZoneRegisterRes.TryRead(packet, out ZoneRegisterRes res))
            return false;

        lock (_linkLock)
        {
            if (!ReferenceEquals(_link, source) || _stopRequested) return false;
            // 거부든 성공이든 응답이 왔으므로 대기를 끝낸다.
            _registerPending.Cancel(Volatile.Read(ref source.RegisterRequestId));

            if (res.Success == 0)
            {
                // 같은 존 ID 의 이전 연결이 아직 살아 있는 것으로 보이는 경우(이전 인스턴스가 연결을 닫지 못하고 사라졌고 Gateway 의 하트비트
                // 만료 전에 다시 뜬 경우)는 잠시 재시도한다. 살아 있는 인스턴스와 설정이 겹친 것이라면 제한 시간 뒤에 종료된다.
                if (res.Reason == (byte)ZoneRegisterResult.DuplicateZone && _options.DuplicateRetryMs != 0)
                {
                    long now = TimeUtil.MonotonicNowMillis();
                    if (_duplicateSinceMs == 0)
                        _duplicateSinceMs = now;

                    if (now - _duplicateSinceMs < _options.DuplicateRetryMs)
                    {
                        LogManager.Warning("[ZoneServerMain] zone id is still held by another link, retrying. zoneId={0}", _options.ZoneId);
                        // Return false so the receiving session closes outside the lock.
                        return false;
                    }
                }

                LogManager.Error("[ZoneServerMain] zone registration rejected. zoneId={0}, reason={1}", _options.ZoneId, res.Reason);
                Volatile.Write(ref _registerRejected, 1);
                return true;
            }

            _duplicateSinceMs = 0;

            int intervalMs = (int)Math.Min(Math.Max(res.HeartbeatIntervalMs, 200u), 30000u);
            Volatile.Write(ref source.HeartbeatIntervalMs, intervalMs);
            _reconnectBackoff.Reset();
            Volatile.Write(ref source.Registered, 1);
            LogManager.Info("[ZoneServerMain] zone registered. zoneId={0}, heartbeatIntervalMs={1}", _options.ZoneId, intervalMs);
            _zone?.Post(z => { if (IsCurrentRegisteredLink(source)) ((BattleZone)z).FlushOrphanStates(); });       // 끊긴 동안 보류한 저장을 보낸다
            return true;
        }
    }

    /// <summary>입장 요청을 존 입력 큐로 넘긴다. 큐가 가득 차 넘기지 못하면 즉시 실패 응답을 보낸다.</summary>
    private bool IsCurrentRegisteredLink(ZoneLinkSession source) => source.IsRegistered && (source.SecondaryIndex < 0 ? ReferenceEquals(_link, source) : _stagingGameplay && ReferenceEquals(_secondary[source.SecondaryIndex].Link, source));

    private bool HandleEnterReq(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZoneEnterReq.TryRead(packet, out ZoneEnterReq req))
            return false;

        ulong sessionId = req.ClientSessionId;
        ulong charId = req.CharId;
        uint heroId = req.HeroId;
        BattleZone? zone = _zone;
        bool posted = zone != null && zone.PostControl(z =>
        {
            if (!IsCurrentRegisteredLink(source)) return;
            BattleZone battle = (BattleZone)z;
            if (_clientRoutes.TryGetValue(sessionId, out ZoneLinkSession? existing) && !ReferenceEquals(existing, source))
            {
                source.SendPacket(new ZoneEnterRes { ClientSessionId = sessionId, CharId = charId, Success = 0, Reason = (byte)ZoneEnterResult.ZoneError });
                return;
            }
            _clientRoutes[sessionId] = source;
            try
            {
                if (_stagingGameplay)
                {
                    var key = (source, charId);
                    long now = Environment.TickCount64;
                    if (!battle.CanAcceptStagedEntry(charId, sessionId))
                    {
                        _incomingRestores.Remove(key);
                        _incomingNames.Remove(key);
                        source.SendPacket(new ZoneEnterRes { ClientSessionId = sessionId, CharId = charId, Success = 0, Reason = (byte)ZoneEnterResult.ZoneError });
                        return;
                    }
                    if (_incomingRestores.Remove(key, out var restore) && restore.Expires > now) battle.HandleRestore(restore.State);
                    if (_incomingNames.Remove(key, out var name) && name.Expires > now) battle.HandleCharName(charId, name.Name);
                }
                battle.HandleEnter(sessionId, charId, heroId);
            }
            finally
            {
                if (!battle.HasClientRoute(sessionId, charId) && existing == null)
                    _clientRoutes.Remove(sessionId);
            }
        });
        if (!posted)
        {
            ZoneEnterRes res = new ZoneEnterRes { ClientSessionId = sessionId, CharId = charId, Success = 0, Reason = (byte)ZoneEnterResult.ZoneError };
            source.SendPacket(res);
        }
        return true;
    }

    /// <summary>Gateway가 돌려준 보관 상태(체력/MP/가방/도착 지점)를 존 입력 큐로 넘긴다. 바로 뒤의 입장 요청에 쓰인다.</summary>
    private bool HandleOwnedSaveAck(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (_authKey == null || !source.IsRegistered || Volatile.Read(ref source.ChallengeAnswered) == 0) return false;
        if (!ZoneOwnedSaveAck.TryRead(packet, out ZoneOwnedSaveAck ack) ) return false;
        BattleZone? zone = _zone;
        return zone != null && zone.Post(z =>
        {
            if (!IsCurrentRegisteredLink(source)) return;
            if (ack.Release)
            {
                if (!_ownedFinalLinks.TryGetValue(ack.CharId, out ZoneLinkSession? owner) || !ReferenceEquals(owner, source)) return;
                if (((BattleZone)z).HandleOwnedFinalAck(ack)) _ownedFinalLinks.Remove(ack.CharId);
                return;
            }
            ((BattleZone)z).HandleOwnedSaveAck(ack, sessionId => OwnsClientRoute(source, sessionId));
        });
    }

    private bool HandleSaveAck(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZoneStateSaveAck.TryRead(packet, out ZoneStateSaveAck ack)) return false;
        BattleZone? zone = _zone;
        if (zone != null) zone.Post(z =>
        {
            if (!IsCurrentRegisteredLink(source) || !_saveReceipts.TryGetValue(ack.CharId, out var receipt)) return;
            if (!ReferenceEquals(receipt.Link, source) || receipt.Epoch != ack.OwnershipEpoch || receipt.Revision != ack.SaveRevision) return;
            _saveReceipts.Remove(ack.CharId);
            _retryEndpoints.Remove(ack.CharId);
            ((BattleZone)z).HandleSaveAck(ack);
        });
        return true;
    }

    private bool HandleOwnedRestore(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (_authKey == null || !source.IsRegistered || Volatile.Read(ref source.ChallengeAnswered) == 0 || !ReferenceEquals(_link, source)) return false;
        if (!ZoneOwnedRestore.TryRead(packet, out ZoneOwnedRestore request)) return false;
        BattleZone? zone = _zone;
        return zone != null && zone.Post(z =>
        {
            if (!IsCurrentRegisteredLink(source)) return;
            if (!((BattleZone)z).TryStageOwnedRestore(request, out ZoneOwnedRestoreAck ack, source))
            {
                LogThrottle.Warning("zoneserver.owned-restore-rejected", 1000, "[ZoneServerMain] owned restore rejected. charId={0}", request.State.CharId);
                return;
            }
            // Reply only to the connection that supplied the request, never a replacement link.
            source.SendPacket(ack);
        });
    }

    private bool HandleOwnedCancel(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (_authKey == null || !source.IsRegistered || Volatile.Read(ref source.ChallengeAnswered) == 0 || !ReferenceEquals(_link, source)) return false;
        if (!ZoneOwnedCancel.TryRead(packet, out var request)) return false;
        return _zone != null && _zone.PostControl(z =>
        {
            if (!IsCurrentRegisteredLink(source) || !((BattleZone)z).TryCancelOwnedRestore(request, source)) return;
            source.SendPacket(new ZoneOwnedCancelAck { CharId = request.CharId, OwnershipEpoch = request.OwnershipEpoch, TransferId = request.TransferId, ClientSessionId = request.ClientSessionId });
        });
    }

    private bool HandleOwnedEnter(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (_authKey == null || !source.IsRegistered || Volatile.Read(ref source.ChallengeAnswered) == 0 || !ReferenceEquals(_link, source)) return false;
        if (!ZoneOwnedEnter.TryRead(packet, out var request)) return false;
        return _zone != null && _zone.PostControl(z =>
        {
            if (!IsCurrentRegisteredLink(source)) return;
            var battle = (BattleZone)z;
            ulong id = request.ClientSessionId;
            if (_clientRoutes.TryGetValue(id, out var existing))
            {
                if (ReferenceEquals(existing, source))
                {
                    try
                    {
                        if (battle.TryReplayOwnedEntry(request, source)) return;
                    }
                    catch (Exception ex)
                    {
                        // Replay is already committed. Never send a failure ACK or cancel ownership.
                        LogManager.Error("[ZoneServerMain] owned entry replay fenced. charId={0}, epoch={1}, error={2}", request.CharId, request.OwnershipEpoch, ex.GetType().Name);
                        source.Disconnect(CloseReason.ProtocolError);
                        return;
                    }
                }
                source.SendPacket(new ZoneOwnedEnterAck { Entry = request, Reason = (byte)ZoneEnterResult.ZoneError });
                return;
            }
            _clientRoutes.Add(id, source);
            try
            {
                battle.HandleOwnedEnter(request, source);
            }
            catch (Exception ex)
            {
                // A partial registration or failed initial snapshot is ambiguous.
                // Fence this link; do not acknowledge cancellation or release durable ownership.
                LogManager.Error("[ZoneServerMain] owned admission fenced. charId={0}, epoch={1}, error={2}", request.CharId, request.OwnershipEpoch, ex.GetType().Name);
                source.Disconnect(CloseReason.ProtocolError);
            }
            finally
            {
                if (!battle.HasClientRoute(id, request.CharId)) _clientRoutes.Remove(id);
            }
        });
    }

    private bool HandleOwnedActivate(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (_authKey == null || !source.IsRegistered || Volatile.Read(ref source.ChallengeAnswered) == 0 || !ReferenceEquals(_link, source)) return false;
        if (!ZoneOwnedActivate.TryRead(packet, out ZoneOwnedActivate request)) return false;
        BattleZone? zone = _zone;
        return zone != null && zone.Post(z =>
        {
            if (!IsCurrentRegisteredLink(source)) return;
            if (!((BattleZone)z).TryAuthorizeOwnedRestore(request, out ZoneOwnedActivateAck ack, source))
            {
                LogThrottle.Warning("zoneserver.owned-activate-rejected", 1000, "[ZoneServerMain] owned activation rejected. charId={0}", request.CharId);
                return;
            }
            source.SendPacket(ack);
        });
    }

    private bool HandleStateRestore(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZoneStateRestore.TryRead(packet, out ZoneStateRestore req) || req.State.CharId == 0)
            return false;

        PlayerState state = req.State;
        BattleZone? zone = _zone;
        if (zone == null || !zone.PostControl(z => { if (!IsCurrentRegisteredLink(source)) return; if (!_stagingGameplay) { ((BattleZone)z).HandleRestore(state); return; } long now = Environment.TickCount64; foreach (var key in _incomingRestores.Where(x => x.Value.Expires <= now).Select(x => x.Key).ToArray()) _incomingRestores.Remove(key); if (_incomingRestores.Count >= 4096) { source.Disconnect(CloseReason.ProtocolError); return; } _incomingRestores[(source, state.CharId)] = (state, now + 15000); }))
            LogThrottle.Warning("zoneserver.restore-dropped", 1000, "[ZoneServerMain] state restore dropped (zone stopped). charId={0}", state.CharId);
        return true;
    }

    /// <summary>Gateway가 보낸 입장 캐릭터 이름을 존 입력 큐로 넘긴다. 바로 뒤의 입장 요청에서 ZonePlayer 에 담긴다.</summary>
    private bool HandleCharName(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZoneCharName.TryRead(packet, out ZoneCharName req) || req.CharId == 0)
            return false;

        ulong charId = req.CharId;
        string name = req.Name;
        BattleZone? zone = _zone;
        if (zone == null || !zone.PostControl(z => { if (!IsCurrentRegisteredLink(source)) return; if (!_stagingGameplay) { ((BattleZone)z).HandleCharName(charId, name); return; } long now = Environment.TickCount64; foreach (var key in _incomingNames.Where(x => x.Value.Expires <= now).Select(x => x.Key).ToArray()) _incomingNames.Remove(key); if (_incomingNames.Count >= 4096) { source.Disconnect(CloseReason.ProtocolError); return; } _incomingNames[(source, charId)] = (name, now + 15000); }))
            LogThrottle.Warning("zoneserver.charname-dropped", 1000, "[ZoneServerMain] char name dropped (zone stopped). charId={0}", charId);
        return true;
    }

    /// <summary>퇴장 요청을 존 입력 큐로 넘긴다. 제어 작업은 큐 상한을 받지 않으므로 존이 멈춘 경우에만 실패한다(그 경우 경고).</summary>
    private bool HandleLeaveReq(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZoneLeaveReq.TryRead(packet, out ZoneLeaveReq req))
            return false;

        ulong sessionId = req.ClientSessionId;
        ulong charId = req.CharId;
        BattleZone? zone = _zone;
        bool posted = zone != null && zone.PostControl(z => { if (OwnsClientRoute(source, sessionId)) ((BattleZone)z).HandleLeave(sessionId, charId); });
        if (!posted)
            LogThrottle.Warning("zoneserver.leave-dropped", 1000, "[ZoneServerMain] leave request dropped (zone stopped). charId={0}", charId);
        return true;
    }

    /// <summary>
    /// 클라이언트 패킷 중계를 존 입력 큐로 넘긴다. 수신 버퍼는 반환 후 재사용되므로 원문을 복사해 넘기되,
    /// 패킷마다 배열/람다를 새로 만들지 않도록 작업 객체와 버퍼를 풀링한다.
    /// </summary>
    private bool HandleRelayToZone(ZoneLinkSession source, ReadOnlySpan<byte> packet)
    {
        if (!ZonePacket.TryParseRelay(packet, out ulong sessionId, out ReadOnlySpan<byte> payload))
            return false;
        if (payload.Length < PacketIO.HeaderSize)
            return false;
        // 원문 헤더의 size가 실제 페이로드 크기와 맞아야 한다.
        if (PacketIO.ReadSize(payload) != payload.Length)
            return false;

        BattleZone? zone = _zone;
        if (zone == null)
            return true;

        RelayJob job = s_relayJobs.Rent();
        job.Set(this, source, sessionId, payload);
        if (!zone.Post(job.RunFn))
            job.Release();          // 큐가 가득 찼거나 정지 중
        return true;
    }

    /// <summary>존 스레드에서 실행되는 클라이언트 패킷 전달 작업. 풀에서 재사용한다.</summary>
    private sealed class RelayJob
    {
        public readonly Action<Zone> RunFn;
        private byte[] _buf = Array.Empty<byte>();
        private int _len;
        private ulong _sessionId;
        private ZoneServerMain? _server;
        private ZoneLinkSession? _source;

        public RelayJob()
        {
            RunFn = Run;
        }

        public void Set(ZoneServerMain server, ZoneLinkSession source, ulong sessionId, ReadOnlySpan<byte> payload)
        {
            _server = server;
            _source = source;
            _sessionId = sessionId;
            _len = payload.Length;
            _buf = System.Buffers.ArrayPool<byte>.Shared.Rent(payload.Length);
            payload.CopyTo(_buf);
        }

        private void Run(Zone zone)
        {
            try
            {
                if (_source == null || _server == null || !_server.OwnsClientRoute(_source, _sessionId)) return;
                ((BattleZone)zone).HandleClientPacket(_sessionId, new ReadOnlySpan<byte>(_buf, 0, _len));
            }
            finally
            {
                Release();
            }
        }

        public void Release()
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(_buf);
            _buf = Array.Empty<byte>();
            _source = null;
            _server = null;
            _sessionId = 0;
            _len = 0;
            s_relayJobs.Return(this);
        }
    }

    // ------------------------------------------------------------------------------------------------
    // 송신 (IZoneLink)
    // ------------------------------------------------------------------------------------------------

    public void SendToGateway(ReadOnlySpan<byte> packet)
    {
        _link?.Send(packet);
    }

    public bool TrySendToGateway(ReadOnlySpan<byte> packet)
    {
        ZoneLinkSession? link = _link;
        return link != null && link.Send(packet);
    }

    private void SendPacketToGateway<T>(in T packet) where T : struct, IPacket => _link?.SendPacket(packet);

    private bool OwnsClientRoute(ZoneLinkSession source, ulong sessionId) => IsCurrentRegisteredLink(source) && _clientRoutes.TryGetValue(sessionId, out ZoneLinkSession? owner) && ReferenceEquals(owner, source);

    public void ReleaseClientRoute(ulong clientSessionId) => _clientRoutes.Remove(clientSessionId);

    public bool TrySendClientState(ulong clientSessionId, ReadOnlySpan<byte> packet)
    {
        return _clientRoutes.TryGetValue(clientSessionId, out ZoneLinkSession? owner) && IsCurrentRegisteredLink(owner) && owner.Send(packet);
    }

    // Retain the exact original connection, never replay to a replacement owner.
    private readonly Dictionary<ulong, ZoneLinkSession> _ownedFinalLinks = new();

    public bool TrySendOwnedFinal(ulong sessionId, in ZoneOwnedSave save)
    {
        if (!_clientRoutes.TryGetValue(sessionId, out ZoneLinkSession? owner)) return false;
        _ownedFinalLinks.Add(save.State.CharId, owner);
        return TryRetryOwnedFinal(save);
    }

    public bool TryRetryOwnedFinal(in ZoneOwnedSave save)
    {
        if (!_ownedFinalLinks.TryGetValue(save.State.CharId, out ZoneLinkSession? owner) || !IsCurrentRegisteredLink(owner)) return false;
        Span<byte> packet = stackalloc byte[ZoneOwnedSave.PacketSize];
        save.Write(packet);
        return owner.Send(packet);
    }

    public bool TrySendState(ulong clientSessionId, in ZoneStateSave save)
    {
        if (!_clientRoutes.TryGetValue(clientSessionId, out ZoneLinkSession? owner)) return false;
        if (!save.State.Interim) _retryEndpoints[save.State.CharId] = owner.SecondaryIndex;
        bool sent = SendTrackedState(owner, save, true);
        if (sent && save.State.OwnershipEpoch == 0) _retryEndpoints.Remove(save.State.CharId);
        return sent;
    }

    public bool TryRetryState(in ZoneStateSave save)
    {
        if (!_retryEndpoints.TryGetValue(save.State.CharId, out int endpoint)) return false;
        ZoneLinkSession? owner = endpoint < 0 ? _link : _secondary[endpoint].Link;
        bool sent = owner != null && SendTrackedState(owner, save, !save.State.Interim);
        if (sent && (save.State.Interim || save.State.OwnershipEpoch == 0)) _retryEndpoints.Remove(save.State.CharId);
        return sent;
    }

    private bool SendTrackedState(ZoneLinkSession owner, in ZoneStateSave save, bool trackReceipt)
    {
        if (!IsCurrentRegisteredLink(owner)) return false;
        Span<byte> packet = stackalloc byte[ZoneStateSave.PacketSize];
        save.Write(packet);
        if (!owner.Send(packet)) return false;
        if (trackReceipt && save.State.OwnershipEpoch != 0)
            _saveReceipts[save.State.CharId] = (owner, save.State.OwnershipEpoch, save.State.SaveRevision);
        return true;
    }

    public void SendClientControl(ulong clientSessionId, ReadOnlySpan<byte> packet)
    {
        if (_clientRoutes.TryGetValue(clientSessionId, out ZoneLinkSession? owner) && IsCurrentRegisteredLink(owner))
            owner.Send(packet);
    }

    // Zone-thread only. Do not redirect an already committed snapshot to a replacement link.
    internal bool TrySendOwnedSnapshotPacket(ZoneLinkSession source, ulong clientSessionId, ReadOnlySpan<byte> packet)
    {
        if (!OwnsClientRoute(source, clientSessionId)) return false;
        byte[] buffer = ZonePacket.ThreadBuffer;
        int total = ZonePacket.BuildRelay(ZoneServerPacketType.ZoneRelayToClient, clientSessionId, packet, buffer);
        return total > 0 && OwnsClientRoute(source, clientSessionId) && source.Send(buffer.AsSpan(0, total));
    }

    public void SendToClient(ulong clientSessionId, ReadOnlySpan<byte> packet)
    {
        if (!_clientRoutes.TryGetValue(clientSessionId, out ZoneLinkSession? owner) || !IsCurrentRegisteredLink(owner)) return;
        byte[] buffer = ZonePacket.ThreadBuffer;
        int total = ZonePacket.BuildRelay(ZoneServerPacketType.ZoneRelayToClient, clientSessionId, packet, buffer);
        if (total > 0)
            owner.Send(buffer.AsSpan(0, total));
    }

    public void SendToClients(ReadOnlySpan<ulong> clientSessionIds, ReadOnlySpan<byte> packet)
    {
        if (clientSessionIds.Length == 1)
        {
            SendToClient(clientSessionIds[0], packet);
            return;
        }
        int perPacket = ZonePacket.MaxMulticastRecipients(packet.Length, ProtocolConst.MaxServerPacketBytes);
        if (perPacket <= 0) return;
        // Group by exact connection, not by a numeric session namespace.
        // All route access is confined to the zone thread.
        using var ownersLease = ListPool<ZoneLinkSession>.Lease();
        List<ZoneLinkSession> owners = ownersLease.Value;
        foreach (ulong id in clientSessionIds)
        {
            if (!_clientRoutes.TryGetValue(id, out ZoneLinkSession? owner) || !IsCurrentRegisteredLink(owner)) continue;
            bool found = false;
            foreach (ZoneLinkSession existing in owners)
            {
                if (ReferenceEquals(existing, owner))
                {
                    found = true;
                    break;
                }
            }
            if (!found) owners.Add(owner);
        }
        using var lease = ListPool<ulong>.Lease();
        List<ulong> recipients = lease.Value;
        foreach (ZoneLinkSession owner in owners)
        {
            recipients.Clear();
            if (!IsCurrentRegisteredLink(owner)) continue;
            foreach (ulong id in clientSessionIds)
            {
                if (OwnsClientRoute(owner, id)) recipients.Add(id);
            }
            SendMulticastGroup(owner, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(recipients), packet, perPacket);
        }
    }

    private void SendMulticastGroup(ZoneLinkSession owner, ReadOnlySpan<ulong> ids, ReadOnlySpan<byte> packet, int perPacket)
    {
        byte[] buffer = ZonePacket.ThreadBuffer;
        for (int offset = 0; offset < ids.Length;)
        {
            if (!IsCurrentRegisteredLink(owner)) return;
            int n = Math.Min(ids.Length - offset, perPacket);
            int total = ZonePacket.BuildMulticastRelay(ids.Slice(offset, n), packet, buffer);
            if (total <= 0 || !owner.Send(buffer.AsSpan(0, total))) return;
            offset += n;
        }
    }

    private void SendRegisterReq(ZoneLinkSession source)
    {
        ZoneRegisterReq req = new ZoneRegisterReq
        {
            ProtocolVersion = ProtocolConst.ZoneProtocolVersion,
            ZoneId = _options.ZoneId,
            Kind = (byte)_options.Kind,
            Capacity = _options.Capacity,
            ServerName = _options.ServerName,
        };
        source.SendPacket(req);
    }

    private MetricsSnapshot? _prevMetrics;      // 직전 메트릭 로그 시점의 값 (링크 스레드 전용)
    private ulong[]? _prevBuckets;
    private ulong _prevTicks;
    private long _prevMetricsAtMs;

    /// <summary>
    /// 구간 메트릭 한 줄을 로그로 남긴다 (MetricsIntervalMs마다, 링크 스레드). 틱 처리 시간 평균/최대/분포, 틱 이월(overrun),
    /// 송수신 속도, 멀티캐스트 팬아웃, 버린 요청/추방 수, 지면 아이템 수를 보여 준다. 첫 호출은 시작 후 누적 구간이다.
    /// </summary>
    private void LogMetrics(long nowMs)
    {
        BattleZone? zone = _zone;
        if (zone == null)
            return;

        ZoneStats stats = zone.GetStats();
        MetricsSnapshot cur = zone.Metrics.Snapshot();
        double seconds = _prevMetricsAtMs == 0 ? 0.0 : (nowMs - _prevMetricsAtMs) / 1000.0;

        ulong[] buckets = stats.TickBuckets ?? new ulong[Game.ZoneCore.Zone.TickBucketCount];
        ulong[] delta = new ulong[buckets.Length];
        for (int i = 0; i < delta.Length; ++i)
            delta[i] = buckets[i] - (_prevBuckets != null ? _prevBuckets[i] : 0);

        ulong ticks = stats.TickCount - _prevTicks;
        ulong avgUs = ticks == 0 ? 0 : (stats.TotalTickUs - _prevTotalTickUs) / ticks;

        LogManager.Info("[Metrics] zoneId={0} users={1} monsters={2} ground={3} | tick avg={4}us maxEver={5}us overrun={6} ({7}) | {8}",
            _options.ZoneId, zone.PlayerCount, zone.MonsterCount, zone.Drops.GroundCount, avgUs, stats.MaxTickUs, stats.OverrunTicks,
            ZoneMetrics.FormatTickBuckets(delta), ZoneMetrics.Format(cur, _prevMetrics, seconds));

        _prevMetrics = cur;
        _prevBuckets = buckets;
        _prevTicks = stats.TickCount;
        _prevTotalTickUs = stats.TotalTickUs;
        _prevMetricsAtMs = nowMs;
    }

    private ulong _prevTotalTickUs;

    private void SendHeartbeat(ZoneLinkSession source)
    {
        BattleZone? zone = _zone;
        if (zone == null)
            return;

        ZoneStats stats = zone.GetStats();
        if (stats.RejectedJobs != _lastRejectedJobs || stats.FailedJobs != _lastFailedJobs)
        {
            LogManager.Warning("[ZoneServerMain] zone jobs dropped. zoneId={0}, rejected={1} (+{2}), failed={3} (+{4})",
                _options.ZoneId, stats.RejectedJobs, stats.RejectedJobs - _lastRejectedJobs, stats.FailedJobs, stats.FailedJobs - _lastFailedJobs);
            _lastRejectedJobs = stats.RejectedJobs;
            _lastFailedJobs = stats.FailedJobs;
        }
        ZoneHeartbeat hb = new ZoneHeartbeat
        {
            ZoneId = _options.ZoneId,
            UserCount = zone.PlayerCount,
            LastTickUs = (uint)Math.Min(stats.LastTickUs, (ulong)uint.MaxValue),
            // 시작 후 누적 최대가 아니라 직전 하트비트 이후 구간의 최대값을 보고한다.
            MaxTickUs = (uint)Math.Min(zone.ConsumeMaxTickUs(), (ulong)uint.MaxValue),
        };
        if (IsCurrentRegisteredLink(source)) source.SendPacket(hb);
    }

    // ------------------------------------------------------------------------------------------------
    // 링크 스레드
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 짧은 틱마다 (1) 연결이 없으면 지수 백오프로 재접속하고, (2) 등록이 끝났으면 주기적으로 하트비트를 보낸다.
    /// ConnectOneMoreSession()/SendHeartbeat()는 락을 잡거나 연결 실패 통지로 OnLinkDisconnected()를 부를 수 있으므로 락을 푼 상태에서 호출한다.
    /// </summary>
    private void LinkLoop()
    {
        long nextReconnect = TimeUtil.MonotonicNowMillis();
        long nextHeartbeat = TimeUtil.MonotonicNowMillis();
        long nextMetrics = TimeUtil.MonotonicNowMillis() + _options.MetricsIntervalMs;

        while (true)
        {
            bool reconnect = false;
            int backoffMs = 0;
            long now;

            lock (_linkLock)
            {
                if (_stopRequested)
                    return;
                Monitor.Wait(_linkLock, LinkTickMs);
                if (_stopRequested)
                    return;

                now = TimeUtil.MonotonicNowMillis();
                if (_needReconnect && now >= nextReconnect)
                {
                    _needReconnect = false;
                    backoffMs = (int)_reconnectBackoff.OnFail(now);
                    reconnect = true;
                }
            }

            RetryGatewayResets();
            _registerPending.Advance();
            TickSecondary(now);
            TickDiscovery(now);

            if (reconnect)
            {
                ClientService? client = _client;
                bool posted = client != null && client.ConnectOneMoreSession();
                lock (_linkLock)
                {
                    // 세션 게시 자체가 실패한 경우에만 여기서 다시 예약한다.
                    // 게시는 됐지만 연결이 실패한 경우는 OnLinkDisconnected()가 예약한다.
                    if (!posted && !_stopRequested)
                        _needReconnect = true;
                }
                nextReconnect = TimeUtil.MonotonicNowMillis() + backoffMs;
            }

            if (_options.MetricsIntervalMs != 0 && now >= nextMetrics)
            {
                nextMetrics = now + _options.MetricsIntervalMs;
                LogMetrics(now);
            }

            ZoneLinkSession? heartbeatLink = _link;
            if (heartbeatLink != null && heartbeatLink.IsRegistered && now >= nextHeartbeat)
            {
                nextHeartbeat = now + Volatile.Read(ref heartbeatLink.HeartbeatIntervalMs);
                SendHeartbeat(heartbeatLink);
            }
        }
    }
}
