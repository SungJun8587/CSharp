// QuestBook.cs : 캐릭터 한 명의 퀘스트 진행(진행 중 + 완료)과 그 변화 규칙. 네트워크/저장/보상 지급을 모르는 순수 로직이라 단독으로 시험한다.
// 서버(BattleZone.Quest.cs)가 게임 사건(처치, 스킬 사용, 줍기 ...)을 이 책에 알리고, 바뀐 것을 Changes 로 받아 통지/저장/보상 지급을 한다.
// 존 스레드에서만 접근한다.
using System;
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>
/// 상태로 판정하는 목표(레벨, 계급, 판다, 장비, 장신구)가 보는 캐릭터의 지금 모습. 서버가 사건 전에 채워 넘긴다.
/// 상태 목표의 진행은 줄어들지 않는다(한 번 이루면 그대로 남는다): 장비를 벗어도 이미 센 진행은 지켜진다.
/// </summary>
public sealed class QuestSnapshot
{
    public uint Level = 1;
    public uint Rank;
    public uint HighestPet;                                                 // 갖고 있는 판다 중 가장 높은 단계(없으면 0)
    public readonly uint[] PetLevels = new uint[PetRules.MaxTier + 1];       // 단계(1~)별 판다 레벨(없으면 0)
    public readonly byte[] EquipTiers = new byte[QuestData.EquipSlots];     // 부위별로 입은 단계(0 = 비어 있음)
    public byte AccTier;                                                    // 낀 장신구 단계(0 = 안 낌)

    public uint BestPetLevel(uint tier)
    {
        if (tier != 0)
            return tier < PetLevels.Length ? PetLevels[tier] : 0u;
        uint best = 0;
        for (int i = 1; i < PetLevels.Length; ++i)
            best = Math.Max(best, PetLevels[i]);
        return best;
    }
}

public sealed class QuestBook
{
    /// <summary>완료 기록의 최대 수. QuestData.MaxQuests 와 같아 모든 퀘스트의 완료를 담을 수 있다.</summary>
    public const int MaxDone = QuestData.MaxQuests;

    /// <summary>진행 중인 퀘스트 하나: 받은 날(KST 일 번호)과 목표별 진행(목표 번호 1 → Value[0]).</summary>
    public sealed class Progress
    {
        public uint QuestId;
        public uint Day;
        public readonly ushort[] Value = new ushort[QuestData.MaxObjectives];
    }

    /// <summary>바뀐 진행 한 줄. 서버가 변화 통지를 보내는 데 쓴다.</summary>
    public readonly struct Change
    {
        public readonly uint QuestId;
        public readonly uint ObjectiveNo;       // 1..
        public readonly ushort Value;
        public Change(uint questId, uint objectiveNo, ushort value) { QuestId = questId; ObjectiveNo = objectiveNo; Value = value; }
    }

    public enum Result : byte
    {
        Ok = 0,
        Unknown = 1,            // 없는 퀘스트
        AlreadyActive = 2,
        AlreadyDone = 3,        // 이미 끝낸 퀘스트(일일은 오늘 이미 끝냄)
        PrereqMissing = 4,      // 선행 퀘스트를 끝내지 않았다
        LevelLow = 5,
        TooMany = 6,            // 동시에 진행할 수 있는 수(QuestData.MaxActive)를 넘는다
        NotActive = 7,          // 진행 중이 아니다
        NotFinished = 8,        // 목표를 아직 다 채우지 못했다
        NotAllowed = 9,         // 이 요청으로는 할 수 없는 퀘스트(포기할 수 없는 분류, 건너뛸 수 없는 퀘스트 ...)
    }

    private readonly List<Progress> _active = new List<Progress>();
    private readonly Dictionary<uint, uint> _done = new Dictionary<uint, uint>();      // 퀘스트 ID -> 끝낸 날
    private readonly List<Change> _changes = new List<Change>();

    public IReadOnlyList<Progress> Active => _active;
    public IReadOnlyDictionary<uint, uint> Done => _done;

    /// <summary>마지막으로 비운 뒤 바뀐 진행. 서버가 통지를 보낸 뒤 ClearChanges 로 비운다.</summary>
    public IReadOnlyList<Change> Changes => _changes;
    public void ClearChanges() => _changes.Clear();

    public Progress? Find(uint questId)
    {
        for (int i = 0; i < _active.Count; ++i)
            if (_active[i].QuestId == questId)
                return _active[i];
        return null;
    }

    /// <summary>끝낸 퀘스트인가. 일일은 오늘 끝낸 것만 센다.</summary>
    public bool IsDone(QuestData.Quest q, uint today) => _done.TryGetValue(q.Id, out uint day) && (!q.Daily || day == today);

