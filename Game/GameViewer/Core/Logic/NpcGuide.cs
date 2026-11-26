//***************************************************************************
// NpcGuide.cs : 판다를 받을 수 있게 된 순간 NPC 에게 가라고 알리는 안내(UI 비의존).
// 조건이 처음 갖춰지면(레벨업 직후, 또는 접속했을 때 이미 갖추고 있으면) 안내를 한 번 띄운다. 안내를 누르면 NPC 에게 자동으로 간다(BossRush.BeginNpc).
// 같은 NPC 의 안내는 세션당 한 번이다. 선물을 받으면(조건이 사라지면) 바로 닫히고, 아무도 누르지 않아도 LifeMs 뒤에 닫힌다.
//***************************************************************************
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public sealed class NpcGuide
    {
        public const long LifeMs = 30000;

        private readonly HashSet<ulong> _shown = new HashSet<ulong>();      // 안내한 (NPC, 계급) — 선물은 한 번, 진급은 계급마다 한 번
        private long _shownMs;

        /// <summary>지금 안내 중인 NPC(없으면 null).</summary>
        public NpcRow Npc;
        public long ShownMs { get { return _shownMs; } }

        private static ulong Key(NpcRow n, WorldModel w) { return n.IsPromote ? ((ulong)(w.MyRank + 1u) << 32) | n.Id : n.Id; }

        /// <summary>한 틱. active = 존에 들어와 조작할 수 있는 상태. 판다 목록/계급을 아직 못 받았으면(보유 여부를 모름) 그 NPC 는 띄우지 않는다.</summary>
        public void Update(long now, GameData d, WorldModel w, bool active)
        {
            if (!active) { Npc = null; return; }
            if (Npc != null && (!NpcLogic.HasGift(Npc, d, w) || now - _shownMs > LifeMs)) Npc = null;
            if (Npc != null) return;
            for (int i = 0; i < d.Npcs.Count; ++i)
            {
                NpcRow n = d.Npcs[i];
                if ((n.IsPromote ? !w.RankKnown : w.MyPets == null) || _shown.Contains(Key(n, w)) || !NpcLogic.HasGift(n, d, w)) continue;
                _shown.Add(Key(n, w)); Npc = n; _shownMs = now;
                return;
            }
        }

        /// <summary>안내를 접는다(눌러서 이동을 시작했을 때). 같은 NPC 의 안내는 다시 뜨지 않는다.</summary>
        public void Dismiss() { Npc = null; }
    }
}
