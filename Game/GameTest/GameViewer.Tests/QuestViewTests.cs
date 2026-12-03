using System;
using System.Collections.Generic;
using System.IO;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;
using Pk = GameViewer.Core.Protocol.ServerPackets;
using Srv = Game.ZoneCommon;

namespace GameViewer.Tests
{
    /// <summary>뷰어의 퀘스트: 패킷(서버와 같은 레이아웃), 표 로드, 월드 모델, 목록 계산, 서버 창구(요청/답/알림), 퀘스트 창과 NPC 퀘스트 대화창.</summary>
    public static class QuestViewTests
    {
        static string RealDir()
        {
            for (string d = AppDomain.CurrentDomain.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
            {
                string c = Path.Combine(d, "GameData");
                if (File.Exists(Path.Combine(c, "Quest.json"))) return c;
            }
            return null;
        }

        static GameData Real() { string dir = RealDir(); return dir == null ? null : GameData.Load(dir, 1); }

        static ViewerSession Offline(GameData data, List<byte[]> sent)
        {
            ViewerConfig c = new ViewerConfig(); c.DataDir = Program.Dir("GameData"); c.ZoneId = 1; c.HeroId = 1; c.CharId = 5;
            ViewerSession s = new ViewerSession(c, data ?? GameData.Load(c.DataDir, c.ZoneId));
            s.SendOverride = delegate (byte[] p) { sent.Add(p); return true; };
            s.EnterOffline(100, 100, "test", 1000);
            return s;
        }

        static ushort TypeOf(byte[] p) { return (ushort)(p[2] | (p[3] << 8)); }

        static ZcQuestNotify Notify(ushort[] done, params ushort[][] active)
        {
            ZcQuestNotify n = new ZcQuestNotify();
            foreach (ushort[] a in active)
            {
                QuestEntry e = new QuestEntry { QuestId = a[0] };
                for (int i = 1; i < a.Length; ++i) e.Value[i - 1] = a[i];
                n.Active.Add(e);
            }
            foreach (ushort d in done) n.Done.Add(d);
            return n;
        }

        // ---------------------------------------------------------------- 패킷

        public static void Packets()
        {
            T.Eq((ushort)2085, ZcQuestReq.Type, "req type"); T.Eq((ushort)2086, ZcQuestRes.Type, "res type"); T.Eq((ushort)2087, ZcQuestNotify.Type, "notify type"); T.Eq((ushort)2088, ZcQuestProgress.Type, "progress type");
            T.Eq(Srv.ZcQuestReq.Size, ZcQuestReq.Size, "req size matches the server"); T.Eq(Srv.ZcQuestRes.Size, ZcQuestRes.Size, "res size matches the server");
            T.Eq(Srv.ZcQuestNotify.Size, ZcQuestNotify.Size, "notify size matches the server"); T.Eq(Srv.ZcQuestProgress.Size, ZcQuestProgress.Size, "progress size matches the server");
            T.Eq(584, ZcQuestNotify.Size, "notify is 584 bytes");
            T.Eq(Srv.PlayerState.MaxQuestActive, QuestLimits.MaxActive, "max active matches"); T.Eq(Srv.PlayerState.MaxQuestObjectives, QuestLimits.MaxObjectives, "max objectives matches"); T.Eq(Srv.PlayerState.MaxQuestDone, QuestLimits.MaxDone, "max done matches");

            // 열거형 값은 서버와 같아야 한다(와이어 계약)
            foreach (Srv.QuestOp op in Enum.GetValues(typeof(Srv.QuestOp))) T.Check(Enum.IsDefined(typeof(QuestOp), (byte)op) && ((QuestOp)(byte)op).ToString() == op.ToString(), "QuestOp " + op + " matches");
            foreach (Srv.QuestResult r in Enum.GetValues(typeof(Srv.QuestResult))) T.Check(Enum.IsDefined(typeof(QuestResult), (byte)r) && ((QuestResult)(byte)r).ToString() == r.ToString(), "QuestResult " + r + " matches");
            T.Eq(Enum.GetValues(typeof(Srv.QuestOp)).Length, Enum.GetValues(typeof(QuestOp)).Length, "same number of ops");
            T.Eq(Enum.GetValues(typeof(Srv.QuestResult)).Length, Enum.GetValues(typeof(QuestResult)).Length, "same number of results");

            // 요청: 서버가 읽는다
            byte[] req = ZcQuestReq.ToBytes(QuestOp.Accept, 341, 3);
            T.Eq(16, req.Length, "req length");
            T.Check(Srv.ZcQuestReq.TryRead(req, out Srv.ZcQuestReq sr) && sr.Op == (byte)QuestOp.Accept && sr.QuestId == 341 && sr.Arg == 3, "the server reads our request");

            // 결과: 서버가 쓰고 뷰어가 읽는다
            byte[] buf = new byte[Srv.ZcQuestRes.Size];
            new Srv.ZcQuestRes { Op = (byte)Srv.QuestOp.Completed, Result = (byte)Srv.QuestResult.BagFull, QuestId = 7, Extra = 1 }.Write(buf);
            ZcQuestRes res = ZcQuestRes.Parse(buf);
            T.Check(res.Op == 21 && res.Result == 14 && res.QuestId == 7 && res.Extra == 1, "server res parses");
            ZcQuestRes back = ZcQuestRes.Parse(res.ToBytes());
            T.Check(back.Op == 21 && back.Result == 14 && back.QuestId == 7 && back.Extra == 1, "res round trip");

            // 현황 전체
            Srv.ZcQuestNotify sn = Srv.ZcQuestNotify.Create();
            sn.ActiveCount = 2; sn.ActiveIds[0] = 4; sn.Progress[0][0] = 3; sn.Progress[0][1] = 9; sn.ActiveIds[1] = 102; sn.Progress[1][7] = 65535;
            sn.DoneCount = 3; sn.DoneIds[0] = 1; sn.DoneIds[1] = 2; sn.DoneIds[2] = 3;
            byte[] nb = new byte[Srv.ZcQuestNotify.Size]; sn.Write(nb);
            ZcQuestNotify vn = ZcQuestNotify.Parse(nb);
            T.Check(vn.Active.Count == 2 && vn.Active[0].QuestId == 4 && vn.Active[0].Value[0] == 3 && vn.Active[0].Value[1] == 9 && vn.Active[1].QuestId == 102 && vn.Active[1].Value[7] == 65535, "server notify: active entries");
            T.Check(vn.Done.Count == 3 && vn.Done[0] == 1 && vn.Done[2] == 3, "server notify: done ids");
            ZcQuestNotify rt = ZcQuestNotify.Parse(vn.ToBytes());
            T.Check(rt.Active.Count == 2 && rt.Active[1].Value[7] == 65535 && rt.Done.Count == 3 && rt.Done[1] == 2, "notify round trip");
            byte[] over = (byte[])nb.Clone(); over[4] = (byte)(QuestLimits.MaxActive + 1);
            bool bad = false; try { ZcQuestNotify.Parse(over); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "too many active entries is rejected");
            over = (byte[])nb.Clone(); over[5] = (byte)(QuestLimits.MaxDone + 1);
            bad = false; try { ZcQuestNotify.Parse(over); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "too many done ids is rejected");
            bad = false; try { ZcQuestNotify.Parse(new byte[ZcQuestNotify.Size - 1]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short notify is rejected");

            // 진행 한 줄
            byte[] pb = new byte[Srv.ZcQuestProgress.Size];
            new Srv.ZcQuestProgress { QuestId = 102, ObjectiveNo = 2, Value = 40 }.Write(pb);
            ZcQuestProgress pr = ZcQuestProgress.Parse(pb);
            T.Check(pr.QuestId == 102 && pr.ObjectiveNo == 2 && pr.Value == 40, "server progress parses");
            ZcQuestProgress pr2 = ZcQuestProgress.Parse(pr.ToBytes());
            T.Check(pr2.QuestId == 102 && pr2.ObjectiveNo == 2 && pr2.Value == 40, "progress round trip");

            // 결과 글: 실패는 글이 있고 성공은 비어 있다
            T.Check(QuestText.ResultText(0) == "", "ok has no text");
            foreach (Srv.QuestResult r in Enum.GetValues(typeof(Srv.QuestResult))) if (r != Srv.QuestResult.Ok) T.Check(QuestText.ResultText((byte)r).Length > 0 && !QuestText.ResultText((byte)r).Contains("("), "text for " + r);
            T.Check(QuestText.ResultText(200).Contains("200"), "unknown code still has text");

            // 창 열기 순번은 서버와 같다
            T.Eq(Game.ZoneCore.QuestData.Windows.Length, ServerQuestBackend.Windows.Length, "window list length matches the server");
            for (int i = 0; i < Game.ZoneCore.QuestData.Windows.Length; ++i) T.Eq(Game.ZoneCore.QuestData.Windows[i], ServerQuestBackend.Windows[i], "window " + i + " matches the server");
        }

        // ---------------------------------------------------------------- 표

        public static void Tables()
        {
            GameData d = Real();
            if (d == null) { T.Check(true, "no real GameData next to the tests: skipped"); return; }
            T.Eq(63, d.Quests.Count, "63 quests are loaded");
            int tut = 0, main = 0, side = 0, daily = 0;
            foreach (QuestRow q in d.Quests)
            {
                if (q.Category == QuestRow.Tutorial) ++tut; else if (q.Category == QuestRow.Main) ++main; else if (q.Category == QuestRow.Side) ++side; else if (q.Category == QuestRow.Daily) ++daily;
                T.Check(q.Objectives.Count >= 1 && q.Rewards.Count >= 1, "quest " + q.Id + " has objectives and rewards");
                for (int i = 0; i < q.Objectives.Count; ++i) T.Check(q.Objectives[i].No == i + 1 && q.Objectives[i].Count >= 1 && q.Objectives[i].Text.Length > 0, "quest " + q.Id + " objective " + (i + 1));
            }
            T.Check(tut == 13 && main == 15 && side == 31 && daily == 4, "13 tutorial, 15 main, 31 side, 4 daily");
            QuestRow first = d.FindQuest(1);
            T.Check(first != null && first.Name == "죽림의 첫 인사" && first.AutoStart && first.AutoComplete && first.Skippable && !first.CanAbandon && first.Story.Length == 2, "quest 1: auto start/complete, skippable, two story pages");
            QuestRow daily1 = d.FindQuest(201);
            T.Check(daily1 != null && daily1.IsDaily && !daily1.CanAbandon && daily1.AutoStart, "quest 201 is a daily quest that starts by itself and cannot be abandoned");
            QuestRow side1 = d.FindQuest(341);
            T.Check(side1 != null && side1.CanAbandon && side1.GiverNpcId == 3 && side1.TurnInNpcId == 0 && side1.PrereqId == 3 && side1.MinLevel == 3, "quest 341: side quest of NPC 3 after quest 3");
            QuestRow main1 = d.FindQuest(102);
            T.Check(main1 != null && !main1.CanAbandon && QuestRow.CategoryName(main1.Category) == "본편", "a main quest cannot be abandoned");
            bool equipReward = false, expReward = false, itemReward = false, currencyReward = false;
            foreach (QuestRow q in d.Quests) foreach (QuestRewardRow r in q.Rewards) { equipReward |= r.EquipTier != 0; expReward |= r.HeroExp; itemReward |= r.ItemId != 0; currencyReward |= r.CurrencyId != 0; }
            T.Check(equipReward && expReward && itemReward && currencyReward, "equip, hero exp, item and currency rewards are loaded");
            T.Check(d.FindQuest(99999) == null && new GameData().Quests.Count == 0, "unknown id and an empty table are fine");
        }

        // ---------------------------------------------------------------- 월드 모델

        public static void World()
        {
            List<byte[]> sent = new List<byte[]>();
            ViewerSession s = Offline(null, sent);
            WorldModel w = s.World;
            T.Check(!w.QuestKnown && w.QuestVersion == 0 && w.QuestActive.Count == 0, "unknown until the server tells");
            s.InjectFrame(Pk.F(Notify(new ushort[] { 1, 2 }, new ushort[] { 4, 3, 1 }, new ushort[] { 102, 0 }).ToBytes()), 1100);
            T.Check(w.QuestKnown && w.QuestVersion == 1 && w.QuestActive.Count == 2 && w.QuestActive[0].QuestId == 4 && w.QuestActive[0].Value[0] == 3 && w.QuestActive[0].Value[1] == 1 && w.QuestDone.Contains(1) && w.QuestDone.Contains(2) && !w.QuestDone.Contains(3), "notify fills the model");
            s.InjectFrame(Pk.F(new ZcQuestProgress { QuestId = 102, ObjectiveNo = 1, Value = 5 }.ToBytes()), 1200);
            T.Check(w.QuestActive[1].Value[0] == 5 && w.QuestVersion == 2, "a progress line updates one value and bumps the version");
            s.InjectFrame(Pk.F(new ZcQuestProgress { QuestId = 999, ObjectiveNo = 1, Value = 5 }.ToBytes()), 1210);
            s.InjectFrame(Pk.F(new ZcQuestProgress { QuestId = 102, ObjectiveNo = 0, Value = 5 }.ToBytes()), 1220);
            s.InjectFrame(Pk.F(new ZcQuestProgress { QuestId = 102, ObjectiveNo = 9, Value = 5 }.ToBytes()), 1230);
            T.Check(w.QuestVersion == 2, "progress for an unknown quest or a bad objective number is ignored");
            s.InjectFrame(Pk.F(Notify(new ushort[] { 1, 2, 3 }).ToBytes()), 1300);
            T.Check(w.QuestActive.Count == 0 && w.QuestDone.Count == 3 && w.QuestVersion == 3, "a later notify replaces everything");

            for (int i = 0; i < WorldModel.MaxQuestNotices + 5; ++i) s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Started, QuestId = (uint)(i + 1) }.ToBytes()), 1400);
            T.Eq(WorldModel.MaxQuestNotices, w.QuestNotices.Count, "the notice queue is capped");
            T.Eq(6u, w.QuestNotices.Peek().QuestId, "the oldest notices are dropped first");

            sent.Clear();
            T.Check(s.SendQuest(QuestOp.Accept, 341, 3) && sent.Count == 1 && TypeOf(sent[0]) == 2085 && sent[0][4] == 1, "SendQuest sends the request");
        }

