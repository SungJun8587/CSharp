// GatewayServerConfig.cs : Gateway 실행 옵션과 설정 파일(gatewayserver_config.json).
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;

namespace Game.GatewayServer;

/// <summary>Gateway 실행 옵션. 설정 파일 값 위에 명령행 인자가 덮어쓴다.</summary>
public sealed class GatewayOptions
{
    public string ClientBindIp = "0.0.0.0";
    public ushort ClientPort = 7000;
    public int MaxClientSessions = 5000;
    public string ZoneBindIp = "127.0.0.1";
    public ushort ZonePort = 7100;
    public int MaxZoneSessions = 64;
    public uint HeartbeatIntervalMs = ProtocolConst.DefaultHeartbeatIntervalMs;    // 존 서버에 지시하는 하트비트 주기
    public uint HeartbeatTimeoutMs = ProtocolConst.DefaultHeartbeatTimeoutMs;      // 이 시간 동안 하트비트가 없으면 연결을 끊음
    public uint ClientMaxPacketsPerSec = 120;               // 클라이언트 세션당 초당 수신 패킷 상한. 넘으면 연결을 끊는다. 0이면 제한 없음. 존 서버의 종류별 빈도 제한(RequestGuard) 합계보다 커야 한다
    public string MySqlConnectionString = "";              // 비우면 DB 없이 동작(상태는 Gateway 메모리에 잠깐만 보관). 값이 있으면 MySQL 에 저장/복원한다
    public uint SaveFlushIntervalMs = 1000;                // DB 로 내려 쓰는 최소 간격(그 사이 요청은 모아서, 같은 캐릭터는 최신 하나로)
    public bool ExperimentalOwnershipTransfer = false; // Existing versioned final receipts only.
    public string PlayerJournalPath = ""; // 선택적 동기 영속 저장; 단일 Gateway 전용
    public int ShutdownDrainTimeoutMs = 10000; // bounded final-state and persistence drain
    public int SaveBatchSize = 100;                        // 한 번에 내려 쓰는 최대 캐릭터 수
    public string SchemaDir = "";                          // 비우면 스키마를 건드리지 않는다. 폴더를 주면 시작할 때 그 안의 NNN_이름.sql 을 아직 적용하지 않은 것만 순서대로 적용한다(MySQL 사용 시). "embedded" 면 실행 파일에 내장된 스크립트를 쓴다
    public Game.Persistence.IPlayerStore? PlayerStore;     // 직접 넘기는 저장소(테스트용). 있으면 MySqlConnectionString 보다 우선
    public bool RequireAccountAuth = false;                // 켜면 계정 로그인(가입/비밀번호/토큰) 뒤에 자기 캐릭터로만 로그인할 수 있다. 끄면 옛 방식(charId 만으로 로그인, 인증 없음)이라 클라이언트 포트를 외부에 열면 안 된다
    public string AuthSecret = "";                         // 재접속 토큰 서명 비밀(16자 이상). RequireAccountAuth 가 켜져 있으면 필수. 설정 파일에는 평문이라 파일 권한을 잠가야 한다
    public uint AuthTokenTtlSec = 12 * 3600;               // 재접속 토큰 유효 시간
    public int MaxCharactersPerAccount = 5;                // 계정당 캐릭터 수(1~8)
    public string GameDataDir = "GameData";                // 영웅 ID 목록(Hero.json)을 읽어 캐릭터를 만들 때 없는 영웅을 거른다. 비우거나 파일이 없으면 거르지 않는다(존 서버가 입장 때 판정)
    public int PasswordIterations = Core.Util.PasswordHasher.DefaultIterations;   // 비밀번호 해시 반복 횟수(시험에서만 낮춘다)
    public Game.Persistence.IAccountStore? AccountStore;   // 직접 넘기는 계정 저장소(테스트용). 있으면 MySQL/메모리보다 우선
    public string ZoneAuthSecret = "";                     // 존 서버 연결 인증 비밀(16자 이상). 비우면 인증 없이 등록을 받는다 — 존 포트(ZonePort)를 내부망/루프백으로 격리했을 때만 그렇게 둔다. 존 서버의 AuthSecret 과 같아야 한다. 설정 파일에는 평문이라 파일 권한을 잠가야 한다
    public int ClientIdleTimeoutMs = 300_000;              // 클라이언트 연결이 이 시간 동안 아무것도 보내지 않거나 불완전한 패킷을 완성하지 못하면 끊는다(연결만 열어 두는 연결이 세션 수를 채우지 못하게). 0이면 사용 안 함. 존 안에서는 클라이언트가 핑을 보내므로 로그인/캐릭터 선택 화면에서 이 시간 넘게 가만히 있는 경우만 해당한다
    public bool SingleAccountSession = false; // Explicit per-instance override for tests and embedded hosts.
    public bool ProductionMode = false; // Explicit opt-in; rejects unsafe development settings.
    public bool AdminCommands = false;                     // 클라이언트 관리 창의 서버 목록 보기(Gateway 설정과 연결된 존 서버의 주소/상태, ServerListPackets.cs). 주소가 드러나므로 운영 서버에서는 끈다
    public uint ClientMaxSendQueueBytes = 1024 * 1024;     // 클라이언트 세션당 송신 대기 한도. 넘으면 끊는다(응답 없는 클라이언트가 메모리를 쌓지 못하게). 0이면 무제한
}

