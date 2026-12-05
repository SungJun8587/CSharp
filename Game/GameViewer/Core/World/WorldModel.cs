//***************************************************************************
// WorldModel.cs : 서버 패킷을 받아 엔티티/연출/로그를 갱신하는 클라이언트 월드 상태 (UI 비의존).
// 한 스레드(UI/게임 루프)에서만 호출한다. 시간은 호출자가 넘기는 단조 증가 ms(now)를 쓴다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using Core.Ui;
using Core.Net;

namespace GameViewer.Core.World
{
    public sealed class WorldModel
    {
        public const int MaxLogLines = 200;

        public readonly Dictionary<ulong, Entity> Entities = new Dictionary<ulong, Entity>();
        public readonly List<ViewEffect> Effects = new List<ViewEffect>();
        public readonly List<LogLine> Log = new List<LogLine>();
        public GameData Data;

        public ulong SelfId;
        public Entity Self;

        // 통계(화면 표시용)
        public long PacketCount, UnknownPacketCount, MalformedPacketCount;
        /// <summary>서버 왕복 지연 측정(세션이 핑을 보내고, 응답은 여기서 받는다).</summary>
        public readonly PingMeter Ping = new PingMeter();
        public long DamageDealtBySelf, DamageTakenBySelf, KillsBySelf, SelfDeaths;
        public uint MyLevel = 1, MyExp, MyExpToNext;                       // 서버가 알려 준 내 레벨/경험치(레벨 표가 없는 서버면 MyExpToNext 가 0 이고 갱신되지 않는다)
        public bool MyMaxLevel;
        public uint MyCombatPower;                                         // 서버가 알려 준 내 전투력(0이면 아직 못 받음)
        public long CombatPowerRaisedMs;                                   // 전투력이 오른 시각(HUD 반짝임용, 처음 받은 값은 제외)
        public ZcHeroStatsNotify MyStats;                                  // 서버가 알려 준 내 영웅 능력치(레벨 배율 적용, 버프 제외). null 이면 아직 못 받음
        public ZcPetNotify MyPets;                                         // 서버가 알려 준 내 판다 펫 보유 현황. null 이면 아직 못 받음
        private PetPhase _petPhasePrev;                                    // 지난 프레임의 판다 공격 단계(부딪히는 순간을 한 번만 잡으려고)
        public readonly PetFollow Pet = new PetFollow();                   // 영웅을 따라다니는 내 판다의 자리와 자세
        public readonly System.Collections.Generic.Dictionary<ulong, string> PlayerNames = new System.Collections.Generic.Dictionary<ulong, string>();     // 서버가 알려 준 플레이어 이름(엔티티 ID -> 닉네임)
        public string SelfName = "";                                        // 내 캐릭터 이름(닉네임). 로그인한 세션이 정하고 존 입장(Clear)으로 지워지지 않는다. 비면 영웅 이름을 쓴다
        /// <summary>내 닉네임: 로그인 때 정한 SelfName, 없으면 서버가 알려 준 내 이름(ZcPlayerNameNotify). 둘 다 없으면 빈 문자열(영웅 이름으로 대신한다).</summary>
        public string MyNickname { get { if (!string.IsNullOrEmpty(SelfName)) return SelfName; string n; return SelfId != 0 && PlayerNames.TryGetValue(SelfId, out n) && n != null ? n : ""; } }
        public bool PetEnabled;                                            // 이 존에서 판다를 보여 주는지(PetView.ShownIn). 입장 때 세션이 정한다
        public long PetLevelUpMs = -100000, PetGainMs = -100000;           // 내 판다가 마지막으로 레벨이 오른/경험치를 얻은 시각(경험치 막대 효과)
        public long PetAttackMs = -100000;                                 // 내 판다가 마지막으로 공격한 시각
        public int MyMp, MyMaxMp;                                          // 내 MP/최대 MP (MaxMp 0 이면 MP를 쓰지 않는 영웅이라 화면에 그리지 않는다)
        public readonly Dictionary<uint, uint> Wallet = new Dictionary<uint, uint>();      // 재화 ID -> 보유량
        /// <summary>서버가 알려 준 내 영웅의 보유 스킬(스킬 ID -> 장착 칸 1~6, 0이면 장착 안 함). SkillBookKnown 이 false 면 서버가 알려 준 적이 없다(데모 등).</summary>
        public readonly Dictionary<uint, byte> SkillSlots = new Dictionary<uint, byte>();
        public bool SkillBookKnown;
        // 상점: 서버가 알려 준 오늘 남은 구매 수(한도가 있는 상품)와 산 패키지의 받은 보상 마스크. 결과 통지는 받을 때마다 *Seq 가 오른다
        public readonly Dictionary<uint, uint> ShopLeft = new Dictionary<uint, uint>();            // 상품 ID -> 오늘 더 살 수 있는 묶음 수
        public readonly Dictionary<uint, uint> PackageMasks = new Dictionary<uint, uint>();        // 산 패키지 ID -> 받은 보상 마스크(보상 번호 n 은 n-1 번 비트)
        public readonly List<AttendanceEntry> Attendance = new List<AttendanceEntry>();      // 출석 기록(이벤트별 누적 일수와 마지막 출석한 날)
        public uint AttendanceToday; public bool AttendanceKnown;            // 서버의 오늘(KST 일 번호), 현황을 받은 적이 있는가
        public ZcAttendanceRes LastAttendanceRes; public int AttendanceSeq;  // 마지막 출석 결과와 그 번호
        public readonly List<GrowthEntry> Growth = new List<GrowthEntry>();          // 성장 이벤트 기록(이벤트별 시작일, 누적 접속일, 받은 보상 표시)
        public readonly byte[] EnhanceLevels = new byte[ZcEnhanceNotify.Slots], EnhanceStreaks = new byte[ZcEnhanceNotify.Slots]; public bool EnhanceKnown;     // 부위별 강화 레벨/연속 실패(서버가 알려 준 뒤 EnhanceKnown)
        public ZcEnhanceRes LastEnhanceRes; public int EnhanceSeq;           // 마지막 강화 결과와 그 번호
        public ZcUpgradeRes LastUpgradeRes; public int UpgradeSeq;           // 마지막 승급 결과와 그 번호
        public uint GrowthToday; public bool GrowthKnown;                   // 서버의 오늘(KST 일 번호), 현황을 받은 적이 있는가
        public ZcGrowthRes LastGrowthRes; public int GrowthSeq;             // 마지막 받기 결과와 그 번호
        public bool ShopStateKnown;                                         // 상점 상태 통지를 받은 적이 있는가
        public ZcShopBuyRes LastShopBuy; public int ShopBuySeq;             // 마지막 상품 구매 결과
        public ZcPackageRes LastPackageRes; public int PackageSeq;          // 마지막 패키지 결과
        public uint MyCombatPowerFrom; public int CombatPowerDelta; public long CombatPowerChangedMs, CombatPowerDeltaMs;   // 전투력 변화 연출: 숫자 세어 올리기의 시작 값/시각, 누적 변화량과 마지막 변화 시각
        public ZcPowerPreviewRes LastPowerPreview; public ZcPowerInfoRes LastPowerInfo; public int PowerPreviewDirty;      // 판다 전투력 미리보기 결과와, 다시 물어야 하는 변화 번호(전투력/판다 현황이 바뀔 때마다 오른다)
        public ZcServerInfoRes LastServerInfo; public int ServerInfoSeq;      // 마지막 서버 설정 보기 결과와 그 번호(관리 창의 서버 설정 탭)
        public ZcCombatSimRes LastCombatSim; public int CombatSimSeq;      // 마지막 전투력 시험 결과와 그 번호(관리 창의 전투력 탭)
        public byte LastAdminOp, LastAdminResult; public long LastAdminValue, LastAdminMs; public int AdminSeq;      // 마지막 관리 명령 결과(관리 창이 보여 준다). AdminSeq 는 결과를 받을 때마다 오른다
        // 우편: 서버가 알려 준 우편함 전체(MailVersion 은 통지를 받을 때마다 오른다)와 마지막 요청/보내기 결과(*Seq 는 결과를 받을 때마다 오른다)
        public readonly List<MailEntry> Mails = new List<MailEntry>();
        public uint MailNow; public int MailVersion; public bool MailKnown;
        public ZcMailRes LastMailRes; public int MailResSeq;
        public byte LastMailSendResult; public uint LastMailSendId; public int MailSendSeq;
        // 퀘스트: 서버가 알려 준 현황(QuestVersion 은 현황 전체나 진행 한 줄을 받을 때마다 오른다)과, 서버가 스스로 알린 일/요청 결과의 대기열(QuestNotices 는 퀘스트 창구가 비운다)
        public readonly List<QuestEntry> QuestActive = new List<QuestEntry>();
        public readonly HashSet<ushort> QuestDone = new HashSet<ushort>();
        public int QuestVersion; public bool QuestKnown;
        public readonly Queue<ZcQuestRes> QuestNotices = new Queue<ZcQuestRes>();
        public const int MaxQuestNotices = 32;
        public readonly System.Collections.Generic.Dictionary<ulong, byte> PlayerRanks = new System.Collections.Generic.Dictionary<ulong, byte>();      // 플레이어 엔티티 ID -> 계급(이름 통지로 안다)
        public readonly byte[] MyEquip = new byte[ZcEquipNotify.Slots], MyEquipOwned = new byte[ZcEquipNotify.Slots];     // 내 장비 현황(서버가 알려 준 뒤 EquipKnown): 부위별 입은 단계 / 갖고 있는 단계 비트
        public bool EquipKnown; public int EquipSeq;
        public readonly Queue<ZcEquipGainNotify> EquipGains = new Queue<ZcEquipGainNotify>();      // 처치 보상으로 얻은 장비(장착 제안 창이 꺼내 간다). 쌓이기만 하지 않게 MaxEquipGains 를 넘으면 오래된 것부터 버린다
        public const int MaxEquipGains = 16;
        public ZcEquipWearRes LastEquipWear; public int EquipWearSeq;
        public byte MyAccKind, MyAccTier; public readonly byte[] MyAccOwned = new byte[ZcAccessoryNotify.Kinds];      // 내 장신구 현황(서버가 알려 준 뒤 AccessoryKnown): 낀 종류/단계(0 = 안 낌), 종류별 갖고 있는 단계 비트
        public bool AccessoryKnown; public int AccessorySeq;
        public ZcAccessoryWearRes LastAccessoryWear; public int AccessoryWearSeq;
        public byte MyRank; public uint MyMerit; public bool RankKnown;     // 내 계급/공적치(서버가 알려 준 뒤 RankKnown)
        public ZcRankPromoteRes LastPromote; public int PromoteSeq;         // 마지막 진급 결과와 그 번호
        /// <summary>닉네임 앞에 그릴 계급 번호. 그리지 않으면 -1: 계급 기능이 꺼져 있으면(뷰어에 계급표가 없고 서버도 내 계급을 알려 주지 않았으면) 그리지 않고, 내 계급은 서버가 알려 준 뒤에만 그린다.
        /// 서버는 계급 기능이 켜져 있을 때만 내 계급을 알려 주므로, 뷰어의 GameData 에 Rank.json 이 없어도 그 통지가 오면 휘장이 나온다.</summary>
        public int RankIconOf(Entity e, bool tableLoaded) { return !(tableLoaded || RankKnown) || (e.Id == SelfId && !RankKnown) ? -1 : RankOf(e); }
        public byte RankOf(Entity e) { byte r; if (e == null || !e.IsPlayer) return 0; if (e.Id == SelfId) return MyRank; return PlayerRanks.TryGetValue(e.Id, out r) ? r : (byte)0; }
        public ZcNpcGiftRes LastNpcGift; public int NpcGiftSeq;             // 마지막 NPC 선물 결과와 그 번호(받을 때마다 오른다)
        public byte LastPetOp, LastPetResult; public long LastPetOpMs;      // 마지막 판다 구매/장착 결과(창에 사유를 보여 준다)
        /// <summary>서버가 알려 준 내 가방(아이템 ID -> 수량). 입장 때 전체를, 줍거나 쓸 때마다 그 아이템을 갱신한다. ItemsKnown 이 false 면 받은 적이 없다.</summary>
        public readonly Dictionary<uint, uint> Items = new Dictionary<uint, uint>();
        public bool ItemsKnown;
        public byte BagStep;                                                    // 서버가 알려 준 가방 확장 단계(칸 수 = BagRules.SlotsAt)
        public ZcTeleportRes LastTeleport; public int TeleportSeq;               // 마지막 순간이동 결과와 그 번호(받을 때마다 오른다)
        public ZcBagExpandRes LastBagExpand; public int BagExpandSeq;           // 마지막 가방 확장 결과와 그 번호(받을 때마다 오른다)
        private readonly Dictionary<uint, uint> _itemGroup = new Dictionary<uint, uint>();      // 아이템 ID -> 재사용 대기 그룹(사용 결과로 알게 된 것)
        private readonly Dictionary<ulong, long> _itemReadyMs = new Dictionary<ulong, long>();  // 대기 키 -> 다시 쓸 수 있는 시각
        public byte LastItemResult; public uint LastItemId; public long LastItemMs;             // 마지막 사용 결과(화면 표시용)
        public uint ShopSlot7Level, ShopSlot8Level;        // 상점 칸 7, 8 이 열리는 레벨(서버가 알려 준다)
        public byte LastSkillOp, LastSkillResult; public uint LastSkillOpId; public long LastSkillOpMs;     // 마지막 구매/장착 결과(창에 사유를 보여 준다)
        /// <summary>서버가 알려 준 시험장 지형(치트로 바뀐 값). 화면이 읽어 반영하고 0 으로 되돌린다.</summary>
        public uint ServerTerrain;

