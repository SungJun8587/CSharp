//***************************************************************************
// ViewerSession.cs : 접속 흐름(로그인 -> 존 입장) + 월드 모델 + 명령(이동/공격/스킬)을 묶은 뷰어의 중심 객체.
// UI/Unity 는 Start() 후 매 프레임 Update(now)를 부르고, WorldModel 을 읽어 그리며, MoveTo/Attack/UseSkill 로 조작한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Threading;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Net;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core
{
    public enum SessionState { Idle, Connecting, LoggingIn, Entering, InZone, Failed, Disconnected, Authenticating, CharSelect }

    public sealed partial class ViewerSession : IDisposable
    {
        public readonly ViewerConfig Config;
        public readonly GameData Data;
        public readonly WorldModel World;
        public GatewayClient Net { get; private set; }

        /// <summary>true 면 연결이 끊기거나 접속에 실패했을 때 백오프로 자동 재접속한다(로그인/입장이 거부된 경우는 제외). 오프라인 데모에서는 쓰지 않는다.</summary>
        public bool AutoReconnect;
        public readonly ReconnectPolicy Reconnect = new ReconnectPolicy();
        public long ConnectStartedMs;           // 현재 접속 시도를 시작한 시각(진행 표시용)
        public long InZoneSinceMs = -1;         // 존에 들어온 시각(입장 연출용, 아직이면 -1)
        public int ReconnectCount;              // 이번 실행에서 자동 재접속에 성공한 횟수
        private bool _wasInZone;                // 한 번이라도 입장해서 월드가 있다(재접속이면 화면을 유지한 채 다시 붙는다)

        public SessionState State { get; private set; }
        public string StatusText { get; private set; }
        public ulong ClientSessionId { get; private set; }
        public uint ZoneId { get { return Config.ZoneId; } }

        /// <summary>설정하면 패킷을 소켓 대신 이 함수로 보낸다(오프라인 데모용). 반환값 = 보냈는지.</summary>
        public Func<byte[], bool> SendOverride;

        private readonly Dictionary<uint, long> _skillReadyAt = new Dictionary<uint, long>();
        private long _lastMoveSentMs = -100000;
        private long _lastAttackSentMs = -100000;
        private long _lastSkillSentMs = -100000;
        private long _skillPendingUntil;            // 보낸 스킬 요청의 답을 기다리는 동안(이 시각까지) 다른 요청을 보내지 않는다
        private const long SkillResponseWaitMs = 500;
        private volatile int _connectState;        // 0 진행 중/미시작, 1 성공, 2 실패
        private string _connectError;

        public ViewerSession(ViewerConfig config, GameData data)
        {
            Config = config; Data = data;
            Net = new GatewayClient();
            World = new WorldModel(data, config.CharId);
            World.SelfSkillUsed += OnSelfSkillUsed;
            World.SelfSkillResponded += delegate (long now) { _skillPendingUntil = 0; };
            State = SessionState.Idle; StatusText = "대기";
        }

        /// <summary>영웅 ID (서버가 스폰 알림으로 알려준 값이 있으면 그것, 없으면 설정값 해석).</summary>
        public uint HeroId
        {
            get
            {
                if (World.Self != null && World.Self.IsPlayer && World.Self.TemplateId != 0) return World.Self.TemplateId;
                return Data.ResolveHeroId(Config.HeroId);
            }
        }

        /// <summary>스킬바 순서가 적용된 내 스킬 목록(칸 번호 = 목록 위치).</summary>
        public List<uint> MySkills { get { return World.SkillBookKnown ? EquippedSkills() : BarOrder.Apply(HeroId, Data.SkillsOf(HeroId)); } }

        /// <summary>칸 번호 순(칸 1~8)의 스킬 ID. 비어 있거나 닫힌 칸은 0. 스킬바와 스킬 키가 이 순서를 쓴다.</summary>
        public List<uint> EquippedSkills()
        {
            List<uint> mine = Data.SkillsOf(HeroId), res = new List<uint>();
            for (byte slot = 1; slot <= MaxEquipped; ++slot)
            {
                uint found = 0;
                foreach (uint id in mine) { byte s; if (World.SkillSlots.TryGetValue(id, out s) && s == slot) found = id; }
                res.Add(found);
            }
            return res;
        }
        public const int MaxEquipped = 8;       // 칸 1~6: 레벨로 지급되는 고정 칸, 칸 7~8: 상점 스킬 칸
        public const int FixedSlots = 6;

        /// <summary>그 칸(1~8)이 열리는 레벨. 이미 열렸으면 0. 서버 현황을 받기 전이면 0.</summary>
        public uint SlotLockLevel(int slot)
        {
            uint need = 0;
            if (slot >= 1 && slot <= FixedSlots) { uint d = DesignatedSkill(slot); if (d != 0) need = Data.UnlockOf(HeroId, d).UnlockLevel; }
            else if (slot == FixedSlots + 1) need = World.ShopSlot7Level;
            else if (slot == FixedSlots + 2) need = World.ShopSlot8Level;
            return World.MyLevel >= need ? 0u : need;
        }

        /// <summary>고정 칸(1~6)에 들어가는 무료 스킬. 없으면 0.</summary>
        public uint DesignatedSkill(int slot)
        {
            foreach (uint id in Data.SkillsOf(HeroId)) { SkillUnlockRow u = Data.UnlockOf(HeroId, id); if (u.IsFree && u.Slot == slot) return id; }
            return 0;
        }

        /// <summary>이 스킬의 장착 칸(1~6). 보유하지 않았거나 장착 안 했으면 0.</summary>
        public byte SlotOf(uint skillId) { byte s; return World.SkillSlots.TryGetValue(skillId, out s) ? s : (byte)0; }
        public bool Owns(uint skillId) { return World.SkillSlots.ContainsKey(skillId); }

        /// <summary>소모품 사용을 요청한다. 보유 수량/재사용 대기/효과는 서버가 검증하고 결과는 ZcItemUseResNotify 로 온다.</summary>
        public bool UseItem(uint itemId) { return State == SessionState.InZone && Send(ZcItemUseReq.ToBytes(itemId)); }

        /// <summary>순간이동 캡슐 사용을 요청한다(NPC/보스에게 가는 중). 목적지/수량/재사용 대기는 서버가 정하고 결과는 ZcTeleportRes 로 온다(World.LastTeleport).</summary>
        public bool SendTeleport(byte kind, uint itemId, uint targetId, float x, float y) { return State == SessionState.InZone && Send(ZcTeleportReq.ToBytes(kind, itemId, targetId, x, y)); }

        /// <summary>지면 아이템 줍기를 요청한다. 거리/소유권/가방 자리는 서버가 검증하고, 성공하면 ZcItemGainNotify, 실패하면 ZcPickupRejectNotify 가 온다.</summary>
        public bool Pickup(ulong entityId) { return CanAct && Send(Build.ZcPickupReq(entityId)); }

        /// <summary>스킬 구매를 요청한다. 검증과 결제는 서버가 하고 결과는 ZcSkillOpResNotify 로 온다.</summary>
        public bool BuyPet(byte tier) { return State == SessionState.InZone && tier >= 1 && tier <= ZcPetNotify.MaxEntries && Send(ZcPetBuyReq.ToBytes(tier)); }

        /// <summary>NPC 에게 선물(판다)을 받겠다고 요청한다. 거리/레벨/보유는 서버가 검증하고 결과는 ZcNpcGiftRes 로 온다(World.LastNpcGift).</summary>
        public bool GiftFromNpc(uint npcId) { return State == SessionState.InZone && npcId != 0 && Send(ZcNpcGiftReq.ToBytes(npcId)); }

        /// <summary>진급을 신청한다. 거리/레벨/공적치는 서버가 검증하고 결과는 ZcRankPromoteRes 로 온다(World.LastPromote).</summary>
        public bool PromoteAtNpc(uint npcId) { return State == SessionState.InZone && npcId != 0 && Send(ZcRankPromoteReq.ToBytes(npcId)); }

        /// <summary>갖고 있는 장비를 입겠다고 요청한다(부위 0~4, 단계 1~6). 보유/사망은 서버가 검증하고 결과는 ZcEquipWearRes, 성공하면 ZcEquipNotify 가 온다.</summary>
        public bool WearAccessory(byte kind, byte tier) { return State == SessionState.InZone && kind < ZcAccessoryNotify.Kinds && tier >= 1 && tier <= 6 && Send(ZcAccessoryWearReq.ToBytes(kind, tier)); }
        /// <summary>퀘스트 요청: 받기/완료(arg = NPC ID), 포기, 건너뛰기, NPC 와 대화(arg = NPC ID), 창 열기(arg = QuestData.Windows 순번), 현황 다시 받기. 결과는 ZcQuestRes, 바뀐 현황은 ZcQuestNotify/ZcQuestProgress 로 온다(World.Quest*).</summary>
        public bool SendQuest(QuestOp op, uint questId = 0, uint arg = 0) { return State == SessionState.InZone && Send(ZcQuestReq.ToBytes(op, questId, arg)); }

        public bool WearEquip(byte slot, byte tier) { return State == SessionState.InZone && slot < ZcEquipNotify.Slots && tier >= 1 && tier <= 6 && Send(ZcEquipWearReq.ToBytes(slot, tier)); }

        /// <summary>판다 장착을 요청한다(tier 0 = 해제).</summary>
        public bool EquipPet(byte tier) { return State == SessionState.InZone && tier <= ZcPetNotify.MaxEntries && Send(ZcPetEquipReq.ToBytes(tier)); }

        /// <summary>상점 상품 구매를 요청한다(quantity 묶음). 결과는 ZcShopBuyRes 로 온다(World.LastShopBuy).</summary>
        public bool BuyProduct(uint productId, ushort quantity) { return State == SessionState.InZone && quantity >= 1 && Send(ZcShopBuyReq.ToBytes(productId, quantity)); }

        /// <summary>가방을 한 단계 늘리겠다고 요청한다(재화는 서버가 낸다). 결과는 ZcBagExpandRes 로 온다(World.LastBagExpand).</summary>
        public bool ExpandBag() { return State == SessionState.InZone && Send(ZcBagExpandReq.ToBytes()); }

        /// <summary>패키지 요청: 구매(Buy), 보상 하나 받기(Claim + no), 받을 수 있는 보상 모두 받기(ClaimAll). 결과는 ZcPackageRes 로 온다(World.LastPackageRes).</summary>
        public bool SendPackage(PackageOp op, uint packageId, uint no) { return State == SessionState.InZone && Send(ZcPackageReq.ToBytes(op, packageId, no)); }

        /// <summary>상점 상태(오늘 남은 구매 수, 산 패키지의 받은 보상)를 다시 받는다. 상점 창을 열 때 부른다.</summary>
        /// <summary>출석 현황을 요청한다. 답은 ZcAttendanceNotify 로 온다(World.Attendance).</summary>
        public bool RequestAttendanceState() { return State == SessionState.InZone && Send(ZcAttendanceStateReq.ToBytes()); }

        /// <summary>출석을 요청한다(eventId 0 = 오늘 할 수 있는 이벤트 전부). 결과는 ZcAttendanceRes 로 온다(World.LastAttendanceRes).</summary>
        public bool CheckInAttendance(uint eventId) { return State == SessionState.InZone && Send(ZcAttendanceReq.ToBytes(eventId)); }

        /// <summary>성장 이벤트 현황을 요청한다. 답은 ZcGrowthNotify 로 온다(World.Growth).</summary>
        public bool RequestGrowthState() { return State == SessionState.InZone && Send(ZcGrowthStateReq.ToBytes()); }

        /// <summary>성장 이벤트 보상을 받는다(no 0 = 지금 받을 수 있는 전부). 결과는 ZcGrowthRes 로 온다(World.LastGrowthRes).</summary>
        public bool ClaimGrowth(uint eventId, uint no) { return State == SessionState.InZone && Send(ZcGrowthReq.ToBytes(eventId, no)); }

        /// <summary>강화 현황을 요청한다. 답은 ZcEnhanceNotify 로 온다(World.EnhanceLevels).</summary>
        public bool RequestEnhanceState() { return State == SessionState.InZone && Send(ZcEnhanceStateReq.ToBytes()); }

        /// <summary>부위(0~4 장비, 5 장신구 묶음)를 한 번 강화한다. protect 이면 보호권을 쓴다. 결과는 ZcEnhanceRes 로 온다(World.LastEnhanceRes).</summary>
        public bool Enhance(byte slot, bool protect) { return State == SessionState.InZone && Send(ZcEnhanceReq.ToBytes(slot, protect)); }

        /// <summary>승급한다(category 1 = 장비 부위, 2 = 장신구 종류). 결과는 ZcUpgradeRes 로 온다(World.LastUpgradeRes).</summary>
        public bool UpgradeEquip(byte category, byte index) { return State == SessionState.InZone && Send(ZcUpgradeReq.ToBytes(category, index)); }

        public bool RequestShopState() { return State == SessionState.InZone && Send(ZcShopStateReq.ToBytes()); }

        /// <summary>관리(치트) 명령을 요청한다. 서버의 AdminCommands 가 꺼져 있으면 Disabled 로 거절된다. set 이면 value 로 지정하고 아니면 더한다.</summary>
        public bool SendAdmin(AdminOp op, bool set, uint arg, long value) { return State == SessionState.InZone && Send(ZcAdminReq.ToBytes(op, set, arg, value)); }

        /// <summary>전투력 시험을 요청한다(읽기 전용). 결과는 World.LastCombatSim 으로 온다. 서버의 AdminCommands 가 꺼져 있으면 Disabled.</summary>
        public bool SendCombatSim(CombatSimInput q) { return State == SessionState.InZone && Send(ZcCombatSimReq.ToBytes(q)); }

        /// <summary>서버 설정 보기를 요청한다(읽기 전용). 결과는 World.LastServerInfo 로 온다. 서버의 AdminCommands 가 꺼져 있으면 Disabled.</summary>
        public bool SendServerInfo() { return State == SessionState.InZone && Send(ZcServerInfoReq.ToBytes()); }

        /// <summary>서버 목록(Gateway 설정과 연결된 존 서버의 주소/상태)을 요청한다(읽기 전용). 결과는 LastServerList 로 온다. Gateway 의 AdminCommands 가 꺼져 있으면 Disabled.</summary>
        public bool SendServerList() { return State == SessionState.InZone && Send(GwServerListReq.ToBytes()); }

        /// <summary>마지막 서버 목록 결과(없으면 null)와 그 번호(새 결과가 올 때마다 늘어난다). 재접속하면 비운다.</summary>
        public GwServerListRes LastServerList; public int ServerListSeq;

        /// <summary>판다 전투력 미리보기를 요청한다(읽기 전용, 관리 명령 아님). 결과는 World.LastPowerPreview 로 온다.</summary>
        /// <summary>전투력 정보(출처별 전투력, 항목별 점수, 강해지는 길)를 요청한다(읽기 전용, 관리 명령 아님). 결과는 World.LastPowerInfo 로 온다.</summary>
        public bool SendPowerInfo() { return State == SessionState.InZone && Send(ZcPowerInfoReq.ToBytes()); }

        public bool SendPowerPreview() { return State == SessionState.InZone && Send(ZcPowerPreviewReq.ToBytes(PowerPreviewKind.Pets)); }

        /// <summary>우편함을 다시 받는다(우편함 창을 열 때). 응답은 ZcMailNotify 로 온다(World.Mails).</summary>
        public bool RequestMailBox() { return State == SessionState.InZone && Send(ZcMailListReq.ToBytes()); }

        /// <summary>우편 요청: 읽기/받기(mailId)/모두 받기/읽은 우편 지우기. 결과는 ZcMailRes 로 온다(World.LastMailRes).</summary>
        public bool SendMail(MailOp op, uint mailId) { return State == SessionState.InZone && Send(ZcMailReq.ToBytes(op, mailId)); }

        /// <summary>우편 보내기(관리). targetCharId 0 이면 본인에게. 서버의 AdminCommands 가 꺼져 있으면 Disabled 로 거절된다. 결과는 World.LastMailSendResult.</summary>
        public bool SendMailSend(MailKind kind, byte days, ulong targetCharId, string title, string body, System.Collections.Generic.IList<System.Collections.Generic.KeyValuePair<uint, uint>> rewards)
        { return State == SessionState.InZone && Send(ZcMailSendReq.ToBytes(kind, days, targetCharId, title, body, rewards)); }

        public bool BuySkill(uint skillId) { return State == SessionState.InZone && Send(ZcSkillBuyReq.ToBytes(skillId)); }

        /// <summary>스킬 장착을 요청한다(slot 0 = 해제). 그 칸에 다른 스킬이 있으면 서버가 자리를 바꾼다.</summary>
        public bool EquipSkill(uint skillId, byte slot) { return State == SessionState.InZone && Send(ZcSkillEquipReq.ToBytes(skillId, slot)); }
        public readonly GameViewer.Core.Logic.SkillBarOrder BarOrder = new GameViewer.Core.Logic.SkillBarOrder();
        public bool SwapSkillSlots(int i, int j)
        {
            if (!World.SkillBookKnown) return BarOrder.Swap(HeroId, Data.SkillsOf(HeroId), i, j);
            List<uint> eq = EquippedSkills();
            if (i == j || i < FixedSlots || j < FixedSlots || i >= eq.Count || j >= eq.Count || eq[i] == 0 || SlotLockLevel(j + 1) != 0) return false;     // 상점 칸(7·8)끼리만 옮긴다
            return EquipSkill(eq[i], (byte)(j + 1));        // 서버가 두 스킬의 칸을 맞바꾼다
        }

        // ------------------------------------------------------------------ 접속

        /// <summary>비동기로 접속을 시작한다. 진행은 Update() 가 이어간다.</summary>
        public void Start(long now)
        {
            State = SessionState.Connecting;
            ConnectStartedMs = now;
            StatusText = Config.Host + ":" + Config.Port + " 접속 중...";
            _connectState = 0;
            GatewayClient net = Net;
            Thread t = new Thread(delegate ()
            {
                string err;
                bool ok = net.Connect(Config.Host, Config.Port, Config.ConnectTimeoutMs, out err);
                if (net != Net) { if (ok) net.Close(); return; }        // 그 사이 새 연결로 바뀌었다
                _connectError = err;
                _connectState = ok ? 1 : 2;
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>매 프레임 호출: 수신 패킷 처리 + 월드 정리.</summary>
        public void Update(long now)
        {
            if (State == SessionState.Connecting)
            {
                if (_connectState == 1)
                {
                    if (Config.UseAccount) BeginAccount(now);
                    else
                    {
                        State = SessionState.LoggingIn; StatusText = "로그인 중...";
                        Net.Send(Build.GwLoginReq(Config.CharId));
                    }
                }
                else if (_connectState == 2)
                {
                    State = SessionState.Failed; StatusText = "접속 실패: " + _connectError;
                    World.AddLog(now, 2, StatusText);
                    ScheduleReconnect(now);
                }
            }

            // 끊김 여부는 큐를 비우기 전에 읽는다: 비운 뒤에 읽으면 그 사이 도착한 마지막 패킷이 큐에 남은 채 끊김으로 처리돼 버려진다
            bool alive = Net.Connected;
            Frame f;
            while (Net.TryDequeue(out f))
                Dispatch(f, now);

            if (SendOverride == null && !alive && (State == SessionState.LoggingIn || State == SessionState.Entering || State == SessionState.InZone || State == SessionState.Authenticating || State == SessionState.CharSelect))
            {
                State = SessionState.Disconnected;
                StatusText = "연결 끊김: " + (Net.DisconnectReason ?? "unknown");
                World.AddLog(now, 2, StatusText);
                ScheduleReconnect(now);
            }

            if (State == SessionState.InZone)
            {
                World.Ping.Expire(now);
                if (World.Ping.Due(now)) Send(Build.ZcPingReq(World.Ping.Begin(now), (ulong)now));
            }

            if (Reconnect.TryTake(now)) BeginReconnect(now);
            World.Update(now);
        }

        // ------------------------------------------------------------------ 자동 재접속

        private void ScheduleReconnect(long now)
        {
            if (!AutoReconnect || SendOverride != null) return;
            if (Reconnect.OnFailure(now))
                World.AddLog(now, 1, "재접속 " + Reconnect.Attempt + "/" + Reconnect.MaxAttempts + " 예약 (" + (Reconnect.RemainingMs(now) / 1000) + "초 후)");
            else
                World.AddLog(now, 2, "자동 재접속을 포기했습니다 - F5 로 다시 시도하세요");
        }

        /// <summary>새 소켓으로 처음부터 다시 접속한다. (이전 수신 스레드가 새 연결 상태를 덮어쓰지 않도록 클라이언트 객체를 바꾼다)</summary>
        private void BeginReconnect(long now)
        {
            GatewayClient old = Net;
            Net = new GatewayClient();
            old.Close();
            ClientSessionId = 0; LastServerList = null;
            Start(now);
            World.AddLog(now, 0, "재접속 시도 " + Reconnect.Attempt + "/" + Reconnect.MaxAttempts);
        }

        /// <summary>F5: 사용자가 직접 재접속한다 (횟수를 처음부터 다시 센다).</summary>
        public void ReconnectNow(long now)
        {
            if (SendOverride != null) return;
            Reconnect.Manual();
            BeginReconnect(now);
        }

        /// <summary>재접속 중이라 월드(마지막 화면)를 유지하고 있는가.</summary>
        public bool Reconnecting { get { return _wasInZone && State != SessionState.InZone; } }

        /// <summary>이 세션이 한 번이라도 존에 들어왔는가(캐릭터 선택으로 돌아가면 다시 false). 계정 모드의 첫 입장 전에는 월드를 그리지 않는 데 쓴다.</summary>
        public bool EverInZone { get { return _wasInZone; } }

        /// <summary>접속 진행 단계: 0 접속 1 로그인 2 입장 3 완료 (표시용).</summary>
        public int ConnectStep
        {
            get
            {
                switch (State)
                {
                    case SessionState.Connecting: return 0;
                    case SessionState.Authenticating: case SessionState.CharSelect: case SessionState.LoggingIn: return 1;
                    case SessionState.Entering: return 2;
                    case SessionState.InZone: return 3;
                    default: return -1;
                }
            }
        }

        private void Dispatch(Frame f, long now)
        {
            try
            {
                if (f.Type >= ProtocolConst.ClientRelayTypeMin)
                {
                    World.Apply(f, now);
                    return;
                }
                if (AccountPacketType.IsAccount(f.Type)) { DispatchAccount(f, now); return; }
                if (f.Type == GwServerListRes.Type) { LastServerList = GwServerListRes.Parse(f.Data); ++ServerListSeq; return; }

                switch ((GatewayPacketType)f.Type)
                {
                    case GatewayPacketType.GwLoginRes:
                    {
                        GwLoginRes r = GwLoginRes.Parse(f.Data);
                        if (!r.Success) { if (Config.UseAccount) { LoginRejected(r.Reason); break; } Fail(now, "로그인 실패: " + (r.Reason == GatewayResult.NotLoggedIn ? "이 서버는 계정 로그인이 필요합니다 (--account 로 실행하세요)" : r.Reason.ToString())); break; }
                        ClientSessionId = r.ClientSessionId;
                        State = SessionState.Entering; StatusText = "존 " + Config.ZoneId + " 입장 중...";
                        Net.Send(Build.GwEnterZoneReq(Config.ZoneId, Config.HeroId));
                        break;
                    }
                    case GatewayPacketType.GwEnterZoneRes:
                    {
                        GwEnterZoneRes r = GwEnterZoneRes.Parse(f.Data);
                        if (!r.Success) { Fail(now, "입장 실패: " + (r.Reason == GatewayResult.LevelTooLow ? "레벨이 부족합니다 (존 " + r.ZoneId + ")" : r.Reason.ToString())); break; }
                        bool again = _wasInZone;
                        World.Clear();
                        World.InitSelf(r.SpawnX, r.SpawnY, Data.ResolveHeroId(Config.HeroId), now);
                        World.PetEnabled = PetView.ShownIn(r.ZoneId);                 // 판다는 모든 존에서 보여 준다
                        World.Ping.Reset();
                        State = SessionState.InZone; StatusText = "존 " + r.ZoneId + " 입장 완료";
                        _wasInZone = true; InZoneSinceMs = now;
                        if (again) { ++ReconnectCount; World.AddLog(now, 0, "재접속 성공"); }
                        LogMapStatus(now);
                        Reconnect.Reset();
                        break;
                    }
                    case GatewayPacketType.GwZoneLostNotify:
                        Fail(now, "존 연결 끊김 (zone " + GwZoneLostNotify.Parse(f.Data).ZoneId + ")");
                        ScheduleReconnect(now);
                        break;
                    case GatewayPacketType.GwLeaveZoneRes:
                        World.AddLog(now, 0, "존 퇴장 응답");
                        break;
                    default:
                        World.UnknownPacketCount++;
                        break;
                }
            }
            catch (PacketFormatException)
            {
                World.MalformedPacketCount++;
            }
            catch (Exception e)
            {
                // 파싱은 됐지만 처리 중 예기치 못한 오류가 난 패킷 하나 때문에 타이머 틱(=창)이 죽지 않게 버리고, 처음 한 번만 로그를 남긴다
                World.MalformedPacketCount++;
                if (!_dispatchFailLogged) { _dispatchFailLogged = true; World.AddLog(now, 2, "패킷 처리 오류(type " + f.Type + "): " + e.GetType().Name + " " + e.Message); }
            }
        }
        private bool _dispatchFailLogged;

        private void Fail(long now, string text)
        {
            State = SessionState.Failed; StatusText = text;
            World.AddLog(now, 2, text);
        }

        // ------------------------------------------------------------------ 조작

        public bool CanAct { get { return State == SessionState.InZone && World.Self != null && !World.Self.Dead; } }

        /// <summary>내 현재(보간) 위치.</summary>
        public bool SelfPos(long now, out float x, out float y)
        {
            x = 0; y = 0;
            if (World.Self == null) return false;
            World.Self.PosAt(now, out x, out y);
            return true;
        }

        /// <summary>목적지로 이동 요청. 너무 잦은 호출은 무시(false).</summary>
        public bool MoveTo(float destX, float destY, long now, bool force)
        {
            if (!CanAct) return false;
            if (!force && now - _lastMoveSentMs < Config.MoveIntervalMs) return false;
            destX = Clamp(destX, Data.WorldMinX, Data.WorldMaxX);
            destY = Clamp(destY, Data.WorldMinY, Data.WorldMaxY);
            float px, py; World.Self.PosAt(now, out px, out py);
            if (!Send(Build.ZcMoveReq(px, py, destX, destY))) return false;
            _lastMoveSentMs = now;
            World.LastRequestedMoveX = destX; World.LastRequestedMoveY = destY;
            return true;
        }

        /// <summary>제자리에 멈춘다(목적지를 현재 위치로 요청).</summary>
        public bool StopMoving(long now)
        {
            float px, py;
            if (!CanAct || !SelfPos(now, out px, out py)) return false;
            return MoveTo(px, py, now, true);
        }

        public bool Attack(ulong targetId, long now)
        {
            if (!CanAct || targetId == 0) return false;
            if (now - _lastAttackSentMs < 100) return false;
            if (!Send(Build.ZcAttackReq(targetId))) return false;
            _lastAttackSentMs = now;
            return true;
        }

        /// <summary>스킬 시전 요청. 로컬 쿨다운 중이면 보내지 않는다(서버도 거부하므로 불필요한 거부 로그 방지).</summary>
        public bool UseSkill(uint skillId, ulong targetId, float x, float y, long now)
        {
            if (!CanAct) return false;
            if (SkillCooldownLeftMs(skillId, now) > 0) return false;
            if (World.Self.Casting) return false;
            if (SkillPending(now)) return false;
            if (now - _lastSkillSentMs < 100) return false;
            if (!Send(Build.ZcSkillReq(skillId, targetId, x, y))) return false;
            _lastSkillSentMs = now;
            _skillPendingUntil = now + SkillResponseWaitMs;
            return true;
        }

        /// <summary>
        /// 보낸 스킬 요청의 답(시전 시작/발동/거부/취소)이 아직 오지 않았다.
        /// 이 사이에 이동·정지 요청을 보내면 서버가 막 시작한 시전을 "이동"으로 취소하고, 같은 스킬을 또 보내면 거부 로그만 쌓인다.
        /// 시전 시간이 있는 스킬은 서버가 시전을 시작하면서 스스로 멈추므로 클라이언트가 먼저 멈출 필요도 없다.
        /// </summary>
        public bool SkillPending(long now) { return now < _skillPendingUntil; }

        public long SkillCooldownLeftMs(uint skillId, long now)
        {
            long ready;
            if (!_skillReadyAt.TryGetValue(skillId, out ready)) return 0;
            long left = ready - now;
            return left > 0 ? left : 0;
        }

        private void OnSelfSkillUsed(uint skillId, bool castStarted, long now)
        {
            SkillRow sk = Data.Skill(skillId);
            if (sk == null) return;
            _skillReadyAt[skillId] = now + sk.CooldownMs;
        }

        /// <summary>
        /// 입장할 때 이 존이 어떤 지형으로 그려지는지 로그에 남긴다. 맵 파일을 못 읽으면 조용히 옛 지형으로 그려지는데, 그러면 화면의 나무/집과
        /// 서버의 충돌(Block.json)이 서로 달라 보이지 않는 장애물에 막힌다. 그 경우를 화면에서 바로 알아보게 한다.
        /// </summary>
        private void LogMapStatus(long now)
        {
            GameData d = Data;
            if (d == null) return;
            if (d.Map != null) World.AddLog(now, 0, "맵 파일 사용: zone" + d.Terrain + ".map.json (" + d.Map.Objects.Count + "개 오브젝트)");
            else World.AddLog(now, 1, "맵 파일 없음/미사용: Maps/zone" + d.Terrain + ".map.json - 기본 지형으로 그리며 충돌과 그림이 다를 수 있다");
            for (int i = 0; i < d.Warnings.Count; ++i)
            {
                string w = d.Warnings[i];
                if (w.StartsWith("map ") || w.StartsWith("Block.json has")) World.AddLog(now, 1, "맵 경고: " + w);
            }
        }

        private bool Send(byte[] packet) { return SendOverride != null ? SendOverride(packet) : Net.Send(packet); }

        /// <summary>시험장(존 0) 지형 변경을 서버에 요청한다(치트). 존 안에 있을 때만 보낸다.</summary>
        public bool SendTerrainCheat(uint terrain) { return State == SessionState.InZone && Send(ZcTerrainReq.ToBytes(terrain)); }

        // ------------------------------------------------------------------ 오프라인(데모)

        /// <summary>서버 없이 존에 들어간 상태로 만든다. 이후 패킷은 InjectFrame 으로 넣는다.</summary>
        public void EnterOffline(float spawnX, float spawnY, string statusText, long now)
        {
            World.Clear();
            World.InitSelf(spawnX, spawnY, Data.ResolveHeroId(Config.HeroId), now);
            World.Ping.Reset();
            State = SessionState.InZone; StatusText = statusText;
            _wasInZone = true; InZoneSinceMs = now;
        }

        /// <summary>서버에서 온 것처럼 존 패킷 한 개를 월드에 적용한다.</summary>
        public void InjectFrame(Frame f, long now) { World.Apply(f, now); }

        public void Leave()
        {
            if (State == SessionState.InZone) Send(Build.GwLeaveZoneReq());
        }

        public void Dispose() { Net.Close(); }

        private static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }
}
