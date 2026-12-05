// GatewayServerMain.cs : 게이트웨이 서버 파사드. 클라이언트 접속과 존 서버 접속을 각각 받아 중계/라우팅한다.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Core.Net;
using Core.Util;
using Game.Generated;
using Game.Persistence;
using Game.ZoneCommon;

namespace Game.GatewayServer;

/// <summary>
/// 역할:
///  1. 클라이언트용/존 서버용 두 개의 서버 서비스 구동
///  2. 계정 인증(RequireAccountAuth)과 캐릭터 로그인, 존 입장/퇴장 처리와 존 정원 관리(ZoneRouter의 슬롯)
///  3. 클라이언트 패킷(2000 이상)을 현재 존 서버로 중계, 존 서버가 보낸 패킷을 클라이언트로 중계
///  4. 존 서버 등록/하트비트 처리, 하트비트 타임아웃 감시, 존 서버 연결 종료 시 해당 존의 클라이언트 정리
/// 종료 순서: 감시 스레드 → 클라이언트 서비스(클라이언트 퇴장이 존 서버로 전달돼야 하므로 먼저) → 존 서버 서비스.
/// </summary>
public sealed partial class GatewayServerMain : Game.ZoneCommon.IServerHost
{
    private int _stopping;
    private int _ownedSaveCompletions;
    private readonly GatewaySessionIds _sessionIds = new GatewaySessionIds();

    internal ulong AllocateClientSessionId() => _sessionIds.Next();
    private int _disconnectingClients;
    private const int MaintenanceTickMs = 500;      // 감시 스레드 틱 간격

    [ThreadStatic] private static List<GatewayClientSession>? t_recipients;

    private readonly ZoneRouter _router = new ZoneRouter();
    private readonly ConcurrentDictionary<ulong, GatewayClientSession> _clients = new ConcurrentDictionary<ulong, GatewayClientSession>();      // 클라이언트 세션 ID -> 세션
    private readonly ConcurrentDictionary<ulong, ulong> _chars = new ConcurrentDictionary<ulong, ulong>();    // 로그인 중인 캐릭터 ID -> 클라이언트 세션 ID (중복 로그인 차단)
    private readonly ConcurrentDictionary<ulong, ParkedEnter> _enterAttempts = new();
    private readonly object _maintenanceLock = new object();

    // 존 이동/재접속 상태 유지. 존 서버가 플레이어가 떠날 때 보내는 상태(ZoneStateSave)를 잠시 보관했다가 같은 캐릭터의 다음 입장 직전에 돌려준다.
    private const long StateTtlMs = 120000;         // 보관 시간: 이 안에 다시 입장하면 체력/가방/관문 도착 지점이 이어진다
    private const long SaveWaitMs = 2000;           // 떠난 존의 상태가 도착하기를 기다리는 최대 시간(그 뒤엔 입장 거부)
    private readonly ConcurrentDictionary<ulong, StoredState> _states = new ConcurrentDictionary<ulong, StoredState>();
    private WriteBehindPlayerStore? _store;         // 캐릭터 상태 저장소(없으면 DB 없이 동작). 쓰기는 큐에 넣고 워커가 모아서 내려 쓴다
    private sealed record PendingAck(GatewayZoneSession Session, ulong ClientId, ulong Epoch, ulong Revision, long Expires);
    private readonly ConcurrentDictionary<ulong, PendingAck> _pendingAcks = new();
    private sealed class FinalSave
    {
        public readonly GatewayZoneSession Session;
        public readonly PlayerState State;
        public readonly Guid TransferId = Guid.NewGuid(); // local correlation only; not a wire identifier
        public int Accepted;
        public int Committed;
        public FinalSave(GatewayZoneSession session, PlayerState state) { Session = session; State = state; }
    }
    private readonly ConcurrentDictionary<ulong, FinalSave> _finalSaves = new();
    private sealed record FinalReceipt(GatewayZoneSession Session, ulong Epoch, ulong Revision, long Expires);
    private readonly ConcurrentDictionary<ulong, FinalReceipt> _finalReceipts = new();
    // Only epochs acquired locally and never exposed to a Zone may be reused.
    private readonly ConcurrentDictionary<ulong, ulong> _unexposedEpochs = new();
    private readonly object _travelLock = new object();
    private readonly Dictionary<ulong, GatewayZoneSession> _finalSources = new(); // protected by _travelLock
    private readonly Dictionary<ulong, long> _savePending = new Dictionary<ulong, long>();             // 캐릭터 ID -> 상태를 기다리는 마감 시각(TickCount64). _travelLock으로 보호
    private readonly Dictionary<ulong, ParkedEnter> _parkedEnters = new Dictionary<ulong, ParkedEnter>();   // 상태를 기다리느라 보류된 입장 요청. _travelLock으로 보호

    private sealed class StoredState
    {
        public readonly PlayerState State;
        public readonly long ExpireMs;
        public StoredState(PlayerState state, long expireMs) { State = state; ExpireMs = expireMs; }
    }

    private sealed class ParkedEnter
    {
        public readonly GatewayClientSession Client;
        public readonly uint ZoneId;
        public readonly uint HeroId;
        public ParkedEnter(GatewayClientSession client, uint zoneId, uint heroId) { Client = client; ZoneId = zoneId; HeroId = heroId; }
    }
    private GatewayOptions _options = new GatewayOptions();
    private byte[]? _zoneAuthKey;       // 존 서버 연결 인증 키(null이면 인증 안 함). Start()에서 정한다
    private ZoneRuleFile? _zoneRules;               // 존별 입장 최소 레벨(ZoneRule.json). 파일이 없거나 읽지 못하면 null(Gateway는 거르지 않고 존 서버가 거른다)
    private AccountService? _accounts;               // 계정 인증을 켰을 때만 있다(RequireAccountAuth)
    private ServerService? _clientService;
    private ServerService? _zoneService;
    private Thread? _maintenanceThread;
    private bool _maintenanceStop;

    public ZoneRouter Router => _router;

    /// <summary>클라이언트용 서비스의 실제 바인드 주소(포트 0으로 시작했을 때 확인용).</summary>
    public IPEndPoint? ClientEndPoint => _clientService?.LocalEndPoint;

    /// <summary>존 서버용 서비스의 실제 바인드 주소.</summary>
    public IPEndPoint? ZoneEndPoint => _zoneService?.LocalEndPoint;

    /// <summary>현재 접속 중인 클라이언트 수.</summary>
    public int ClientCount => _clients.Count;

    private WorldPresenceClient? _worldPresence;

    public void Dispose() => Stop();

    // ------------------------------------------------------------------------------------------------
    // 시작/정지
    // ------------------------------------------------------------------------------------------------

    /// <summary>존 서버용 서비스를 먼저 시작해 존 서버가 등록할 수 있게 한 뒤, 클라이언트용 서비스를 시작한다.</summary>
    public bool Start(GatewayOptions options)
    {
        if (options.ProductionMode && !ProductionSecurity.ValidateGateway(options, out string securityError))
        {
            LogManager.Error("[GatewayServerMain] production policy rejected: {0}", securityError);
            return false;
        }
        // The experimental protocol is not end-to-end recoverable yet. Reject it before opening resources.
        if (options.ExperimentalOwnershipTransfer)
        {
            LogManager.Error("[GatewayServerMain] ExperimentalOwnershipTransfer is not supported for live admission.");
            return false;
        }
        string? sessionNamespace = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "Session.Namespace");
        if (sessionNamespace == "auto")
        {
            if (!options.ProductionMode || !GatewayNamespaceAllocator.TryAllocate(options.MySqlConnectionString, out sessionNamespace))
            {
                LogManager.Error("[GatewayServerMain] automatic namespace allocation failed.");
                return false;
            }
        }
        if (!_sessionIds.Configure(sessionNamespace))
        {
            LogManager.Error("[GatewayServerMain] invalid GAME_GATEWAY_SESSION_NAMESPACE or reused server instance.");
            return false;
        }
        _options = options;
        _startedMs = Environment.TickCount64;

        // 타임아웃이 주기 이하이면 정상 존 서버도 하트비트 사이에 끊긴 것으로 보고 연결을 끊는다.
        if (options.HeartbeatTimeoutMs <= options.HeartbeatIntervalMs)
        {
            LogManager.Error("[GatewayServerMain] HeartbeatTimeoutMs must be greater than HeartbeatIntervalMs. timeout={0}, interval={1}", options.HeartbeatTimeoutMs, options.HeartbeatIntervalMs);
            return false;
        }

        if (options.ZoneAuthSecret.Length != 0 && options.ZoneAuthSecret.Length < ZoneAuth.MinSecretLength)
        {
            LogManager.Error("[GatewayServerMain] ZoneAuthSecret must be at least {0} characters.", ZoneAuth.MinSecretLength);
            return false;
        }
        _zoneAuthKey = ZoneAuth.KeyFrom(options.ZoneAuthSecret);
        _zoneRules = null;
        if (!string.IsNullOrEmpty(options.GameDataDir) && !ZoneRuleFile.TryLoad(options.GameDataDir, out _zoneRules))
            LogManager.Warning("[GatewayServerMain] reading ZoneRule.json failed: zone entry levels are enforced by the zone servers only.");
        if (_zoneAuthKey == null && !(IPAddress.TryParse(options.ZoneBindIp, out IPAddress? zb) && IPAddress.IsLoopback(zb)))
            LogManager.Warning("[GatewayServerMain] ZoneAuthSecret is empty while the zone port is bound to {0}: any host that can reach it may register as a zone server.", options.ZoneBindIp);

