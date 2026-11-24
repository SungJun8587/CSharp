using System;
using System.Collections.Generic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using Core.Ui;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    /// <summary>관리(치트) 패킷과 관리 창. 값은 서버 AdminTests 와 같은 값으로 고정한다.</summary>
    public static class AdminClientTests
    {
        sealed class FakeAdmin : IUiAdminSource
        {
            public readonly List<string> Sent = new List<string>();
            public bool Connected = true;
            public bool Send(AdminOp op, bool set, uint arg, long value) { if (!Connected) return false; Sent.Add(op + "," + set + "," + arg + "," + value); return true; }
            public string Result(out bool ok) { ok = true; return ""; }
        }

        static UiButton Find(UiWidget root, string text)
        {
            foreach (UiWidget w in root.Children)
            {
                if (!w.Visible) continue;
                UiButton b = w as UiButton; if (b != null && b.Text == text && w.Visible) return b;
                UiButton d = Find(w, text); if (d != null) return d;
            }
            return null;
        }

        public static void Packets()
        {
            byte[] q = ZcAdminReq.ToBytes(AdminOp.Currency, true, 3, -5);
            T.Check(q.Length == 20 && BitConverter.ToUInt16(q, 2) == 2053 && q[4] == 1 && q[5] == 1 && BitConverter.ToUInt32(q, 8) == 3 && BitConverter.ToInt64(q, 12) == -5, "request layout");
            ZcAdminRes r = ZcAdminRes.Parse(new ZcAdminRes { Op = 6, Result = 5, Value = 123456789012L }.ToBytes());
            T.Check(r.Op == 6 && r.Result == 5 && r.Value == 123456789012L, "result roundtrip");
            bool bad = false; try { ZcAdminRes.Parse(new byte[8]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short result rejected");
            T.Check((int)AdminOp.Currency == 1 && (int)AdminOp.Item == 2 && (int)AdminOp.HeroLevel == 3 && (int)AdminOp.HeroExp == 4 && (int)AdminOp.PetGive == 5 && (int)AdminOp.PetLevel == 6 && (int)AdminOp.PetExp == 7 && (int)AdminOp.ShopReset == 8, "AdminOp pinned to server");
            T.Check((int)AdminResult.Ok == 0 && (int)AdminResult.Disabled == 1 && (int)AdminResult.BadArg == 2 && (int)AdminResult.Unknown == 3 && (int)AdminResult.Full == 4 && (int)AdminResult.NoEffect == 5 && (int)AdminResult.Dead == 6, "AdminResult pinned to server");
            for (byte c = 1; c < 7; ++c) T.Check(ZcAdminRes.Text(c).Length > 0, "text " + c);

            GameViewer.Core.World.WorldModel w = WorldTests.NewWorld();
            w.Apply(Pk.F(new ZcAdminRes { Op = 1, Result = 0, Value = 900 }.ToBytes()), 500);
            T.Check(w.AdminSeq == 1 && w.LastAdminResult == 0 && w.LastAdminValue == 900 && w.LastAdminMs == 500, "result stored");
            w.Apply(Pk.F(new ZcAdminRes { Op = 1, Result = 1, Value = 0 }.ToBytes()), 600);
            T.Check(w.AdminSeq == 2 && w.LastAdminResult == 1, "second result counted");
            w.Clear(); T.Check(w.AdminSeq == 0, "clear forgets results");
        }

        static UiChoiceTile FindTile(UiWidget root, string text)
        {
            foreach (UiWidget w in root.Children)
            {
                if (!w.Visible) continue;
                UiChoiceTile b = w as UiChoiceTile; if (b != null && b.Text == text) return b;
                UiChoiceTile d = FindTile(w, text); if (d != null) return d;
            }
            return null;
        }

        public static void Window()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminWindow win = new AdminWindow(src);
            m.Show(win); m.Update(1100);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("레벨 지정") && c.HasText("경험치") && c.HasText("적용") && c.HasText("값 / 수량") && c.HasText("레벨을 고르세요"), "hero page is first and amount is drawn");
            T.Eq(0, win.Tabs.Selected, "hero tab is the first tab");

            // 영웅: 레벨 고르기 상자(1~50). 고르기 전에는 적용이 꺼져 있고, 고르면 값/수량에 시작 경험치가 들어가며, 적용은 값/수량 옆 단추
            src.Sent.Clear();
            T.Check(win.HeroKind == 1 && FindTile(win, "레벨 지정").Selected && win.LevelSelect.Enabled && win.LevelSelect.Items.Count == 50, "level mode is first, the select box lists 1..50");
            T.Check(FindTile(win, "최대 레벨") == null && FindTile(win, "방식: 더하기") == null, "no max-level or mode buttons");
            T.Check(!win.ApplyButton.Enabled && win.ApplyButton.Visible && win.LevelSelect.SelectedText == null, "apply is off until a level is chosen");
            win.ApplyButton.Click();
            T.Eq(0, src.Sent.Count, "nothing sent without a level");
            win.LevelSelect.Pick(29);
            T.Check(win.HeroLevelSel == 30 && win.ApplyButton.Enabled && win.LevelSelect.Selected == 29 && win.Amount.Value == 0, "picking a level selects it (no exp table: amount 0)");
            win.ApplyButton.Click();
            T.Eq("HeroLevel,True,0,30", src.Sent[0], "apply sets the level and its exp together");
            FindTile(win, "경험치").Click();
            T.Check(win.HeroKind == 2 && !win.LevelSelect.Enabled && win.ApplyButton.Enabled && win.Amount.Min < 0 && win.Amount.Value == 100, "exp mode: select box off, amount may go negative");
            win.ApplyButton.Click();
            T.Eq("HeroExp,False,0,100", src.Sent[1], "positive amount adds exp");
            win.Amount.Set(-250); win.ApplyButton.Click();
            T.Eq("HeroExp,False,0,-250", src.Sent[2], "negative amount reduces exp");
            win.Amount.Set(0); win.ApplyButton.Click();
            T.Eq(3, src.Sent.Count, "zero exp is not sent");
            win.Tabs.Selected = 2; win.Tabs.Changed(2);
            T.Check(!win.ApplyButton.Visible && win.Amount.Min == 0 && win.Amount.Value == 0, "other tabs: no apply button, amount back to non-negative");
            win.Tabs.Selected = 0; win.Tabs.Changed(0);
            T.Check(win.ApplyButton.Visible && win.Amount.Min < 0, "back on the hero tab");
            FindTile(win, "레벨 지정").Click(); src.Sent.Clear();

            // 표가 있으면: 레벨을 고르면 값/수량이 그 레벨의 시작 경험치가 되고, 적용은 레벨 안 경험치를 함께 보낸다
            AdminCatalog hc = new AdminCatalog { HeroMaxLevel = 5 }; hc.HeroExpToNext.AddRange(new uint[] { 100, 348, 722, 1213, 0 });
            AdminWindow hw = new AdminWindow(src, hc);
            UiManager m2 = new UiManager { Width = 1280, Height = 720 }; m2.Update(1000);      // 같은 Id 의 창은 하나만 열리므로 따로 연다
            m2.Show(hw); m2.Update(1150);
            T.Check(hw.LevelSelect.Items.Count == 5 && hw.LevelSelect.Items[3].Contains("1,170"), "each item shows its start exp");
            hw.LevelSelect.Pick(3);
            T.Check(hw.Amount.Value == 1170 && hw.HeroLevelSel == 4, "picking level 4 puts its start exp (1,170) in the amount");
            c.Clear(); m2.Draw(c);
            T.Check(c.HasText("1,170"), "start exp is drawn");
            hw.ApplyButton.Click();
            T.Eq("HeroLevel,True,0,4", src.Sent[0], "start exp = level start: 0 exp inside the level");
            hw.Amount.Set(1170 + 300); hw.ApplyButton.Click();
            T.Eq("HeroLevel,True,300,4", src.Sent[1], "extra amount becomes exp inside the level");
            hw.Amount.Set(10); hw.ApplyButton.Click();
            T.Eq("HeroLevel,True,0,4", src.Sent[2], "below the start clamps to 0");
            hw.Amount.Set(1170 + 99999); hw.ApplyButton.Click();
            T.Eq("HeroLevel,True,1212,4", src.Sent[3], "above the level clamps to need-1");
            hw.LevelSelect.Pick(4); hw.ApplyButton.Click();
            T.Eq("HeroLevel,True,0,5", src.Sent[4], "max level has no exp inside it");

            // 실제 클릭: 상자를 누르면 목록이 펼쳐지고, 목록의 줄을 누르면 고른다. 목록 밖을 누르면 닫는다
            UiSelectBox sb = hw.LevelSelect;
            UiRect br = sb.AbsBounds;
            m2.PointerMove(br.CenterX, br.CenterY); m2.PointerDown(br.CenterX, br.CenterY, 0); m2.PointerUp(br.CenterX, br.CenterY, 0);
            T.Check(sb.IsOpen, "clicking the box opens the list");
            UiRect lr = sb.Popup.ListRect; float rx = lr.X + 30, ry = lr.Y + 2 + UiSelectBox.RowH * 1.5f;
            c.Clear(); m2.Draw(c); T.Check(c.HasText("레벨 2"), "the opened list is drawn");
            m2.PointerMove(rx, ry); m2.PointerDown(rx, ry, 0); m2.PointerUp(rx, ry, 0);
            T.Check(!sb.IsOpen && sb.Selected == 1 && hw.HeroLevelSel == 2 && hw.Amount.Value == 100, "clicking a row picks that level and closes the list");
            m2.PointerMove(br.CenterX, br.CenterY); m2.PointerDown(br.CenterX, br.CenterY, 0); m2.PointerUp(br.CenterX, br.CenterY, 0);
            float ox = hw.AbsX + 20, oy = hw.AbsY + 10;
            m2.PointerMove(ox, oy); m2.PointerDown(ox, oy, 0); m2.PointerUp(ox, oy, 0);
            T.Check(!sb.IsOpen && sb.Selected == 1, "clicking outside the list closes it without changing the choice");
            win.Amount.Set(100);

            // 재화: 있는 재화를 모두 단추로 보이고, 고르기 전에는 실행 단추가 꺼져 있다
            win.Tabs.Selected = 1; win.Tabs.Changed(1); src.Sent.Clear();
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("골드") && c.HasText("블루 다이아") && c.HasText("레드 다이아"), "every currency is shown");
            T.Check(!Find(win, "더하기").Enabled && !Find(win, "빼기").Enabled && !Find(win, "지정").Enabled, "currency actions are off until one is chosen");
            Find(win, "더하기").Click();
            T.Eq(0, src.Sent.Count, "no request without a chosen currency");
            FindTile(win, "골드").Click();
            T.Check(Find(win, "더하기").Enabled && FindTile(win, "골드").Selected && !FindTile(win, "블루 다이아").Selected, "choosing a currency turns the actions on");
            Find(win, "더하기").Click(); Find(win, "빼기").Click(); Find(win, "지정").Click();
            T.Check(src.Sent.Count == 3 && src.Sent[0] == "Currency,False,1,100" && src.Sent[1] == "Currency,False,1,-100" && src.Sent[2] == "Currency,True,1,100", "currency actions");
            FindTile(win, "블루 다이아").Click(); Find(win, "더하기").Click();
            T.Eq("Currency,False,2,100", src.Sent[3], "blue diamond");
            FindTile(win, "레드 다이아").Click(); Find(win, "더하기").Click();
            T.Eq("Currency,False,3,100", src.Sent[4], "red diamond");
            T.Check(!FindTile(win, "블루 다이아").Selected && win.SelectedCurrency == 3, "one currency at a time");

            Find(win, "+1,000").Click();
            T.Eq(1100L, win.Amount.Value, "amount step up");
            win.Amount.Set(win.Amount.Max - 5); Find(win, "+10,000").Click();
            T.Check(win.Amount.Value == win.Amount.Max, "amount clamps at max");
            Find(win, "0").Click(); T.Eq(0L, win.Amount.Value, "reset amount");
            for (int i = 0; i < 5; ++i) Find(win, "−1,000").Click();
            T.Eq(0L, win.Amount.Value, "amount never negative");

            // 아이템
            win.Tabs.Selected = 2; win.Tabs.Changed(2); win.Amount.Set(7);
            Find(win, "+10").Click();      // 아이템 ID 칸(첫 번째로 보이는 +10 이 아니라 해당 칸의 단추): 보이는 페이지 쪽
            src.Sent.Clear();
            Find(win, "지급(수량)").Click(); Find(win, "회수(수량)").Click(); Find(win, "수량 지정").Click();
            T.Check(src.Sent.Count == 3 && src.Sent[0].StartsWith("Item,False,") && src.Sent[0].EndsWith(",7") && src.Sent[1].EndsWith(",-7") && src.Sent[2].StartsWith("Item,True,"), "item actions");

            // 판다: 단계 아이콘 5개, 모드(레벨 지정/경험치), 레벨 고르기 상자(1~30). 단계를 골라야 적용이 켜지고, 적용은 값/수량 옆에 있다
            win.Tabs.Selected = 3; win.Tabs.Changed(3); src.Sent.Clear(); win.Amount.Set(9);
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("아기 판다") && c.HasText("갈색 판다") && c.HasText("푸른 판다") && c.HasText("분홍 판다") && c.HasText("황금 판다"), "every pet tier is shown");
            T.Check(win.PetLevelSelect.Items.Count == 30 && win.PetKind == 1 && FindTile(win, "경험치") != null && FindTile(win, "레벨 지정") != null, "pet level select lists 1..30, level mode first");
            T.Check(!Find(win, "지급").Enabled && !win.ApplyButton.Enabled && win.ApplyButton.Visible, "pet actions are off until a tier is chosen");
            FindTile(win, "갈색 판다").Click();
            T.Check(Find(win, "지급").Enabled && !win.ApplyButton.Enabled, "tier alone enables give, apply waits for a level");
            win.PetLevelSelect.Pick(16);
            T.Check(win.ApplyButton.Enabled && win.SelectedTier == 2 && win.SelectedLevel == 17 && win.Amount.Value == 0, "tier and level chosen (no exp table: amount 0)");
            Find(win, "지급").Click(); win.ApplyButton.Click();
            T.Check(src.Sent.Count == 2 && src.Sent[0] == "PetGive,False,2,0" && src.Sent[1] == "PetLevel,True,2,17", "give and level use the chosen tier and level");
            FindTile(win, "경험치").Click();
            T.Check(win.PetKind == 2 && !win.PetLevelSelect.Enabled && win.Amount.Min < 0 && win.Amount.Value == 100 && win.ApplyButton.Enabled, "exp mode: select box off, amount may go negative");
            win.ApplyButton.Click(); win.Amount.Set(-30); win.ApplyButton.Click(); win.Amount.Set(0); win.ApplyButton.Click();
            T.Check(src.Sent.Count == 4 && src.Sent[2] == "PetExp,False,2,100" && src.Sent[3] == "PetExp,False,2,-30", "exp mode adds or reduces, zero is not sent");
            FindTile(win, "황금 판다").Click(); FindTile(win, "레벨 지정").Click(); win.PetLevelSelect.Pick(4); win.ApplyButton.Click();
            T.Eq("PetLevel,True,5,5", src.Sent[4], "other tier and level");
            win.Tabs.Selected = 0; win.Tabs.Changed(0);
            T.Check(win.ApplyButton.Visible && win.HeroKind == 1 && win.ApplyButton.Enabled == (win.HeroLevelSel != 0), "back on the hero tab the apply follows the hero state");
            win.Tabs.Selected = 3; win.Tabs.Changed(3);

            // 표가 있으면: 판다도 레벨을 고르면 값/수량이 시작 경험치가 되고, 적용은 레벨과 레벨 안 경험치를 한 값(아래 16 비트 레벨 | 경험치 << 16)으로 보낸다
            AdminCatalog pc = new AdminCatalog { PetMaxLevel = 4 }; pc.PetExpToNext.AddRange(new uint[] { 20, 28, 36, 0 });
            pc.PetTiers.Add(new AdminCatalog.Entry { Id = 2, Name = "갈색 판다" });
            UiManager m3 = new UiManager { Width = 1280, Height = 720 }; m3.Update(1000);
            AdminWindow pw = new AdminWindow(src, pc); m3.Show(pw); m3.Update(1100);
            pw.Tabs.Selected = 3; pw.Tabs.Changed(3); src.Sent.Clear();
            T.Check(pw.PetLevelSelect.Items[2].Contains("48"), "each pet level item shows its start exp (20+28)");
            FindTile(pw, "갈색 판다").Click(); pw.PetLevelSelect.Pick(2);
            T.Check(pw.Amount.Value == 48 && pw.SelectedLevel == 3, "picking pet level 3 puts its start exp (48) in the amount");
            pw.ApplyButton.Click();
            T.Eq("PetLevel,True,2,3", src.Sent[0], "start exp = level start: 0 exp inside the level");
            pw.Amount.Set(48 + 11); pw.ApplyButton.Click();
            T.Eq("PetLevel,True,2," + (3L | (11L << 16)), src.Sent[1], "extra amount becomes exp inside the level");
            pw.Amount.Set(48 + 999); pw.ApplyButton.Click();
            T.Eq("PetLevel,True,2," + (3L | (35L << 16)), src.Sent[2], "above the level clamps to need-1");
            pw.PetLevelSelect.Pick(3); pw.ApplyButton.Click();
            T.Eq("PetLevel,True,2,4", src.Sent[3], "max pet level has no exp inside it");
            c.Clear(); m3.Draw(c); T.Check(c.HasText("시작 경험치"), "the pet start exp line is drawn");
            m3.Close(pw);

            win.Tabs.Selected = 4; win.Tabs.Changed(4); src.Sent.Clear();
            Find(win, "상점 구매 초기화").Click();
            T.Eq("ShopReset,True,0,0", src.Sent[0], "shop reset");

            src.Connected = false; Find(win, "상점 구매 초기화").Click();
            c.Clear(); m.Draw(c); T.Check(c.HasText("서버에 접속"), "offline message shown");

            AdminCatalog ec = new AdminCatalog(); ec.HeroExpToNext.AddRange(new uint[] { 100, 348, 722 });
            T.Check(ec.StartExp(1) == 0 && ec.StartExp(3) == 448 && ec.ExpToNext(3) == 722 && ec.StartExp(9) == -1, "hero level start exp is the sum of earlier levels");

            // 데이터 표에서 만든 목록: 표의 재화/판다 단계/레벨을 그대로 쓴다
            AdminCatalog cat = new AdminCatalog { PetMaxLevel = 12 };
            cat.Currencies.Add(new AdminCatalog.Entry { Id = 7, Name = "별조각" }); cat.PetTiers.Add(new AdminCatalog.Entry { Id = 4, Name = "달 판다" });
            src.Connected = true;
            AdminWindow w2 = new AdminWindow(src, cat);
            w2.Tabs.Selected = 1; w2.Tabs.Changed(1); src.Sent.Clear(); w2.Amount.Set(100);
            FindTile(w2, "별조각").Click(); Find(w2, "지정").Click();
            T.Eq("Currency,True,7,100", src.Sent[0], "catalog currency id");
            w2.Tabs.Selected = 3; w2.Tabs.Changed(3);
            T.Check(w2.PetLevelSelect.Items.Count == 12, "pet levels stop at the table's max");
            AdminCatalog real = AdminCatalog.From(GameViewer.Core.Data.GameData.Load(Program.Dir("GameData"), 1));
            T.Check(real.Currencies.Count == 3 && real.PetTiers.Count == 5 && real.PetMaxLevel == 30, "catalog built from the data tables");

            // 표에서 레벨별 필요 경험치를 읽는다(영웅 Level, 판다 PetLevel)
            string td = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gv_admin_" + Environment.TickCount);
            System.IO.Directory.CreateDirectory(td);
            System.IO.File.WriteAllText(System.IO.Path.Combine(td, "Level.json"), "{\"Level\":[{\"Level\":1,\"ExpToNext\":100,\"StatPercent\":100},{\"Level\":2,\"ExpToNext\":348,\"StatPercent\":106},{\"Level\":3,\"ExpToNext\":0,\"StatPercent\":112}]}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(td, "PetLevel.json"), "{\"PetLevel\":[{\"Level\":1,\"ExpToNext\":20,\"StatPercent\":100,\"BonusPermille\":33},{\"Level\":2,\"ExpToNext\":28,\"StatPercent\":107,\"BonusPermille\":67},{\"Level\":3,\"ExpToNext\":0,\"StatPercent\":114,\"BonusPermille\":100}]}");
            try
            {
                AdminCatalog tc = AdminCatalog.From(GameViewer.Core.Data.GameData.Load(td, 1));
                T.Check(tc.HeroMaxLevel == 3 && tc.StartExp(3) == 448 && tc.PetMaxLevel == 3 && tc.PetStartExp(3) == 48 && tc.PetExpToNextOf(2) == 28, "per-level exp tables are read from Level and PetLevel");
            }
            finally { try { System.IO.Directory.Delete(td, true); } catch (Exception) { } }

            foreach (AdminWindow aw in new AdminWindow[] { win, w2 })
            {
                UiRect wr = aw.AbsBounds; bool inside = true;
                foreach (UiWidget w in aw.Children) { UiRect r2 = w.AbsBounds; if (r2.X < wr.X || r2.Y < wr.Y || r2.Right > wr.Right + 0.5f || r2.Bottom > wr.Bottom + 0.5f) inside = false; }
                T.Check(inside, "admin window children stay inside");
            }
        }
    }
}
