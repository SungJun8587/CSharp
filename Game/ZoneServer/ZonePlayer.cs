// ZonePlayer.cs : 존에 입장한 클라이언트 한 명(캐릭터)의 엔티티.
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Game.ZoneCore;

namespace Game.ZoneServer;

/// <summary>
/// 플레이어 엔티티. 엔티티 ID는 캐릭터 ID다. 시야(AOI)에 다른 엔티티가 들어오고 나가면 해당 클라이언트에 스폰/디스폰을 보낸다.
/// 모든 멤버는 존 스레드에서만 접근한다.
/// </summary>
public sealed class ZonePlayer : ZoneEntity
{
    private readonly BattleZone _zone;
    private readonly Dictionary<uint, ulong> _skillReadyMs = new Dictionary<uint, ulong>();
    private readonly Dictionary<ulong, ulong> _itemReadyMs = new Dictionary<ulong, ulong>();
    private bool _leaving;
    internal Game.ZoneCommon.ZoneOwnedEnterAck? OwnedEntryReceipt { get; set; }
    internal ulong OwnershipEpoch { get; set; }
    internal System.Guid TransferId { get; set; }
    internal ulong SaveRevision { get; set; }

    public ZonePlayer(ulong charId, ulong clientSessionId, BattleZone zone, uint heroId)
        : base(charId, EntityType.Player)
    {
        ClientSessionId = clientSessionId;
        HeroId = heroId;
        _zone = zone;
    }

    /// <summary>Gateway 클라이언트 세션 ID (패킷 전송 대상 식별)</summary>
    public ulong ClientSessionId { get; }

    /// <summary>캐릭터 이름(닉네임). 입장 때 Gateway가 알려 준 값이고 없으면 빈 문자열. 존 스레드에서만 바꾼다.</summary>
    public string Name { get; internal set; } = "";

    /// <summary>선택한 영웅 ID</summary>
    public uint HeroId { get; }

    /// <summary>레벨(1~). 존 스레드에서만 바꾼다. 영웅 능력치에 레벨 배율이 곱해진다.</summary>
    public uint Level { get; internal set; } = 1;

    /// <summary>현재 레벨에서 쌓은 경험치. 최대 레벨이면 0.</summary>
    public uint Exp { get; internal set; }

    /// <summary>계급 번호(0 = 훈련병, Rank.json). 존 스레드에서만 바꾼다. 닉네임 앞의 계급 아이콘과 능력치 보너스가 이것을 따른다.</summary>
    public byte Rank { get; internal set; }

    /// <summary>부위별 장착 단계(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑. 0 = 비어 있음). 존 스레드에서만 바꾼다. 영웅 능력치 보너스가 이것을 따른다.</summary>
    public readonly byte[] Equip = new byte[EquipData.Slots];
    public readonly byte[] EquipOwned = new byte[EquipData.Slots];      // 부위별로 갖고 있는 단계(비트 1 << 단계). 입을 수 있는 것은 여기 있는 것뿐이다

    /// <summary>낀 장신구의 종류(0 반지, 1 목걸이, 2 귀걸이, 3 부적, 4 징표, 5 발찌)와 단계(0 = 안 낌). 존 스레드에서만 바꾼다.</summary>
    public byte AccKind, AccTier;
    public readonly byte[] AccOwned = new byte[AccessoryData.Kinds];    // 종류별로 갖고 있는 단계(비트 1 << 단계). 낄 수 있는 것은 여기 있는 것뿐이다

    /// <summary>전투 중으로 보는 시각의 끝(존 논리 시간, 0 = 전투한 적 없음): 마지막으로 때리거나 맞은 때 + AccessoryData.CombatLockMs. 장신구 교체 제한(전투 중 금지)이 쓴다. 존 스레드에서만 바꾼다.</summary>
    internal ulong CombatUntilMs { get; set; }

    /// <summary>장신구 획득 보너스(경험치/공적치)의 정수로 떨어지지 않은 나머지(천분의 몇). 접속 동안만 들고 있으며 저장하지 않는다(1 미만이라 잃어도 무방).</summary>
    internal uint ExpBonusCarry, MeritBonusCarry;

    /// <summary>퀘스트 진행(받은 것/끝낸 것). 존 스레드에서만 바꾼다. 서버가 판정하며 클라이언트는 알림으로만 본다.</summary>
    public readonly QuestBook Quest = new QuestBook();

