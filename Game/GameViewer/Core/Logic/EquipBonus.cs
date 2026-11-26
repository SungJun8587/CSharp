//***************************************************************************
// EquipBonus.cs : 장비 능력치 표(UI 비의존). 부위(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑) x 단계(1~6) 한 칸이 주는 보너스(천분율)를 담는다.
// 서버가 쓰는 GameData/Equip.json 과 같은 표이며, 파일이 없으면 서버의 내장 기본표와 같은 값을 쓴다(둘이 어긋나지 않는지는 시험이 확인한다).
//***************************************************************************
using System;
using System.Globalization;

namespace GameViewer.Core.Logic
{
    /// <summary>장비 한 칸이 주는 능력치 보너스(천분율, 30 = +3 퍼센트). 영웅의 공격/방어/체력/MP 에 비례해 더해진다.</summary>
    public struct EquipBonus
    {
        public uint Attack, Defense, Hp, Mp;
        public bool IsZero { get { return Attack == 0 && Defense == 0 && Hp == 0 && Mp == 0; } }
        public static EquipBonus operator +(EquipBonus a, EquipBonus b) { return new EquipBonus { Attack = a.Attack + b.Attack, Defense = a.Defense + b.Defense, Hp = a.Hp + b.Hp, Mp = a.Mp + b.Mp }; }

        /// <summary>천분율을 "+3%", "+1.8%" 로 쓴다.</summary>
        public static string Percent(uint permille) { return "+" + (permille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%"; }

        /// <summary>0 이 아닌 항목을 "공격력 +3%  방어력 +1.8%" 처럼 한 줄로 쓴다(전부 0 이면 "-").</summary>
        public string Line()
        {
            string s = "";
            if (Attack != 0) s += "공격력 " + Percent(Attack) + "  ";
            if (Defense != 0) s += "방어력 " + Percent(Defense) + "  ";
            if (Hp != 0) s += "체력 " + Percent(Hp) + "  ";
            if (Mp != 0) s += "MP " + Percent(Mp) + "  ";
            return s.Length == 0 ? "-" : s.TrimEnd();
        }
    }

    public sealed class EquipBonusTable
    {
        public const int Slots = 5, MaxTier = 6;
        private readonly EquipBonus[,] _b = new EquipBonus[Slots, MaxTier + 1];
        private readonly bool[,] _has = new bool[Slots, MaxTier + 1];

        public bool Has(int slot, int tier) { return slot >= 0 && slot < Slots && tier >= 1 && tier <= MaxTier && _has[slot, tier]; }
        public EquipBonus Get(int slot, int tier) { return Has(slot, tier) ? _b[slot, tier] : default(EquipBonus); }
        public void Set(int slot, int tier, EquipBonus b) { if (slot >= 0 && slot < Slots && tier >= 1 && tier <= MaxTier) { _b[slot, tier] = b; _has[slot, tier] = true; } }

        /// <summary>입은 장비(부위별 단계)가 주는 보너스의 합.</summary>
        public EquipBonus Total(byte[] worn)
        {
            EquipBonus t = default(EquipBonus);
            for (int s = 0; s < Slots && worn != null && s < worn.Length; ++s) t = t + Get(s, worn[s]);
            return t;
        }

        // 부위(무기, 갑옷, 투구, 신발, 장갑)마다 단계 1~6 의 공격/방어/체력/MP. 서버 EquipDefaults 와 같은 값이다.
        private static readonly uint[] Defaults =
        {
        // 무기
        30, 0, 0, 0,
        60, 0, 0, 0,
        100, 0, 0, 0,
        150, 0, 0, 0,
        210, 0, 0, 0,
        260, 0, 0, 0,
        // 갑옷
        0, 18, 36, 0,
        0, 36, 72, 0,
        0, 60, 120, 0,
        0, 90, 180, 0,
        0, 126, 252, 0,
        0, 156, 312, 0,
        // 투구
        0, 24, 12, 0,
        0, 48, 24, 0,
        0, 80, 40, 0,
        0, 120, 60, 0,
        0, 168, 84, 0,
        0, 208, 104, 0,
        // 신발
        0, 15, 0, 24,
        0, 30, 0, 48,
        0, 50, 0, 80,
        0, 75, 0, 120,
        0, 105, 0, 168,
        0, 130, 0, 208,
        // 장갑
        15, 0, 9, 0,
        30, 0, 18, 0,
        50, 0, 30, 0,
        75, 0, 45, 0,
        105, 0, 63, 0,
        130, 0, 78, 0,
        };

        public static EquipBonusTable CreateDefault()
        {
            EquipBonusTable t = new EquipBonusTable();
            for (int s = 0; s < Slots; ++s)
                for (int k = 1; k <= MaxTier; ++k)
                {
                    int i = (s * MaxTier + (k - 1)) * 4;
                    t.Set(s, k, new EquipBonus { Attack = Defaults[i], Defense = Defaults[i + 1], Hp = Defaults[i + 2], Mp = Defaults[i + 3] });
                }
            return t;
        }
    }
}
