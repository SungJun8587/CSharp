// PlayerStatePackets.cs : 존 이동/재접속 때 플레이어 상태를 존 서버와 Gateway 사이에서 주고받는 서버 간 패킷.
// Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다. 타입 번호는 생성된 ZoneServerPacketType(1001~1010)과 겹치지 않게 1100번대를 쓴다.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Game.Generated;

namespace Game.ZoneCommon;

/// <summary>존 이동 상태 패킷의 타입 번호 (Gateway &lt;-&gt; ZoneServer 대역 1000~1999).</summary>
public static class PlayerStatePacketType
{
    /// <summary>Zone -> Gateway: 플레이어가 존을 떠날 때의 상태. Gateway가 잠시 보관한다.</summary>
    public const ushort Save = 1100;

    /// <summary>Gateway -> Zone: 보관해 둔 상태. 바로 뒤에 오는 ZoneEnterReq의 입장에 적용된다.</summary>
    public const ushort Restore = 1101;
    public const ushort SaveAck = 1103;
    public const ushort OwnedSaveAck = 1104;
    public const ushort OwnedSave = 1105;
    public const ushort OwnedRestore = 1106;
    public const ushort OwnedRestoreAck = 1107;
    public const ushort OwnedActivate = 1108;
    public const ushort OwnedActivateAck = 1109;
    public const ushort OwnedEnter = 1120;
    public const ushort OwnedCancel = 1121;
    public const ushort OwnedCancelAck = 1122;
    public const ushort OwnedEnterAck = 1123;
}

/// <summary>존을 넘어 가져가는 플레이어 상태. 체력/MP, 레벨/경험치, 재화, 가방, 관문 도착 지점이다.</summary>
public sealed class PlayerState
{
    public const int NoSlotReserve = 8; // 가방 칸을 차지하지 않는 아이템(일반 물약 등: 소모품 표의 NoSlot)을 담는 여유 자리. NoSlot 소모품 종류 수는 이 값 이하여야 한다
    public const int MaxItems = 42 + NoSlotReserve;     // GameConsts.MaxInventorySlots(가방을 끝까지 늘렸을 때의 칸 수) + NoSlotReserve 이상이어야 한다
    public const int MaxCurrencies = 4; // 한 캐릭터가 가질 수 있는 재화 종류 수
    public const int MaxSkills = 32;    // 한 캐릭터가 가질 수 있는 스킬 수(영웅 4종 x 8)
    public const int MaxEquipped = 8;   // 장착 칸 수(1~6 고정 칸, 7~8 상점 칸)
    public const int MaxShopLimits = 8; // 일일 구매 제한을 추적하는 상품 수(오늘 산 기록만 남는다)
    public const int MaxPets = 5;       // 판다 펫 단계 수(PetRules.MaxTier 와 같아야 한다). 캐릭터는 단계마다 한 마리까지 가진다
    public const int MaxMails = 10;     // 우편함에 둘 수 있는 우편 수(가득 차면 새 우편을 못 받는다). 한 통의 크기는 MailRecord.WireSize
    public const int EquipSlots = 5;     // 장비 부위 수(ZcEquipNotify.Slots 와 같다)
    public const int AccessoryKinds = 6;      // 장신구 종류 수(ZcAccessoryNotify.Kinds 와 같다)
    public const int RankBlockSize = 8 + 12 + 8;  // 상태 패킷 맨 끝의 계급·장비·장신구 블록: [rank u8][pad 3][merit u32][입은 단계 u8 x 5][갖고 있는 단계 비트 u8 x 5][pad 2][낀 종류 u8][낀 단계 u8][종류별 갖고 있는 단계 비트 u8 x 6]
    public const int MailBlockSize = 4 + MaxMails * MailRecord.WireSize;     // 상태 패킷 끝의 우편 블록 크기
    public const int MaxPackages = 8;   // 캐릭터가 구매 기록을 남기는 패키지 수(상점의 패키지 수는 이 값 이하여야 한다)
    public const int MaxAttendance = 6;         // 캐릭터가 출석 기록을 남기는 이벤트 수(출석 표의 이벤트 수는 이 값 이하여야 한다)
    public const int EnhanceSlots = 6;          // 강화하는 부위 수: 장비 5(무기/갑옷/투구/신발/장갑) + 장신구 묶음 1
    public const int MaxEnhanceLevel = 30;      // 상태 패킷이 받아들이는 강화 레벨의 상한(강화표의 레벨 수는 이 값 이하여야 한다)
    public const int EnhanceBlockSize = EnhanceSlots * 2;       // 상태 패킷 맨 끝의 강화 블록: [강화 레벨 u8 x6][연속 실패 u8 x6]
    public const int MaxGrowth = 6;             // 캐릭터가 기록을 남기는 성장 이벤트 수(성장 표의 이벤트 수는 이 값 이하여야 한다)
    public const int GrowthBlockSize = 4 + MaxGrowth * 20;          // 상태 패킷 맨 끝의 성장 블록: [count u8][pad 3][(eventId, startDay, daysDone, lastDay, claimedMask 각 u32) x MaxGrowth]
    public const int AttendanceBlockSize = 4 + MaxAttendance * 12;     // 상태 패킷 맨 끝의 출석 블록: [count u8][pad 3][(eventId u32, daysDone u32, lastDay u32) x MaxAttendance]
    public const int MaxQuestActive = 16;       // 동시에 진행하는 퀘스트 수(QuestData.MaxActive 와 같다)
    public const int MaxQuestDone = 128;        // 완료 기록 수(QuestData.MaxQuests 와 같다)
    public const int MaxQuestObjectives = 8;    // 퀘스트 하나의 목표 수(QuestData.MaxObjectives 와 같다)
    public const int QuestBlockSize = 4 + MaxQuestActive * QuestRecord.WireSize + MaxQuestDone * QuestDoneRecord.WireSize;     // 상태 패킷 맨 끝의 퀘스트 블록: [activeCount u8][doneCount u8][pad 2][active 16 x 20][done 128 x 4]