    public void Clear()
    {
        _active.Clear();
        _done.Clear();
        _changes.Clear();
    }

    // ------------------------------------------------------------------ 불러오기

    /// <summary>저장한 진행을 되살린다(입장 때). 표에서 사라진 퀘스트, 중복, 한도를 넘는 것, 지난 날의 일일은 버리고 진행은 목표 수량으로 줄인다.</summary>
    public void Restore(QuestData data, uint today, IEnumerable<(uint Id, uint Day, ushort[] Value)> active, IEnumerable<(uint Id, uint Day)> done)
    {
        Clear();
        foreach ((uint id, uint day) in done)
        {
            QuestData.Quest? q = data.Find(id);
            if (q == null || _done.Count >= MaxDone)
                continue;
            if (q.Daily && day != today)
                continue;
            _done[id] = day;
        }
        foreach ((uint id, uint day, ushort[] value) in active)
        {
            QuestData.Quest? q = data.Find(id);
            if (q == null || _active.Count >= QuestData.MaxActive || Find(id) != null || _done.ContainsKey(id))
                continue;
            if (q.Daily && day != today)
                continue;
            Progress p = new Progress { QuestId = id, Day = day };
            for (int i = 0; i < q.Objectives.Count && i < value.Length; ++i)
                p.Value[i] = (ushort)Math.Min((uint)value[i], q.Objectives[i].Count);
            _active.Add(p);
        }
    }

    // ------------------------------------------------------------------ 받기 / 끝내기

    private Result CanOpen(QuestData.Quest q, uint level, uint today)
    {
        if (Find(q.Id) != null) return Result.AlreadyActive;
        if (IsDone(q, today)) return Result.AlreadyDone;
        if (q.PrereqId != 0 && !_done.ContainsKey(q.PrereqId)) return Result.PrereqMissing;
        if (level < q.MinLevel) return Result.LevelLow;
        if (_active.Count >= QuestData.MaxActive) return Result.TooMany;
        return Result.Ok;
    }

    /// <summary>퀘스트를 받는다. 받자마자 이미 이룬 상태 목표(레벨 등)는 채워진다. 받을 NPC/거리는 호출한 쪽이 검사한다.</summary>
    public Result Accept(QuestData data, uint questId, uint level, uint today, QuestSnapshot snap)
    {
        QuestData.Quest? q = data.Find(questId);
        if (q == null)
            return Result.Unknown;
        Result r = CanOpen(q, level, today);
        if (r != Result.Ok)
            return r;
        Progress p = new Progress { QuestId = questId, Day = today };
        _active.Add(p);
        SyncOne(q, p, snap);
        return Result.Ok;
    }

    /// <summary>열리자마자 시작하는 퀘스트(NPC 없음)를 모두 시작한다. 시작한 수를 돌려주고 startedIds 에 시작한 퀘스트 ID 를 담는다. 시작한 퀘스트의 상태 목표도 이 안에서 채워진다.</summary>
    public int AutoStart(QuestData data, uint level, uint today, QuestSnapshot snap, List<uint>? startedIds = null)
    {
        int started = 0;
        IReadOnlyList<uint> auto = data.AutoStartIds;
        for (int n = 0; n < auto.Count; ++n)
        {
            uint id = auto[n];
            QuestData.Quest q = data.Find(id)!;
            if (CanOpen(q, level, today) == Result.Ok && Accept(data, id, level, today, snap) == Result.Ok)
            {
                ++started;
                startedIds?.Add(id);
            }
        }
        return started;
    }

    /// <summary>모든 목표가 채워졌는가.</summary>
    public static bool IsFinished(QuestData.Quest q, Progress p)
    {
        for (int i = 0; i < q.Objectives.Count; ++i)
            if (p.Value[i] < q.Objectives[i].Count)
                return false;
        return true;
    }

    /// <summary>목표를 모두 채운 퀘스트의 ID 를 모은다(표의 순서가 아니라 받은 순서).</summary>
    public void Finished(QuestData data, List<uint> into)
    {
        foreach (Progress p in _active)
        {
            QuestData.Quest? q = data.Find(p.QuestId);
            if (q != null && IsFinished(q, p))
                into.Add(p.QuestId);
        }
    }

