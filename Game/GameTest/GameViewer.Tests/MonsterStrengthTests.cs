using System;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;

namespace GameViewer.Tests
{
    /// <summary>몬스터 강함 단계: 전투력 식, 내 전투력 대비 경계, 가중치 파일 읽기, 몬스터 표 연동.</summary>
    public static class MonsterStrengthTests
    {
        public static void Tiers()
        {
            T.Check(MonsterStrength.Tier(100, 0) == StrengthTier.Unknown && MonsterStrength.Tier(0, 100) == StrengthTier.Unknown, "unknown when either power is unknown");
            T.Check(MonsterStrength.Tier(49, 100) == StrengthTier.Weak && MonsterStrength.Tier(50, 100) == StrengthTier.Even, "0.5 is the weak/even border");
            T.Check(MonsterStrength.Tier(120, 100) == StrengthTier.Even && MonsterStrength.Tier(121, 100) == StrengthTier.Strong, "1.2 is the even/strong border");
            T.Check(MonsterStrength.Tier(200, 100) == StrengthTier.Strong && MonsterStrength.Tier(201, 100) == StrengthTier.Deadly, "2.0 is the strong/deadly border");
            T.Check(MonsterStrength.Tier(uint.MaxValue, 1) == StrengthTier.Deadly, "huge ratio stays deadly");
            T.Check(MonsterStrength.Label(StrengthTier.Weak) == "약함" && MonsterStrength.Label(StrengthTier.Even) == "비슷함" && MonsterStrength.Label(StrengthTier.Strong) == "강함" && MonsterStrength.Label(StrengthTier.Deadly) == "매우 강함" && MonsterStrength.Label(StrengthTier.Unknown) == "", "labels");
            T.Check(MonsterStrength.Rgb(StrengthTier.Unknown) == -1 && MonsterStrength.Rgb(StrengthTier.Deadly) == 0xFF5050 && MonsterStrength.Rgb(StrengthTier.Weak) != MonsterStrength.Rgb(StrengthTier.Strong), "colors");
        }

        public static void HelpTexts()
        {
            T.Check(MonsterStrength.RangeText(StrengthTier.Weak) == "0.5배 미만" && MonsterStrength.RangeText(StrengthTier.Even) == "0.5~1.2배" && MonsterStrength.RangeText(StrengthTier.Strong) == "1.2~2배" && MonsterStrength.RangeText(StrengthTier.Deadly) == "2배 초과" && MonsterStrength.RangeText(StrengthTier.Unknown) == "", "range texts follow the border constants");
            T.Check(MonsterStrength.RatioText(315, 100) == "내 전투력의 3.15배" && MonsterStrength.RatioText(150, 100) == "내 전투력의 1.5배" && MonsterStrength.RatioText(0, 100) == "" && MonsterStrength.RatioText(100, 0) == "", "ratio text");
            MonsterRow r = new MonsterRow { Id = 1, Name = "슬라임", MaxHp = 1358, Attack = 16, Defense = 11, AttackRange = 3.0, Speed = 4.5, AggroRange = 8.5, AttackIntervalMs = 1500 };
            var l = MonsterStrength.StatLines(r);
            T.Check(l.Count == 7 && l[0].Key == "체력" && l[0].Value == "1,358" && l[1].Value == "16" && l[2].Value == "11" && l[3].Key == "공격 간격" && l[3].Value == "1.5초" && l[4].Value == "3" && l[5].Value == "4.5" && l[6].Value == "8.5", "stat lines");
            r.AttackIntervalMs = 0;
            T.Check(MonsterStrength.StatLines(r)[3].Value == "-" && MonsterStrength.StatLines(null).Count == 0, "no interval -> dash, null row -> no lines");
        }

        public static void Power()
        {
            CombatPowerRule r = new CombatPowerRule();
            T.Check(r.OfMonster(12, 3, 150, 800) == 15 * 10 + 3 * 5 + 150, "attack per second x10 + defense x5 + hp x1 (= 315)");
            T.Check(r.OfMonster(0, 0, 0, 0) == 0 && r.OfMonster(-5, -5, -5, 1000) == 0, "negative or empty stats give 0");
            T.Check(r.OfMonster(1, 0, 0, 0) == 10000, "a zero attack interval counts as 1 ms");
            T.Check(r.OfMonster(int.MaxValue, int.MaxValue, int.MaxValue, 1) == uint.MaxValue, "clamped to uint");

            GameData d = new GameData();
            d.Monsters[7] = new MonsterRow { Id = 7, Name = "늑대", MaxHp = 150, Attack = 12, Defense = 3, AttackIntervalMs = 800 };
            T.Check(d.MonsterPower(7) == 315 && d.MonsterPower(999) == 0, "monster table -> power (missing monster 0)");
            T.Check(d.MonsterTier(7, 315) == StrengthTier.Even && d.MonsterTier(7, 1000) == StrengthTier.Weak && d.MonsterTier(7, 100) == StrengthTier.Deadly && d.MonsterTier(999, 100) == StrengthTier.Unknown, "tier against my power");
            d.CombatPower = new CombatPowerRule { OffenseWeight = 0, DefenseWeight = 0, MaxHpWeight = 2 };
            T.Check(d.MonsterPower(7) == 315, "power is remembered once computed");
        }

        public static void Weights()
        {
            GameData d = GameData.Load(name => name == "CombatPower" ? "{ \"OffenseWeight\": 20, \"DefenseWeight\": 1.5, \"MaxHpWeight\": 0 }" : null, 1);
            T.Check(d.CombatPower.OffenseWeight == 20 && d.CombatPower.DefenseWeight == 1.5 && d.CombatPower.MaxHpWeight == 0, "weights come from CombatPower.json");
            GameData bad = GameData.Load(name => name == "CombatPower" ? "{ \"OffenseWeight\": -1 }" : null, 1);
            T.Check(bad.CombatPower.OffenseWeight == 10 && bad.CombatPower.DefenseWeight == 5 && bad.CombatPower.MaxHpWeight == 1, "negative weight -> defaults");
            GameData none = GameData.Load(name => null, 1);
            T.Check(none.CombatPower.OffenseWeight == 10, "missing file -> defaults");
            GameData broken = GameData.Load(name => name == "CombatPower" ? "not json" : null, 1);
            T.Check(broken.CombatPower.MaxHpWeight == 1, "broken file -> defaults");
        }
    }
}