    public ulong CharId;
    public uint HeroId;
    public bool HasVitals;              // false면 체력/MP를 가져가지 않는다(죽어서 나간 경우 등)
    public ulong OwnershipEpoch;
    public ulong SaveRevision;
    public const int VersionBlockSize = 16;

    public static int CompareVersion(PlayerState left, PlayerState right)
    {
        int epoch = left.OwnershipEpoch.CompareTo(right.OwnershipEpoch);
        return epoch != 0 ? epoch : left.SaveRevision.CompareTo(right.SaveRevision);
    }
    public bool Interim;                // true면 플레이어가 아직 존에 있는 중간 저장(주기 저장 등). Gateway는 이것으로 퇴장 대기를 풀지 않는다(퇴장 때의 최종 상태만 푼다)
    public int Hp;
    public int Mp;
    public uint ArrivalZone;            // 0이면 도착 지점 없음. 관문 안쪽에서 나갔다면 그 관문이 이어지는 존 번호 + 1 (0 번 존(시험장)과 '없음'을 구별하려고 1을 더한다)
    public float ArrivalX;
    public float ArrivalY;
    public uint Level;                  // 0이면 저장된 레벨 없음(1로 취급)
    public uint Exp;                    // 현재 레벨에서 쌓은 경험치
    public readonly List<KeyValuePair<uint, uint>> Wallet = new List<KeyValuePair<uint, uint>>();      // (재화 ID, 보유량)
    public readonly List<KeyValuePair<uint, uint>> Items = new List<KeyValuePair<uint, uint>>();
    public readonly List<KeyValuePair<uint, byte>> Skills = new List<KeyValuePair<uint, byte>>();   // 보유 스킬 (스킬 ID, 장착 칸 1~MaxEquipped, 0 이면 장착 안 함). 칸 번호는 영웅별로 센다
    public readonly List<PetRecord> Pets = new List<PetRecord>();       // 보유 판다 펫(단계마다 한 마리, 단계 순). 캐릭터 단위로 저장한다
    public readonly List<ShopBuyRecord> ShopBuys = new List<ShopBuyRecord>();   // 일일 구매 한도가 있는 상품의 오늘 구매 수. 날짜가 지난 기록은 쓰지 않는다
    public readonly List<PackageRecord> Packages = new List<PackageRecord>();   // 구매한 패키지와 받은 보상. 기록이 있으면 산 것이다(캐릭터마다 한 번)
    public readonly List<MailRecord> Mails = new List<MailRecord>();            // 우편함(받은 순). 보상을 받은 우편도 지울 때까지 남는다
    public byte BagStep;                // 가방 확장 단계(0 = 처음 칸 수). BagRules.SlotsAt(BagStep)이 이 캐릭터의 가방 칸 수다
    public byte Rank;                   // 계급(0 = 훈련병). GameData 의 Rank 표 번호이며 서버가 정한다
    public uint Merit;                  // 쌓은 공적치(진급해도 줄지 않고, 다음 계급의 요구량과 견준다)
    public readonly byte[] Equip = new byte[EquipSlots];        // 부위별로 입은 단계(0 = 비어 있음). 부위 순서는 무기/갑옷/투구/신발/장갑
    public readonly byte[] EquipOwned = new byte[EquipSlots];   // 부위별로 갖고 있는 단계(비트 1 << 단계, 1~6)
    public byte AccKind, AccTier;       // 낀 장신구의 종류(0~AccessoryKinds-1)와 단계(0 = 안 낌)
    public readonly byte[] AccOwned = new byte[AccessoryKinds];     // 종류별로 갖고 있는 단계(비트 1 << 단계, 1~6)
    public byte EquippedPet;            // 장착한 판다 단계(1~MaxPets), 0이면 없음. Pets 에 있는 단계여야 한다
    public readonly List<QuestRecord> Quests = new List<QuestRecord>();             // 진행 중인 퀘스트(받은 순)
    public readonly List<AttendanceRecord> Attendance = new List<AttendanceRecord>();   // 출석 이벤트별 누적 출석 일수와 마지막 출석한 날. 한 번도 출석하지 않은 이벤트는 기록이 없다
    public readonly byte[] EnhanceLevel = new byte[EnhanceSlots];   // 부위별 강화 레벨(0 = 강화 안 함). 단계(티어)를 바꿔도 이어진다. 부위 순서는 Equip 과 같고 마지막 칸이 장신구 묶음
    public readonly byte[] EnhanceFail = new byte[EnhanceSlots];    // 부위별 연속 실패 횟수(천장 보정에 쓰고, 성공하면 0)
    public readonly List<GrowthRecord> Growth = new List<GrowthRecord>();           // 성장 이벤트별 시작한 날, 누적 접속일, 마지막으로 센 날, 받은 보상 기록
    public readonly List<QuestDoneRecord> QuestsDone = new List<QuestDoneRecord>(); // 끝낸 퀘스트(끝낸 순). 일일은 끝낸 날이 오늘일 때만 끝낸 것이다
}

/// <summary>저장/전달용 진행 중인 퀘스트 한 건: 퀘스트 ID, 받은 날(KST 일 번호), 목표별 진행(목표 번호 1 → Progress[0]).</summary>
public sealed class QuestRecord
{
    public const int WireSize = 4 + PlayerState.MaxQuestObjectives * 2;     // [questId u16][day u16][progress u16 x 8]

    public ushort QuestId;
    public ushort Day;
    public readonly ushort[] Progress = new ushort[PlayerState.MaxQuestObjectives];

    public QuestRecord() { }

    public QuestRecord(ushort questId, ushort day)
    {
        QuestId = questId;
        Day = day;
    }

    public QuestRecord Clone()
    {
        QuestRecord c = new QuestRecord(QuestId, Day);
        Progress.CopyTo(c.Progress, 0);
        return c;
    }
}

