//***************************************************************************
// HeroTests.cs : 영웅 정보 창 시험 (패킷, 월드 모델 반영, 창 그리기/툴팁, 기본 키).
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;

namespace GameViewer.Tests
{
    public static class HeroTests
    {
        private static ZcHeroStatsNotify Sample()
        {
            return new ZcHeroStatsNotify { MaxHp = 1200, MaxMp = 300, Attack = 55, Defense = 20, HpRegen = 4, MpRegen = 2, AttackIntervalMs = 800, AttackRange = 2.5f, Speed = 6f };
        }

        public static void Packet()
        {
            ZcHeroStatsNotify a = Sample();
            byte[] b = a.ToBytes();
            T.Eq(40, b.Length, "hero stats packet size");
            T.Eq(2044, (int)ZcHeroStatsNotify.Type, "hero stats packet type");
            ZcHeroStatsNotify r = ZcHeroStatsNotify.Parse(b);
            T.Check(r.MaxHp == 1200 && r.MaxMp == 300 && r.Attack == 55 && r.Defense == 20 && r.HpRegen == 4 && r.MpRegen == 2 && r.AttackIntervalMs == 800 && r.AttackRange == 2.5f && r.Speed == 6f, "hero stats round trip");
        }

        public static void World()
        {
            WorldModel w = WorldTests.NewWorld();
            T.Check(w.MyStats == null, "stats unknown at start");
            w.Apply(new Frame(ZcHeroStatsNotify.Type, Sample().ToBytes()), 0);
            T.Check(w.MyStats != null && w.MyStats.Attack == 55, "stats applied");
            w.Apply(new Frame(ZcHeroStatsNotify.Type, new byte[10]), 10);
            T.Eq(1L, w.MalformedPacketCount, "short stats packet counted as malformed");
            T.Check(w.MyStats != null && w.MyStats.Attack == 55, "malformed packet keeps last stats");

            w.Apply(new Frame(ZcCombatPowerNotify.Type, new ZcCombatPowerNotify { CombatPower = 100 }.ToBytes()), 20);
            T.Eq(0L, w.CombatPowerRaisedMs, "first combat power does not flash");
            w.Apply(new Frame(ZcCombatPowerNotify.Type, new ZcCombatPowerNotify { CombatPower = 160 }.ToBytes()), 30);
            T.Eq(30L, w.CombatPowerRaisedMs, "raised combat power flashes");
            w.Apply(new Frame(ZcCombatPowerNotify.Type, new ZcCombatPowerNotify { CombatPower = 150 }.ToBytes()), 40);
            T.Eq(30L, w.CombatPowerRaisedMs, "lowered combat power does not flash");
            w.Clear();
            T.Check(w.MyStats == null && w.CombatPowerRaisedMs == 0, "cleared on leave");
        }

        private static UiHeroInfo Info()
        {
            UiHeroInfo h = new UiHeroInfo { HeroId = 3, Name = "전사", Level = 7, Exp = 250, ExpToNext = 1000, CombatPower = 12345, Hp = 800, MaxHp = 1200, Mp = 100, MaxMp = 300, Attack = 55, Defense = 20, HpRegen = 4, MpRegen = 2, AttackIntervalMs = 800, AttackRange = 2.5f, Speed = 6f, StatsFromServer = true, Kills = 1500, Deaths = 2, DamageDealt = 1234567, DamageTaken = 999 };
            UiHeroSkill s = new UiHeroSkill { Id = 11, Name = "강타", Slot = 1 }; s.Tip.Add("MP 10");
            h.Skills.Add(s);
            h.Skills.Add(new UiHeroSkill { Id = 12, Name = "방패 치기", Slot = 0 });
            return h;
        }

        public static void Window()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            UiHeroInfo info = Info();
            HeroWindow win = new HeroWindow(new FixedHeroInfo(info));
            m.Show(win);
            m.Update(1100);
            RecordingCanvas c = new RecordingCanvas();
            m.Draw(c);
            T.Check(c.HasText("전사") && c.HasText("Lv 7") && c.HasText("12,345") && c.HasText("전투력"), "header shows name, level, combat power");
            T.Check(c.HasText("250 / 1,000") && c.HasText("25.0%"), "exp bar text");
            T.Check(c.HasText("800 / 1,200") && c.HasText("100 / 300"), "hp / mp text");
            T.Check(c.HasText("1.25회/초") && c.HasText("68.8") && c.HasText("+4/초"), "derived stats (attack speed, dps, regen)");
            T.Check(c.HasText("강타") && c.HasText("방패 치기") && c.HasText("보유 스킬  (2)"), "owned skills listed");
            T.Check(c.HasText("1,234,567") && c.HasText("1,500"), "record line");
            T.Check(!c.HasText("서버 값 대기"), "no waiting note when stats came from the server");

