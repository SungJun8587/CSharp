using System;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Ui;
using Core.Ui;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    /// <summary>판다 펫(클라이언트): 패킷 왕복/방어, 따라다니기, 공격 장면, 월드 연결(모든 존, 내 판다만), 예외 입력. GL 없이 계산부만 확인한다.</summary>
    public static class PetTests
    {
        static readonly float Near = PetFollow.FollowDist + PetFollow.SideOffset + 0.6f;         // 영웅 곁이라고 볼 거리(따라가는 자리 + 여유)
        const ulong Self = 100, M1 = 0x8000000000000001UL;

        static float Dist(float ax, float ay, float bx, float by) { return (float)Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by)); }

        public static void Packets()
        {
            ZcPetNotify n = new ZcPetNotify { Equipped = 2, Count = 2, Tiers = new byte[] { 1, 2 }, Levels = new byte[] { 3, 1 }, Exps = new uint[] { 40, 0 }, ExpToNexts = new uint[] { 60, 20 } };
            byte[] b = n.ToBytes();
            T.Eq(68, b.Length, "pet notify size");
            ZcPetNotify r = ZcPetNotify.Parse(b);
            T.Check(r.Equipped == 2 && r.Count == 2 && r.Tiers[1] == 2 && r.Levels[0] == 3 && r.Exps[0] == 40u && r.ExpToNexts[1] == 20u, "pet notify roundtrip");
            T.Eq(1, r.EquippedLevel, "equipped level");
            T.Eq(1, r.EquippedIndex, "equipped index");
            T.Eq(-1, new ZcPetNotify { Equipped = 0, Count = 1, Tiers = new byte[] { 1 }, Levels = new byte[] { 1 }, Exps = new uint[1], ExpToNexts = new uint[1] }.EquippedIndex, "no pet equipped: index -1");
            T.Eq(-1, new ZcPetNotify { Equipped = 4, Count = 1, Tiers = new byte[] { 1 }, Levels = new byte[] { 1 }, Exps = new uint[1], ExpToNexts = new uint[1] }.EquippedIndex, "equipped tier missing from the book: index -1");
            b[5] = 9;                                                       // count > 5
            bool bad = false; try { ZcPetNotify.Parse(b); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "pet notify rejects bad count");
            bad = false; try { ZcPetNotify.Parse(new byte[10]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "pet notify rejects short packet");

            ZcPetAttackNotify a = ZcPetAttackNotify.Parse(new ZcPetAttackNotify { OwnerId = 7, TargetId = 8, Tier = 3, Damage = 44 }.ToBytes());
            T.Check(a.OwnerId == 7 && a.TargetId == 8 && a.Tier == 3 && a.Damage == 44u, "pet attack roundtrip");
            T.Eq(28, new ZcPetAttackNotify().ToBytes().Length, "pet attack size");
            bad = false; try { ZcPetAttackNotify.Parse(new byte[20]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "pet attack rejects short packet");

            ZcPetFeedNotify f = ZcPetFeedNotify.Parse(new ZcPetFeedNotify { FoodEntityId = 5, ItemId = 5001, Tier = 1, Flags = 3, Level = 9, Gained = 4, Exp = 2, ExpToNext = 20, X = 1.5f, Y = -2f, ArriveMs = 300 }.ToBytes());
            T.Check(f.FoodEntityId == 5 && f.ItemId == 5001 && f.LevelUp && f.MaxLevel && f.Level == 9 && f.Gained == 4 && f.ExpToNext == 20 && f.X == 1.5f && f.Y == -2f && f.ArriveMs == 300, "pet feed roundtrip");
            T.Eq(44, new ZcPetFeedNotify().ToBytes().Length, "pet feed size");
        }

        public static void PlayerNames()
        {
            byte[] b = new ZcPlayerNameNotify { EntityId = 77, Name = "달빛전사" }.ToBytes();
            T.Eq(48, b.Length, "player name size");
            ZcPlayerNameNotify r = ZcPlayerNameNotify.Parse(b);
            T.Check(r.EntityId == 77 && r.Name == "달빛전사", "player name roundtrip");
            bool bad = false; try { ZcPlayerNameNotify.Parse(new byte[10]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "player name rejects short packet");

            WorldModel w = WorldTests.NewWorld();
            w.Apply(Pk.F(new ZcSpawnNotify { EntityId = 77, EntityType = (byte)EntityType.Player, PosX = 12, PosY = 12, Hp = 10, MaxHp = 10, TemplateId = 1 }.ToBytes()), 100);
            Entity other = w.Entities[77];
            T.Check(w.NameOf(other).EndsWith("#77"), "unnamed player falls back to hero name + id");
            w.Apply(Pk.F(b), 110);
            T.Eq("달빛전사", w.NameOf(other), "named player shows nickname");
            w.SelfName = "나의이름";
            w.Clear();
            T.Eq("나의이름", w.SelfName, "own nickname survives zone entry (Clear)");
            T.Eq(0, w.PlayerNames.Count, "other players' names are cleared with the zone");
        }

        public static void ZoneGate()
        {
            T.Check(PetView.ShownIn(0) && PetView.ShownIn(1) && PetView.ShownIn(10), "pet shown in every zone");
            float r, g, b;
            PetView.TintOf(1, out r, out g, out b); T.Check(r == 1f && g == 1f && b == 1f, "tier 1 keeps natural colour");
            PetView.TintOf(5, out r, out g, out b); T.Check(r > b, "tier 5 is golden");
            PetView.TintOf(99, out r, out g, out b); T.Check(r == 1f && g == 1f && b == 1f, "unknown tier keeps natural colour");
        }

        public static void Follow()
        {
            PetFollow p = new PetFollow();
            T.Check(!p.Active, "inactive before first update");
            p.Update(0, 10, 10, 1, 0, 6f, false);
            T.Check(p.Active && Dist(p.X, p.Y, 10, 10) > PetFollow.FollowDist * 0.5f && Dist(p.X, p.Y, 10, 10) < Near, "starts next to the hero");

            // 영웅이 오른쪽으로 걸으면 판다가 따라와 일정 거리에서 멈춘다
            float hx = 10; long now = 0;
            for (int i = 0; i < 120; ++i) { now += 33; hx += 6f * 0.033f; p.Update(now, hx, 10, 1, 0, 6f, false); }
            float d = Dist(p.X, p.Y, hx, 10);
            T.Check(d > PetFollow.FollowDist * 0.5f && d < Near, "keeps following distance while hero walks: " + d);
            T.Check(p.Look.Moving, "moving while the hero walks");
            for (int i = 0; i < 90; ++i) { now += 33; p.Update(now, hx, 10, 1, 0, 0f, false); }
            T.Check(!p.Look.Moving, "stops when it reaches its spot");
            T.Check(Math.Abs(p.Look.Pitch) < 0.2f && p.Look.Nod > -0.3f, "sits upright once it stops: pitch=" + p.Look.Pitch);
            for (int i = 0; i < 40; ++i) { now += 33; hx += 6f * 0.033f; p.Update(now, hx, 10, 1, 0, 6f, false); }
            T.Check(p.Look.Moving && p.Look.Pitch > PetFollow.QuadPitch * 0.8f && p.Look.Nod < PetFollow.QuadNod * 0.8f, "leans onto its front paws while following: pitch=" + p.Look.Pitch);
            float g0 = p.Look.Gait; p.Update(now + 33, hx + 0.2f, 10, 1, 0, 6f, false);
            T.Check(p.Look.Quad > 0.9f && p.Look.Gait != g0, "gait phase advances while walking: quad=" + p.Look.Quad);
            now += 33; hx += 0.2f;
            for (int i = 0; i < 40; ++i) { now += 33; p.Update(now, hx, 10, 1, 0, 0f, false); }
            T.Check(p.X < hx, "stands behind the hero");
            // 오래 걸으면 네 발과 엉덩이로 걷기를 번갈아 한다(둘의 합은 1 을 넘지 않는다)
            float maxQ = 0f, maxW = 0f, maxSum = 0f; int switches = 0; bool wasW = false;
            for (int i = 0; i < 600; ++i)
            {
                now += 33; hx += 6f * 0.033f; p.Update(now, hx, 10, 1, 0, 6f, false);
                maxQ = Math.Max(maxQ, p.Look.Quad); maxW = Math.Max(maxW, p.Look.Waddle); maxSum = Math.Max(maxSum, p.Look.Quad + p.Look.Waddle);
                bool w = p.Look.Waddle > 0.5f; if (w != wasW) { ++switches; wasW = w; }
            }
            T.Check(maxQ > 0.95f && maxW > 0.95f && switches >= 2 && maxSum <= 1.001f, "alternates four-legged and sitting walks: q=" + maxQ + " w=" + maxW + " switches=" + switches + " sum=" + maxSum);
            for (int i = 0; i < 40; ++i) { now += 33; p.Update(now, hx, 10, 1, 0, 0f, false); }
            T.Check(p.Look.Quad < 0.01f && p.Look.Waddle < 0.01f, "sits again when it stops");
            

            // 순간이동(멀리 이동): 달려오지 않고 곁으로 옮긴다
            now += 33; p.Update(now, 400, 300, 1, 0, 6f, false);
            T.Check(Dist(p.X, p.Y, 400, 300) < Near, "snaps next to the hero after a teleport");

            // 크기: 시간이 거꾸로 가거나 크게 건너뛰어도 값이 튀지 않는다
            float x0 = p.X, y0 = p.Y;
            p.Update(now - 5000, 400, 300, 1, 0, 6f, false);
            T.Check(Dist(p.X, p.Y, x0, y0) < 0.5f, "time going backwards does not move the pet");
            p.Update(now + 60000, 400, 300, 1, 0, 6f, false);
            T.Check(Dist(p.X, p.Y, 400, 300) < Near, "a long stall does not overshoot");

            // 잘못된 입력은 무시한다
            float px = p.X, py = p.Y;
            p.Update(now + 60100, float.NaN, 300, 1, 0, 6f, false);
            p.Update(now + 60100, 400, float.PositiveInfinity, 1, 0, 6f, false);
            p.Update(now + 60100, 400, 300, float.NaN, 0, 6f, false);
            T.Check(p.X == px && p.Y == py && !float.IsNaN(p.Look.X), "NaN/Infinity input is ignored");
            p.Update(now + 60200, 400, 300, 0, 0, 0f, false);             // 바라보는 방향 길이 0, 속도 0
            T.Check(!float.IsNaN(p.X) && !float.IsNaN(p.Look.Yaw), "zero facing and zero speed are safe");

            p.Reset();
            T.Check(!p.Active && !p.OnAttack(now, 410, 300), "reset clears the pet and attacks are ignored without a spot");
        }

        // 영웅이 카메라 쪽(화면 아래, +y)을 보면 '뒤'는 화면 위라 판다가 영웅 그림에 가려진다. 그 구간(영웅 발 위 HideDepth, 가로 ClearX 안)에 서지 않아야 한다
        static bool Hidden(PetFollow p, float hx, float hy)
        {
            float up = hy - p.Y, dx = Math.Abs(p.X - hx);
            return up > 0.8f && up < PetFollow.HideDepth && dx < PetFollow.ClearX * 0.8f;
        }

        public static void AttackLook()
        {
            PetFollow p = new PetFollow(); long now = 0;
            p.Update(0, 100, 100, 1, 0, 0f, false);
            T.Check(p.Look.Phase == PetPhase.None, "no phase outside an attack scene");
            float tx = p.X + 12f, ty = p.Y;
            T.Check(p.OnAttack(now, tx, ty), "attack starts");
            float total = p.AttackTotalMs; PetPhase last = PetPhase.None; bool order = true; int impactFrames = 0; float maxSpeed = 0f; bool targetOk = true, fromOk = true, negBefore = true, posAfter = true;
            for (long ms = 0; ms < (long)total + 50; ms += 16)
            {
                now = ms; p.Update(now, 100, 100, 1, 0, 0f, false);
                PetLook l = p.Look;
                if (l.Phase != PetPhase.None)
                {
                    if (l.Phase < last) order = false;
                    last = l.Phase;
                    if (l.PhaseT < -1e-4f || l.PhaseT > 1.0001f) order = false;
                    maxSpeed = Math.Max(maxSpeed, l.Speed);
                    targetOk &= Math.Abs(l.TargetX - tx) < 0.01f && Math.Abs(l.TargetY - ty) < 0.01f;
                    fromOk &= Math.Abs(l.FromX - 100f) < 4f && l.DirX > 0.99f;
                    if (l.Phase <= PetPhase.Roll && l.ImpactMs >= 0f) negBefore = false;
                    if (l.Phase >= PetPhase.Bump && l.ImpactMs < 0f) posAfter = false;
                    if (l.Phase == PetPhase.Bump) ++impactFrames;
                }
            }
            T.Check(order, "phases run Windup, Roll, Bump, Recoil, Dizzy in order with PhaseT in 0..1");
            T.Check(last == PetPhase.Dizzy && p.Look.Phase == PetPhase.None, "the scene ends back in follow mode");
            T.Check(targetOk && fromOk, "the impact point is the target and the roll direction points at it");
            T.Check(negBefore && posAfter && impactFrames > 5, "ImpactMs is negative before the bump and non-negative from the bump on");
            T.Check(maxSpeed > 0.9f && maxSpeed <= 1.0001f, "roll speed peaks near 1 mid-roll: " + maxSpeed);
        }

        public static void NotHidden()
        {
            float[][] dirs = { new float[] { 0, 1 }, new float[] { 0.6f, 0.8f }, new float[] { -0.6f, 0.8f }, new float[] { 1, 0 }, new float[] { 0, -1 } };
            foreach (float[] f in dirs)
            {
                PetFollow p = new PetFollow(); float hx = 50, hy = 50; long now = 0; int hidden = 0, frames = 0;
                p.Update(0, hx, hy, f[0], f[1], 6f, false);
                for (int i = 0; i < 240; ++i)                    // 8 초 걷는다(처음 2 초는 자리를 잡는 시간으로 센다)
                {
                    now += 33; hx += f[0] * 6f * 0.033f; hy += f[1] * 6f * 0.033f; p.Update(now, hx, hy, f[0], f[1], 6f, false);
                    if (i >= 60) { ++frames; if (Hidden(p, hx, hy)) ++hidden; }
                }
                T.Check(hidden == 0, "never behind the hero while walking toward (" + f[0] + "," + f[1] + "): hidden " + hidden + "/" + frames);
                for (int i = 0; i < 120; ++i) { now += 33; p.Update(now, hx, hy, f[0], f[1], 0f, false); }
                T.Check(!Hidden(p, hx, hy) && Dist(p.X, p.Y, hx, hy) < Near, "stands clear of the hero when it stops facing (" + f[0] + "," + f[1] + ")");
            }
            // 가림 회피 계산: 영웅 바로 뒤(화면 위)에서만 옆으로 벌리고, 구간 밖이나 이미 멀리 떨어졌으면 건드리지 않는다
            float cx = PetFollow.ClearX;
            T.Check(Math.Abs(PetFollow.Clearance(0f, -2f, 1f) - cx) < 1e-4f && Math.Abs(PetFollow.Clearance(0f, -2f, -1f) + cx) < 1e-4f, "directly behind the hero: pushed out to ClearX on the chosen side");
            T.Check(PetFollow.Clearance(0.2f, -2f, 1f) > 0f && Math.Abs(0.2f + PetFollow.Clearance(0.2f, -2f, 1f) - cx) < 1e-4f, "a small offset is widened to ClearX");
            T.Check(PetFollow.Clearance(cx + 0.5f, -2f, 1f) == 0f && PetFollow.Clearance(0f, -(PetFollow.HideDepth + 0.5f), 1f) == 0f && PetFollow.Clearance(0f, 1f, 1f) == 0f, "already clear, above the hero's head, or in front: not touched");
            float e1 = PetFollow.Clearance(0f, -0.3f, 1f), e2 = PetFollow.Clearance(0f, -0.6f, 1f), e3 = PetFollow.Clearance(0f, -0.9f, 1f);
            T.Check(e1 > 0f && e1 < e2 && e2 < e3 + 1e-4f, "the push fades in smoothly near the hero's feet (no jump)");
            T.Check(PetFollow.Clearance(0f, 1f, 1f, 1.5f) > 0f && PetFollow.Clearance(0f, 1.6f, 1f, 1.5f) == 0f, "the path push (pad) also covers a little in front of the hero");

            // 영웅이 위로 걷다가(판다는 영웅 아래) 갑자기 카메라 쪽으로 돌아서면 판다는 영웅 몸을 뚫고 뒤로 가지 않고 옆으로 돌아간다
            PetFollow q = new PetFollow(); long t2 = 0; q.Update(0, 50, 50, 0, -1, 6f, false);
            for (int i = 0; i < 90; ++i) { t2 += 33; q.Update(t2, 50, 50 - i * 0.2f, 0, -1, 6f, false); }
            float hy2 = 50 - 90 * 0.2f; int hid = 0, thru = 0;
            for (int i = 0; i < 120; ++i)
            {
                t2 += 33; q.Update(t2, 50, hy2, 0, 1, 0f, false);
                if (Hidden(q, 50, hy2)) ++hid;
                if (Math.Abs(q.X - 50) < 0.6f && Math.Abs(q.Y - hy2) < 1.5f) ++thru;          // 영웅 몸 한가운데
            }
            T.Check(hid == 0 && thru == 0, "turning toward the camera: the pet walks around the hero instead of through/behind: hidden " + hid + ", through " + thru);
            T.Check(!Hidden(q, 50, hy2), "after turning toward the camera the pet ends clear of the hero");
        }

        public static void Attack()
        {
            PetFollow p = new PetFollow();
            long now = 0;
            p.Update(now, 50, 50, 1, 0, 6f, false);
            float sx = p.X, sy = p.Y;
            float tx = 58, ty = 52;                                         // 몬스터
            T.Check(p.OnAttack(now, tx, ty), "attack accepted");
            T.Check(p.Attacking, "attacking flag");

            float total = p.AttackTotalMs, minD = float.MaxValue, maxSquash = 0f, maxPitch = 0f; bool rolled = false;
            int frames = 0;
            for (long t = 0; t <= (long)total + 100; t += 16, ++frames)
            {
                p.Update(now + t, 50, 50, 1, 0, 6f, false);
                PetLook l = p.Look;
                T.Check(!float.IsNaN(l.X) && !float.IsNaN(l.Y) && !float.IsNaN(l.Pitch), "no NaN during the scene");
                minD = Math.Min(minD, Dist(l.X, l.Y, tx, ty)); maxSquash = Math.Max(maxSquash, l.Squash); maxPitch = Math.Max(maxPitch, Math.Abs(l.Pitch)); rolled |= l.Rolling;
            }
            T.Check(rolled, "rolls toward the target");
            T.Check(minD < PetFollow.BumpGap + 0.2f && minD > PetFollow.BumpGap - 0.2f, "bumps at the gap in front of the target: " + minD);
            T.Check(maxSquash > 0.12f, "squashes on impact");
            float roll = Dist(sx, sy, tx, ty) - PetFollow.BumpGap;
            T.Check(maxPitch > roll / PetFollow.RollRadius * 0.9f, "rotation matches the distance rolled (no sliding)");
            T.Check(!p.Attacking, "scene ends");

            // 장면이 끝나면 영웅 곁으로 돌아온다
            long n2 = now + (long)total + 200;
            for (int i = 0; i < 200; ++i) { n2 += 33; p.Update(n2, 50, 50, 1, 0, 6f, false); }
            T.Check(Dist(p.X, p.Y, 50, 50) < Near, "returns to the hero after the scene");

            // 아주 먼 대상은 장면을 만들지 않는다
            T.Check(!p.OnAttack(n2, 50 + PetFollow.AttackMaxRange + 5f, 50), "too far target is ignored");
            T.Check(!p.OnAttack(n2, float.NaN, 50), "NaN target is ignored");
            // 가까운 대상(바로 옆)도 안전하다
            T.Check(p.OnAttack(n2, p.X + 0.2f, p.Y), "adjacent target accepted");
            for (long t = 0; t < 3000; t += 16) { p.Update(n2 + t, 50, 50, 1, 0, 6f, false); T.Check(!float.IsNaN(p.Look.X), "adjacent scene is finite"); }
            // 영웅이 죽었으면 공격 장면을 시작하지 않는다
            p.Update(n2 + 4000, 50, 50, 1, 0, 6f, true);
            T.Check(!p.OnAttack(n2 + 4000, 56, 50), "no attack while the hero is dead");
            // 공격 중에 영웅이 멀리 이동하면 장면을 접고 곁으로 간다
            p.Update(n2 + 4100, 50, 50, 1, 0, 6f, false);
            T.Check(p.OnAttack(n2 + 4100, 56, 50), "attack again");
            p.Update(n2 + 4150, 500, 500, 1, 0, 6f, false);
            T.Check(!p.Attacking && Dist(p.X, p.Y, 500, 500) < Near, "scene aborted by a teleport");
            // 장면 중에 새 공격이 오면 지금 자리에서 다시 시작한다
            PetFollow q = new PetFollow(); q.Update(0, 0, 0, 1, 0, 6f, false);
            q.OnAttack(0, 8, 0); q.Update(400, 0, 0, 1, 0, 6f, false); float mid = q.X;
            T.Check(q.OnAttack(400, 8, 3), "re-attack during the scene");
            q.Update(401, 0, 0, 1, 0, 6f, false);
            T.Check(Math.Abs(q.X - mid) < 0.5f, "re-attack starts from the current spot");
        }

        public static void WorldFlow()
        {
            WorldModel w = WorldTests.NewWorld();
            w.PetEnabled = true;
            long now = 1000;
            w.Apply(Pk.F(new ZcPetNotify { Equipped = 1, Count = 1, Tiers = new byte[] { 1 }, Levels = new byte[] { 5 }, Exps = new uint[] { 3 }, ExpToNexts = new uint[] { 30 } }.ToBytes()), now);
            w.Update(now);
            T.Check(w.MyPets != null && w.Pet.Active, "pet appears for an equipped pet in an enabled zone");

            w.Apply(Pk.F(Pk.Spawn(M1, EntityType.Monster, 18, 12, 18, 12, 3, false, 100, 100, false, 1)), now);
            now += 50; w.Update(now);
            w.Apply(Pk.F(new ZcPetAttackNotify { OwnerId = Self, TargetId = M1, Tier = 1, Damage = 12 }.ToBytes()), now);
            T.Check(w.Pet.Attacking && w.PetAttackMs == now, "own pet attack starts the scene");

            // 다른 플레이어의 판다, 없는 대상은 무시한다
            PetFollow before = w.Pet; long am = w.PetAttackMs;
            w.Apply(Pk.F(new ZcPetAttackNotify { OwnerId = 555, TargetId = M1, Tier = 1, Damage = 12 }.ToBytes()), now + 10);
            w.Apply(Pk.F(new ZcPetAttackNotify { OwnerId = Self, TargetId = 0x8000000000000777UL, Tier = 1, Damage = 12 }.ToBytes()), now + 20);
            T.Check(w.PetAttackMs == am, "others' pets and unknown targets are ignored");

            // 먹이: 현황 갱신 + 로그, 레벨 업 표시
            int logs = w.Log.Count;
            w.Apply(Pk.F(new ZcPetFeedNotify { FoodEntityId = 9, ItemId = 5001, Tier = 1, Flags = ZcPetFeedNotify.FlagLevelUp, Level = 6, Gained = 4, Exp = 1, ExpToNext = 35 }.ToBytes()), now + 30);
            T.Check(w.MyPets.Levels[0] == 6 && w.MyPets.Exps[0] == 1 && w.Log.Count == logs + 1, "feed updates the book and logs");
            T.Check(w.PetGainMs == now + 30 && w.PetLevelUpMs == now + 30, "feed stamps the exp bar effects");

            // 해제하면 판다가 사라진다
            w.Apply(Pk.F(new ZcPetNotify { Equipped = 0, Count = 1, Tiers = new byte[] { 1 }, Levels = new byte[] { 6 }, Exps = new uint[] { 1 }, ExpToNexts = new uint[] { 35 } }.ToBytes()), now + 40);
            w.Update(now + 50);
            T.Check(!w.Pet.Active, "unequipping removes the pet");

            // 다른 존에서도 장착하면 보인다
            WorldModel w2 = WorldTests.NewWorld();
            w2.PetEnabled = PetView.ShownIn(1);
            w2.Apply(Pk.F(new ZcPetNotify { Equipped = 1, Count = 1, Tiers = new byte[] { 1 }, Levels = new byte[] { 5 }, Exps = new uint[] { 0 }, ExpToNexts = new uint[] { 30 } }.ToBytes()), 1000);
            w2.Update(1000);
            T.Check(w2.Pet.Active, "pet follows in other zones too");

            // 재입장(Clear)하면 상태를 잊는다
            w.PetEnabled = true; w.Apply(Pk.F(new ZcPetNotify { Equipped = 1, Count = 1, Tiers = new byte[] { 1 }, Levels = new byte[] { 6 }, Exps = new uint[] { 1 }, ExpToNexts = new uint[] { 35 } }.ToBytes()), now + 60);
            w.Update(now + 60); T.Check(w.Pet.Active, "pet back");
            w.Clear();
            T.Check(w.MyPets == null && !w.Pet.Active && !w.PetEnabled, "clear forgets the pet");

            // 깨진 펫 패킷은 세고 무시한다
            long mal = w.MalformedPacketCount;
            w.Apply(new Frame(ZcPetNotify.Type, new byte[9]), 5);
            w.Apply(new Frame(ZcPetAttackNotify.Type, new byte[9]), 5);
            w.Apply(new Frame(ZcPetFeedNotify.Type, new byte[9]), 5);
            T.Eq(mal + 3, w.MalformedPacketCount, "malformed pet packets are counted");
        }

        static PetTierRow Tier(uint tier, uint unlock, uint cur, uint price) { return new PetTierRow { Tier = tier, Name = "판다" + tier, UnlockLevel = unlock, PriceCurrencyId = cur, Price = price, Attack = 25, AttackIntervalMs = 3000, HpBonusPermille = 40, DefenseBonusPermille = 40 }; }

        public static void BookRules()
        {
            PetActionInfo a = PetBookRules.For(Tier(1, 10, 0, 0), false, false, 5, 0);
            T.Check(a.Action == PetAction.None && a.Status.Contains("Lv 10"), "free tier below its level: nothing to press");
            a = PetBookRules.For(Tier(1, 10, 0, 0), false, false, 10, 0);
            T.Check(a.Action == PetAction.None && a.Status == "곧 지급", "free tier at its level is granted by the server");
            a = PetBookRules.For(Tier(2, 20, 1, 8000), false, false, 19, 99999);
            T.Check(a.Action == PetAction.None && a.Status.Contains("Lv 20"), "paid tier below its level");
            a = PetBookRules.For(Tier(2, 20, 1, 8000), false, false, 20, 100);
            T.Check(a.Action == PetAction.Buy && !a.CanAfford && a.Label == "구매 8,000", "gold tier: buy disabled without gold");
            a = PetBookRules.For(Tier(2, 20, 1, 8000), false, false, 20, 8000);
            T.Check(a.Action == PetAction.Buy && a.CanAfford, "gold tier: buy enabled with exact gold");
            a = PetBookRules.For(Tier(4, 40, 2, 800), false, false, 50, 999999);
            T.Check(a.Action == PetAction.None, "premium-currency tier is not bought in the zone");
            a = PetBookRules.For(Tier(2, 20, 3, 200), false, false, 20, 199);
            T.Check(a.Action == PetAction.Buy && !a.CanAfford && a.Status == "200 레드 다이아", "red diamond tier is bought in the zone, short");
            a = PetBookRules.For(Tier(2, 20, 3, 200), false, false, 20, 200);
            T.Check(a.Action == PetAction.Buy && a.CanAfford, "red diamond tier affordable with its own balance");
            a = PetBookRules.For(Tier(2, 20, 1, 8000), true, false, 1, 0);
            T.Check(a.Action == PetAction.Equip, "owned: equip regardless of level");
            a = PetBookRules.For(Tier(2, 20, 1, 8000), true, true, 1, 0);
            T.Check(a.Action == PetAction.Unequip, "equipped: unequip");
            a = PetBookRules.For(null, false, false, 1, 0);
            T.Check(a.Action == PetAction.None, "unknown tier row is safe");
            T.Check(PetBookRules.Fill(5, 0) == 1f && PetBookRules.Fill(0, 10) == 0f && PetBookRules.Fill(50, 10) == 1f && Math.Abs(PetBookRules.Fill(5, 10) - 0.5f) < 1e-6f, "exp bar fill clamps");
        }

        public static void ReqPackets()
        {
            byte[] e = ZcPetEquipReq.ToBytes(3), b = ZcPetBuyReq.ToBytes(2);
            T.Check(e.Length == 8 && e[4] == 3 && BitConverter.ToUInt16(e, 2) == 2046, "equip request layout");
            T.Check(b.Length == 8 && b[4] == 2 && BitConverter.ToUInt16(b, 2) == 2047, "buy request layout");
            ZcPetResNotify r = ZcPetResNotify.Parse(new ZcPetResNotify { Op = 1, Result = 5, Tier = 2 }.ToBytes());
            T.Check(r.Op == 1 && r.Result == 5 && r.Tier == 2, "result roundtrip");
            bool bad = false; try { ZcPetResNotify.Parse(new byte[5]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short result rejected");
            for (byte c = 1; c < 12; ++c) T.Check(ZcPetResNotify.Text(c).Length > 0, "text for result " + c);
            T.Eq("", ZcPetResNotify.Text(0), "ok has no text");
            T.Check((int)PetOpResult.Ok == 0 && (int)PetOpResult.Unknown == 1 && (int)PetOpResult.NotOwned == 2 && (int)PetOpResult.AlreadyOwned == 3 && (int)PetOpResult.LevelTooLow == 4 && (int)PetOpResult.NotEnough == 5 && (int)PetOpResult.NotForSale == 6 && (int)PetOpResult.PaidOnly == 7 && (int)PetOpResult.Dead == 8, "PetOpResult values pinned to server");

            WorldModel w = WorldTests.NewWorld();
            int logs = w.Log.Count;
            w.Apply(Pk.F(new ZcPetResNotify { Op = 1, Result = 5, Tier = 2 }.ToBytes()), 500);
            T.Check(w.LastPetResult == 5 && w.LastPetOpMs == 500 && w.Log.Count == logs + 1, "failed result is remembered and logged");
            w.Apply(Pk.F(new ZcPetResNotify { Op = 2, Result = 0, Tier = 1 }.ToBytes()), 600);
            T.Check(w.LastPetResult == 0 && w.Log.Count == logs + 1, "ok result clears the reason without logging");
            w.Apply(new Frame(ZcPetResNotify.Type, new byte[5]), 700);
            w.Clear(); T.Check(w.LastPetResult == 0 && w.LastPetOpMs == 0, "clear forgets the last result");
        }

        /// <summary>전투력 미리보기: 패킷(서버 배치 그대로), 변화 글자, 판다 카드 줄(장착 중=다음 레벨, 보유만=장착 시, 최대/잠김은 없음).</summary>
        public static void Preview()
        {
            byte[] rq = ZcPowerPreviewReq.ToBytes(PowerPreviewKind.Pets);
            T.Check(rq.Length == 8 && BitConverter.ToUInt16(rq, 0) == 8 && BitConverter.ToUInt16(rq, 2) == 2073 && rq[4] == 1, "preview request layout");

            byte[] b = new byte[ZcPowerPreviewRes.Size];            // 서버 배치: [헤더 4][result][kind][count][pad][current u32][(tier, flags, pad 2, equip i32, level i32) x 5]
            BitConverter.GetBytes((ushort)b.Length).CopyTo(b, 0); BitConverter.GetBytes((ushort)2074).CopyTo(b, 2);
            b[5] = 1; b[6] = 2; BitConverter.GetBytes(12345u).CopyTo(b, 8);
            b[12] = 1; BitConverter.GetBytes(0).CopyTo(b, 16); BitConverter.GetBytes(45).CopyTo(b, 20);
            b[24] = 3; b[25] = PowerPreviewPet.FlagMaxLevel; BitConverter.GetBytes(-120).CopyTo(b, 28); BitConverter.GetBytes(-120).CopyTo(b, 32);
            ZcPowerPreviewRes g = ZcPowerPreviewRes.Parse(b);
            PowerPreviewPet p3;
            T.Check(g.Result == 0 && g.Current == 12345u && g.Pets.Length == 2 && g.Pets[0].LevelDelta == 45 && g.TryGet(3, out p3) && p3.EquipDelta == -120 && p3.MaxLevel && !g.TryGet(2, out p3), "preview response parse and lookup");
            b[6] = 9;
            T.Eq(5, ZcPowerPreviewRes.Parse(b).Pets.Length, "entry count is clamped");

            T.Eq("▲ +1,234", PetView2.DeltaText(1234), "gain text");
            T.Eq("▼ -45", PetView2.DeltaText(-45), "loss text");
            T.Eq("-", PetView2.DeltaText(0), "no change text");
            T.Eq("▼ -2,147,483,648", PetView2.DeltaText(int.MinValue), "smallest value does not overflow");

            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            UiPetInfo info = new UiPetInfo { Known = true };
            info.Rows.Add(new UiPetRow { Tier = 1, Name = "아기 판다", Owned = true, Equipped = true, Level = 3, Exp = 5, ExpToNext = 10, HasPreview = true, LevelDelta = 45, EquipDelta = 0, Action = PetAction.Unequip, ActionLabel = "해제" });
            info.Rows.Add(new UiPetRow { Tier = 2, Name = "초록 판다", Owned = true, Level = 2, Exp = 1, ExpToNext = 10, HasPreview = true, EquipDelta = -120, LevelDelta = 30, Action = PetAction.Equip, ActionLabel = "장착" });
            info.Rows.Add(new UiPetRow { Tier = 3, Name = "푸른 판다", UnlockLevel = 30, HasPreview = true, EquipDelta = 999, Action = PetAction.None });
            info.Rows.Add(new UiPetRow { Tier = 4, Name = "보라 판다", Owned = true, Equipped = true, Level = 9, MaxLevel = true, HasPreview = true, LevelDelta = 0, Action = PetAction.Unequip });
            info.Rows.Add(new UiPetRow { Tier = 5, Name = "황금 판다", Owned = true, Level = 1, Exp = 0, ExpToNext = 10, Action = PetAction.Equip });      // 미리보기 없음
            PetWindow win = new PetWindow(new FixedPetSource(info));
            m.Show(win); m.Update(1100);
            PetView2 view = null;
            foreach (UiWidget w in win.Children) { PetView2 v = w as PetView2; if (v != null) view = v; }
            RecordingCanvas c = new RecordingCanvas();

            view.Selected = 0; c.Clear(); m.Draw(c);
            T.Check(c.HasText("다음 레벨 전투력") && c.HasText("▲ +45") && !c.HasText("장착 시 전투력"), "equipped pet shows the next level gain");
            AttendanceViewTests.DumpWindow(m, "pet");
            view.Selected = 1; c.Clear(); m.Draw(c);
            T.Check(c.HasText("장착 시 전투력") && c.HasText("▼ -120") && !c.HasText("다음 레벨 전투력"), "owned pet shows the equip change, negative included");
            view.Selected = 2; c.Clear(); m.Draw(c);
            T.Check(!c.HasText("장착 시 전투력") && !c.HasText("다음 레벨 전투력") && !c.HasText("▲ +999"), "locked pet shows no preview");
            view.Selected = 3; c.Clear(); m.Draw(c);
            T.Check(!c.HasText("다음 레벨 전투력"), "max level pet has no next level line");
            view.Selected = 4; c.Clear(); m.Draw(c);
            T.Check(!c.HasText("장착 시 전투력"), "no preview from the server -> no line");
        }

        public static void Window()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            UiPetInfo info = new UiPetInfo { Known = true, Gold = 1234 };
            info.Rows.Add(new UiPetRow { Tier = 1, Name = "아기 판다", Owned = true, Equipped = true, Level = 3, Exp = 5, ExpToNext = 10, Action = PetAction.Unequip, ActionLabel = "해제", Status = "장착 중", AttackText = "25", IntervalText = "3.0초", HpText = "+4%", DefText = "+4%" });
            info.Rows.Add(new UiPetRow { Tier = 2, Name = "초록 판다", UnlockLevel = 20, Action = PetAction.Buy, ActionLabel = "구매 8,000", CanAfford = false, Status = "8,000 골드" });
            info.Rows.Add(new UiPetRow { Tier = 3, Name = "푸른 판다", UnlockLevel = 30, Action = PetAction.None, ActionLabel = "Lv 30 필요", Status = "Lv 30 필요" });
            info.Rows.Add(new UiPetRow { Tier = 4, Name = "보라 판다", UnlockLevel = 40, Action = PetAction.None, ActionLabel = "유료 재화", Status = "유료 800" });
            info.Rows.Add(new UiPetRow { Tier = 5, Name = "황금 판다", UnlockLevel = 50, Owned = true, Level = 9, MaxLevel = true, Action = PetAction.Equip, ActionLabel = "장착", Status = "보유" });
            FixedPetSource src = new FixedPetSource(info);
            PetWindow win = new PetWindow(src);
            m.Show(win); m.Update(1100);
            T.Check(win.Bounds.W == UiWindowSize.TallW && win.Bounds.H == UiWindowSize.TallH, "pet window uses the tall tier");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("아기 판다") && c.HasText("Lv 3") && c.HasText("5 / 10") && c.HasText("1,234") && c.HasText("보유 2 / 5") && c.HasText("판다 도감"), "card, exp bar, gold and collection drawn");
            PetView2 view = null;
            foreach (UiWidget w in win.Children) { PetView2 v = w as PetView2; if (v != null) view = v; }
            T.Check(view != null, "window holds the pet view");
            T.Eq(0, view.Selected, "equipped pet is selected by default");
            T.Check(view.ActionButton.Visible && view.ActionButton.Text == "해제", "unequip button for the equipped pet");
            view.ActionButton.Click();
            T.Check(src.Acts.Count == 1 && src.Acts[0] == 1, "unequip sends the tier");

            UiRect o = view.AbsBounds;
            UiRect t1 = PetView2.ThumbRect(o, 1, 5);
            view.OnPointerDown(t1.CenterX, t1.CenterY, 0);
            T.Eq(1, view.Selected, "clicking a collection card selects it");
            c.Clear(); m.Draw(c);
            T.Check(view.ActionButton.Visible && !view.ActionButton.Enabled && view.ActionButton.Text == "구매 8,000", "unaffordable purchase disabled");
            view.ActionButton.Click(); T.Eq(1, src.Acts.Count, "disabled purchase sends nothing");
            view.OnPointerDown(t1.CenterX, t1.CenterY, 0); T.Eq(1, src.Acts.Count, "clicking a selected card again cannot buy what is unaffordable");
            info.Rows[1].CanAfford = true; c.Clear(); m.Draw(c); view.ActionButton.Click();
            T.Check(src.Acts.Count == 2 && src.Acts[1] == 2, "affordable purchase sends the tier");
            view.Selected = 2; c.Clear(); m.Draw(c);
            T.Check(!view.ActionButton.Enabled, "level-locked tier cannot be pressed");
            view.Selected = 3; c.Clear(); m.Draw(c);
            T.Check(!view.ActionButton.Enabled, "premium tier cannot be pressed");
            view.Selected = 4; c.Clear(); m.Draw(c);
            T.Check(c.HasText("최대 레벨") && view.ActionButton.Enabled && view.ActionButton.Text == "장착", "max-level pet shows the full bar and can be equipped");
            UiRect t4 = PetView2.ThumbRect(o, 4, 5); view.OnPointerDown(t4.CenterX, t4.CenterY, 0);
            T.Check(src.Acts.Count == 3 && src.Acts[2] == 5, "second click on the selected card runs its action");
            info.Message = "재화가 모자랍니다"; c.Clear(); m.Draw(c); T.Check(c.HasText("재화가 모자랍니다"), "failure reason shown");
            info.Known = false; c.Clear(); m.Draw(c); T.Check(c.HasText("서버에 접속"), "message before the server reports");
            foreach (UiWidget w in win.Children) if (w == view) T.Check(!view.ActionButton.Visible, "no button before the server reports");

            // 모든 자식이 창 안에 든다
            info.Known = true; c.Clear(); m.Draw(c);
            UiRect wr = win.AbsBounds; bool inside = true;
            foreach (UiWidget w in win.Children) { UiRect r2 = w.AbsBounds; if (r2.X < wr.X || r2.Y < wr.Y || r2.Right > wr.Right + 0.5f || r2.Bottom > wr.Bottom + 0.5f) inside = false; }
            T.Check(inside, "pet view stays inside the window");
            UiRect last = PetView2.ThumbRect(o, 4, 5);
            T.Check(last.Right <= o.X + PetView2.W + 0.01f && last.Bottom < o.Y + PetView2.ButtonY, "collection cards fit above the button");
        }

        public static void TierTable()
        {
            string json = "{\"PetTier\":[{\"Tier\":1,\"Name\":\"아기\",\"UnlockLevel\":10,\"Attack\":25,\"AttackIntervalMs\":3000,\"HpBonusPermille\":40,\"DefenseBonusPermille\":40},{\"Tier\":2,\"Name\":\"갈색\",\"UnlockLevel\":20,\"PriceCurrencyId\":1,\"Price\":8000},{\"Tier\":9,\"Name\":\"범위밖\"}]}";
            GameData d = GameData.Load(delegate (string t) { return t == "PetTier" ? json : null; }, 0);
            T.Eq(2, d.PetTiers.Count, "tiers loaded, out-of-range tier skipped");
            T.Check(d.PetTiers[1].IsFree && !d.PetTiers[2].IsFree && d.PetTiers[2].Price == 8000 && d.PetTiers[1].Attack == 25, "tier fields");
            GameData none = GameData.Load(delegate (string t) { return null; }, 0);
            T.Eq(0, none.PetTiers.Count, "missing PetTier table is fine");
        }
    }
}
