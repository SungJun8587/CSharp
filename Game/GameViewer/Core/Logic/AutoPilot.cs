//***************************************************************************
// AutoPilot.cs : 뷰어 캐릭터를 자동으로 싸우게 하는 단순 AI (UI 비의존).
//  Off   : 아무것도 안 함
//  Chase : 지정한 대상(TargetId)을 쫓아가 기본 공격 + 스킬 (대상이 죽거나 사라지면 Off)
//  Auto  : 가장 가까운 살아있는 몬스터를 골라 Chase, 없으면 스폰 지점을 순회하며 탐색
// 서버가 권위이므로 이 AI 는 "요청"만 보낸다 (사거리/쿨다운/시야는 서버가 다시 검증한다).
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public enum PilotMode { Off, Chase, Auto }

    public sealed class AutoPilot
    {
        private readonly ViewerSession _s;
        private readonly Dictionary<ulong, long> _blacklist = new Dictionary<ulong, long>();
        private long _nextThinkMs;
        private long _lastMoveMs = -100000;
        private long _lastAttackMs = -100000;
        private float _lastDestX = float.NaN, _lastDestY = float.NaN;
        private int _spawnIndex;
        private long _roamSinceMs;
        private int _blockedHits;
        private long _seenCorrectMs;
        private int _roamOpenFor = -1; private bool _roamOpenOk; private float _roamOpenX, _roamOpenY;      // 이번 탐색 지역에서 고른 트인 점(지역이 바뀔 때만 다시 고른다)
        private bool _unreachable;                           // 이번 이동 요청에서 계획기가 갈 길이 없다고 판단했는지
        public const long UnreachableBlacklistMs = 20000;
        private RoutePlanner _planner; private GameData _planData;      // 장애물을 피하는 경로 계산(존 데이터가 바뀌면 다시 만든다)

        public PilotMode Mode = PilotMode.Off;
        public ulong TargetId;
        public string Note = "";            // 화면 표시용 현재 행동

        public AutoPilot(ViewerSession session) { _s = session; }

        public bool ResumeAuto;             // 자동 전투 중에 대상을 직접 골랐으면, 그 대상과의 싸움이 끝난 뒤 자동 전투로 돌아간다

        public void SetAuto(bool on)
        {
            Mode = on ? PilotMode.Auto : PilotMode.Off;
            ResumeAuto = false;
            if (!on) TargetId = 0;
        }

        private void EndChase() { Mode = ResumeAuto ? PilotMode.Auto : PilotMode.Off; ResumeAuto = false; }

        public void ChaseTarget(ulong id, bool resumeAuto = false)
        {
            TargetId = id;
            Mode = id != 0 ? PilotMode.Chase : PilotMode.Off;
            ResumeAuto = id != 0 && (resumeAuto || (ResumeAuto && Mode == PilotMode.Chase));
            _blockedHits = 0;
        }

        public void Update(long now)
        {
            if (Mode == PilotMode.Off) { Note = ""; return; }
            if (now < _nextThinkMs) return;
            _nextThinkMs = now + 100;

            if (!_s.CanAct) { Note = "대기(사망/미접속)"; return; }
            WorldModel w = _s.World;
            Entity self = w.Self;
            if (self.Casting) { Note = "시전 중"; return; }
            if (_s.SkillPending(now)) { Note = "시전 응답 대기"; return; }

            ObserveCorrections(now, w);

            Entity target = ResolveTarget(now, w);
            float sx, sy; self.PosAt(now, out sx, out sy);

            if (target == null)
            {
                if (Mode == PilotMode.Chase) { EndChase(); TargetId = 0; Note = ""; return; }
                Roam(now, sx, sy);
                return;
            }

            float tx, ty; target.PosAt(now, out tx, out ty);
            float dx = tx - sx, dy = ty - sy;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            HeroRow hero = _s.Data.Hero(_s.HeroId);
            float atkRange = hero != null ? (float)hero.AttackRange : 2.5f;
            long atkInterval = hero != null && hero.AttackIntervalMs > 0 ? hero.AttackIntervalMs : 800;

            // 1) 스킬: 쿨다운이 끝난 것 중 사거리에 들어온 첫 번째
            List<uint> skills = _s.MySkills;
            for (int i = 0; i < skills.Count; ++i)
            {
                SkillRow sk = _s.Data.Skill(skills[i]);
                if (sk == null || _s.SkillCooldownLeftMs(sk.Id, now) > 0) continue;
                if (!SkillWanted(sk, self, dist)) continue;
                // 시전 시간이 있는 스킬은 서버가 시전을 시작하면서 이동을 멈춘다. 여기서 따로 멈춤 요청을 보내면 그 요청이 시전 직전·직후에 닿아 시전을 취소할 수 있다.
                SkillAimResult aim = SkillAim.Resolve(sk, w, sk.IsAlly ? null : target, false, 0f, 0f, now);
                if (!aim.Ok) continue;
                if (_s.UseSkill(sk.Id, aim.TargetId, aim.X, aim.Y, now)) { Note = "스킬 " + sk.Name; return; }
            }

            // 2) 기본 공격 사거리 안이면 멈추고 공격
            if (dist <= atkRange - 0.2f)
            {
                if (self.Moving) _s.StopMoving(now);
                if (now - _lastAttackMs >= atkInterval && _s.Attack(target.Id, now)) _lastAttackMs = now;
                Note = "공격 " + w.NameOf(target);
                return;
            }

            // 3) 접근: 사거리의 85% 지점까지 간다
            float stop = Math.Max(0.5f, atkRange * 0.85f);
            float k = dist > 0.001f ? (dist - stop) / dist : 0f;
            MoveIfNeeded(now, sx + dx * k, sy + dy * k, 1.0f);
            if (_unreachable)
            {
                // 나무 사이에 갇힌 곳이라 갈 길이 없다. 곧장 요청해 봐야 서버가 거부하고 5초 뒤 같은 대상으로 되돌아오며 나무 둘레를 맴돌므로, 길게 포기하고 다른 대상을 고른다.
                _unreachable = false;
                if (Mode == PilotMode.Chase) { EndChase(); TargetId = 0; Note = ""; return; }
                _blacklist[target.Id] = now + UnreachableBlacklistMs; TargetId = 0; _blockedHits = 0; _lastDestX = float.NaN;
                Note = "닿을 수 없는 대상 → 다른 대상";
                return;
            }
            Note = "추적 " + w.NameOf(target) + " (" + dist.ToString("0.0") + ")";
        }

        // ------------------------------------------------------------------

        /// <summary>이 스킬을 지금 쓸 만한지. 적 스킬은 대상이 효과 범위 안일 때, 아군 스킬(치유/보호막)은 체력이 줄었을 때만 쓴다.</summary>
        private static bool SkillWanted(SkillRow sk, Entity self, float distToTarget)
        {
            if (sk.IsAlly)
            {
                float hpRatio = self.MaxHp > 0 ? self.Hp / (float)self.MaxHp : 1f;
                if (sk.Heals) return hpRatio < 0.65f;
                return hpRatio < 0.85f && (sk.StatusId == 0 || !self.HasStatus(sk.StatusId));       // 보호막 등 상태만 거는 아군 스킬
            }
            // 자기 중심 버프(전투 함성, 집중, 그림자 질주): 피해가 없고 상태만 거는 스킬. 교전 직전에 한 번 걸고, 이미 걸려 있으면 다시 쓰지 않는다.
            if (sk.IsArea && sk.Range <= 1.5 && sk.DamagePercent == 0 && sk.FlatDamage == 0)
                return sk.StatusId != 0 && !self.HasStatus(sk.StatusId) && distToTarget <= 9.0;
            if (sk.IsSelf) return distToTarget <= sk.Radius - 0.3;
            return distToTarget <= sk.Range - 0.3;
        }

        private Entity ResolveTarget(long now, WorldModel w)
        {
            Entity t = TargetId != 0 ? w.Find(TargetId) : null;
            if (t != null && !t.Dead && !IsBlacklisted(t.Id, now))
            {
                if (Mode == PilotMode.Auto && !t.IsBoss) { Entity b = FindNearBoss(now, w); if (b != null) { TargetId = b.Id; _blockedHits = 0; return b; } }     // 졸개를 치던 중에도 보스가 가까우면 보스로 바꾼다
                return t;
            }

            if (Mode == PilotMode.Chase) return null;      // 지정 대상이 사라지면 종료
            return PickAuto(now, w);
        }

        /// <summary>보스가 이 거리 안에 있으면 졸개보다 보스를 먼저 친다(보스가 졸개를 계속 불러내서 가까운 졸개만 치다 보스는 한 대도 못 치는 일을 막는다).</summary>
        public const float BossPriorityRange = 16f;

        private Entity FindNearBoss(long now, WorldModel w)
        {
            float sx, sy; w.Self.PosAt(now, out sx, out sy);
            Entity boss = null; float bossD2 = BossPriorityRange * BossPriorityRange;
            foreach (KeyValuePair<ulong, Entity> kv in w.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsMonster || !e.IsBoss || e.Dead || IsBlacklisted(e.Id, now)) continue;
                float ex, ey; e.PosAt(now, out ex, out ey);
                float d2 = (ex - sx) * (ex - sx) + (ey - sy) * (ey - sy);
                if (d2 <= bossD2) { bossD2 = d2; boss = e; }
            }
            return boss;
        }

        private Entity PickAuto(long now, WorldModel w)
        {
            // Auto: 가까운 보스가 있으면 보스, 아니면 가장 가까운 살아있는 몬스터
            float sx, sy; w.Self.PosAt(now, out sx, out sy);
            Entity boss = FindNearBoss(now, w);
            if (boss != null) { if (TargetId != boss.Id) { TargetId = boss.Id; _blockedHits = 0; } return boss; }
            Entity best = null; float bestD2 = float.MaxValue;
            foreach (KeyValuePair<ulong, Entity> kv in w.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsMonster || e.Dead || IsBlacklisted(e.Id, now)) continue;
                float ex, ey; e.PosAt(now, out ex, out ey);
                float d2 = (ex - sx) * (ex - sx) + (ey - sy) * (ey - sy);
                d2 *= OpenPenalty(ex, ey);                // 나무가 빽빽한 곳의 몬스터는 그만큼 멀게 친다(트인 곳의 몬스터를 먼저 잡는다)
                if (d2 < bestD2) { bestD2 = d2; best = e; }
            }
            TargetId = best != null ? best.Id : 0;
            _blockedHits = 0;
            return best;
        }

        /// <summary>대상 거리(제곱)에 곱하는 값: 둘레가 트인 곳 1, 빽빽한 숲 최대 약 (1 + OpenWeight)^2.</summary>
        public const float OpenWeight = 1.2f;
        private float OpenPenalty(float x, float y)
        {
            RoutePlanner p = Planner();
            if (p == null) return 1f;
            float k = 1f + OpenWeight * p.Density(x, y, RoutePlanner.DensityRadius + 1.5f);
            return k * k;
        }

        private bool IsBlacklisted(ulong id, long now)
        {
            long until;
            if (!_blacklist.TryGetValue(id, out until)) return false;
            if (now < until) return true;
            _blacklist.Remove(id);
            return false;
        }

        // 장애물에 막혀 위치 보정이 반복되면 그 대상을 잠시 포기한다.
        private void ObserveCorrections(long now, WorldModel w)
        {
            if (w.LastCorrectMs == _seenCorrectMs) return;
            _seenCorrectMs = w.LastCorrectMs;
            if (w.LastCorrectReason != CorrectPosReason.Blocked && w.LastCorrectReason != CorrectPosReason.PositionMismatch) return;
            _lastDestX = float.NaN;
            _lastMoveMs = now;
            if (++_blockedHits >= 3 && TargetId != 0)
            {
                _blacklist[TargetId] = now + 5000;
                if (Mode == PilotMode.Chase) EndChase();
                TargetId = 0; _blockedHits = 0;
            }
        }

        private void Roam(long now, float sx, float sy)
        {
            List<SpawnRow> spawns = _s.Data.Spawns;
            if (spawns.Count == 0) { Note = "탐색할 스폰 정보 없음"; return; }
            SpawnRow sp = spawns[_spawnIndex % spawns.Count];
            float dx = sp.X - sx, dy = sp.Y - sy;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (_roamSinceMs == 0) _roamSinceMs = now;
            // 지역 한가운데가 나무 속일 수 있어, 지역 안에서 가장 트인 점(길 타일이면 더 좋다)을 목적지로 삼는다
            float ox = sp.X, oy = sp.Y;
            RoutePlanner pl = Planner();
            if (pl != null) { if (_roamOpenFor != _spawnIndex) { _roamOpenFor = _spawnIndex; _roamOpenOk = pl.OpenPointNear(sp.X, sp.Y, Math.Max(4f, sp.Radius), out _roamOpenX, out _roamOpenY); } if (_roamOpenOk) { ox = _roamOpenX; oy = _roamOpenY; } }
            dx = ox - sx; dy = oy - sy; dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (dist < 6f || now - _roamSinceMs > 25000)
            {
                _spawnIndex++; _roamSinceMs = now; _lastDestX = float.NaN;
                return;
            }
            MoveIfNeeded(now, ox, oy, 3.0f);
            if (_unreachable) { _unreachable = false; _spawnIndex++; _roamSinceMs = now; _lastDestX = float.NaN; return; }
            Note = "탐색 → 몬스터 #" + sp.MonsterId + " 지역 (" + dist.ToString("0") + ")";
        }

        private void MoveIfNeeded(long now, float x, float y, float minDelta)
        {
            if (now - _lastMoveMs < 300) return;
            bool far = float.IsNaN(_lastDestX) || Math.Abs(_lastDestX - x) > minDelta || Math.Abs(_lastDestY - y) > minDelta;
            if (!far && _s.World.Self.Moving) return;
            float wx = x, wy = y;
            NextWaypoint(now, ref wx, ref wy);
            if (_unreachable) return;
            if (_s.MoveTo(wx, wy, now, false)) { _lastMoveMs = now; _lastDestX = x; _lastDestY = y; }
        }

        // 서버는 이동을 직선으로만 검사해서, 가는 길에 나무/바위가 있으면 그 앞에서 막힌다(위치 보정 Blocked).
        // 숲이 빽빽한 존에서도 자동 전투가 멈추지 않도록, 목적지까지의 경로를 계획해 다음 경유점으로만 이동을 요청한다.
        // 경유점에 닿아 멈추면 다음 호출에서 다시 계획한다. 길을 못 찾으면(목적지가 막힌 곳 등) 예전처럼 목적지로 곧장 요청한다.
        public const float ScenicMinDist = 14f;      // 이보다 먼 목적지만 트인 길을 고른다(가까우면 곧장/평소 계획)
        public const float ScenicLeg = 40f;          // 한 번에 요청하는 구간의 최대 길이(월드가 바뀌면 다시 계획하도록 너무 길게 잡지 않는다)

        /// <summary>장애물 계획기(존 데이터가 바뀌면 다시 만든다). 장애물이 없으면 null. 길 타일(흙/돌/다리)을 알려 준다.</summary>
        private RoutePlanner Planner()
        {
            GameData d = _s.Data;
            if (d == null || d.Blocks == null || d.Blocks.Count == 0) return null;
            if (_planner == null || !ReferenceEquals(_planData, d))
            {
                _planner = new RoutePlanner(d.Blocks, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY);
                _planData = d;
                Game.MapCore.MapFile m = d.Map;
                if (m != null && m.TileSize > 0f)
                {
                    bool[] road = new bool[256];
                    foreach (Game.MapCore.TileDef t in m.TileDefs)
                        if (t.Id < 256 && !t.Blocked && IsRoadName(t.Name)) road[t.Id] = true;
                    float ts = m.TileSize, ox = d.WorldMinX, oy = d.WorldMinY;
                    _planner.SetRoad(delegate (float px, float py)
                    {
                        ushort id = m.TileAt((int)Math.Floor((px - ox) / ts), (int)Math.Floor((py - oy) / ts));
                        return id < 256 && road[id];
                    });
                }
            }
            return _planner;
        }

        /// <summary>길로 치는 타일 이름(흙길, 돌길, 다리, road/path).</summary>
        public static bool IsRoadName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            return n == "dirt" || n == "stone" || n == "bridge" || n.Contains("road") || n.Contains("path");
        }

        private void NextWaypoint(long now, ref float x, ref float y)
        {
            if (Planner() == null) return;
            float sx, sy; _s.World.Self.PosAt(now, out sx, out sy);
            float gx0 = x - sx, gy0 = y - sy;
            if (gx0 * gx0 + gy0 * gy0 > ScenicMinDist * ScenicMinDist)
            {
                float wx, wy;
                if (_planner.ScenicStep(sx, sy, x, y, ScenicLeg, out wx, out wy) && _planner.CanTraverse(sx, sy, wx, wy)) { x = wx; y = wy; return; }      // 먼 길은 나무가 듬성한 곳/길 타일을 따라 간다
            }
            List<RoutePoint> path = _planner.FindVerified(sx, sy, x, y);
            if (path == null) { _unreachable = true; return; }          // 계획기가 길을 못 찾았다(둘러싸인 곳). 곧장 요청해도 서버가 거부한다
            if (path.Count == 0) { _unreachable = true; return; }
            RoutePoint last = path[path.Count - 1];
            float gdx = last.X - x, gdy = last.Y - y, hdx = last.X - sx, hdy = last.Y - sy;
            if (gdx * gdx + gdy * gdy > 1.0f && hdx * hdx + hdy * hdy < 0.36f) { _unreachable = true; return; }      // 갈 수 있는 끝까지 와서 멈췄는데 목적지가 아직 멀다(나무 속)
            for (int i = 0; i < path.Count; ++i)
            {
                float dx = path[i].X - sx, dy = path[i].Y - sy;
                if (i == path.Count - 1 || dx * dx + dy * dy > 0.0025f) { x = path[i].X; y = path[i].Y; return; }      // 발밑(0.05 이내) 경유점만 건너뛴다. 그보다 먼 첫 경유점을 건너뛰면 서버가 거부하는 직선이 될 수 있다
            }
        }
    }
}
