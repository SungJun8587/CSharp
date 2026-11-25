//***************************************************************************
// MonsterStrength.cs : 몬스터가 내 영웅보다 얼마나 센지 보여 주기 위한 "강함 단계".
// 몬스터 전투력을 서버와 같은 식(GameCommon/ZoneCore/CombatPowerData.cs)으로 구하고, 내 전투력과의 비율로 네 단계로 나눈다.
// 몬스터에는 MP/회복/스킬 항목이 없으므로 초당 공격력, 방어력, 최대 체력 세 항목만 쓴다. 표시용일 뿐 전투 계산에는 쓰지 않는다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using GameViewer.Core.Data;

namespace GameViewer.Core.Logic
{
    /// <summary>강함 단계. Unknown 은 내 전투력을 아직 모를 때(표시하지 않는다).</summary>
    public enum StrengthTier { Unknown = 0, Weak = 1, Even = 2, Strong = 3, Deadly = 4 }

    /// <summary>전투력 가중치(CombatPower.json 과 같은 값. 파일이 없으면 서버 기본값).</summary>
    public sealed class CombatPowerRule
    {
        public double OffenseWeight = 10.0, DefenseWeight = 5.0, MaxHpWeight = 1.0;

        /// <summary>몬스터 능력치로 전투력을 구한다(서버 CombatPowerData.Calculate 에서 MP/회복/스킬이 0 인 경우와 같다).</summary>
        public uint OfMonster(int attack, int defense, int maxHp, uint attackIntervalMs)
        {
            double perSec = Math.Max(0, attack) * 1000.0 / Math.Max(1u, attackIntervalMs);
            double v = perSec * OffenseWeight + Math.Max(0, defense) * DefenseWeight + Math.Max(0, maxHp) * MaxHpWeight;
            if (!(v > 0.0)) return 0;
            return v >= uint.MaxValue ? uint.MaxValue : (uint)v;
        }
    }

    public static class MonsterStrength
    {
        /// <summary>내 전투력 대비 비율의 경계: 0.5 미만 약함, 1.2 이하 비슷함, 2.0 이하 강함, 그 위는 매우 강함.</summary>
        public const double WeakBelow = 0.5, EvenUpTo = 1.2, StrongUpTo = 2.0;

        public static StrengthTier Tier(uint monsterPower, uint myPower)
        {
            if (myPower == 0 || monsterPower == 0) return StrengthTier.Unknown;
            double r = monsterPower / (double)myPower;
            if (r < WeakBelow) return StrengthTier.Weak;
            if (r <= EvenUpTo) return StrengthTier.Even;
            if (r <= StrongUpTo) return StrengthTier.Strong;
            return StrengthTier.Deadly;
        }

        public static string Label(StrengthTier t)
        {
            switch (t)
            {
                case StrengthTier.Weak: return "약함";
                case StrengthTier.Even: return "비슷함";
                case StrengthTier.Strong: return "강함";
                case StrengthTier.Deadly: return "매우 강함";
                default: return "";
            }
        }

        /// <summary>도움말/범례용: 단계가 되는 비율 구간(경계 상수에서 만든다). 예: "0.5배 미만", "0.5~1.2배", "1.2~2배", "2배 초과".</summary>
        public static string RangeText(StrengthTier t)
        {
            switch (t)
            {
                case StrengthTier.Weak: return Num(WeakBelow) + "배 미만";
                case StrengthTier.Even: return Num(WeakBelow) + "~" + Num(EvenUpTo) + "배";
                case StrengthTier.Strong: return Num(EvenUpTo) + "~" + Num(StrongUpTo) + "배";
                case StrengthTier.Deadly: return Num(StrongUpTo) + "배 초과";
                default: return "";
            }
        }

        /// <summary>"내 전투력의 1.4배" (둘 중 하나라도 모르면 빈 글).</summary>
        public static string RatioText(uint monsterPower, uint myPower)
        {
            if (myPower == 0 || monsterPower == 0) return "";
            return "내 전투력의 " + (monsterPower / (double)myPower).ToString("0.0#", CultureInfo.InvariantCulture) + "배";
        }

        private static string Num(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        /// <summary>툴팁용 몬스터 능력치 줄(이름, 값). 순서는 체력, 공격력, 방어력, 공격 간격, 사거리, 이동 속도, 인식 거리.</summary>
        public static List<KeyValuePair<string, string>> StatLines(MonsterRow r)
        {
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>(7);
            if (r == null) return l;
            l.Add(new KeyValuePair<string, string>("체력", r.MaxHp.ToString("N0", CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>("공격력", r.Attack.ToString("N0", CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>("방어력", r.Defense.ToString("N0", CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>("공격 간격", r.AttackIntervalMs == 0 ? "-" : (r.AttackIntervalMs / 1000.0).ToString("0.0#", CultureInfo.InvariantCulture) + "초"));
            l.Add(new KeyValuePair<string, string>("사거리", r.AttackRange.ToString("0.#", CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>("이동 속도", r.Speed.ToString("0.#", CultureInfo.InvariantCulture)));
            l.Add(new KeyValuePair<string, string>("인식 거리", r.AggroRange.ToString("0.#", CultureInfo.InvariantCulture)));
            return l;
        }

        /// <summary>단계 색(0xRRGGBB). 약함 회색, 비슷함 연노랑, 강함 주황, 매우 강함 빨강. Unknown 은 -1.</summary>
        public static int Rgb(StrengthTier t)
        {
            switch (t)
            {
                case StrengthTier.Weak: return 0xB4BAB4;
                case StrengthTier.Even: return 0xFFF0B8;
                case StrengthTier.Strong: return 0xFFA85A;
                case StrengthTier.Deadly: return 0xFF5050;
                default: return -1;
            }
        }
    }
}
