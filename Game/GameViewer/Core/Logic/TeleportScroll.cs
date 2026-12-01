//***************************************************************************
// TeleportScroll.cs : 순간이동 캡슐. 유저가 캡슐 칸(또는 이동 배너 단추)을 직접 눌러야만 쓴다(자동 사용 없음). NPC/보스(월드맵에서 고른 보스 위치 포함)를 골라 이동 중일 때 그 목적지로 뛰며, 지도에서 찍은 임의의 지점으로는 쓰지 않는다.
// 목적지는 서버가 정한다. 여기서는 "지금 쓸 수 있는가"와 요청을 만든다.
//***************************************************************************
using System;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Logic
{
    public static class TeleportScroll
    {
        public const uint ItemId = 1201;

        /// <summary>이 이동(돌진)에 캡슐을 쓸 수 있는가: 진행 중이고, NPC 에게 가거나 보스(또는 보스 위치)로 가는 이동이다.</summary>
        public static bool Applicable(BossRush r) { return r != null && r.Active && !r.IsPlace; }

        public static byte KindOf(BossRush r) { return r.Npc != null ? TeleportKind.Npc : TeleportKind.Boss; }

        /// <summary>요청을 보낸다. 쓸 수 없는 상태(이동 아님, 캡슐 없음)면 false.</summary>
        public static bool Request(ViewerSession s, BossRush r)
        {
            if (s == null || !Applicable(r) || s.World.ItemCount(ItemId) == 0) return false;
            if (r.Npc != null) return s.SendTeleport(TeleportKind.Npc, ItemId, r.Npc.Id, 0f, 0f);
            float x = r.HasSpot ? r.SpotX : r.TargetX, y = r.HasSpot ? r.SpotY : r.TargetY;
            return s.SendTeleport(TeleportKind.Boss, ItemId, 0u, x, y);
        }
    }
}
