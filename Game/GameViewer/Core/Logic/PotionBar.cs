//***************************************************************************
// PotionBar.cs : 물약 단축키(체력/MP)와 자동 사용이 쓸 아이템을 고른다. 물약은 일반/고급 두 등급이다.
// 효과 수치와 재사용 대기는 서버가 정하므로 여기에는 어느 아이템이 어느 종류/등급인지와 고르는 규칙만 둔다.
//***************************************************************************
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    /// <summary>일반/고급 물약 중 무엇을 먼저 쓸지.</summary>
    public enum PotionPolicy
    {
        NormalFirst = 0,            // 일반 물약을 먼저 쓰고, 없으면 고급
        GrandFirst = 1,             // 고급 물약을 먼저 쓰고, 없으면 일반
        GrandWhenCritical = 2,      // 평소에는 일반, 위급할 때(CriticalPercent 이하)만 고급. 일반이 없으면 고급
    }

    public static class PotionBar
    {
        public const int CriticalPercent = 25;                            // 위급 기준: 최대치의 25% 이하

        public static readonly uint[] HpNormal = { 1001 };                // 체력 물약
        public static readonly uint[] HpGrand = { 1003 };                 // 고급 체력 물약
        public static readonly uint[] MpNormal = { 1002 };                // 마나 물약
        public static readonly uint[] MpGrand = { 1005 };                 // 고급 마나 물약

        public static bool IsGrand(uint id) { return id == 1003 || id == 1005; }

        /// <summary>그 종류의 등급별 아이템 목록(낮은 등급, 높은 등급 순).</summary>
        private static uint[] Tier(bool hp, bool grand) { return hp ? (grand ? HpGrand : HpNormal) : (grand ? MpGrand : MpNormal); }

        /// <summary>
        /// 그 종류에서 쓸 아이템 ID. ratioPercent 는 현재 체력/MP 비율(0..100)이고 GrandWhenCritical 일 때만 쓴다.
        /// 선호하는 등급에 보유한 것이 없으면 다른 등급을 쓰고, 둘 다 없으면 일반 물약(빈 칸 표시용)을 돌려준다.
        /// </summary>
        public static uint Pick(WorldModel w, bool hp, PotionPolicy policy = PotionPolicy.NormalFirst, int ratioPercent = 100)
        {
            bool grandFirst = policy == PotionPolicy.GrandFirst || (policy == PotionPolicy.GrandWhenCritical && ratioPercent <= CriticalPercent);
            for (int pass = 0; pass < 2; ++pass)
            {
                bool grand = (pass == 0) == grandFirst;
                foreach (uint id in Tier(hp, grand)) if (w.ItemCount(id) > 0) return id;
            }
            return Tier(hp, false)[0];
        }

        /// <summary>그 종류의 보유 수량 합계(두 등급 모두).</summary>
        public static uint Total(WorldModel w, bool hp)
        {
            uint n = 0;
            foreach (uint id in Tier(hp, false)) n += w.ItemCount(id);
            foreach (uint id in Tier(hp, true)) n += w.ItemCount(id);
            return n;
        }

        /// <summary>그 종류, 그 등급의 보유 수량.</summary>
        public static uint Count(WorldModel w, bool hp, bool grand)
        {
            uint n = 0;
            foreach (uint id in Tier(hp, grand)) n += w.ItemCount(id);
            return n;
        }

        /// <summary>내 체력/MP 비율(0..100). MP 를 쓰지 않는 영웅(최대 0)은 100 으로 본다.</summary>
        public static int Ratio(WorldModel w, bool hp)
        {
            if (hp)
            {
                Entity me = w.Self;
                return me == null || me.MaxHp <= 0 ? 100 : (int)((long)me.Hp * 100 / me.MaxHp);
            }
            return w.MyMaxMp <= 0 ? 100 : (int)((long)w.MyMp * 100 / w.MyMaxMp);
        }
    }
}