/// <summary>저장/전달용 끝낸 퀘스트 한 건: 퀘스트 ID, 끝낸 날(KST 일 번호).</summary>
public struct QuestDoneRecord
{
    public const int WireSize = 4;          // [questId u16][day u16]

    public ushort QuestId;
    public ushort Day;

    public QuestDoneRecord(ushort questId, ushort day)
    {
        QuestId = questId;
        Day = day;
    }
}

/// <summary>저장/전달용 판다 한 마리: 단계(1~PlayerState.MaxPets), 레벨(1~), 현재 레벨에서 쌓은 경험치.</summary>
public struct PetRecord
{
    public byte Tier;
    public byte Level;
    public uint Exp;

    public PetRecord(byte tier, byte level, uint exp)
    {
        Tier = tier;
        Level = level;
        Exp = exp;
    }
}

/// <summary>상점 일일 구매 기록: 상품 ID, 날짜(KST 기준 일 번호), 그 날 산 횟수.</summary>
public struct ShopBuyRecord
{
    public uint ProductId;
    public uint Day;
    public uint Count;

    public ShopBuyRecord(uint productId, uint day, uint count)
    {
        ProductId = productId;
        Day = day;
        Count = count;
    }
}

/// <summary>출석 기록: 이벤트 ID, 누적 출석 일수(이벤트의 일수까지), 마지막으로 출석한 날(KST 일 번호).</summary>
public struct AttendanceRecord
{
    public uint EventId;
    public uint DaysDone;
    public uint LastDay;

    public AttendanceRecord(uint eventId, uint daysDone, uint lastDay)
    {
        EventId = eventId;
        DaysDone = daysDone;
        LastDay = lastDay;
    }
}

/// <summary>성장 이벤트 기록: 이벤트 ID, 시작한 날(KST 일 번호, 이벤트를 처음 본 날), 누적 접속일(기간 안에서만 센다), 마지막으로 센 날, 받은 보상 비트(번호 No 의 비트는 No-1, 최고 비트는 기간 종료 정산 표시).</summary>
public struct GrowthRecord
{
    public uint EventId;
    public uint StartDay;
    public uint DaysDone;
    public uint LastDay;
    public uint ClaimedMask;

    public GrowthRecord(uint eventId, uint startDay, uint daysDone, uint lastDay, uint claimedMask)
    {
        EventId = eventId;
        StartDay = startDay;
        DaysDone = daysDone;
        LastDay = lastDay;
        ClaimedMask = claimedMask;
    }
}

/// <summary>패키지 구매 기록: 패키지 ID, 받은 보상의 비트 마스크(보상 번호 No 의 비트는 No-1).</summary>
public struct PackageRecord
{
    public uint PackageId;
    public uint ClaimedMask;

    public PackageRecord(uint packageId, uint claimedMask)
    {
        PackageId = packageId;
        ClaimedMask = claimedMask;
    }
}

/// <summary>Zone -> Gateway 상태 저장 통지.</summary>
public struct ZoneStateSave : IPacket
{
    public PlayerState State;

    public static int PacketSize => PlayerStateWire.Size;

    public readonly int Write(Span<byte> packet) => PlayerStateWire.Write(packet, PlayerStatePacketType.Save, State);

    public static bool TryRead(ReadOnlySpan<byte> packet, out ZoneStateSave v)
    {
        bool ok = PlayerStateWire.TryRead(packet, PlayerStatePacketType.Save, out PlayerState? s);
        v = new ZoneStateSave { State = s! };
        return ok;
    }
}

/// <summary>Gateway -> Zone 상태 복원 요청.</summary>
public struct ZoneStateRestore : IPacket
{
    public PlayerState State;

    public static int PacketSize => PlayerStateWire.Size;

    public readonly int Write(Span<byte> packet) => PlayerStateWire.Write(packet, PlayerStatePacketType.Restore, State);

    public static bool TryRead(ReadOnlySpan<byte> packet, out ZoneStateRestore v)
    {
        bool ok = PlayerStateWire.TryRead(packet, PlayerStatePacketType.Restore, out PlayerState? s);
        v = new ZoneStateRestore { State = s! };
        return ok;
    }
}

/// <summary>두 패킷이 같은 배치를 쓴다. [헤더 4][charId u64][heroId u32][hp i32][mp i32][flags u8][itemCount u8][level u16][arrivalZone u32][arrivalX f32][arrivalY f32][items 24 x (id u32, count u32)].</summary>
internal static class PlayerStateWire
{
    public const int LegacySize = 4 + 8 + 4 + 4 + 4 + 1 + 1 + 2 + 4 + 4 + 4 + PlayerState.MaxItems * 8 + 4 + 4 + PlayerState.MaxCurrencies * 8 + 4 + PlayerState.MaxSkills * 4 + 4 + PlayerState.MaxPets * 8 + 4 + PlayerState.MaxShopLimits * 12 + 4 + PlayerState.MaxPackages * 8 + PlayerState.MailBlockSize + PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize;      // 머리 + 기본 값 + 가방/재화/스킬/판다/상점 구매/패키지/우편 블록 + 계급·장비·장신구 블록(28) + 퀘스트 블록(836) + 출석 블록 + 성장 블록. 서버가 보내는 패킷 상한(8192) 안이다(AccountTests 가 확인한다).

    public const int Size = LegacySize + PlayerState.VersionBlockSize;

    private const int WalletOffset = 44 + PlayerState.MaxItems * 8;
    private const int SkillOffset = WalletOffset + 4 + PlayerState.MaxCurrencies * 8;       // 스킬 블록: [count u8][pad 3][(skillId u16, slot u8, pad u8) x MaxSkills]
    private const int PetOffset = SkillOffset + 4 + PlayerState.MaxSkills * 4;              // 펫 블록: [equipped u8][count u8][pad 2][(tier u8, level u8, pad u16, exp u32) x MaxPets]