        if (!WorldDirectoryCheck.Validate(options.MySqlConnectionString))
        {
            LogManager.Error("[GatewayServerMain] world directory validation failed.");
            return false;
        }

        // Claim before opening persistence: journal replay can write player state.
        if (options.ProductionMode && !GatewayStartupGuard.TryClaim(options.MySqlConnectionString))
            return false;

        if (!OpenStore(options) || !OpenAccounts(options))
        {
            Stop();
            return false;
        }

        // 서버 간/클라이언트 연결 모두 작은 패킷을 자주 주고받으므로 Nagle을 끄고, 조용히 끊긴 연결을 keep-alive로 감지한다.
        if (!IPAddress.TryParse(options.ZoneBindIp, out IPAddress? zoneIp) || !IPAddress.TryParse(options.ClientBindIp, out IPAddress? clientIp))
        {
            LogManager.Error("[GatewayServerMain] invalid bind address. client={0}, zone={1}", options.ClientBindIp, options.ZoneBindIp);
            Stop();         // 연 저장소를 닫는다
            return false;
        }

        ServerService zone = new ServerService(new IPEndPoint(zoneIp, options.ZonePort), () => new GatewayZoneSession(this),
            new NetServiceOptions { MaxSessionCount = options.MaxZoneSessions, NoDelay = true, KeepAlive = true, IdleTimeoutMs = (int)Math.Min(options.HeartbeatTimeoutMs * 3L, int.MaxValue), Logger = new LogManagerNetLogger(NetLogLevel.Warning, "GwZone") });
        if (!zone.Start())
        {
            Stop();         // 연 저장소를 닫는다
            return false;
        }
        _zoneService = zone;

        ServerService client = new ServerService(new IPEndPoint(clientIp, options.ClientPort), () => new GatewayClientSession(this),
            new NetServiceOptions { MaxSessionCount = options.MaxClientSessions, NoDelay = true, KeepAlive = true, MaxSendQueueBytes = options.ClientMaxSendQueueBytes, IdleTimeoutMs = options.ClientIdleTimeoutMs, Logger = new LogManagerNetLogger(NetLogLevel.Warning, "GwClient") });
        if (!client.Start())
        {
            Stop();
            return false;
        }
        _clientService = client;

