using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using Pk = GameViewer.Core.Protocol.ServerPackets;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    /// <summary>테스트용 가짜 Gateway. 한 연결을 받아 스크립트를 실행하고, 클라이언트가 보낸 패킷을 모아둔다.</summary>
    public sealed class FakeGateway : IDisposable
    {
        readonly TcpListener _l;
        readonly List<Frame> _got = new List<Frame>();
        readonly object _lock = new object();
        NetworkStream _st;
        readonly Thread _accept;
        readonly ManualResetEvent _connected = new ManualResetEvent(false);
        public int Port { get { return ((IPEndPoint)_l.LocalEndpoint).Port; } }

        public FakeGateway()
        {
            _l = new TcpListener(IPAddress.Loopback, 0);
            _l.Start();
            _accept = new Thread(AcceptLoop); _accept.IsBackground = true; _accept.Start();
        }

        void AcceptLoop()
        {
            try
            {
                while (true)            // 연결을 하나씩 차례로 받는다(재접속 시험용). 이전 연결이 끊긴 뒤에 다음 연결을 받는다
                {
                    TcpClient c = _l.AcceptTcpClient();
                    c.NoDelay = true;
                    _st = c.GetStream();
                    Interlocked.Increment(ref _connections);
                    _connected.Set();
                    byte[] buf = new byte[4096];
                    PacketFramer fr = new PacketFramer(4096);
                    List<Frame> tmp = new List<Frame>();
                    try
                    {
                        while (true)
                        {
                            int n = _st.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            tmp.Clear(); fr.Push(buf, 0, n, tmp);
                            lock (_lock) { _got.AddRange(tmp); }
                        }
                    }
                    catch (Exception) { }           // 이쪽에서 닫았거나 상대가 끊었다: 다음 연결을 기다린다
                }
            }
            catch { }
        }

        int _connections;
        /// <summary>지금까지 받은 연결 수.</summary>
        public int Connections { get { return Thread.VolatileRead(ref _connections); } }
        public bool WaitConnected(int ms) { return _connected.WaitOne(ms); }
        /// <summary>연결이 n 개가 될 때까지 기다린다.</summary>
        public bool WaitConnections(int n, int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (Connections >= n) return true; Thread.Sleep(5); }
            return false;
        }

        public void Send(byte[] pkt, bool byteByByte)
        {
            if (byteByByte) { for (int i = 0; i < pkt.Length; ++i) { _st.Write(pkt, i, 1); _st.Flush(); } }
            else _st.Write(pkt, 0, pkt.Length);
        }
        public void Send(byte[] pkt) { Send(pkt, false); }

        /// <summary>조건에 맞는 패킷이 올 때까지 기다린다(그 앞의 패킷은 버린다). 없으면 null.</summary>
        public Frame? Wait(ushort type, Func<Frame, bool> pred, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                lock (_lock)
                {
                    for (int i = 0; i < _got.Count; ++i)
                    {
                        if (_got[i].Type == type && (pred == null || pred(_got[i])))
                        {
                            Frame f = _got[i];
                            _got.RemoveRange(0, i + 1);
                            return f;
                        }
                    }
                }
                Thread.Sleep(5);
            }
            return null;
        }

        public int Count(ushort type)
        {
            lock (_lock) { int n = 0; foreach (Frame f in _got) if (f.Type == type) ++n; return n; }
        }

        public void CloseClient() { try { _st.Close(); } catch { } }
        public void Dispose() { try { _l.Stop(); } catch { } try { if (_st != null) _st.Close(); } catch { } }
    }

    public static class SessionTests
    {
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static long Now { get { return Clock.ElapsedMilliseconds + 100000; } }

        static ViewerConfig Cfg(int port, uint hero)
        {
            ViewerConfig c = new ViewerConfig();
            c.Port = port; c.CharId = 777; c.ZoneId = 1; c.HeroId = hero; c.DataDir = Program.Dir("GameData");
            c.ConnectTimeoutMs = 1500; c.MoveIntervalMs = 120;
            return c;
        }

        static ViewerSession NewSession(ViewerConfig c)
        {
            GameData d = GameData.Load(c.DataDir, c.ZoneId);
            return new ViewerSession(c, d);
        }

        static bool Pump(ViewerSession s, AutoPilot pilot, Func<bool> cond, int timeoutMs)
        {
            long end = Now + timeoutMs;
            while (Now < end)
            {
                s.Update(Now);
                if (pilot != null) pilot.Update(Now);
                if (cond()) return true;
                Thread.Sleep(5);
            }
            return false;
        }

        // 세션을 계속 돌리면서(Update 가 있어야 로그인 패킷이 나간다) 서버가 받을 패킷을 기다린다.
        static Frame? Expect(FakeGateway gw, ViewerSession s, ushort type, int timeoutMs)
        {
            long end = Now + timeoutMs;
            while (Now < end)
            {
                s.Update(Now);
                Frame? f = gw.Wait(type, null, 10);
                if (f.HasValue) return f;
            }
            return null;
        }

        // 로그인 -> 입장 -> 자기 자신 + 몬스터 스폰까지 진행한다.
        static ViewerSession Enter(FakeGateway gw, uint hero, bool fragmented)
        {
            ViewerSession s = NewSession(Cfg(gw.Port, hero));
            s.Start(Now);
            T.Check(gw.WaitConnected(2000), "client connected");
            Frame? login = Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
            T.Check(login.HasValue, "server got login req");
            if (login.HasValue)
            {
                T.Eq(777UL, new PacketReader(login.Value.Data, 4).U64(), "login charId");
                gw.Send(Pk.LoginRes(true, GatewayResult.Ok, 55), fragmented);
            }
            Frame? enter = Expect(gw, s, (ushort)GatewayPacketType.GwEnterZoneReq, 2000);
            T.Check(enter.HasValue, "server got enter req");
            if (enter.HasValue)
            {
                PacketReader r = new PacketReader(enter.Value.Data, 4);
                T.Eq(1u, r.U32(), "enter zone"); T.Eq(hero, r.U32(), "enter hero");
                gw.Send(Pk.EnterRes(true, GatewayResult.Ok, 1, 20, 20));
                gw.Send(Pk.Spawn(777, EntityType.Player, 20, 20, 20, 20, 6, false, 150, 150, false, 1));
                gw.Send(Pk.Spawn(0x8000000000000001UL, EntityType.Monster, 24, 20, 24, 20, 3, false, 120, 120, false, 1));
            }
            Pump(s, null, delegate { return s.State == SessionState.InZone && s.World.Entities.Count == 2; }, 3000);
            return s;
        }

        /// <summary>스킬 창: 서버가 알려 준 보유/장착 현황이 스킬바 순서가 되고, 구매/장착 요청이 올바른 패킷으로 나간다.</summary>
        public static void SkillBook()
        {
            ZcSkillBookNotify n = new ZcSkillBookNotify { SkillIds = new ushort[] { 3, 9 }, Slots = new byte[] { 2, 0 } };
            ZcSkillBookNotify back = ZcSkillBookNotify.Parse(n.ToBytes());
            T.Check(back.SkillIds.Length == 2 && back.SkillIds[0] == 3 && back.Slots[0] == 2 && back.SkillIds[1] == 9 && back.Slots[1] == 0, "skill book round trip");
            T.Eq(ZcSkillBookNotify.Size, n.ToBytes().Length, "skill book size");
            ZcSkillOpResNotify op = ZcSkillOpResNotify.Parse(new ZcSkillOpResNotify { Op = ZcSkillOpResNotify.OpBuy, Result = SkillOpResult.NotEnough, SkillId = 17 }.ToBytes());
            T.Check(op.Op == 1 && op.Result == SkillOpResult.NotEnough && op.SkillId == 17, "skill op result round trip");

            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                List<uint> mine = s.Data.SkillsOf(1);
                T.Check(mine.Count >= 3 && !s.World.SkillBookKnown, "fixture hero has skills; no book yet");
                T.Eq(mine.Count, s.MySkills.Count, "without a server book the bar shows every hero skill");

                // 서버: 첫째 스킬은 3번 칸, 셋째 스킬은 1번 칸에 장착, 둘째는 보유만 한다. 상점 칸 7, 8 은 Lv25, Lv35 에 열린다.
                ZcSkillBookNotify book = new ZcSkillBookNotify { SkillIds = new ushort[] { (ushort)mine[0], (ushort)mine[1], (ushort)mine[2] }, Slots = new byte[] { 3, 0, 1 }, ShopSlot7Level = 25, ShopSlot8Level = 35 };
                gw.Send(book.ToBytes());
                Pump(s, null, delegate { return s.World.SkillBookKnown; }, 3000);
                List<uint> bar = s.MySkills;
                T.Check(bar.Count == 8 && bar[0] == mine[2] && bar[1] == 0 && bar[2] == mine[0] && bar[6] == 0 && bar[7] == 0, "the bar has eight slots in slot order with holes for empty ones");
                T.Check(s.Owns(mine[1]) && s.SlotOf(mine[1]) == 0 && s.SlotOf(mine[0]) == 3, "owned but unequipped keeps slot 0");
                T.Check(s.SlotLockLevel(7) == 25 && s.SlotLockLevel(8) == 35 && s.SlotLockLevel(1) == 0, "shop slots report their unlock level, open slots report 0");

                // 스킬 창이 읽는 값: 서버가 알려 준 현황이 칸/줄로 옮겨진다.
                ServerSkillBookSource src = new ServerSkillBookSource(delegate { return s; }, delegate { return Now; });
                UiSkillBookInfo info = src.Get();
                T.Check(info.Known && info.Skills.Count == mine.Count && info.HeroName.Length > 0, "skill window source: known, one row per hero skill");
                T.Check(info.Slots[2].SkillId == mine[0] && info.Slots[0].SkillId == mine[2] && info.Slots[1].SkillId == 0, "skill window source: slots follow the server's equip state");
                T.Check(info.Slots[6].LockLevel == 25 && info.Slots[7].LockLevel == 35 && info.Slots[0].LockLevel == 0, "skill window source: shop slot unlock levels");
                UiSkillRow row1 = info.Skills[1];
                T.Check(row1.Id == mine[1] && row1.Owned && row1.Slot == 0 && row1.Name.Length > 0 && row1.Tip.Count > 0, "skill window source: owned but unequipped row");
                T.Check(ReferenceEquals(src.Get().Skills[1], row1), "skill window source: rows are reused between reads");

                // 고정 칸(1~6)의 스킬은 끌어 옮길 수 없다.
                T.Check(!s.SwapSkillSlots(0, 2), "fixed slots cannot be swapped");
                T.Check(s.EquipSkill(mine[1], 7), "equip request sent");
                Frame? eq = gw.Wait(ZcSkillEquipReq.Type, null, 2000);
                T.Check(eq.HasValue, "server got the equip request");
                if (eq.HasValue)
                {
                    PacketReader r = new PacketReader(eq.Value.Data, 4);
                    T.Check(r.U32() == mine[1], "equip skill id"); T.Check(r.U8() == 7, "equip target slot");
                }
                T.Check(s.BuySkill(mine[1]), "buy request sent");
                Frame? by = gw.Wait(ZcSkillBuyReq.Type, null, 2000);
                T.Check(by.HasValue && new PacketReader(by.Value.Data, 4).U32() == mine[1], "server got the buy request");

                // 실패 결과는 로그로 남는다.
                int logs = s.World.Log.Count;
                gw.Send(new ZcSkillOpResNotify { Op = ZcSkillOpResNotify.OpBuy, Result = SkillOpResult.LevelTooLow, SkillId = mine[1] }.ToBytes());
                Pump(s, null, delegate { return s.World.LastSkillOpId == mine[1]; }, 3000);
                T.Check(s.World.Log.Count > logs && s.World.LastSkillResult == SkillOpResult.LevelTooLow, "a failed purchase is logged with its reason");
            }
        }

        public static void EndToEnd()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, true);
                T.Eq(SessionState.InZone, s.State, "in zone");
                T.Eq(2, s.World.Entities.Count, "self + monster");
                T.Eq(55UL, s.ClientSessionId, "client session id");
                T.Eq(150, s.World.Self.Hp, "self hp from spawn");
                T.Eq(3, s.MySkills.Count, "hero 1 has 3 skills");

                // 이동 요청: 현재 위치(20,20) -> 목적지(40,20)
                long t0 = Now;
                T.Check(s.MoveTo(40, 20, t0, false), "move sent");
                T.Check(!s.MoveTo(41, 20, t0 + 10, false), "move throttled");
                Frame? mv = gw.Wait((ushort)ZonePacketType.ZcMoveReq, null, 2000);
                T.Check(mv.HasValue, "server got move");
                if (mv.HasValue)
                {
                    PacketReader r = new PacketReader(mv.Value.Data, 4);
                    T.Near(20, r.F32(), 1e-3, "move posX"); T.Near(20, r.F32(), 1e-3, "move posY");
                    T.Near(40, r.F32(), 1e-3, "move destX"); T.Near(20, r.F32(), 1e-3, "move destY");
                }
                T.Check(s.MoveTo(5000, -50, t0 + 500, false), "out of range dest is clamped, still sent");
                Frame? mv2 = gw.Wait((ushort)ZonePacketType.ZcMoveReq, null, 2000);
                if (mv2.HasValue)
                {
                    PacketReader r = new PacketReader(mv2.Value.Data, 4);
                    r.F32(); r.F32();
                    T.Near(1000, r.F32(), 1e-3, "dest clamped to world max X"); T.Near(0, r.F32(), 1e-3, "dest clamped to world min Y");
                }

                // 공격
                T.Check(s.Attack(0x8000000000000001UL, Now), "attack sent");
                Frame? at = gw.Wait((ushort)ZonePacketType.ZcAttackReq, null, 2000);
                T.Check(at.HasValue && new PacketReader(at.Value.Data, 4).U64() == 0x8000000000000001UL, "server got attack with target");

                // 스킬 + 쿨다운
                long t1 = Now;
                T.Check(s.UseSkill(1, 0x8000000000000001UL, 0, 0, t1), "skill sent");
                Frame? sk = gw.Wait((ushort)ZonePacketType.ZcSkillReq, null, 2000);
                T.Check(sk.HasValue && new PacketReader(sk.Value.Data, 4).U32() == 1u, "server got skill 1");
                gw.Send(Pk.Skill(777, 1, 0x8000000000000001UL, 24, 20, 1));
                Pump(s, null, delegate { return s.SkillCooldownLeftMs(1, Now) > 0; }, 2000);
                T.Check(s.SkillCooldownLeftMs(1, Now) > 3000, "cooldown ~4000ms after own skill notify");
                int skillsBefore = gw.Count((ushort)ZonePacketType.ZcSkillReq);
                T.Check(!s.UseSkill(1, 0x8000000000000001UL, 0, 0, Now + 200), "same skill blocked by local cooldown");
                T.Check(s.UseSkill(2, 0, 24, 20, Now + 300), "other skill allowed");
                Thread.Sleep(50);
                T.Eq(skillsBefore + 1, gw.Count((ushort)ZonePacketType.ZcSkillReq), "only one extra skill packet on the wire");

                // 보낸 스킬 요청의 답이 오기 전에는 다른 스킬도 보내지 않고(자동 추적도 멈춘다), 답이 오면 풀린다
                T.Check(s.SkillPending(Now + 310), "waiting for the server's answer to the skill request");
                T.Check(!s.UseSkill(7, 0, 24, 20, Now + 450), "no second skill while the first is unanswered");
                gw.Send(Pk.Skill(777, 2, 0, 24, 20, 0));
                Pump(s, null, delegate { return !s.SkillPending(Now + 460); }, 2000);
                T.Check(!s.SkillPending(Now + 460), "answer releases the wait");
                T.Check(s.UseSkill(7, 0, 24, 20, Now + 470), "next skill allowed after the answer");

                // 서버 이벤트가 월드에 반영된다 (분할 전송 포함)
                gw.Send(Pk.Damage(0x8000000000000001UL, 777, 20, 130, 150), true);
                Pump(s, null, delegate { return s.World.Self.Hp == 130; }, 2000);
                T.Eq(130, s.World.Self.Hp, "damage applied through the socket");

                // 사망하면 조작 불가
                gw.Send(Pk.Death(777, 0x8000000000000001UL));
                Pump(s, null, delegate { return s.World.Self.Dead; }, 2000);
                T.Check(!s.CanAct, "cannot act while dead");
                T.Check(!s.MoveTo(1, 1, Now + 1000, true), "move refused while dead");
                gw.Send(Pk.Respawn(777, 20, 20, 150, 150, 1000));
                Pump(s, null, delegate { return !s.World.Self.Dead; }, 2000);
                T.Check(s.CanAct, "can act after respawn");

                // 서버가 연결을 끊는다
                gw.CloseClient();
                Pump(s, null, delegate { return s.State == SessionState.Disconnected; }, 3000);
                T.Eq(SessionState.Disconnected, s.State, "disconnect detected");
                s.Dispose();
            }
        }

        public static void Failures()
        {
            // 로그인 실패
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = NewSession(Cfg(gw.Port, 1));
                s.Start(Now);
                Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                gw.Send(Pk.LoginRes(false, GatewayResult.AlreadyLoggedIn, 0));
                Pump(s, null, delegate { return s.State == SessionState.Failed; }, 2000);
                T.Eq(SessionState.Failed, s.State, "login failure");
                T.Check(s.StatusText.Contains("AlreadyLoggedIn"), "reason shown: " + s.StatusText);
                s.Dispose();
            }
            // 입장 실패
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = NewSession(Cfg(gw.Port, 9));
                s.Start(Now);
                Expect(gw, s, (ushort)GatewayPacketType.GwLoginReq, 2000);
                gw.Send(Pk.LoginRes(true, GatewayResult.Ok, 1));
                Expect(gw, s, (ushort)GatewayPacketType.GwEnterZoneReq, 2000);
                gw.Send(Pk.EnterRes(false, GatewayResult.InvalidHero, 1, 0, 0));
                Pump(s, null, delegate { return s.State == SessionState.Failed; }, 2000);
                T.Check(s.State == SessionState.Failed && s.StatusText.Contains("InvalidHero"), "enter failure: " + s.StatusText);
                s.Dispose();
            }
            // 존 소실
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                gw.Send(Pk.ZoneLost(1));
                Pump(s, null, delegate { return s.State == SessionState.Failed; }, 2000);
                T.Eq(SessionState.Failed, s.State, "zone lost -> failed");
                s.Dispose();
            }
            // 서버가 없음
            int dead;
            { TcpListener l = new TcpListener(IPAddress.Loopback, 0); l.Start(); dead = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
            {
                ViewerSession s = NewSession(Cfg(dead, 1));
                s.Start(Now);
                Pump(s, null, delegate { return s.State == SessionState.Failed; }, 4000);
                T.Eq(SessionState.Failed, s.State, "connection refused -> failed");
                T.Check(s.StatusText.Contains("접속 실패"), "message: " + s.StatusText);
                s.Dispose();
            }
            // 프로토콜 위반(잘못된 크기)
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                gw.Send(new byte[] { 2, 0, 0x10, 0x27 });
                Pump(s, null, delegate { return s.State == SessionState.Disconnected; }, 3000);
                T.Eq(SessionState.Disconnected, s.State, "invalid size -> disconnected");
                T.Check(s.StatusText.Contains("protocol"), "protocol error shown: " + s.StatusText);
                s.Dispose();
            }
        }

        // 서버는 이동을 직선으로만 검사하므로, 가는 길을 장애물이 막으면 자동 전투가 그 앞에서 계속 Blocked 가 된다. 경유점으로 돌아가야 한다.
        public static void AutoPilotRoutesAroundObstacles()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                T.Eq(SessionState.InZone, s.State, "in zone");
                s.Data.Blocks.Clear();
                s.Data.Blocks.Add(new BlockRow { IsCircle = false, X = 29f, Y = -5f, W = 2f, H = 45f });        // 영웅 (20,20) 과 몬스터 (40,20) 사이를 가로막는 벽(y -5..40)
                gw.Send(Pk.Stop(0x8000000000000001UL, 40, 20, true));
                Pump(s, null, delegate { float mx, my; s.World.Find(0x8000000000000001UL).PosAt(Now, out mx, out my); return mx > 39f; }, 2000);
                AutoPilot pilot = new AutoPilot(s);
                pilot.SetAuto(true);
                Pump(s, pilot, delegate { return gw.Count((ushort)ZonePacketType.ZcMoveReq) > 0; }, 3000);
                Frame? mv = gw.Wait((ushort)ZonePacketType.ZcMoveReq, null, 1000);
                T.Check(mv.HasValue, "pilot sends a move");
                if (mv.HasValue)
                {
                    PacketReader r = new PacketReader(mv.Value.Data, 4);
                    r.F32(); r.F32(); r.F32();
                    float dy = r.F32();
                    T.Check(dy > 40f, "first waypoint goes around the wall instead of straight into it: y=" + dy);
                }
                s.Dispose();
            }
        }

        // 가까워도 나무가 빽빽한 곳의 몬스터보다, 조금 멀어도 트인 곳의 몬스터를 먼저 고른다.
        public static void AutoPilotPrefersOpenGround()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                T.Eq(SessionState.InZone, s.State, "in zone");
                s.Data.Blocks.Clear();
                for (float x = 21f; x <= 27.5f; x += 1.6f) for (float y = 16f; y <= 24f; y += 1.6f) s.Data.Blocks.Add(new BlockRow { IsCircle = true, X = x, Y = y, R = 0.6f });     // 가까운 졸개(24,20) 둘레가 빽빽한 숲
                const ulong Open = 0x8000000000000050UL;
                gw.Send(Pk.Spawn(Open, EntityType.Monster, 14, 20, 14, 20, 3, false, 100, 100, false, 1));
                Pump(s, null, delegate { return s.World.Find(Open) != null; }, 2000);
                T.Check(s.World.Find(Open) != null && s.World.Find(0x8000000000000001UL) != null, "both monsters are known");
                AutoPilot pilot = new AutoPilot(s);
                pilot.SetAuto(true);
                Pump(s, pilot, delegate { return pilot.TargetId != 0; }, 3000);
                T.Eq(Open, pilot.TargetId, "auto picks the monster on open ground over the closer one inside the grove");
                s.Dispose();
            }
        }

        public static void AutoPilotPrefersNearbyBoss()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                T.Eq(SessionState.InZone, s.State, "in zone");
                const ulong BossId = 0x8000000000000100UL;
                gw.Send(Pk.Spawn(BossId, EntityType.Monster, 30, 20, 30, 20, 3, false, 5581, 5581, false, 101));              // 졸개(24,20)보다 먼 보스
                Pump(s, null, delegate { return s.World.Find(BossId) != null; }, 2000);
                T.Check(s.World.Find(BossId) != null && s.World.Find(BossId).IsBoss, "boss is known as a boss");
                AutoPilot pilot = new AutoPilot(s);
                pilot.SetAuto(true);
                Pump(s, pilot, delegate { return pilot.TargetId == BossId; }, 3000);
                T.Eq(BossId, pilot.TargetId, "auto targets the nearby boss even though a minion is closer");
                s.Dispose();
            }
        }

        public static void AutoPilotChasesAndAttacks()
        {
            using (FakeGateway gw = new FakeGateway())
            {
                ViewerSession s = Enter(gw, 1, false);
                T.Eq(SessionState.InZone, s.State, "in zone");
                AutoPilot pilot = new AutoPilot(s);

                // 1) 멀리 있는 몬스터를 향해 이동 요청 (몬스터 (24,20), 영웅 사거리 2.5 -> 정지 거리 ~2.1)
                //    먼저 몬스터를 멀리 옮긴다.
                gw.Send(Pk.Stop(0x8000000000000001UL, 40, 20, true));
                Pump(s, null, delegate { float mx, my; s.World.Find(0x8000000000000001UL).PosAt(Now, out mx, out my); return mx > 39f; }, 2000);
                pilot.SetAuto(true);
                Pump(s, pilot, delegate { return gw.Count((ushort)ZonePacketType.ZcMoveReq) > 0; }, 3000);
                Frame? mv = gw.Wait((ushort)ZonePacketType.ZcMoveReq, null, 1000);
                T.Check(mv.HasValue, "pilot sends move toward the monster");
                if (mv.HasValue)
                {
                    PacketReader r = new PacketReader(mv.Value.Data, 4);
                    r.F32(); r.F32();
                    float dx = r.F32();
                    T.Check(dx > 36f && dx < 40f, "dest short of the monster: " + dx);
                }

                // 2) 서버가 영웅을 몬스터 근처에 세운다 -> 스킬1, 스킬2(범위), 기본 공격 순서
                gw.Send(Pk.Stop(777, 38, 20, true));
                Frame? s1 = null;
                Pump(s, pilot, delegate { return gw.Count((ushort)ZonePacketType.ZcSkillReq) > 0; }, 3000);
                s1 = gw.Wait((ushort)ZonePacketType.ZcSkillReq, null, 1000);
                T.Check(s1.HasValue && new PacketReader(s1.Value.Data, 4).U32() == 1u, "first skill is skill 1 (single, in range)");
                gw.Send(Pk.Skill(777, 1, 0x8000000000000001UL, 40, 20, 1));
                Pump(s, pilot, delegate { return gw.Count((ushort)ZonePacketType.ZcSkillReq) > 0; }, 3000);
                Frame? s2 = gw.Wait((ushort)ZonePacketType.ZcSkillReq, null, 1000);
                T.Check(s2.HasValue && new PacketReader(s2.Value.Data, 4).U32() == 2u, "next skill is area skill 2");
                if (s2.HasValue)
                {
                    PacketReader r = new PacketReader(s2.Value.Data, 4);
                    r.U32(); r.U64();
                    T.Near(40, r.F32(), 1e-3, "area skill centered on monster x");
                }
                gw.Send(Pk.Skill(777, 2, 0, 40, 20, 1));
                // 자기 중심 버프(스킬 7)는 교전 직전에 한 번 건다: 다른 스킬 요청 다음에 온다
                int before = gw.Count((ushort)ZonePacketType.ZcSkillReq);
                Pump(s, pilot, delegate { return gw.Count((ushort)ZonePacketType.ZcSkillReq) > before || gw.Count((ushort)ZonePacketType.ZcAttackReq) > 0; }, 3000);
                if (gw.Count((ushort)ZonePacketType.ZcSkillReq) > before) gw.Send(Pk.Skill(777, 7, 0, 38, 20, 1));
                Pump(s, pilot, delegate { return gw.Count((ushort)ZonePacketType.ZcAttackReq) > 0; }, 3000);
                T.Check(gw.Count((ushort)ZonePacketType.ZcAttackReq) > 0, "basic attack when skills are cooling down");

                // 3) 몬스터 사망 -> 남은 몬스터가 없으니 스폰 지점(300,300)으로 탐색 이동
                gw.Send(Pk.Death(0x8000000000000001UL, 777));
                Frame? roam = null;
                long end = Now + 4000;
                while (Now < end && !roam.HasValue)
                {
                    s.Update(Now); pilot.Update(Now);
                    roam = gw.Wait((ushort)ZonePacketType.ZcMoveReq, delegate (Frame f)
                    {
                        PacketReader r = new PacketReader(f.Data, 4); r.F32(); r.F32(); return r.F32() > 45f;     // 영웅은 (38,20) 근처, 스폰은 멀리 있다. 장애물을 돌아가는 경유점이라도 그쪽으로 간다
                    }, 20);
                }
                T.Check(roam.HasValue, "pilot roams toward a spawn area after the kill");
                T.Check(pilot.Note.Length > 0, "pilot note: " + pilot.Note);

                // 4) 끄면 더 이상 보내지 않는다
                pilot.SetAuto(false);
                Thread.Sleep(50);
                int moves = gw.Count((ushort)ZonePacketType.ZcMoveReq);
                Pump(s, pilot, delegate { return false; }, 600);
                T.Eq(moves, gw.Count((ushort)ZonePacketType.ZcMoveReq), "no packets while off");
                s.Dispose();
            }
        }
    }
}