        // ---------------------------------------------------------------- 목록 계산

        public static void Builder()
        {
            GameData d = Real();
            if (d == null) { T.Check(true, "no real GameData: skipped"); return; }
            ItemCatalog cat = ItemCatalog.Demo(); cat.AddConsumables(d);
            UiQuestLog log = new UiQuestLog();
            List<QuestEntry> active = new List<QuestEntry>();
            QuestViewBuilder.Build(log, d, cat, active, new ushort[0], 1, false);
            T.Check(!log.Known && log.Quests.Count == 0 && log.CanSkip, "a fresh character: nothing to take (tutorials start by themselves) and the first steps can be skipped");

            // 첫 걸음을 끝내고 서브 퀘스트가 열리는 때
            ushort[] done = new ushort[] { 1, 2, 3 };
            QuestViewBuilder.Build(log, d, cat, active, done, 3, true);
            UiQuest o341 = log.Find(341);
            T.Check(log.Known && o341 != null && o341.State == UiQuestState.Open && o341.Giver.Length > 0 && o341.Objectives.Count >= 1 && o341.Rewards.Count >= 1, "quest 341 is open at level 3 after quest 3");
            T.Check(log.Find(342) == null && log.Find(321) == null && log.Find(204) == null, "later chain steps, a prereq-less step and a higher level quest are not open");
            T.Check(log.Find(4) == null && log.Find(5) == null, "auto-start quests are never listed as open (the server starts them)");
            T.Check(log.Quests.TrueForAll(q => q.State == UiQuestState.Open) && log.OpenCount == log.Quests.Count && log.ActiveCount == 0 && log.ReadyCount == 0, "only open ones so far");
            QuestViewBuilder.Build(log, d, cat, active, done, 2, true);
            T.Check(log.Find(341) == null, "level 2 is too low for quest 341");

            // 진행 중인 것: 받은 순, 목표를 다 채우면 완료 가능으로 앞에 선다
            QuestRow q341 = d.FindQuest(341), q102 = d.FindQuest(102);
            QuestEntry going = new QuestEntry { QuestId = 102 }; going.Value[0] = 0;
            QuestEntry finished = new QuestEntry { QuestId = 341 };
            for (int i = 0; i < q341.Objectives.Count; ++i) finished.Value[i] = (ushort)q341.Objectives[i].Count;
            active.Add(going); active.Add(finished);
            QuestViewBuilder.Build(log, d, cat, active, done, 10, true);
            T.Check(log.Quests[0].Id == 341 && log.Quests[0].State == UiQuestState.Ready, "a quest with all objectives met comes first as ready");
            T.Check(log.Quests[1].Id == 102 && log.Quests[1].State == UiQuestState.Active, "a quest in progress follows");
            T.Check(log.ReadyCount == 1 && log.ActiveCount == 2, "counts");
            T.Check(log.Find(341).Objectives.TrueForAll(o => o.Done) && log.Find(102).Objectives.Exists(o => !o.Done), "objective values are copied from the server");
            T.Check(log.Find(341) != null && log.Quests.FindAll(q => q.Id == 341).Count == 1, "an active quest is not also listed as open");

            // 서버 값이 목표 수량을 넘어도 수량으로 맞춘다
            QuestEntry over = new QuestEntry { QuestId = 102 }; over.Value[0] = 60000;
            QuestViewBuilder.Build(log, d, cat, new List<QuestEntry> { over }, done, 10, true);
            T.Check(log.Find(102).Objectives[0].Value == log.Find(102).Objectives[0].Count, "a value above the goal is clamped");
            // 표에 없는 퀘스트는 건너뛴다
            QuestViewBuilder.Build(log, d, cat, new List<QuestEntry> { new QuestEntry { QuestId = 9999 } }, done, 10, true);
            T.Check(log.Find(9999) == null, "a quest missing from the table is skipped");

            // 끝낸 일일은 다시 열리지 않는다
            ushort[] doneDaily = new ushort[] { 1, 2, 3, 201 };
            QuestViewBuilder.Build(log, d, cat, new List<QuestEntry>(), doneDaily, 10, true);
            T.Check(log.Find(201) == null, "a daily quest finished today is not open");
            QuestViewBuilder.Build(log, d, cat, new List<QuestEntry>(), done, 10, true);
            T.Check(log.Find(201) == null, "a daily quest that starts by itself is not listed as open (the server starts it on a new day)");

            // 건너뛰기: 건너뛸 수 있는 첫 걸음이 모두 끝나면 사라진다
            List<ushort> all = new List<ushort>();
            foreach (QuestRow q in d.Quests) if (q.Skippable) all.Add((ushort)q.Id);
            QuestViewBuilder.Build(log, d, cat, new List<QuestEntry>(), all, 1, true);
            T.Check(!log.CanSkip, "nothing left to skip");

            // 표가 없으면 비어 있다
            QuestViewBuilder.Build(log, new GameData(), cat, active, done, 10, true);
            T.Check(log.Quests.Count == 0 && !log.CanSkip, "an empty table gives an empty log");

            // 보상 글
            T.Check(QuestViewBuilder.RewardText(new QuestRewardRow { HeroExp = true, Count = 1500 }, cat) == "영웅 경험치 1,500", "hero exp text");
            T.Check(QuestViewBuilder.RewardText(new QuestRewardRow { CurrencyId = 1, Count = 30 }, cat) == "골드 30", "currency text");
            T.Check(QuestViewBuilder.RewardText(new QuestRewardRow { ItemId = 1001, Count = 5 }, cat) == "체력 물약 x5", "item text");
            T.Check(QuestViewBuilder.RewardText(new QuestRewardRow { EquipSlot = 0, EquipTier = 3, Count = 1 }, cat) == "희귀 무기 (장비)", "equip text");
            T.Check(QuestViewBuilder.RewardText(new QuestRewardRow { AccKind = 1, AccTier = 2, Count = 1 }, cat) == "고급 목걸이 (장신구)", "accessory text");
            T.Check(QuestViewBuilder.RewardText(new QuestRewardRow { ItemId = 77777, Count = 2 }, cat) == "아이템 77777 x2", "an unknown item still has text");

            // NPC 가 내줄 일: 완료가 먼저, 그 다음 받기
            log.Quests.Clear();
            log.Quests.Add(new UiQuest { Id = 1, State = UiQuestState.Open, GiverNpcId = 3 });
            log.Quests.Add(new UiQuest { Id = 2, State = UiQuestState.Ready, TurnInNpcId = 3 });
            log.Quests.Add(new UiQuest { Id = 3, State = UiQuestState.Active, TurnInNpcId = 3 });
            log.Quests.Add(new UiQuest { Id = 4, State = UiQuestState.Open, GiverNpcId = 4 });
            List<UiQuest> offers = log.OffersOf(3);
            T.Check(offers.Count == 2 && offers[0].Id == 2 && offers[1].Id == 1, "offers: turn-in first, then new; a quest still in progress is not offered");
            T.Check(log.OffersOf(0).Count == 0 && log.OffersOf(99).Count == 0, "no offers for no NPC");
        }