        public uint Gold { get { uint v; return Wallet.TryGetValue(ZcCurrencyNotify.Gold, out v) ? v : 0u; } }
        /// <summary>서버가 기본 공격의 예비 동작을 알릴 때 쓰는 가상 스킬 ID 대역(서버 MonsterSystem.BasicAttackSkillIdBase 와 같다). 표에 없는 ID.</summary>
        public const uint BasicAttackSkillIdBase = 90000;
        public const int LevelUpDurMs = 3200;                                 // 레벨 업 연출 길이
        public long LevelUpMs = -100000;                                      // 마지막 레벨 업 시각(화면 효과용)
        public readonly KillStreak Streak = new KillStreak();
        public readonly ComboCounter Combo = new ComboCounter();            // 내가 연속으로 때린 횟수
        public readonly long[] PotionUseMs = { -100000, -100000 };           // 체력/마나 물약을 마지막으로 쓴 시각(구슬 출렁임용)
        public readonly long[] PotionAutoMs = { -100000, -100000 };          // 그 가운데 자동으로 쓴 시각(칸의 AUTO 표식용)
        public long RescueMs = -100000; public float RescueLevel;            // 저체력(긴장도)에서 회복으로 벗어난 시각과 벗어나기 전 긴장도
        private uint _autoUseId; private long _autoUseMs;
        private long _potionSumFrom = -100000; private int _potionSum; private bool _potionHot;     // 마지막 물약 사용 뒤 들어온 회복 합계(지속 회복이 끝날 때 한 번에 보여 준다)
        public long ImpactMs = -100000; public float ImpactPower;          // 보스 범위 스킬이 터진 시각과 세기(충격 번쩍임용)
        public long BossHitMs = -100000; public float BossHitRatio;       // 보스에게 내가 마지막으로 맞은 시각과 최대 체력 대비 피해 비율(할퀸 자국용)
        public long SelfHitMs = -100000; public float SelfHitRatio;        // 내가 마지막으로 맞은 시각과 최대 체력 대비 피해 비율(피격 화면 효과용)
        public long HitStopStartMs = -100000; public int HitStopMs;          // 큰 타격 때 화면이 아주 잠깐 멈추는 구간
        private readonly HashSet<ulong> _bossWarned = new HashSet<ulong>();      // 이미 경고를 낸 보스(죽으면 빠져서 다시 나오면 또 경고)
        public long TotalDeaths, TotalRespawns, TotalDamageEvents;
        public float LastCorrectX, LastCorrectY;
        public float LastRequestedMoveX, LastRequestedMoveY;
        public long LastCorrectMs = -100000;
        public long ShakeStartMs = -100000; public int ShakeMs; public float ShakeAmp;      // 화면 흔들림 (px)
        public CorrectPosReason LastCorrectReason;
        private long _lastCorrectionLogMs = -100000;
        private CorrectPosReason _lastCorrectionLogReason;

        /// <summary>내가 스킬을 쓴 것이 확인되면 호출된다(쿨다운 표시용). 인자: skillId, castStartedNow(시전 시작이면 true), now.</summary>
        public event Action<uint, bool, long> SelfSkillUsed;

        /// <summary>내 스킬 요청에 대한 서버의 답이 왔다(시전 시작/발동/투사체 발사/거부/취소). 요청이 처리 중인 동안 다른 요청을 보내지 않기 위한 신호다.</summary>
        public event Action<long> SelfSkillResponded;

        private readonly Dictionary<uint, ViewEffect> _projectiles = new Dictionary<uint, ViewEffect>();
        private readonly Dictionary<ulong, long> _lastSkillMs = new Dictionary<ulong, long>();

        public WorldModel(GameData data, ulong selfId)
        {
            Data = data ?? new GameData();
            SelfId = selfId;
        }

        // ------------------------------------------------------------------ 외부 API

        /// <summary>존 입장 응답(스폰 위치) 이후 내 엔티티를 만든다. 곧 ZcSpawnNotify 가 오면 서버 값으로 덮인다.</summary>
        public void InitSelf(float x, float y, uint heroId, long now)
        {
            Entity e = new Entity();
            e.Id = SelfId; e.Type = (byte)EntityType.Player; e.TemplateId = heroId;
            e.X = x; e.Y = y; e.DestX = x; e.DestY = y;
            HeroRow h = Data.Hero(heroId);
            if (h != null) { e.MaxHp = h.MaxHp; e.Hp = h.MaxHp; e.Speed = (float)h.Speed; MyMaxMp = h.MaxMp; MyMp = h.MaxMp; }
            Entities[SelfId] = e;
            Self = e;
            AddLog(now, 0, "입장: 스폰 (" + x.ToString("0.0") + ", " + y.ToString("0.0") + ")");
        }

        public const long CpCountUpMs = 700, CpDeltaShowMs = 2600, CpDeltaChainMs = 2000;

