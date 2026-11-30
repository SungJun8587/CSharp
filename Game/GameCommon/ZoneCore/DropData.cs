// DropData.cs : 몬스터 드롭 테이블 데이터와 지면 아이템 엔티티 (서버 구동 시 로드되는 불변 데이터)
using System;
using System.Collections.Generic;
using Core.Util;
using Game.Generated;

namespace Game.ZoneCore;

/// <summary>지면 아이템 엔티티 ID 대역. 최상위 두 비트가 켜진 ID는 DropSystem이 발급하며, 몬스터 대역(최상위 비트)에 속하므로 플레이어(캐릭터 ID)는 쓸 수 없다.</summary>
public static class ItemIds
{
    public const ulong Base = MonsterIds.Base | 0x4000000000000000UL;
}

/// <summary>
/// 몬스터 한 종류의 드롭 항목 하나. 몬스터가 죽을 때 항목마다 독립적으로 ChancePermille(1000분율)로 Rolls번 굴리고,
/// 성공할 때마다 MinCount..MaxCount 사이 수량이 별도 지면 아이템으로 떨어진다(한 줄로 여러 개가 동시에 떨어질 수 있다).
/// </summary>
public sealed class DropEntry
{
    public uint ItemId;             // 아이템 종류 (0 불가)
    public uint ChancePermille;     // 드롭 확률 (1..1000)
    public uint MinCount = 1;       // 최소 수량
    public uint MaxCount = 1;       // 최대 수량 (MinCount 이상, MaxItemStack 이하)
    public uint Rolls = 1;          // 독립 시행 횟수 (1..MaxDropRolls). 성공마다 지면 아이템이 하나씩 생긴다
}

/// <summary>몬스터 종류별 드롭 테이블. 기획 데이터(엑셀)의 Drop 시트에 대응하며, 로드 후에는 읽기 전용으로 공유한다.</summary>
public sealed class DropData
{
    /// <summary>한 항목의 최대 시행 횟수. 한 번의 사망으로 지면 아이템이 폭증하지 않게 막는다.</summary>
    public const uint MaxDropRolls = 16;

    private readonly Dictionary<uint, List<DropEntry>> _byMonster = new Dictionary<uint, List<DropEntry>>();
    private readonly Dictionary<uint, List<DropEntry>> _pickByMonster = new Dictionary<uint, List<DropEntry>>();
    private readonly HashSet<uint> _items = new HashSet<uint>();

    /// <summary>항목 총 수.</summary>
    public int EntryCount { get; private set; }

    /// <summary>드롭 항목을 추가한다. 값 범위는 Validate가 검사한다.</summary>
    public void Add(uint monsterId, DropEntry entry)
    {
        if (!_byMonster.TryGetValue(monsterId, out List<DropEntry>? list))
        {
            list = new List<DropEntry>(2);
            _byMonster.Add(monsterId, list);
        }
        list.Add(entry);
        _items.Add(entry.ItemId);
        ++EntryCount;
    }

    /// <summary>
    /// 택일 드롭 항목을 추가한다. 한 번의 사망에 몬스터의 택일 항목 가운데 최대 하나만 떨어진다: 1000 중 ChancePermille 구간에 맞는 항목 하나이고, 구간 합이 1000에 못 미치면 나머지는 "아무것도 안 떨어짐"이다.
    /// Rolls 는 쓰지 않는다(1).
    /// </summary>
    public void AddPick(uint monsterId, DropEntry entry)
    {
        if (!_pickByMonster.TryGetValue(monsterId, out List<DropEntry>? list))
        {
            list = new List<DropEntry>(4);
            _pickByMonster.Add(monsterId, list);
        }
        list.Add(entry);
        _items.Add(entry.ItemId);
        ++EntryCount;
    }

    /// <summary>몬스터의 택일 드롭 항목. 없으면 null.</summary>
    public IReadOnlyList<DropEntry>? FindPick(uint monsterId) => _pickByMonster.TryGetValue(monsterId, out List<DropEntry>? l) ? l : null;

    /// <summary>어떤 몬스터든 이 아이템을 떨어뜨리는가(퀘스트 표가 재료 아이템을 가리킬 때 확인한다).</summary>
    public bool DropsItem(uint itemId) => _items.Contains(itemId);

    /// <summary>몬스터 종류의 드롭 항목. 없으면 null.</summary>
    public IReadOnlyList<DropEntry>? Find(uint monsterId) => _byMonster.TryGetValue(monsterId, out List<DropEntry>? l) ? l : null;