        // ---------------------------------------------------------------- 서버 창구

        sealed class Results { public readonly List<UiResult> List = new List<UiResult>(); public Action<UiResult> Cb { get { return delegate (UiResult r) { List.Add(r); }; } } }

        public static void Backend()
        {
            GameData d = Real();
            if (d == null) { T.Check(true, "no real GameData: skipped"); return; }
            List<byte[]> sent = new List<byte[]>();
            ViewerSession s = Offline(d, sent);
            s.World.MyLevel = 3;
            UiQuestLog log = new UiQuestLog();
            ServerQuestBackend b = new ServerQuestBackend(log, ItemCatalog.Demo(), delegate { return s; }, delegate { return s.World.MyLevel; });
            List<string> notices = new List<string>(); List<bool> goods = new List<bool>();
            b.Notice = delegate (string t, bool g) { notices.Add(t); goods.Add(g); };

            T.Check(b.Pump() && log.Quests.Count == 0 && !log.Known, "the first pump builds an (empty) log");
            T.Check(!b.Pump(), "nothing changed: no rebuild");
            s.InjectFrame(Pk.F(Notify(new ushort[] { 1, 2, 3 }).ToBytes()), 1100);
            T.Check(b.Pump() && log.Known && log.Find(341) != null, "a notify rebuilds the log");
            s.World.MyLevel = 2;
            T.Check(b.Pump() && log.Find(341) == null, "a level change rebuilds the log");
            s.World.MyLevel = 3; b.Pump();

            // 받기: 요청이 가고, 서버의 답이 오면 끝난다
            sent.Clear();
            Results r = new Results();
            b.Accept(341, 3, r.Cb);
            T.Check(sent.Count == 1 && TypeOf(sent[0]) == 2085 && sent[0][4] == (byte)QuestOp.Accept && BitConverter.ToUInt32(sent[0], 8) == 341 && BitConverter.ToUInt32(sent[0], 12) == 3, "accept sends op, quest id and giver npc");
            Results r2 = new Results();
            b.Abandon(341, r2.Cb);
            T.Check(r2.List.Count == 1 && !r2.List[0].Ok && sent.Count == 1, "a second request while one is pending is refused without sending");
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Talk, Result = (byte)QuestResult.TooFar }.ToBytes()), 1200);
            b.Pump();
            T.Check(r.List.Count == 0, "an answer to another kind of request does not finish ours");
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Accept, Result = (byte)QuestResult.Ok, QuestId = 341 }.ToBytes()), 1210);
            b.Pump();
            T.Check(r.List.Count == 1 && r.List[0].Ok && r.List[0].Message.Contains("받았습니다"), "the answer finishes the request");

            // 실패 글
            Results r3 = new Results();
            b.Accept(341, 3, r3.Cb);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Accept, Result = (byte)QuestResult.TooFar, QuestId = 341 }.ToBytes()), 1300);
            b.Pump();
            T.Check(r3.List.Count == 1 && !r3.List[0].Ok && r3.List[0].Message == QuestText.ResultText((byte)QuestResult.TooFar), "a failure shows the server's reason");

            // 완료의 성공은 글을 비운다(완료 알림이 토스트를 낸다)
            Results r4 = new Results();
            b.Complete(341, 3, r4.Cb);
            T.Check(sent[sent.Count - 1][4] == (byte)QuestOp.Complete && BitConverter.ToUInt32(sent[sent.Count - 1], 12) == 3, "complete sends the turn-in npc");
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Completed, Result = 0, QuestId = 341, Extra = 1 }.ToBytes()), 1400);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Complete, Result = 0, QuestId = 341 }.ToBytes()), 1410);
            b.Pump();
            T.Check(r4.List.Count == 1 && r4.List[0].Ok && r4.List[0].Message == "", "a successful completion has no text of its own");
            T.Check(notices.Count == 1 && notices[0].Contains("퀘스트 완료") && notices[0].Contains(d.FindQuest(341).Name) && notices[0].Contains("우편") && goods[0], "the completion notice names the quest and the mail fallback");

            // 서버가 스스로 알리는 일
            notices.Clear(); goods.Clear();
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Started, QuestId = 4 }.ToBytes()), 1500);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Ready, QuestId = 341 }.ToBytes()), 1510);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Expired, QuestId = 0, Extra = 2 }.ToBytes()), 1520);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Completed, Result = (byte)QuestResult.BagFull, QuestId = 341 }.ToBytes()), 1530);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Skipped, Result = 0, QuestId = 0, Extra = 5 }.ToBytes()), 1540);
            b.Pump();
            T.Eq(5, notices.Count, "five server notices");
            T.Check(notices[0].Contains("새 퀘스트") && notices[0].Contains(d.FindQuest(4).Name), "started names the quest");
            T.Check(notices[1].Contains("목표 달성") && notices[1].Contains("에게 가세요"), "ready tells where to go");
            T.Check(notices[2].Contains("초기화"), "expired");
            T.Check(notices[3].Contains("가득") && !goods[3], "bag full is a bad notice");
            T.Check(notices[4].Contains("5개") && goods[4], "skipped counts");
            // 요청의 답(Op < 20)은 따로 글을 내지 않는다
            notices.Clear();
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Talk, Result = (byte)QuestResult.TooFar }.ToBytes()), 1600);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Accept, Result = (byte)QuestResult.Ok, QuestId = 341 }.ToBytes()), 1610);
            b.Pump();
            T.Eq(0, notices.Count, "answers to requests make no notice");

            // 건너뛰기: 성공은 Skipped 알림으로 온다(요청의 답은 없다). 글은 한 번만
            notices.Clear();
            Results rs = new Results();
            b.Skip(rs.Cb);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Skipped, Result = 0, Extra = 7 }.ToBytes()), 1700);
            b.Pump();
            T.Check(rs.List.Count == 1 && rs.List[0].Ok && rs.List[0].Message.Contains("7개") && notices.Count == 0, "a skip finishes on the Skipped notice, with one message only");
            Results rf = new Results();
            b.Skip(rf.Cb);
            s.InjectFrame(Pk.F(new ZcQuestRes { Op = (byte)QuestOp.Skip, Result = (byte)QuestResult.NothingToSkip }.ToBytes()), 1710);
            b.Pump();
            T.Check(rf.List.Count == 1 && !rf.List[0].Ok && rf.List[0].Message == QuestText.ResultText((byte)QuestResult.NothingToSkip), "a failed skip comes as the request's answer");

            // 대화/창 열기
            sent.Clear();
            b.Talk(3);
            T.Eq(0, sent.Count, "talk is not reported while no quest wants it");
            b.OpenedWindow("mail");
            T.Eq(0, sent.Count, "opening a window is not reported while no quest wants it");
            // 창 열기 목표가 있는 퀘스트를 진행 중으로 만든다
            QuestRow wq = d.Quests.Find(q => q.Objectives.Exists(o => o.Kind == "OpenWindow"));
            T.Check(wq != null, "the table has an open-window quest");
            s.InjectFrame(Pk.F(Notify(new ushort[] { 1, 2, 3 }, new ushort[] { (ushort)wq.Id }).ToBytes()), 1800);
            b.OpenedWindow("inventory"); b.OpenedWindow("npc"); b.OpenedWindow("quest");
            int wsent = 0; foreach (byte[] p in sent) if (p[4] == (byte)QuestOp.Window) ++wsent;
            T.Eq(1, wsent, "an open-window goal in progress: known windows are reported, others are not");
            T.Check(BitConverter.ToUInt32(sent[sent.Count - 1], 12) == 0, "inventory is window 0");

            // 대화 목표가 있는 퀘스트를 진행 중으로 만들면 그 NPC 와의 대화만 알린다
            QuestRow tq = d.Quests.Find(q => q.Objectives.Exists(o => o.Kind == "TalkNpc"));
            T.Check(tq != null, "the table has a talk quest");
            QuestObjectiveRow to = tq.Objectives.Find(o => o.Kind == "TalkNpc");
            s.InjectFrame(Pk.F(Notify(new ushort[] { 1, 2, 3 }, new ushort[] { (ushort)tq.Id }).ToBytes()), 1850);
            sent.Clear();
            b.Talk(to.TargetId);
            T.Check(sent.Count == 1 && sent[0][4] == (byte)QuestOp.Talk && BitConverter.ToUInt32(sent[0], 12) == to.TargetId, "talk to the goal npc sends the npc id");
            b.Talk(0); b.Talk(to.TargetId + 1000);
            T.Eq(1, sent.Count, "talk with no npc, or with an npc no quest wants, is not sent");

            // 연결이 끊기면 기다리던 요청은 실패로 끝난다
            ViewerSession idle = new ViewerSession(new ViewerConfig { DataDir = Program.Dir("GameData"), ZoneId = 1 }, d);          // 접속하지 않은 세션
            ViewerSession cur = s;
            ServerQuestBackend b2 = new ServerQuestBackend(new UiQuestLog(), ItemCatalog.Demo(), delegate { return cur; }, delegate { return 3u; });
            Results rd = new Results();
            b2.Abandon(341, rd.Cb);
            cur = idle;
            b2.Pump();
            T.Check(rd.List.Count == 1 && !rd.List[0].Ok, "a dropped connection fails the pending request");
            Results rn = new Results();
            b2.Accept(1, 1, rn.Cb);
            T.Check(rn.List.Count == 1 && !rn.List[0].Ok && idle.State != SessionState.InZone, "a request while not in a zone fails at once");
            new NoQuestBackend().Accept(1, 1, rn.Cb);
            T.Check(rn.List.Count == 2 && !rn.List[1].Ok && !new NoQuestBackend().Pump(), "the demo backend refuses everything");
        }


        // ---------------------------------------------------------------- 추적창

        static void Press(UiManager m, float x, float y) { m.PointerMove(x, y); Tick(m, 16); m.PointerDown(x, y, 0); Tick(m, 30); m.PointerUp(x, y, 0); Tick(m, 30); }

        public static void Tracker()
        {
            UiManager m = NewManager();
            UiTracker t = m.Tracker;
            List<uint> clicks = new List<uint>(); int collapses = 0;
            t.LineClick = delegate (uint id) { clicks.Add(id); };
            t.CollapsedChanged = delegate { ++collapses; };
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(!t.Active && c.Count("text") == 0, "no lines: nothing is drawn");
            T.Check(!m.PointerDown(1100, 100, 0), "no lines: clicks pass through to the game");

            t.Title = "퀘스트"; t.Count = 2;
            t.Lines.Add(new UiTrackerLine { Text = "첫 퀘스트", Tag = 7, Bold = true });
            t.Lines.Add(new UiTrackerLine { Text = "목표 하나", Tag = 7, Indent = 8 });
            t.Lines.Add(new UiTrackerLine { Text = "설명만", Tag = 0 });
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(t.Active && c.HasText("퀘스트 (2)") && c.HasText("첫 퀘스트") && c.HasText("목표 하나") && c.HasText("▾"), "header with the count and the lines are drawn");
            int shown; bool trunc;
            UiRect r = t.PanelRect(1280, out shown, out trunc);
            T.Check(Math.Abs(r.X - UiTracker.Margin) < 0.01f && r.W == UiTracker.PanelW && r.Y == t.Top && shown == 3 && !trunc, "the panel sits at the left edge by default");
            t.AtLeft = false; UiRect rr = t.PanelRect(1280, out shown, out trunc); t.AtLeft = true;
            T.Check(Math.Abs(rr.Right - (1280 - UiTracker.Margin)) < 0.01f, "the panel can sit at the right edge");

            // 클릭: 머리줄은 접고 펴며, 줄은 꼬리표를 알린다. 게임으로 새지 않는다
            T.Check(m.PointerDown(r.X + 20, r.Y + 5, 0), "a click on the header is consumed");
            m.PointerUp(r.X + 20, r.Y + 5, 0); Tick(m, 16);
            T.Check(t.Collapsed && collapses == 1, "header click collapses");
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("▸") && !c.HasText("첫 퀘스트"), "collapsed: only the header");
            r = t.PanelRect(1280, out shown, out trunc);
            T.Check(r.H == UiTracker.HeaderH && shown == 0, "collapsed height is the header");
            Press(m, r.X + 20, r.Y + 5);
            T.Check(!t.Collapsed && collapses == 2, "header click expands again");

            r = t.PanelRect(1280, out shown, out trunc);
            float y0 = r.Y + UiTracker.HeaderH + 3;
            Press(m, r.X + 30, y0);
            T.Check(clicks.Count == 1 && clicks[0] == 7, "a line click reports its tag");
            Press(m, r.X + 30, y0 + 2 * 17 + 3);
            T.Eq(1, clicks.Count, "a line without a tag reports nothing");
            T.Check(m.PointerDown(r.X + 30, r.Bottom - 2, 0), "the bottom padding also eats the click");
            m.PointerUp(r.X + 30, r.Bottom - 2, 0);
            T.Check(!m.PointerDown(r.X - 30, r.Y + 5, 0), "outside the panel the click goes to the game");
            m.PointerUp(r.X - 30, r.Y + 5, 0);
            // 누른 곳과 뗀 곳이 다르면 눌린 것이 아니다
            m.PointerDown(r.X + 30, y0, 0); m.PointerMove(r.X + 30, y0 + 40); m.PointerUp(r.X + 30, y0 + 40, 0); Tick(m, 16);
            T.Eq(1, clicks.Count, "releasing on another line is not a click");

            // 손 모양 커서
            m.PointerMove(r.X + 30, y0); Tick(m, 16);
            T.Check(m.PointerOnClickable, "a taggable line is clickable");
            m.PointerMove(r.X + 30, y0 + 2 * 17 + 3); Tick(m, 16);
            T.Check(!m.PointerOnClickable, "a plain line is not");
            m.PointerMove(r.X + 30, r.Y + 5); Tick(m, 16);
            T.Check(m.PointerOnClickable, "the header is clickable");
            m.PointerMove(10, 400); Tick(m, 16);
            T.Check(!m.PointerOnClickable && t.HoverLine == -2, "away from the panel nothing is hot");

            // 창과 모달이 위에 있으면 눌리지 않는다
            m.Register("w", () => new UiWindow("w", "창", 300, 200));
            UiWindow win = m.Open("w");
            win.Bounds = new UiRect(r.X - 40, r.Y - 10, 300, 200);
            int before = clicks.Count;
            Press(m, r.X + 30, y0);
            T.Eq(before, clicks.Count, "a window over the panel takes the click");
            m.Close("w");
            UiDialog.Confirm(m, "확인", "모달", "예", () => { });
            Press(m, r.X + 30, y0);
            T.Eq(before, clicks.Count, "a modal dialog blocks the panel");
            m.KeyDown(27); Tick(m, 16);

            // 아래 한계: 넘치는 줄은 그리지 않고 "…" 를 보인다
            t.Lines.Clear();
            for (int i = 0; i < 20; ++i) t.Lines.Add(new UiTrackerLine { Text = "줄 " + i, Tag = 1 });
            t.MaxBottom = 200;
            r = t.PanelRect(1280, out shown, out trunc);
            T.Check(trunc && shown > 0 && shown < 20 && r.Bottom <= 200 + 0.01f, "lines beyond MaxBottom are cut and the panel stays above it");
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("…") && c.HasText("줄 0") && !c.HasText("줄 19"), "a cut panel shows an ellipsis");
            t.MaxBottom = float.MaxValue;
            r = t.PanelRect(1280, out shown, out trunc);
            T.Check(!trunc && shown == 20, "no limit: everything shows");
            t.Visible = false;
            T.Check(!t.Active && !m.PointerDown(r.X + 5, r.Y + 5, 0), "hidden: no drawing and no input");
        }

        public static void TrackerLines()
        {
            UiQuestLog log = new UiQuestLog();
            UiTracker t = new UiTracker();
            QuestTrackerBuilder.Fill(t, log);
            T.Check(t.Lines.Count == 0 && !t.Active, "no quests: no lines");
            log.Quests.Add(MakeQuest(1, "Side", UiQuestState.Open, 3, 3, true));
            QuestTrackerBuilder.Fill(t, log);
            T.Check(t.Lines.Count == 0, "quests not yet taken are not tracked");

            UiQuest ready = MakeQuest(10, "Side", UiQuestState.Ready, 3, 3, true);
            UiQuest going = MakeQuest(11, "Main", UiQuestState.Active);
            log.Quests.Clear(); log.Quests.Add(ready); log.Quests.Add(going);
            QuestTrackerBuilder.Fill(t, log);
            T.Eq(2, t.Count, "the header counts the tracked quests");
            T.Check(t.Lines[0].Text == "✔ 퀘스트10" && t.Lines[0].Tag == 10 && t.Lines[0].Bold && t.Lines[0].Argb == UiTheme.Good, "a ready quest is marked and green");
            T.Check(t.Lines[1].Bar == 1f && t.Lines[1].Tag == 10 && t.Lines[2].Text.StartsWith("→") && t.Lines[2].Text.Contains("노인") && t.Lines[2].Tag == 10, "a ready quest says who to go to");
            int at = t.Lines.FindIndex(l => l.Tag == 11 && l.Bold);
            T.Check(at == 3 && t.Lines[at].Text == "퀘스트11", "the next quest follows");
            T.Check(t.Lines[at + 1].Bar >= 0 && t.Lines[at + 1].Bar < 1f && t.Lines[at + 2].Text == "· 몬스터 처치 (2/5)" && t.Lines[at + 2].Argb == UiTheme.Text, "an open objective shows its progress");
            T.Check(t.Lines[at + 3].Text == "✔ NPC 와 대화" && t.Lines[at + 3].Argb == UiTheme.TextDim, "a finished objective is checked and dim (no count for a single step)");
            T.Check(t.Lines.TrueForAll(l => l.Tag == 10 || l.Tag == 11), "every line carries its quest id");

            // 긴 글은 폭에 맞게 나뉜다
            UiQuest wide = MakeQuest(12, "Daily", UiQuestState.Active);
            wide.Objectives[0].Text = "아주 아주 아주 아주 아주 아주 긴 목표 설명이 한 줄에 다 들어가지 않는 경우";
            log.Quests.Clear(); log.Quests.Add(wide);
            QuestTrackerBuilder.Fill(t, log);
            int objLines = t.Lines.FindAll(l => l.Indent > 0 && l.Text != "✔ NPC 와 대화").Count;
            T.Check(objLines >= 2, "a long objective wraps");
            foreach (UiTrackerLine l in t.Lines) T.Check(UiTextMetrics.Width(l.Text, l.Size) <= UiTracker.PanelW - 2 * UiTracker.Pad - l.Indent + 1f, "a line fits the panel: " + l.Text);

            // 최대 건수
            log.Quests.Clear();
            for (uint i = 1; i <= 8; ++i) log.Quests.Add(MakeQuest(100 + i, "Side", UiQuestState.Active));
            QuestTrackerBuilder.Fill(t, log);
            T.Eq(8, t.Count, "the header counts all active quests");
            T.Eq(QuestTrackerBuilder.MaxQuests, t.Lines.FindAll(l => l.Bold).Count, "only the first few are listed");
        }

        // ---------------------------------------------------------------- 창

        sealed class FakeBackend : IQuestBackend
        {
            public readonly List<string> Calls = new List<string>(); public Action<UiResult> LastDone; public int Refreshes;
            public void Accept(uint q, uint n, Action<UiResult> d) { Calls.Add("accept " + q + " " + n); LastDone = d; }
            public void Complete(uint q, uint n, Action<UiResult> d) { Calls.Add("complete " + q + " " + n); LastDone = d; }
            public void Abandon(uint q, Action<UiResult> d) { Calls.Add("abandon " + q); LastDone = d; }
            public void Skip(Action<UiResult> d) { Calls.Add("skip"); LastDone = d; }
            public void Talk(uint n) { Calls.Add("talk " + n); }
            public void OpenedWindow(string id) { Calls.Add("window " + id); }
            public void Refresh() { ++Refreshes; }
            public bool Pump() { return false; }
        }

        static long _now = 1000;
        static UiManager NewManager() { _now = 1000; UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(_now); return m; }
        static void Tick(UiManager m, long ms) { _now += ms; m.Update(_now); }
        static void Click(UiManager m, UiWidget w)
        {
            float x = w.AbsBounds.CenterX, y = w.AbsBounds.CenterY;
            m.PointerMove(x, y); Tick(m, 16); m.PointerDown(x, y, 0); Tick(m, 30); m.PointerUp(x, y, 0); Tick(m, 30);
        }
        static UiWidget FindText(UiWidget root, string text)
        {
            UiButton b = root as UiButton;
            if (b != null && b.Text == text) return root;
            foreach (UiWidget k in root.Children) { UiWidget r = FindText(k, text); if (r != null) return r; }
            return null;
        }

        static UiQuest MakeQuest(uint id, string cat, UiQuestState st, uint giver = 0, uint turnIn = 0, bool canAbandon = false)
        {
            UiQuest q = new UiQuest { Id = id, Category = cat, Name = "퀘스트" + id, Summary = "요약" + id, State = st, GiverNpcId = giver, TurnInNpcId = turnIn, Giver = "노인", TurnIn = "노인", CanAbandon = canAbandon, MinLevel = 3, Story = new string[] { "첫 이야기", "둘째 이야기" }, Done = new string[] { "고맙네" } };
            q.Objectives.Add(new UiQuestObjective { Text = "몬스터 처치", Count = 5, Value = st == UiQuestState.Ready ? 5u : 2u });
            q.Objectives.Add(new UiQuestObjective { Text = "NPC 와 대화", Count = 1, Value = 1 });
            q.Rewards.Add("골드 30"); q.Rewards.Add("영웅 경험치 100");
            return q;
        }

        sealed class FakeGuide : IQuestGuide
        {
            public QuestSpot Spot; public QuestSpot Went;
            public QuestSpot SpotOf(UiQuest q) { return Spot; }
            public void Go(QuestSpot s) { Went = s; }
        }

        /// <summary>안내: 도움말 키 치환, 한 번만 알림, 안내 지점 고르기, 창의 도움말 줄과 [가기] 단추, 저장.</summary>
        public static void Guide()
        {
            GameData d = Real();
            if (d == null) { T.Check(false, "real quest data found"); return; }

            // 키 치환: 지금 키 설정을 따른다. 모르는 동작은 그대로 둔다
            GameViewer.Core.Logic.KeyBindings keys = new GameViewer.Core.Logic.KeyBindings();
            T.Eq("Q 키는 기본 공격", QuestGuide.ExpandTip("{Key:BasicAttack} 키는 기본 공격", keys), "default key");
            T.Eq("Q 와 Q", QuestGuide.ExpandTip("{Key:BasicAttack} 와 {Key:BasicAttack}", null), "no key settings = default keys, repeated");
            T.Eq("{Key:Nope} 그대로", QuestGuide.ExpandTip("{Key:Nope} 그대로", keys), "unknown action stays");
            T.Eq("열린 {Key:", QuestGuide.ExpandTip("열린 {Key:", keys), "an unclosed token stays");
            T.Eq("", QuestGuide.ExpandTip(null, keys), "null tip");
            GameViewer.Core.Logic.BindAction other; keys.Set(GameViewer.Core.Logic.BindAction.BasicAttack, (int)'X', out other);
            T.Eq("X", QuestGuide.ExpandTip("{Key:BasicAttack}", keys), "rebinding changes the text");
            bool allKnown = true, noneLeft = true;
            foreach (QuestRow q in d.Quests) foreach (QuestObjectiveRow o in q.Objectives)
                { if (QuestGuide.ExpandTip(o.Tip, keys).Contains("{Key:")) { noneLeft = false; Console.WriteLine("  unknown key in tip of quest " + q.Id + ": " + o.Tip); } if (o.Tip.Length == 0) allKnown = false; }
            T.Check(noneLeft, "every {Key:동작} in the real table names a real action");
            T.Check(allKnown, "every real objective has a tip");

            // 한 번만 알림
            UiQuestLog log = new UiQuestLog();
            QuestViewBuilder.Build(log, d, ItemCatalog.Demo(), new List<QuestEntry> { new QuestEntry { QuestId = 4 } }, new List<ushort>(), 3, true);
            QuestTipQueue tips = new QuestTipQueue(new HashSet<uint>());
            string t1 = tips.Next(log, 1000, new GameViewer.Core.Logic.KeyBindings());
            T.Check(t1 != null && t1.Contains("Q 키는 기본 공격") && tips.Dirty && tips.Seen.Contains(QuestTipQueue.KeyOf(4, 0)), "the first tip of a quest in progress is told, with keys, and remembered");
            T.Check(tips.Next(log, 1000 + 10, new GameViewer.Core.Logic.KeyBindings()) == null, "the same tip is not told again");
            T.Check(tips.Next(log, 1000 + QuestTipQueue.GapMs + 1, new GameViewer.Core.Logic.KeyBindings()) == null, "nothing new while the same objectives are in progress");
            QuestTipQueue again = new QuestTipQueue(new HashSet<uint>(tips.Seen));
            T.Check(again.Next(log, 5000, null) == null && !again.Dirty, "remembered tips (restored from settings) stay quiet");
            // 완료할 수 있는 퀘스트와 받을 수 있는 퀘스트, 알 수 없는 현황에서는 알리지 않는다
            UiQuestLog unknown = new UiQuestLog(); unknown.Quests.Add(MakeQuest(70, "Side", UiQuestState.Active)); unknown.Quests[0].Objectives[0].Tip = "도움말";
            T.Check(new QuestTipQueue(null).Next(unknown, 1, null) == null, "no tips before the server told the state");
            unknown.Known = true;
            UiQuest ready = unknown.Quests[0]; ready.State = UiQuestState.Ready;
            T.Check(new QuestTipQueue(null).Next(unknown, 1, null) == null, "no tips for a finished quest");
            ready.State = UiQuestState.Open;
            T.Check(new QuestTipQueue(null).Next(unknown, 1, null) == null, "no tips for a quest that is only open");
            ready.State = UiQuestState.Active;
            QuestTipQueue q2 = new QuestTipQueue(null);
            T.Eq("도움말", q2.Next(unknown, 1, null), "a tip of the unfinished objective is told");
            unknown.Quests[0].Objectives[0].Value = unknown.Quests[0].Objectives[0].Count;
            T.Check(new QuestTipQueue(null).Next(unknown, 1, null) == null, "a finished objective is not worth a tip");

            // 설정 저장
            GameViewer.Core.Logic.ViewSettings vs = new GameViewer.Core.Logic.ViewSettings();
            vs.QuestTipsSeen.Add(QuestTipQueue.KeyOf(4, 0)); vs.QuestTipsSeen.Add(QuestTipQueue.KeyOf(101, 2));
            GameViewer.Core.Logic.ViewSettings back = new GameViewer.Core.Logic.ViewSettings();
            T.Check(back.FromJson(vs.ToJson()) && back.QuestTipsSeen.SetEquals(vs.QuestTipsSeen), "told tips survive a save and load");
            T.Check(new GameViewer.Core.Logic.ViewSettings().FromJson("{\"QuestTipsSeen\": \"x\"}") , "a damaged list is ignored");

            // 안내 지점
            QuestRow kill = d.FindQuest(4); QuestObjectiveRow ko = kill.Objectives[0];
            UiQuestLog gl = new UiQuestLog();
            QuestViewBuilder.Build(gl, d, ItemCatalog.Demo(), new List<QuestEntry> { new QuestEntry { QuestId = 4 } }, new List<ushort>(), 3, true);
            UiQuest aq = gl.Find(4);
            QuestSpot sp = QuestGuide.SpotOf(aq, ko.ZoneId, d);
            T.Check(sp != null && sp.X == ko.X && sp.Y == ko.Y && sp.NpcId == 0 && sp.Label == "목표 위치로 가기", "an active quest points to its first unfinished objective with a place");
            T.Check(QuestGuide.SpotOf(aq, ko.ZoneId + 1, d) == null, "a place in another zone is not guided to");
            aq.Objectives[0].Value = aq.Objectives[0].Count;
            T.Check(QuestGuide.SpotOf(aq, ko.ZoneId, d) == null, "a finished objective is not pointed to");
            aq.Objectives[0].Value = 0;
            QuestRow turn = new QuestRow { Id = 102, Name = "turn-in test", TurnInNpcId = 1 };          // 표의 퀘스트는 모두 목표를 채우면 바로 완료되므로, 완료 NPC 가 있는 퀘스트는 직접 만든다
            T.Check(d.FindNpc(turn.TurnInNpcId) != null, "the table has the npc used as a turn-in npc");
            UiQuest rq = new UiQuest { Id = turn.Id, Name = turn.Name, State = UiQuestState.Ready, TurnInNpcId = turn.TurnInNpcId };
            QuestSpot rs = QuestGuide.SpotOf(rq, 1, d); NpcRow tn = d.FindNpc(turn.TurnInNpcId);
            T.Check(rs != null && rs.NpcId == tn.Id && rs.X == tn.X && rs.Y == tn.Y && rs.Label == "완료하러 가기: " + tn.Name, "a finished quest points to its turn-in npc");
            UiQuest oq = new UiQuest { Id = 9999, State = UiQuestState.Open, GiverNpcId = tn.Id };
            QuestSpot os = QuestGuide.SpotOf(oq, 1, d);
            T.Check(os != null && os.NpcId == tn.Id && os.Label == "받으러 가기: " + tn.Name, "an open quest points to its giver");
            T.Check(QuestGuide.SpotOf(new UiQuest { State = UiQuestState.Ready, TurnInNpcId = 987654 }, 1, d) == null && QuestGuide.SpotOf(null, 1, d) == null, "an npc outside this zone has no spot");
            gl.Quests.Add(rq); gl.Quests.Add(oq);
            List<QuestSpot> all = QuestGuide.All(gl, 1, d);
            T.Check(all.Exists(x => x.QuestId == 4) && all.Exists(x => x.QuestId == turn.Id) && !all.Exists(x => x.QuestId == 9999), "the map shows quests in progress and finished ones, not open ones");

            // 월드맵 위의 표시 찾기
            GameViewer.Core.Logic.MapProjection mp = new GameViewer.Core.Logic.MapProjection { PanelX = 0, PanelY = 0, PanelW = 400, PanelH = 400, WorldMinX = 0, WorldMinY = 0, WorldMaxX = 400, WorldMaxY = 400, Zoom = 1, CenterX = 200, CenterY = 200 };
            List<QuestSpot> two = new List<QuestSpot> { new QuestSpot { QuestId = 1, X = 100, Y = 100 }, new QuestSpot { QuestId = 2, X = 300, Y = 300 } };
            T.Check(QuestGuide.AtMapPoint(two, mp, 104, 98).QuestId == 1 && QuestGuide.AtMapPoint(two, mp, 296, 301).QuestId == 2 && QuestGuide.AtMapPoint(two, mp, 200, 200) == null && QuestGuide.AtMapPoint(null, mp, 1, 1) == null, "a mark is found within a few pixels");

            // 도움말 카드: 길어도 여러 줄로 보이고 때가 되면 사라진다. 새 도움말이 이전 것을 대신한다
            UiManager hm = NewManager();
            string longTip = "땅을 마우스로 누르면 그 지점까지 걸어갑니다. 오른쪽 버튼을 누른 채 움직이면 마우스를 따라 계속 이동하고, 오른쪽 아래 미니맵을 눌러도 이동합니다.";
            hm.Hint(longTip);
            T.Check(hm.HintShown && hm.HintText == longTip, "a hint is shown");
            RecordingCanvas hc = new RecordingCanvas(); hm.Draw(hc);
            T.Check(hc.HasText("도움말") && hc.HasText("땅을 마우스로") && hc.HasText("미니맵을 눌러도"), "a long hint is wrapped onto several lines (nothing is cut)");
            hm.Hint("두 번째"); T.Eq("두 번째", hm.HintText, "a new hint replaces the old one");
            Tick(hm, (int)(UiManager.HintBaseMs + UiManager.HintPerCharMs * 3 + 200));
            T.Check(!hm.HintShown, "the hint goes away after a while");
            hm.Hint(""); T.Check(!hm.HintShown, "an empty hint clears it");

            // 창: 도움말 줄과 [가기]
            UiManager m = NewManager();
            UiQuestLog wl = new UiQuestLog { Known = true };
            UiQuest wq = MakeQuest(11, "Main", UiQuestState.Active);
            wq.Objectives[0].Tip = "{Key:BasicAttack} 키로 공격하세요"; wq.Objectives[1].Tip = "이미 끝낸 목표의 도움말";
            wl.Quests.Add(wq);
            FakeGuide fg = new FakeGuide();
            m.Register(QuestWindow.WindowId, () => new QuestWindow(wl, new FakeBackend(), fg));
            QuestWindow w = (QuestWindow)m.Open(QuestWindow.WindowId);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("Q 키로 공격하세요") && !c.HasText("이미 끝낸 목표의 도움말"), "the tip of an unfinished objective is shown under it (keys expanded); a finished objective has none");
            T.Check(!w.GoButton.Visible, "no spot, no go button");
            m.Close(QuestWindow.WindowId);
            fg.Spot = new QuestSpot { QuestId = 11, State = UiQuestState.Active, X = 5, Y = 6 };
            w = (QuestWindow)m.Open(QuestWindow.WindowId);
            T.Check(w.GoButton.Visible && w.GoButton.Text == "목표 위치로 가기", "a spot shows the go button with its label");
            UiRect gr = w.GoButton.AbsBounds;
            Press(m, gr.X + 20, gr.Y + 8);
            T.Check(fg.Went != null && fg.Went.X == 5 && !m.IsOpen(QuestWindow.WindowId), "go starts walking and closes the window");
        }

        /// <summary>환경변수 UI_DUMP_DIR 가 있으면 퀘스트 화면(실제 표로 만든 목록)을 JSON 으로 저장한다(ui_render.py 가 PNG 로 그려 눈으로 확인한다).</summary>
        public static void Dump()
        {
            string dir = Environment.GetEnvironmentVariable("UI_DUMP_DIR");
            GameData d = Real();
            if (string.IsNullOrEmpty(dir) || d == null) return;
            System.IO.Directory.CreateDirectory(dir);
            UiQuestLog log = new UiQuestLog { Keys = new GameViewer.Core.Logic.KeyBindings() };
            List<QuestEntry> active = new List<QuestEntry>();
            QuestEntry kill = new QuestEntry { QuestId = 4 }; kill.Value[0] = 2; active.Add(kill);
            QuestEntry fin = new QuestEntry { QuestId = 3 }; fin.Value[0] = 1; active.Add(fin);
            QuestEntry multi = new QuestEntry { QuestId = 102 }; multi.Value[0] = 7; active.Add(multi);
            List<ushort> done = new List<ushort> { 1, 2 };
            QuestViewBuilder.Build(log, d, ItemCatalog.Demo(), active, done, 12, true);
            log.CanSkip = true;
            FakeBackend be = new FakeBackend();
            FakeGuide fg = new FakeGuide { Spot = new QuestSpot { State = UiQuestState.Active, X = 235, Y = 235 } };

            UiManager m = NewManager();
            m.Register(QuestWindow.WindowId, () => new QuestWindow(log, be, fg));
            QuestWindow w = (QuestWindow)m.Open(QuestWindow.WindowId); Tick(m, 600);
            for (int i = 0; i < log.Quests.Count && i < 3; ++i)
            {
                w.List.SelectRow(i); Tick(m, 50);
                RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
                c.Dump(System.IO.Path.Combine(dir, "quest_window_" + i + ".json"), m.Width, m.Height);
            }
            int open = log.Quests.FindIndex(q => q.State == UiQuestState.Open);
            if (open >= 0) { w.List.SelectRow(open); Tick(m, 50); RecordingCanvas c = new RecordingCanvas(); m.Draw(c); c.Dump(System.IO.Path.Combine(dir, "quest_window_open.json"), m.Width, m.Height); }
            m.Close(QuestWindow.WindowId);

            UiManager m2 = NewManager();
            UiNpcTalk talk = new UiNpcTalk { Npc = d.Npcs.Count > 0 ? d.Npcs[0] : new NpcRow { Id = 3, Name = "도 상인" } };
            m2.Register(QuestNpcWindow.WindowId, () => new QuestNpcWindow(log, be, talk, delegate { }));
            uint npcId = log.Quests.Find(q => q.State == UiQuestState.Open).GiverNpcId;
            talk.Npc = d.FindNpc(npcId) ?? talk.Npc;
            if (!QuestNpcWindow.HasOffers(log, talk.Npc.Id)) { UiQuest o = log.Quests.Find(q => q.State == UiQuestState.Open); o.GiverNpcId = talk.Npc.Id; }
            m2.Open(QuestNpcWindow.WindowId); Tick(m2, 600);
            RecordingCanvas nc = new RecordingCanvas(); m2.Draw(nc); nc.Dump(System.IO.Path.Combine(dir, "quest_npc.json"), m2.Width, m2.Height);

            UiManager m3 = NewManager();
            QuestTrackerBuilder.Fill(m3.Tracker, log);
            m3.Hint("몬스터를 마우스로 누르면 다가가 공격합니다. Q 키는 기본 공격입니다. 체력이 줄면 물약을 마시는 것을 잊지 마세요.");
            Tick(m3, 600);
            RecordingCanvas tc = new RecordingCanvas(); m3.Draw(tc); tc.Dump(System.IO.Path.Combine(dir, "quest_tracker.json"), m3.Width, m3.Height);
        }

        public static void QuestScreen()
        {
            UiManager m = NewManager();
            UiQuestLog log = new UiQuestLog();
            FakeBackend be = new FakeBackend();
            m.Register(QuestWindow.WindowId, () => new QuestWindow(log, be));
            QuestWindow empty = (QuestWindow)m.Open(QuestWindow.WindowId);
            T.Eq(1, be.Refreshes, "opening the window asks the server for the current state");
            RecordingCanvas c0 = new RecordingCanvas(); m.Draw(c0);
            T.Check(c0.HasText("받아 오는 중"), "before the server tells, the window says it is waiting");
            T.Check(!empty.AbandonButton.Enabled && !empty.SkipButton.Visible, "nothing to abandon or skip");
            log.Known = true; log.Notify();
            c0 = new RecordingCanvas(); m.Draw(c0);
            T.Check(c0.HasText("받을 수 있는 퀘스트가 없습니다"), "known but empty");
            m.Close(QuestWindow.WindowId);

            log.Quests.Add(MakeQuest(10, "Side", UiQuestState.Ready, 1, 1, true));
            log.Quests.Add(MakeQuest(11, "Main", UiQuestState.Active, 0, 0, false));
            log.Quests.Add(MakeQuest(12, "Daily", UiQuestState.Active, 1, 1, true));
            log.Quests.Add(MakeQuest(13, "Side", UiQuestState.Open, 1, 1, true));
            log.CanSkip = true;
            QuestWindow w = (QuestWindow)m.Open(QuestWindow.WindowId);
            T.Check(w.List.Selected == 0 && w.SelectedId == 10, "the first quest is selected on open");
            T.Check(w.SkipButton.Visible, "the skip button shows while first steps remain");
            T.Check(w.AbandonButton.Enabled, "a side quest in progress can be abandoned");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("퀘스트10") && c.HasText("퀘스트11") && c.HasText("퀘스트13"), "all rows are listed");
            T.Check(c.HasText("완료 가능") && c.HasText("진행 1/2") && c.HasText("받을 수 있음"), "row states are shown");
            T.Check(c.HasText("몬스터 처치") && c.HasText("5 / 5") && c.HasText("골드 30") && c.HasText("영웅 경험치 100") && c.HasText("첫 이야기"), "the detail shows objectives, progress, rewards and the story");
            T.Check(c.HasText("진행 중 3 · 완료 가능 1 · 받을 수 있음 1"), "the footer counts (ready ones are in progress too)");

            // 선택을 바꾸면 상세와 포기 단추가 바뀐다
            w.List.SelectRow(1);
            T.Check(w.SelectedId == 11 && !w.AbandonButton.Enabled, "a main quest cannot be abandoned");
            w.List.SelectRow(2); T.Check(w.AbandonButton.Enabled, "a daily quest can be abandoned");
            w.List.SelectRow(3); T.Check(!w.AbandonButton.Enabled, "a quest not yet taken cannot be abandoned");
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("받는 곳: 노인") && c.HasText("Lv 3 이상"), "an open quest shows where to get it and the level");

            // 포기: 확인 대화상자를 거친다
            w.List.SelectRow(2);
            Click(m, w.AbandonButton);
            T.Check(m.IsOpen("dialog") && be.Calls.Count == 0, "abandon asks first");
            m.KeyDown(27); Tick(m, 16);
            T.Check(!m.IsOpen("dialog") && be.Calls.Count == 0, "cancelling sends nothing");
            Click(m, w.AbandonButton);
            Click(m, FindText(m.Find("dialog"), "포기"));
            T.Check(be.Calls.Count == 1 && be.Calls[0] == "abandon 12", "confirming abandons the selected quest");
            be.LastDone(UiResult.Fail("실패 사유")); Tick(m, 16);
            T.Check(m.ToastCount == 1, "a failure is toasted");

            // 건너뛰기
            Click(m, w.SkipButton);
            Click(m, FindText(m.Find("dialog"), "건너뛰기"));
            T.Check(be.Calls.Count == 2 && be.Calls[1] == "skip", "skip is confirmed then sent");

            // 목록이 바뀌어도 같은 퀘스트를 계속 고른다
            w.List.SelectRow(1);
            log.Quests.Insert(0, MakeQuest(9, "Side", UiQuestState.Ready, 1, 1, true)); log.Notify();
            T.Check(w.SelectedId == 11 && w.List.Selected == 2, "the same quest stays selected when the list changes");
            log.Quests.RemoveAll(q => q.Id == 11); log.Notify();
            T.Check(w.List.Selected >= 0 && w.SelectedId != 11, "when it disappears another one is selected");
            log.CanSkip = false; log.Notify(); T.Check(!w.SkipButton.Visible, "the skip button goes when nothing can be skipped");
            log.Quests.Clear(); log.Notify();
            T.Check(w.List.Selected == -1 && !w.AbandonButton.Enabled, "an empty list selects nothing");
            m.Close(QuestWindow.WindowId);
        }

        public static void NpcScreen()
        {
            UiManager m = NewManager();
            UiQuestLog log = new UiQuestLog();
            FakeBackend be = new FakeBackend();
            UiNpcTalk talk = new UiNpcTalk { Npc = new NpcRow { Id = 3, Name = "도 상인", Kind = "Shop" } };
            int other = 0;
            bool withOther = true;
            m.Register(QuestNpcWindow.WindowId, () => new QuestNpcWindow(log, be, talk, withOther ? (Action)delegate { ++other; } : null));
            log.Quests.Add(MakeQuest(1, "Side", UiQuestState.Open, 3, 3, true));
            log.Quests.Add(MakeQuest(2, "Side", UiQuestState.Ready, 3, 3, true));
            log.Quests.Add(MakeQuest(3, "Side", UiQuestState.Open, 4, 4, true));
            T.Check(QuestNpcWindow.HasOffers(log, 3) && !QuestNpcWindow.HasOffers(log, 9) && QuestNpcWindow.HasOffers(log, 4), "offers are looked up per npc");

            talk.FocusQuest = 1;
            QuestNpcWindow wf = (QuestNpcWindow)m.Open(QuestNpcWindow.WindowId);
            T.Check(wf.Current.Id == 1 && talk.FocusQuest == 0, "a focused quest is shown first and the focus is used up");
            m.Close(QuestNpcWindow.WindowId);

            QuestNpcWindow w = (QuestNpcWindow)m.Open(QuestNpcWindow.WindowId);
            T.Eq(2, w.OfferCount, "two offers for this npc");
            T.Check(w.Current.Id == 2 && w.ActButton.Text == "완료", "the turn-in comes first and the button says complete");
            T.Check(w.NextButton.Visible && w.OtherButton.Visible, "next and the npc's own talk are offered");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("[완료] 퀘스트2") && c.HasText("고맙네") && c.HasText("골드 30") && !c.HasText("첫 이야기"), "a turn-in shows the closing words and rewards, not the story");
            T.Check(c.HasText("1 / 2"), "the position among offers");

            // 다음 퀘스트
            Click(m, w.NextButton);
            T.Check(w.Current.Id == 1 && w.ActButton.Text == "수락", "next shows the new quest");
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("첫 이야기") && c.HasText("둘째 이야기") && c.HasText("몬스터 처치 (5)") && c.HasText("골드 30"), "an offer shows the story, the objectives and rewards");
            Click(m, w.NextButton);
            T.Check(w.Current.Id == 2, "next wraps around");

            // 완료 요청: 대기 중에는 다시 누를 수 없고, 성공하면 그 퀘스트는 가려진다
            Click(m, w.ActButton);
            T.Check(be.Calls.Count == 1 && be.Calls[0] == "complete 2 3", "complete sends the quest and this npc");
            T.Check(!w.ActButton.Enabled, "the button is off while waiting");
            Click(m, w.ActButton);
            T.Eq(1, be.Calls.Count, "no second request while waiting");
            be.LastDone(UiResult.Success("")); Tick(m, 16);
            T.Check(w.OfferCount == 1 && w.Current.Id == 1 && w.ActButton.Enabled, "after success the finished quest is hidden at once and the next offer shows");
            T.Check(m.IsOpen(QuestNpcWindow.WindowId), "still open: another offer remains");

            // 수락 실패: 같은 퀘스트가 남고 토스트가 뜬다
            Click(m, w.ActButton);
            T.Check(be.Calls[1] == "accept 1 3", "accept sends the quest and the giver npc");
            be.LastDone(UiResult.Fail("레벨이 부족합니다")); Tick(m, 16);
            T.Check(w.Current.Id == 1 && w.ActButton.Enabled && m.ToastCount == 1, "a failed accept keeps the offer and toasts the reason");

            // 수락 성공 + 서버 현황이 와서 퀘스트가 진행 중으로 바뀌면 더 내줄 것이 없어 창이 닫힌다
            Click(m, w.ActButton);
            be.LastDone(UiResult.Success("퀘스트를 받았습니다")); Tick(m, 16);
            T.Check(!m.IsOpen(QuestNpcWindow.WindowId), "when nothing is left to offer the window closes");

            // 로그가 바뀌면 열린 창이 따라간다
            log.Quests.Clear();
            log.Quests.Add(MakeQuest(5, "Side", UiQuestState.Open, 3, 3, true));
            w = (QuestNpcWindow)m.Open(QuestNpcWindow.WindowId);
            T.Check(w.OfferCount == 1 && !w.NextButton.Visible, "one offer: no next button");
            log.Quests.Add(MakeQuest(6, "Side", UiQuestState.Ready, 3, 3, true)); log.Notify();
            T.Check(w.OfferCount == 2 && w.Current.Id == 5 && w.NextButton.Visible, "a new offer appears while the window is open; the one being read stays");
            log.Quests.Clear(); log.Notify();
            T.Check(!m.IsOpen(QuestNpcWindow.WindowId), "the window closes when the offers vanish");

            // [다른 이야기]
            log.Quests.Add(MakeQuest(7, "Side", UiQuestState.Open, 3, 3, true));
            w = (QuestNpcWindow)m.Open(QuestNpcWindow.WindowId);
            Click(m, w.OtherButton);
            T.Check(other == 1 && !m.IsOpen(QuestNpcWindow.WindowId), "the other-talk button closes this window and opens the npc's own dialog");
            withOther = false;
            w = (QuestNpcWindow)m.Open(QuestNpcWindow.WindowId);
            T.Check(!w.OtherButton.Visible, "an npc with nothing else to say has no other-talk button");
            m.KeyDown(13); Tick(m, 16);
            T.Check(be.Calls[be.Calls.Count - 1] == "accept 7 3", "Enter takes the offer");
            Click(m, w.LaterButton);
            T.Check(!m.IsOpen(QuestNpcWindow.WindowId), "later closes the window");
        }
    }
}
