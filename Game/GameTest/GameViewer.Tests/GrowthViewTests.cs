using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using Core.Ui;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    /// <summary>성장 이벤트: 패킷 왕복, 월드 반영, 데이터 표, 모델 규칙, 창(탭/줄 받기/모두 받기/기간 종료).</summary>
    public static class GrowthViewTests
    {
        const ulong Self = 100;
        static long _now = 1000;

        static UiManager NewManager() { _now = 1000; UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(_now); return m; }
        static void Tick(UiManager m, long ms) { _now += ms; m.Update(_now); }
        static void ClickAt(UiManager m, float x, float y)
        {
            m.PointerMove(x, y); Tick(m, 16); m.PointerDown(x, y, 0); Tick(m, 30); m.PointerUp(x, y, 0); Tick(m, 30);
        }
        static void Click(UiManager m, UiWidget w) { ClickAt(m, w.AbsBounds.CenterX, w.AbsBounds.CenterY); }
        static void ClickRow(UiManager m, UiScrollList l, int row) { ClickAt(m, l.AbsBounds.X + 60, l.AbsBounds.Y + (row + 0.5f) * l.RowHeight - l.Scroll); }

        public static void Packets()
        {
            byte[] sr = ZcGrowthStateReq.ToBytes();
            T.Check(sr.Length == 4 && (sr[2] | (sr[3] << 8)) == 2099, "growth state request: header only, type 2099");
            byte[] rq = ZcGrowthReq.ToBytes(2, 5);
            T.Check(rq.Length == 16 && (rq[2] | (rq[3] << 8)) == 2101 && rq[8] == 2 && rq[12] == 5, "growth request: 16 bytes, eventId@8, no@12, type 2101");
            byte[] rs = new ZcGrowthRes { Result = (byte)GrowthResult.MailFull, Mailed = 1, EventId = 2, Granted = 3 }.ToBytes();
            ZcGrowthRes r = ZcGrowthRes.Parse(rs);
            T.Check(rs.Length == 16 && (rs[2] | (rs[3] << 8)) == 2102 && r.Result == 8 && r.Mailed == 1 && r.EventId == 2 && r.Granted == 3, "growth result round trip (16 bytes, type 2102)");
            ZcGrowthNotify n = new ZcGrowthNotify { Today = 20000 };
            n.Entries.Add(new GrowthEntry { EventId = 1, StartDay = 19990, DaysDone = 4, LastDay = 20000, Mask = 0b101 });
            n.Entries.Add(new GrowthEntry { EventId = 2, StartDay = 19000, DaysDone = 9, LastDay = 19999, Mask = 0x80000001 });
            byte[] nb = n.ToBytes();
            ZcGrowthNotify g = ZcGrowthNotify.Parse(nb);
            T.Check(nb.Length == 132 && (nb[2] | (nb[3] << 8)) == 2100 && nb[4] == 2 && g.Today == 20000 && g.Entries.Count == 2 && g.Entries[0].StartDay == 19990 && g.Entries[0].Mask == 5 && g.Entries[1].Mask == 0x80000001u && g.Entries[1].DaysDone == 9, "growth state round trip (132 bytes, type 2100)");
            byte[] bad = (byte[])nb.Clone(); bad[4] = 9;
            bool threw = false; try { ZcGrowthNotify.Parse(bad); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "a growth state with too many entries is rejected");
            T.Check(ZcGrowthRes.Text(new ZcGrowthRes { Result = 0, Granted = 1 }) == "보상을 받았습니다" && ZcGrowthRes.Text(new ZcGrowthRes { Result = 4 }).Contains("이미") && ZcGrowthRes.Text(new ZcGrowthRes { Result = 6 }).Contains("끝난"), "growth result texts");
        }

        public static void WorldApplies()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = new WorldModel(d, Self); w.InitSelf(10, 10, 1, 0);
            T.Check(!w.GrowthKnown && w.Growth.Count == 0, "nothing known before the server tells");
            ZcGrowthNotify n = new ZcGrowthNotify { Today = 20000 };
            n.Entries.Add(new GrowthEntry { EventId = 1, StartDay = 19998, DaysDone = 3, LastDay = 20000, Mask = 1 });
            w.Apply(ServerPackets.F(n.ToBytes()), 100);
            T.Check(w.GrowthKnown && w.GrowthToday == 20000 && w.Growth.Count == 1 && w.Growth[0].DaysDone == 3, "the growth state is applied");
            w.Apply(ServerPackets.F(new ZcGrowthRes { Result = 0, EventId = 1, Granted = 2 }.ToBytes()), 200);
            T.Check(w.GrowthSeq == 1 && w.LastGrowthRes != null && w.LastGrowthRes.Granted == 2, "the growth result is kept with a sequence number");
            w.Clear();
            T.Check(!w.GrowthKnown && w.Growth.Count == 0 && w.GrowthSeq == 0 && w.LastGrowthRes == null, "clearing the world forgets the growth state");
        }

        public static void DataTable()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            T.Eq(2, d.GrowthEvents.Count, "two growth events (a 7-day one and a permanent one)");
            if (d.GrowthEvents.Count != 2) return;
            T.Check(d.GrowthEvents[0].Days == 7 && d.GrowthEvents[1].Days == 0 && d.GrowthEvents[0].Rewards.Count == 8 && d.GrowthEvents[1].Rewards.Count == 14, "event periods and reward counts");
            bool ok = true;
            foreach (GrowthEventRow e in d.GrowthEvents)
                foreach (GrowthRewardRow r in e.Rewards)
                    if ((r.Cond != 1 && r.Cond != 2) || r.No < 1 || r.No > 31 || r.Target == 0 || r.Count == 0 || (r.CurrencyId != 0) == (r.ItemId != 0)) ok = false;
            T.Check(ok, "every reward has a known condition, a number 1..31, a target and exactly one of currency/item");
        }

        static UiGrowthEvent Event(uint id, uint days, uint start, uint done, uint mask)
        {
            UiGrowthEvent e = new UiGrowthEvent { Id = id, Name = "이벤트 " + id, Title = "머리글 " + id, Desc = "설명", Days = days, StartDay = start, DaysDone = done, Mask = mask };
            e.Rewards.Add(new UiGrowthReward { No = 1, Cond = 1, Target = 1, IsCurrency = true, Id = 1, Count = 1000 });
            e.Rewards.Add(new UiGrowthReward { No = 2, Cond = 1, Target = 3, Id = 1001, Count = 10 });
            e.Rewards.Add(new UiGrowthReward { No = 3, Cond = 2, Target = 5, Id = 1003, Count = 5 });
            e.Rewards.Add(new UiGrowthReward { No = 4, Cond = 2, Target = 20, IsCurrency = true, Id = 3, Count = 10 });
            return e;
        }

        public static void Rules()
        {
            UiGrowthEvent e = Event(1, 7, 100, 2, 0b1);
            T.Check(!e.Closed(100) && !e.Closed(106) && e.Closed(107) && e.DaysLeft(100) == 7 && e.DaysLeft(106) == 1 && e.DaysLeft(107) == 0, "a 7-day period starting on day 100 runs through day 106");
            UiGrowthEvent p = Event(2, 0, 100, 2, 0);
            T.Check(!p.Closed(99999) && p.DaysLeft(500) == -1 && !p.Timed, "an event without days never closes");
            T.Check(e.Claimed(e.Rewards[0]) && !e.Claimed(e.Rewards[1]), "claimed comes from the mask bit No-1");
            T.Check(e.Reached(e.Rewards[0], 1) && !e.Reached(e.Rewards[1], 99) && e.Reached(e.Rewards[2], 5) && !e.Reached(e.Rewards[2], 4), "day goals follow login days and level goals follow the level");
            T.Check(e.ClaimableCount(5, 101) == 1 && e.ClaimableCount(20, 101) == 2 && e.ClaimableCount(20, 107) == 0, "claimable counts unclaimed reached rewards and nothing once the period closed");
            UiGrowth m = new UiGrowth { Today = 101, Level = 5 }; m.Events.Add(e); m.Events.Add(p);
            T.Check(m.Claimable == e.ClaimableCount(5, 101) + p.ClaimableCount(5, 101), "the model sums claimable rewards over events (the dock badge)");
            T.Check(!new UiGrowthEvent { Days = 7 }.Closed(99999), "an event without a record yet is not closed");
        }

        public static void Window()
        {
            UiManager mg = NewManager();
            UiGrowth model = new UiGrowth { Today = 101, Level = 5 };
            model.Events.Add(Event(1, 7, 100, 2, 0)); model.Events.Add(Event(2, 0, 100, 1, 0));
            GrowthWindow w = (GrowthWindow)mg.Show(new GrowthWindow(model, ItemCatalog.Demo(), new LocalGrowthBackend(model)));
            Tick(mg, 100);
            T.Check(w.Tabs.Tabs.Length == 2 && w.Tabs.Selected == 0 && w.List.Count() == 4, "one tab per event and one row per reward");
            T.Check(w.ClaimAllButton.Enabled, "claim-all is enabled when something is claimable (day 1 and level 5 rewards)");
            ClickRow(mg, w.List, 1);
            T.Check(model.Events[0].Mask == 0, "a row that is not reached cannot be claimed by clicking");
            ClickRow(mg, w.List, 0);
            T.Check(model.Events[0].Mask == 1, "clicking a claimable row claims that reward");
            Click(mg, w.ClaimAllButton);
            T.Check(model.Events[0].Mask == (1u | 4u) && !w.ClaimAllButton.Enabled, "claim-all takes the rest that is reached");
            w.Tabs.Select(1);
            Tick(mg, 50);
            T.Check(w.Selected != null && w.Selected.Id == 2 && w.ClaimAllButton.Enabled, "the other tab shows its own claimable state");
            model.Today = 107; ++model.Version;
            Tick(mg, 50);
            w.Tabs.Select(0);
            Tick(mg, 50);
            model.Level = 25; ++model.Version;
            Tick(mg, 50);
            T.Check(!w.ClaimAllButton.Enabled && model.Events[0].ClaimableCount(25, 107) == 0, "after the period closes nothing can be claimed");
            RecordingCanvas c = new RecordingCanvas(); mg.Draw(c);
            T.Check(c.Count("scale") == c.Count("unscale") && c.Count("clip") == c.Count("unclip"), "drawing keeps push/pop balanced");
            AttendanceViewTests.DumpWindow(mg, "growth_closed");
            model.Today = 101; model.Level = 12; model.Events[0].Mask = 1; ++model.Version;
            Tick(mg, 50);
            AttendanceViewTests.DumpWindow(mg, "growth_open");
            // 이벤트가 없을 때
            UiManager m2 = NewManager();
            UiGrowth none = new UiGrowth();
            GrowthWindow w0 = (GrowthWindow)m2.Show(new GrowthWindow(none, ItemCatalog.Demo(), new LocalGrowthBackend(none)));
            Tick(m2, 50);
            T.Check(w0.Selected == null && !w0.ClaimAllButton.Enabled && w0.List.Count() == 0, "no events: empty list and disabled button");
        }
    }
}