/// <summary>gatewayserver_config.json 읽기/쓰기. C++ 설정 파일과 같은 키를 쓴다.</summary>
public sealed class GatewayServerConfig : Game.ZoneCommon.IServerConfig<GatewayOptions>
{
    public string ServerName = "GatewayServer";
    public int WorkerThreadCnt;                 // 쓰지 않는다(소켓 I/O는 .NET 스레드 풀). 키 호환용
    public int ZoneWorkerThreadCnt = 2;         // 위와 같다
    public readonly GatewayOptions Defaults = new GatewayOptions();

    public bool Init(string path)
    {
        JsonConfigReader? r = JsonConfigReader.Load(path);
        if (r == null)
            return false;

        r.Ignore("ServiceName", "DisplayName", "GroupId", "ChannelId", "KeepAliveSec", "ServerNode", "DBNode", "RedisNode");

        GatewayOptions o = Defaults;
        uint clientPort = o.ClientPort;
        uint zonePort = o.ZonePort;
        r.ReadString("Name", ref ServerName);
        r.ReadString("IP", ref o.ClientBindIp);
        r.ReadUInt("Port", ref clientPort, 1, 65535);
        r.ReadInt("MaxSessionCount", ref o.MaxClientSessions, 1, int.MaxValue);
        r.ReadInt("WorkerThreadCnt", ref WorkerThreadCnt, 0, 1024);
        r.ReadString("ZoneIP", ref o.ZoneBindIp);
        r.ReadUInt("ZonePort", ref zonePort, 1, 65535);
        r.ReadInt("ZoneMaxSessionCount", ref o.MaxZoneSessions, 1, int.MaxValue);
        r.ReadInt("ZoneWorkerThreadCnt", ref ZoneWorkerThreadCnt, 0, 1024);
        r.ReadUInt("HeartbeatIntervalMs", ref o.HeartbeatIntervalMs, 1, uint.MaxValue);
        r.ReadUInt("HeartbeatTimeoutMs", ref o.HeartbeatTimeoutMs, 1, uint.MaxValue);
        r.ReadUInt("ClientMaxPacketsPerSec", ref o.ClientMaxPacketsPerSec, 0, uint.MaxValue);
        r.ReadUInt("ClientMaxSendQueueBytes", ref o.ClientMaxSendQueueBytes, 0, uint.MaxValue);
        r.ReadInt("ClientIdleTimeoutMs", ref o.ClientIdleTimeoutMs, 0, int.MaxValue);
        r.ReadString("ZoneAuthSecret", ref o.ZoneAuthSecret);
        r.ReadBool("ProductionMode", ref o.ProductionMode);
        r.ReadBool("AdminCommands", ref o.AdminCommands);
        r.ReadString("GameDB", ref o.MySqlConnectionString);
        r.ReadString("SchemaDir", ref o.SchemaDir);
        r.ReadString("PlayerJournalPath", ref o.PlayerJournalPath);
        r.ReadBool("ExperimentalOwnershipTransfer", ref o.ExperimentalOwnershipTransfer);
        r.ReadBool("RequireAccountAuth", ref o.RequireAccountAuth);
        r.ReadString("AuthSecret", ref o.AuthSecret);
        r.ReadUInt("AuthTokenTtlSec", ref o.AuthTokenTtlSec, 60, 30u * 24 * 3600);
        r.ReadInt("MaxCharactersPerAccount", ref o.MaxCharactersPerAccount, 1, Game.ZoneCommon.AccountLimits.MaxListed);
        r.ReadString("GameDataDir", ref o.GameDataDir);
        r.ReadUInt("SaveFlushIntervalMs", ref o.SaveFlushIntervalMs, 10, 3600000);
        r.ReadInt("ShutdownDrainTimeoutMs", ref o.ShutdownDrainTimeoutMs, 0, 120000);
        r.ReadInt("SaveBatchSize", ref o.SaveBatchSize, 1, 10000);
        o.ClientPort = (ushort)clientPort;
        o.ZonePort = (ushort)zonePort;
        return r.Validate();
    }

