// TierDrops.cs : 단계가 있는 아이템(장비, 장신구)의 드롭표와 처치 드롭 굴림이 같이 쓰는 부분.
// 두 표는 "몬스터 -> (칸, 단계, 확률) 행들" 구조와 검증, 굴리는 규칙이 같고 칸의 이름(부위/종류)과 칸 수만 다르다. 행 형식(JSON 필드 이름)은 각 표가 그대로 둔다.
using System;
using System.Collections.Generic;
using Game.ZoneCore;

namespace Game.ZoneServer;

/// <summary>드롭표 행의 공통 모양. Group 은 부위(장비)나 종류(장신구) 번호다.</summary>
public interface ITierDropRow
{
    uint MonsterId { get; }
    uint Group { get; }
    uint Tier { get; }
    uint ChancePermille { get; }
}

/// <summary>
/// 몬스터별 단계 아이템 드롭. 로드가 끝나면 바꾸지 않으며 존들이 같이 쓴다.
/// 칸 번호는 0 이상 groups 미만이거나 any(처치자가 그 단계를 아직 갖지 않은 칸 중 하나를 무작위로 고른다)이어야 하고, 단계는 1~maxTier, 확률은 1..1000 이다.
/// </summary>
public abstract class TierDropData<TRow> where TRow : ITierDropRow
{
    private readonly Dictionary<uint, List<TRow>> _byMonster = new Dictionary<uint, List<TRow>>();
    private readonly uint _groups, _maxTier, _any;

    public int Count { get; private set; }

    protected TierDropData(uint groups, uint maxTier, uint any)
    {
        _groups = groups;
        _maxTier = maxTier;
        _any = any;
    }

    /// <summary>행을 더한다. 값 범위가 틀리면 false.</summary>
    public bool Add(TRow r)
    {
        if (r.MonsterId == 0 || (r.Group >= _groups && r.Group != _any) || r.Tier < 1 || r.Tier > _maxTier || r.ChancePermille < 1 || r.ChancePermille > 1000)
            return false;
        if (!_byMonster.TryGetValue(r.MonsterId, out List<TRow>? list))
            _byMonster.Add(r.MonsterId, list = new List<TRow>(2));
        list.Add(r);
        ++Count;
        return true;
    }

    public IReadOnlyList<TRow>? Find(uint monsterId) => _byMonster.TryGetValue(monsterId, out List<TRow>? l) ? l : null;

    /// <summary>
    /// 몬스터 참조와, 아이템 표가 켜져 있으면 행의 칸/단계가 그 표에 있는지 검사한다. 틀리면 이유를 돌려준다.
    /// label 은 "equip" 같은 종류 이름, groupName 은 "slot"/"kind", tableName 은 "Equip"/"Accessory" 이다(오류 문장에만 쓴다).
    /// </summary>
    protected bool ValidateCore(MonsterData monsters, bool tableEnabled, Func<uint, uint, bool> canWear, string label, string groupName, string tableName, out string error)
    {
        foreach (KeyValuePair<uint, List<TRow>> pair in _byMonster)
        {
            if (monsters.FindMonster(pair.Key) == null)
            {
                error = $"{label} drop: unknown monster id {pair.Key}";
                return false;
            }
            if (!tableEnabled)
                continue;
            foreach (TRow r in pair.Value)
            {
                bool any = r.Group == _any, ok = false;
                for (uint g = any ? 0u : r.Group, last = any ? _groups - 1 : r.Group; g <= last && !ok; ++g)
                    ok = canWear(g, r.Tier);
                if (!ok)
                {
                    error = $"{label} drop monster {pair.Key}: {groupName} {r.Group} tier {r.Tier} is not in the {tableName} table";
                    return false;
                }
            }
        }
        error = string.Empty;
        return true;
    }
}

/// <summary>드롭 굴림이 아이템 종류마다 다른 부분(칸 수, 갖고 있는지, 갖게 하기). 값 형식(struct)으로 구현해 호출마다 할당이 없다.</summary>
public interface ITierDropRules
{
    uint Groups { get; }
    uint Any { get; }
    bool CanWear(uint group, uint tier);
    bool Owns(uint group, uint tier);
    /// <summary>이 칸/단계를 갖게 한다. 같은 처치의 뒤 행이 이미 가진 것으로 보도록 굴리는 도중에 바로 불린다.</summary>
    void Grant(uint group, uint tier);
}

public static class TierDrops
{
    /// <summary>
    /// 처치 드롭표대로 행마다 독립적으로 굴려 맞으면 갖게 한다. 이미 갖고 있거나 표에 없는 칸/단계는 나오지 않고,
    /// Any 행은 그 단계를 아직 갖지 않은 칸 중 하나를 고른다(저수지 표본 추출: 후보를 모으지 않고 한 번에 고른다). 한 번에 gainGroup.Length 개까지만 준다.
    /// 얻은 (칸, 단계)를 gainGroup/gainTier 에 순서대로 적고 개수를 돌려준다.
    /// </summary>
    public static int Roll<TRow, TRules>(IReadOnlyList<TRow> rows, Random rng, TRules rules, Span<byte> gainGroup, Span<byte> gainTier)
        where TRow : ITierDropRow
        where TRules : struct, ITierDropRules
    {
        int gained = 0;
        for (int i = 0; i < rows.Count && gained < gainGroup.Length; ++i)
        {
            TRow r = rows[i];
            if (rng.Next(1000) >= (int)r.ChancePermille)
                continue;

            uint group = r.Group;
            if (group == rules.Any)
            {
                int seen = 0;
                for (uint g = 0; g < rules.Groups; ++g)
                {
                    if (!rules.CanWear(g, r.Tier) || rules.Owns(g, r.Tier))
                        continue;
                    if (rng.Next(++seen) == 0)
                        group = g;
                }
                if (group == rules.Any)
                    continue;
            }
            else if (!rules.CanWear(group, r.Tier) || rules.Owns(group, r.Tier))
                continue;

            rules.Grant(group, r.Tier);
            gainGroup[gained] = (byte)group;
            gainTier[gained] = (byte)r.Tier;
            ++gained;
        }
        return gained;
    }
}