    /// <summary>값 범위와 몬스터 참조를 검사한다. 존재하지 않는 몬스터를 가리키는 항목은 오류다.</summary>
    public bool Validate(MonsterData? monsters, out string error)
    {
        foreach (KeyValuePair<uint, List<DropEntry>> pick in _pickByMonster)
        {
            uint sum = 0;
            foreach (DropEntry e in pick.Value)
                sum += e.ChancePermille;
            if (monsters == null || monsters.FindMonster(pick.Key) == null)
            {
                error = $"drop: unknown monster id {pick.Key}";
                return false;
            }
            if (sum > 1000)
            {
                error = $"drop monster {pick.Key}: pick chances add up to {sum} (must be <= 1000)";
                return false;
            }
            foreach (DropEntry e in pick.Value)
                if (e.ItemId == 0 || e.ChancePermille < 1 || e.MinCount < 1 || e.MaxCount < e.MinCount || e.MaxCount > GameConsts.MaxItemStack)
                {
                    error = $"drop monster {pick.Key} pick item {e.ItemId}: invalid chance or counts";
                    return false;
                }
        }
        foreach (KeyValuePair<uint, List<DropEntry>> pair in _byMonster)
        {
            if (monsters == null || monsters.FindMonster(pair.Key) == null)
            {
                error = $"drop: unknown monster id {pair.Key}";
                return false;
            }

            foreach (DropEntry e in pair.Value)
            {
                if (e.ItemId == 0)
                {
                    error = $"drop monster {pair.Key}: itemId must be >= 1";
                    return false;
                }
                if (e.ChancePermille < 1 || e.ChancePermille > 1000)
                {
                    error = $"drop monster {pair.Key} item {e.ItemId}: chancePermille must be 1..1000";
                    return false;
                }
                if (e.MinCount < 1 || e.MaxCount < e.MinCount || e.MaxCount > GameConsts.MaxItemStack)
                {
                    error = $"drop monster {pair.Key} item {e.ItemId}: counts must satisfy 1 <= minCount <= maxCount <= {GameConsts.MaxItemStack}";
                    return false;
                }
                if (e.Rolls < 1 || e.Rolls > MaxDropRolls)
                {
                    error = $"drop monster {pair.Key} item {e.ItemId}: rolls must be 1..{MaxDropRolls}";
                    return false;
                }
            }
        }

        error = string.Empty;
        return true;
    }
}

/// <summary>
/// 바닥에 떨어진 아이템 하나. 존에 엔티티로 등록되어 AOI로 주변 플레이어에게 보인다.
/// 체력(MaxHp)이 수량을 겸한다: 클라이언트로 가는 스폰 패킷의 hp/maxHp가 곧 수량이다. 공격 대상이 아니다(전투 참여 종류가 아님).
/// 소유권: 드롭 직후 OwnerUntilMs까지는 OwnerId(0이면 모두)만 주울 수 있다. 수명이 다하면 사라진다.
/// </summary>
public sealed class GroundItem : ZoneEntity
{
    internal ulong _expireTimerId;      // 소멸 타이머 ID (0이면 없음)
    /// <summary>추적 목록(DropSystem.Tracked)을 훑는 쪽이 "이 시각 전에는 다시 검사하지 않는다"로 쓰는 값(자동 줍기/먹이 등). 훑는 쪽 한 곳만 쓴다.</summary>
    public ulong NextCheckMs { get; set; }
    internal int _trackIndex = -1;      // DropSystem.Tracked 목록 안의 위치 (-1이면 추적 대상이 아님)

    public GroundItem(ulong id, uint itemId, uint count, ulong ownerId, ulong ownerUntilMs)
        : base(id, EntityType.Item)
    {
        ItemId = itemId;
        Count = count;
        OwnerId = ownerId;
        OwnerUntilMs = ownerUntilMs;
        CombatStats stats = CombatStats.Default;
        stats.MaxHp = (int)Math.Min(Math.Max(count, 1u), (uint)int.MaxValue);
        SetCombatStats(stats);
    }

    public uint ItemId { get; }
    public uint Count { get; }
    public ulong OwnerId { get; }
    public ulong OwnerUntilMs { get; }

    /// <summary>다른 엔티티의 등장/퇴장에 반응할 필요가 없으므로 관찰자가 아니다 (플레이어에게는 그대로 보인다).</summary>
    protected internal override bool IsAoiWatcher() => false;
}

/// <summary>줍기 검증 결과.</summary>
public enum PickupResult : byte
{
    Ok,
    NotFound,       // 없거나 아이템이 아님
    OutOfRange,     // 줍기 거리 밖
    NotOwner,       // 소유권 시간 중이고 내 것이 아님
    Dead,           // 줍는 쪽이 사망 상태
}

