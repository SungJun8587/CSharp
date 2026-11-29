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

        // 서버 차단 맵(1칸 격자, 여유 0.5)이 그대로 받아 주는 경로인지: 작은 나무가 빽빽한 숲(실제 존1 같은 곳)에서 영웅이 걸을 때 서버가 한 걸음도 못 가게 거부하는 일이 없어야 한다.
        public static void PlannerLegsAcceptedByServer()
        {
            List<BlockRow> trees = new List<BlockRow>();
            Random fr = new Random(5);
            for (int i = 0; i < 450; ++i) trees.Add(Circle(150 + (float)(fr.NextDouble() * 100), 170 + (float)(fr.NextDouble() * 100), 0.5f + (float)fr.NextDouble() * 0.9f));
            Game.ZoneCore.BlockMap map = new Game.ZoneCore.BlockMap();
            T.Check(map.Init(0, 0, 400, 400, 1.0f), "server block map initializes");
            foreach (BlockRow b in trees) map.AddCircle(b.X, b.Y, b.R + 0.5f);
            RoutePlanner pl = new RoutePlanner(trees, 0, 0, 400, 400);
            Random rnd = new Random(11);
            int legs = 0, rejected = 0, trips = 0;
            for (int n = 0; n < 600; ++n)
            {
                float px = 205 + (float)(rnd.NextDouble() * 20 - 10), py = 214 + (float)(rnd.NextDouble() * 20 - 10);
                float ang = (float)(rnd.NextDouble() * Math.PI * 2), rr = (float)Math.Sqrt(rnd.NextDouble()) * 32;
                float tx = 235 + (float)Math.Cos(ang) * rr, ty = 235 + (float)Math.Sin(ang) * rr;
                if (map.IsBlocked(new Game.ZoneCore.Vec2(px, py)) || map.IsBlocked(new Game.ZoneCore.Vec2(tx, ty))) continue;
                ++trips;
                // 자동 전투가 걷는 방식 그대로: 공격 사거리의 85% 지점으로, 경로의 첫 경유점(발밑 제외)으로만 이동을 요청한다
                for (int step = 0; step < 400; ++step)
                {
                    float dx = tx - px, dy = ty - py, dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dist <= 2.3f) break;
                    float k = (dist - 2.1f) / dist, gx = px + dx * k, gy = py + dy * k, wx = gx, wy = gy;
                    List<RoutePoint> p = pl.Find(px, py, gx, gy);
                    if (p == null) break;        // 둘러싸여 갈 길이 없는 대상: 자동 전투는 이동을 요청하지 않고 대상을 포기한다
                    if (p != null) for (int i = 0; i < p.Count; ++i) { float ex = p[i].X - px, ey = p[i].Y - py; if (i == p.Count - 1 || ex * ex + ey * ey > 0.0025f) { wx = p[i].X; wy = p[i].Y; break; } }
                    bool hit; Game.ZoneCore.Vec2 r = map.ClampMove(new Game.ZoneCore.Vec2(px, py), new Game.ZoneCore.Vec2(wx, wy), out hit);
                    ++legs;
                    if (hit && (r.X - px) * (r.X - px) + (r.Y - py) * (r.Y - py) < 0.05f * 0.05f) { ++rejected; break; }
                    if (Math.Abs(r.X - px) + Math.Abs(r.Y - py) < 0.001f) break;       // 접근 지점이 나무 속이라 더 갈 곳이 없다
                    px = r.X; py = r.Y;
                }
            }
            T.Check(trips > 100 && legs > 100, "enough zone 1 trips were sampled (" + trips + ")");
            T.Check(rejected == 0, "the server accepts every planned leg in the forest (rejected " + rejected + " of " + legs + ")");
        }

        /// <summary>NPC 안내(BossRush)가 걷는 방식 그대로(서 있을 자리 -> 경로 -> 가까운 경유점은 건너뜀) 실제 존 1 장애물에서 서버 차단 맵이 구간마다 받아 주는지.</summary>
        public static void NpcRushLegsAcceptedByServer()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            Game.ZoneCore.BlockMap map;
            T.Check(Game.ZoneCore.BlockMapFile.Load(System.IO.Path.Combine(Program.Dir("GameData"), "Block.json"), 1, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY, 1.0f, out map) && map != null, "server block map loads from Block.json");
            if (map == null) return;
            RoutePlanner pl = new RoutePlanner(d.Blocks, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY);
            NpcRow npc = new NpcRow { Id = 1, X = 107f, Y = 102f };
            Random rnd = new Random(3);
            int trips = 0, stuck = 0, arrived = 0, legs = 0;
            for (int n = 0; n < 200; ++n)
            {
                float px = 176f + (float)(rnd.NextDouble() * 30 - 15), py = 180f + (float)(rnd.NextDouble() * 30 - 15);
                if (map.IsBlocked(new Game.ZoneCore.Vec2(px, py))) continue;
                ++trips;
                List<RoutePoint> path = null; int pi = 0; bool ok = false;
                for (int step = 0; step < 600; ++step)
                {
                    float dist = (float)Math.Sqrt((px - npc.X) * (px - npc.X) + (py - npc.Y) * (py - npc.Y));
                    if (dist <= NpcLogic.TalkRange - BossRush.ArriveSlack) { ok = true; break; }
                    float gx, gy; NpcLogic.StandPoint(npc, px, py, out gx, out gy);
                    if (path == null) { path = pl.FindSafe(px, py, gx, gy); pi = 0; if (path == null || path.Count == 0) break; }
                    while (pi < path.Count - 1 && BossRush.WaypointSkips(px, py, path[pi].X, path[pi].Y)) ++pi;
                    bool hit; Game.ZoneCore.Vec2 r = map.ClampMove(new Game.ZoneCore.Vec2(px, py), new Game.ZoneCore.Vec2(path[pi].X, path[pi].Y), out hit);
                    ++legs;
                    if (hit) { ++stuck; break; }                     // 서버가 줄였다 = 위치 보정(Blocked)
                    float mx = path[pi].X - px, my = path[pi].Y - py, ml = (float)Math.Sqrt(mx * mx + my * my), adv = Math.Min(0.5f, ml);   // 한 틱(100ms)에 0.5 걷는다: 경유점에 닿기 전에 다음 경유점으로 바뀔 수 있다
                    if (ml > 0.0001f) { px += mx / ml * adv; py += my / ml * adv; }
                    if (ml <= 0.5f && pi == path.Count - 1) path = null;
                }
                if (ok) ++arrived;
            }
            T.Check(trips > 100 && legs > 100, "enough trips were sampled (" + trips + ")");
            T.Check(stuck == 0, "the server accepts every leg of the walk to the npc (corrected " + stuck + " of " + trips + " trips)");
            T.Check(arrived == trips, "every trip reaches the npc (" + arrived + " of " + trips + ")");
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
            T.Check(end == RushStep.Arrived || end == RushStep.NoBoss || (end == RushStep.Cancelled && s.World.Self.Dead), "the rush ends with arrival or no boss (" + end + ")");          // 길에서 몬스터에 쓰러져 멈춘 것은 경로 문제가 아니다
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