    private const int ShopOffset = PetOffset + 4 + PlayerState.MaxPets * 8;             // 구매 기록 블록: [count u8][pad 3][(productId u32, day u32, count u32) x MaxShopLimits]
    private const int PackageOffset = ShopOffset + 4 + PlayerState.MaxShopLimits * 12;  // 패키지 블록: [count u8][pad 3][(packageId u32, claimedMask u32) x MaxPackages]
    private const int MailOffset = PackageOffset + 4 + PlayerState.MaxPackages * 8;     // 우편 블록: [count u8][pad 3][MailRecord x MaxMails]

    private const int RankOffset = MailOffset + PlayerState.MailBlockSize;                // 계급 블록: [rank u8][bagStep u8][pad 2][merit u32]
    private const int EquipOffset = RankOffset + 8;                                       // 장비 블록: [입은 단계 u8 x 5][갖고 있는 단계 비트 u8 x 5][pad 2]
    private const int AccessoryOffset = EquipOffset + 12;                                 // 장신구 블록: [낀 종류 u8][낀 단계 u8][종류별 갖고 있는 단계 비트 u8 x 6]
    private const int AttendanceOffset = QuestOffset + PlayerState.QuestBlockSize;                  // 출석 블록(맨 끝): [count u8][pad 3][(eventId u32, daysDone u32, lastDay u32) x MaxAttendance]
    private const int EnhanceOffset = GrowthOffset + PlayerState.GrowthBlockSize;               // 강화 블록(맨 끝): [강화 레벨 u8 x6][연속 실패 u8 x6]
    private const int GrowthOffset = AttendanceOffset + PlayerState.AttendanceBlockSize;             // 성장 블록(맨 끝): [count u8][pad 3][(eventId, startDay, daysDone, lastDay, claimedMask 각 u32) x MaxGrowth]
    private const int QuestOffset = AccessoryOffset + 8;                                  // 퀘스트 블록: [진행 수 u8][완료 수 u8][pad 2][진행 16 x QuestRecord][완료 128 x QuestDoneRecord]

