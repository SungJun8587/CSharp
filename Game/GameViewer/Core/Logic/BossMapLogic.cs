//***************************************************************************
// BossMapLogic.cs : 월드맵의 보스 표시와 클릭 이동(UI 비의존).
// 보스 위치는 Spawn 표의 보스 출현 위치이고, 시야에 살아 있는 보스가 있으면 그 보스의 현재 위치로 바뀐다. 영웅에게서 가까운 순으로 센다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public sealed class BossMark
    {
        public uint MonsterId;
        public string Name = "";
        public float X, Y;
        public bool Live;               // 시야에 살아 있는 보스의 현재 위치인가(아니면 출현 위치)
        public float Distance;          // 영웅에서의 거리
    }

    public static class BossMapLogic
    {
        /// <summary>월드맵 보스 표시들(영웅에게서 가까운 순). 같은 보스 종류의 출현 위치는 각각 하나씩, 살아 있는 보스가 보이면 가장 가까운 출현 위치 대신 그 위치.</summary>
        public static List<BossMark> Build(GameData d, WorldModel w, long now, float heroX, float heroY)
        {
            List<BossMark> list = new List<BossMark>();
            if (d == null) return list;
            foreach (SpawnRow sp in d.Spawns)
            {
                BossRow b;
                if (!d.Bosses.TryGetValue(sp.MonsterId, out b)) continue;
                list.Add(new BossMark { MonsterId = sp.MonsterId, Name = b.Name ?? "", X = sp.X, Y = sp.Y });
            }
            if (w != null)
            {
                foreach (KeyValuePair<ulong, Entity> kv in w.Entities)
                {
                    Entity e = kv.Value;
                    if (!e.IsBoss || e.Dead) continue;
                    float x, y; e.PosAt(now, out x, out y);
                    BossMark near = null; float bd = float.MaxValue;
                    for (int i = 0; i < list.Count; ++i)
                    {
                        if (list[i].Live || list[i].MonsterId != e.TemplateId) continue;
                        float dd = (list[i].X - x) * (list[i].X - x) + (list[i].Y - y) * (list[i].Y - y);
                        if (dd < bd) { bd = dd; near = list[i]; }
                    }
                    if (near == null) { near = new BossMark { MonsterId = e.TemplateId, Name = e.Boss.Name ?? "" }; list.Add(near); }
                    near.X = x; near.Y = y; near.Live = true;
                }
            }
            for (int i = 0; i < list.Count; ++i)
            {
                float dx = list[i].X - heroX, dy = list[i].Y - heroY;
                list[i].Distance = (float)Math.Sqrt(dx * dx + dy * dy);
            }
            list.Sort(delegate (BossMark a, BossMark b) { return a.Distance.CompareTo(b.Distance); });
            return list;
        }

        /// <summary>월드맵의 화면 좌표(sx, sy)에 있는 보스 표시(반지름 radius 픽셀 안에서 가장 가까운 것). 없으면 null.</summary>
        public static BossMark AtMapPoint(IList<BossMark> marks, MapProjection m, float sx, float sy, float radius = 14f)
        {
            BossMark best = null; float bd = radius * radius;
            for (int i = 0; i < marks.Count; ++i)
            {
                float dx = m.ToScreenX(marks[i].X) - sx, dy = m.ToScreenY(marks[i].Y) - sy, dd = dx * dx + dy * dy;
                if (dd <= bd) { bd = dd; best = marks[i]; }
            }
            return best;
        }
    }
}
