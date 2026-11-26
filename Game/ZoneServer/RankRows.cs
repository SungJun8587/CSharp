// RankRows.cs : Rank.json(계급표)과 RankRule.json(공적치 규칙)의 행 형식과 서버가 쓰는 계급 데이터. 손으로 쓴 파일이다.
// 시트 헤더(Hero.xlsx): Rank(Rank:uint[0..], Name:string, MinLevel:uint, Merit:uint, AttackPermille:uint, DefensePermille:uint, HpPermille:uint)
//                       RankRule(MeritExpDivisor:uint[1..], BossMeritMultiplier:uint[1..])
// 서버는 진급 조건과 능력치 보너스만 쓰고, 이름은 클라이언트가 같은 표에서 읽어 보여 준다(RankRule 은 서버만 읽는다).
using System.Collections.Generic;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed class RankRow
{
    public const string FileName = "Rank.json";

    public uint Rank { get; set; }                  // 계급 번호(0 = 훈련병부터 빠짐없이 이어진다)
    public string Name { get; set; } = string.Empty;
    public uint MinLevel { get; set; }              // 이 계급으로 오르는 데 필요한 영웅 레벨
    public uint Merit { get; set; }                 // 이 계급으로 오르는 데 필요한 누적 공적치(진급해도 줄지 않는다)
    public uint AttackPermille { get; set; }        // 이 계급이 주는 능력치 보너스(천분율). 계급이 오르면 더 큰 값이다
    public uint DefensePermille { get; set; }
    public uint HpPermille { get; set; }
}

public sealed class RankTable
{
    public List<RankRow> Rank { get; set; } = new List<RankRow>();
}

public sealed class RankRuleRow
{
    public const string FileName = "RankRule.json";

    public uint MeritExpDivisor { get; set; }       // 몬스터 경험치를 이 값으로 나눈 몫이 공적치(최소 1)
    public uint BossMeritMultiplier { get; set; }   // 보스는 공적치에 이 배수를 곱한다
}

public sealed class RankRuleTable
{
    public List<RankRuleRow> RankRule { get; set; } = new List<RankRuleRow>();
}

/// <summary>계급 데이터. 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다. 비어 있으면(Enabled 가 거짓) 계급 기능이 꺼진다.</summary>
public sealed class RankData
{
    /// <summary>계급 수의 상한(계급 번호는 1바이트로 보내고, 저장 패킷의 한계와 맞춘다).</summary>
    public const int MaxRanks = 32;

    private readonly List<RankRow> _rows = new List<RankRow>();
    private uint _expDivisor = 10, _bossMultiplier = 20;

    public bool Enabled => _rows.Count > 0;
    public int Count => _rows.Count;

    /// <summary>계급을 다음 번호로 붙인다. 번호가 이어지지 않거나, 레벨/공적치/보너스가 줄거나, 이름이 비면 거절.</summary>
    public bool Add(RankRow r)
    {
        if (_rows.Count >= MaxRanks || r.Rank != (uint)_rows.Count || r.Name.Length == 0 || r.AttackPermille > 10000 || r.DefensePermille > 10000 || r.HpPermille > 10000)
            return false;
        if (_rows.Count == 0)
        {
            if (r.Merit != 0 || r.AttackPermille != 0 || r.DefensePermille != 0 || r.HpPermille != 0)
                return false;           // 첫 계급(훈련병)은 조건도 보너스도 없다
        }
        else
        {
            RankRow p = _rows[_rows.Count - 1];
            if (r.MinLevel < p.MinLevel || r.Merit < p.Merit || r.AttackPermille < p.AttackPermille || r.DefensePermille < p.DefensePermille || r.HpPermille < p.HpPermille)
                return false;
        }
        _rows.Add(r);
        return true;
    }

    public bool SetRule(uint expDivisor, uint bossMultiplier)
    {
        if (expDivisor == 0 || bossMultiplier == 0 || bossMultiplier > 10000)
            return false;
        _expDivisor = expDivisor;
        _bossMultiplier = bossMultiplier;
        return true;
    }

    public RankRow? Find(uint rank) => rank < (uint)_rows.Count ? _rows[(int)rank] : null;

    /// <summary>저장된 계급을 표에 맞게 보정한다(표가 줄었으면 가장 높은 계급, 표가 없으면 0).</summary>
    public byte Clamp(uint rank) => _rows.Count == 0 ? (byte)0 : (byte)System.Math.Min(rank, (uint)_rows.Count - 1);

    /// <summary>몬스터 하나를 잡았을 때 쌓는 공적치(경험치 / 나누는 값, 최소 1. 보스는 배수). 경험치 보상이 없는(0) 몬스터는 0 이다.</summary>
    public uint MeritFor(uint monsterExp, bool boss)
    {
        if (monsterExp == 0)
            return 0;
        ulong m = System.Math.Max(1u, monsterExp / _expDivisor);
        if (boss)
            m *= _bossMultiplier;
        return (uint)System.Math.Min(m, 1000000UL);
    }

    /// <summary>계급이 주는 보너스를 영웅 능력치에 더한다(공격/방어/체력). 계급이 없으면 그대로.</summary>
    public CombatStats ApplyHeroBonus(CombatStats s, uint rank)
    {
        RankRow? r = Find(rank);
        if (r == null)
            return s;
        s.Attack = CombatStats.AddPermille(s.Attack, r.AttackPermille);
        s.Defense = CombatStats.AddPermille(s.Defense, r.DefensePermille);
        s.MaxHp = CombatStats.AddPermille(s.MaxHp, r.HpPermille);
        return s;
    }
}