            info.CombatPower = 0; info.StatsFromServer = false; info.MaxLevel = true; info.Skills.Clear();
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("서버 값 대기") && c.HasText("MAX") && c.HasText("(최대)") && c.HasText("보유한 스킬이 없습니다"), "unknown combat power / max level / empty skills");
            T.Eq(HeroInfoView.CombatPowerText(0), "-", "unknown combat power shows dash");

            // 스킬이 8개를 넘으면 처음 8개만 그리고 개수를 알린다
            for (uint i = 0; i < 10; ++i) info.Skills.Add(new UiHeroSkill { Id = 100 + i, Name = "스킬" + i, Slot = (byte)(i < 8 ? i + 1 : 0) });
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("스킬7") && !c.HasText("스킬8") && c.HasText("외 2개"), "skill list capped at 8 with remainder note");

            // 툴팁
            HeroInfoView view = null;
            foreach (UiWidget w in win.Children) { HeroInfoView v = w as HeroInfoView; if (v != null) view = v; }
            T.Check(view != null, "window holds the info view");
            T.Check(view.BuildTooltip("cp") != null, "combat power tooltip");
            T.Check(view.BuildTooltip(100u) != null && view.BuildTooltip(9999u) == null, "skill tooltip only for owned skills");
        }

        private static void Collect(UiWidget w, List<UiWidget> into)
        {
            foreach (UiWidget k in w.Children) { into.Add(k); Collect(k, into); }
        }

        /// <summary>창 크기 등급: 같은 등급은 같은 크기이고, 모든 자식이 창 안에 들어온다(상점 목록/우편 상세 등이 삐져나오지 않는다).</summary>
        public static void WindowTiers()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            UiDemoData data = new UiDemoData();
            data.Register(m, new GameViewer.Core.Logic.ViewSettings(), delegate { });
            string[] tall = { InventoryWindow.WindowId, HeroWindow.WindowId, SkillBookWindow.WindowId };
            string[] wide = { MailWindow.WindowId, ShopWindow.WindowId };
            string[] dialog = { SettingsWindow.WindowId };
            string[][] tiers = { tall, wide, dialog };
            float[] w = { UiWindowSize.TallW, UiWindowSize.WideW, UiWindowSize.DialogW };
            float[] h = { UiWindowSize.TallH, UiWindowSize.WideH, UiWindowSize.DialogH };
            for (int t = 0; t < tiers.Length; ++t)
                foreach (string id in tiers[t])
                {
                    UiWindow win = m.Open(id);
                    T.Check(win != null, id + " opens");
                    if (win == null) continue;
                    T.Check(win.Bounds.W == w[t] && win.Bounds.H == h[t], id + " uses its tier size");
                    List<UiWidget> kids = new List<UiWidget>(); Collect(win, kids);
                    UiRect wr = win.AbsBounds;
                    int outside = 0; string first = "";
                    foreach (UiWidget k in kids)
                    {
                        if (!k.Visible) continue;
                        UiRect r = k.AbsBounds;
                        if (r.X < wr.X - 0.5f || r.Y < wr.Y - 0.5f || r.Right > wr.Right + 0.5f || r.Bottom > wr.Bottom + 0.5f) { ++outside; if (first.Length == 0) first = k.GetType().Name; }
                    }
                    T.Check(outside == 0, id + " keeps every widget inside the window (" + outside + " outside, first " + first + ")");
                    RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
                    T.Check(c.Count("panel") >= 1, id + " draws");
                    m.Close(id);
                }
        }

        private static UiSkillBookInfo BookInfo()
        {
            UiSkillBookInfo b = new UiSkillBookInfo { Known = true, HeroName = "전사", Gold = 12345 };
            b.Slots[0].SkillId = 11; b.Slots[1].SkillId = 12;
            b.Slots[6].LockLevel = 0; b.Slots[7].LockLevel = 35; b.Slots[7].DesignatedId = 0;
            b.Skills.Add(new UiSkillRow { Id = 11, Name = "강타", Info = "MP 10", Owned = true, Slot = 1, Action = GameViewer.Core.Logic.SkillBookAction.None, ActionLabel = "고정", Status = "칸 1 고정" });
            b.Skills.Add(new UiSkillRow { Id = 12, Name = "방패 치기", Info = "MP 5", Owned = true, Slot = 0, Action = GameViewer.Core.Logic.SkillBookAction.Equip, ActionLabel = "장착", Status = "보유 (미장착)" });
            b.Skills.Add(new UiSkillRow { Id = 13, Name = "회오리", Info = "MP 30", Owned = false, Action = GameViewer.Core.Logic.SkillBookAction.Buy, ActionLabel = "구매 500 G", CanAfford = false, Status = "재화 부족" });
            return b;
        }

        public static void SkillBook()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            UiSkillBookInfo info = BookInfo();
            FixedSkillBookSource src = new FixedSkillBookSource(info);
            SkillBookWindow win = new SkillBookWindow(src);
            m.Show(win);
            m.Update(1100);
            T.Check(win.Bounds.W == UiWindowSize.TallW && win.Bounds.H == UiWindowSize.TallH, "skill window uses the tall tier");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("강타") && c.HasText("방패 치기") && c.HasText("회오리") && c.HasText("골드 12,345") && c.HasText("Lv 35"), "slots and rows drawn");
            SkillBookView view = null;
            foreach (UiWidget w in win.Children) { SkillBookView v = w as SkillBookView; if (v != null) view = v; }
            T.Check(view != null, "window holds the skill book view");
            T.Check(!view.ActionButton.Visible, "no action button until a row is picked");

            view.List.Selected = 1;
            c.Clear(); m.Draw(c);
            T.Check(view.ActionButton.Visible && view.ActionButton.Enabled && view.ActionButton.Text == "장착", "equip button for an owned, unequipped skill");
            view.ActionButton.Click();
            T.Check(src.Acts.Count == 1 && src.Acts[0].Key == 12 && src.Acts[0].Value == 0, "button sends the skill with no chosen slot");

            view.List.Selected = 2;
            c.Clear(); m.Draw(c);
            T.Check(view.ActionButton.Visible && !view.ActionButton.Enabled && view.ActionButton.Text == "구매 500 G", "unaffordable purchase is disabled");
            view.ActionButton.Click();
            T.Eq(1, src.Acts.Count, "disabled purchase sends nothing");
            info.Skills[2].CanAfford = true;
            c.Clear(); m.Draw(c);
            T.Check(view.ActionButton.Enabled, "purchase enabled once affordable");

            view.List.Selected = 0;
            c.Clear(); m.Draw(c);
            T.Check(!view.ActionButton.Enabled, "fixed skill has nothing to do");

            // 상점 칸 7 을 눌러 고르면 그 칸이 대상이 되고, 한 번 더 누르면 풀린다. 잠긴 칸(8)은 고를 수 없다.
            UiRect o = view.AbsBounds;
            float gap = (328f - 8 * 36f) / 7f;
            float x7 = o.X + 6 * (36f + gap) + 18, x8 = o.X + 7 * (36f + gap) + 18, y = o.Y + 20;
            view.OnPointerDown(x7, y, 0);
            T.Eq(7, view.Target, "shop slot 7 chosen");
            view.List.Selected = 1; c.Clear(); m.Draw(c); view.ActionButton.Click();
            T.Check(src.Acts.Count == 2 && src.Acts[1].Value == 7, "equip goes to the chosen slot");
            view.OnPointerDown(x7, y, 0);
            T.Eq(0, view.Target, "choosing the same slot again clears it");
            info.Slots[7].LockLevel = 35;
            view.OnPointerDown(x8, y, 0); c.Clear(); m.Draw(c);
            T.Eq(0, view.Target, "a locked slot cannot stay chosen");

            // 서버 현황을 받기 전
            info.Known = false; c.Clear(); m.Draw(c);
            T.Check(c.HasText("서버에 접속한 상태에서만") && !view.List.Visible && !view.ActionButton.Visible, "before the server reports, only a notice is shown");
        }

        public static void Texts()
        {
            T.Eq(HeroInfoView.Num(1234567), "1,234,567", "thousands separator");
            T.Eq(HeroInfoView.AttackSpeedText(0), "-", "zero interval");
            T.Eq(HeroInfoView.AttackSpeedText(500), "2회/초", "attack speed");
            T.Eq(HeroInfoView.DpsText(10, 0), "-", "dps with zero interval");
            T.Eq(HeroInfoView.DpsText(55, 800), "68.8", "dps rounds to one decimal");
        }

        public static void Keys()
        {
            KeyBindings k = new KeyBindings();
            T.Eq(67, k.Get(BindAction.Hero), "default hero key is C");
            T.Eq("영웅 정보", KeyBindings.ActionName(BindAction.Hero), "hero action name");
            HashSet<int> seen = new HashSet<int>();
            bool unique = true;
            for (int i = 0; i < KeyBindings.ActionCount; ++i) if (!seen.Add(k.Get((BindAction)i))) unique = false;
            T.Check(unique, "default keys are unique");
            T.Eq(KeyBindings.ActionCount - 1, (int)BindAction.Hero, "hero is the last action");
        }
    }
}