    public static int Write(Span<byte> p, ushort type, PlayerState s)
    {
        PacketIO.WriteHeader(p, Size, type);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), s.CharId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), s.HeroId);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(16), s.Hp);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(20), s.Mp);
        int n = Math.Min(s.Items.Count, PlayerState.MaxItems);
        p[24] = (byte)((s.HasVitals ? 1 : 0) | (s.Interim ? 2 : 0));
        p[25] = (byte)n;
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(26), (ushort)Math.Min(s.Level, ushort.MaxValue));
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(28), s.ArrivalZone);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(32), s.ArrivalX);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(36), s.ArrivalY);
        for (int i = 0; i < n; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(40 + i * 8), s.Items[i].Key);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(44 + i * 8), s.Items[i].Value);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(40 + PlayerState.MaxItems * 8), s.Exp);
        int wn = Math.Min(s.Wallet.Count, PlayerState.MaxCurrencies);
        p[WalletOffset] = (byte)wn;
        for (int i = 0; i < wn; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(WalletOffset + 4 + i * 8), s.Wallet[i].Key);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(WalletOffset + 8 + i * 8), s.Wallet[i].Value);
        }
        int sn = 0;
        for (int i = 0; i < s.Skills.Count && sn < PlayerState.MaxSkills; ++i)
        {
            if (s.Skills[i].Key == 0 || s.Skills[i].Key > ushort.MaxValue)
                continue;
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(SkillOffset + 4 + sn * 4), (ushort)s.Skills[i].Key);
            p[SkillOffset + 6 + sn * 4] = s.Skills[i].Value;
            ++sn;
        }
        p[SkillOffset] = (byte)sn;
        int pn = 0;
        for (int i = 0; i < s.Pets.Count && pn < PlayerState.MaxPets; ++i)
        {
            PetRecord r = s.Pets[i];
            if (r.Tier == 0 || r.Tier > PlayerState.MaxPets || r.Level == 0)
                continue;
            int o = PetOffset + 4 + pn * 8;
            p[o] = r.Tier;
            p[o + 1] = r.Level;
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), r.Exp);
            ++pn;
        }
        int bn = 0;
        for (int i = 0; i < s.ShopBuys.Count && bn < PlayerState.MaxShopLimits; ++i)
        {
            ShopBuyRecord r = s.ShopBuys[i];
            if (r.ProductId == 0 || r.Count == 0)
                continue;
            int o = ShopOffset + 4 + bn * 12;
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o), r.ProductId);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), r.Day);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 8), r.Count);
            ++bn;
        }
        p[ShopOffset] = (byte)bn;
        int kn = 0;
        for (int i = 0; i < s.Packages.Count && kn < PlayerState.MaxPackages; ++i)
        {
            PackageRecord r = s.Packages[i];
            if (r.PackageId == 0)
                continue;
            int o = PackageOffset + 4 + kn * 8;
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o), r.PackageId);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), r.ClaimedMask);
            ++kn;
        }
        p[PackageOffset] = (byte)kn;
        int mn = 0;
        for (int i = 0; i < s.Mails.Count && mn < PlayerState.MaxMails; ++i)
        {
            if (s.Mails[i].Rewards.Count == 0)
                continue;
            s.Mails[i].Write(p.Slice(MailOffset + 4 + mn * MailRecord.WireSize));
            ++mn;
        }
        p[MailOffset] = (byte)mn;
        p[RankOffset] = s.Rank;
        p[RankOffset + 1] = (byte)BagRules.Clamp(s.BagStep);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(RankOffset + 4), s.Merit);
        for (int i = 0; i < PlayerState.EquipSlots; ++i)
        {
            p[EquipOffset + i] = s.Equip[i];
            p[EquipOffset + PlayerState.EquipSlots + i] = s.EquipOwned[i];
        }
        p[AccessoryOffset] = s.AccKind;
        p[AccessoryOffset + 1] = s.AccTier;
        for (int i = 0; i < PlayerState.AccessoryKinds; ++i)
            p[AccessoryOffset + 2 + i] = s.AccOwned[i];
        p[PetOffset] = s.EquippedPet <= PlayerState.MaxPets ? s.EquippedPet : (byte)0;
        p[PetOffset + 1] = (byte)pn;
        int qn = 0;
        for (int i = 0; i < s.Quests.Count && qn < PlayerState.MaxQuestActive; ++i)
        {
            QuestRecord r = s.Quests[i];
            if (r.QuestId == 0)
                continue;
            int o = QuestOffset + 4 + qn * QuestRecord.WireSize;
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(o), r.QuestId);
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(o + 2), r.Day);
            for (int k = 0; k < PlayerState.MaxQuestObjectives; ++k)
                BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(o + 4 + k * 2), r.Progress[k]);
            ++qn;
        }
        int dn = 0;
        int doneOffset = QuestOffset + 4 + PlayerState.MaxQuestActive * QuestRecord.WireSize;
        for (int i = 0; i < s.QuestsDone.Count && dn < PlayerState.MaxQuestDone; ++i)
        {
            if (s.QuestsDone[i].QuestId == 0)
                continue;
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(doneOffset + dn * QuestDoneRecord.WireSize), s.QuestsDone[i].QuestId);
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(doneOffset + dn * QuestDoneRecord.WireSize + 2), s.QuestsDone[i].Day);
            ++dn;
        }
        p[QuestOffset] = (byte)qn;
        p[QuestOffset + 1] = (byte)dn;
        int an = 0;
        for (int i = 0; i < s.Attendance.Count && an < PlayerState.MaxAttendance; ++i)
        {
            AttendanceRecord r = s.Attendance[i];
            if (r.EventId == 0)
                continue;
            int o = AttendanceOffset + 4 + an * 12;
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o), r.EventId);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), r.DaysDone);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 8), r.LastDay);
            ++an;
        }
        p[AttendanceOffset] = (byte)an;
        int gn = 0;
        for (int i = 0; i < s.Growth.Count && gn < PlayerState.MaxGrowth; ++i)
        {
            GrowthRecord r = s.Growth[i];
            if (r.EventId == 0)
                continue;
            int o = GrowthOffset + 4 + gn * 20;
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o), r.EventId);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), r.StartDay);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 8), r.DaysDone);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 12), r.LastDay);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 16), r.ClaimedMask);
            ++gn;
        }
        p[GrowthOffset] = (byte)gn;
        for (int i = 0; i < PlayerState.EnhanceSlots; ++i)
        {
            p[EnhanceOffset + i] = s.EnhanceLevel[i];
            p[EnhanceOffset + PlayerState.EnhanceSlots + i] = s.EnhanceFail[i];
        }
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(LegacySize), s.OwnershipEpoch);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(LegacySize + 8), s.SaveRevision);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, ushort expectedType, out PlayerState? s)
    {
        s = null;
        if ((p.Length != Size && p.Length != LegacySize) || !PacketIO.HasValidHeader(p, expectedType))
            return false;
        return TryReadBody(p, out s);
    }

    // Only call after validating the enclosing packet header and exact length.
    internal static bool TryReadBody(ReadOnlySpan<byte> p, out PlayerState? s)
    {
        s = null;
        if (p.Length != Size && p.Length != LegacySize)
            return false;
        int n = p[25];
        if (n > PlayerState.MaxItems || p[WalletOffset] > PlayerState.MaxCurrencies || p[SkillOffset] > PlayerState.MaxSkills
            || p[PetOffset] > PlayerState.MaxPets || p[PetOffset + 1] > PlayerState.MaxPets || p[ShopOffset] > PlayerState.MaxShopLimits || p[PackageOffset] > PlayerState.MaxPackages || p[MailOffset] > PlayerState.MaxMails)
            return false;
        for (int i = 0; i < p[PetOffset + 1]; ++i)
        {
            byte tier = p[PetOffset + 4 + i * 8], level = p[PetOffset + 5 + i * 8];
            if (tier == 0 || tier > PlayerState.MaxPets || level == 0)
                return false;
        }
        for (int i = 0; i < PlayerState.EquipSlots; ++i)
            if (p[EquipOffset + i] > 6 || (p[EquipOffset + PlayerState.EquipSlots + i] & 0x81) != 0)       // 단계는 0~6, 갖고 있는 단계 비트는 1~6 만 쓴다
                return false;
        if (p[AccessoryOffset] >= PlayerState.AccessoryKinds || p[AccessoryOffset + 1] > 6)
            return false;
        for (int i = 0; i < PlayerState.AccessoryKinds; ++i)
            if ((p[AccessoryOffset + 2 + i] & 0x81) != 0)
                return false;
        if (p[QuestOffset] > PlayerState.MaxQuestActive || p[QuestOffset + 1] > PlayerState.MaxQuestDone || p[AttendanceOffset] > PlayerState.MaxAttendance || p[GrowthOffset] > PlayerState.MaxGrowth)
            return false;
        for (int i = 0; i < PlayerState.EnhanceSlots; ++i)
            if (p[EnhanceOffset + i] > PlayerState.MaxEnhanceLevel)
                return false;
        float ax = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(32)), ay = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(36));
        if (!float.IsFinite(ax) || !float.IsFinite(ay))
            return false;

        PlayerState v = new PlayerState
        {
            OwnershipEpoch = p.Length == Size ? BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(LegacySize)) : 0,
            SaveRevision = p.Length == Size ? BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(LegacySize + 8)) : 0,
            CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)),
            HeroId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            Hp = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(16)),
            Mp = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(20)),
            HasVitals = (p[24] & 1) != 0,
            Interim = (p[24] & 2) != 0,
            ArrivalZone = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
            ArrivalX = ax,
            ArrivalY = ay,
            Level = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(26)),
            Exp = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(40 + PlayerState.MaxItems * 8)),
            Rank = p[RankOffset],
            BagStep = (byte)BagRules.Clamp(p[RankOffset + 1]),
            Merit = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(RankOffset + 4)),
        };
        v.Items.EnsureCapacity(n);
        v.Wallet.EnsureCapacity(p[WalletOffset]);
        v.Skills.EnsureCapacity(p[SkillOffset]);
        v.Pets.EnsureCapacity(p[PetOffset + 1]);
        v.ShopBuys.EnsureCapacity(p[ShopOffset]);
        v.Packages.EnsureCapacity(p[PackageOffset]);
        v.Mails.EnsureCapacity(p[MailOffset]);
        v.Quests.EnsureCapacity(p[QuestOffset]);
        v.QuestsDone.EnsureCapacity(p[QuestOffset + 1]);
        v.Attendance.EnsureCapacity(p[AttendanceOffset]);
        v.Growth.EnsureCapacity(p[GrowthOffset]);
        for (int i = 0; i < PlayerState.EquipSlots; ++i)
        {
            v.Equip[i] = p[EquipOffset + i];
            v.EquipOwned[i] = p[EquipOffset + PlayerState.EquipSlots + i];
        }
        v.AccKind = p[AccessoryOffset];
        v.AccTier = p[AccessoryOffset + 1];
        for (int i = 0; i < PlayerState.AccessoryKinds; ++i)
            v.AccOwned[i] = p[AccessoryOffset + 2 + i];
        for (int i = 0; i < n; ++i)
            v.Items.Add(new KeyValuePair<uint, uint>(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(40 + i * 8)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(44 + i * 8))));
        for (int i = 0; i < p[WalletOffset]; ++i)
            v.Wallet.Add(new KeyValuePair<uint, uint>(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(WalletOffset + 4 + i * 8)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(WalletOffset + 8 + i * 8))));
        for (int i = 0; i < p[SkillOffset]; ++i)
            v.Skills.Add(new KeyValuePair<uint, byte>(BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(SkillOffset + 4 + i * 4)), p[SkillOffset + 6 + i * 4]));
        v.EquippedPet = p[PetOffset];
        for (int i = 0; i < p[PetOffset + 1]; ++i)
            v.Pets.Add(new PetRecord(p[PetOffset + 4 + i * 8], p[PetOffset + 5 + i * 8], BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(PetOffset + 8 + i * 8))));
        for (int i = 0; i < p[ShopOffset]; ++i)
        {
            int o = ShopOffset + 4 + i * 12;
            v.ShopBuys.Add(new ShopBuyRecord(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 4)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 8))));
        }
        for (int i = 0; i < p[PackageOffset]; ++i)
        {
            int o = PackageOffset + 4 + i * 8;
            v.Packages.Add(new PackageRecord(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 4))));
        }
        for (int i = 0; i < p[MailOffset]; ++i)
        {
            if (!MailRecord.TryRead(p.Slice(MailOffset + 4 + i * MailRecord.WireSize), out MailRecord? m))
                return false;
            v.Mails.Add(m!);
        }
        for (int i = 0; i < p[QuestOffset]; ++i)
        {
            int o = QuestOffset + 4 + i * QuestRecord.WireSize;
            QuestRecord r = new QuestRecord(BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o)), BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o + 2)));
            for (int k = 0; k < PlayerState.MaxQuestObjectives; ++k)
                r.Progress[k] = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o + 4 + k * 2));
            v.Quests.Add(r);
        }
        int doneOffset = QuestOffset + 4 + PlayerState.MaxQuestActive * QuestRecord.WireSize;
        for (int i = 0; i < p[QuestOffset + 1]; ++i)
            v.QuestsDone.Add(new QuestDoneRecord(BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(doneOffset + i * QuestDoneRecord.WireSize)), BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(doneOffset + i * QuestDoneRecord.WireSize + 2))));
        for (int i = 0; i < p[AttendanceOffset]; ++i)
        {
            int o = AttendanceOffset + 4 + i * 12;
            v.Attendance.Add(new AttendanceRecord(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 4)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 8))));
        }
        for (int i = 0; i < p[GrowthOffset]; ++i)
        {
            int o = GrowthOffset + 4 + i * 20;
            v.Growth.Add(new GrowthRecord(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 4)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 8)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 12)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 16))));
        }
        for (int i = 0; i < PlayerState.EnhanceSlots; ++i)
        {
            v.EnhanceLevel[i] = p[EnhanceOffset + i];
            v.EnhanceFail[i] = p[EnhanceOffset + PlayerState.EnhanceSlots + i];
        }
        s = v;
        return true;
    }
}

