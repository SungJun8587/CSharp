//***************************************************************************
// BossRush.cs : B 키 "보스에게 돌진" (UI 비의존).
// 가는 길에 몬스터가 있어도 싸우지 않고(자동 전투는 시작할 때 꺼진다) 보스에게 곧장 간다. 시야에 보스가 없으면
// 가장 가까운 보스 출현 위치(Spawn)로 가고, 보스가 시야에 들어오면 그쪽으로 바꾼다. 장애물은 RoutePlanner 로 돌아간다.
// 다른 키/마우스 입력으로 멈추는 것은 화면 쪽(GameCanvas)이 Cancel() 로 처리한다. 서버가 권위라 이 클래스는 이동 "요청"만 보낸다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.World;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Logic
{
    public enum RushStep { None, Moving, Arrived, NoBoss, Cancelled, TimedOut, Danger }

    public sealed class BossRush
    {
        public const long MaxMs = 30000;        // 이 시간 동안 목표에 가까워지지 못하면 포기(먼 길을 가는 동안은 계속 가까워지므로 걸리지 않는다)
        public const long TotalMaxMs = 15 * 60 * 1000;      // 아무리 가까워지고 있어도 이 시간을 넘기면 포기
        public const float ArriveSlack = 0.4f;
        public const int DangerPercent = 25;     // 체력이 이 비율 이하인데 체력 물약이 하나도 없으면 돌진을 멈춘다

        private readonly ViewerSession _s;
        private RoutePlanner _planner; private GameData _planData;
        private List<RoutePoint> _path; private int _pi;
        private float _goalX = float.NaN, _goalY = float.NaN;
        private long _nextThink, _nextSend, _replanAfter, _startMs, _seenCorrect, _nowThink, _progressMs; private float _bestDist = float.MaxValue;

        public bool Active;
        public bool ResumeAuto;                 // 시작할 때 자동 전투가 켜져 있었으면, 끝난 뒤 이어 간다
        public ulong BossId;                    // 시야에 보스가 있으면 그 보스(없으면 0)
        public string BossName = "";
        public bool HasSpot;                    // 월드맵에서 고른 보스 위치(SpotX, SpotY)로 간다. 보스가 시야에 들어와도 그 위치를 향한다
        public float SpotX, SpotY;
        public bool IsPlace;                    // 보스가 아니라 지도에서 찍은 지점으로 가는 이동(배너/연출이 '보스 돌진'이 아니라 '이동'으로 보인다)
        public string Caption = "";             // 배너 위쪽 작은 글(비면 종류별 기본 글). 안내 이유를 알린다(예: 퀘스트 완료)
        public NpcRow Npc;                      // 보스 대신 이 NPC 에게 간다(NPC 안내). 도착 거리는 NpcLogic.TalkRange. 보스 돌진을 시작하면 비워진다

        // ---- 화면 표시용(읽기 전용으로 쓴다): 목표 위치, 남은 거리, 처음 거리, 시작 시각, 남은 경유점
        public float TargetX, TargetY;          // 목표(보스 또는 보스 출현 위치)의 월드 좌표
        public float Distance;                  // 영웅에서 목표까지 남은 거리
        public float StartDistance;             // 돌진을 시작했을 때(목표가 바뀌면 더 큰 값)의 거리 - 진행 막대의 기준
        public RushStep LastEnd;                // 마지막으로 끝난 이유(표시의 마무리 연출이 읽는다)
        public bool AtSpawn;                    // 목표가 살아 있는 보스가 아니라 출현 위치인가
        public long StartMs { get { return _startMs; } }
        public int WaypointCount { get { return _path == null ? 0 : _path.Count - _pi; } }
        public RoutePoint Waypoint(int i) { return _path[_pi + i]; }

        public BossRush(ViewerSession s) { _s = s; }

        /// <summary>돌진을 시작한다. 이미 돌진 중이면 처음부터 다시(자동 전투 복귀 여부는 처음 값을 유지한다).</summary>
        public void Begin(long now, bool resumeAuto)
        {
            ResumeAuto = Active ? ResumeAuto : resumeAuto;
            Active = true; _startMs = now; _progressMs = now; _bestDist = float.MaxValue; _nowThink = now; _nextThink = 0; _nextSend = 0; _replanAfter = 0;
            _path = null; _pi = 0; _goalX = float.NaN; _goalY = float.NaN; BossId = 0; BossName = "";
            Npc = null; Caption = ""; HasSpot = false; IsPlace = false; Distance = 0f; StartDistance = 0f; AtSpawn = false; LastEnd = RushStep.None;
            _seenCorrect = _s.World.LastCorrectMs;
            _stuckN = 0; _detour = false; _lastCorrMs = -100000; _correctionCount = 0; _sentX = _sentY = float.NaN;
        }

        /// <summary>NPC 에게 간다(보스 돌진과 같은 이동/취소/위험 규칙). 길은 RoutePlanner 로 돌아가고 NpcLogic.TalkRange 안에 들면 Arrived.</summary>
        public void BeginNpc(long now, bool resumeAuto, NpcRow npc, string caption = "")
        {
            Begin(now, resumeAuto);
            Npc = npc; BossName = npc.Name; Caption = caption ?? "";
        }

        /// <summary>월드맵에서 고른 보스 위치로 간다(같은 이동/취소/위험 규칙). 위치 가까이(SpotArrive) 들면 Arrived.</summary>
        public void BeginSpot(long now, bool resumeAuto, string name, float x, float y, bool place = false)
        {
            Begin(now, resumeAuto);
            IsPlace = place; HasSpot = true; SpotX = x; SpotY = y; BossName = name ?? "";
        }

        public const float SpotArrive = 3.0f;

        private float _lastCorrX, _lastCorrY; private long _lastCorrMs; private int _stuckN; private bool _detour; private int _correctionCount; private float _sentX, _sentY;      // 같은 자리에서 위치 보정이 되풀이되는지 세어 둔다

        public void Cancel() { if (Active) LastEnd = RushStep.Cancelled; Active = false; _path = null; }

        private Entity FindBoss(long now, float sx, float sy)
        {
            Entity best = null; float bd = float.MaxValue;
            foreach (KeyValuePair<ulong, Entity> kv in _s.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsBoss || e.Dead) continue;
                float x, y; e.PosAt(now, out x, out y);
                float d = (x - sx) * (x - sx) + (y - sy) * (y - sy);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        private SpawnRow NearestBossSpawn(float sx, float sy)
        {
            SpawnRow near = null; float bd = float.MaxValue;
            foreach (SpawnRow sp in _s.Data.Spawns)
            {
                if (!_s.Data.Bosses.ContainsKey(sp.MonsterId)) continue;
                float d = (sp.X - sx) * (sp.X - sx) + (sp.Y - sy) * (sp.Y - sy);
                if (d < bd) { bd = d; near = sp; }
            }
            return near;
        }

        /// <summary>한 틱. Moving 이면 계속 가는 중, 그 밖은 끝난 이유(Active 는 이미 꺼져 있다).</summary>
        public RushStep Update(long now)
        {
            if (!Active) return RushStep.None;
            if (now < _nextThink) return RushStep.Moving;
            _nextThink = now + 100;
            if (!_s.CanAct) { End(RushStep.Cancelled); return RushStep.Cancelled; }
            if (IsDanger(PotionBar.Ratio(_s.World, true), PotionBar.Total(_s.World, true), _s.World.ItemsKnown)) { End(RushStep.Danger); _s.StopMoving(now); return RushStep.Danger; }
            _nowThink = now;
            if (now - _startMs > TotalMaxMs || now - _progressMs > MaxMs) { End(RushStep.TimedOut); _s.StopMoving(now); return RushStep.TimedOut; }

            WorldModel w = _s.World;
            float sx, sy; w.Self.PosAt(now, out sx, out sy);
            float gx, gy;
            Entity boss = Npc != null || HasSpot ? null : FindBoss(now, sx, sy);
            if (Npc != null)
            {
                float dist = Dist(sx, sy, Npc.X, Npc.Y);
                BossId = 0; BossName = Npc.Name; TargetX = Npc.X; TargetY = Npc.Y; AtSpawn = false; Track(dist);
                if (dist <= NpcLogic.TalkRange - ArriveSlack) { End(RushStep.Arrived); _s.StopMoving(now); return RushStep.Arrived; }
                NpcLogic.StandPoint(Npc, sx, sy, out gx, out gy);
            }
            else if (HasSpot)
            {
                float dist = Dist(sx, sy, SpotX, SpotY);
                BossId = 0; TargetX = SpotX; TargetY = SpotY; AtSpawn = true; Track(dist);
                if (dist <= SpotArrive) { End(RushStep.Arrived); _s.StopMoving(now); return RushStep.Arrived; }
                gx = SpotX; gy = SpotY;
            }
            else if (boss != null)
            {
                BossId = boss.Id; BossName = boss.Boss != null ? boss.Boss.Name : "";
                float bx, by; boss.PosAt(now, out bx, out by);
                float dx = bx - sx, dy = by - sy, dist = (float)Math.Sqrt(dx * dx + dy * dy);
                TargetX = bx; TargetY = by; AtSpawn = false; Track(dist);
                HeroRow hero = _s.Data.Hero(_s.HeroId);
                float range = hero != null ? (float)hero.AttackRange : 2.5f;
                float stop = Math.Max(0.5f, range * 0.85f);
                if (dist <= stop + ArriveSlack) { End(RushStep.Arrived); _s.StopMoving(now); return RushStep.Arrived; }
                float k = (dist - stop) / dist;                 // 공격 사거리 안쪽까지만 간다
                gx = sx + dx * k; gy = sy + dy * k;
            }
            else
            {
                BossId = 0; BossName = "";
                SpawnRow sp = NearestBossSpawn(sx, sy);
                if (sp == null) { End(RushStep.NoBoss); return RushStep.NoBoss; }
                gx = sp.X; gy = sp.Y;
                TargetX = gx; TargetY = gy; AtSpawn = true; Track(Dist(sx, sy, gx, gy));
                if ((gx - sx) * (gx - sx) + (gy - sy) * (gy - sy) < 9f) { End(RushStep.NoBoss); _s.StopMoving(now); return RushStep.NoBoss; }
            }

            bool corrected = w.LastCorrectMs != _seenCorrect;     // 서버가 막아서 위치를 고쳤다 -> 경로를 다시 짠다
            if (corrected)
            {
                _seenCorrect = w.LastCorrectMs; _path = null; _pi = 0;
                _replanAfter = now + 250; _nextSend = now + 250;
                sx = w.LastCorrectX; sy = w.LastCorrectY;
                if (w.LastCorrectReason == CorrectPosReason.Blocked || w.LastCorrectReason == CorrectPosReason.PositionMismatch)
                {
                    if (++_correctionCount >= 8) { End(RushStep.TimedOut); _s.StopMoving(now); return RushStep.TimedOut; }
                }
                if (w.LastCorrectReason == CorrectPosReason.Teleported)
                {
                    _correctionCount = 0; _stuckN = 0; _detour = false;
                    _progressMs = now; _bestDist = float.MaxValue;
                    _lastCorrMs = -100000; _sentX = _sentY = float.NaN;
                    return RushStep.Moving;
                }
                float cdx = sx - _lastCorrX, cdy = sy - _lastCorrY;
                _stuckN = (cdx * cdx + cdy * cdy < 2.25f && now - _lastCorrMs < 4000) ? _stuckN + 1 : 0;
                _lastCorrX = sx; _lastCorrY = sy; _lastCorrMs = now;
                _detour = _stuckN >= 2;                 // 같은 자리에서 두 번 넘게 막히면 한 번 비켜 선 뒤 다시 간다
            }
            bool goalMoved = float.IsNaN(_goalX) || Math.Abs(_goalX - gx) > 4f || Math.Abs(_goalY - gy) > 4f;
            if ((_path == null || goalMoved) && now >= _replanAfter)
            {
                Plan(sx, sy, gx, gy);
                _goalX = gx; _goalY = gy; _replanAfter = now + 400;
                if (_path == null || _path.Count == 0) { End(RushStep.TimedOut); if (w.Self.Moving) _s.StopMoving(now); return RushStep.TimedOut; }
            }

            if (_path == null || _path.Count == 0) return RushStep.Moving;
            float mx = gx, my = gy;
            if (_path != null && _path.Count > 0)
            {
                while (_pi < _path.Count - 1 && WaypointSkips(sx, sy, _path[_pi].X, _path[_pi].Y)) { ++_pi; _nextSend = 0; }
                mx = _path[_pi].X; my = _path[_pi].Y;
                if (_pi == _path.Count - 1) { mx = _path[_pi].X; my = _path[_pi].Y; }
            }
            if (WaypointSkips(sx, sy, mx, my)) { End(RushStep.TimedOut); if (w.Self.Moving) _s.StopMoving(now); return RushStep.TimedOut; }
            if (now < _nextSend) return RushStep.Moving;
            if (w.Self.Moving && Dist(mx, my, _sentX, _sentY) < 0.05f) return RushStep.Moving;
            if (!_planner.CanTraverse(sx, sy, mx, my)) { _path = null; _replanAfter = now + 400; if (w.Self.Moving) _s.StopMoving(now); return RushStep.Moving; }
            _nextSend = now + 500;
            if (_s.MoveTo(mx, my, now, true)) { _sentX = mx; _sentY = my; }
            return RushStep.Moving;
        }

        /// <summary>이 경유점을 건너뛰는가: 발밑(0.05 이내)에 닿은 경유점만이다. 그보다 먼 경유점을 건너뛰면 다음 경유점으로 가는 직선이 모퉁이의 나무를 가로질러 서버가 줄인다(위치 보정 Blocked). 자동 전투와 같은 규칙.</summary>
        public static bool WaypointSkips(float sx, float sy, float wx, float wy) { return Dist(sx, sy, wx, wy) < 0.05f; }

        /// <summary>체력이 위험한데(DangerPercent 이하) 쓸 체력 물약이 없으면 true. 가방 현황을 아직 모르면 false.</summary>
        public static bool IsDanger(int hpPercent, uint hpPotions, bool itemsKnown) { return itemsKnown && hpPotions == 0 && hpPercent <= DangerPercent; }

        private void End(RushStep why) { Active = false; LastEnd = why; }

        private void Track(float dist) { Distance = dist; if (dist > StartDistance) StartDistance = dist; if (dist < _bestDist - 1f) { _bestDist = dist; _progressMs = _nowThink; } }

        private static float Dist(float ax, float ay, float bx, float by) { float dx = ax - bx, dy = ay - by; return (float)Math.Sqrt(dx * dx + dy * dy); }

        private void Plan(float sx, float sy, float gx, float gy)
        {
            if (_planner == null || !ReferenceEquals(_planData, _s.Data))
            {
                GameData d = _s.Data;
                _planner = new RoutePlanner(d.Blocks, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY); _planData = d;
            }
            _path = _planner.FindVerified(sx, sy, gx, gy); _pi = 0;
            RoutePoint dp;
            if (_detour && _planner.Detour(sx, sy, gx, gy, _sentX, _sentY, out dp) && _planner.CanTraverse(sx, sy, dp.X, dp.Y))
            {
                List<RoutePoint> rest = _planner.FindVerified(dp.X, dp.Y, gx, gy);
                List<RoutePoint> np = new List<RoutePoint>(); np.Add(dp);
                if (rest != null) { np.AddRange(rest); _path = np; }
            }
            _detour = false;          // 모퉁이에서 넉넉히 떨어진 길(서버 격자로 다시 확인한다)
        }
    }
}