/// <summary>
/// 몬스터 드롭과 지면 아이템 관리. 존(FieldZoneBase)을 상속하지 않고 참조로 쓰는 구성 요소다.
/// 존 클래스가 연결해야 하는 지점: 몬스터 사망 훅 -> OnMonsterDied(), 엔티티 제거 훅 -> OnRemoved(), 줍기 요청 -> ValidatePickup() 후 Consume().
/// 존 스레드에서만 호출한다.
/// 드롭하지 않는 경우: 소환수, 드롭 테이블에 없는 몬스터, 지면 아이템이 MaxGroundItems에 이른 경우(건너뛴 수는 SkippedFull).
/// </summary>
public sealed class DropSystem
{
    private readonly FieldZoneBase _zone;
    private readonly DropData? _data;
    private readonly Random _rng;
    private readonly List<GroundItem> _tracked = new List<GroundItem>();
    private ulong _serial;
    private int _groundCount;

    public DropSystem(FieldZoneBase zone, DropData? data)
    {
        _zone = zone;
        _data = data;
        _rng = new Random(unchecked((int)zone.ZoneId * 31 + 7));
    }

    /// <summary>드롭 직후 처치자만 주울 수 있는 시간(ms). 기본은 DropOwnerMs. 구동 전에 조정한다.</summary>
    public uint OwnerMs = GameConsts.DropOwnerMs;

    /// <summary>지면 아이템이 사라지기까지의 시간(ms). 기본은 DropLifetimeMs. 구동 전에 조정한다.</summary>
    public uint LifetimeMs = GameConsts.DropLifetimeMs;

    /// <summary>
    /// 추적할 아이템 종류를 고르는 판정. 지면 아이템이 생길 때 한 번 부르며, true 이면 Tracked 목록에 올렸다가 사라질 때(줍기/소멸/존 제거) 내린다.
    /// 자동으로 먹거나 줍는 기능(판다 먹이 등)이 지면 전체를 훑지 않고 이 목록만 보게 하려는 것이다. 구동 전에 정한다.
    /// </summary>
    public Func<uint, bool>? TrackPredicate;

    /// <summary>추적 중인 지면 아이템(순서 없음). 읽기만 하고, 순회 중에 지면 아이템을 제거하려면 먼저 복사하거나 한 번에 하나씩 처리한다.</summary>
    public IReadOnlyList<GroundItem> Tracked => _tracked;

    /// <summary>지금 바닥에 있는 아이템 수.</summary>
    public int GroundCount => _groundCount;

    /// <summary>시작 후 떨어뜨린 아이템 수 (항목 단위).</summary>
    public ulong Dropped { get; private set; }

    /// <summary>지면 아이템이 가득 차서 건너뛴 드롭 수.</summary>
    public ulong SkippedFull { get; private set; }

    /// <summary>
    /// 몬스터가 죽었을 때 호출한다. 드롭 항목마다 확률을 굴려 몬스터 주변에 아이템을 떨어뜨린다.
    /// 처치자가 플레이어면 DropOwnerMs 동안 그 플레이어만 주울 수 있다(그 외에는 처음부터 누구나).
    /// </summary>
    public void OnMonsterDied(Monster monster, ZoneEntity? killer)
    {
        if (_data == null || monster.IsSummoned)
            return;

        IReadOnlyList<DropEntry>? entries = _data.Find(monster.Template.Id);
        IReadOnlyList<DropEntry>? pick = _data.FindPick(monster.Template.Id);
        if (entries == null && pick == null)
            return;

        ulong ownerId = killer != null && killer.Type == EntityType.Player ? killer.Id : 0;
        if (pick != null)                           // 택일: 구간 하나에 걸리면 그 항목만, 합계 밖이면 없음
        {
            int r = _rng.Next(1000), acc = 0;
            for (int i = 0; i < pick.Count; ++i)
            {
                acc += (int)pick[i].ChancePermille;
                if (r >= acc)
                    continue;
                DropEntry e = pick[i];
                uint count = e.MinCount == e.MaxCount ? e.MinCount : e.MinCount + (uint)_rng.Next((int)(e.MaxCount - e.MinCount + 1));
                SpawnItem(e.ItemId, count, monster.Pos, ownerId);
                break;
            }
        }
        if (entries == null)
            return;
        for (int i = 0; i < entries.Count; ++i)
        {
            DropEntry e = entries[i];
            for (uint roll = 0; roll < e.Rolls; ++roll)
            {
                if (_rng.Next(1000) >= (int)e.ChancePermille)
                    continue;

                uint count = e.MinCount == e.MaxCount ? e.MinCount : e.MinCount + (uint)_rng.Next((int)(e.MaxCount - e.MinCount + 1));
                SpawnItem(e.ItemId, count, monster.Pos, ownerId);
            }
        }
    }