/// <summary>Confirmed versioned save; no acknowledgement is implied by queue admission.</summary>
public struct ZoneStateSaveAck : IPacket
{
    public static int PacketSize => 28;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public ulong SaveRevision;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.SaveAck);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(20), SaveRevision);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneStateSaveAck ack)
    {
        ack = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.SaveAck)) return false;
        ZoneStateSaveAck value = new ZoneStateSaveAck { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), SaveRevision = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(20)) };
        if (value.CharId == 0 || value.OwnershipEpoch == 0 || value.SaveRevision == 0) return false;
        ack = value;
        return true;
    }
}

/// <summary>Owned save receipt. Release distinguishes a final save from an interim save.</summary>
public struct ZoneOwnedSaveAck : IPacket
{
    public static int PacketSize => 45;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public ulong SaveRevision;
    public Guid TransferId;
    public bool Release;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || SaveRevision == 0 || TransferId == Guid.Empty) throw new InvalidOperationException("Invalid owned receipt.");
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedSaveAck);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(20), SaveRevision);
        TransferId.TryWriteBytes(p.Slice(28, 16));
        p[44] = Release ? (byte)1 : (byte)0;
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedSaveAck ack)
    {
        ack = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedSaveAck) || p[44] > 1) return false;
        ZoneOwnedSaveAck value = new ZoneOwnedSaveAck { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), SaveRevision = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(20)), TransferId = new Guid(p.Slice(28, 16)), Release = p[44] == 1 };
        if (value.CharId == 0 || value.OwnershipEpoch == 0 || value.SaveRevision == 0 || value.TransferId == Guid.Empty) return false;
        ack = value;
        return true;
    }
}