        /// <summary>
        /// 전투력 통지를 받는다. 처음 받은 값은 연출 없이 그대로 두고, 이후 값이 바뀌면 숫자를 세어 올리고(DisplayedCombatPower) 변화량을 보인다(CombatPowerDelta).
        /// 변화가 연달아 오면(레벨 업 뒤 판다 보정 등) 한 덩어리로 합친다. 오른 경우만 반짝임(CombatPowerRaisedMs)을 켠다.
        /// </summary>
        private void OnCombatPower(uint cp, long now)
        {
            if (MyCombatPower != 0 && cp != MyCombatPower)
            {
                MyCombatPowerFrom = DisplayedCombatPower(now);
                long d = (long)cp - MyCombatPower;
                bool chain = CombatPowerDeltaMs > 0 && now - CombatPowerDeltaMs < CpDeltaChainMs;
                CombatPowerDelta = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, (chain ? CombatPowerDelta : 0L) + d));
                CombatPowerDeltaMs = now; CombatPowerChangedMs = now;
                if (cp > MyCombatPower) CombatPowerRaisedMs = now;
                ++PowerPreviewDirty;
            }
            else { MyCombatPowerFrom = cp; CombatPowerChangedMs = 0; }
            MyCombatPower = cp;
        }

        /// <summary>HUD 에 보일 전투력: 값이 바뀐 뒤 CpCountUpMs 동안 이전 값에서 새 값까지 빠르게 시작해 천천히 닿는다.</summary>
        public uint DisplayedCombatPower(long now)
        {
            if (CombatPowerChangedMs <= 0 || MyCombatPower == 0) return MyCombatPower;
            double t = (now - CombatPowerChangedMs) / (double)CpCountUpMs;
            if (t >= 1.0) return MyCombatPower;
            if (t < 0.0) t = 0.0;
            double e = 1.0 - Math.Pow(1.0 - t, 3.0);
            return (uint)Math.Round(MyCombatPowerFrom + ((double)MyCombatPower - MyCombatPowerFrom) * e);
        }

        /// <summary>전투력 변화량 표시가 아직 보여야 하는 동안의 변화량. 끝났거나 0 이면 0.</summary>
        public int CombatPowerDeltaShown(long now) { return CombatPowerDeltaMs > 0 && now - CombatPowerDeltaMs < CpDeltaShowMs ? CombatPowerDelta : 0; }

        public void Clear()
        {
            Entities.Clear(); _bossWarned.Clear(); PlayerNames.Clear(); PlayerRanks.Clear(); MyRank = 0; MyMerit = 0; RankKnown = false; Array.Clear(MyEquip, 0, MyEquip.Length); Array.Clear(MyEquipOwned, 0, MyEquipOwned.Length); EquipKnown = false; MyAccKind = 0; MyAccTier = 0; Array.Clear(MyAccOwned, 0, MyAccOwned.Length); AccessoryKnown = false; LastAccessoryWear = null; EquipGains.Clear(); LastEquipWear = null; LastPromote = null; Effects.Clear(); _projectiles.Clear(); _lastSkillMs.Clear(); Self = null;
            Array.Clear(EnhanceLevels, 0, EnhanceLevels.Length); Array.Clear(EnhanceStreaks, 0, EnhanceStreaks.Length); EnhanceKnown = false; LastEnhanceRes = null; LastUpgradeRes = null; EnhanceSeq = 0; UpgradeSeq = 0; MyLevel = 1; MyExp = 0; MyExpToNext = 0; MyMaxLevel = false; MyCombatPower = 0; CombatPowerRaisedMs = 0; MyCombatPowerFrom = 0; CombatPowerDelta = 0; CombatPowerChangedMs = 0; CombatPowerDeltaMs = 0; LastPowerPreview = null; LastPowerInfo = null; ++PowerPreviewDirty; LastCombatSim = null; LastServerInfo = null; CombatSimSeq = 0; MyStats = null; MyMp = 0; MyMaxMp = 0; Wallet.Clear(); ServerTerrain = 0; MyPets = null; LastNpcGift = null; LastPetOp = 0; LastPetResult = 0; LastPetOpMs = 0; LastAdminOp = 0; LastAdminResult = 0; LastAdminValue = 0; LastAdminMs = 0; AdminSeq = 0; ShopLeft.Clear(); PackageMasks.Clear(); ShopStateKnown = false; Attendance.Clear(); Growth.Clear(); GrowthToday = 0; GrowthKnown = false; LastGrowthRes = null; GrowthSeq = 0; AttendanceToday = 0; AttendanceKnown = false; LastAttendanceRes = null; Mails.Clear(); MailNow = 0; MailVersion = 0; MailKnown = false; LastMailRes = null; MailResSeq = 0; LastMailSendResult = 0; LastMailSendId = 0; MailSendSeq = 0; QuestActive.Clear(); QuestDone.Clear(); QuestVersion = 0; QuestKnown = false; QuestNotices.Clear(); LastShopBuy = null; ShopBuySeq = 0; LastPackageRes = null; PackageSeq = 0; Pet.Reset(); _petPhasePrev = PetPhase.None; PetEnabled = false; PetAttackMs = -100000; PetLevelUpMs = -100000; PetGainMs = -100000;
            Items.Clear(); BagStep = 0; LastBagExpand = null; LastTeleport = null; ++ItemsVersion; _gainEvents.Clear(); _coinEvents.Clear(); _coinSoundGained = 0; _lastKillMs = -100000; _pickupBlock.Clear(); Toasts.Clear(); ItemFlies.Clear(); ItemsKnown = false; _itemGroup.Clear(); _itemReadyMs.Clear(); LastItemResult = 0; LastItemId = 0; LastItemMs = 0;
            SkillSlots.Clear(); SkillBookKnown = false; ShopSlot7Level = 0; ShopSlot8Level = 0; LastSkillOp = 0; LastSkillResult = 0; LastSkillOpId = 0; LastSkillOpMs = 0;
        }

        private void OnQuestNotify(ZcQuestNotify n)
        {
            QuestActive.Clear(); QuestActive.AddRange(n.Active);
            QuestDone.Clear(); foreach (ushort id in n.Done) QuestDone.Add(id);
            QuestKnown = true; ++QuestVersion;
        }

        private void OnQuestProgress(ZcQuestProgress p)
        {
            if (p.ObjectiveNo < 1 || p.ObjectiveNo > QuestLimits.MaxObjectives) return;
            foreach (QuestEntry e in QuestActive)
                if (e.QuestId == p.QuestId) { e.Value[p.ObjectiveNo - 1] = p.Value; ++QuestVersion; return; }        // 목록에 없는 퀘스트의 진행은 이어서 올 현황 전체가 바로잡는다
        }

        public void AddLog(long now, int level, string text) { AddLog(now, level, text, LogCat.System, true); }

        public void AddLog(long now, int level, string text, LogCat cat, bool feed)
        {
            LogLine l = new LogLine(); l.Ms = now; l.Level = level; l.Text = text; l.Cat = cat; l.Feed = feed;
            Log.Add(l);
            if (Log.Count > MaxLogLines) Log.RemoveRange(0, Log.Count - MaxLogLines);
        }

        /// <summary>타격감 세기 설정(0..1.5). 히트 스톱 길이에 곱한다.</summary>
        public float HitStopScale = 1f;

        /// <summary>큰 타격의 순간 화면을 잠깐 얼린다. 더 긴 정지가 진행 중이면 덮어쓰지 않는다.</summary>
        public void HitStop(long now, int ms)
        {
            ms = (int)Math.Round(ms * Math.Max(0f, HitStopScale));
            if (ms <= 0) return;
            if (now < HitStopStartMs + HitStopMs && HitStopStartMs + HitStopMs >= now + ms) return;
            HitStopStartMs = now; HitStopMs = ms;
        }

        /// <summary>화면을 그릴 때 쓸 시각. 히트 스톱 중에는 정지가 시작된 시각에 머문다(패킷 처리는 실제 시각으로 계속된다).</summary>
        public long RenderTime(long now)
        {
            return now >= HitStopStartMs && now < HitStopStartMs + HitStopMs ? HitStopStartMs : now;
        }

        /// <summary>화면 흔들림을 건다. 더 센 흔들림이 진행 중이면 덮어쓰지 않는다.</summary>
        public void Shake(long now, int ms, float amp)
        {
            if (amp < ShakeAmp * Math.Max(0f, 1f - (now - ShakeStartMs) / (float)Math.Max(1, ShakeMs))) return;
            ShakeStartMs = now; ShakeMs = ms; ShakeAmp = amp;
        }

        /// <summary>now 시각의 흔들림 변위(px). 시간이 지날수록 줄어든다.</summary>
        public void ShakeOffset(long now, out float dx, out float dy)
        {
            dx = 0; dy = 0;
            long age = now - ShakeStartMs;
            if (age < 0 || age >= ShakeMs) return;
            float k = 1f - age / (float)ShakeMs;
            float a = ShakeAmp * k * k;
            dx = (float)Math.Sin(age * 0.09) * a; dy = (float)Math.Cos(age * 0.13) * a * 0.7f;
        }

        /// <summary>체력이 바뀐 뒤 호출: 보스 페이즈가 올라갔으면 알린다. 부활/사망은 처음 페이즈로 되돌린다.</summary>
        private void UpdateBossPhase(Entity e, long now, bool reset)
        {
            if (e.Boss == null) return;
            int p = e.Boss.PhaseFor(e.Hp, e.MaxHp);
            if (reset) { e.BossPhase = e.Dead ? 1 : p; return; }
            if (p <= e.BossPhase) return;
            e.BossPhase = p; e.PhaseChangedMs = now;
            float x, y; e.PosAt(now, out x, out y);
            ViewEffect b = NewFx(EffectKind.Banner, now, 2400, x, y);
            b.Text = e.Boss.Name + " - " + p + "페이즈"; b.EntityId = e.Id; b.Value = p;
            AddLog(now, 0, e.Boss.Name + " " + p + "페이즈 돌입");
            Shake(now, 600, 8f);
        }

        /// <summary>보스 경고: 붉은 경보 배너(Variant 1)와 화면 흔들림.</summary>
        private void WarnBoss(Entity e, long now, string text, int durMs)
        {
            float x, y; e.PosAt(now, out x, out y);
            ViewEffect b = NewFx(EffectKind.Banner, now, durMs, x, y);
            b.Text = text; b.EntityId = e.Id; b.Variant = 1;
            AddLog(now, 1, text);
            Shake(now, 500, 5f);
        }

        public Entity Find(ulong id)
        {
            Entity e; return Entities.TryGetValue(id, out e) ? e : null;
        }

        public string NameOf(Entity e)
        {
            if (e == null) return "?";
            if (e.IsMonster) return Data.MonsterName(e.TemplateId);
            if (e.IsPlayer)
            {
                if (e.Id == SelfId) return "나(" + Data.HeroName(e.TemplateId) + ")";
                string nick; return PlayerNames.TryGetValue(e.Id, out nick) && nick.Length != 0 ? nick : Data.HeroName(e.TemplateId) + "#" + e.Id;
            }
            if (e.IsItem) return ItemName(e.TemplateId) + (e.MaxHp > 1 ? " x" + e.MaxHp : "");      // 지면 아이템: templateId=아이템 ID, MaxHp=수량
            return "#" + e.Id;
        }

        /// <summary>시간 경과에 따른 정리(만료 연출 제거, 지난 상태 효과 제거). 매 프레임 호출.</summary>
        public void Update(long now)
        {
            UpdatePet(now);
            Toasts.Update(now);
            for (int i = ItemFlies.Count - 1; i >= 0; --i) if (now - ItemFlies[i].StartMs > GameViewer.Core.Logic.ItemFly.LifeMs) ItemFlies.RemoveAt(i);
            foreach (KeyValuePair<ulong, Entity> kv in Entities)
            {
                Entity e = kv.Value;
                if (e.Dead || e.MaxHp <= 0) { e.GhostHp = e.Hp; continue; }
                if (e.GhostHp < e.Hp) e.GhostHp = e.Hp;
                else if (e.GhostHp > e.Hp && now - e.HitFlashMs > 450)
                {
                    long dt = now - e.GhostSinceMs; if (dt < 0 || dt > 100) dt = 16;
                    e.GhostHp = Math.Max(e.Hp, e.GhostHp - e.MaxHp * 0.35f * dt / 1000f);
                }
                e.GhostSinceMs = now;
            }
            for (int i = Effects.Count - 1; i >= 0; --i)
            {
                ViewEffect fx = Effects[i];
                if (fx.Expired(now))
                {
                    if (fx.Kind == EffectKind.Projectile) _projectiles.Remove(fx.ProjectileId);
                    Effects.RemoveAt(i);
                }
            }
            // 해제 알림이 유실돼도 화면에 영원히 남지 않도록 만료 1초 뒤에 지운다.
            List<uint> stale = null;
            foreach (KeyValuePair<ulong, Entity> kv in Entities)
            {
                Entity e = kv.Value;
                if (e.Statuses.Count == 0) continue;
                stale = null;
                foreach (KeyValuePair<uint, StatusInstance> s in e.Statuses)
                    if (now > s.Value.ExpireMs + 1000) { if (stale == null) stale = new List<uint>(); stale.Add(s.Key); }
                if (stale != null) foreach (uint id in stale) e.Statuses.Remove(id);
            }
        }

        // ------------------------------------------------------------------ 상점 통지

        private void OnAttendanceState(ZcAttendanceNotify n)
        {
            Attendance.Clear(); Attendance.AddRange(n.Entries); AttendanceToday = n.Today; AttendanceKnown = true;
        }

        private void OnAttendanceRes(ZcAttendanceRes r) { LastAttendanceRes = r; ++AttendanceSeq; }

        private void OnGrowthState(ZcGrowthNotify n) { Growth.Clear(); Growth.AddRange(n.Entries); GrowthToday = n.Today; GrowthKnown = true; }

        private void OnGrowthRes(ZcGrowthRes r) { LastGrowthRes = r; ++GrowthSeq; }
        private void OnEnhanceState(ZcEnhanceNotify n) { Array.Copy(n.Levels, EnhanceLevels, ZcEnhanceNotify.Slots); Array.Copy(n.Streaks, EnhanceStreaks, ZcEnhanceNotify.Slots); EnhanceKnown = true; }

        private void OnShopState(ZcShopStateNotify n)
        {
            ShopLeft.Clear(); PackageMasks.Clear();
            foreach (KeyValuePair<uint, uint> kv in n.Limits) ShopLeft[kv.Key] = kv.Value;
            foreach (KeyValuePair<uint, uint> kv in n.Packages) PackageMasks[kv.Key] = kv.Value;
            ShopStateKnown = true;
        }

        private void OnShopBuy(ZcShopBuyRes r)
        {
            LastShopBuy = r; ++ShopBuySeq;
            if (r.DailyLeft != uint.MaxValue) ShopLeft[r.ProductId] = r.DailyLeft;      // 실패해도 서버가 알려 준 남은 수가 정답이다
        }

        /// <summary>패키지 결과가 알려 주는 소유 상태를 반영한다. 구매는 성공/이미 산 경우, 보상 받기는 소유 확인을 통과한 모든 결과(받음/레벨 부족/가방 부족/이미 받음 ...)에서 산 것이다. 사지 않았다는 답은 지운다.</summary>
        private void OnPackageRes(ZcPackageRes r)
        {
            LastPackageRes = r; ++PackageSeq;
            bool buy = r.Op == (byte)PackageOp.Buy;
            if (buy) { if (r.Result == (byte)PackageResult.Ok || r.Result == (byte)PackageResult.AlreadyOwned) PackageMasks[r.PackageId] = r.ClaimedMask; }
            else if (r.Result == (byte)PackageResult.NotOwned) PackageMasks.Remove(r.PackageId);
            else if (r.Result != (byte)PackageResult.Unknown && r.Result != (byte)PackageResult.Dead) PackageMasks[r.PackageId] = r.ClaimedMask;
        }

        // ------------------------------------------------------------------ 패킷 적용

        /// <summary>존 패킷(2001~) 한 개를 적용한다. 알 수 없거나 깨진 패킷은 세고 무시한다.</summary>
        public void Apply(Frame f, long now)
        {
            ++PacketCount;
            try
            {
                if (f.Type == ZcPlayerNameNotify.Type) { ZcPlayerNameNotify nn = ZcPlayerNameNotify.Parse(f.Data); PlayerNames[nn.EntityId] = nn.Name; PlayerRanks[nn.EntityId] = nn.Rank; return; }
                if (f.Type == ZcEquipNotify.Type) { ZcEquipNotify en = ZcEquipNotify.Parse(f.Data); Array.Copy(en.Worn, MyEquip, ZcEquipNotify.Slots); Array.Copy(en.Owned, MyEquipOwned, ZcEquipNotify.Slots); EquipKnown = true; ++EquipSeq; return; }
                if (f.Type == ZcEquipGainNotify.Type)
                {
                    ZcEquipGainNotify g = ZcEquipGainNotify.Parse(f.Data);
                    if (g.Slot >= ZcEquipNotify.Slots || g.Tier < 1) return;
                    while (EquipGains.Count >= MaxEquipGains) EquipGains.Dequeue();
                    EquipGains.Enqueue(g);
                    AddLog(now, 0, "장비 획득: " + GameViewer.Core.Ui.EquipNames.ItemName(g.Slot, g.Tier));
                    return;
                }
                if (f.Type == ZcEquipWearRes.Type) { LastEquipWear = ZcEquipWearRes.Parse(f.Data); ++EquipWearSeq; if (LastEquipWear.Result != 0) AddLog(now, 1, "장비를 바꾸지 못했습니다: " + ZcEquipWearRes.Text(LastEquipWear.Result)); return; }
                if (f.Type == ZcAccessoryNotify.Type) { ZcAccessoryNotify an = ZcAccessoryNotify.Parse(f.Data); MyAccKind = an.Kind; MyAccTier = an.Tier; Array.Copy(an.Owned, MyAccOwned, ZcAccessoryNotify.Kinds); AccessoryKnown = true; ++AccessorySeq; return; }
                if (f.Type == ZcAccessoryGainNotify.Type)
                {
                    ZcAccessoryGainNotify ag = ZcAccessoryGainNotify.Parse(f.Data);
                    if (ag.Kind >= ZcAccessoryNotify.Kinds || ag.Tier < 1) return;
                    AddLog(now, 0, "장신구 획득: " + GameViewer.Core.Ui.AccessoryNames.ItemName(ag.Kind, ag.Tier));
                    return;
                }
                if (f.Type == ZcAccessoryWearRes.Type) { LastAccessoryWear = ZcAccessoryWearRes.Parse(f.Data); ++AccessoryWearSeq; if (LastAccessoryWear.Result != 0) AddLog(now, 1, "장신구를 바꾸지 못했습니다: " + ZcAccessoryWearRes.Text(LastAccessoryWear.Result)); return; }
                if (f.Type == ZcRankNotify.Type) { ZcRankNotify rk = ZcRankNotify.Parse(f.Data); if (rk.Rank != MyRank) ++PowerPreviewDirty; MyRank = rk.Rank; MyMerit = rk.Merit; RankKnown = true; return; }
                if (f.Type == ZcRankPromoteRes.Type) { LastPromote = ZcRankPromoteRes.Parse(f.Data); ++PromoteSeq; if (LastPromote.Result != 0) AddLog(now, 1, "진급하지 못했습니다: " + ZcRankPromoteRes.Text(LastPromote.Result)); else AddLog(now, 0, "진급했습니다: " + Data.RankName(LastPromote.Rank)); return; }
                if (f.Type == ZcExpNotify.Type) { OnExp(ZcExpNotify.Parse(f.Data), now); return; }
                if (f.Type == ZcCurrencyNotify.Type) { OnCurrency(ZcCurrencyNotify.Parse(f.Data), now); return; }
                if (f.Type == ZcSkillBookNotify.Type) { OnSkillBook(ZcSkillBookNotify.Parse(f.Data)); return; }
                if (f.Type == ZcCombatPowerNotify.Type) { OnCombatPower(ZcCombatPowerNotify.Parse(f.Data).CombatPower, now); return; }
                if (f.Type == ZcHeroStatsNotify.Type) { MyStats = ZcHeroStatsNotify.Parse(f.Data); return; }
                if (f.Type == ZcPetResNotify.Type) { ZcPetResNotify pr = ZcPetResNotify.Parse(f.Data); LastPetOp = pr.Op; LastPetResult = pr.Result; LastPetOpMs = now; if (pr.Result != 0) AddLog(now, 1, (pr.Op == ZcPetResNotify.OpBuy ? "판다 구매 실패: " : "판다 장착 실패: ") + ZcPetResNotify.Text(pr.Result)); return; }
                if (f.Type == ZcAttendanceNotify.Type) { OnAttendanceState(ZcAttendanceNotify.Parse(f.Data)); return; }
                if (f.Type == ZcAttendanceRes.Type) { OnAttendanceRes(ZcAttendanceRes.Parse(f.Data)); return; }
                if (f.Type == ZcGrowthNotify.Type) { OnGrowthState(ZcGrowthNotify.Parse(f.Data)); return; }
                if (f.Type == ZcGrowthRes.Type) { OnGrowthRes(ZcGrowthRes.Parse(f.Data)); return; }
                if (f.Type == ZcEnhanceNotify.Type) { OnEnhanceState(ZcEnhanceNotify.Parse(f.Data)); return; }
                if (f.Type == ZcEnhanceRes.Type) { LastEnhanceRes = ZcEnhanceRes.Parse(f.Data); ++EnhanceSeq; return; }
                if (f.Type == ZcUpgradeRes.Type) { LastUpgradeRes = ZcUpgradeRes.Parse(f.Data); ++UpgradeSeq; return; }
                if (f.Type == ZcShopStateNotify.Type) { OnShopState(ZcShopStateNotify.Parse(f.Data)); return; }
                if (f.Type == ZcShopBuyRes.Type) { OnShopBuy(ZcShopBuyRes.Parse(f.Data)); return; }
                if (f.Type == ZcBagExpandRes.Type) { OnBagExpand(ZcBagExpandRes.Parse(f.Data)); return; }
                if (f.Type == ZcTeleportRes.Type) { LastTeleport = ZcTeleportRes.Parse(f.Data); ++TeleportSeq; return; }
                if (f.Type == ZcPackageRes.Type) { OnPackageRes(ZcPackageRes.Parse(f.Data)); return; }
                if (f.Type == ZcMailNotify.Type) { ZcMailNotify mn = ZcMailNotify.Parse(f.Data); Mails.Clear(); Mails.AddRange(mn.Mails); MailNow = mn.Now; MailKnown = true; ++MailVersion; return; }
                if (f.Type == ZcMailRes.Type) { LastMailRes = ZcMailRes.Parse(f.Data); ++MailResSeq; return; }
                if (f.Type == ZcMailSendRes.Type) { ZcMailSendRes ms = ZcMailSendRes.Parse(f.Data); LastMailSendResult = ms.Result; LastMailSendId = ms.MailId; ++MailSendSeq; return; }
                if (f.Type == ZcQuestNotify.Type) { OnQuestNotify(ZcQuestNotify.Parse(f.Data)); return; }
                if (f.Type == ZcQuestProgress.Type) { OnQuestProgress(ZcQuestProgress.Parse(f.Data)); return; }
                if (f.Type == ZcQuestRes.Type) { if (QuestNotices.Count >= MaxQuestNotices) QuestNotices.Dequeue(); QuestNotices.Enqueue(ZcQuestRes.Parse(f.Data)); return; }
                if (f.Type == ZcServerInfoRes.Type) { LastServerInfo = ZcServerInfoRes.Parse(f.Data); ++ServerInfoSeq; return; }
                if (f.Type == ZcCombatSimRes.Type) { LastCombatSim = ZcCombatSimRes.Parse(f.Data); ++CombatSimSeq; return; }
                if (f.Type == ZcAdminRes.Type) { ZcAdminRes ar = ZcAdminRes.Parse(f.Data); LastAdminOp = ar.Op; LastAdminResult = ar.Result; LastAdminValue = ar.Value; LastAdminMs = now; ++AdminSeq; return; }
                if (f.Type == ZcPetNotify.Type) { MyPets = ZcPetNotify.Parse(f.Data); ++PowerPreviewDirty; return; }
                if (f.Type == ZcPowerPreviewRes.Type) { LastPowerPreview = ZcPowerPreviewRes.Parse(f.Data); return; }
                if (f.Type == ZcPowerInfoRes.Type) { LastPowerInfo = ZcPowerInfoRes.Parse(f.Data); return; }
                if (f.Type == ZcNpcGiftRes.Type) { LastNpcGift = ZcNpcGiftRes.Parse(f.Data); ++NpcGiftSeq; if (LastNpcGift.Result != 0) AddLog(now, 1, "선물을 받지 못했습니다: " + ZcNpcGiftRes.Text(LastNpcGift.Result)); else AddLog(now, 0, "판다를 맡았습니다"); return; }
                if (f.Type == ZcPetAttackNotify.Type) { OnPetAttack(ZcPetAttackNotify.Parse(f.Data), now); return; }
                if (f.Type == ZcPetFeedNotify.Type) { OnPetFeed(ZcPetFeedNotify.Parse(f.Data), now); return; }
                if (f.Type == ZcSkillOpResNotify.Type) { OnSkillOp(ZcSkillOpResNotify.Parse(f.Data), now); return; }
                if (f.Type == ZcInventoryNotify.Type) { OnInventory(ZcInventoryNotify.Parse(f.Data)); return; }
                if (f.Type == ZcItemUseResNotify.Type) { OnItemUse(ZcItemUseResNotify.Parse(f.Data), now); return; }
                if (f.Type == ZcTerrainNotify.Type) { ServerTerrain = ZcTerrainNotify.Parse(f.Data).Terrain; return; }
                switch ((ZonePacketType)f.Type)
                {
                    case ZonePacketType.ZcSpawnNotify: OnSpawn(ZcSpawnNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcDespawnNotify: OnDespawn(ZcDespawnNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcMoveNotify: OnMove(ZcMoveNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcStopNotify: OnStop(ZcStopNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcCorrectPosNotify: OnCorrect(ZcCorrectPosNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcDamageNotify: OnDamage(ZcDamageNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcDeathNotify: OnDeath(ZcDeathNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcRespawnNotify: OnRespawn(ZcRespawnNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcHealNotify: OnHeal(ZcHealNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcItemGainNotify: OnItemGain(ZcItemGainNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcPickupRejectNotify: OnPickupReject(ZcPickupRejectNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcAttackRejectNotify: OnAttackReject(ZcAttackRejectNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcSkillNotify: OnSkill(ZcSkillNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcSkillRejectNotify: OnSkillReject(ZcSkillRejectNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcSkillCastNotify: OnSkillCast(ZcSkillCastNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcSkillCancelNotify: OnSkillCancel(ZcSkillCancelNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcProjectileNotify: OnProjectile(ZcProjectileNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcSkillImpactNotify: OnImpact(ZcSkillImpactNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcStatusNotify: OnStatus(ZcStatusNotify.Parse(f.Data), now); break;
                    case ZonePacketType.ZcStatNotify: { ZcStatNotify st = ZcStatNotify.Parse(f.Data); MyMp = st.Mp; MyMaxMp = st.MaxMp; break; }
                    case ZonePacketType.ZcPongNotify: Ping.OnPong(ZcPongNotify.Parse(f.Data).Seq, now); break;
                    default: ++UnknownPacketCount; break;
                }
            }
            catch (PacketFormatException)
            {
                ++MalformedPacketCount;
            }
        }

        /// <summary>판다를 이 프레임의 영웅 상태로 갱신한다. 이 존에서 보이지 않거나, 장착한 판다가 없거나, 영웅이 없으면 판다를 치운다.</summary>
        private void UpdatePet(long now)
        {
            if (!PetEnabled || Self == null || MyPets == null || MyPets.Equipped == 0) { if (Pet.Active) Pet.Reset(); return; }
            float x, y; Self.PosAt(now, out x, out y);
            float walked;
            Pet.Update(now, x, y, Self.FaceX, Self.FaceY, Self.WalkingAt(now, out walked) ? Self.Speed : 0f, Self.Dead);
            PetPhase ph = Pet.Look.Phase;
            if (ph == PetPhase.Bump && _petPhasePrev != PetPhase.Bump) Shake(now, 220, 3.2f);       // 쿵: 부딪히는 순간 화면이 짧게 흔들린다(설정의 흔들림 줄이기를 따른다)
            _petPhasePrev = ph;
        }

        /// <summary>내 판다의 공격 연출. 다른 플레이어의 판다는 그리지 않으므로(이 버전은 내 판다만) 무시한다. 대상이 이미 사라졌어도 무시한다.</summary>
        private void OnPetAttack(ZcPetAttackNotify p, long now)
        {
            if (p.OwnerId != SelfId || !PetEnabled) return;
            Entity t = Find(p.TargetId);
            if (t == null) return;
            float x, y; t.PosAt(now, out x, out y);
            if (Pet.OnAttack(now, x, y)) PetAttackMs = now;
        }

        /// <summary>판다가 대나무를 먹어 경험치를 얻었다: 레벨이 오르면 알리고, 보유 현황의 경험치를 맞춘다(다음 ZcPetNotify 가 오면 서버 값으로 덮인다).</summary>
        private void OnPetFeed(ZcPetFeedNotify p, long now)
        {
            if (MyPets != null)
                for (int i = 0; i < MyPets.Count; ++i)
                    if (MyPets.Tiers[i] == p.Tier) { MyPets.Levels[i] = (byte)Math.Min(255, (int)p.Level); MyPets.Exps[i] = p.Exp; MyPets.ExpToNexts[i] = p.ExpToNext; break; }
            PetGainMs = now; if (p.LevelUp) PetLevelUpMs = now;
            if (p.LevelUp) AddLog(now, 1, "판다 레벨 업! Lv " + p.Level);
            else AddLog(now, 0, "판다 경험치 +" + p.Gained);
        }

        private void OnExp(ZcExpNotify p, long now)
        {
            MyLevel = p.Level; MyExp = p.Exp; MyExpToNext = p.ExpToNext; MyMaxLevel = p.MaxLevel;
            if (p.LevelUp)
            {
                LevelUpMs = now; AddLog(now, 1, "레벨 업! Lv " + p.Level);
                if (Self != null)
                {
                    float x, y; Self.PosAt(now, out x, out y);
                    ViewEffect lv = NewFx(EffectKind.LevelUp, now, LevelUpDurMs, x, y);
                    lv.EntityId = Self.Id; lv.Value = (int)p.Level; lv.Text = "LEVEL UP!";
                }
            }
            else if (p.Gained > 0) AddLog(now, 0, "경험치 +" + p.Gained);
        }

        private void OnSkillBook(ZcSkillBookNotify p)
        {
            SkillSlots.Clear();
            for (int i = 0; i < p.SkillIds.Length; ++i) SkillSlots[p.SkillIds[i]] = p.Slots[i];
            ShopSlot7Level = p.ShopSlot7Level; ShopSlot8Level = p.ShopSlot8Level;
            SkillBookKnown = true;
        }

        /// <summary>그 아이템의 보유 수량(서버가 알려 준 값). 모르면 0.</summary>
        public uint ItemCount(uint itemId) { uint c; return Items.TryGetValue(itemId, out c) ? c : 0u; }

        /// <summary>그 아이템을 다시 쓸 수 있을 때까지 남은 시간(ms). 쓸 수 있으면 0. 그룹은 한 번 사용해 본 뒤에야 알 수 있다.</summary>
        public long ItemCooldownLeftMs(uint itemId, long now)
        {
            long ready;
            return _itemReadyMs.TryGetValue(ItemCooldownKey(itemId), out ready) && ready > now ? ready - now : 0L;
        }

        private ulong ItemCooldownKey(uint itemId) { uint g; return _itemGroup.TryGetValue(itemId, out g) && g != 0 ? g : 0x100000000UL | itemId; }

        private void OnBagExpand(ZcBagExpandRes r)
        {
            LastBagExpand = r; ++BagExpandSeq;
            BagStep = (byte)BagRules.Clamp(r.Step); ++ItemsVersion;            // 결과가 알려 준 단계가 정답이다(가방 창이 칸 수를 다시 맞춘다)
        }

        private void OnInventory(ZcInventoryNotify p)
        {
            BagStep = (byte)BagRules.Clamp(p.BagStep);
            Items.Clear();
            for (int i = 0; i < p.ItemIds.Length; ++i) if (p.Counts[i] > 0) Items[p.ItemIds[i]] = p.Counts[i];
            ItemsKnown = true; ++ItemsVersion;
        }

        /// <summary>획득 알림(오른쪽에 쌓이는 줄)과 줍기 연출(바닥 -> 내 쪽으로 빨려 듦).</summary>
        public readonly GameViewer.Core.Logic.ItemToasts Toasts = new GameViewer.Core.Logic.ItemToasts();
        public readonly List<GameViewer.Core.Logic.ItemFly> ItemFlies = new List<GameViewer.Core.Logic.ItemFly>();
        private int _pickupSoundGrade = -1;
        private float _lastKillX, _lastKillY;
        private long _lastKillMs = -100000;
        private uint _coinSoundGained;
        private readonly List<GameViewer.Core.Logic.CoinEvent> _coinEvents = new List<GameViewer.Core.Logic.CoinEvent>();

        /// <summary>새로 얻은 재화(골드 등)를 넘겨주고 비운다(코인이 튀어 올라 지갑으로 날아가는 연출용).</summary>
        public void TakeCoinEvents(List<GameViewer.Core.Logic.CoinEvent> into)
        {
            for (int i = 0; i < _coinEvents.Count; ++i) into.Add(_coinEvents[i]);
            _coinEvents.Clear();
        }

        /// <summary>새로 재화를 얻었으면 그 중 가장 큰 획득량을 돌려주고 비운다(효과음용). 없으면 false.</summary>
        public bool TakeCoinSound(out uint gained)
        {
            gained = _coinSoundGained; _coinSoundGained = 0;
            return gained > 0;
        }

        /// <summary>가방/보유 목록이 바뀔 때마다 오른다(가방 창이 다시 맞춘다).</summary>
        public int ItemsVersion { get; private set; }

        private readonly List<uint> _gainEvents = new List<uint>();
        /// <summary>새로 얻은 아이템 ID 들을 넘겨주고 비운다(획득 알림에서 가방으로 날아가는 연출용).</summary>
        public void TakeGainEvents(List<uint> into)
        {
            for (int i = 0; i < _gainEvents.Count; ++i) into.Add(_gainEvents[i]);
            _gainEvents.Clear();
        }

        /// <summary>새로 얻은 아이템이 있으면 그 중 가장 높은 등급을 돌려주고 비운다(효과음용). 없으면 false.</summary>
        public bool TakePickupSound(out int grade)
        {
            grade = _pickupSoundGrade; _pickupSoundGrade = -1;
            return grade >= 0;
        }

        private readonly Dictionary<ulong, long> _pickupBlock = new Dictionary<ulong, long>();
        private long _pickupLogMs = -100000;

        /// <summary>이 지면 아이템은 서버가 거부한 직후라 한동안 다시 줍기를 요청하지 않는다(소유권 시간, 이미 사라짐, 가방 가득).</summary>
        public bool PickupBlocked(ulong entityId, long now)
        {
            long until;
            return _pickupBlock.TryGetValue(entityId, out until) && until > now;
        }

        private void OnPickupReject(ZcPickupRejectNotify p, long now)
        {
            string text = null;
            switch (p.Reason)
            {
                case PickupRejectReason.OutOfRange: return;                       // 걸어가는 중이면 곧 닿는다. 다시 시도하면 된다
                case PickupRejectReason.Dead: return;
                case PickupRejectReason.NotOwner: _pickupBlock[p.EntityId] = now + 3000; text = "처치한 사람이 먼저 주울 수 있는 아이템입니다"; break;
                case PickupRejectReason.InventoryFull: _pickupBlock[p.EntityId] = now + 8000; text = "가방이 가득 차서 주울 수 없습니다"; break;
                default: _pickupBlock[p.EntityId] = long.MaxValue; break;        // 이미 누가 주웠거나, 줍지 못하는 아이템(판다 먹이): 그 아이템이 사라질 때까지 다시 요청하지 않는다. 조용히 넘어간다
            }
            if (text != null && now - _pickupLogMs > 2500) { _pickupLogMs = now; AddLog(now, 1, text); }
        }

        private void OnItemGain(ZcItemGainNotify p, long now)
        {
            if (p.Total > 0) Items[p.ItemId] = p.Total; else Items.Remove(p.ItemId);
            ++ItemsVersion;
            if (_gainEvents.Count < 32) _gainEvents.Add(p.ItemId);
            AddLog(now, 0, ItemName(p.ItemId) + " +" + p.Count, LogCat.System, true);
            Toasts.Add(p.ItemId, p.Count, now);
            GameViewer.Core.Ui.ItemInfo info = ItemInfoOf(p.ItemId);
            int grade = info != null ? info.Grade : 0;
            if (grade > _pickupSoundGrade) _pickupSoundGrade = grade;
            for (int i = ItemFlies.Count - 1; i >= 0; --i)          // 방금 사라진 같은 아이템 = 내가 주운 것
            {
                GameViewer.Core.Logic.ItemFly f = ItemFlies[i];
                if (f.ItemId == p.ItemId && !f.Mine && now - f.StartMs <= GameViewer.Core.Logic.ItemFly.ResolveMs) { f.Mine = true; break; }
            }
        }

        /// <summary>자동 물약이 곧 쓸 아이템을 알려 둔다. 그 사용 결과가 Ok 로 오면 "자동 사용"으로 표시한다.</summary>
        public void MarkAutoUse(uint itemId, long now) { _autoUseId = itemId; _autoUseMs = now; }

        private void OnItemUse(ZcItemUseResNotify p, long now)
        {
            LastItemResult = p.Result; LastItemId = p.ItemId; LastItemMs = now;
            if (p.Remaining > 0) Items[p.ItemId] = p.Remaining; else Items.Remove(p.ItemId);
            ++ItemsVersion;
            if (p.CooldownGroup != 0 || p.CooldownMs != 0) _itemGroup[p.ItemId] = p.CooldownGroup;
            if (p.Result == ItemUseResult.Ok || p.Result == ItemUseResult.Cooldown) _itemReadyMs[ItemCooldownKey(p.ItemId)] = now + p.CooldownMs;
            if (p.Result != ItemUseResult.Ok) AddLog(now, 1, ItemName(p.ItemId) + ": " + ItemUseResult.Text(p.Result));
            else if (GameViewer.Core.Logic.PotionFx.IsPotion(p.ItemId) && Self != null && !Self.Dead) OnPotionUsed(p.ItemId, now);
        }

        /// <summary>물약 사용이 받아들여졌다: 연출 효과를 만들고, 구슬/칸 연출이 읽을 시각을 적어 둔다.</summary>
        private void OnPotionUsed(uint id, long now)
        {
            bool hp = GameViewer.Core.Logic.PotionFx.IsHp(id), auto = _autoUseId == id && now - _autoUseMs < 2000;
            int k = hp ? 0 : 1;
            PotionUseMs[k] = now; if (auto) PotionAutoMs[k] = now;
            _autoUseId = 0;
            _potionSumFrom = now; _potionSum = 0; _potionHot = GameViewer.Core.Logic.PotionFx.HotMs(id) > 0;
            float x, y; Self.PosAt(now, out x, out y);
            ViewEffect fx = NewFx(EffectKind.Potion, now, GameViewer.Core.Logic.PotionFx.EffectMs(id), x, y);
            fx.EntityId = SelfId; fx.Value = (int)id; fx.Variant = auto ? 1 : 0;
        }

        /// <summary>아이템 정의(이름/등급/종류). 정의가 없으면 null.</summary>
        public static GameViewer.Core.Ui.ItemInfo ItemInfoOf(uint id)
        {
            if (_names == null) _names = GameViewer.Core.Ui.ItemCatalog.Demo();
            return _names.Get(id);
        }

        private static GameViewer.Core.Ui.ItemCatalog _names;

        /// <summary>데이터 표로 채운 아이템 이름표를 쓰도록 바꾼다(서버 접속마다 부른다). 안 부르면 시험용 목록만 쓴다.</summary>
        public static void UseCatalog(GameViewer.Core.Ui.ItemCatalog c) { _names = c; }

        private static string ItemName(uint id)
        {
            if (_names == null) _names = GameViewer.Core.Ui.ItemCatalog.Demo();
            GameViewer.Core.Ui.ItemInfo i = _names.Get(id);
            return i != null ? i.Name : "아이템#" + id;
        }

        private void OnSkillOp(ZcSkillOpResNotify p, long now)
        {
            LastSkillOp = p.Op; LastSkillResult = p.Result; LastSkillOpId = p.SkillId; LastSkillOpMs = now;
            if (p.Result != SkillOpResult.Ok) AddLog(now, 1, (p.Op == ZcSkillOpResNotify.OpBuy ? "스킬 구매 실패: " : "스킬 장착 실패: ") + SkillOpResult.Text(p.Result));
        }

        private void OnCurrency(ZcCurrencyNotify p, long now)
        {
            Wallet[p.CurrencyId] = p.Amount;
            if (p.Gained > 0)
            {
                // 출발점: 방금 내가 처치한 몬스터의 자리(처치 통지가 먼저 오므로 짧은 시간 안이면 그곳), 아니면 내 위치
                float cx, cy;
                if (now - _lastKillMs <= 1500) { cx = _lastKillX; cy = _lastKillY; }
                else if (Self != null) Self.PosAt(now, out cx, out cy);
                else { cx = 0f; cy = 0f; }
                if (_coinEvents.Count < 32) _coinEvents.Add(new GameViewer.Core.Logic.CoinEvent { CurrencyId = p.CurrencyId, Gained = p.Gained, X = cx, Y = cy, Ms = now });
                if (p.Gained > _coinSoundGained) _coinSoundGained = p.Gained;
            }
            if (p.Gained > 0) AddLog(now, 0, GameViewer.Core.Ui.UiWallet.Name(p.CurrencyId) + " +" + p.Gained.ToString("N0"));
        }

        private void OnSpawn(ZcSpawnNotify p, long now)
        {
            Entity e;
            if (!Entities.TryGetValue(p.EntityId, out e)) { e = new Entity(); e.Id = p.EntityId; Entities[p.EntityId] = e; }
            e.Type = p.EntityType; e.TemplateId = p.TemplateId;
            e.X = p.PosX; e.Y = p.PosY; e.DestX = p.DestX; e.DestY = p.DestY; e.Speed = p.Speed;
            e.Moving = p.Moving; e.MoveStartMs = now;
            e.Hp = p.Hp; e.MaxHp = p.MaxHp; e.Dead = p.Dead;
            e.Boss = e.IsMonster ? Data.BossOf(e.TemplateId) : null;
            e.GhostHp = e.Hp;
            if (e.IsItem && e.AppearMs < 0) e.AppearMs = now;          // 지면 아이템: 떨어지는 연출의 시작
            UpdateBossPhase(e, now, true);
            if (e.Boss != null && !e.Dead && _bossWarned.Add(e.Id)) { e.AppearMs = now; WarnBoss(e, now, "경고  " + e.Boss.Name + " 출현!", 2800); }
            if (p.Dead && e.DeadAtMs == 0) e.DeadAtMs = now;
            if (p.Moving) e.Face(p.DestX, p.DestY, now);
            if (p.EntityId == SelfId) Self = e;
        }

        private void OnDespawn(ZcDespawnNotify p, long now)
        {
            Entity gone;
            if (Entities.TryGetValue(p.EntityId, out gone) && gone.IsItem && Self != null && !Self.Dead)
            {
                float sx, sy, ix, iy; Self.PosAt(now, out sx, out sy); gone.PosAt(now, out ix, out iy);
                float dx = ix - sx, dy = iy - sy;
                if (dx * dx + dy * dy <= 100f)          // 내 근처에서 사라진 아이템: 내가 주웠는지는 곧 오는 획득 통지로 정한다
                    ItemFlies.Add(new ItemFly { ItemId = gone.TemplateId, Count = (uint)System.Math.Max(0, gone.MaxHp), X = ix, Y = iy, StartMs = now });
            }
            Entities.Remove(p.EntityId); _bossWarned.Remove(p.EntityId);
            _pickupBlock.Remove(p.EntityId);            // 사라진 아이템의 거부 기록을 비운다(쌓이지 않게)
            DropTelegraphs(p.EntityId);
            if (p.EntityId == SelfId) Self = null;
        }

        private void OnMove(ZcMoveNotify p, long now)
        {
            Entity e = Find(p.EntityId);
            if (e == null) return;
            e.X = p.StartX; e.Y = p.StartY; e.DestX = p.DestX; e.DestY = p.DestY; e.Speed = p.Speed;
            e.Moving = true; e.MoveStartMs = now;
            e.Face(p.DestX, p.DestY, now);
        }

        private void OnStop(ZcStopNotify p, long now)
        {
            Entity e = Find(p.EntityId);
            if (e == null) return;
            e.StopAt(p.PosX, p.PosY);
            e.MoveStartMs = now;
        }

        private void OnCorrect(ZcCorrectPosNotify p, long now)
        {
            LastCorrectX = p.PosX; LastCorrectY = p.PosY; LastCorrectMs = now; LastCorrectReason = p.Reason;
            if (Self != null) { Self.StopAt(p.PosX, p.PosY); Self.MoveStartMs = now; }
            if (p.Reason != _lastCorrectionLogReason || now - _lastCorrectionLogMs >= 2000)
            {
                _lastCorrectionLogMs = now; _lastCorrectionLogReason = p.Reason;
                AddLog(now, 1, $"위치 보정: {p.Reason} ({p.PosX:F2}, {p.PosY:F2}) → ({LastRequestedMoveX:F2}, {LastRequestedMoveY:F2})");
            }
        }

        private void OnDamage(ZcDamageNotify p, long now)
        {
            Entity target = Find(p.TargetId);
            Entity attacker = p.AttackerId != 0 ? Find(p.AttackerId) : null;
            int dmg = p.Damage < 0 ? 0 : p.Damage;
            ++TotalDamageEvents;

            float tx = 0, ty = 0;
            if (target != null)
            {
                target.Hp = p.Hp < 0 ? 0 : p.Hp; target.MaxHp = p.MaxHp;
                target.HitFlashMs = now;
                SetHitDir(target, attacker, now);
                target.HitPower = target.MaxHp > 0 ? Math.Max(0.2f, Math.Min(1f, 0.2f + 0.8f * dmg / (0.15f * target.MaxHp))) : 0.4f;       // 최대 체력의 15% 이상이면 최대
                if (p.TargetId == SelfId && attacker != null && attacker.Boss != null && dmg > 0)                                          // 보스에게 맞으면 더 크게 밀리고 흔들린다
                {
                    float ratio = target.MaxHp > 0 ? dmg / (float)target.MaxHp : 0f;
                    target.HitPower = Math.Max(target.HitPower, 0.85f);
                    Shake(now, 320, GameViewer.Core.Logic.BossFx.HitShake(ratio));
                    BossHitMs = now; BossHitRatio = ratio;
                }
                UpdateBossPhase(target, now, false);
                bool big = target.MaxHp > 0 && dmg * 100 >= target.MaxHp * 12;
                if (p.TargetId == SelfId && big) { Shake(now, 260, 4f); HitStop(now, 70); }
                else if (p.AttackerId == SelfId && big) { Shake(now, 150, 2.5f); HitStop(now, 45); }      // 내가 큰 타격을 줄 때 손맛
                else if (p.AttackerId == SelfId && target.Boss != null && dmg > 0) HitStop(now, 22);
                target.PosAt(now, out tx, out ty);
            }
            else if (attacker != null) attacker.PosAt(now, out tx, out ty);

            if (p.TargetId == SelfId) { DamageTakenBySelf += dmg; if (dmg > 0 && target != null && target.MaxHp > 0) { SelfHitMs = now; SelfHitRatio = Math.Min(1f, dmg / (float)target.MaxHp); } }
            if (p.AttackerId == SelfId) DamageDealtBySelf += dmg;
            if (dmg > 0 && p.AttackerId == SelfId && target != null && p.TargetId != SelfId) Combo.Hit(now, dmg);
            if (dmg > 0 && target != null && (p.AttackerId == SelfId || p.TargetId == SelfId))
            {
                string who = p.AttackerId == 0 ? "지속 피해" : (p.AttackerId == SelfId ? "나" : NameOf(attacker));
                AddLog(now, 0, who + " -> " + (p.TargetId == SelfId ? "나" : NameOf(target)) + "  " + dmg + " 피해  (남은 " + target.Hp + "/" + target.MaxHp + ")", LogCat.Combat, false);
            }

            if (target != null)
            {
                int variant = p.AttackerId == 0 ? 1 : (p.TargetId == SelfId ? 2 : (p.AttackerId == SelfId ? 3 : 0));
                ViewEffect d = NewFx(EffectKind.Damage, now, 900, tx, ty);
                d.Value = dmg; d.Variant = variant; d.EntityId = p.TargetId;
                bool heavyHit = target.MaxHp > 0 && dmg * 100 >= target.MaxHp * 12;
                ViewEffect s = NewFx(EffectKind.Spark, now, heavyHit ? 480 : 360, tx, ty);
                s.EntityId = p.TargetId; s.TargetId = p.AttackerId; s.Value = dmg; s.Variant = heavyHit ? 1 : 0;
            }

            if (attacker != null && target != null)
            {
                attacker.FaceAim(tx, ty, now);
                long lastSkill;
                bool fromSkill = _lastSkillMs.TryGetValue(p.AttackerId, out lastSkill) && now - lastSkill < 400;
                // 스킬의 동작은 시전/발사 알림 때 이미 시작했다. 적중 알림(투사체는 한참 뒤)으로 다시 시작하지 않는다.
                if (!fromSkill) attacker.AttackAnimMs = now;
                if (!fromSkill)
                {
                    float ax, ay; attacker.PosAt(now, out ax, out ay);
                    float dx = tx - ax, dy = ty - ay;
                    bool ranged = dx * dx + dy * dy > 4.0f * 4.0f;
                    attacker.AttackKind = (byte)(ranged ? 2 : 0);
                    ViewEffect t = NewFx(ranged ? EffectKind.Tracer : EffectKind.Slash, now, ranged ? 260 : 320, tx, ty);
                    t.EntityId = p.AttackerId;
                }
            }
        }

        /// <summary>피격 방향(공격자 -> 피격자)을 기록한다. 공격자를 모르면(지속 피해 등) 0 으로 두어 반동 없이 번쩍임만 보인다.</summary>
        private static void SetHitDir(Entity target, Entity attacker, long now)
        {
            target.HitDirX = 0; target.HitDirY = 0;
            if (attacker == null || attacker == target) return;
            float ax, ay, tx, ty; attacker.PosAt(now, out ax, out ay); target.PosAt(now, out tx, out ty);
            float dx = tx - ax, dy = ty - ay, l = (float)Math.Sqrt(dx * dx + dy * dy);
            if (l > 0.01f) { target.HitDirX = dx / l; target.HitDirY = dy / l; }
        }

        private void OnDeath(ZcDeathNotify p, long now)
        {
            Entity e = Find(p.EntityId);
            if (e == null) return;
            float x, y; e.PosAt(now, out x, out y);
            e.StopAt(x, y);
            ++TotalDeaths;
            e.Hp = 0; e.Dead = true; e.DeadAtMs = now;
            UpdateBossPhase(e, now, true);
            if (e.Boss != null) { _bossWarned.Remove(e.Id); Shake(now, 900, 9f); HitStop(now, 160); NewFx(EffectKind.BossDeath, now, GameViewer.Core.Logic.BossFx.DeathMs, x, y).EntityId = e.Id; AddLog(now, 0, e.Boss.Name + " 처치", LogCat.Combat, true); _bossWarned.Remove(e.Id); }
            e.Statuses.Clear();                 // 사망 시 해제 알림은 오지 않으므로 여기서 비운다
            EndCast(e);
            NewFx(EffectKind.DeathPuff, now, 700, x, y).EntityId = e.Id;
            if (p.EntityId == SelfId) { ++SelfDeaths; Streak.Reset(); Combo.Reset(); AddLog(now, 1, "사망", LogCat.Combat, true); }
            else if (p.KillerId == SelfId)
            {
                ++KillsBySelf; AddLog(now, 0, NameOf(e) + " 처치", LogCat.Combat, true);
                _lastKillX = x; _lastKillY = y; _lastKillMs = now;
                int n = Streak.Register(now);
                if (n >= 2) { ViewEffect st = NewFx(EffectKind.Streak, now, 1900, x, y); st.Value = n; st.Text = KillStreak.Title(n); }
            }
        }

        private void OnRespawn(ZcRespawnNotify p, long now)
        {
            Entity e = Find(p.EntityId);
            if (e == null) return;
            e.StopAt(p.PosX, p.PosY); e.MoveStartMs = now;
            ++TotalRespawns;
            e.Hp = p.Hp; e.MaxHp = p.MaxHp; e.Dead = false; e.DeadAtMs = 0; e.GhostHp = e.Hp;
            UpdateBossPhase(e, now, true);
            e.InvulnUntilMs = p.InvulnerableMs > 0 ? now + p.InvulnerableMs : 0;
            NewFx(EffectKind.RespawnRing, now, 800, p.PosX, p.PosY);
            if (e.Boss != null && _bossWarned.Add(e.Id)) WarnBoss(e, now, "경고  " + e.Boss.Name + " 재출현!", 2800);
            if (p.EntityId == SelfId) AddLog(now, 0, "부활 (무적 " + p.InvulnerableMs + "ms)");
        }

        private void OnHeal(ZcHealNotify p, long now)
        {
            Entity e = Find(p.EntityId);
            if (e == null) return;
            float lvBefore = p.EntityId == SelfId ? GameViewer.Core.Logic.Tension.Level(e.Hp, e.MaxHp) : 0f;
            e.Hp = p.Hp; e.MaxHp = p.MaxHp;
            if (e.GhostHp < e.Hp) e.GhostHp = e.Hp;
            if (p.EntityId == SelfId)
            {
                if (now - _potionSumFrom < 12000 && p.Amount > 0) _potionSum += p.Amount;
                float lvAfter = GameViewer.Core.Logic.Tension.Level(e.Hp, e.MaxHp);
                if (GameViewer.Core.Logic.PotionFx.IsRescue(lvBefore, lvAfter)) { RescueMs = now; RescueLevel = lvBefore; }
            }
            float x, y; e.PosAt(now, out x, out y);
            ViewEffect fx = NewFx(EffectKind.Heal, now, 900, x, y);
            fx.Value = p.Amount < 0 ? 0 : p.Amount; fx.EntityId = p.EntityId;
        }

        private void OnAttackReject(ZcAttackRejectNotify p, long now)
        {
            AddLog(now, 1, "공격 거부: " + p.Reason);
        }

        private void OnSkillReject(ZcSkillRejectNotify p, long now)
        {
            if (SelfSkillResponded != null) SelfSkillResponded(now);
            AddLog(now, 1, "스킬 거부(" + Data.SkillName(p.SkillId) + "): " + p.Reason);
        }

        private void OnSkillCast(ZcSkillCastNotify p, long now)
        {
            Entity c = Find(p.CasterId);
            if (c == null) return;
            EndCast(c);
            c.CastSkillId = p.SkillId; c.CastStartMs = now; c.CastTimeMs = p.CastTimeMs;
            c.CastTargetId = p.TargetId; c.CastX = p.X; c.CastY = p.Y;
            c.FaceAim(p.X, p.Y, now);

            SkillRow sk = Data.Skill(p.SkillId);
            if (sk != null && sk.IsBurst)
            {
                ViewEffect t = NewFx(EffectKind.Telegraph, now, (int)p.CastTimeMs + 300, p.X, p.Y);
                t.Radius = (float)sk.Radius; t.EntityId = p.CasterId; t.SkillId = p.SkillId;
            }
            if (p.CasterId == SelfId && SelfSkillResponded != null) SelfSkillResponded(now);
            if (p.CasterId == SelfId && SelfSkillUsed != null) SelfSkillUsed(p.SkillId, true, now);
        }

        private void OnSkillCancel(ZcSkillCancelNotify p, long now)
        {
            Entity c = Find(p.CasterId);
            if (c != null) EndCast(c);
            if (p.CasterId == SelfId) AddLog(now, 1, "시전 취소(" + Data.SkillName(p.SkillId) + "): " + p.Reason);
            if (p.CasterId == SelfId && SelfSkillResponded != null) SelfSkillResponded(now);
        }

        private void OnSkill(ZcSkillNotify p, long now)
        {
            Entity c = Find(p.CasterId);
            if (p.SkillId >= BasicAttackSkillIdBase)
            {
                // 예비 동작이 끝나고 기본 공격이 들어가는 순간. 스킬 연출(베기 궤적 등)은 없고 몬스터의 기본 공격 동작만 시작한다.
                if (c != null) { EndCast(c); c.AttackAnimMs = now; c.AttackKind = 0; c.FaceAim(p.X, p.Y, now); }
                return;
            }
            _lastSkillMs[p.CasterId] = now;
            if (c != null)
            {
                EndCast(c);
                c.AttackAnimMs = now; c.AttackKind = 1;
                c.FaceAim(p.X, p.Y, now);
            }
            SkillRow sk = Data.Skill(p.SkillId);
            SkillFxInfo fxi = SkillFxTable.For(Data, p.SkillId);
            if (sk != null && sk.IsBurst)
            {
                ViewEffect r = NewFx(EffectKind.Ring, now, fxi.BurstMs > 0 ? fxi.BurstMs : 450, p.X, p.Y);
                r.Radius = (float)sk.Radius; r.SkillId = p.SkillId; r.EntityId = p.CasterId;
                if (c != null && c.Boss != null)
                {
                    r.DurMs = Math.Max(r.DurMs, 1100);                                                                    // 보스의 범위 스킬 폭발은 균열이 오래 남는다
                    bool inside = false; if (Self != null && !Self.Dead) { float mx, my; Self.PosAt(now, out mx, out my); inside = GameViewer.Core.Logic.BossFx.InZone(mx, my, p.X, p.Y, (float)sk.Radius); }
                    Shake(now, inside ? 700 : 450, GameViewer.Core.Logic.BossFx.ImpactShake((float)sk.Radius, inside));
                    int hs = GameViewer.Core.Logic.BossFx.ImpactHitStop(inside); if (hs > 0) HitStop(now, hs);
                    ImpactMs = now; ImpactPower = GameViewer.Core.Logic.BossFx.ImpactPower(inside);
                }
                ShakeForSkill(fxi, c, p.X, p.Y, now);
            }
            else
            {
                // 베기 계열은 짧게, 범위형 양식(치유/충격파 등)을 단일 대상 형태로 쓰는 스킬은 그 양식의 길이만큼 남긴다.
                bool burst = fxi.BurstMs > 0;
                ViewEffect s = NewFx(EffectKind.Slash, now, burst ? fxi.BurstMs : (fxi.Style == SkillFxStyle.Blade || fxi.Style == SkillFxStyle.Pierce || fxi.Style == SkillFxStyle.Lance ? 460 : 260), p.X, p.Y);
                s.EntityId = p.CasterId; s.SkillId = p.SkillId; s.Variant = 1;
                if (burst) s.Radius = sk != null && sk.Radius > 0 ? (float)sk.Radius : 3.5f;
                if (sk != null && sk.IsAimed)
                {
                    // 부채꼴/직선: 시전자에서 (p.X, p.Y) 방향으로 사거리만큼. Value=사거리*100, X2=부채꼴 각도(도), Y2=직선 폭(반경)
                    s.DurMs = Math.Max(s.DurMs, 520); s.Radius = 0f;
                    s.Value = (int)Math.Round(sk.Range * 100.0); s.X2 = sk.IsCone ? (float)(sk.Angle > 0 ? sk.Angle : 90.0) : 0f; s.Y2 = sk.IsLine ? (float)Math.Max(0.5, sk.Radius) : 0f;
                }
                ShakeForSkill(fxi, c, p.X, p.Y, now);
            }
            if (p.CasterId == SelfId && SelfSkillResponded != null) SelfSkillResponded(now);
            if (p.CasterId == SelfId && SelfSkillUsed != null && (sk == null || sk.CastTimeMs == 0))
                SelfSkillUsed(p.SkillId, false, now);
        }

        /// <summary>양식에 정해진 화면 흔들림을 건다. 내가 시전했거나 내 가까이에서 터질 때만 흔든다.</summary>
        private void ShakeForSkill(SkillFxInfo info, Entity caster, float x, float y, long now)
        {
            if (info.Shake <= 0f) return;
            Entity me = Self;
            if (me == null) return;
            float mx, my; me.PosAt(now, out mx, out my);
            float dx = mx - x, dy = my - y;
            if (caster != me && dx * dx + dy * dy > 14f * 14f) return;
            Shake(now, 320, info.Shake);
        }

        private void OnProjectile(ZcProjectileNotify p, long now)
        {
            Entity c = Find(p.CasterId);
            _lastSkillMs[p.CasterId] = now;
            if (c != null) { EndCast(c); c.AttackAnimMs = now; c.AttackKind = 2; c.FaceAim(p.X1, p.Y1, now); }
            ViewEffect fx = NewFx(EffectKind.Projectile, now, (int)p.FlightMs + 600, p.X0, p.Y0);
            fx.X2 = p.X1; fx.Y2 = p.Y1; fx.EntityId = p.CasterId; fx.TargetId = p.TargetId;
            fx.SkillId = p.SkillId; fx.ProjectileId = p.ProjectileId; fx.Value = (int)p.FlightMs;
            _projectiles[p.ProjectileId] = fx;
            SkillRow sk = Data.Skill(p.SkillId);
            if (p.CasterId == SelfId && SelfSkillResponded != null) SelfSkillResponded(now);
            if (p.CasterId == SelfId && SelfSkillUsed != null && (sk == null || sk.CastTimeMs == 0))
                SelfSkillUsed(p.SkillId, false, now);
        }

        private void OnImpact(ZcSkillImpactNotify p, long now)
        {
            ViewEffect pr;
            if (_projectiles.TryGetValue(p.ProjectileId, out pr)) { pr.DurMs = 0; _projectiles.Remove(p.ProjectileId); }
            _lastSkillMs[p.CasterId] = now;
            SkillRow sk = Data.Skill(p.SkillId);
            SkillFxInfo fxi = SkillFxTable.For(Data, p.SkillId);
            if (sk != null && sk.IsBurst)
            {
                ViewEffect r = NewFx(EffectKind.Ring, now, fxi.BurstMs > 0 ? fxi.BurstMs : 450, p.X, p.Y);
                r.Radius = (float)sk.Radius; r.SkillId = p.SkillId; r.EntityId = p.CasterId;
                ShakeForSkill(fxi, Find(p.CasterId), p.X, p.Y, now);
            }
            else
            {
                ViewEffect s = NewFx(EffectKind.Spark, now, fxi.Style == SkillFxStyle.Fireball ? 800 : (fxi.Style == SkillFxStyle.Arrow ? 420 : 260), p.X, p.Y);
                s.SkillId = p.SkillId;
                if (fxi.Style == SkillFxStyle.Fireball) Shake(now, 220, 2.5f);
            }
        }

        private void OnStatus(ZcStatusNotify p, long now)
        {
            Entity e = Find(p.EntityId);
            if (e == null) return;
            float x, y; e.PosAt(now, out x, out y);
            if (p.Applied)
            {
                StatusInstance s;
                bool enrageStart = e.Boss != null && e.Boss.EnrageStatusId != 0 && p.StatusId == e.Boss.EnrageStatusId && !e.Statuses.ContainsKey(p.StatusId);
                if (enrageStart) WarnBoss(e, now, "경고  " + e.Boss.Name + " 격노!", 2400);
                if (!e.Statuses.TryGetValue(p.StatusId, out s)) { s = new StatusInstance(); s.StatusId = p.StatusId; e.Statuses[p.StatusId] = s; }
                s.CasterId = p.CasterId; s.ExpireMs = now + p.DurationMs;
                ViewEffect t = NewFx(EffectKind.Text, now, 1000, x, y);
                t.Text = Data.StatusName(p.StatusId); t.EntityId = p.EntityId; t.Variant = 0;
            }
            else
            {
                e.Statuses.Remove(p.StatusId);
                if (p.EntityId == SelfId && (p.StatusId == GameViewer.Core.Logic.PotionFx.HotStatusNormal || p.StatusId == GameViewer.Core.Logic.PotionFx.HotStatusGrand) && _potionHot && _potionSum > 0)
                {
                    ViewEffect tot = NewFx(EffectKind.Heal, now, 1300, x, y);        // 지속 회복이 끝났다: 이번 물약으로 회복한 합계를 한 번 크게
                    tot.Value = _potionSum; tot.Variant = 2; tot.EntityId = p.EntityId;
                    _potionHot = false; _potionSum = 0;
                }
            }
        }

        // ------------------------------------------------------------------ 내부 도우미

        private ViewEffect NewFx(EffectKind kind, long now, int durMs, float x, float y)
        {
            ViewEffect fx = new ViewEffect();
            fx.Kind = kind; fx.StartMs = now; fx.DurMs = durMs; fx.X = x; fx.Y = y;
            Effects.Add(fx);
            return fx;
        }

        private void EndCast(Entity e)
        {
            if (e.CastSkillId == 0) return;
            e.CastSkillId = 0; e.CastTimeMs = 0; e.CastTargetId = 0;
            DropTelegraphs(e.Id);
        }

        private void DropTelegraphs(ulong casterId)
        {
            for (int i = Effects.Count - 1; i >= 0; --i)
                if (Effects[i].Kind == EffectKind.Telegraph && Effects[i].EntityId == casterId)
                    Effects.RemoveAt(i);
        }
    }
}
