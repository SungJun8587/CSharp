//***************************************************************************
// NpcLogic.cs : NPC 와 말을 나눌 때의 상태와 거리 규칙(UI 비의존). 서버 판정(BattleZone.Npc.cs)과 같은 규칙을 클라이언트가 미리 알아 대사를 고른다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Ui;
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public static class NpcLogic
    {
        /// <summary>말을 걸러 걸어가다 멈추는 거리. 서버가 받아 주는 거리(NpcData.InteractRange = 6)보다 가깝다.</summary>
        public const float TalkRange = 4.5f;

        /// <summary>NPC 앞에서 서는 거리(NPC 를 밟고 서지 않게 영웅이 오던 쪽에서 이만큼 떨어진 곳으로 간다).</summary>
        public const float StandOff = 3.0f;

        /// <summary>선물에 필요한 영웅 레벨(NPC 행과 판다 단계의 해금 레벨 중 큰 쪽).</summary>
        public static uint RequiredLevel(NpcRow n, GameData d)
        {
            PetTierRow t;
            uint tierLevel = d != null && n.PetTier != 0 && d.PetTiers.TryGetValue(n.PetTier, out t) ? t.UnlockLevel : 0u;
            return Math.Max(n.MinLevel, tierLevel);
        }

        public static bool Owns(WorldModel w, uint tier)
        {
            if (w.MyPets == null) return false;
            for (int i = 0; i < w.MyPets.Count; ++i) if (w.MyPets.Tiers[i] == tier) return true;
            return false;
        }

        /// <summary>지금 이 NPC 의 이야기 상태: 선물을 받을 수 있음 / 레벨 부족 / 이미 받음(선물이 없는 NPC 도 Done).</summary>
        public static NpcTalkState State(NpcRow n, GameData d, WorldModel w)
        {
            if (n.IsGate) return NpcTalkState.Ready;
            if (n.IsPromote)
            {
                RankRow next = NextRank(d, w);
                if (next == null) return NpcTalkState.Done;                  // 계급 표가 없거나 최고 계급
                return w.MyLevel >= next.MinLevel && w.MyMerit >= next.Merit ? NpcTalkState.Ready : NpcTalkState.TooLow;
            }
            if (!n.IsPetGift || Owns(w, n.PetTier)) return NpcTalkState.Done;
            return w.MyLevel >= RequiredLevel(n, d) ? NpcTalkState.Ready : NpcTalkState.TooLow;
        }

        /// <summary>다음 계급 행(서버가 계급을 알려 주지 않았거나 표가 없거나 최고 계급이면 null).</summary>
        public static RankRow NextRank(GameData d, WorldModel w)
        {
            if (d == null || !w.RankKnown) return null;
            int next = w.MyRank + 1;
            return next < d.Ranks.Count ? d.Ranks[next] : null;
        }

        /// <summary>대사의 자리표시자를 채운다: {rank} 다음 계급, {level}/{merit} 그 조건, {now} 지금 계급, {done} 방금 진급한 계급.</summary>
        public static string Fill(string text, NpcRow n, GameData d, WorldModel w)
        {
            if (text == null || text.IndexOf('{') < 0) return text ?? "";
            RankRow next = NextRank(d, w);
            string lv = next != null ? next.MinLevel.ToString() : Math.Max(1u, n.MinLevel).ToString();
            return text.Replace("{level}", lv).Replace("{rank}", next != null ? next.Name : "").Replace("{merit}", next != null ? next.Merit.ToString() : "0")
                .Replace("{now}", d != null ? d.RankName(w.MyRank) : "").Replace("{done}", d != null && w.LastPromote != null ? d.RankName(w.LastPromote.Rank) : "");
        }

        /// <summary>머리 위에 "!" 를 띄울지(받을 선물이 있다).</summary>
        public static bool HasGift(NpcRow n, GameData d, WorldModel w) { return (n.IsPetGift || n.IsPromote) && State(n, d, w) == NpcTalkState.Ready; }

        /// <summary>영웅이 서 있는 쪽에서 NPC 로부터 StandOff 만큼 떨어진 곳(영웅이 이미 가까우면 제자리).</summary>
        public static void StandPoint(NpcRow n, float heroX, float heroY, out float x, out float y)
        {
            float dx = heroX - n.X, dy = heroY - n.Y, d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < 0.001f) { dx = 0; dy = 1; d = 1; }
            if (d <= StandOff) { x = heroX; y = heroY; return; }
            x = n.X + dx / d * StandOff; y = n.Y + dy / d * StandOff;
        }

        /// <summary>월드맵의 화면 좌표(sx, sy)에 있는 NPC 표시(반지름 radius 픽셀 안에서 가장 가까운 것). 없으면 null.</summary>
        public static NpcRow AtMapPoint(IList<NpcRow> npcs, MapProjection m, float sx, float sy, float radius = 13f)
        {
            NpcRow best = null; float bd = radius * radius;
            for (int i = 0; i < npcs.Count; ++i)
            {
                float dx = m.ToScreenX(npcs[i].X) - sx, dy = m.ToScreenY(npcs[i].Y) - sy, d = dx * dx + dy * dy;
                if (d <= bd) { bd = d; best = npcs[i]; }
            }
            return best;
        }
    }
}
