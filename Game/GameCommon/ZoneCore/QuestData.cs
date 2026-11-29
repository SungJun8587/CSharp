// QuestData.cs : 퀘스트(임무) 정의(서버 구동 시 로드되는 불변 데이터)
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Game.ZoneCore;

/// <summary>검사가 다른 표를 들여다볼 때 쓰는 조회 함수 묶음(ZoneCore 가 NPC/몬스터/스킬 표를 직접 알지 못하므로 로더가 채운다).</summary>
public sealed class QuestRefs
{
    public Func<uint, bool> HasMonster = _ => true;
    public Func<uint, bool> HasSkill = _ => true;
    public Func<uint, bool> HasNpc = _ => true;
    public Func<uint, bool> HasItem = _ => true;        // 아무 아이템(소모품이 아닌 재료 포함)
    public Func<uint, bool> HasZone = _ => true;
    public uint MaxLevel;                               // 영웅 최대 레벨(0이면 검사하지 않는다)
    public uint MaxRank;                                // 계급 번호 상한
    public uint MaxPetTier;                             // 판다 단계 상한
    public uint MaxPetLevel;                            // 판다 최대 레벨(0이면 검사하지 않는다)
    public Func<uint, uint, bool> HasEquip = (slot, tier) => true;        // 장비 보상(부위, 단계)을 서버가 줄 수 있는가
    public Func<uint, uint, bool> HasAccessory = (kind, tier) => true;    // 장신구 보상(종류, 단계)을 서버가 줄 수 있는가
    public float WorldSize = 1000f;                     // 존 한 변의 길이(좌표 검사)
}

/// <summary>
/// 퀘스트(임무). 기획 데이터의 Quest / QuestObjective / QuestReward 시트에 대응한다.
/// 퀘스트 하나 = 목표 1~8개(번호 순으로 모두 채워야 완료) + 보상 1~8줄. 선행 퀘스트(PrereqId)와 최소 레벨(MinLevel)이 갖춰지면 열린다.
/// 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.
/// </summary>
public sealed class QuestData
{
    /// <summary>한 캐릭터가 동시에 진행하는 퀘스트 수 상한.</summary>
    public const int MaxActive = 16;
    public const int MaxQuestId = ushort.MaxValue;      // 저장(SMALLINT)과 현황 패킷이 퀘스트 ID 를 u16 으로 쓴다
    public const int MaxQuests = 128;                   // 퀘스트 표의 행 수 상한(캐릭터가 완료 기록을 남기는 수와 같다)
    public const int MaxObjectives = 8;
    public const int MaxRewards = 8;
    public const uint MaxObjectiveCount = 9999;

    public const string CategoryTutorial = "Tutorial", CategoryMain = "Main", CategorySide = "Side", CategoryDaily = "Daily";
    public const string RepeatDaily = "Daily";

    public static readonly string[] Categories = { CategoryTutorial, CategoryMain, CategorySide, CategoryDaily };

    // 장비/장신구 보상과 착용 목표의 범위. 서버의 EquipData / AccessoryData 와 같아야 한다(서버가 불러올 때 맞는지 확인한다).
    public const int EquipSlots = 5, EquipTiers = 6, AccessoryKinds = 6, AccessoryTiers = 6;

    /// <summary>목표 종류. 표의 Kind 열과 같은 글자다.</summary>
    public enum Kind { TalkNpc, Reach, EnterRegion, Kill, UseSkill, Pickup, UseItem, OpenWindow, ReachLevel, Promote, GetPet, WearEquip, WearAccessory, PetLevel, BuyItem, BuySkill }

    /// <summary>OpenWindow 목표가 가리킬 수 있는 창 ID(클라이언트 창 ID와 같다).</summary>
    public static readonly string[] Windows = { "inventory", "skillbook", "pet", "hero", "mail", "shop", "power" };

