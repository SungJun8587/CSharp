using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    /// <summary>트인 길 고르기(나무가 듬성한 곳/길 타일 선호)와 걸을 때의 바라보는 방향.</summary>
    public static class ScenicTests
    {
        static BlockRow Circle(float x, float y, float r) { BlockRow b = new BlockRow(); b.IsCircle = true; b.X = x; b.Y = y; b.R = r; return b; }

        /// <summary>ScenicStep 을 거듭 불러 목적지까지 걷는다(경유점마다 걷고 다시 계획). 걸은 점들을 돌려주고, 못 가면 null.</summary>
        static List<float[]> Walk(RoutePlanner pl, float sx, float sy, float tx, float ty)
        {
            List<float[]> pts = new List<float[]> { new[] { sx, sy } };
            for (int i = 0; i < 60; ++i)
            {
                float dx = tx - sx, dy = ty - sy;
                if (dx * dx + dy * dy < 4f) return pts;
                float wx, wy;
                if (!pl.ScenicStep(sx, sy, tx, ty, 40f, out wx, out wy)) return null;
                sx = wx; sy = wy; pts.Add(new[] { sx, sy });
            }
            return null;
        }

        public static void Density()
        {
            RoutePlanner open = new RoutePlanner(new List<BlockRow>(), 0, 0, 100, 100);
            T.Check(open.Density(50, 50, 3) == 0f, "an empty field has no density");
            List<BlockRow> trees = new List<BlockRow>();
            for (float x = 40; x <= 60; x += 1.6f) for (float y = 40; y <= 60; y += 1.6f) trees.Add(Circle(x, y, 0.6f));
            RoutePlanner forest = new RoutePlanner(trees, 0, 0, 100, 100);
            T.Check(forest.Density(50, 50, 3) > 0.8f && forest.Density(10, 10, 3) == 0f, "a packed grove is dense, the field next to it is open");
            T.Check(forest.StepCost(50, 50) > 3f && forest.StepCost(10, 10) == 1f, "dense ground costs more to cross");
            forest.SetRoad((x, y) => y >= 5 && y < 9);
            T.Check(forest.IsRoad(10, 6) && !forest.IsRoad(10, 20) && forest.StepCost(10, 6) < 1f, "a road tile is cheaper than open ground");
        }

        public static void PrefersRoad()
        {
            RoutePlanner pl = new RoutePlanner(new List<BlockRow> { Circle(500, 500, 1) }, 0, 0, 100, 100);
            pl.SetRoad((x, y) => y >= 13 && y < 17);              // 목적지와 나란한 길(출발/도착은 길 밖)
            List<float[]> w = Walk(pl, 10, 10, 90, 10);
            T.Check(w != null, "walks all the way");
            if (w == null) return;
            float onRoad = 0f, total = 0f;
            for (int i = 1; i < w.Count; ++i)
            {
                float len = (float)Math.Sqrt((w[i][0] - w[i - 1][0]) * (w[i][0] - w[i - 1][0]) + (w[i][1] - w[i - 1][1]) * (w[i][1] - w[i - 1][1]));
                total += len;
                if (pl.IsRoad((w[i][0] + w[i - 1][0]) / 2, (w[i][1] + w[i - 1][1]) / 2)) onRoad += len;
            }
            T.Check(onRoad > total * 0.5f, "most of the walk is on the road: " + onRoad.ToString("0") + "/" + total.ToString("0"));

            // 길이 멀리 돌아가야 닿는 곳에만 있으면(이득이 없으면) 곧장 간다
            RoutePlanner far = new RoutePlanner(new List<BlockRow> { Circle(500, 500, 1) }, 0, 0, 100, 100);
            far.SetRoad((x, y) => y >= 80 && y < 84);
            float wx, wy;
            T.Check(far.ScenicStep(10, 10, 90, 10, 40f, out wx, out wy) && wx > 40f && Math.Abs(wy - 10f) < 1.5f, "a road that is not worth the detour is ignored: a straight leg (up to the leg limit)");
        }

        public static void AvoidsDenseForest()
        {
            // x 30..70, y 15..85 에 나무가 듬성듬성(간격 4) 서 있다. 사이로 비집고 갈 수는 있지만 숲 둘레(y<12 / y>88)는 탁 트였다.
            List<BlockRow> trees = new List<BlockRow>();
            for (float x = 30; x <= 70; x += 4) for (float y = 15; y <= 85; y += 4) trees.Add(Circle(x, y, 1.0f));
            RoutePlanner pl = new RoutePlanner(trees, 0, 0, 100, 100);
            T.Check(pl.Density(50, 50, 4) > 0.2f, "the grove is dense enough to matter: " + pl.Density(50, 50, 4).ToString("0.00"));
            List<float[]> w = Walk(pl, 10, 50, 90, 50);
            T.Check(w != null, "still reaches the goal");
            if (w == null) return;
            float inForest = 0f, total = 0f;
            for (int i = 1; i < w.Count; ++i)
            {
                float dx = w[i][0] - w[i - 1][0], dy = w[i][1] - w[i - 1][1], len = (float)Math.Sqrt(dx * dx + dy * dy);
                total += len;
                int n = Math.Max(1, (int)(len / 1f));
                for (int k = 0; k < n; ++k) { float px = w[i - 1][0] + dx * (k + 0.5f) / n, py = w[i - 1][1] + dy * (k + 0.5f) / n; if (px > 30 && px < 70 && py > 15 && py < 85) inForest += len / n; }
            }
            T.Check(inForest < total * 0.25f, "goes around the grove instead of weaving through it: " + inForest.ToString("0") + "/" + total.ToString("0") + " inside");
        }

        public static void OpenPoint()
        {
            List<BlockRow> trees = new List<BlockRow>();
            for (float x = 30; x < 50; x += 1.6f) for (float y = 30; y <= 70; y += 1.6f) trees.Add(Circle(x, y, 0.6f));      // 왼쪽 절반은 빽빽
            RoutePlanner pl = new RoutePlanner(trees, 0, 0, 100, 100);
            float px, py;
            bool found = pl.OpenPointNear(50, 50, 20, out px, out py);
            T.Check(found && px >= 50f && !pl.IsBlocked(px, py), "the open point is on the open side: " + px.ToString("0.0") + "," + py.ToString("0.0"));
            T.Check(Math.Sqrt((px - 50) * (px - 50) + (py - 50) * (py - 50)) <= 20.01, "and inside the area");
            RoutePlanner solid = new RoutePlanner(new List<BlockRow> { new BlockRow { X = 0, Y = 0, W = 100, H = 100 } }, 0, 0, 100, 100);
            T.Check(!solid.OpenPointNear(50, 50, 10, out px, out py), "no free point in a solid area");
        }

        public static void RoadNames()
        {
            T.Check(AutoPilot.IsRoadName("dirt") && AutoPilot.IsRoadName("stone") && AutoPilot.IsRoadName("bridge") && AutoPilot.IsRoadName("Dirt Road"), "dirt / stone / bridge / road count as roads");
            T.Check(!AutoPilot.IsRoadName("grass") && !AutoPilot.IsRoadName("forest floor") && !AutoPilot.IsRoadName("water") && !AutoPilot.IsRoadName(""), "grass, forest floor, water do not");
        }

        public static void FaceAim()
        {
            Entity e = new Entity { X = 0, Y = 0, DestX = 50, DestY = 0, Speed = 5, Moving = true, MoveStartMs = 0 };
            e.FaceX = 1; e.FaceY = 0;
            e.FaceAim(-10, 0, 1000);
            T.Check(e.FaceX > 0 && Math.Abs(e.FaceY) < 1e-4f, "aiming behind while walking forward keeps the walking direction (no moonwalk)");
            e.FaceAim(5, 20, 1000);
            T.Check(e.FaceX > 0 && Math.Abs(e.FaceY) < 1e-4f, "aiming sideways (90 degrees) keeps it too");
            e.FaceAim(30, 12, 1000);
            T.Check(e.FaceY > 0, "aiming ahead-ish (within 72 degrees) turns to the target");
            Entity s = new Entity { X = 0, Y = 0 };
            s.FaceAim(-10, 0, 1000);
            T.Check(s.FaceX < 0, "standing still: always faces the target");
            Entity arrived = new Entity { X = 0, Y = 0, DestX = 10, DestY = 0, Speed = 5, Moving = true, MoveStartMs = 0 };
            arrived.FaceX = 1; arrived.FaceAim(-10, 0, 5000);
            T.Check(arrived.FaceX < 0, "already arrived (no longer walking): faces the target");
        }
    }
}