    /// <summary>
    /// 끝낸다: 진행에서 지우고 완료 기록에 올린다. 목표를 다 채웠어야 한다. 보상 지급과 완료 NPC 검사는 호출한 쪽이 한다.
    /// 완료 기록이 한도에 이르러 있으면(표가 한도를 넘은 비정상) 끝내지 않는다.
    /// </summary>
    public Result Complete(QuestData data, uint questId, uint today)
    {
        QuestData.Quest? q = data.Find(questId);
        if (q == null)
            return Result.Unknown;
        Progress? p = Find(questId);
        if (p == null)
            return Result.NotActive;
        if (!IsFinished(q, p))
            return Result.NotFinished;
        if (!_done.ContainsKey(questId) && _done.Count >= MaxDone)
            return Result.NotAllowed;
        _active.Remove(p);
        _done[questId] = today;
        return Result.Ok;
    }

    /// <summary>
    /// 포기한다: 진행을 지운다(받기 전으로 돌아간다). 서브와 일일만 포기할 수 있다. 첫 걸음과 본편은 이야기가 끊기므로 포기할 수 없다.
    /// </summary>
    public Result Abandon(QuestData data, uint questId)
    {
        QuestData.Quest? q = data.Find(questId);
        if (q == null)
            return Result.Unknown;
        Progress? p = Find(questId);
        if (p == null)
            return Result.NotActive;
        if (q.Category != QuestData.CategorySide && q.Category != QuestData.CategoryDaily)
            return Result.NotAllowed;
        _active.Remove(p);
        return Result.Ok;
    }

    /// <summary>
    /// 첫 걸음을 건너뛴다: 끝내지 않은 건너뛸 수 있는 퀘스트를 모두 완료 처리한다(보상은 주지 않는다). 처리한 수를 돌려준다.
    /// 건너뛸 퀘스트가 없으면 0. 선행을 모두 거치지 않았어도(처음부터 건너뛰어도) 되도록 표의 모든 첫 걸음을 한꺼번에 끝낸다.
    /// </summary>
    public int SkipTutorial(QuestData data, uint today)
    {
        int n = 0;
        foreach (uint id in data.Ids)
        {
            QuestData.Quest q = data.Find(id)!;
            if (!q.Skippable || _done.ContainsKey(id) || _done.Count >= MaxDone)
                continue;
            Progress? p = Find(id);
            if (p != null)
                _active.Remove(p);
            _done[id] = today;
            ++n;
        }
        return n;
    }

    /// <summary>
    /// 날이 바뀌었을 때(KST 자정): 지난 날의 일일 진행을 지우고 일일 완료 기록을 비워 다시 받을 수 있게 한다.
    /// 정리한 것(사라진 일일 진행 + 다시 받을 수 있게 된 일일 완료 기록)의 수를 돌려준다. 0이면 바뀐 것이 없다. 입장 때와 날짜가 바뀐 것을 알아챘을 때 부른다.
    /// </summary>
    public int Rollover(QuestData data, uint today)
    {
        int changed = 0;
        for (int i = _active.Count - 1; i >= 0; --i)
        {
            QuestData.Quest? q = data.Find(_active[i].QuestId);
            if (q != null && q.Daily && _active[i].Day != today)
            {
                _active.RemoveAt(i);
                ++changed;
            }
        }
        List<uint>? stale = null;
        foreach (KeyValuePair<uint, uint> kv in _done)
        {
            QuestData.Quest? q = data.Find(kv.Key);
            if (q != null && q.Daily && kv.Value != today)
                (stale ??= new List<uint>()).Add(kv.Key);
        }
        if (stale != null)
        {
            foreach (uint id in stale)
                _done.Remove(id);
            changed += stale.Count;
        }
        return changed;
    }

    // ------------------------------------------------------------------ 사건

    private void Set(Progress p, int index, uint value, uint max)
    {
        ushort v = (ushort)Math.Min(value, max);
        if (v <= p.Value[index])
            return;
        p.Value[index] = v;
        int last = _changes.Count - 1;
        if (last >= 0 && _changes[last].QuestId == p.QuestId && _changes[last].ObjectiveNo == (uint)index + 1)
            _changes[last] = new Change(p.QuestId, (uint)index + 1, v);         // 같은 목표가 이어서 오르면 마지막 값만 남긴다(한 틱에 여러 마리를 잡아도 알림은 한 줄)
        else
            _changes.Add(new Change(p.QuestId, (uint)index + 1, v));
    }