    /// <summary>퀘스트 상태를 다시 훑어야 하는가(사건 훅이 세어 표시한다)와 다음 정기 훑기 시각(존 논리 시간).</summary>
    internal bool QuestDirty;
    internal ulong QuestStateKey;       // 마지막으로 훑었을 때 상태 목표가 보는 모습(레벨/계급/판다/장비/장신구)의 요약. 같으면 다음 훑기를 건너뛴다
    internal bool QuestWantsPos;        // 마지막으로 훑었을 때 위치 목표가 남아 있었는가
    internal ulong QuestNextMs;

    /// <summary>일일 정리를 마친 KST 날짜(0 = 아직). 날짜가 바뀐 때만 정리하러 돈다.</summary>
    internal uint QuestDay;

    /// <summary>보상 자리가 없어 자동 완료가 막힌 퀘스트들(막혔다는 알림을 퀘스트마다 한 번만 보낸다. 자리가 나면 다음 훑기에서 저절로 끝난다). 없으면 null.</summary>
    internal List<uint>? QuestBlocked;

    /// <summary>이번 훑기에서 퀘스트를 끝냈으니 훑기가 끝날 때 한 번 바로 저장한다(연쇄로 여러 개 끝나도 저장은 한 번).</summary>
    internal bool QuestSaveNow;

    /// <summary>퀘스트 표가 없는 서버가 입장 때 받은 퀘스트 기록을 그대로 들고 있다가 저장할 때 돌려준다(진행이 지워지지 않게).</summary>
    internal List<Game.ZoneCommon.PackageRecord>? PackagesKeep;     // 패키지 표가 없는 서버가 들고 있는 산 패키지 기록
    internal List<Game.ZoneCommon.QuestRecord>? QuestKeepActive;
    internal List<Game.ZoneCommon.QuestDoneRecord>? QuestKeepDone;

    /// <summary>쌓은 공적치(누적). 진급해도 줄지 않고 다음 계급의 요구량과 견준다. 존 스레드에서만 바꾼다.</summary>
    public uint Merit { get; internal set; }

    /// <summary>마지막으로 계산해 본인에게 알린 전투력(CombatPowerData 참고). 능력치/스킬이 바뀔 때 BattleZone 이 갱신한다.</summary>
    public uint CombatPower { get; internal set; }

    /// <summary>재화 보유량(재화 ID -> 양). 존 스레드에서만 바꾼다.</summary>
    public Dictionary<uint, uint> Wallet { get; } = new Dictionary<uint, uint>();

    /// <summary>보유 스킬(스킬 ID -> 장착 칸 1~6, 0이면 장착 안 함). 존 스레드에서만 바꾼다. 다른 영웅의 스킬도 저장을 위해 그대로 들고 있다.</summary>
    public Dictionary<uint, byte> Skills { get; } = new Dictionary<uint, byte>();

    /// <summary>보유한 판다 펫(단계마다 한 마리)과 장착 상태. 존 스레드에서만 바꾼다.</summary>
    public PlayerPets Pets { get; } = new PlayerPets();

    /// <summary>상점 일일 구매 기록(일일 한도가 있는 상품만). 날짜가 지난 기록은 다음 구매 때 지운다.</summary>
    public System.Collections.Generic.List<Game.ZoneCommon.ShopBuyRecord> ShopBuys { get; } = new System.Collections.Generic.List<Game.ZoneCommon.ShopBuyRecord>();

    /// <summary>구매한 패키지와 받은 보상(패키지마다 한 줄). 존 스레드에서만 바꾼다.</summary>
    public System.Collections.Generic.List<Game.ZoneCommon.PackageRecord> Packages { get; } = new System.Collections.Generic.List<Game.ZoneCommon.PackageRecord>();
    public System.Collections.Generic.List<Game.ZoneCommon.AttendanceRecord> Attendance { get; } = new System.Collections.Generic.List<Game.ZoneCommon.AttendanceRecord>();
    /// <summary>출석 표가 없는 서버에서 입장 때 받은 기록(저장 때 그대로 돌려준다). 표가 있으면 null.</summary>
    public System.Collections.Generic.List<Game.ZoneCommon.AttendanceRecord>? AttendanceKeep { get; set; }
    /// <summary>성장 이벤트 기록(이벤트마다 한 줄). 존 스레드에서만 바꾼다.</summary>
    public System.Collections.Generic.List<Game.ZoneCommon.GrowthRecord> Growth { get; } = new System.Collections.Generic.List<Game.ZoneCommon.GrowthRecord>();
    /// <summary>성장 표가 없는 서버에서 입장 때 받은 기록(저장 때 그대로 돌려준다). 표가 있으면 null.</summary>
    public System.Collections.Generic.List<Game.ZoneCommon.GrowthRecord>? GrowthKeep { get; set; }

