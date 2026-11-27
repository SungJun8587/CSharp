using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    /// <summary>월드맵 보스 표시: 출현 위치 목록, 가까운 순, 클릭 판정, 월드맵 이동 돌진.</summary>
    public static class BossMapTests
    {
        public static void Marks()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = new WorldModel(d, 100);
            List<BossMark> a = BossMapLogic.Build(d, w, 0, 0f, 0f);
            int expect = 0; foreach (SpawnRow sp in d.Spawns) if (d.Bosses.ContainsKey(sp.MonsterId)) ++expect;
            T.Eq(expect, a.Count, "one mark per boss spawn");
            T.Check(a.Count > 0, "test data has boss spawns");
            for (int i = 1; i < a.Count; ++i) T.Check(a[i - 1].Distance <= a[i].Distance, "sorted by distance");
            T.Check(a[0].Name.Length > 0 && !a[0].Live, "named spawn mark");
            // 영웅을 마지막 표시 곁으로 옮기면 그 표시가 맨 앞
            BossMark far = a[a.Count - 1];
            List<BossMark> b = BossMapLogic.Build(d, w, 0, far.X, far.Y);
            T.Check(Math.Abs(b[0].X - far.X) < 0.01f && Math.Abs(b[0].Y - far.Y) < 0.01f, "nearest first");
        }

        public static void HitTest()
        {
            List<BossMark> l = new List<BossMark> { new BossMark { Name = "a", X = 100, Y = 100 }, new BossMark { Name = "b", X = 100.5f, Y = 100 } };
            MapProjection m = new MapProjection { PanelX = 0, PanelY = 0, PanelW = 400, PanelH = 400, WorldMinX = 0, WorldMinY = 0, WorldMaxX = 400, WorldMaxY = 400, Zoom = 1f, CenterX = 200, CenterY = 200 };
            float sx = m.ToScreenX(100f), sy = m.ToScreenY(100f);
            T.Eq("a", BossMapLogic.AtMapPoint(l, m, sx - 1, sy).Name, "closest within radius");
            T.Check(BossMapLogic.AtMapPoint(l, m, sx + 40, sy) == null, "miss outside radius");
            T.Check(BossMapLogic.AtMapPoint(new List<BossMark>(), m, sx, sy) == null, "empty list");
        }
    }
}
