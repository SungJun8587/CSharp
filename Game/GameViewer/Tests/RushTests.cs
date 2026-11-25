using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    public static class RushTests
    {
        static BlockRow Rect(float x, float y, float w, float h) { BlockRow b = new BlockRow(); b.X = x; b.Y = y; b.W = w; b.H = h; return b; }
        static BlockRow Circle(float x, float y, float r) { BlockRow b = new BlockRow(); b.IsCircle = true; b.X = x; b.Y = y; b.R = r; return b; }

        // 서버가 보는 것보다 엄격하지 않은 실제 장애물(여유 0.5) 안으로 들어가는지 직선을 촘촘히 훑어 본다.
        static bool SegmentHitsBlocks(IList<BlockRow> blocks, float x0, float y0, float x1, float y1, float pad)
        {
            float dx = x1 - x0, dy = y1 - y0, len = (float)Math.Sqrt(dx * dx + dy * dy);
            int n = Math.Max(1, (int)(len / 0.25f));
            for (int i = 0; i <= n; ++i)
                if (DecorRules.Blocked(blocks, x0 + dx * i / n, y0 + dy * i / n, pad)) return true;
            return false;
        }

        public static void Planner()
        {
            List<BlockRow> none = new List<BlockRow>();
            RoutePlanner open = new RoutePlanner(none, 0, 0, 100, 100);
            List<RoutePoint> p = open.Find(10, 10, 90, 80);
            T.Check(p != null && p.Count == 1 && p[0].X == 90 && p[0].Y == 80, "an open field is one straight leg");

            // 세로 벽(x 50..52, y 0..80)이 막고 있다: 위쪽 끝(y>80)으로 돌아가야 한다
            List<BlockRow> wall = new List<BlockRow> { Rect(50, 0, 2, 80) };
            RoutePlanner pl = new RoutePlanner(wall, 0, 0, 100, 100);
            p = pl.Find(40, 40, 60, 40);
            T.Check(p != null && p.Count >= 2, "a wall forces a detour");
            T.Check(p != null && p[p.Count - 1].X == 60 && p[p.Count - 1].Y == 40, "the route ends at the target");
            bool clear = p != null, around = false;
            float px = 40, py = 40;
            if (p != null) foreach (RoutePoint q in p) { if (SegmentHitsBlocks(wall, px, py, q.X, q.Y, 0.5f)) clear = false; if (q.Y > 80) around = true; px = q.X; py = q.Y; }
            T.Check(clear, "no leg of the route touches the wall (server margin 0.5 included)");
            T.Check(around, "the route goes around the end of the wall");

            // 사방이 막힌 방 안의 목적지는 길이 없다
            List<BlockRow> room = new List<BlockRow> { Rect(60, 60, 40, 8), Rect(60, 92, 40, 8), Rect(60, 60, 8, 40), Rect(92, 60, 8, 40) };
            RoutePlanner sealed_ = new RoutePlanner(room, 0, 0, 160, 160);
            T.Check(sealed_.Find(10, 10, 80, 80) == null, "a sealed room has no route");

            // 나무 고리: 넉넉한 여유 폭으로는 막혀도 좁은 길로는 빠져나갈 틈이 있으면 길을 찾는다(빽빽한 숲에서 길을 못 찾아 직선으로 부딪히는 일을 막는다)
            List<BlockRow> ring = new List<BlockRow>();
            for (int k = 0; k < 12; ++k) { double ang = k * Math.PI * 2 / 12; ring.Add(Circle(50f + (float)Math.Cos(ang) * 11f, 50f + (float)Math.Sin(ang) * 11f, 0.85f)); }
            RoutePlanner rp = new RoutePlanner(ring, 0, 0, 100, 100);
            p = rp.Find(50, 50, 90, 50);
            T.Check(p != null && p.Count >= 1, "a ring of trees with narrow gaps still has a (tight) route out");

            // 장애물 가장자리에 붙어 서 있어도 빠져나가는 길을 찾는다
            List<BlockRow> tree = new List<BlockRow> { Circle(50, 50, 4) };
            RoutePlanner tp = new RoutePlanner(tree, 0, 0, 100, 100);
            p = tp.Find(50, 54.5f, 50, 20);
            T.Check(p != null && p.Count >= 1, "standing against a tree still finds a way out");
            T.Check(tp.IsBlocked(-1, 5) && tp.IsBlocked(50, 50) && !tp.IsBlocked(10, 10), "outside the world and inside a tree are blocked");
        }

        public static void PlannerOnZoneData()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            RoutePlanner pl = new RoutePlanner(d.Blocks, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY);
            float[][] trips = { new[] { 165f, 146f, 800f, 800f }, new[] { 60f, 60f, 940f, 940f }, new[] { 500f, 500f, 120f, 700f } };
            foreach (float[] t in trips)
            {
                List<RoutePoint> p = pl.Find(t[0], t[1], t[2], t[3]);
                T.Check(p != null && p.Count >= 1, "a route exists on zone 1 " + t[0] + "," + t[1] + " -> " + t[2] + "," + t[3]);
                if (p == null) continue;
                bool clear = true; float px = t[0], py = t[1];
                foreach (RoutePoint q in p) { if (SegmentHitsBlocks(d.Blocks, px, py, q.X, q.Y, 0.5f)) clear = false; px = q.X; py = q.Y; }
                T.Check(clear, "every leg stays out of the zone 1 obstacles");
                T.Check(Math.Abs(p[p.Count - 1].X - t[2]) < 0.01f && Math.Abs(p[p.Count - 1].Y - t[3]) < 0.01f, "the route reaches the goal");
            }
        }

        public static void RushInDemo()
        {
            ViewerConfig cfg = new ViewerConfig(); cfg.DataDir = Program.Dir("GameData"); cfg.HeroId = 1; cfg.CharId = 5000;
            GameData d = GameData.Load(cfg.DataDir, cfg.ZoneId);
            ViewerSession s = new ViewerSession(cfg, d);
            DemoDirector demo = new DemoDirector(s);
            long now = 1000; demo.Start(now);
            for (int i = 0; i < 30; ++i) { now += 16; s.Update(now); demo.Update(now); }
            StatusRow hotRow = new StatusRow(); hotRow.Id = 18; hotRow.Kind = "Hot"; hotRow.TickMs = 1000; hotRow.FlatHeal = 40; d.Statuses[18] = hotRow;
            Entity me = s.World.Self; int keepHp = me.Hp; me.Hp = Math.Max(1, me.MaxHp / 2);
            T.Check(PendingHeal.Of(s.World, now) == 0, "nothing pending without a heal-over-time status");
            StatusInstance hot = new StatusInstance(); hot.StatusId = 18; hot.ExpireMs = now + 2500; me.Statuses[18] = hot;
            T.Check(PendingHeal.Of(s.World, now) == Math.Min(3 * 40, me.MaxHp - me.Hp), "pending heal counts the remaining ticks (" + PendingHeal.Of(s.World, now) + ")");
            me.Hp = me.MaxHp - 10;
            T.Check(PendingHeal.Of(s.World, now) == 10, "pending heal is capped at the missing hp");
            me.Statuses.Remove(18); me.Hp = keepHp;
            T.Check(BossRush.IsDanger(20, 0, true), "low hp and no hp potion is dangerous");
            T.Check(!BossRush.IsDanger(20, 3, true) && !BossRush.IsDanger(60, 0, true) && !BossRush.IsDanger(20, 0, false), "potions, healthy hp or unknown bag are not dangerous");
            BossRush r = new BossRush(s);
            T.Check(r.Update(now) == RushStep.None, "nothing happens before a rush starts");
            r.Begin(now, true);
            T.Check(r.Active && r.ResumeAuto, "a rush starts and remembers that auto battle was on");
            r.Begin(now, false);
            T.Check(r.ResumeAuto, "restarting a rush keeps the first auto-battle flag");

            RushStep end = RushStep.Moving; int ticks = 0;
            while (end == RushStep.Moving && ticks < 20000) { now += 16; ++ticks; s.Update(now); demo.Update(now); end = r.Update(now); }
            T.Check(end == RushStep.Arrived || end == RushStep.NoBoss, "the rush ends with arrival or no boss (" + end + ")");
            T.Check(!r.Active, "a finished rush is no longer active");
            if (end == RushStep.Arrived)
            {
                Entity boss = s.World.Find(r.BossId); float sx, sy, bx, by; s.World.Self.PosAt(now, out sx, out sy);
                T.Check(boss != null, "the boss is known on arrival");
                if (boss != null) { boss.PosAt(now, out bx, out by); T.Check(Math.Sqrt((bx - sx) * (bx - sx) + (by - sy) * (by - sy)) < 12.0, "the hero ends up within attack reach of the boss"); }
            }

            r.Begin(now, false); r.Cancel();
            T.Check(!r.Active && r.Update(now + 1000) == RushStep.None, "a cancelled rush stays cancelled");
        }
    }
}