/// <summary>Zone -> Gateway owned snapshot. The release flag must agree with State.Interim.</summary>
public struct ZoneOwnedSave : IPacket
{
    public static int PacketSize => PlayerStateWire.Size + 17;
    public PlayerState State;
    public Guid TransferId;
    public bool Release;

    public readonly int Write(Span<byte> p)
    {
        if (State == null || State.CharId == 0 || State.OwnershipEpoch == 0 || State.SaveRevision == 0 || TransferId == Guid.Empty || State.Interim == Release)
            throw new InvalidOperationException("Invalid owned snapshot.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PlayerStateWire.Write(p.Slice(0, PlayerStateWire.Size), PlayerStatePacketType.OwnedSave, State);
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedSave);
        TransferId.TryWriteBytes(p.Slice(PlayerStateWire.Size, 16));
        p[PlayerStateWire.Size + 16] = Release ? (byte)1 : (byte)0;
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedSave value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedSave) || p[PlayerStateWire.Size + 16] > 1) return false;
        Guid transferId = new Guid(p.Slice(PlayerStateWire.Size, 16));
        bool release = p[PlayerStateWire.Size + 16] == 1;
        if (transferId == Guid.Empty || (p[24] & 0xfc) != 0) return false;
        if (!PlayerStateWire.TryReadBody(p.Slice(0, PlayerStateWire.Size), out PlayerState? state) || state == null || state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision == 0 || state.Interim == release) return false;
        value = new ZoneOwnedSave { State = state, TransferId = transferId, Release = release };
        return true;
    }

    public readonly bool MatchesAck(ZoneOwnedSaveAck ack)
    {
        return State != null && State.CharId != 0 && State.OwnershipEpoch != 0 && State.SaveRevision != 0 && TransferId != Guid.Empty && State.Interim != Release && ack.CharId == State.CharId && ack.OwnershipEpoch == State.OwnershipEpoch && ack.SaveRevision == State.SaveRevision && ack.TransferId == TransferId && ack.Release == Release;
    }
}

/// <summary>Gateway -> Zone: stage a newly reserved snapshot, without activating gameplay.</summary>
public struct ZoneOwnedRestore : IPacket
{
    public static int PacketSize => PlayerStateWire.Size + 16;
    public PlayerState State;
    public Guid TransferId;

    private readonly bool IsValid => State != null && State.CharId != 0 && State.OwnershipEpoch != 0 && State.SaveRevision == 0 && !State.Interim && TransferId != Guid.Empty;

    public readonly int Write(Span<byte> p)
    {
        if (!IsValid) throw new InvalidOperationException("Invalid owned restore.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PlayerStateWire.Write(p.Slice(0, PlayerStateWire.Size), PlayerStatePacketType.OwnedRestore, State);
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedRestore);
        TransferId.TryWriteBytes(p.Slice(PlayerStateWire.Size, 16));
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedRestore value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedRestore) || (p[24] & 0xfe) != 0) return false;
        Guid transferId = new Guid(p.Slice(PlayerStateWire.Size, 16));
        if (transferId == Guid.Empty) return false;
        if (!PlayerStateWire.TryReadBody(p.Slice(0, PlayerStateWire.Size), out PlayerState? state) || state == null) return false;
        ZoneOwnedRestore decoded = new ZoneOwnedRestore { State = state, TransferId = transferId };
        if (!decoded.IsValid) return false;
        value = decoded;
        return true;
    }

    public readonly bool MatchesAck(ZoneOwnedRestoreAck ack)
    {
        return IsValid && ack.CharId == State.CharId && ack.OwnershipEpoch == State.OwnershipEpoch && ack.TransferId == TransferId;
    }
}

/// <summary>Zone -> Gateway: snapshot staged successfully. Not permission to activate gameplay.</summary>
public struct ZoneOwnedRestoreAck : IPacket
{
    public static int PacketSize => 36;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public Guid TransferId;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || TransferId == Guid.Empty) throw new InvalidOperationException("Invalid owned restore receipt.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedRestoreAck);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        TransferId.TryWriteBytes(p.Slice(20, 16));
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedRestoreAck ack)
    {
        ack = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedRestoreAck)) return false;
        ZoneOwnedRestoreAck value = new ZoneOwnedRestoreAck { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), TransferId = new Guid(p.Slice(20, 16)) };
        if (value.CharId == 0 || value.OwnershipEpoch == 0 || value.TransferId == Guid.Empty) return false;
        ack = value;
        return true;
    }
}

/// <summary>Activation authorization receipt protocol. Does not start gameplay.</summary>
public struct ZoneOwnedActivate : IPacket
{
    public static int PacketSize => 44;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public Guid TransferId;
    public ulong ClientSessionId;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || TransferId == Guid.Empty || ClientSessionId == 0) throw new InvalidOperationException("Invalid activation identity.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedActivate);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        TransferId.TryWriteBytes(p.Slice(20, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(36), ClientSessionId);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedActivate value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedActivate)) return false;
        var decoded = new ZoneOwnedActivate { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), TransferId = new Guid(p.Slice(20, 16)), ClientSessionId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(36)) };
        if (decoded.CharId == 0 || decoded.OwnershipEpoch == 0 || decoded.TransferId == Guid.Empty || decoded.ClientSessionId == 0) return false;
        value = decoded;
        return true;
    }

    public readonly bool MatchesAck(ZoneOwnedActivateAck ack)
    {
        return CharId != 0 && OwnershipEpoch != 0 && TransferId != Guid.Empty && ClientSessionId != 0 && CharId == ack.CharId && OwnershipEpoch == ack.OwnershipEpoch && TransferId == ack.TransferId && ClientSessionId == ack.ClientSessionId;
    }
}