    /// <summary>부위별 강화 레벨(무기/갑옷/투구/신발/장갑/장신구 묶음)과 연속 실패 횟수. 존 스레드에서만 바꾼다.</summary>
    public byte[] EnhanceLevel { get; } = new byte[Game.ZoneCommon.PlayerState.EnhanceSlots];
    public byte[] EnhanceFail { get; } = new byte[Game.ZoneCommon.PlayerState.EnhanceSlots];

    /// <summary>받은 우편(받은 순). 존 스레드에서만 바꾼다.</summary>
    public uint NextMailId { get; set; } = 1;      // 다음 우편 번호(지운 번호를 다시 쓰지 않도록 접속 동안 올라가기만 한다)
    public System.Collections.Generic.List<Game.ZoneCommon.MailRecord> Mails { get; } = new System.Collections.Generic.List<Game.ZoneCommon.MailRecord>();

    /// <summary>판다가 노리는 몬스터와 그 시한, 다음 공격 시각(존 논리 시간). 존 스레드에서만 바꾼다.</summary>
    internal ulong PetTargetId { get; set; }
    internal ulong PetTargetUntilMs { get; set; }
    internal ulong PetNextAttackMs { get; set; }
    internal bool PetHitPending { get; set; }       // 판다 공격 통지를 보냈고 피해는 PetHitDueMs 에 적용한다(연출의 충돌 순간)
    internal ulong PetHitTargetId { get; set; }
    internal uint PetHitTier { get; set; }          // 통지를 보낸 판다 단계(그 사이 바꿔 장착하면 피해를 주지 않는다)
    internal ulong PetHitDueMs { get; set; }
    internal bool PetFighting { get; set; }        // 존의 판다 전투 목록에 올라 있는지

    /// <summary>메모리 인벤토리. 접속 중에만 유지된다.</summary>
    public Inventory Inventory { get; } = new Inventory();

    /// <summary>가방 확장 단계(0 = 처음 칸 수). 바꿀 때는 SetBagStep 으로 가방 칸 수도 함께 맞춘다. 존 스레드에서만 바꾼다.</summary>
    public byte BagStep { get; private set; }

    public void SetBagStep(int step)
    {
        BagStep = (byte)Game.ZoneCommon.BagRules.Clamp(step);
        Inventory.Capacity = Game.ZoneCommon.BagRules.SlotsAt(BagStep);
    }

    /// <summary>요청 빈도/위반 상태.</summary>
    internal RequestGuard Guard { get; } = new RequestGuard();

    /// <summary>위반 점수가 한계에 이르러 현재 패킷 처리가 끝나면 추방할 예정이면 true.</summary>
    /// <summary>마지막 저장 뒤에 경험치/재화/아이템/스킬/판다가 바뀌었는지. 주기 저장이 이 표시가 켜진 플레이어만 보낸다.</summary>
    private bool _saveDirty;
    internal ulong MutationRevision { get; private set; }
    internal ulong LastSentMutationRevision { get; set; }
    internal ulong LastSentSaveRevision { get; set; }
    internal bool SaveDirty
    {
        get => _saveDirty;
        set
        {
            if (value) MutationRevision = checked(MutationRevision + 1);
            _saveDirty = value;
        }
    }

    internal bool KickPending { get; set; }

    /// <summary>존 전체 채팅을 다시 보낼 수 있는 시각(존 논리 시간, ms).</summary>
    internal ulong ChatZoneReadyMs { get; set; }

    /// <summary>퇴장 중이면 true. 이 플레이어에게는 더 이상 패킷을 보내지 않는다.</summary>
    public bool IsLeaving => _leaving;

    public void MarkLeaving() => _leaving = true;

    /// <summary>스킬의 "다시 쓸 수 있는 존 논리 시각"에 대한 참조. 없으면 0으로 만들어 돌려준다.</summary>
    public ref ulong SkillReadyAt(uint skillId) => ref CollectionsMarshal.GetValueRefOrAddDefault(_skillReadyMs, skillId, out _);

    /// <summary>소모품의 "다시 쓸 수 있는 존 논리 시각"에 대한 참조. key 는 ConsumableTemplate.CooldownKey. 없으면 0으로 만들어 돌려준다.</summary>
    public ref ulong ItemReadyAt(ulong key) => ref CollectionsMarshal.GetValueRefOrAddDefault(_itemReadyMs, key, out _);

    protected override void OnAoiEnter(ZoneEntity other) => _zone.SendSpawn(this, other);

    protected override void OnAoiLeave(ZoneEntity other)
    {
        if (!_leaving)
            _zone.SendDespawn(this, other);
    }
}