        lock (_maintenanceLock)
            _maintenanceStop = false;
        _maintenanceThread = new Thread(MaintenanceLoop) { Name = "GwMaintenance", IsBackground = true };
        _maintenanceThread.Start();
        _worldPresence = WorldPresenceClient.Start(() => ClientCount);
        return true;
    }

    /// <summary>클라이언트 서비스를 먼저 닫는다 — 각 클라이언트 세션의 OnDisconnected가 존 서버로 퇴장을 통지하므로 존 서버 연결이 아직 살아있어야 한다.</summary>
    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopping, 1) != 0) return;
        _worldPresence?.Dispose();
        _worldPresence = null;
        lock (_maintenanceLock)
        {
            _maintenanceStop = true;
            Monitor.PulseAll(_maintenanceLock);
        }
        Thread? t = _maintenanceThread;
        _maintenanceThread = null;
        if (t != null && t != Thread.CurrentThread)
            t.Join();

        ServerService? client = _clientService;
        _clientService = null;
        client?.Close();

        // Keep the zone transport and persistence alive while final snapshots arrive.
        long drainDeadline = Environment.TickCount64 + _options.ShutdownDrainTimeoutMs;
        if (_store != null && _zoneService != null)
        {
            while (true)
            {
                CheckTravel();
                int pending;
                lock (_travelLock) pending = _savePending.Count;
                if (pending == 0 && _clients.IsEmpty && _enterAttempts.IsEmpty && Volatile.Read(ref _disconnectingClients) == 0 && Volatile.Read(ref _ownedSaveCompletions) == 0) break;
                if (_store.IsFaulted || Environment.TickCount64 >= drainDeadline)
                {
                    LogManager.Error("[GatewayServerMain] shutdown final-state drain incomplete. pending={0}, clients={1}, admissions={2}", pending, _clients.Count, _enterAttempts.Count);
                    break;
                }
                Thread.Sleep(20);
            }
        }

        ServerService? zone = _zoneService;
        _zoneService = null;
        zone?.Close();

        _accountCts.Cancel();                       // 진행 중인 계정 요청(DB 읽기)을 멈춘다
        _remoteAccount?.Dispose();
        _remoteAccount = null;
        _accounts = null;
        _accountStore = null;

        // 마지막으로: 연결을 닫으면서 존이 보낸 퇴장 상태까지 DB 로 내려 쓴 뒤 저장소를 닫는다.
        WriteBehindPlayerStore? store = _store;
        _store = null;
        if (store != null)
        {
            LogManager.Info("[GatewayServerMain] player store closing. pending={0}, saved={1}, dropped={2}", store.Pending, store.Saved, store.Dropped);
            int remaining = (int)Math.Max(0, drainDeadline - Environment.TickCount64);
            if (!store.Flush(remaining))
                LogManager.Error("[GatewayServerMain] shutdown persistence drain incomplete. pending={0}, dropped={1}", store.Pending, store.Dropped);
            store.SaveCommitted -= OnSaveCommitted;
            store.Dispose();
            _pendingAcks.Clear();
            _finalSaves.Clear();
            _finalReceipts.Clear();
            _unexposedEpochs.Clear();
            lock (_travelLock) _finalSources.Clear();
        }
    }

    /// <summary>저장소를 연다. 옵션에 저장소가 있으면 그것을, 없고 연결 문자열이 있으면 MySQL 을, 둘 다 없으면 DB 없이 동작한다.</summary>
    private bool OpenStore(GatewayOptions options)
    {
        IPlayerStore? inner = options.PlayerStore;
        if (inner == null && options.MySqlConnectionString.Length != 0)
        {
#if USE_MYSQL
            try
            {
                // 같은 MySqlDb 를 마이그레이션과 저장소가 함께 쓴다(연결 풀과 서킷 브레이커를 하나로).
                Core.Data.MySqlDb gameDb = new Core.Data.MySqlDb(options.MySqlConnectionString, name: "game");
                try
                {
                    if (options.SchemaDir.Length != 0)
                    {
                        // "embedded" 이면 실행 파일에 내장된 스크립트, 아니면 그 폴더의 스크립트를 쓴다.
                        System.Collections.Generic.IReadOnlyList<Core.Data.MigrationScript> scripts = options.SchemaDir == "embedded"
                            ? Core.Data.MigrationScripts.FromAssembly(typeof(IPlayerStore).Assembly, "Game.Persistence.Schema.")
                            : Core.Data.MigrationScripts.FromDirectory(options.SchemaDir);
                        int applied = Core.Data.MigrationRunner.MigrateAsync(gameDb, scripts, CancellationToken.None).GetAwaiter().GetResult();
                        LogManager.Info("[GatewayServerMain] schema migration done. applied={0}", applied);
                    }
                    if (options.RequireAccountAuth)
                        _accountStore = new Game.Persistence.MySql.MySqlAccountStore(gameDb, false, options.ExperimentalOwnershipTransfer);      // 연결 풀은 플레이어 저장소와 나눠 쓴다(닫는 것도 그쪽)
                    inner = new Game.Persistence.MySql.MySqlPlayerStore(gameDb, true);
                }
                catch
                {
                    gameDb.Dispose();
                    throw;
                }
            }
            catch (Exception e)
            {
                LogManager.Error("[GatewayServerMain] MySQL store open failed: {0}", e.GetType().Name);
                return false;
            }
#else
            LogManager.Error("[GatewayServerMain] MySqlConnectionString is set but this build has no MySQL support (built with SkipMySql).");
            return false;
#endif
        }
        if (inner == null)
            return string.IsNullOrWhiteSpace(options.PlayerJournalPath);
        if (!string.IsNullOrWhiteSpace(options.PlayerJournalPath) && inner is InMemoryPlayerStore)
            return false;
        try
        {
            _store = new WriteBehindPlayerStore(inner, (int)options.SaveFlushIntervalMs, options.SaveBatchSize, journalPath: options.PlayerJournalPath);
            _store.SaveCommitted += OnSaveCommitted;
            return true;
        }
        catch (Exception e)
        {
            LogManager.Error("[GatewayServerMain] player store recovery failed: {0}", e.GetType().Name);
            (inner as IDisposable)?.Dispose();
            return false;
        }
    }

    // ------------------------------------------------------------------------------------------------
    // 클라이언트 세션 콜백
    // ------------------------------------------------------------------------------------------------

    /// <summary>클라이언트 연결 완료. 존 서버 응답 라우팅을 위해 세션 ID로 등록한다.</summary>
    internal void OnClientConnected(GatewayClientSession session) => _clients[session.ClientSessionId] = session;

    /// <summary>
    /// 클라이언트 연결 종료. 존에 있었다면 존 서버에 퇴장을 통지하고 슬롯을 반환한다(입장 진행 중이던 경우 포함).
    /// 그 뒤 로그인 레지스트리와 클라이언트 레지스트리에서 제거한다.
    /// </summary>
    internal void OnClientDisconnected(GatewayClientSession session)
    {
        Interlocked.Increment(ref _disconnectingClients);
        try
        {
            // 클라이언트 레지스트리에서 먼저 뺀다. 입장 처리(EnterZoneCore)는 락 안에서 레지스트리를 보고 끊긴 클라이언트의 입장을 시작하지 않으며,
            // 비동기 로그인 마무리(FinishLogin)도 이 순서 덕분에 "내가 등록한 캐릭터를 끊긴 쪽이 못 풀었다"를 스스로 알아챈다.
            ulong sessionId = session.ClientSessionId;
            _clients.TryRemove(new KeyValuePair<ulong, GatewayClientSession>(sessionId, session));
            DetachFromZone(session);
            if (session.IsLoggedIn)
            {
                lock (_travelLock)
                    if (_parkedEnters.TryGetValue(session.CharId, out ParkedEnter? pe) && ReferenceEquals(pe.Client, session))
                        _parkedEnters.Remove(session.CharId);      // 끊긴 클라이언트의 보류 입장은 바로 버린다(저장 대기 자체는 상태 수신/마감 때 풀린다)
                _chars.TryRemove(new KeyValuePair<ulong, ulong>(session.CharId, sessionId));
            }
        }
        finally
        {
            ReleaseAccountSession(session);
            Interlocked.Decrement(ref _disconnectingClients);
        }
    }

    /// <summary>클라이언트 패킷 하나를 처리한다. 2000 이상은 해석하지 않고 현재 존으로 중계하고, 그 미만은 Gateway 패킷으로 처리한다.</summary>
    /// <returns>프로토콜 위반(속도 제한 초과, 알 수 없는 패킷, 크기 부족)이면 false(연결 종료)</returns>
    internal bool OnClientPacket(GatewayClientSession client, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4 || System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(packet) != packet.Length) return false;
        if (!client.AllowPacket(_options.ClientMaxPacketsPerSec))
        {
            LogThrottle.Warning("gw.rate-exceeded", 2000, "[GatewayServerMain] client packet rate exceeded. sessionId={0}", client.ClientSessionId);
            return false;
        }

        ushort type = PacketIO.ReadType(packet);
        if (type >= ProtocolConst.ClientRelayTypeMin)
            return RelayClientPacket(client, packet);

        if (type >= AccountPacketType.RegisterReq && type <= AccountPacketType.CharCreateRes)
            return HandleAccountPacket(client, type, packet);

        if (type == ServerListPacketType.Req)
            return HandleServerList(client, packet);

        switch ((GatewayPacketType)type)
        {
            case GatewayPacketType.GwLoginReq: return HandleLogin(client, packet);
            case GatewayPacketType.GwEnterZoneReq: return HandleEnterZone(client, packet);
            case GatewayPacketType.GwLeaveZoneReq: return HandleLeaveZone(client);
            default:
                LogThrottle.Error("gw.unknown-client-packet", 5000, "[GatewayServerMain] unknown client packet type: {0}", type);
                return false;
        }
    }

    // ------------------------------------------------------------------------------------------------
    // 존 서버 세션 콜백
    // ------------------------------------------------------------------------------------------------

    /// <summary>존 서버 패킷 하나를 처리한다. 등록 전에는 등록 요청만 허용한다.</summary>
    internal bool OnZonePacket(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 4 || System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(packet) != packet.Length) return false;
        ZoneServerPacketType type = (ZoneServerPacketType)PacketIO.ReadType(packet);
        if (_zoneAuthKey != null && !session.IsAuthenticated)
            return type == (ZoneServerPacketType)ZoneAuthPacketType.Auth && HandleZoneAuth(session, packet);
        if (session.ZoneId == 0)
            return type == ZoneServerPacketType.ZoneRegisterReq && HandleZoneRegister(session, packet);

        if (!ReferenceEquals(_router.Find(session.ZoneId)?.Session, session)) return false;

        switch (type)
        {
            case ZoneServerPacketType.ZoneHeartbeat: return HandleZoneHeartbeat(session, packet);
            case ZoneServerPacketType.ZoneEnterRes: return HandleZoneEnterRes(session, packet);
            case ZoneServerPacketType.ZoneKickNotify: return HandleZoneKick(session, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.Save: return HandleStateSave(session, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedRestoreAck: return HandleOwnedRestoreAck(session, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedEnterAck: return HandleOwnedEnterAck(session, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedCancelAck: return HandleOwnedCancelAck(session, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedActivateAck: return HandleOwnedActivateAck(session, packet);
            case (ZoneServerPacketType)PlayerStatePacketType.OwnedSave: return HandleOwnedStateSave(session, packet);
            case ZoneServerPacketType.ZoneRelayToClient: return HandleRelayToClient(session, packet);
            case ZoneServerPacketType.ZoneRelayToClients: return HandleRelayToClients(session, packet);
            default:
                LogThrottle.Error("gw.unknown-zone-packet", 5000, "[GatewayServerMain] unknown zone packet type: {0}", (ushort)type);
                return false;
        }
    }

    /// <summary>
    /// 존 서버 연결이 종료되면 호출된다. 라우팅 테이블에서 제거하고, 그 존에 있던 클라이언트에 소실을 알린다.
    /// 이미 새 세션으로 교체된 노드(존 서버가 빠르게 재시작)여도 이 세션 시절에 입장한 클라이언트는 정리해야 한다.
    /// </summary>
    internal void OnZoneSessionClosed(GatewayZoneSession session)
    {
        uint zoneId = session.ZoneId;
        if (zoneId == 0)
            return;

        ZoneNode? node = session.Node;
        ulong seq = node?.Seq ?? 0;

        if (_router.Unregister(zoneId, session))
            LogManager.Warning("[GatewayServerMain] zone server lost. zoneId={0}", zoneId);
        else
            LogManager.Warning("[GatewayServerMain] replaced zone session closed. zoneId={0}", zoneId);
        CancelOwnedExchanges(session);
        _ownedBindings.RemoveSession(session);

        // 존 서버가 죽는 드문 이벤트라 전체 순회(O(N))를 허용한다.
        List<GatewayClientSession> affected = new List<GatewayClientSession>();
        foreach (KeyValuePair<ulong, GatewayClientSession> kv in _clients)
        {
            GatewayClientSession c = kv.Value;
            if (c.ZoneId == zoneId && (seq == 0 || c.ZoneSeq == seq))
                affected.Add(c);
        }

        foreach (GatewayClientSession c in affected)
        {
            lock (c.ZoneLock)
            {
                if (!ReferenceEquals(c.GetZoneSession(), session) || (seq != 0 && c.ZoneSeq != seq) || !c.ClearZoneIf(zoneId))
                    continue;
                SendZoneLost(c, zoneId);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // 클라이언트 패킷 핸들러 (false = 프로토콜 위반)
    // ------------------------------------------------------------------------------------------------

    private bool HandleLogin(GatewayClientSession client, ReadOnlySpan<byte> packet)
    {
        if (!GwLoginReq.TryRead(packet, out GwLoginReq req))
            return false;

        if (_accounts != null && !client.IsLoggedIn && req.CharId != 0)
        {
            // 계정 인증이 켜져 있으면 자기 계정의 캐릭터인지 DB 에서 확인한 뒤(비동기) 로그인을 마친다.
            if (client.AccountId == 0)
            {
                SendLoginRes(client, GatewayResult.NotLoggedIn);
                return true;
            }
            AuthenticateThenLogin(client, req.CharId);
            return true;
        }
        FinishLogin(client, req.CharId, true, 0, "모험가" + req.CharId);          // 계정 인증을 쓰지 않을 때는 캐릭터 이름이 없으니 기본 닉네임을 준다(없으면 영웅 직업 이름만 보인다)
        return true;
    }

    private static void SendLoginRes(GatewayClientSession client, GatewayResult result)
    {
        client.SendPacket(new GwLoginRes { ClientSessionId = client.ClientSessionId, Success = (byte)(result == GatewayResult.Ok ? 1 : 0), Reason = (byte)result });
    }

    /// <summary>로그인을 마친다. authenticated 가 false 면 인증 실패다. 캐릭터 중복 로그인은 여기서 막는다.</summary>
    private void FinishLogin(GatewayClientSession client, ulong charId, bool authenticated, uint heroId, string? charName = null)
    {
        GatewayResult result = GatewayResult.Ok;
        if (client.IsLoginClaimed)
        {
            result = GatewayResult.AlreadyLoggedIn;
        }
        else if (charId == 0 || !authenticated)
        {
            result = GatewayResult.InvalidCharId;
        }
        else if (!client.TryClaimLogin())
        {
            result = GatewayResult.AlreadyLoggedIn;      // 비동기 로그인 둘이 겹쳤다: 먼저 선점한 쪽만 등록한다(둘 다 등록하면 덮어쓴 쪽 캐릭터가 _chars에 남는다)
        }
        else if (!_chars.TryAdd(charId, client.ClientSessionId))
        {
            // 같은 캐릭터가 다른 세션으로 이미 접속 중이면 거부한다(존 엔티티 ID 충돌 방지).
            client.ReleaseLoginClaim();
            result = GatewayResult.AlreadyLoggedIn;
        }

        if (result == GatewayResult.Ok)
        {
            client.SetCharHero(heroId);
            client.SetCharName(charName);
            client.MarkLoggedIn(charId);
            // 연결 종료(OnClientDisconnected)는 레지스트리에서 자신을 먼저 빼고 IsLoggedIn을 본다. 그래서 여기서 이미 빠져 있으면
            // 끊긴 쪽이 이 캐릭터를 못 풀었을 수 있으니 직접 푼다(빠져 있지 않았다면 끊긴 쪽이 IsLoggedIn을 보고 푼다).
            if (!_clients.ContainsKey(client.ClientSessionId))
                _chars.TryRemove(new KeyValuePair<ulong, ulong>(charId, client.ClientSessionId));
        }
        SendLoginRes(client, result);
    }

    /// <summary>
    /// 세션이 존 슬롯을 먼저 점유(TryAssignZone)해 중복 입장을 막고, 존 정원 슬롯을 예약한 뒤 존 서버에 입장을 요청한다.
    /// 최종 결과는 존 서버의 ZoneEnterRes로 비동기 통지된다(HandleZoneEnterRes).
    /// </summary>
    private bool HandleEnterZone(GatewayClientSession client, ReadOnlySpan<byte> packet)
    {
        if (!GwEnterZoneReq.TryRead(packet, out GwEnterZoneReq req))
            return false;

        uint zoneId = ZoneIds.ToInternal(req.ZoneId);     // 와이어 0 번(시험장)은 내부 값으로 바꿔 쓴다
        uint heroId = client.CharHeroId != 0 ? client.CharHeroId : req.HeroId;       // 계정 캐릭터는 만들 때 정한 영웅으로 입장한다(요청 값은 무시). 유효성은 존 서버가 영웅 데이터로 판정한다

        if (!client.IsLoggedIn)
        {
            SendEnterZoneRes(client, GatewayResult.NotLoggedIn, zoneId, 0.0f, 0.0f);
            return true;
        }
        if (zoneId == 0)
        {
            SendEnterZoneRes(client, GatewayResult.ZoneNotFound, zoneId, 0.0f, 0.0f);
            return true;
        }
        if (Volatile.Read(ref _stopping) != 0 || _store?.IsFaulted == true)
        {
            SendEnterZoneRes(client, GatewayResult.ZoneError, zoneId, 0.0f, 0.0f);
            return true;
        }
        // 방금 떠난 존이 이 캐릭터의 상태를 아직 보내지 않았다면(존 이동/빠른 재접속) 도착할 때까지 입장을 잠시 보류한다.
        // 그래야 체력/가방/도착 지점이 새 존의 입장에 실린다. 마감(SaveWaitMs)이 지나면 입장을 거부한다.
        lock (_travelLock)
        {
            if (_savePending.TryGetValue(client.CharId, out long deadline))
            {
                if (deadline <= TimeUtil.MonotonicNowMillis() || deadline == long.MaxValue)
                {
                    SendEnterZoneRes(client, GatewayResult.ZoneError, zoneId, 0.0f, 0.0f);
                    return true;
                }
                if (_parkedEnters.ContainsKey(client.CharId))       // 이미 보류된 입장이 있으면 중복 요청은 거부(앞 요청이 응답 없이 사라지지 않게)
                {
                    SendEnterZoneRes(client, GatewayResult.AlreadyInZone, zoneId, 0.0f, 0.0f);
                    return true;
                }
                _parkedEnters[client.CharId] = new ParkedEnter(client, zoneId, heroId);
                return true;
            }
        }

        BeginEnter(new ParkedEnter(client, zoneId, heroId));
        return true;
    }

    /// <summary>입장에 쓸 수 있는 보관 상태가 있는지. 만료됐지만 아직 청소되지 않은 항목은 없는 것으로 본다(입장 때 버려지므로, 그대로 두면 DB 를 읽지 않고 빈 상태로 입장한다).</summary>
    private bool HasLiveState(ulong charId)
        => _states.TryGetValue(charId, out StoredState? held) && held.ExpireMs > TimeUtil.MonotonicNowMillis();

    /// <summary>DB 에서 읽은 상태를 보관 상태로 올린다. 그 사이 존이 더 새 상태를 보냈으면 그것을 지키고, 만료된 항목만 교체한다.</summary>
    private void PutLoadedState(ulong charId, StoredState loaded)
    {
        while (!_states.TryAdd(charId, loaded))
        {
            if (!_states.TryGetValue(charId, out StoredState? existing))
                continue;                                   // 그 사이 빠졌다: 다시 넣어 본다
            if (existing.ExpireMs > TimeUtil.MonotonicNowMillis() || _states.TryUpdate(charId, loaded, existing))
                return;
        }
    }

    private const int PlayerLoadTimeoutMs = 10_000;     // 저장소 읽기 제한 시간(ms)

    /// <summary>저장소에서 상태를 읽어 보관 상태로 올린 뒤 입장을 이어간다. 저장된 적이 없으면(새 캐릭터) 상태 없이 입장한다.
    /// 읽기에 실패하면 입장시키지 않는다: 빈 상태로 입장시키면 나중에 그 빈 상태가 저장돼 DB 의 좋은 데이터를 덮어쓴다.</summary>
    private bool IsCurrentEnterClient(GatewayClientSession client, ulong charId)
    {
        return Volatile.Read(ref _stopping) == 0 && client.IsLoggedIn && client.CharId == charId &&
            _chars.TryGetValue(charId, out ulong id) && id == client.ClientSessionId &&
            _clients.TryGetValue(id, out GatewayClientSession? alive) && ReferenceEquals(alive, client);
    }

    private void BeginEnter(ParkedEnter request)
    {
        GatewayClientSession client = request.Client;
        ulong charId = client.CharId;
        if (!IsCurrentEnterClient(client, charId)) return;
        if (!_enterAttempts.TryAdd(charId, request))
        {
            SendEnterZoneRes(client, GatewayResult.AlreadyInZone, request.ZoneId, 0.0f, 0.0f);
            return;
        }
        _ = CompleteEnterAsync(request, charId);
    }

    private async Task CompleteEnterAsync(ParkedEnter request, ulong charId)
    {
        GatewayClientSession client = request.Client;
        try
        {
            WriteBehindPlayerStore? store = _store;
            if (_options.ExperimentalOwnershipTransfer)
            {
                await CompleteDurableEnterAsync(request, charId).ConfigureAwait(false);
                return;
            }
            if (store != null && store.HasDurableOwnershipBackend)
            {
                using CancellationTokenSource guardCts = new CancellationTokenSource(PlayerLoadTimeoutMs);
                if (await store.LoadOwnershipForAdmissionAsync(charId, guardCts.Token).ConfigureAwait(false) != null)
                    throw new InvalidOperationException("Managed ownership requires the durable admission protocol; legacy admission is disabled.");
                if (!IsCurrentEnterClient(client, charId) || !ReferenceEquals(store, _store)) return;
            }
            if (store != null && !HasLiveState(charId))
            {
                using CancellationTokenSource loadCts = new CancellationTokenSource(PlayerLoadTimeoutMs);
                PlayerState? loaded = await store.LoadAsync(charId, loadCts.Token).ConfigureAwait(false);
                loadCts.Token.ThrowIfCancellationRequested();
                if (!IsCurrentEnterClient(client, charId)) return;
                if (!ReferenceEquals(store, _store) || store.IsFaulted)
                    throw new InvalidOperationException("Player store changed during admission.");
                if (loaded != null)
                    PutLoadedState(charId, new StoredState(loaded, TimeUtil.MonotonicNowMillis() + StateTtlMs));
            }
            if (IsCurrentEnterClient(client, charId))
                EnterZoneCore(client, request.ZoneId, request.HeroId);
        }
        catch (Exception e)
        {
            LogManager.Error("[GatewayServerMain] admission failed. charId={0}: {1}", charId, e.GetType().Name);
            if (IsCurrentEnterClient(client, charId))
                SendEnterZoneRes(client, GatewayResult.ZoneError, request.ZoneId, 0.0f, 0.0f);
        }
        finally
        {
            _enterAttempts.TryRemove(new KeyValuePair<ulong, ParkedEnter>(charId, request));
        }
    }

    /// <summary>입장 요청의 본 처리: 존 점유 -> 노드/슬롯 확인 -> 보관 상태가 있으면 복원 패킷 -> 존 서버에 입장 요청. 결과는 클라이언트에 비동기로 간다.</summary>
    private void EnterZoneCore(GatewayClientSession client, uint zoneId, uint heroId)
    {
        // 점유 -> 슬롯 -> 경로 기록 -> 요청 송신을 한 덩어리로 직렬화한다. 다른 스레드(연결 종료)의 DetachFromZone가 중간에 끼면
        // 슬롯을 예약하기 전에 반납하거나, 퇴장 통지가 입장 요청보다 먼저 가서 존에 유령 플레이어가 남을 수 있다.
        GatewayResult result;
        lock (client.ZoneLock)
        {
            result = TryEnterLocked(client, zoneId, heroId);
        }
        if (result != GatewayResult.Ok)
            SendEnterZoneRes(client, result, zoneId, 0.0f, 0.0f);
    }

    /// <summary>EnterZoneCore의 본체(client.ZoneLock 안). 입장 요청까지 보냈으면 Ok(최종 결과는 존 서버 응답으로 간다), 아니면 실패 사유를 돌려준다.</summary>
    private GatewayResult TryEnterLocked(GatewayClientSession client, uint zoneId, uint heroId)
    {
        // 이미 연결이 끊긴 클라이언트는 입장시키지 않는다(끊김 처리의 Detach가 먼저 지나갔다면 아무도 정리해 주지 않는다).
        if (!IsCurrentEnterClient(client, client.CharId))
            return GatewayResult.NotLoggedIn;

        if (_store?.IsFaulted == true) return GatewayResult.ZoneError;
        lock (_travelLock)
            if (_savePending.ContainsKey(client.CharId)) return GatewayResult.ZoneError;

        // 입장 레벨 제한: 보관 상태를 꺼내기(복원 패킷 송신) 전에 거른다. 거부해도 상태는 그대로 남는다.
        // 보관 상태가 없는 캐릭터(새 캐릭터)는 1레벨로 본다. 존 서버도 자기 규칙으로 한 번 더 거른다.
        ZoneRuleFile? rules = _zoneRules;
        if (rules != null)
        {
            uint minLevel = rules.MinLevelOf(ZoneIds.ToWire(zoneId));
            if (minLevel != 0)
            {
                uint level = _states.TryGetValue(client.CharId, out StoredState? held) && held.State.Level != 0 ? held.State.Level : 1u;
                if (level < minLevel)
                    return GatewayResult.LevelTooLow;
            }
        }

        StoredState? versionedRestore = null;
        if (_states.TryGetValue(client.CharId, out StoredState? candidate) && candidate.State.OwnershipEpoch != 0)
        {
            if (!_options.ExperimentalOwnershipTransfer || candidate.ExpireMs <= TimeUtil.MonotonicNowMillis() || candidate.State.SaveRevision != 0 ||
                !_unexposedEpochs.TryGetValue(client.CharId, out ulong epoch) || epoch != candidate.State.OwnershipEpoch)
                return GatewayResult.ZoneError;
            versionedRestore = candidate;
        }
        else if (_unexposedEpochs.ContainsKey(client.CharId)) return GatewayResult.ZoneError;

        if (!client.TryAssignZone(zoneId))
            return GatewayResult.AlreadyInZone;

        ZoneNode? node = _router.Find(zoneId);
        GatewayZoneSession? zoneSession = node?.Session;
        if (node == null || zoneSession == null || !zoneSession.IsConnected)
        {
            client.ClearZoneIf(zoneId);
            return GatewayResult.ZoneNotFound;
        }

        if (!ZoneRouter.TryReserveSlot(node))
        {
            client.ClearZoneIf(zoneId);
            return GatewayResult.ZoneFull;
        }

        // 입장한 노드와 존 서버 세션을 기억한다. 패킷 중계가 라우터 조회 없이 이 세션을 쓰고, 노드가 교체됐을 때 식별에도 쓴다.
        client.SetZoneRoute(node.Seq, zoneSession);

        // 보관해 둔 상태는 입장 요청보다 먼저 보낸다(같은 연결이라 존에도 이 순서로 도착한다).
        if (versionedRestore != null && !_unexposedEpochs.TryRemove(new KeyValuePair<ulong, ulong>(client.CharId, versionedRestore.State.OwnershipEpoch)))
        {
            if (client.ClearZoneIf(zoneId)) ZoneRouter.ReleaseSlot(node);
            return GatewayResult.ZoneError;
        }
        StoredState? stored = versionedRestore;
        if (stored != null || (_states.TryGetValue(client.CharId, out stored) && stored.ExpireMs > TimeUtil.MonotonicNowMillis()))
        {
            if (!zoneSession.SendPacket(new ZoneStateRestore { State = stored.State }))
            {
                if (client.ClearZoneIf(zoneId))
                    ZoneRouter.ReleaseSlot(node);
                return GatewayResult.ZoneError;
            }
        }

        if (client.CharName.Length != 0)
            zoneSession.SendPacket(new ZoneCharName { CharId = client.CharId, Name = client.CharName });       // 이름도 입장 요청보다 먼저(같은 연결이라 이 순서로 도착한다)

        ZoneEnterReq enter = new ZoneEnterReq { ClientSessionId = client.ClientSessionId, CharId = client.CharId, HeroId = heroId };
        if (!zoneSession.SendPacket(enter))
        {
            if (client.ClearZoneIf(zoneId))         // 응답 경로가 먼저 해제했다면 슬롯도 그쪽이 반납했다
                ZoneRouter.ReleaseSlot(node);
            return GatewayResult.ZoneError;
        }
        return GatewayResult.Ok;
    }

    private bool HandleLeaveZone(GatewayClientSession client)
    {
        uint zoneId = DetachFromZone(client);
        GwLeaveZoneRes res = new GwLeaveZoneRes
        {
            Success = (byte)(zoneId != 0 ? 1 : 0),
            Reason = (byte)(zoneId != 0 ? GatewayResult.Ok : GatewayResult.NotInZone),
        };
        client.SendPacket(res);
        return true;
    }

    /// <summary>
    /// 클라이언트 패킷(2000 이상)을 해석하지 않고 현재 존 서버로 중계한다. 로그인하지 않았거나 입장이 확정된 존이 없으면 조용히 버린다.
    /// 입장 때 기억해 둔 존 서버 세션을 쓰므로 패킷마다 라우터 읽기 락을 잡지 않는다.
    /// 존 서버가 교체됐다면 이전 세션은 이미 끊겨 Send가 실패하며 클라이언트는 ZoneLost 통지로 정리된다.
    /// </summary>
    private bool RelayClientPacket(GatewayClientSession client, ReadOnlySpan<byte> packet)
    {
        if (!client.IsLoggedIn || !client.IsEnterConfirmed || client.ZoneId == 0)
            return true;

        GatewayZoneSession? zoneSession = client.GetZoneSession();
        if (zoneSession == null)
            return true;

        byte[] buffer = ZonePacket.ThreadBuffer;
        int total = ZonePacket.BuildRelay(ZoneServerPacketType.ZoneRelayToZone, client.ClientSessionId, packet, buffer);
        if (total > 0)
            zoneSession.Send(buffer.AsSpan(0, total));
        return true;
    }

    // ------------------------------------------------------------------------------------------------
    // 존 서버 패킷 핸들러 (false = 프로토콜 위반)
    // ------------------------------------------------------------------------------------------------

    /// <summary>존 서버 연결 직후: 인증을 켰으면 챌린지를 보낸다.</summary>
    internal void OnZoneConnected(GatewayZoneSession session)
    {
        if (_zoneAuthKey == null)
            return;
        byte[] challenge = ZoneAuth.NewChallenge();
        session.SetChallenge(challenge);
        session.Send(ZoneAuth.BuildChallenge(challenge));
    }

    /// <summary>챌린지 응답 검증. 틀리면 false(연결 종료). 비밀을 모르는 접속은 등록은 물론 어떤 패킷도 처리되지 않는다.</summary>
    private bool HandleZoneAuth(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        byte[]? challenge = session.TakeChallenge();
        if (challenge == null || !ZoneAuth.TryReadAuth(packet, out ReadOnlySpan<byte> mac) || !ZoneAuth.Verify(_zoneAuthKey!, challenge, mac))
        {
            LogThrottle.Warning("gw.zone-auth-failed", 5000, "[GatewayServerMain] zone server authentication failed: {0}", session.RemoteEndPoint);
            return false;
        }
        session.MarkAuthenticated();
        return true;
    }

    /// <summary>등록 요청. 거부된 존 서버는 스스로 종료해야 하므로 연결은 끊지 않고 응답만 보낸다.</summary>
    private bool HandleZoneRegister(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZoneRegisterReq.TryRead(packet, out ZoneRegisterReq req))
            return false;

        ZoneRegisterResult result;
        if (req.ProtocolVersion != ProtocolConst.ZoneProtocolVersion)
        {
            result = ZoneRegisterResult.VersionMismatch;
        }
        else
        {
            uint regZone = ZoneIds.ToInternal(req.ZoneId);
            result = _router.Register(session, regZone, (ZoneKind)req.Kind, req.Capacity, req.ServerName, TimeUtil.MonotonicNowMillis(), out ZoneNode? node);
            if (result == ZoneRegisterResult.Ok)
            {
                session.BindZone(regZone, node!);
                LogManager.Info("[GatewayServerMain] zone registered. zoneId={0}, kind={1}, capacity={2}", req.ZoneId, req.Kind, req.Capacity);
            }
            else
            {
                LogManager.Warning("[GatewayServerMain] zone registration rejected. zoneId={0}, reason={1}", req.ZoneId, (byte)result);
            }
        }

        ZoneRegisterRes res = new ZoneRegisterRes
        {
            Success = (byte)(result == ZoneRegisterResult.Ok ? 1 : 0),
            Reason = (byte)result,
            HeartbeatIntervalMs = _options.HeartbeatIntervalMs,
        };
        session.SendPacket(res);
        return true;
    }

    private bool HandleZoneHeartbeat(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZoneHeartbeat.TryRead(packet, out ZoneHeartbeat hb))
            return false;
        ZoneNode? node = session.Node;
        if (node == null)
            return false;
        node.RecordHeartbeat(TimeUtil.MonotonicNowMillis(), hb.UserCount, hb.LastTickUs, hb.MaxTickUs);
        return true;
    }

    /// <summary>
    /// 존 서버의 입장 응답을 클라이언트에 전달한다. 클라이언트가 이미 떠났거나 다른 존으로 옮겨 점유 존이 다르면 응답을 무시한다
    /// (떠나는 경우의 퇴장 통지는 이미 존 서버로 전달돼 있다).
    /// </summary>
    private bool HandleOwnedEnterAck(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZoneOwnedEnterAck.TryRead(packet, out var ack)) return false;
        if (!_options.ExperimentalOwnershipTransfer || !IsOwnedExchangeLink(session)) return true;
        var entry = ack.Entry;
        var client = FindClient(entry.ClientSessionId);
        if (client == null) return true;
        lock (client.ZoneLock)
        {
            if (!IsOwnedExchangeLink(session) || !_ownedEntries.TryGetValue(entry.CharId, out var pending) || !ReferenceEquals(pending.Session, session) ||
                !ack.Matches(pending.Entry) || pending.Result.Task.IsCompleted || !IsCurrentEnterClient(client, entry.CharId) ||
                client.ZoneId != session.ZoneId || !ReferenceEquals(client.GetZoneSession(), session) ||
                session.Node == null || client.ZoneSeq != session.Node.Seq) return true;
            if (ack.Success != 0)
            {
                client.SetEnterConfirmed(true);
                pending.Result.TrySetResult(true);
                SendEnterZoneRes(client, GatewayResult.Ok, session.ZoneId, ack.SpawnX, ack.SpawnY);
            }
            else
            {
                // Keep the route until cancellation confirms that no player was exposed.
                pending.Result.TrySetResult(false);
            }
        }
        return true;
    }

    private bool HandleZoneEnterRes(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZoneEnterRes.TryRead(packet, out ZoneEnterRes res))
            return false;

        uint zoneId = session.ZoneId;
        ZoneNode? enterNode = session.Node;      // 교체된 이전 세션의 늦은 응답은 새 노드에 입장한 같은 클라이언트에게 적용하지 않는다.

        GatewayClientSession? client = FindClient(res.ClientSessionId);
        if (client == null || client.ZoneId != zoneId || client.CharId != res.CharId
            || !ReferenceEquals(client.GetZoneSession(), session)
            || (enterNode != null && client.ZoneSeq != enterNode.Seq))
            return true;

        if (_options.ExperimentalOwnershipTransfer || _ownedEntries.ContainsKey(res.CharId)) return true;

        if (res.Success != 0)
        {
            client.SetEnterConfirmed(true);
            SendEnterZoneRes(client, GatewayResult.Ok, zoneId, res.SpawnX, res.SpawnY);
            return true;
        }

        if (client.ClearZoneIf(zoneId) && enterNode != null)
            ZoneRouter.ReleaseSlot(enterNode);
        SendEnterZoneRes(client, ToGatewayResult((ZoneEnterResult)res.Reason), zoneId, 0.0f, 0.0f);
        return true;
    }

    /// <summary>존 서버의 입장 거부 사유를 클라이언트에게 줄 결과로 바꾼다. 모르는 값은 일반 존 오류로 본다.</summary>
    private static GatewayResult ToGatewayResult(ZoneEnterResult reason) => reason switch
    {
        ZoneEnterResult.DuplicateEntity => GatewayResult.AlreadyInZone,
        ZoneEnterResult.InvalidCharId => GatewayResult.InvalidCharId,
        ZoneEnterResult.InvalidHero => GatewayResult.InvalidHero,
        ZoneEnterResult.ZoneFull => GatewayResult.ZoneFull,
        ZoneEnterResult.LevelTooLow => GatewayResult.LevelTooLow,
        _ => GatewayResult.ZoneError,
    };

    /// <summary>존 서버가 플레이어를 내보냈을 때 클라이언트의 존 점유를 해제하고 알린다.</summary>
    private bool HandleZoneKick(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZoneKickNotify.TryRead(packet, out ZoneKickNotify kick))
            return false;

        uint zoneId = session.ZoneId;
        GatewayClientSession? client = FindClient(kick.ClientSessionId);
        if (client == null || !client.ClearZoneIf(zoneId))
            return true;

        ZoneNode? node = session.Node;
        if (node != null)
            ZoneRouter.ReleaseSlot(node);
        // 추방은 존이 상태(ZoneStateSave)를 바로 이어서 보낸다. 그 상태가 오기 전에 같은 캐릭터가 다시 들어오면 오래된 상태로 복원되므로 입장을 보류한다.
        if (client.IsLoggedIn)
            lock (_travelLock)
            {
                _savePending[client.CharId] = TimeUtil.MonotonicNowMillis() + SaveWaitMs;
                _finalSources[client.CharId] = session;
            }
        SendZoneLost(client, zoneId);
        return true;
    }

    /// <summary>존 서버가 보낸 클라이언트용 패킷을 해당 클라이언트로 전달한다. 그 클라이언트가 지금 이 존에 있을 때만 전달한다.</summary>
    private bool HandleRelayToClient(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZonePacket.TryParseRelay(packet, out ulong clientSessionId, out ReadOnlySpan<byte> payload))
            return false;
        if (payload.Length < PacketIO.HeaderSize || PacketIO.ReadSize(payload) != payload.Length)
            return false;

        GatewayClientSession? client = FindClient(clientSessionId);
        if (client != null && client.ZoneId == session.ZoneId)
            client.Send(payload);
        return true;
    }

    /// <summary>
    /// 존 서버가 보낸 멀티캐스트 패킷을 수신자 클라이언트들에게 전달한다.
    /// 수신자마다 "지금 이 존에 있는지" 검사하므로 존을 옮겼거나 끊긴 클라이언트는 조용히 건너뛴다.
    /// </summary>
    private bool HandleRelayToClients(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZonePacket.TryParseMulticastRelay(packet, out int count, out ReadOnlySpan<byte> idsBytes, out ReadOnlySpan<byte> payload))
            return false;
        if (count == 0 || payload.Length < PacketIO.HeaderSize || PacketIO.ReadSize(payload) != payload.Length)
            return false;

        List<GatewayClientSession> recipients = t_recipients ??= new List<GatewayClientSession>();
        recipients.Clear();
        for (int i = 0; i < count; ++i)
        {
            ulong id = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(idsBytes.Slice(i * sizeof(ulong)));
            if (_clients.TryGetValue(id, out GatewayClientSession? c))
                recipients.Add(c);
        }

        // 수신자가 여럿이면 송신 버퍼를 한 번만 만들어 공유한다(확정 후 불변이라 여러 세션에 안전하다).
        uint zoneId = session.ZoneId;
        SendBuffer? shared = null;
        foreach (GatewayClientSession c in recipients)
        {
            if (c.ZoneId != zoneId)
                continue;
            shared ??= SendBufferManager.Create(payload);
            c.Send(shared);
        }
        recipients.Clear();     // 세션 수명을 이 호출 밖으로 끌고 가지 않는다
        return true;
    }

    /// <summary>존 서버가 보낸 떠난 플레이어의 상태를 보관하고, 그 상태를 기다리던 입장이 있으면 이어서 처리한다.</summary>
    // Fail closed until durable ownership issuance binds a transfer to a specific zone session.
    // A registered zone or a matching database transfer ID alone is not an authorization.
    private bool HandleOwnedStateSave(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!_options.ExperimentalOwnershipTransfer || _zoneAuthKey == null || !session.IsAuthenticated) return false;
        if (!ReferenceEquals(_router.Find(session.ZoneId)?.Session, session)) return false;
        if (!ZoneOwnedSave.TryRead(packet, out ZoneOwnedSave save)) return false;
        if (_ownedBindings.MatchesCommittedFinal(session, save))
        {
            session.SendPacket(new ZoneOwnedSaveAck { CharId = save.State.CharId, OwnershipEpoch = save.State.OwnershipEpoch, SaveRevision = save.State.SaveRevision, TransferId = save.TransferId, Release = true });
            return true;
        }
        WriteBehindPlayerStore? store = _store;
        if (store == null || !store.SupportsDurableOwnership || !store.SupportsFinalSaveReceipts || (store.IsFaulted && !save.Release)) return false;
        ulong charId = save.State.CharId;
        if (save.Release)
        {
            lock (_travelLock)
            {
                if (!_savePending.ContainsKey(charId) || !_finalSources.TryGetValue(charId, out GatewayZoneSession? source) || !ReferenceEquals(source, session)) return false;
            }
        }
        else if (!_chars.TryGetValue(charId, out ulong clientId) || !_clients.TryGetValue(clientId, out GatewayClientSession? owner) || !ReferenceEquals(owner.GetZoneSession(), session)) return false;

        if (!_ownedBindings.TryGetMatching(session, save, out OwnedSessionBinding? binding) || binding == null) return false;
        Interlocked.Increment(ref _ownedSaveCompletions);
        try
        {
            Task<bool> pending = binding.SubmitSave(store, save);
            _ = CompleteOwnedSaveAsync(session, save, binding, pending);
        }
        catch
        {
            Interlocked.Decrement(ref _ownedSaveCompletions);
            throw;
        }
        return true;
    }

    private async Task CompleteOwnedSaveAsync(GatewayZoneSession session, ZoneOwnedSave save, OwnedSessionBinding binding, Task<bool> pending)
    {
        try
        {
            if (!await pending.ConfigureAwait(false) || !IsOwnedSaveLink(session)) return;
            var ack = new ZoneOwnedSaveAck { CharId = save.State.CharId, OwnershipEpoch = save.State.OwnershipEpoch, SaveRevision = save.State.SaveRevision, TransferId = save.TransferId, Release = save.Release };
            if (!save.Release)
            {
                if (_ownedBindings.IsCurrent(binding)) session.SendPacket(ack);
                return;
            }

            ParkedEnter? parked = null;
            ulong charId = save.State.CharId;
            lock (_travelLock)
            {
                // A delayed completion must never clear a newer transfer's travel barrier.
                if (!_ownedBindings.IsCurrent(binding))
                {
                    if (_ownedBindings.MatchesCommittedFinal(session, save)) session.SendPacket(ack);
                    return;
                }
                if (!IsOwnedSaveLink(session) || !_savePending.ContainsKey(charId) || !_finalSources.TryGetValue(charId, out var source) || !ReferenceEquals(source, session)) return;
                // Install the exact-payload receipt before ACK. If receipt capacity is exhausted,
                // retain the binding and barrier so the zone can retry.
                if (!_ownedBindings.RetireCommitted(binding, save)) return;
                _states.TryRemove(charId, out _);
                _savePending.Remove(charId);
                _finalSources.Remove(charId);
                _parkedEnters.Remove(charId, out parked);
            }
            // Durable commit and local retirement are complete. A failed ACK is
            // retried through the receipt on the same authenticated connection.
            try { session.SendPacket(ack); }
            finally { RunParkedEnter(parked); }
        }
        catch (Exception)
        {
            LogThrottle.Warning("gw.owned-save-failed", 2000, "[GatewayServerMain] owned save not confirmed. charId={0}", save.State.CharId);
        }
        finally
        {
            Interlocked.Decrement(ref _ownedSaveCompletions);
        }
    }

    private bool HandleStateSave(GatewayZoneSession session, ReadOnlySpan<byte> packet)
    {
        if (!ZoneStateSave.TryRead(packet, out ZoneStateSave save) || save.State.CharId == 0)
            return false;

        ulong charId = save.State.CharId;
        // Reject packets from a replaced zone connection, even when the ZoneId is unchanged.
        if (!ReferenceEquals(_router.Find(session.ZoneId)?.Session, session)) return false;
        lock (_travelLock)
        {
            if (_finalSources.TryGetValue(charId, out GatewayZoneSession? expectedSource) && !ReferenceEquals(expectedSource, session)) return false;
        }
        // A retransmission of a committed final snapshot must not enter the save queue again.
        if (!save.State.Interim && save.State.OwnershipEpoch != 0 &&
            _finalReceipts.TryGetValue(charId, out FinalReceipt? receipt) &&
            ReferenceEquals(receipt.Session, session) && receipt.Epoch == save.State.OwnershipEpoch &&
            receipt.Revision == save.State.SaveRevision && receipt.Expires > TimeUtil.MonotonicNowMillis())
        {
            session.SendPacket(new ZoneStateSaveAck { CharId = charId, OwnershipEpoch = receipt.Epoch, SaveRevision = receipt.Revision });
            return true;
        }
        if (IsSupersededZoneState(session.ZoneId, charId))
        {
            // 퇴장 상태가 기다리는 시간(SaveWaitMs)보다 늦게 왔고 그 사이 캐릭터가 다른 존에 입장했다: 이 상태는 그 존의 진행보다 옛것이라
            // 보관/저장하면 더 새로운 상태를 덮어쓴다.
            LogThrottle.Warning("gw.stale-state", 2000, "[GatewayServerMain] stale zone state dropped. charId={0}, fromZone={1}", charId, session.ZoneId);
            return true;
        }
        WriteBehindPlayerStore? store = _store;
        bool versionedFinal = !save.State.Interim && save.State.OwnershipEpoch != 0;
        FinalSave? final = null;
        if (versionedFinal)
        {
            if (store == null || save.State.SaveRevision == 0) return false;
            lock (_travelLock)
            {
                if (_finalReceipts.TryGetValue(charId, out FinalReceipt? completed) && ReferenceEquals(completed.Session, session) && completed.Epoch == save.State.OwnershipEpoch && completed.Revision == save.State.SaveRevision && completed.Expires > TimeUtil.MonotonicNowMillis())
                {
                    session.SendPacket(new ZoneStateSaveAck { CharId = charId, OwnershipEpoch = completed.Epoch, SaveRevision = completed.Revision });
                    return true;
                }
                if (!_savePending.ContainsKey(charId) || !_finalSources.TryGetValue(charId, out GatewayZoneSession? source) || !ReferenceEquals(source, session)) return false;
                if (_finalSaves.TryGetValue(charId, out FinalSave? existing))
                {
                    // Do not replace a final snapshot while its outcome is unresolved.
                    return ReferenceEquals(existing.Session, session) && PlayerState.CompareVersion(existing.State, save.State) == 0 && (Volatile.Read(ref existing.Accepted) != 0 || store.IsFaulted == false);
                }
                final = new FinalSave(session, save.State);
                if (!_finalSaves.TryAdd(charId, final)) return false;
            }
        }
        else if (_finalSaves.ContainsKey(charId)) return false;
        if (save.State.Interim && save.State.OwnershipEpoch != 0 &&
            (store == null || save.State.SaveRevision == 0 || !_chars.TryGetValue(charId, out ulong activeId) ||
             !_clients.TryGetValue(activeId, out GatewayClientSession? activeOwner) || !ReferenceEquals(activeOwner.GetZoneSession(), session)))
            return false;
        PendingAck? pending = null;
        if (store != null && save.State.Interim && save.State.OwnershipEpoch != 0 && save.State.SaveRevision != 0 &&
            _chars.TryGetValue(charId, out ulong clientId) && _clients.TryGetValue(clientId, out GatewayClientSession? owner) && ReferenceEquals(owner.GetZoneSession(), session))
        {
            pending = new PendingAck(session, clientId, save.State.OwnershipEpoch, save.State.SaveRevision, TimeUtil.MonotonicNowMillis() + StateTtlMs);
            _pendingAcks[charId] = pending;
        }
        if (store != null && !store.Enqueue(save.State))
        {
            if (pending != null) _pendingAcks.TryRemove(new KeyValuePair<ulong, PendingAck>(charId, pending));
            // A failed enqueue must not leave a permanently accepted-looking duplicate.
            if (final != null && !store.IsFaulted && Volatile.Read(ref final.Committed) == 0)
                _finalSaves.TryRemove(new KeyValuePair<ulong, FinalSave>(charId, final));
            LogManager.Error("[GatewayServerMain] player state not accepted. charId={0}, interim={1}, transferId={2}", charId, save.State.Interim, final?.TransferId);
            return false;
        }
        if (final != null)
        {
            // Commit may have arrived synchronously inside Enqueue. Publish acceptance last.
            Volatile.Write(ref final.Accepted, 1);
            return true;
        }
        _states[charId] = new StoredState(save.State, TimeUtil.MonotonicNowMillis() + StateTtlMs);
        // 중간 저장(플레이어가 아직 존에 있음)은 퇴장 대기를 풀지 않는다. 풀면 퇴장 때의 도착 지점이 없는 상태로 다음 입장이 처리된다.
        if (!save.State.Interim)
            ReleaseSavePending(charId);
        return true;
    }

    /// <summary>
    /// 이 상태를 보낸 존이 아닌 다른 존에 캐릭터가 지금 들어가 있으면 true(그 상태는 이미 지난 존의 것이다).
    /// 정상 흐름에서는 상태가 오기 전에 다음 입장이 보류되므로 이런 일이 없고, 마감이 지나 상태 없이 입장한 경우에만 생긴다.
    /// 연결이 끊겨 클라이언트가 없거나 아직 어느 존에도 없으면 늘 받는다.
    /// </summary>
    private void OnSaveCommitted(ZoneStateSaveAck ack)
    {
        if (_finalSaves.TryGetValue(ack.CharId, out FinalSave? final) && final.State.OwnershipEpoch == ack.OwnershipEpoch && final.State.SaveRevision == ack.SaveRevision)
        {
            Volatile.Write(ref final.Committed, 1);
            return;
        }
        if (!_pendingAcks.TryGetValue(ack.CharId, out PendingAck? pending) || pending.Epoch != ack.OwnershipEpoch || pending.Revision != ack.SaveRevision)
            return;
        if (!_pendingAcks.TryRemove(new KeyValuePair<ulong, PendingAck>(ack.CharId, pending))) return;
        if (pending.Expires <= TimeUtil.MonotonicNowMillis() || !_chars.TryGetValue(ack.CharId, out ulong clientId) || clientId != pending.ClientId || !_clients.TryGetValue(clientId, out GatewayClientSession? owner) || !ReferenceEquals(owner.GetZoneSession(), pending.Session) || !pending.Session.IsConnected)
            return;
        pending.Session.SendPacket(ack);
    }

    private bool IsSupersededZoneState(uint fromZoneId, ulong charId)
    {
        if (!_chars.TryGetValue(charId, out ulong sessionId) || !_clients.TryGetValue(sessionId, out GatewayClientSession? c))
            return false;
        uint current = c.ZoneId;
        return current != 0 && current != fromZoneId;
    }

    /// <summary>상태 대기를 풀고, 보류된 입장이 있으면 지금 처리한다(그 사이 연결이 끊겼으면 버린다).</summary>
    private void ReleaseSavePending(ulong charId)
    {
        ParkedEnter? parked;
        lock (_travelLock)
        {
            _savePending.Remove(charId);
            _finalSources.Remove(charId);
            _parkedEnters.Remove(charId, out parked);
        }
        RunParkedEnter(parked);
    }

    private void RunParkedEnter(ParkedEnter? parked)
    {
        if (parked == null)
            return;
        GatewayClientSession c = parked.Client;
        if (!c.IsLoggedIn || !_clients.TryGetValue(c.ClientSessionId, out GatewayClientSession? alive) || !ReferenceEquals(alive, c))
            return;
        BeginEnter(parked);
    }

    /// <summary>상태가 끝내 오지 않은 대기(존 서버가 죽었거나 지연)를 마감 시각에 풀고, 오래된 보관 상태를 지운다.</summary>
    internal void CheckTravel()
    {
        long now = TimeUtil.MonotonicNowMillis();
        // Never release travel from a persistence callback (it may run inside Enqueue).
        foreach (KeyValuePair<ulong, FinalSave> kv in _finalSaves)
        {
            FinalSave final = kv.Value;
            if (_store == null || _store.IsFaulted || Volatile.Read(ref final.Accepted) == 0 || Volatile.Read(ref final.Committed) == 0) continue;
            ParkedEnter? parked;
            lock (_travelLock)
            {
                if (!_savePending.ContainsKey(kv.Key) || !_finalSources.TryGetValue(kv.Key, out GatewayZoneSession? source) || !ReferenceEquals(source, final.Session)) continue;
                if (!_finalSaves.TryRemove(kv)) continue;
                _finalReceipts[kv.Key] = new FinalReceipt(final.Session, final.State.OwnershipEpoch, final.State.SaveRevision, now + StateTtlMs);
                _states[kv.Key] = new StoredState(final.State, now + StateTtlMs);
                _savePending.Remove(kv.Key);
                _finalSources.Remove(kv.Key);
                _parkedEnters.Remove(kv.Key, out parked);
            }
            final.Session.SendPacket(new ZoneStateSaveAck { CharId = kv.Key, OwnershipEpoch = final.State.OwnershipEpoch, SaveRevision = final.State.SaveRevision });
            RunParkedEnter(parked);
        }
        List<ParkedEnter>? release = null;
        lock (_travelLock)
        {
            if (_savePending.Count != 0)
            {
                List<ulong>? expired = null;
                foreach (KeyValuePair<ulong, long> kv in _savePending)
                    if (kv.Value <= now)
                        (expired ??= new List<ulong>()).Add(kv.Key);
                if (expired != null)
                    foreach (ulong id in expired)
                    {
                        _savePending[id] = long.MaxValue;
                        if (_parkedEnters.Remove(id, out ParkedEnter? p))
                            (release ??= new List<ParkedEnter>()).Add(p);
                    }
            }
        }
        if (release != null)
            foreach (ParkedEnter p in release)
                SendEnterZoneRes(p.Client, GatewayResult.ZoneError, p.ZoneId, 0.0f, 0.0f);

        foreach (KeyValuePair<ulong, FinalReceipt> kv in _finalReceipts)
            if (kv.Value.Expires <= now || !kv.Value.Session.IsConnected)
                _finalReceipts.TryRemove(kv);

        foreach (KeyValuePair<ulong, PendingAck> kv in _pendingAcks)
            if (kv.Value.Expires <= now || !kv.Value.Session.IsConnected)
                _pendingAcks.TryRemove(kv);

        if (!_states.IsEmpty)
            foreach (KeyValuePair<ulong, StoredState> kv in _states)
                if (kv.Value.ExpireMs <= now)
                    _states.TryRemove(new KeyValuePair<ulong, StoredState>(kv.Key, kv.Value));
    }

    // ------------------------------------------------------------------------------------------------
    // 도우미
    // ------------------------------------------------------------------------------------------------

    /// <summary>클라이언트의 존 점유를 해제하고, 존 서버에 퇴장을 통지하며, 정원 슬롯을 반환한다.</summary>
    /// <returns>해제 전 존 ID (존에 없었으면 0)</returns>
    private uint DetachFromZone(GatewayClientSession client)
    {
        uint zoneId;
        lock (client.ZoneLock)      // 입장 처리와 직렬화: 입장 요청이 이미 나갔다면 그 뒤에, 아직이면 입장 시작 전에 끝난다
        {
            ulong seq = client.ZoneSeq;                 // ClearZone()이 지우기 전에 읽는다
            zoneId = client.ClearZone();
            if (zoneId == 0)
                return 0;

            ZoneNode? node = _router.Find(zoneId);
            if (node == null)
                return zoneId;

            // 입장했던 노드가 이미 새 노드로 교체됐다면 정원 슬롯도 존 서버 세션도 이 클라이언트와 무관하다.
            // (새 노드의 슬롯을 반환하면 다른 사용자의 자리를 훔치게 된다)
            if (seq != 0 && node.Seq != seq)
                return zoneId;

            ZoneRouter.ReleaseSlot(node);

            // 존이 떠나는 플레이어의 상태를 ZoneStateSave로 보내 준다. 도착하기 전의 다음 입장은 보류한다.
            // 대기는 퇴장 요청을 보내기 전에 건다: 존의 응답(상태)이 이 스레드의 다음 문장보다 먼저 도착해도 대기가 남지 않는다.
            // 락 순서는 ZoneLock -> _travelLock 한 방향뿐이다(_travelLock 안에서 ZoneLock 을 잡는 경로는 없다).
            bool track = client.IsLoggedIn;
            ulong charId = client.CharId;
            if (track)
                lock (_travelLock)
                {
                    _savePending[charId] = TimeUtil.MonotonicNowMillis() + SaveWaitMs;
                    _finalSources[charId] = node.Session;
                }

            ZoneLeaveReq leave = new ZoneLeaveReq { ClientSessionId = client.ClientSessionId, CharId = charId };
            if (!node.Session.SendPacket(leave) && track)
                LogManager.Error("[GatewayServerMain] leave send failed; state remains pending. charId={0}", charId);
        }
        return zoneId;
    }

    private GatewayClientSession? FindClient(ulong clientSessionId)
        => _clients.TryGetValue(clientSessionId, out GatewayClientSession? c) ? c : null;

    private static void SendEnterZoneRes(GatewayClientSession client, GatewayResult reason, uint zoneId, float spawnX, float spawnY)
    {
        GwEnterZoneRes res = new GwEnterZoneRes
        {
            Success = (byte)(reason == GatewayResult.Ok ? 1 : 0),
            Reason = (byte)reason,
            ZoneId = ZoneIds.ToWire(zoneId),
            SpawnX = spawnX,
            SpawnY = spawnY,
        };
        client.SendPacket(res);
    }

    private static void SendZoneLost(GatewayClientSession client, uint zoneId)
    {
        GwZoneLostNotify n = new GwZoneLostNotify { ZoneId = ZoneIds.ToWire(zoneId) };
        client.SendPacket(n);
    }

    // ------------------------------------------------------------------------------------------------
    // 감시 스레드
    // ------------------------------------------------------------------------------------------------

    private void MaintenanceLoop()
    {
        while (true)
        {
            lock (_maintenanceLock)
            {
                if (_maintenanceStop)
                    return;
                Monitor.Wait(_maintenanceLock, MaintenanceTickMs);
                if (_maintenanceStop)
                    return;
            }
            CheckZoneHeartbeats();
            CheckTravel();
        }
    }

    /// <summary>
    /// 하트비트가 HeartbeatTimeoutMs 이상 끊긴 존 서버의 연결을 끊는다. 연결을 끊으면 OnDisconnected → OnZoneSessionClosed 경로로
    /// 라우팅 제거와 클라이언트 정리가 이어진다. 종료 처리가 끝나기 전에 같은 세션을 반복해서 끊지 않도록 끊은 노드의 기준 시각을 갱신한다.
    /// </summary>
    internal void CheckZoneHeartbeats()
    {
        long now = TimeUtil.MonotonicNowMillis();
        foreach (ZoneNode node in _router.Snapshot())
        {
            if (now - node.LastHeartbeat <= (long)_options.HeartbeatTimeoutMs)
                continue;
            LogManager.Warning("[GatewayServerMain] zone heartbeat timeout. zoneId={0}", node.ZoneId);
            node.TouchHeartbeat(now);
            node.Session.Disconnect(CloseReason.Local);
        }
    }
}