    public bool Save(string path)
    {
        JsonConfigWriter? w = JsonConfigWriter.Open(path);
        if (w == null)
            return false;

        GatewayOptions o = Defaults;
        w.Write("Name", ServerName);
        w.Write("IP", o.ClientBindIp);
        w.Write("Port", (uint)o.ClientPort);
        w.Write("MaxSessionCount", o.MaxClientSessions);
        w.Write("WorkerThreadCnt", WorkerThreadCnt);
        w.Write("ZoneIP", o.ZoneBindIp);
        w.Write("ZonePort", (uint)o.ZonePort);
        w.Write("ZoneMaxSessionCount", o.MaxZoneSessions);
        w.Write("ZoneWorkerThreadCnt", ZoneWorkerThreadCnt);
        w.Write("HeartbeatIntervalMs", o.HeartbeatIntervalMs);
        w.Write("HeartbeatTimeoutMs", o.HeartbeatTimeoutMs);
        w.Write("ClientMaxPacketsPerSec", o.ClientMaxPacketsPerSec);
        w.Write("ClientMaxSendQueueBytes", o.ClientMaxSendQueueBytes);
        w.Write("ClientIdleTimeoutMs", o.ClientIdleTimeoutMs);
        w.Write("ZoneAuthSecret", o.ZoneAuthSecret);
        w.Write("ProductionMode", o.ProductionMode);
        w.Write("AdminCommands", o.AdminCommands);
        w.Write("GameDB", o.MySqlConnectionString);
        w.Write("SchemaDir", o.SchemaDir);
        w.Write("PlayerJournalPath", o.PlayerJournalPath);
        w.Write("ExperimentalOwnershipTransfer", o.ExperimentalOwnershipTransfer);
        w.Write("RequireAccountAuth", o.RequireAccountAuth);
        w.Write("AuthSecret", o.AuthSecret);
        w.Write("AuthTokenTtlSec", o.AuthTokenTtlSec);
        w.Write("MaxCharactersPerAccount", o.MaxCharactersPerAccount);
        w.Write("GameDataDir", o.GameDataDir);
        w.Write("SaveFlushIntervalMs", o.SaveFlushIntervalMs);
        w.Write("ShutdownDrainTimeoutMs", o.ShutdownDrainTimeoutMs);
        w.Write("SaveBatchSize", o.SaveBatchSize);
        return w.Save(path);
    }

    public void PrintInfo()
    {
        GatewayOptions o = Defaults;
        LogManager.Info("--------------- [Gateway Server Setting] ---------------");
        LogManager.Info("ServerName : {0}", ServerName);
        LogManager.Info("Client : {0}:{1}, MaxSessionCount : {2}", o.ClientBindIp, o.ClientPort, o.MaxClientSessions);
        LogManager.Info("Zone : {0}:{1}, MaxSessionCount : {2}", o.ZoneBindIp, o.ZonePort, o.MaxZoneSessions);
        LogManager.Info("HeartbeatIntervalMs : {0}, HeartbeatTimeoutMs : {1}", o.HeartbeatIntervalMs, o.HeartbeatTimeoutMs);
        LogManager.Info("ClientMaxPacketsPerSec : {0}, ClientMaxSendQueueBytes : {1}", o.ClientMaxPacketsPerSec, o.ClientMaxSendQueueBytes);
        LogManager.Info("AdminCommands : {0}", o.AdminCommands);
        LogManager.Info("RequireAccountAuth : {0}, AuthTokenTtlSec : {1}, MaxCharactersPerAccount : {2}", o.RequireAccountAuth, o.AuthTokenTtlSec, o.MaxCharactersPerAccount);
    }

    public GatewayOptions ToOptions() => Defaults;
}