    /// <summary>Tip 글에 쓸 수 있는 {Key:동작} 의 동작 이름(클라이언트 키 설정 BindAction 과 같은 이름).</summary>
    public static readonly string[] KeyActions =
    {
        "BasicAttack", "SelectBoss", "FollowToggle", "CenterCamera", "CycleTarget", "ToggleLog", "Chat", "HeroSelect", "ZoneSelect", "Screenshot", "Reconnect",
        "Skill1", "Skill2", "Skill3", "Skill4", "Skill5", "Skill6", "Skill7", "Skill8", "Skill9", "InfoPanel", "PotionHp", "PotionMp",
    };

    public sealed class Objective
    {
        public uint No;                     // 1.. 번호(순서가 아니라 표시 순이다. 목표는 모두 채워야 완료)
        public Kind Kind;
        public uint TargetId;               // NPC / 몬스터 / 스킬 / 아이템 ID(0이면 종류에 따라 "아무거나")
        public string Target = string.Empty;    // 창 ID 또는 지역 이름
        public uint Count = 1;              // 목표 수량(ReachLevel 은 레벨, Promote 는 계급, GetPet 은 단계)
        public string Text = string.Empty;  // 목표 한 줄
        public string Tip = string.Empty;   // 처음 한 번 보여 주는 도움말({Key:동작} 포함 가능)
        public uint ZoneId;                 // 이동 안내 목적지(0이면 없음). Reach 는 완료 판정 범위이기도 하다
        public float X, Y, Radius;

        public bool HasPlace => ZoneId != 0;
    }

    public sealed class Reward
    {
        public uint No;
        public uint CurrencyId;             // 재화 보상
        public uint ItemId;                 // 소모품 보상
        public bool HeroExp;                // 영웅 경험치 보상
        public uint EquipSlot, EquipTier;   // 장비 보상: 부위(0~4)와 단계(1~6, 0이면 장비 보상이 아니다). 갖게만 하고 입히지는 않는다
        public uint AccKind, AccTier;       // 장신구 보상: 종류(0~5)와 단계(1~6, 0이면 장신구 보상이 아니다)
        public uint Count;

        public bool IsCurrency => CurrencyId != 0;
        public bool IsItem => ItemId != 0;
        public bool IsEquip => EquipTier != 0;
        public bool IsAccessory => AccTier != 0;
    }

    public sealed class Quest
    {
        public uint Id;
        public string Category = string.Empty;
        public string Name = string.Empty;
        public string Summary = string.Empty;
        public string[] Story = Array.Empty<string>();      // 받을 때 보이는 말(줄 단위)
        public string[] Done = Array.Empty<string>();       // 완료할 때 보이는 말(줄 단위)
        public uint MinLevel;
        public uint PrereqId;
        public uint GiverNpcId;             // 0이면 열리자마자 자동 시작
        public uint TurnInNpcId;            // 0이면 목표를 다 채우는 즉시 완료
        public bool Daily;                  // 매일 KST 자정에 다시 받을 수 있다
        public bool Skippable;              // 건너뛰기로 한꺼번에 완료 처리할 수 있다
        public readonly List<Objective> Objectives = new List<Objective>();
        public readonly List<Reward> Rewards = new List<Reward>();

        public bool AutoStart => GiverNpcId == 0;
        public bool AutoComplete => TurnInNpcId == 0;

        private IReadOnlyList<KeyValuePair<uint, uint>>? _itemRewards;

        /// <summary>아이템 보상을 같은 아이템끼리 합친 목록(읽기 전용, 표를 다 읽은 뒤 처음 쓸 때 한 번 만든다). 완료마다 새로 모으지 않는다.</summary>
        public IReadOnlyList<KeyValuePair<uint, uint>> ItemRewards
        {
            get
            {
                IReadOnlyList<KeyValuePair<uint, uint>>? v = _itemRewards;
                if (v != null)
                    return v;
                List<KeyValuePair<uint, uint>> items = new List<KeyValuePair<uint, uint>>();
                foreach (Reward rw in Rewards)
                {
                    if (!rw.IsItem)
                        continue;
                    int at = items.FindIndex(kv => kv.Key == rw.ItemId);
                    if (at >= 0)
                        items[at] = new KeyValuePair<uint, uint>(rw.ItemId, items[at].Value + rw.Count);
                    else
                        items.Add(new KeyValuePair<uint, uint>(rw.ItemId, rw.Count));
                }
                _itemRewards = items;       // 다 만든 뒤에 한 번에 넣는다(여러 존 스레드가 같이 써도 반쯤 만들어진 목록은 보이지 않는다)
                return items;
            }
        }
    }