    /// <summary>
    /// 수를 세는 사건: Kill/UseSkill/Pickup/UseItem/BuyItem/BuySkill 은 amount 만큼, TalkNpc 는 1회로 센다.
    /// 목표의 대상이 0 이면 아무 것이나 센다(TalkNpc 는 대상이 정해져 있다). 다른 종류의 목표는 건드리지 않는다.
    /// </summary>
    public void Count(QuestData data, QuestData.Kind kind, uint targetId, uint amount = 1)
    {
        if (amount == 0 || _active.Count == 0)
            return;
        foreach (Progress p in _active)
        {
            QuestData.Quest? q = data.Find(p.QuestId);
            if (q == null)
                continue;
            for (int i = 0; i < q.Objectives.Count; ++i)
            {
                QuestData.Objective o = q.Objectives[i];
                if (o.Kind != kind)
                    continue;
                if (kind == QuestData.Kind.TalkNpc ? o.TargetId != targetId : (o.TargetId != 0 && o.TargetId != targetId))
                    continue;
                Set(p, i, (uint)p.Value[i] + amount, o.Count);
            }
        }
    }

    /// <summary>창을 열었다(클라이언트가 알린다). 그 창을 여는 목표를 채운다.</summary>
    public void OpenWindow(QuestData data, string window)
    {
        foreach (Progress p in _active)
        {
            QuestData.Quest? q = data.Find(p.QuestId);
            if (q == null)
                continue;
            for (int i = 0; i < q.Objectives.Count; ++i)
                if (q.Objectives[i].Kind == QuestData.Kind.OpenWindow && q.Objectives[i].Target == window)
                    Set(p, i, q.Objectives[i].Count, q.Objectives[i].Count);
        }
    }

    /// <summary>위치 목표(Reach, EnterRegion): 그 존의 목표 원 안에 있으면 채운다. 서버가 아는 위치로만 부른다.</summary>
    public void Position(QuestData data, uint zoneId, float x, float y)
    {
        foreach (Progress p in _active)
        {
            QuestData.Quest? q = data.Find(p.QuestId);
            if (q == null)
                continue;
            for (int i = 0; i < q.Objectives.Count; ++i)
            {
                QuestData.Objective o = q.Objectives[i];
                if ((o.Kind != QuestData.Kind.Reach && o.Kind != QuestData.Kind.EnterRegion) || o.ZoneId != zoneId || p.Value[i] >= o.Count)
                    continue;
                float dx = x - o.X, dy = y - o.Y;
                if (dx * dx + dy * dy <= o.Radius * o.Radius)
                    Set(p, i, o.Count, o.Count);
            }
        }
    }

    /// <summary>진행 중인 퀘스트에 그 존의 위치 목표가 하나라도 남아 있는가(서버가 위치를 훑을지 정하는 데 쓴다. 다른 존의 목표는 세지 않는다).</summary>
    public bool WantsPosition(QuestData data, uint zoneId)
    {
        foreach (Progress p in _active)
        {
            QuestData.Quest? q = data.Find(p.QuestId);
            if (q == null)
                continue;
            for (int i = 0; i < q.Objectives.Count; ++i)
                if ((q.Objectives[i].Kind == QuestData.Kind.Reach || q.Objectives[i].Kind == QuestData.Kind.EnterRegion) && q.Objectives[i].ZoneId == zoneId && p.Value[i] < q.Objectives[i].Count)
                    return true;
        }
        return false;
    }

    /// <summary>상태 목표(레벨, 계급, 판다, 장비, 장신구)를 지금 모습으로 채운다. 레벨/계급/판다/장비/장신구가 바뀔 때 부른다.</summary>
    public void Sync(QuestData data, QuestSnapshot snap)
    {
        foreach (Progress p in _active)
        {
            QuestData.Quest? q = data.Find(p.QuestId);
            if (q != null)
                SyncOne(q, p, snap);
        }
    }

    private void SyncOne(QuestData.Quest q, Progress p, QuestSnapshot s)
    {
        for (int i = 0; i < q.Objectives.Count; ++i)
        {
            QuestData.Objective o = q.Objectives[i];
            uint now;
            switch (o.Kind)
            {
                case QuestData.Kind.ReachLevel: now = s.Level; break;
                case QuestData.Kind.Promote: now = s.Rank; break;
                case QuestData.Kind.GetPet: now = s.HighestPet; break;
                case QuestData.Kind.PetLevel: now = s.BestPetLevel(o.TargetId); break;
                case QuestData.Kind.WearAccessory: now = s.AccTier != 0 && s.AccTier >= o.TargetId ? 1u : 0u; break;
                case QuestData.Kind.WearEquip:
                {
                    uint min = Math.Max(1u, o.TargetId), n = 0;
                    for (int k = 0; k < s.EquipTiers.Length; ++k)
                        if (s.EquipTiers[k] >= min)
                            ++n;
                    now = n;
                    break;
                }
                default: continue;
            }
            Set(p, i, now, o.Count);
        }
    }

    /// <summary>한 번의 사건 처리가 끝났을 때 바뀐 진행이 없는지.</summary>
    public bool HasChanges => _changes.Count != 0;
}
