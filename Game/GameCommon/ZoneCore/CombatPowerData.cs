// CombatPowerData.cs : 전투력(Combat Power) 계산 규칙. 능력치를 가중치로 합친 표시/비교용 숫자이며 실제 전투 계산에는 쓰지 않는다.
using System;

namespace Game.ZoneCore;

/// <summary>
/// 전투력 가중치와 계산식. 서버 구동 때 CombatPower.json 에서 읽고(없으면 기본값), 이후 바뀌지 않는다.
/// <code>
/// 전투력 = 초당 공격력 × OffenseWeight + 방어력 × DefenseWeight + 최대 체력 × MaxHpWeight + 최대 MP × MaxMpWeight
///        + (체력 회복 + MP 회복) × RegenWeight + 보유 스킬 수 × SkillWeight
/// 초당 공격력 = 공격력 × 1000 / 공격 간격(ms)
/// </code>
/// 입력은 레벨 배율이 적용된 기본 능력치(CombatStats)이며 상태 효과(버프/디버프)와 보호막은 넣지 않는다.
/// 그래서 전투 중 버프를 걸었다 풀어도 값이 흔들리지 않고, 랭킹/입장 조건 같은 비교에 그대로 쓸 수 있다.
/// 모든 가중치는 0 이상이며 0이면 그 항목은 전투력에 반영되지 않는다. 결과는 소수점 아래를 버리고 uint 범위로 묶는다.
/// JSON 은 속성 이름과 정확히 같은 키만 허용한다(JsonTableLoader).
/// </summary>
public sealed class CombatPowerData
{
    public const double MaxWeight = 1_000_000.0;        // 가중치 상한. 큰 능력치와 곱해도 double 범위 안이고 의미 있는 값이다

    public double OffenseWeight { get; set; } = 10.0;   // 초당 공격력 1당
    public double DefenseWeight { get; set; } = 5.0;    // 방어력 1당
    public double MaxHpWeight { get; set; } = 1.0;      // 최대 체력 1당
    public double MaxMpWeight { get; set; } = 0.5;      // 최대 MP 1당
    public double RegenWeight { get; set; } = 2.0;      // 초당 자연 회복량(체력+MP) 1당
    public double SkillWeight { get; set; } = 20.0;     // 보유 스킬 하나당

    public CombatPowerData Clone() => (CombatPowerData)MemberwiseClone();

    /// <summary>가중치가 유한하고 0..MaxWeight 인지 검사한다. 첫 오류에서 멈춘다.</summary>
    public bool Validate(out string error)
    {
        error = string.Empty;
        return Check(OffenseWeight, nameof(OffenseWeight), ref error)
            && Check(DefenseWeight, nameof(DefenseWeight), ref error)
            && Check(MaxHpWeight, nameof(MaxHpWeight), ref error)
            && Check(MaxMpWeight, nameof(MaxMpWeight), ref error)
            && Check(RegenWeight, nameof(RegenWeight), ref error)
            && Check(SkillWeight, nameof(SkillWeight), ref error);
    }

    private static bool Check(double v, string name, ref string error)
    {
        if (double.IsFinite(v) && v >= 0.0 && v <= MaxWeight)
            return true;
        error = $"combat power: {name} must be in 0..{MaxWeight:F0}";
        return false;
    }

    /// <summary>전투력의 항목별 점수(가중치를 곱한 값, 버리기 전). Total 은 항목 합을 버리고 uint 로 묶은 값이라 Calculate 와 항상 같다.</summary>
    public readonly struct Breakdown
    {
        public Breakdown(double offense, double defense, double hp, double mp, double regen, double skill)
        {
            Offense = offense; Defense = defense; Hp = hp; Mp = mp; Regen = regen; Skill = skill;
            double v = offense + defense + hp + mp + regen + skill;
            Total = !(v > 0.0) ? 0u : v >= uint.MaxValue ? uint.MaxValue : (uint)v;
        }

        public double Offense { get; }
        public double Defense { get; }
        public double Hp { get; }
        public double Mp { get; }
        public double Regen { get; }
        public double Skill { get; }
        public uint Total { get; }
    }

    /// <summary>능력치와 보유 스킬 수로 항목별 점수를 구한다(시험/관리 도구의 계산 과정 보기). Calculate 는 이 합이다.</summary>
    /// <param name="skillCount">보유 스킬 수(장착 여부와 무관)</param>
    public Breakdown Explain(in CombatStats stats, int skillCount)
    {
        double interval = Math.Max(1u, stats.AttackIntervalMs);
        double perSec = Math.Max(0, stats.Attack) * 1000.0 / interval;
        return new Breakdown(
            perSec * OffenseWeight,
            Math.Max(0, stats.Defense) * DefenseWeight,
            Math.Max(0, stats.MaxHp) * MaxHpWeight,
            Math.Max(0, stats.MaxMp) * MaxMpWeight,
            (Math.Max(0, stats.HpRegen) + (double)Math.Max(0, stats.MpRegen)) * RegenWeight,
            Math.Max(0, skillCount) * SkillWeight);
    }

    /// <summary>
    /// 능력치와 보유 스킬 수로 전투력을 계산한다. 능력치는 SetCombatStats 가 보정한 값을 기대하지만, 음수/0 간격이 들어와도 안전하게 0 이상으로 본다.
    /// </summary>
    /// <param name="skillCount">보유 스킬 수(장착 여부와 무관)</param>
    public uint Calculate(in CombatStats stats, int skillCount) => Explain(stats, skillCount).Total;
}