    private readonly Dictionary<uint, Quest> _byId = new Dictionary<uint, Quest>();
    private readonly List<uint> _order = new List<uint>();

    private IReadOnlyList<uint>? _autoStart;

    public int Count => _order.Count;

    /// <summary>열리자마자 시작하는 퀘스트(NPC 없음)의 ID(표의 순서). 표를 다 읽은 뒤 처음 쓸 때 한 번 만든다(Add 가 비운다).</summary>
    public IReadOnlyList<uint> AutoStartIds
    {
        get
        {
            IReadOnlyList<uint>? v = _autoStart;
            if (v != null)
                return v;
            List<uint> ids = new List<uint>();
            foreach (uint id in _order)
                if (_byId[id].AutoStart)
                    ids.Add(id);
            _autoStart = ids;
            return ids;
        }
    }

    /// <summary>퀘스트 ID(표의 순서).</summary>
    public IReadOnlyList<uint> Ids => _order;

    public Quest? Find(uint id) => _byId.TryGetValue(id, out Quest? q) ? q : null;

    /// <summary>퀘스트를 추가한다. ID가 0이거나 이미 있으면 false.</summary>
    public bool Add(Quest q)
    {
        if (q.Id == 0 || !_byId.TryAdd(q.Id, q))
            return false;
        _order.Add(q.Id);
        _autoStart = null;
        return true;
    }

    /// <summary>이 퀘스트를 선행으로 삼는 퀘스트들(표의 순서).</summary>
    public List<Quest> After(uint prereqId)
    {
        List<Quest> list = new List<Quest>();
        foreach (uint id in _order)
            if (_byId[id].PrereqId == prereqId)
                list.Add(_byId[id]);
        return list;
    }

    /// <summary>선행도 최소 레벨도 없이 처음부터 열리는 퀘스트들(표의 순서).</summary>
    public List<Quest> Roots() => After(0);