    /// <summary>
    /// 지면 아이템을 만든다. 위치는 center 주변 DropScatterRadius 안의 걸을 수 있는 지점이며 못 찾으면 center를 쓴다.
    /// 가득 찼거나 둘 곳이 없으면 null.
    /// </summary>
    public GroundItem? SpawnItem(uint itemId, uint count, Vec2 center, ulong ownerId)
    {
        if (itemId == 0 || count == 0)
            return null;

        if (_groundCount >= (int)GameConsts.MaxGroundItems)
        {
            ++SkippedFull;
            return null;
        }

        Vec2 pos = center;
        for (int tries = 0; tries < 8; ++tries)
        {
            Vec2 p = ZoneRandom.PointInDisc(_rng, center, (float)GameConsts.DropScatterRadius);
            if (_zone.IsWalkable(p) && (_zone.BlockMap == null || _zone.BlockMap.IsSegmentClear(center, p)))
            {
                pos = p;
                break;
            }
        }

        ulong nowMs = _zone.NowMs;
        GroundItem item = new GroundItem(ItemIds.Base | ++_serial, itemId, count, ownerId, ownerId != 0 ? nowMs + OwnerMs : 0);
        item.SetSpawnPos(pos);
        if (_zone.AddEntityBase(item) == null)
            return null;

        ++_groundCount;
        ++Dropped;
        if (TrackPredicate != null && TrackPredicate(itemId))
        {
            item._trackIndex = _tracked.Count;
            _tracked.Add(item);
        }

        ulong id = item.Id;
        item._expireTimerId = _zone.ScheduleTimer(LifetimeMs, zone =>
        {
            FieldZoneBase z = (FieldZoneBase)zone;
            if (z.FindEntityBase(id) is GroundItem g && ReferenceEquals(g, item))
            {
                g._expireTimerId = 0;
                z.RemoveEntity(id);
            }
        });

        // 타이머를 걸 수 없으면 영구히 남아 지면 칸을 차지하지 않도록 바로 치운다.
        if (item._expireTimerId == 0)
        {
            LogManager.Error("[DropSystem] expire timer failed; removing item. zoneId={0}, entityId={1}", _zone.ZoneId, id);
            _zone.RemoveEntity(id);
            return null;
        }
        return item;
    }

    /// <summary>
    /// 줍기 요청을 검증한다. 사망 -> 존재/종류 -> 소유권 -> 거리 순이다(싼 검사 먼저).
    /// 거리는 PickupRange에 위치 허용 오차(기본 오차 + 속도 x 최대 지연)를 더해 본다.
    /// </summary>
    public PickupResult ValidatePickup(ZoneEntity picker, ulong entityId, out GroundItem? item)
    {
        item = null;
        if (!picker.IsAlive)
            return PickupResult.Dead;

        if (_zone.FindEntityBase(entityId) is not GroundItem g)
            return PickupResult.NotFound;

        if (g.OwnerId != 0 && g.OwnerId != picker.Id && _zone.NowMs < g.OwnerUntilMs)
            return PickupResult.NotOwner;

        FieldZoneConfig cfg = _zone.FieldConfig;
        float reach = (float)GameConsts.PickupRange + cfg.PosToleranceBase + (picker.IsMoving ? picker.Speed : 0.0f) * (float)cfg.MaxLatencyMs * 0.001f;
        if (!(Vec2.DistanceSq(picker.Pos, g.Pos) <= reach * reach))
            return PickupResult.OutOfRange;

        item = g;
        return PickupResult.Ok;
    }

    /// <summary>검증을 통과한 아이템을 바닥에서 치운다. AOI 이탈 통지로 주변 플레이어에게 디스폰이 나간다.</summary>
    public void Consume(GroundItem item) => _zone.RemoveEntity(item.Id);

    /// <summary>엔티티가 존에서 제거되기 직전에 호출한다. 지면 아이템이면 소멸 타이머를 취소하고 개수를 줄인다.</summary>
    public void OnRemoved(ZoneEntity entity)
    {
        if (entity is not GroundItem g)
            return;

        if (g._expireTimerId != 0)
        {
            _zone.CancelTimer(g._expireTimerId);
            g._expireTimerId = 0;
        }
        if (_groundCount > 0)
            --_groundCount;

        int index = g._trackIndex;
        if (index >= 0)
        {
            // 마지막 항목을 빈 자리로 옮겨 O(1)로 내린다.
            int last = _tracked.Count - 1;
            GroundItem moved = _tracked[last];
            _tracked[index] = moved;
            moved._trackIndex = index;
            _tracked.RemoveAt(last);
            g._trackIndex = -1;
        }
    }
}
