// DropGroups.cs : DropGroup.json(드롭 그룹표)을 읽어 몬스터별 드롭으로 푼다. 몬스터는 Monster 표의 DropGroupId 로 그룹 하나를 가리키고(0이면 드롭 없음), 같은 그룹을 여러 몬스터가 같이 쓴다.
// 그룹의 행은 Kind 로 종류가 갈린다. 아이템은 1(택일)과 2(독립), 장비 3, 장신구 4이다.
//   Kind 1 택일 아이템: RefId = 아이템 번호. 그룹 안의 택일 행들은 한 번의 사망에 최대 하나만 떨어지고(ChancePermille 가 1000 중 구간, 합이 1000에 못 미치면 나머지는 아무것도 안 떨어짐) 수량은 MinCount..MaxCount 이다.
//   Kind 2 독립 아이템: RefId = 아이템 번호. 행마다 독립으로 ChancePermille 를 Rolls 번 굴린다(대나무처럼 택일과 따로 떨어지는 것).
//   Kind 3 장비: RefId = 부위(0~4 또는 255=아직 없는 부위 아무거나), Tier = 단계(1~6). 택일/독립 아이템과 따로 굴린다.
//   Kind 4 장신구: RefId = 종류(0~5 또는 255), Tier = 단계(1~6). 따로 굴린다.
using System;
using System.Collections.Generic;
using Core.Util;
using Game.Generated;
using Game.ZoneCore;

namespace Game.ZoneServer;

public static class DropGroupKind
{
    public const uint ItemPick = 1, ItemEach = 2, Equip = 3, Accessory = 4;
}

/// <summary>몬스터에 연결된 드롭 그룹 행들(몬스터 번호별). 로더가 한 번 만들어 세 드롭 데이터(아이템/장비/장신구)로 나눠 준다.</summary>
public sealed class DropGroupSet
{
    private readonly Dictionary<uint, uint> _groupOf = new Dictionary<uint, uint>();
    private readonly Dictionary<uint, List<DropGroupRow>> _rows = new Dictionary<uint, List<DropGroupRow>>();

    public bool HasRows => _rows.Count > 0;

    /// <summary>(몬스터 번호, 그 몬스터의 그룹 행들)을 돌려준다. 그룹이 없는 몬스터는 건너뛴다.</summary>
    public IEnumerable<KeyValuePair<uint, List<DropGroupRow>>> ByMonster()
    {
        foreach (KeyValuePair<uint, uint> m in _groupOf)
            if (_rows.TryGetValue(m.Value, out List<DropGroupRow>? list))
                yield return new KeyValuePair<uint, List<DropGroupRow>>(m.Key, list);
    }

    /// <summary>
    /// dir 의 DropGroup.json 과 Monster.json(DropGroupId)을 읽는다. 둘 다 없으면 빈 집합이다. 행 범위, 종류별 규칙, 택일 합계, 존재하지 않는 그룹 참조가 틀리면 null 과 이유를 돌려준다.
    /// </summary>
    public static DropGroupSet? Load(string dir, out string error)
    {
        error = string.Empty;
        DropGroupSet set = new DropGroupSet();
        GameDataLoader.ReadResult read = GameDataLoader.ReadOptional(dir, DropGroupRow.FileName, out DropGroupTable? table, (t, e) => t.Validate(e));
        if (read == GameDataLoader.ReadResult.Failed)
        {
            error = "DropGroup.json is invalid";
            return null;
        }
        if (read == GameDataLoader.ReadResult.Ok)
        {
            foreach (DropGroupRow r in table!.DropGroup)
            {
                string why = RowRule(r);
                if (why.Length != 0)
                {
                    error = $"DropGroup {r.GroupId}: {why}";
                    return null;
                }
                if (!set._rows.TryGetValue(r.GroupId, out List<DropGroupRow>? list))
                    set._rows.Add(r.GroupId, list = new List<DropGroupRow>(4));
                list.Add(r);
            }
            foreach (KeyValuePair<uint, List<DropGroupRow>> g in set._rows)
            {
                uint sum = 0;
                foreach (DropGroupRow r in g.Value)
                    if (r.Kind == DropGroupKind.ItemPick)
                        sum += r.ChancePermille;
                if (sum > 1000)
                {
                    error = $"DropGroup {g.Key}: pick chances add up to {sum} (must be <= 1000)";
                    return null;
                }
            }
        }

        GameDataLoader.ReadResult mread = GameDataLoader.ReadOptional(dir, MonsterRow.FileName, out MonsterTable? monsters, (t, e) => { });
        if (mread == GameDataLoader.ReadResult.Failed)
        {
            error = "Monster.json is invalid";
            return null;
        }
        if (mread == GameDataLoader.ReadResult.Ok)
            foreach (MonsterRow m in monsters!.Monster)
            {
                if (m.DropGroupId == 0)
                    continue;
                if (!set._rows.ContainsKey(m.DropGroupId))
                {
                    error = $"monster {m.Id}: unknown drop group {m.DropGroupId}";
                    return null;
                }
                set._groupOf[m.Id] = m.DropGroupId;
            }
        return set;
    }

    private static string RowRule(DropGroupRow r)
    {
        switch (r.Kind)
        {
            case DropGroupKind.ItemPick:
            case DropGroupKind.ItemEach:
                if (r.RefId < 1) return "item id must be >= 1";
                if (r.Tier != 0) return "tier must be empty for an item row";
                if (r.MaxCount < r.MinCount) return "maxCount must be >= minCount";
                if (r.Kind == DropGroupKind.ItemPick && r.Rolls != 1) return "a pick row has rolls 1";
                return string.Empty;
            case DropGroupKind.Equip:
            case DropGroupKind.Accessory:
                if (r.Tier < 1 || r.Tier > 6) return "tier must be 1..6";
                return string.Empty;
        }
        return "unknown kind";
    }
}