    /// <summary>Tip 글의 {Key:동작} 을 keyName(동작 이름) 이 돌려주는 글자로 바꾼다. 모르는 동작이면 그대로 둔다.</summary>
    public static string ExpandKeys(string text, Func<string, string?> keyName)
    {
        if (text.IndexOf("{Key:", StringComparison.Ordinal) < 0)
            return text;
        System.Text.StringBuilder sb = new System.Text.StringBuilder(text.Length + 16);
        int i = 0;
        while (i < text.Length)
        {
            int open = text.IndexOf("{Key:", i, StringComparison.Ordinal);
            int close = open < 0 ? -1 : text.IndexOf('}', open);
            if (open < 0 || close < 0) { sb.Append(text, i, text.Length - i); break; }
            sb.Append(text, i, open - i);
            string action = text.Substring(open + 5, close - open - 5);
            string? name = keyName(action);
            if (name != null) sb.Append(name); else sb.Append(text, open, close - open + 1);
            i = close + 1;
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ 불러오기

    private sealed class QuestJson { public List<QuestRow>? Quest { get; set; } }
    private sealed class ObjectiveJson { public List<ObjectiveRow>? QuestObjective { get; set; } }
    private sealed class RewardJson { public List<RewardRow>? QuestReward { get; set; } }

    private sealed class QuestRow
    {
        public uint Id { get; set; }
        public string? Category { get; set; }
        public string? Name { get; set; }
        public string? Summary { get; set; }
        public string? Story { get; set; }
        public string? Done { get; set; }
        public uint MinLevel { get; set; }
        public uint PrereqId { get; set; }
        public uint GiverNpcId { get; set; }
        public uint TurnInNpcId { get; set; }
        public string? Repeat { get; set; }
        public bool Skippable { get; set; }
    }

    private sealed class ObjectiveRow
    {
        public uint QuestId { get; set; }
        public uint No { get; set; }
        public string? Kind { get; set; }
        public uint TargetId { get; set; }
        public string? Target { get; set; }
        public uint? Count { get; set; }
        public string? Text { get; set; }
        public string? Tip { get; set; }
        public uint ZoneId { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Radius { get; set; }
    }

    private sealed class RewardRow
    {
        public uint QuestId { get; set; }
        public uint No { get; set; }
        public uint CurrencyId { get; set; }
        public uint ItemId { get; set; }
        public bool HeroExp { get; set; }
        public uint EquipSlot { get; set; }
        public uint EquipTier { get; set; }
        public uint AccKind { get; set; }
        public uint AccTier { get; set; }
        public uint Count { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

    private static string[] Lines(string? s) => string.IsNullOrEmpty(s) ? Array.Empty<string>() : s.Split('|');

    /// <summary>Quest.json / QuestObjective.json / QuestReward.json 의 글자로 표를 만든다. 형식이 틀리거나 ID가 겹치면 false 와 설명. 값 범위 검사는 Validate 가 한다.</summary>
    public static bool TryParse(string questJson, string objectiveJson, string rewardJson, out QuestData data, out string error)
    {
        data = new QuestData();
        try
        {
            List<QuestRow> quests = JsonSerializer.Deserialize<QuestJson>(questJson, JsonOptions)?.Quest ?? new List<QuestRow>();
            List<ObjectiveRow> objectives = JsonSerializer.Deserialize<ObjectiveJson>(objectiveJson, JsonOptions)?.QuestObjective ?? new List<ObjectiveRow>();
            List<RewardRow> rewards = JsonSerializer.Deserialize<RewardJson>(rewardJson, JsonOptions)?.QuestReward ?? new List<RewardRow>();
            foreach (QuestRow r in quests)
            {
                Quest q = new Quest
                {
                    Id = r.Id, Category = r.Category ?? string.Empty, Name = r.Name ?? string.Empty, Summary = r.Summary ?? string.Empty,
                    Story = Lines(r.Story), Done = Lines(r.Done), MinLevel = r.MinLevel, PrereqId = r.PrereqId, GiverNpcId = r.GiverNpcId, TurnInNpcId = r.TurnInNpcId,
                    Daily = r.Repeat == RepeatDaily, Skippable = r.Skippable,
                };
                if (!string.IsNullOrEmpty(r.Repeat) && r.Repeat != RepeatDaily) { error = $"quest {r.Id}: unknown Repeat '{r.Repeat}'"; return false; }
                if (!data.Add(q)) { error = $"quest {r.Id}: id is 0 or duplicated"; return false; }
            }
            foreach (ObjectiveRow r in objectives)
            {
                Quest? q = data.Find(r.QuestId);
                if (q == null) { error = $"objective {r.QuestId}/{r.No}: unknown quest"; return false; }
                if (!Enum.TryParse(r.Kind, false, out Kind kind) || !Enum.IsDefined(kind)) { error = $"quest {r.QuestId} objective {r.No}: unknown kind '{r.Kind}'"; return false; }
                q.Objectives.Add(new Objective
                {
                    No = r.No, Kind = kind, TargetId = r.TargetId, Target = r.Target ?? string.Empty, Count = r.Count ?? 1, Text = r.Text ?? string.Empty, Tip = r.Tip ?? string.Empty,
                    ZoneId = r.ZoneId, X = r.X, Y = r.Y, Radius = r.Radius,
                });
            }
            foreach (RewardRow r in rewards)
            {
                Quest? q = data.Find(r.QuestId);
                if (q == null) { error = $"reward {r.QuestId}/{r.No}: unknown quest"; return false; }
                q.Rewards.Add(new Reward { No = r.No, CurrencyId = r.CurrencyId, ItemId = r.ItemId, HeroExp = r.HeroExp, EquipSlot = r.EquipSlot, EquipTier = r.EquipTier, AccKind = r.AccKind, AccTier = r.AccTier, Count = r.Count });
            }
            foreach (uint id in data._order)
            {
                Quest q = data._byId[id];
                q.Objectives.Sort((a, b) => a.No.CompareTo(b.No));
                q.Rewards.Sort((a, b) => a.No.CompareTo(b.No));
            }
        }
        catch (JsonException ex)
        {
            error = "quest json: " + ex.Message;
            return false;
        }
        error = string.Empty;
        return true;
    }

    // ------------------------------------------------------------------ 검사

    private static bool KnownKeyAction(string a) => Array.IndexOf(KeyActions, a) >= 0;

    /// <summary>Tip 의 {Key:동작} 이 모두 알려진 동작이고 괄호가 맞는가.</summary>
    public static bool TipKeysValid(string text)
    {
        int i = 0;
        while ((i = text.IndexOf("{Key:", i, StringComparison.Ordinal)) >= 0)
        {
            int close = text.IndexOf('}', i);
            if (close < 0 || !KnownKeyAction(text.Substring(i + 5, close - i - 5))) return false;
            i = close + 1;
        }
        return text.IndexOf('{') < 0 || text.Replace("{Key:", "").IndexOf('{') < 0;
    }

    private static bool InWorld(QuestRefs refs, float x, float y, float radius) =>
        x >= 0f && y >= 0f && x <= refs.WorldSize && y <= refs.WorldSize && radius >= 0f && radius <= refs.WorldSize;

    /// <summary>
    /// 값 범위와 참조를 검사한다. 첫 번째 오류만 설명으로 돌려준다.
    /// 퀘스트: 분류가 알려져 있다(서브는 NPC 에게서 받는다), 이름/요약이 있고 길이 한도 안이다, 선행 퀘스트가 있고 자기 자신이 아니며 순환하지 않고 같은 레벨 이하로만 이어진다(선행보다 먼저 열리지 않는다),
    ///   NPC 가 있다, 일일은 선행 없이 NPC 에게서 받고 일일이 아닌 퀘스트의 선행이 될 수 없다, 건너뛰기는 첫 걸음에만 쓴다, 목표 1~8개 보상 1~8줄.
    /// 목표: 번호가 1.. 로 비지 않고 겹치지 않는다, 종류별 필수 값(NPC/몬스터/스킬/아이템/창/레벨/계급/단계/좌표)이 맞다, 수량 1~9999, 글 길이 한도, Tip 의 {Key:동작} 이 알려진 동작이다.
    /// 보상: 번호가 1.. 로 비지 않는다, 재화/소모품/영웅 경험치/장비/장신구 중 정확히 하나(장비/장신구는 한 점), 수량 1 이상(재화는 상한 이하이고 유료가 아니다, 아이템은 소모품 표에 있고 쌓기 한도 이하).
    /// </summary>
    public bool Validate(QuestRefs refs, CurrencyData currencies, ConsumableData consumables, uint maxItemStack, out string error)
    {
        if (_order.Count > MaxQuests) { error = $"too many quests ({_order.Count} > {MaxQuests})"; return false; }
        foreach (uint id in _order)
        {
            Quest q = _byId[id];
            string at = $"quest {q.Id}";
            if (q.Id > MaxQuestId) { error = $"{at}: id must be <= {MaxQuestId}"; return false; }
            if (Array.IndexOf(Categories, q.Category) < 0) { error = $"{at}: unknown category '{q.Category}'"; return false; }
            if (q.Name.Length == 0 || q.Name.Length > 24) { error = $"{at}: name must be 1..24 characters"; return false; }
            if (q.Summary.Length == 0 || q.Summary.Length > 60) { error = $"{at}: summary must be 1..60 characters"; return false; }
            foreach (string line in q.Story) if (line.Length == 0 || line.Length > 140) { error = $"{at}: story line must be 1..140 characters"; return false; }
            foreach (string line in q.Done) if (line.Length == 0 || line.Length > 140) { error = $"{at}: done line must be 1..140 characters"; return false; }
            if (refs.MaxLevel != 0 && q.MinLevel > refs.MaxLevel) { error = $"{at}: minLevel {q.MinLevel} is above the max level {refs.MaxLevel}"; return false; }
            if (q.PrereqId != 0)
            {
                if (q.PrereqId == q.Id) { error = $"{at}: prereq is itself"; return false; }
                Quest? pre = Find(q.PrereqId);
                if (pre == null) { error = $"{at}: unknown prereq {q.PrereqId}"; return false; }
                if (pre.Daily) { error = $"{at}: prereq {pre.Id} is a daily quest"; return false; }
                if (pre.MinLevel > q.MinLevel) { error = $"{at}: opens at level {q.MinLevel}, before its prereq {pre.Id} (level {pre.MinLevel})"; return false; }
                int hops = 0;
                for (Quest? c = pre; c != null && c.PrereqId != 0; c = Find(c.PrereqId))
                    if (++hops > _order.Count) { error = $"{at}: prereq chain loops"; return false; }
            }
            if (q.GiverNpcId != 0 && !refs.HasNpc(q.GiverNpcId)) { error = $"{at}: unknown giver npc {q.GiverNpcId}"; return false; }
            if (q.TurnInNpcId != 0 && !refs.HasNpc(q.TurnInNpcId)) { error = $"{at}: unknown turn-in npc {q.TurnInNpcId}"; return false; }
            if (q.Category == CategorySide && q.GiverNpcId == 0) { error = $"{at}: a side quest needs a giver npc"; return false; }
            if (q.Daily && (q.PrereqId != 0 || q.GiverNpcId == 0)) { error = $"{at}: a daily quest needs a giver npc and no prereq"; return false; }
            if (q.Category == CategoryDaily != q.Daily) { error = $"{at}: category Daily and Repeat Daily must go together"; return false; }
            if (q.Skippable && q.Category != CategoryTutorial) { error = $"{at}: only tutorial quests can be skipped"; return false; }
            if (q.Category == CategoryTutorial && (q.GiverNpcId != 0 || q.TurnInNpcId != 0)) { error = $"{at}: tutorial quests start and finish by themselves"; return false; }
            if (q.Objectives.Count < 1 || q.Objectives.Count > MaxObjectives) { error = $"{at}: objectives must be 1..{MaxObjectives}"; return false; }
            if (q.Rewards.Count < 1 || q.Rewards.Count > MaxRewards) { error = $"{at}: rewards must be 1..{MaxRewards}"; return false; }

            for (int i = 0; i < q.Objectives.Count; ++i)
            {
                Objective o = q.Objectives[i];
                string oat = $"{at} objective {o.No}";
                if (o.No != i + 1) { error = $"{oat}: numbers must run 1..{q.Objectives.Count} without gaps or repeats"; return false; }
                if (o.Text.Length == 0 || o.Text.Length > 40) { error = $"{oat}: text must be 1..40 characters"; return false; }
                if (o.Tip.Length > 160) { error = $"{oat}: tip is longer than 160 characters"; return false; }
                if (!TipKeysValid(o.Tip)) { error = $"{oat}: tip has an unknown {{Key:action}}"; return false; }
                if (o.Count < 1 || o.Count > MaxObjectiveCount) { error = $"{oat}: count must be 1..{MaxObjectiveCount}"; return false; }
                if (o.ZoneId != 0 && (!refs.HasZone(o.ZoneId) || !InWorld(refs, o.X, o.Y, o.Radius))) { error = $"{oat}: place is outside the world or in an unknown zone"; return false; }
                switch (o.Kind)
                {
                    case Kind.TalkNpc:
                        if (!refs.HasNpc(o.TargetId)) { error = $"{oat}: unknown npc {o.TargetId}"; return false; }
                        if (o.Count != 1) { error = $"{oat}: TalkNpc count must be 1"; return false; }
                        break;
                    case Kind.Reach:
                        if (o.ZoneId == 0 || !(o.Radius > 0f)) { error = $"{oat}: Reach needs a zone, a point and a radius"; return false; }
                        if (o.Count != 1) { error = $"{oat}: Reach count must be 1"; return false; }
                        break;
                    case Kind.EnterRegion:
                        if (o.Target.Length == 0) { error = $"{oat}: EnterRegion needs a region name"; return false; }
                        if (o.ZoneId == 0) { error = $"{oat}: EnterRegion needs the zone (and a guide point)"; return false; }
                        if (o.Count != 1) { error = $"{oat}: EnterRegion count must be 1"; return false; }
                        break;
                    case Kind.Kill:
                        if (o.TargetId != 0 && !refs.HasMonster(o.TargetId)) { error = $"{oat}: unknown monster {o.TargetId}"; return false; }
                        break;
                    case Kind.UseSkill:
                        if (o.TargetId != 0 && !refs.HasSkill(o.TargetId)) { error = $"{oat}: unknown skill {o.TargetId}"; return false; }
                        break;
                    case Kind.Pickup:
                        if (o.TargetId != 0 && !refs.HasItem(o.TargetId)) { error = $"{oat}: unknown item {o.TargetId}"; return false; }
                        break;
                    case Kind.UseItem:
                        if (consumables.Find(o.TargetId) == null) { error = $"{oat}: item {o.TargetId} is not in the Consumable table"; return false; }
                        break;
                    case Kind.OpenWindow:
                        if (Array.IndexOf(Windows, o.Target) < 0) { error = $"{oat}: unknown window '{o.Target}'"; return false; }
                        if (o.Count != 1) { error = $"{oat}: OpenWindow count must be 1"; return false; }
                        break;
                    case Kind.ReachLevel:
                        if (o.Count < 2 || (refs.MaxLevel != 0 && o.Count > refs.MaxLevel)) { error = $"{oat}: level must be 2..{refs.MaxLevel}"; return false; }
                        break;
                    case Kind.Promote:
                        if (refs.MaxRank != 0 && o.Count > refs.MaxRank) { error = $"{oat}: rank above the max rank {refs.MaxRank}"; return false; }
                        break;
                    case Kind.GetPet:
                        if (refs.MaxPetTier != 0 && o.Count > refs.MaxPetTier) { error = $"{oat}: pet tier above the max tier {refs.MaxPetTier}"; return false; }
                        break;
                    case Kind.WearEquip:
                        if (o.Count > EquipSlots) { error = $"{oat}: WearEquip count is the number of parts worn (1..{EquipSlots})"; return false; }
                        if (o.TargetId > EquipTiers) { error = $"{oat}: WearEquip tier must be 0..{EquipTiers}"; return false; }
                        break;
                    case Kind.WearAccessory:
                        if (o.Count != 1) { error = $"{oat}: WearAccessory count must be 1"; return false; }
                        if (o.TargetId > AccessoryTiers) { error = $"{oat}: WearAccessory tier must be 0..{AccessoryTiers}"; return false; }
                        break;
                    case Kind.PetLevel:
                        if (o.Count < 2 || (refs.MaxPetLevel != 0 && o.Count > refs.MaxPetLevel)) { error = $"{oat}: pet level must be 2..{refs.MaxPetLevel}"; return false; }
                        if (o.TargetId != 0 && (o.TargetId > refs.MaxPetTier && refs.MaxPetTier != 0)) { error = $"{oat}: unknown pet tier {o.TargetId}"; return false; }
                        break;
                    case Kind.BuyItem:
                        if (o.TargetId != 0 && !refs.HasItem(o.TargetId)) { error = $"{oat}: unknown item {o.TargetId}"; return false; }
                        break;
                    case Kind.BuySkill:
                        if (o.TargetId != 0 && !refs.HasSkill(o.TargetId)) { error = $"{oat}: unknown skill {o.TargetId}"; return false; }
                        break;
                }
            }

            for (int i = 0; i < q.Rewards.Count; ++i)
            {
                Reward r = q.Rewards[i];
                string rat = $"{at} reward {r.No}";
                if (r.No != i + 1) { error = $"{rat}: numbers must run 1..{q.Rewards.Count} without gaps or repeats"; return false; }
                int kinds = (r.IsCurrency ? 1 : 0) + (r.IsItem ? 1 : 0) + (r.HeroExp ? 1 : 0) + (r.IsEquip ? 1 : 0) + (r.IsAccessory ? 1 : 0);
                if (kinds != 1) { error = $"{rat}: exactly one of currency/item/heroExp/equip/accessory"; return false; }
                if (r.Count < 1) { error = $"{rat}: count must be >= 1"; return false; }
                if (!r.IsEquip && (r.EquipSlot != 0)) { error = $"{rat}: EquipSlot without EquipTier"; return false; }
                if (!r.IsAccessory && (r.AccKind != 0)) { error = $"{rat}: AccKind without AccTier"; return false; }
                if (r.IsEquip)
                {
                    if (r.Count != 1) { error = $"{rat}: an equip reward is one piece (count 1)"; return false; }
                    if (r.EquipSlot >= EquipSlots || r.EquipTier > EquipTiers) { error = $"{rat}: equip slot 0..{EquipSlots - 1}, tier 1..{EquipTiers}"; return false; }
                    if (!refs.HasEquip(r.EquipSlot, r.EquipTier)) { error = $"{rat}: the equip table cannot give slot {r.EquipSlot} tier {r.EquipTier}"; return false; }
                }
                if (r.IsAccessory)
                {
                    if (r.Count != 1) { error = $"{rat}: an accessory reward is one piece (count 1)"; return false; }
                    if (r.AccKind >= AccessoryKinds || r.AccTier > AccessoryTiers) { error = $"{rat}: accessory kind 0..{AccessoryKinds - 1}, tier 1..{AccessoryTiers}"; return false; }
                    if (!refs.HasAccessory(r.AccKind, r.AccTier)) { error = $"{rat}: the accessory table cannot give kind {r.AccKind} tier {r.AccTier}"; return false; }
                }
                if (r.IsCurrency)
                {
                    if (!currencies.Has(r.CurrencyId)) { error = $"{rat}: unknown currency {r.CurrencyId}"; return false; }
                    if (currencies.IsPaid(r.CurrencyId)) { error = $"{rat}: paid currency {r.CurrencyId} cannot be granted by the zone server"; return false; }
                    if (r.Count > currencies.MaxOf(r.CurrencyId)) { error = $"{rat}: count above the currency cap {currencies.MaxOf(r.CurrencyId)}"; return false; }
                }
                else if (r.IsItem)
                {
                    if (consumables.Find(r.ItemId) == null) { error = $"{rat}: item {r.ItemId} is not in the Consumable table"; return false; }
                    if (r.Count > maxItemStack) { error = $"{rat}: count must be <= {maxItemStack}"; return false; }
                }
            }
            foreach (KeyValuePair<uint, uint> kv in q.ItemRewards)       // 같은 아이템 줄의 합도 가방 한 종류의 상한을 넘으면 안 된다(넘으면 가방에도, 우편 수령에도 못 들어간다)
                if (kv.Value > maxItemStack) { error = $"{at}: item {kv.Key} rewards add up to {kv.Value}, above {maxItemStack}"; return false; }
        }
        error = string.Empty;
        return true;
    }
}