/// <summary>Activation authorization receipt protocol. Does not start gameplay.</summary>
public struct ZoneOwnedActivateAck : IPacket
{
    public static int PacketSize => 44;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public Guid TransferId;
    public ulong ClientSessionId;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || TransferId == Guid.Empty || ClientSessionId == 0) throw new InvalidOperationException("Invalid activation identity.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedActivateAck);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        TransferId.TryWriteBytes(p.Slice(20, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(36), ClientSessionId);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedActivateAck value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedActivateAck)) return false;
        var decoded = new ZoneOwnedActivateAck { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), TransferId = new Guid(p.Slice(20, 16)), ClientSessionId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(36)) };
        if (decoded.CharId == 0 || decoded.OwnershipEpoch == 0 || decoded.TransferId == Guid.Empty || decoded.ClientSessionId == 0) return false;
        value = decoded;
        return true;
    }
}

public struct ZoneOwnedEnter : IPacket
{
    public static int PacketSize => 48;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public Guid TransferId;
    public ulong ClientSessionId;
    public uint HeroId;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || TransferId == Guid.Empty || ClientSessionId == 0) throw new InvalidOperationException("Invalid activation identity.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedEnter);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        TransferId.TryWriteBytes(p.Slice(20, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(36), ClientSessionId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(44), HeroId);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedEnter value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedEnter)) return false;
        var decoded = new ZoneOwnedEnter { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), TransferId = new Guid(p.Slice(20, 16)), ClientSessionId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(36)), HeroId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(44)) };
        if (decoded.CharId == 0 || decoded.OwnershipEpoch == 0 || decoded.TransferId == Guid.Empty || decoded.ClientSessionId == 0) return false;
        value = decoded;
        return true;
    }

}

public struct ZoneOwnedCancel : IPacket
{
    public static int PacketSize => 44;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public Guid TransferId;
    public ulong ClientSessionId;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || TransferId == Guid.Empty || ClientSessionId == 0) throw new InvalidOperationException("Invalid activation identity.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedCancel);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        TransferId.TryWriteBytes(p.Slice(20, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(36), ClientSessionId);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedCancel value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedCancel)) return false;
        var decoded = new ZoneOwnedCancel { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), TransferId = new Guid(p.Slice(20, 16)), ClientSessionId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(36)) };
        if (decoded.CharId == 0 || decoded.OwnershipEpoch == 0 || decoded.TransferId == Guid.Empty || decoded.ClientSessionId == 0) return false;
        value = decoded;
        return true;
    }
}

public struct ZoneOwnedCancelAck : IPacket
{
    public static int PacketSize => 44;
    public ulong CharId;
    public ulong OwnershipEpoch;
    public Guid TransferId;
    public ulong ClientSessionId;

    public readonly int Write(Span<byte> p)
    {
        if (CharId == 0 || OwnershipEpoch == 0 || TransferId == Guid.Empty || ClientSessionId == 0) throw new InvalidOperationException("Invalid activation identity.");
        if (p.Length < PacketSize) throw new ArgumentException("Insufficient packet buffer.", nameof(p));
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedCancelAck);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), OwnershipEpoch);
        TransferId.TryWriteBytes(p.Slice(20, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(36), ClientSessionId);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedCancelAck value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedCancelAck)) return false;
        var decoded = new ZoneOwnedCancelAck { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), OwnershipEpoch = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)), TransferId = new Guid(p.Slice(20, 16)), ClientSessionId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(36)) };
        if (decoded.CharId == 0 || decoded.OwnershipEpoch == 0 || decoded.TransferId == Guid.Empty || decoded.ClientSessionId == 0) return false;
        value = decoded;
        return true;
    }
}

public struct ZoneOwnedEnterAck : IPacket
{
    public static int PacketSize => 58;
    public ZoneOwnedEnter Entry;
    public byte Success;
    public byte Reason;
    public float SpawnX;
    public float SpawnY;

    public readonly bool Matches(ZoneOwnedEnter entry) => Entry.CharId == entry.CharId &&
        Entry.OwnershipEpoch == entry.OwnershipEpoch && Entry.TransferId == entry.TransferId &&
        Entry.ClientSessionId == entry.ClientSessionId && Entry.HeroId == entry.HeroId;

    private readonly bool ValidResult() => Success <= 1 && Reason <= (byte)ZoneEnterResult.LevelTooLow &&
        (Success == 1) == (Reason == (byte)ZoneEnterResult.Ok) && float.IsFinite(SpawnX) && float.IsFinite(SpawnY);

    public readonly int Write(Span<byte> p)
    {
        if (p.Length < PacketSize || !ValidResult()) throw new ArgumentException("Invalid owned entry result.");
        Entry.Write(p);
        PacketIO.WriteHeader(p, PacketSize, PlayerStatePacketType.OwnedEnterAck);
        p[48] = Success;
        p[49] = Reason;
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(50), SpawnX);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(54), SpawnY);
        return PacketSize;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneOwnedEnterAck value)
    {
        value = default;
        if (p.Length != PacketSize || !PacketIO.HasValidHeader(p, PlayerStatePacketType.OwnedEnterAck)) return false;
        Span<byte> entryBytes = stackalloc byte[48];
        p.Slice(0, 48).CopyTo(entryBytes);
        PacketIO.WriteHeader(entryBytes, ZoneOwnedEnter.PacketSize, PlayerStatePacketType.OwnedEnter);
        if (!ZoneOwnedEnter.TryRead(entryBytes, out var entry)) return false;
        var decoded = new ZoneOwnedEnterAck { Entry = entry, Success = p[48], Reason = p[49], SpawnX = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(50)), SpawnY = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(54)) };
        if (!decoded.ValidResult()) return false;
        value = decoded;
        return true;
    }
}
