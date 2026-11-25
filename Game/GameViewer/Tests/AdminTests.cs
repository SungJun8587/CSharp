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
            public readonly List<string> Mails = new List<string>();
            public string Result(out bool ok) { ok = true; return ""; }
            public bool SendMail(MailKind kind, byte days, string title, string body, IList<KeyValuePair<uint, uint>> rewards) { if (!Connected) return false; Mails.Add(kind + "," + days + "," + title + "," + MailText.Rewards(kind, rewards)); return true; }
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
            T.Check(win.ApplyButton.Enabled && win.ApplyButton.Visible && win.ApplyButton.Style == UiButtonStyle.Primary && win.LevelSelect.SelectedText == null, "apply is always gold (clickable)");
            src.Sent.Clear(); win.ApplyButton.Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("레벨을 먼저"), "apply without a level sends nothing and says why");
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
            win.Tabs.Selected = 4; win.Tabs.Changed(4);
            T.Check(!win.ApplyButton.Visible && !win.AddButton.Visible && win.Amount.Min == 0 && win.Amount.Value == 0, "other tabs: no apply or add/set button, amount back to non-negative");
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
            T.Check(win.AddButton.Visible && win.SetButton.Visible && !win.ApplyButton.Visible && win.AddButton.Enabled && win.SetButton.Enabled && win.AddButton.Style == UiButtonStyle.Primary && win.SetButton.Style == UiButtonStyle.Primary, "currency add/set sit by the amount box and are always gold");
            src.Sent.Clear(); win.AddButton.Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("재화를 먼저"), "add without a currency sends nothing and says why");
            T.Check(Find(win, "빼기") == null && Find(win, "더하기") == win.AddButton && Find(win, "지정") == win.SetButton, "no separate subtract button");
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("더하기: 지금 재화에") && c.HasText("지정: 지금 재화 무관하게"), "the help explains add and set");
            win.AddButton.Click();
            T.Eq(0, src.Sent.Count, "no request without a chosen currency");
            FindTile(win, "골드").Click();
            T.Check(win.AddButton.Enabled && win.SetButton.Enabled && FindTile(win, "골드").Selected && !FindTile(win, "블루 다이아").Selected, "choosing a currency turns the actions on");
            win.AddButton.Click(); win.Amount.Set(-100); win.AddButton.Click(); win.Amount.Set(100); win.SetButton.Click();
            T.Check(src.Sent.Count == 3 && src.Sent[0] == "Currency,False,1,100" && src.Sent[1] == "Currency,False,1,-100" && src.Sent[2] == "Currency,True,1,100", "add (a negative amount subtracts) and set");
            win.Amount.Set(-5); win.SetButton.Click();
            T.Check(src.Sent.Count == 3 && win.Note.Contains("지정은 0 이상"), "set refuses a negative amount");
            win.Amount.Set(100);
            FindTile(win, "블루 다이아").Click(); win.AddButton.Click();
            T.Eq("Currency,False,2,100", src.Sent[3], "blue diamond");
            FindTile(win, "레드 다이아").Click(); win.AddButton.Click();
            T.Eq("Currency,False,3,100", src.Sent[4], "red diamond");
            T.Check(!FindTile(win, "블루 다이아").Selected && win.SelectedCurrency == 3, "one currency at a time");

            Find(win, "+1,000").Click();
            T.Eq(1100L, win.Amount.Value, "amount step up");
            win.Amount.Set(win.Amount.Max - 5); Find(win, "+10,000").Click();
            T.Check(win.Amount.Value == win.Amount.Max, "amount clamps at max");
            Find(win, "0").Click(); T.Eq(0L, win.Amount.Value, "reset amount");
            for (int i = 0; i < 5; ++i) Find(win, "−1,000").Click();
            T.Eq(-5000L, win.Amount.Value, "currency amount may go negative (add then subtracts)");
            win.Amount.Reset(); T.Eq(0L, win.Amount.Value, "reset goes back to 0");

            // 아이템: 분류 단추(전체/장비/소모품/재료/기타)로 목록을 좁히고, 고르기 상자에서 고르면 ID 칸이 바뀐다. 실행은 값/수량 옆 [더하기] [지정]
            win.Tabs.Selected = 2; win.Tabs.Changed(2); win.Amount.Set(7); src.Sent.Clear();
            T.Check(win.ItemKindIndex == 0 && FindTile(win, "전체").Selected && win.ItemSelect.Items.Count == 15 && win.AddButton.Visible && win.AddButton.Enabled, "item tab: all kinds listed, add/set are on");
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("장비") && c.HasText("소모품") && c.HasText("재료") && c.HasText("기타") && c.HasText("더하기: 지금 수량에") && c.HasText("아이템 ID"), "kind buttons and the help are drawn");
            FindTile(win, "장비").Click();
            T.Check(win.ItemKindIndex == 1 && FindTile(win, "장비").Selected && !FindTile(win, "전체").Selected && win.ItemSelect.Items.Count == 4 && win.ItemSelect.Items[0].Contains("수련자의 검"), "the equipment kind lists only equipment");
            win.ItemSelect.Pick(1);
            T.Eq(2002L, win.ItemId.Value, "picking an item puts its id in the id box");
            win.AddButton.Click(); win.Amount.Set(-3); win.AddButton.Click(); win.Amount.Set(5); win.SetButton.Click();
            T.Check(src.Sent.Count == 3 && src.Sent[0] == "Item,False,2002,7" && src.Sent[1] == "Item,False,2002,-3" && src.Sent[2] == "Item,True,2002,5", "item add (negative subtracts) and set");
            win.Amount.Set(-1); win.SetButton.Click();
            T.Check(src.Sent.Count == 3, "item set refuses a negative amount");
            FindTile(win, "소모품").Click();
            T.Check(win.ItemSelect.Items.Count == 5 && win.ItemSelect.Selected == -1, "consumables list five items; the equipment pick is not in it");
            FindTile(win, "전체").Click();
            T.Check(win.ItemSelect.Selected >= 0 && win.ItemSelect.SelectedText.Contains("숲 수호자의 활"), "going back to all keeps the item the id box points at");
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("선택: 숲 수호자의 활") && c.HasText("장비"), "the chosen item is described");
            win.ItemId.Set(424242); c.Clear(); m.Draw(c);
            T.Check(c.HasText("목록에 없는 아이템"), "an id outside the list is allowed and explained");

            // 판다: 단계 아이콘 5개, 모드(레벨 지정/경험치), 레벨 고르기 상자(1~30). 단계를 골라야 적용이 켜지고, 적용은 값/수량 옆에 있다
            win.Tabs.Selected = 3; win.Tabs.Changed(3); src.Sent.Clear(); win.Amount.Set(9);
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("아기 판다") && c.HasText("갈색 판다") && c.HasText("푸른 판다") && c.HasText("분홍 판다") && c.HasText("황금 판다"), "every pet tier is shown");
            T.Check(win.PetLevelSelect.Items.Count == 30 && win.PetKind == 1 && FindTile(win, "경험치") != null && FindTile(win, "레벨 지정") != null, "pet level select lists 1..30, level mode first");
            T.Check(Find(win, "지급").Enabled && win.ApplyButton.Enabled && win.ApplyButton.Visible, "pet actions stay gold before a tier is chosen");
            src.Sent.Clear(); ((UiButton)Find(win, "지급")).Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("단계를 먼저"), "give without a tier sends nothing and says why");
            FindTile(win, "갈색 판다").Click();
            src.Sent.Clear(); win.ApplyButton.Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("레벨을 먼저"), "apply with a tier but no level waits for a level");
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
            T.Check(real.Items.Count >= 6 && real.Items[0].Id == 1001 && real.Items[0].Name == "체력 물약" && real.Items[0].Kind == ItemKind.Consumable, "item list built from the consumable and shop tables");
            T.Check(AdminCatalog.KindById(2001) == ItemKind.Equip && AdminCatalog.KindById(3999) == ItemKind.Material && AdminCatalog.KindById(77) == ItemKind.Etc, "kind by id range");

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

        /// <summary>값/수량 칸에 키보드로 직접 입력한다: 칸을 눌러 시작, 숫자/지우기/−, Enter 확정, Esc 취소, 밖을 누르면 끝, 입력 중 키는 게임으로 새지 않는다.</summary>
        public static void AmountTyping()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminWindow win = new AdminWindow(src);
            m.Show(win); m.Update(1100);
            UiNumberField f = win.Amount;
            Action click = delegate { UiRect b = f.AbsBounds; float x = b.X + 160, y = b.Y + 10; m.PointerDown(x, y, 0); m.PointerUp(x, y, 0); m.Update(1200); };

            T.Check(!f.Editing && !m.KeyDown(53), "not editing: digit keys are not taken");
            f.Set(100); click();
            T.Check(f.Editing, "clicking the value box starts typing");
            T.Check(m.KeyDown(53) && f.Value == 5, "first digit replaces the whole value (select-all)");
            m.KeyDown(48); m.KeyDown(100);                                              // 0, 숫자패드 4
            T.Check(f.Value == 504 && f.Editing, "digits append (number pad too)");
            T.Check(m.KeyDown(189) && f.Value == 504, "minus is ignored where negatives are not allowed");
            m.KeyDown(8);
            T.Check(f.Value == 50, "backspace removes the last digit");
            T.Check(m.KeyDown(77) && f.Editing, "other keys are swallowed while typing (no game hotkeys)");
            m.KeyDown(13);
            T.Check(!f.Editing && f.Value == 50, "enter confirms");

            // 지우고 0 으로, 앞의 0 은 없앤다
            click(); m.KeyDown(48); m.KeyDown(48); m.KeyDown(55);
            T.Check(f.Value == 7, "leading zeros do not stack");
            m.KeyDown(46);
            T.Check(f.Value == 0 && f.EditText == "", "delete clears the box");
            m.KeyDown(27);
            T.Check(!f.Editing && f.Value == 50, "esc cancels and restores the value");
            T.Check(m.IsOpen(AdminWindow.WindowId), "esc while typing does not close the window");

            // 범위: 자리 수 제한과 최대값
            click();
            for (int i = 0; i < 12; ++i) m.KeyDown(57);
            T.Check(f.Value == 2000000000L, "too large is clamped to the maximum");
            T.Check(f.EditText.Replace(",", "").Length <= UiNumberField.MaxDigits, "at most ten digits");
            m.KeyDown(13);

            // 입력한 글이 보인다(쉼표 포함)
            click(); m.KeyDown(49); m.KeyDown(50); m.KeyDown(51); m.KeyDown(52);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(f.Value == 1234 && c.HasText("1,234"), "typed value is shown with thousands separators");

            // 증감 단추는 입력을 끝내고 값에 더한다
            ((UiButton)f.Children[3]).Click();
            T.Check(!f.Editing && f.Value == 1244, "a step button ends typing and adds to the typed value");

            // 창 안의 다른 곳을 누르면 입력이 확정되어 끝난다
            click(); m.KeyDown(56);
            T.Check(f.Editing && f.Value == 8, "typing again");
            UiRect wr = win.AbsBounds; m.PointerDown(wr.X + 30, wr.Y + 6, 0); m.Update(1250); m.PointerUp(wr.X + 30, wr.Y + 6, 0); m.Update(1300);          // 누르는 동안 한 프레임 이상 지난다
            T.Check(!f.Editing && f.Value == 8, "pressing elsewhere in the window confirms and ends typing");

            // 게임 화면을 눌러도 끝난다
            click(); m.KeyDown(57);
            UiNumberField.BlurAll(); m.Update(1400);
            T.Check(!f.Editing && f.Value == 9, "a click on the game ends typing");

            // 음수가 허용되는 탭(재화): − 키로 부호를 바꾼다
            win.Tabs.Selected = 1; win.Tabs.Changed(1); m.Update(1500);
            T.Check(f.Min < 0 && !f.Editing, "currency tab allows negatives");
            click(); m.KeyDown(189); m.KeyDown(53);
            T.Check(f.Value == -5 && f.EditText == "-5", "minus then digit makes a negative value");
            m.KeyDown(109);
            T.Check(f.Value == 5, "minus again flips the sign back");
            m.KeyDown(13);

            // 아이템 ID 칸도 같은 위젯이라 직접 입력된다
            win.Tabs.Selected = 2; win.Tabs.Changed(2); m.Update(1600);
            UiNumberField idf = FindNumberField(win, "아이템 ID");
            T.Check(idf != null, "item id field exists");
            UiRect ib = idf.AbsBounds; m.PointerDown(ib.X + 160, ib.Y + 10, 0); m.PointerUp(ib.X + 160, ib.Y + 10, 0); m.Update(1700);
            m.KeyDown(49); m.KeyDown(48); m.KeyDown(48); m.KeyDown(50);
            T.Check(idf.Editing && idf.Value == 1002, "the item id box takes typed digits too");
            m.KeyDown(13);
            T.Check(!idf.Editing && idf.Value == 1002, "confirmed");
        }

        static UiNumberField FindNumberField(UiWidget root, string title)
        {
            foreach (UiWidget w in root.Children)
            {
                UiNumberField f = w as UiNumberField;
                if (f != null && w.Visible && f.AbsBounds.W > 0 && f.TitleOf == title) return f;
                UiNumberField d = FindNumberField(w, title);
                if (d != null) return d;
            }
            return null;
        }

        /// <summary>창을 다시 열면(새로 만들면) 첫 탭(영웅) 기준으로 단추가 보여야 한다: [적용]만 보이고 [더하기] [지정] [추가] 는 숨는다.</summary>
        public static void ReopenState()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            m.Register(AdminWindow.WindowId, () => new AdminWindow(src));
            AdminWindow win = (AdminWindow)m.Open(AdminWindow.WindowId); m.Update(1100);
            T.Check(win.Tabs.Selected == 0 && win.ApplyButton.Visible && !win.AddButton.Visible && !win.SetButton.Visible && !win.MailAddButton.Visible, "a new window starts on the hero tab with only [apply]");
            T.Check(Math.Abs(win.Amount.Bounds.Y - 414f) < 0.5f, "amount row is at the bottom on the hero tab");
            for (int tab = 1; tab <= 5; ++tab)
            {
                win.Tabs.Selected = tab; win.Tabs.Changed(tab); m.Update(1200 + tab);
                bool cs = tab == 1 || tab == 2;
                T.Check(win.AddButton.Visible == cs && win.SetButton.Visible == cs && win.ApplyButton.Visible == (tab == 3) && win.MailAddButton.Visible == (tab == 5), "buttons for tab " + tab);
                m.Close(AdminWindow.WindowId); m.Update(1300 + tab);                      // 이 탭에서 닫았다가 다시 연다
                win = (AdminWindow)m.Open(AdminWindow.WindowId); m.Update(1400 + tab);
                T.Check(win.Tabs.Selected == 0 && win.ApplyButton.Visible && !win.AddButton.Visible && !win.SetButton.Visible && !win.MailAddButton.Visible && Math.Abs(win.Amount.Bounds.Y - 414f) < 0.5f, "reopened after tab " + tab + ": hero tab state again");
            }
        }

        public static void MailTab()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminWindow win = new AdminWindow(src);
            m.Show(win); m.Update(1100);
            win.Tabs.Selected = 5; win.Tabs.Changed(5); m.Update(1200);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("우편") && c.HasText("단품 우편") && c.HasText("패키지 우편") && c.HasText("수령 기한") && c.HasText("30일")
                && c.HasText("제목") && c.HasText("[시험] 테스트 우편") && c.HasText("보내기") && c.HasText("추가") && c.HasText("비우기") && c.HasText("담은 보상 0/8") && c.HasText("(비어 있음)"), "mail tab is drawn");
            T.Check(win.MailAddButton.Visible && !win.MailAddButton.Enabled && win.MailSendButton.Enabled && win.MailSendButton.Style == UiButtonStyle.Primary && !win.MailClearButton.Enabled && !win.AddButton.Visible && !win.SetButton.Visible && !win.ApplyButton.Visible, "mail tab: send is always gold, add/clear wait for a reward");
            src.Mails.Clear(); win.MailSendButton.Click();
            T.Check(src.Mails.Count == 0 && win.Note.Contains("보상을 먼저"), "send without rewards sends nothing and says why");
            T.Check(win.MailKindSel == MailKind.Item && win.MailDays == 30 && win.MailDaySelect.Selected == 3 && win.MailDaySelect.Items.Count == 5 && win.MailDaySelect.Items[0] == "7일" && win.MailDaySelect.Items[4] == "무제한" && FindTile(win, "단품 우편").Selected && !FindTile(win, "패키지 우편").Selected && win.Amount.Min == 0, "defaults: item mail, 30 days, amount not negative");

            // 배치: 값/수량 칸은 보상 고르기 아래 + 담은 보상 위, 수령 기한 상자는 보내기 바로 위(다른 탭은 값/수량 칸이 아래쪽)
            UiRect ar = win.Amount.AbsBounds, pr0 = win.MailPickSelect.AbsBounds, lb = win.MailList.AbsBounds, dr = win.MailDaySelect.AbsBounds, sr = win.MailSendButton.AbsBounds;
            T.Check(ar.Y >= pr0.Bottom && win.MailAddButton.AbsBounds.Y >= pr0.Bottom - 1 && win.MailAddButton.AbsBounds.Bottom <= lb.Y && ar.Bottom <= win.MailClearButton.AbsBounds.Y && win.MailClearButton.AbsBounds.Bottom <= lb.Y, "mail tab: amount row sits between the reward box and the reward list");
            T.Check(dr.Y >= lb.Bottom && dr.Bottom <= sr.Y && sr.Y - dr.Bottom < 16, "deadline box sits right above the send button");
            T.Check(win.Amount.AbsBounds.Y > 0 && c.HasText("값 / 수량"), "amount row is still drawn");

            // 단품: 아이템과 수량을 담는다(같은 아이템은 합친다)
            T.Check(win.MailPickSelect.Items.Count == 15 && win.MailPickSelect.Items[0].StartsWith("1001") && win.MailPickSelect.Items[1].StartsWith("1002"), "item list is the catalog");
            win.MailPickSelect.Pick(0); win.Amount.Set(7);
            T.Check(win.MailAddButton.Enabled, "add turns on once a reward is picked");
            win.MailAddButton.Click(); win.Amount.Set(5); win.MailAddButton.Click();
            T.Check(win.MailRewards.Count == 1 && win.MailRewards[0].Key == 1001 && win.MailRewards[0].Value == 12, "same item merges its quantity");
            win.MailPickSelect.Pick(1); win.Amount.Set(3); win.MailAddButton.Click();
            c.Clear(); m.Draw(c);
            T.Check(win.MailRewards.Count == 2 && c.HasText("담은 보상 2/8") && c.HasText("1001   ") && c.HasText("12개") && c.HasText("1002   ") && c.HasText("3개") && win.MailList.Items.Count == 2 && win.MailSendButton.Enabled && win.MailClearButton.Enabled && !win.MailDeleteButton.Enabled, "rewards are listed as number, name and count");
            T.Check(win.MailList.Items[0].StartsWith("1001   ") && win.MailList.Items[0].Length > 8 && !win.MailList.Items[0].Contains("알 수 없음") && win.MailList.Right[0] == "12개", "list row: item number, item name, count");
            win.Amount.Set(0); win.MailAddButton.Click();
            T.Check(win.MailRewards.Count == 2 && win.Note.Contains("1 이상"), "quantity must be at least 1");

            win.MailDaySelect.Pick(0);
            T.Eq(7, (int)win.MailDays, "picking 7일 in the deadline box");
            win.MailTitleSelect.Pick(1);
            win.MailSendButton.Click();
            T.Check(src.Mails.Count == 1 && src.Mails[0] == "Item,7,[운영] 점검 보상,1001,12;1002,3", "item mail is sent with the chosen days, title and rewards");
            win.MailDaySelect.Pick(4);
            T.Eq(0, (int)win.MailDays, "unlimited is 0 days");
            win.MailSendButton.Click();
            T.Check(src.Mails.Count == 2 && src.Mails[1].StartsWith("Item,0,"), "unlimited mail is sent");

            // 종류를 바꾸면 담은 보상이 비워지고 목록이 패키지가 된다
            FindTile(win, "패키지 우편").Click();
            T.Check(win.MailKindSel == MailKind.Package && win.MailRewards.Count == 0 && win.MailSendButton.Enabled && win.MailPickSelect.Items.Count == 3 && win.MailPickSelect.Items[0].Contains("모험가 시작 패키지") && !win.MailAddButton.Enabled, "switching kind clears the rewards and lists packages");
            win.MailPickSelect.Pick(0); win.MailAddButton.Click(); win.MailAddButton.Click();
            T.Check(win.MailRewards.Count == 1 && win.Note.Contains("이미 담은"), "a package is added once");
            win.MailPickSelect.Pick(1); win.MailAddButton.Click();
            c.Clear(); m.Draw(c);
            T.Check(win.MailRewards.Count == 2 && c.HasText("담은 보상 2/8") && win.MailList.Items.Count == 2 && win.MailList.Right[0] == "", "packages are listed by number and name without a count");
            win.MailSendButton.Click();
            T.Check(src.Mails.Count == 3 && src.Mails[2] == "Package,0,[운영] 점검 보상,1;2", "package mail is sent");
            win.MailClearButton.Click();
            T.Check(win.MailRewards.Count == 0 && win.MailSendButton.Enabled, "clear empties the rewards (send stays gold)");

            // 목록에서 줄을 골라 지운다(여러 줄 선택). 줄을 누르면 켜지고 다시 누르면 꺼진다
            FindTile(win, "단품 우편").Click(); win.Amount.Set(2);
            for (int i = 0; i < 4; ++i) { win.MailPickSelect.Pick(i); win.MailAddButton.Click(); }
            UiRect lr = win.MailList.AbsBounds; float ry = lr.Y + 2 + UiListBox.RowH * 1.5f;
            win.MailList.OnPointerDown(lr.X + 20, ry, 0); win.MailList.OnPointerUp(lr.X + 20, ry, 0);
            T.Check(win.MailList.IsSelected(1) && win.MailList.SelectedCount == 1 && win.MailDeleteButton.Enabled, "a click selects a row and turns on delete");
            win.MailList.OnPointerDown(lr.X + 20, ry, 0); win.MailList.OnPointerUp(lr.X + 20, ry, 0);
            T.Check(win.MailList.SelectedCount == 0 && !win.MailDeleteButton.Enabled, "a second click deselects it");
            win.MailList.Toggle(0); win.MailList.Toggle(2);
            win.MailDeleteButton.Click();
            T.Check(win.MailRewards.Count == 2 && win.MailRewards[0].Key == 1002 && win.MailRewards[1].Key == 1004 && win.MailList.Items.Count == 2 && win.MailList.SelectedCount == 0 && !win.MailDeleteButton.Enabled && win.Note.Contains("2개"), "delete removes every selected reward");
            win.MailList.Toggle(0); win.MailClearButton.Click();
            T.Check(win.MailRewards.Count == 0 && win.MailList.Items.Count == 0 && win.MailList.SelectedCount == 0, "clear empties the list and the selection");

            // 보상은 8개까지
            FindTile(win, "단품 우편").Click(); win.Amount.Set(1);
            for (int i = 0; i < 9; ++i) { win.MailPickSelect.Pick(i); win.MailAddButton.Click(); }
            T.Check(win.MailRewards.Count == 8 && !win.MailAddButton.Enabled, "at most eight rewards");

            // 접속이 없으면 보내지 못한다
            src.Connected = false; win.MailSendButton.Click();
            T.Check(src.Mails.Count == 3 && win.Note.Contains("접속"), "not sent without a connection");

            // 다른 탭으로 가면 [추가] 가 사라진다
            win.Tabs.Selected = 1; win.Tabs.Changed(1);
            T.Check(!win.MailAddButton.Visible && win.AddButton.Visible, "leaving the mail tab hides its add button");
            T.Check(win.Amount.AbsBounds.Y > ar.Y + 150, "other tabs keep the amount row at the bottom");
            win.Tabs.Selected = 5; win.Tabs.Changed(5);
            T.Check(Math.Abs(win.Amount.AbsBounds.Y - ar.Y) < 0.5f, "coming back to the mail tab moves the amount row up again");
        }
    }
}
