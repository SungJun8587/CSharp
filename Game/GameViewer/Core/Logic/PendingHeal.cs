//***************************************************************************
// PendingHeal.cs : 아직 들어오지 않은 지속 회복(Hot)의 합. 체력 구슬에 "회복 예정"으로 보여 주는 값이다(UI 비의존).
// 서버는 TickMs 마다 FlatHeal 만큼 회복하므로 남은 시간 안의 남은 횟수 x FlatHeal 로 어림한다. 공격력 비례 회복(HealPercent)은 영웅 공격력을 몰라 세지 않는다.
//***************************************************************************
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public static class PendingHeal
    {
        /// <summary>내 몸에 걸린 지속 회복이 앞으로 채워 줄 체력(최대 체력까지로 자른다). 없으면 0.</summary>
        public static int Of(WorldModel w, long now)
        {
            Entity me = w.Self;
            if (me == null || me.Dead || me.MaxHp <= 0 || me.Statuses.Count == 0) return 0;
            long sum = 0;
            foreach (KeyValuePair<uint, StatusInstance> kv in me.Statuses)
            {
                StatusRow st;
                if (!w.Data.Statuses.TryGetValue(kv.Key, out st) || st.Kind != "Hot" || st.FlatHeal <= 0 || st.TickMs == 0) continue;
                long left = kv.Value.ExpireMs - now;
                if (left <= 0) continue;
                sum += (left + st.TickMs - 1) / st.TickMs * st.FlatHeal;
            }
            long room = me.MaxHp - me.Hp;
            return (int)System.Math.Max(0, System.Math.Min(sum, room));
        }
    }
}
