//***************************************************************************
// AccessoryBonus.cs : 장신구 효과 표(UI 비의존). 종류(0 반지, 1 목걸이, 2 귀걸이, 3 부적, 4 징표, 5 발찌) x 단계(1~6) 한 칸이 주는 효과(천분율)를 담는다.
// 서버가 쓰는 GameData/Accessory.json 과 같은 표다(서버와 달리 내장 기본표는 없고 파일이 없으면 비어 있다: 비어 있으면 장신구 창은 "장신구 정보 없음"으로 보인다).
//***************************************************************************
using System;
using System.Globalization;

namespace GameViewer.Core.Logic
{
    /// <summary>장신구 한 칸의 효과(천분율, 30 = +3 퍼센트). 능력치 항목은 영웅 능력치와 전투력에 들어가고, 경험치/공적치는 처치 보상에만 곱해진다.</summary>
    public struct AccessoryBonus
    {
        public uint Attack, Defense, Hp, Mp, Exp, Merit, Speed;

        /// <summary>0 이 아닌 항목을 "공격력 +3%  경험치 +5%" 처럼 한 줄로 쓴다(전부 0 이면 "-").</summary>
        public string Line()
        {
            string s = "";
            if (Attack != 0) s += "공격력 " + EquipBonus.Percent(Attack) + "  ";
            if (Defense != 0) s += "방어력 " + EquipBonus.Percent(Defense) + "  ";
            if (Hp != 0) s += "체력 " + EquipBonus.Percent(Hp) + "  ";
            if (Mp != 0) s += "MP " + EquipBonus.Percent(Mp) + "  ";
            if (Exp != 0) s += "처치 경험치 " + EquipBonus.Percent(Exp) + "  ";
            if (Merit != 0) s += "처치 공적치 " + EquipBonus.Percent(Merit) + "  ";
            if (Speed != 0) s += "이동 속도 " + EquipBonus.Percent(Speed) + "  ";
            return s.Length == 0 ? "-" : s.TrimEnd();
        }

        /// <summary>전투력에 들어가는 항목(공격/방어/체력/MP)이 있는지. 경험치/공적치/이동 속도만 주는 장신구는 전투력을 바꾸지 않는다.</summary>
        public bool AffectsPower { get { return Attack != 0 || Defense != 0 || Hp != 0 || Mp != 0; } }
    }

    public sealed class AccessoryTable
    {
        public const int Kinds = 6, MaxTier = 6;
        private readonly AccessoryBonus[,] _b = new AccessoryBonus[Kinds, MaxTier + 1];
        private readonly bool[,] _has = new bool[Kinds, MaxTier + 1];
        private int _count;

        public bool Enabled { get { return _count > 0; } }
        public bool Has(int kind, int tier) { return kind >= 0 && kind < Kinds && tier >= 1 && tier <= MaxTier && _has[kind, tier]; }
        public AccessoryBonus Get(int kind, int tier) { return Has(kind, tier) ? _b[kind, tier] : default(AccessoryBonus); }
        public void Set(int kind, int tier, AccessoryBonus b)
        {
            if (kind < 0 || kind >= Kinds || tier < 1 || tier > MaxTier) return;
            if (!_has[kind, tier]) ++_count;
            _b[kind, tier] = b; _has[kind, tier] = true;
        }

        /// <summary>이 종류가 표에 한 칸이라도 있는지(표에 행이 없는 종류는 창에서 숨긴다).</summary>
        public bool HasKind(int kind)
        {
            for (int t = 1; t <= MaxTier; ++t) if (Has(kind, t)) return true;
            return false;
        }
    }
}
