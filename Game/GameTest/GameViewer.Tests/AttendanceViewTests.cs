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
    /// <summary>출석 이벤트: 패킷 왕복, 월드 반영, 데이터 표, 창(탭/칸/출석 단추).</summary>
    public static class AttendanceViewTests
    {
        const ulong Self = 100;
        static long _now = 1000;

        static WorldModel NewWorld()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = new WorldModel(d, Self);
            w.InitSelf(10, 10, 1, 0);
            return w;
        }

        static UiManager NewManager() { _now = 1000; UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(_now); return m; }
        static void Tick(UiManager m, long ms) { _now += ms; m.Update(_now); }
        static void Click(UiManager m, UiWidget w)
        {
            float x = w.AbsBounds.CenterX, y = w.AbsBounds.CenterY;
            m.PointerMove(x, y); Tick(m, 16); m.PointerDown(x, y, 0); Tick(m, 30); m.PointerUp(x, y, 0); Tick(m, 30);
        }

        public static void Packets()
        {
            byte[] sr = ZcAttendanceStateReq.ToBytes();
            T.Check(sr.Length == 4 && (sr[2] | (sr[3] << 8)) == 2091, "attendance state request: header only, type 2091");
            byte[] rq = ZcAttendanceReq.ToBytes(3);
            T.Check(rq.Length == 12 && (rq[2] | (rq[3] << 8)) == 2093 && rq[8] == 3, "attendance request: 12 bytes, eventId@8, type 2093");
            byte[] rs = new ZcAttendanceRes { Result = (byte)AttendanceResult.MailFull, Mailed = 1, EventId = 2, Advanced = 3 }.ToBytes();
            ZcAttendanceRes r = ZcAttendanceRes.Parse(rs);
            T.Check(rs.Length == 16 && (rs[2] | (rs[3] << 8)) == 2094 && r.Result == 5 && r.Mailed == 1 && r.EventId == 2 && r.Advanced == 3, "attendance result round trip (16 bytes, type 2094)");
            ZcAttendanceNotify n = new ZcAttendanceNotify { Today = 20000 };
            n.Entries.Add(new AttendanceEntry { EventId = 1, DaysDone = 4, LastDay = 19999 });
            n.Entries.Add(new AttendanceEntry { EventId = 3, DaysDone = 30, LastDay = 20000 });
            byte[] nb = n.ToBytes();
            ZcAttendanceNotify g = ZcAttendanceNotify.Parse(nb);
            T.Check(nb.Length == 84 && (nb[2] | (nb[3] << 8)) == 2092 && nb[4] == 2 && g.Today == 20000 && g.Entries.Count == 2 && g.Entries[1].EventId == 3 && g.Entries[1].DaysDone == 30 && g.Entries[0].LastDay == 19999, "attendance state round trip (84 bytes, count@4, today@8)");
            byte[] bad = (byte[])nb.Clone(); bad[4] = 9;
            bool threw = false; try { ZcAttendanceNotify.Parse(bad); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "an attendance state with too many entries is rejected");
            T.Check(ZcAttendanceRes.Text(new ZcAttendanceRes { Result = 0, Advanced = 1 }) == "출석했습니다" && ZcAttendanceRes.Text(new ZcAttendanceRes { Result = 3 }).Contains("이미"), "attendance result texts");
        }

        public static void WorldApplies()
        {
            WorldModel w = NewWorld();
            T.Check(!w.AttendanceKnown && w.Attendance.Count == 0, "nothing known before the server tells");
            ZcAttendanceNotify n = new ZcAttendanceNotify { Today = 20000 };
            n.Entries.Add(new AttendanceEntry { EventId = 2, DaysDone = 5, LastDay = 20000 });
            w.Apply(ServerPackets.F(n.ToBytes()), 100);
            T.Check(w.AttendanceKnown && w.AttendanceToday == 20000 && w.Attendance.Count == 1 && w.Attendance[0].DaysDone == 5, "the attendance state is applied");
            w.Apply(ServerPackets.F(new ZcAttendanceRes { Result = 0, EventId = 2, Advanced = 1 }.ToBytes()), 200);
            T.Check(w.AttendanceSeq == 1 && w.LastAttendanceRes != null && w.LastAttendanceRes.EventId == 2, "the attendance result is kept with a sequence number");
        }

        public static void DataTable()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            T.Eq(5, d.AttendanceEvents.Count, "five attendance events (7/15/30 days plus a second 7 and 15)");
            if (d.AttendanceEvents.Count != 5) return;
            int n7 = 0, n15 = 0, n30 = 0;
            foreach (AttendanceEventRow e in d.AttendanceEvents) { if (e.Days == 7) ++n7; else if (e.Days == 15) ++n15; else if (e.Days == 30) ++n30; }
            T.Check(n7 == 2 && n15 == 2 && n30 == 1, "event lengths: two 7-day, two 15-day, one 30-day");
            bool all = true;
            foreach (AttendanceEventRow e in d.AttendanceEvents)
                for (uint day = 1; day <= e.Days; ++day) if (e.RewardsOf(day).Count == 0) all = false;
            T.Check(all, "every day of every event has a reward");
        }

        /// <summary>이벤트 목록(이름, 일수)으로 모델을 만든다. 일수가 같은 이벤트가 여럿이어도 된다.</summary>
        static UiAttendance Model(params object[] nameDays)
        {
            UiAttendance m = new UiAttendance { Today = 100 };
            for (int k = 0; k + 1 < nameDays.Length; k += 2)
            {
                UiAttendanceEvent e = new UiAttendanceEvent { Id = (uint)(k / 2 + 1), Name = (string)nameDays[k], Title = (string)nameDays[k] + " 머리글", Desc = "d", Days = (uint)(int)nameDays[k + 1] };
                for (uint day = 1; day <= e.Days; ++day) e.Rewards.Add(new UiAttendanceReward { Day = day, IsCurrency = true, Id = 1, Count = 100 * day });
                m.Events.Add(e);
            }
            return m;
        }

        static UiAttendance Model() { return Model("7일", 7, "15일", 15, "30일", 30); }

        internal static void DumpWindow(UiManager m, string name)
        {
            string dir = Environment.GetEnvironmentVariable("UI_DUMP_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            System.IO.Directory.CreateDirectory(dir);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            c.Dump(System.IO.Path.Combine(dir, name + ".json"), m.Width, m.Height);
        }

        static bool HasButton(UiWidget root, string text)
        {
            UiButton b = root as UiButton;
            if (b != null && b.Text == text) return true;
            foreach (UiWidget k in root.Children) if (HasButton(k, text)) return true;
            return false;
        }

        public static void Window()
        {
            UiManager m = NewManager();
            UiAttendance model = Model();
            AttendanceWindow w = (AttendanceWindow)m.Show(new AttendanceWindow(model, new LocalAttendanceBackend(model)));
            Tick(m, 100);
            T.Check(w.Tabs.Tabs.Length == 3 && w.Tabs.Selected == 0, "one tab per event");
            T.Check(!HasButton(w, "출석하기") && !HasButton(w, "모두 출석") && !HasButton(w, "오늘 출석 완료"), "there are no check-in buttons: attendance is automatic");
            T.Check(model.Events[0].DaysDone == 1 && model.Events[1].DaysDone == 1 && model.Events[2].DaysDone == 1, "opening the window asks for every event that is still open today");
            T.Eq(1, w.Grid.Count(), "7 days fit in one row");
            w.Tabs.Select(2);
            Tick(m, 50);
            T.Eq(5, w.Grid.Count(), "30 days take five rows");
            model.Today = 101; ++model.Version;
            Tick(m, 50);
            T.Check(model.Claimable == 3, "the next day opens every event again");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.Count("scale") == c.Count("unscale") && c.Count("clip") == c.Count("unclip"), "drawing keeps push/pop balanced");
            DumpWindow(m, "attendance_3");
        }

        /// <summary>이벤트 구성은 표가 정한다: 0개, 1~4개, 같은 일수가 여럿(7일 둘 + 30일 하나). 탭은 이벤트마다 하나다.</summary>
        public static void Configurations()
        {
            object[][] cases = {
                new object[] { },
                new object[] { "30일 출석", 30 },
                new object[] { "7일 A", 7, "7일 B", 7, "30일", 30 },
                new object[] { "7일", 7, "15일", 15, "30일", 30, "특별", 10 },
            };
            for (int i = 0; i < cases.Length; ++i)
            {
                UiManager m = NewManager();
                UiAttendance model = Model(cases[i]);
                AttendanceWindow w = (AttendanceWindow)m.Show(new AttendanceWindow(model, new LocalAttendanceBackend(model)));
                Tick(m, 100);
                int n = cases[i].Length / 2;
                int[] groups = { 0, 1, 2, 4 }, subs = { 0, 0, 2, 0 };      // 일수 탭 수, 첫 탭의 서브탭 수(0 = 서브탭 없음)
                T.Check(w.Tabs.Visible == (n > 0), "config " + i + ": the day tabs show only when there are events");
                T.Eq(Math.Max(1, groups[i]), w.Tabs.Tabs.Length, "config " + i + ": one tab per distinct day count");
                T.Eq(groups[i], w.GroupCount, "config " + i + ": groups");
                if (n > 0)
                {
                    w.Tabs.Select(0); Tick(m, 30);
                    T.Eq(subs[i], w.SubTabs == null ? 0 : w.SubTabs.Tabs.Length, "config " + i + ": sub tabs list the events of one day count");
                    if (i == 2) { T.Eq("7일", w.Tabs.Tabs[0], "main tab names the day count"); T.Eq("7일 A", w.SubTabs.Tabs[0], "sub tab names the event"); }
                    T.Check(w.Grid.Bounds.H >= 3 * 100, "config " + i + ": three rows fit without a vertical scroll");
                    if (i == 2) { w.SubTabs.Select(1); Tick(m, 30); T.Eq(1, w.SubTabs.Selected, "second sub tab picked"); w.Tabs.Changed(w.Tabs.Selected); Tick(m, 30); T.Eq(0, w.SubTabs.Selected, "pressing the main tab again returns to the first sub tab"); }
                    int seen = 0;
                    for (int g = 0; g < w.GroupCount; ++g)
                    {
                        w.Tabs.Select(g); Tick(m, 30);
                        int ks = w.SubTabs == null ? 1 : w.SubTabs.Tabs.Length;
                        for (int k = 0; k < ks; ++k)
                        {
                            if (w.SubTabs != null) { w.SubTabs.Select(k); Tick(m, 30); }
                            UiAttendanceEvent ev = w.Selected; ++seen;
                            T.Check(ev != null, "config " + i + ": tab " + g + "/" + k + " has an event");
                            T.Eq((int)((ev.Days + 6) / 7), w.Grid.Count(), "config " + i + ": tab " + g + "/" + k + " has its own day rows");
                            T.Check(ev.DaysDone == 1, "config " + i + ": tab " + g + "/" + k + " was checked in on open");
                        }
                    }
                    T.Eq(n, seen, "config " + i + ": every event is reachable through the tabs");
                }
                else T.Eq(0, w.Grid.Count(), "config " + i + ": no events, no rows");
                RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
                T.Check(c.Count("scale") == c.Count("unscale") && c.Count("clip") == c.Count("unclip"), "config " + i + ": drawing is balanced");
                if (n > 0) { w.Tabs.Select(0); if (w.SubTabs != null) w.SubTabs.Select(0); }
                DumpWindow(m, "attendance_cfg" + i);
            }
        }
    }
}
