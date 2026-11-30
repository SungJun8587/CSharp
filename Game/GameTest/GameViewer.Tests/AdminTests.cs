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
            public readonly List<CombatSimInput> Sims = new List<CombatSimInput>();
            public ZcCombatSimRes SimReply; public int SimSeq;
            public bool SendCombatSim(CombatSimInput q) { if (!Connected) return false; Sims.Add(q); return true; }
            public ZcCombatSimRes CombatSim(out int seq) { seq = SimSeq; return SimReply; }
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

        static AdminCatalog RankCatalog()
        {
            AdminCatalog c = AdminCatalog.Default();
            c.Ranks.Add(new AdminCatalog.RankEntry { Id = 0, Name = "훈련병", MinLevel = 1, Merit = 0 });
            c.Ranks.Add(new AdminCatalog.RankEntry { Id = 1, Name = "이병", MinLevel = 1, Merit = 0 });
            c.Ranks.Add(new AdminCatalog.RankEntry { Id = 2, Name = "일병", MinLevel = 5, Merit = 100 });
            return c;
        }

        /// <summary>패킷 값 고정: 계급/공적치 관리 코드, 전투력 시험 패킷(서버 CombatSimTests 와 같은 레이아웃).</summary>
        public static void SimPackets()
        {
            T.Check((int)AdminOp.Rank == 9 && (int)AdminOp.Merit == 10 && (int)AdminOp.Equip == 11 && (int)AdminOp.EquipGive == 12, "rank/merit/equip/equip-give op codes");
            byte[] q = ZcCombatSimReq.ToBytes(new CombatSimInput { UseCurrent = false, Level = 33, PetTier = 4, PetLevel = 7, Rank = 12, SkillCount = 5, Weights = new double[] { 1.5, 2.25, 3, 0.5, 2, 40 }, Equip = new uint[] { 1, 2, 3, 4, 5 }, AccKind = 5, AccTier = 6 });
            T.Check(q.Length == 76 && BitConverter.ToUInt16(q, 0) == 76 && BitConverter.ToUInt16(q, 2) == 2071 && q[4] == 2 && q[5] == 4 && q[6] == 12 && BitConverter.ToUInt32(q, 8) == 33
                && BitConverter.ToUInt32(q, 12) == 7 && BitConverter.ToUInt32(q, 16) == 5 && BitConverter.ToDouble(q, 20) == 1.5 && BitConverter.ToDouble(q, 28) == 2.25 && BitConverter.ToDouble(q, 60) == 40
                && q[68] == 1 && q[69] == 2 && q[70] == 3 && q[71] == 4 && q[72] == 5 && q[73] == 5 && q[74] == 6, "sim request layout");
            byte[] cur = ZcCombatSimReq.ToBytes(new CombatSimInput { UseCurrent = true });
            T.Check(cur[4] == 1 && BitConverter.ToDouble(cur, 20) == 0, "use-current request: flag 1, no weights flag");

            // 서버 Write 와 같은 바이트 배치로 만든 결과를 읽는다
            byte[] b = new byte[ZcCombatSimRes.Size];
            BitConverter.GetBytes((ushort)b.Length).CopyTo(b, 0); BitConverter.GetBytes((ushort)2072).CopyTo(b, 2);
            b[4] = 0; b[5] = 2; b[6] = 9;
            BitConverter.GetBytes(40u).CopyTo(b, 8); BitConverter.GetBytes(11u).CopyTo(b, 12); BitConverter.GetBytes(6u).CopyTo(b, 16); BitConverter.GetBytes(800u).CopyTo(b, 20);
            BitConverter.GetBytes(3).CopyTo(b, 24); BitConverter.GetBytes(4).CopyTo(b, 28);
            for (int i = 0; i < 20; ++i) BitConverter.GetBytes(i + 1).CopyTo(b, 32 + i * 4);                 // 단계 5 x 4 값: 1..20
            for (int i = 0; i < 6; ++i) BitConverter.GetBytes(10.0 + i).CopyTo(b, 112 + i * 8);             // 가중치
            for (int i = 0; i < 6; ++i) BitConverter.GetBytes(100.0 + i).CopyTo(b, 160 + i * 8);            // 시험 항목
            BitConverter.GetBytes(621u).CopyTo(b, 208);
            for (int i = 0; i < 6; ++i) BitConverter.GetBytes(200.0 + i).CopyTo(b, 212 + i * 8);            // 지금 항목
            BitConverter.GetBytes(1215u).CopyTo(b, 260);
            for (int i = 0; i < 5; ++i) b[264 + i] = (byte)(6 - i);                                         // 쓴 장비 단계
            b[269] = 4; b[270] = 3;                                                                         // 쓴 장신구 종류/단계
            ZcCombatSimRes r = ZcCombatSimRes.Parse(b);
            T.Check(r.Result == 0 && r.PetTier == 2 && r.Rank == 9 && r.Level == 40 && r.PetLevel == 11 && r.SkillCount == 6 && r.AttackIntervalMs == 800 && r.HpRegen == 3 && r.MpRegen == 4, "sim result inputs");
            T.Check(r.Base.MaxHp == 1 && r.Base.MaxMp == 4 && r.Scaled.MaxHp == 5 && r.WithPet.Defense == 11 && r.WithEquip.Attack == 14 && r.Final.MaxMp == 20, "sim result stages");
            T.Check(r.Equip[0] == 6 && r.Equip[4] == 2 && r.AccKind == 4 && r.AccTier == 3, "sim result echoes the equipment and accessory it used");
            T.Check(r.Weights[0] == 10 && r.Weights[5] == 15 && r.Simulated.Terms[0] == 100 && r.Simulated.Terms[5] == 105 && r.Simulated.Total == 621 && r.Current.Terms[2] == 202 && r.Current.Total == 1215, "sim result weights and terms");
            bool bad = false; try { ZcCombatSimRes.Parse(new byte[247]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short sim result rejected");

            GameViewer.Core.World.WorldModel w = WorldTests.NewWorld();
            w.Apply(Pk.F(b), 10);
            T.Check(w.CombatSimSeq == 1 && w.LastCombatSim != null && w.LastCombatSim.Level == 40, "world stores the sim result");
            w.Clear(); T.Check(w.CombatSimSeq == 0 && w.LastCombatSim == null, "clear forgets the sim result");
        }

        /// <summary>영웅 탭의 계급/공적치 모드.</summary>
        public static void RankMerit()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminWindow win = new AdminWindow(src, RankCatalog());
            m.Show(win); m.Update(1100);

            FindTile(win, "계급").Click();
            T.Check(win.HeroKind == 3 && win.RankSelect.Visible && !win.LevelSelect.Visible && win.RankSelect.Items.Count == 3 && win.MeritAlignTile.Visible && win.AlignMerit, "rank mode: rank select and the merit toggle show, merit align is on");
            T.Check(win.RankSelect.Items[2].Contains("일병") && win.RankSelect.Items[2].Contains("레벨 5") && win.RankSelect.Items[2].Contains("100"), "rank items show name, level and merit");
            T.Check(!win.Amount.Visible && win.ApplyButton.Visible && !win.AddButton.Visible, "rank mode: amount row hidden, only [적용]");
            src.Sent.Clear(); win.ApplyButton.Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("계급을 먼저"), "apply without a rank sends nothing and says why");
            win.RankSelect.Pick(2); win.ApplyButton.Click();
            T.Eq("Rank,True,1,2", src.Sent[0], "apply sets the rank with merit alignment (arg 1)");
            win.MeritAlignTile.Click();
            T.Check(!win.AlignMerit && win.MeritAlignTile.Text.Contains("끔"), "toggle merit alignment off");
            win.RankSelect.Pick(0); win.ApplyButton.Click();
            T.Eq("Rank,True,0,0", src.Sent[1], "demotion works the same, arg 0 when alignment is off");

            FindTile(win, "공적치").Click();
            T.Check(win.HeroKind == 4 && win.Amount.Visible && win.AddButton.Visible && win.SetButton.Visible && !win.ApplyButton.Visible && win.Amount.Min < 0 && !win.RankSelect.Visible, "merit mode: amount with [더하기] [지정]");
            win.Amount.Set(250); win.AddButton.Click();
            T.Eq("Merit,False,0,250", src.Sent[2], "merit add");
            win.Amount.Set(-40); win.AddButton.Click();
            T.Eq("Merit,False,0,-40", src.Sent[3], "merit subtract");
            win.Amount.Set(500); win.SetButton.Click();
            T.Eq("Merit,True,0,500", src.Sent[4], "merit set");
            win.Amount.Set(-5); win.SetButton.Click();
            T.Eq(5, src.Sent.Count, "set rejects a negative value");

            T.Check(win.HeroKind == 4 && !win.LevelSelect.Visible && !win.RankSelect.Visible, "merit mode shows neither the level select nor the rank select");
            FindTile(win, "경험치").Click();
            T.Check(win.HeroKind == 2 && !win.LevelSelect.Visible, "exp mode hides the level select too");
            FindTile(win, "레벨 지정").Click();
            T.Check(win.HeroKind == 1 && win.LevelSelect.Visible && !win.RankSelect.Visible && !win.MeritAlignTile.Visible && win.Amount.Visible, "back to level mode restores the level select and amount");

            AdminWindow none = new AdminWindow(src);
            m.Show(none); m.Update(1200);
            FindTile(none, "계급").Click();
            T.Check(none.RankSelect.Items.Count == 0 && none.RankSelect.Placeholder.Contains("없습니다"), "no rank table: the select is empty and says so");
        }

        static ZcCombatSimRes SimReply(uint level, byte tier, uint petLevel, byte rank, uint skills, double[] weights, uint simTotal, uint curTotal)
        {
            ZcCombatSimRes r = new ZcCombatSimRes { Level = level, PetTier = tier, PetLevel = petLevel, Rank = rank, SkillCount = skills };
            for (int i = 0; i < 6; ++i) { r.Weights[i] = weights[i]; r.Simulated.Terms[i] = 10 * (i + 1); r.Current.Terms[i] = 5 * (i + 1); }
            r.Simulated.Total = simTotal; r.Current.Total = curTotal;
            r.Final.MaxHp = 123; r.Final.Attack = 45; r.Final.Defense = 6; r.Final.MaxMp = 7;
            return r;
        }

        /// <summary>전투력 탭의 장비/장신구 가정: 현재 입은 것으로 채우고, 부위별 단계/장신구 종류/단계를 고르면 그 입력으로 요청한다(단계 0 이면 장신구 종류는 0 으로 보낸다).</summary>
        public static void CombatTabWhatIf()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminCatalog cat = RankCatalog();
            cat.Accessories.Set(0, 1, new GameViewer.Core.Logic.AccessoryBonus { Attack = 20 });
            cat.Accessories.Set(5, 2, new GameViewer.Core.Logic.AccessoryBonus { Speed = 50 });
            AdminWindow win = new AdminWindow(src, cat);
            m.Show(win); m.Update(1100);
            win.Tabs.Selected = 6; win.Tabs.Changed(6);

            ZcCombatSimRes rep = SimReply(40, 2, 11, 2, 6, new double[] { 10, 5, 1, 0.5, 2, 20 }, 777, 777);
            rep.Equip[0] = 3; rep.Equip[3] = 6; rep.AccKind = 5; rep.AccTier = 2;
            rep.WithEquip.Attack = 99;
            src.SimReply = rep; src.SimSeq = 1;
            win.SimTick(2000);
            T.Check(win.SimValue(11) == 3 && win.SimValue(12) == 0 && win.SimValue(14) == 6 && win.SimValue(16) == 5 && win.SimValue(17) == 2, "the equipment and accessory the hero wears fill the inputs");
            T.Check(win.SimTiles.Count == 18 && win.SimTiles[11].Text == "무기 희귀" && win.SimTiles[12].Text == "갑옷 없음" && win.SimTiles[14].Text == "신발 신화" && win.SimTiles[16].Text == "종류 발찌" && win.SimTiles[17].Text == "장신구 고급", "tiles show the worn tiers by name");
            m.Update(2100); RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("+ 장비·장신구") && c.HasText("99"), "the staged table has the equipment and accessory row");

            win.SimSelect(11);
            T.Check(win.SimBox.Visible && !win.SimField.Visible && win.SimBox.Items.Count == 7 && win.SimBox.Selected == 3, "an equipment slot is picked from none plus the six tiers");
            win.SimBox.Pick(5); win.SimTick(2300);
            T.Check(src.Sims.Count == 2 && !src.Sims[1].UseCurrent && src.Sims[1].Equip[0] == 5 && src.Sims[1].Equip[3] == 6 && src.Sims[1].Equip[1] == 0 && src.Sims[1].AccKind == 5 && src.Sims[1].AccTier == 2, "a picked equipment tier goes out with the other inputs");

            win.SimSelect(16);
            T.Check(win.SimBox.Items.Count == 2 && win.SimBox.Items[0].Contains("반지") && win.SimBox.Items[1].Contains("발찌"), "accessory kinds come from the table (only kinds it has)");
            win.SimBox.Pick(0); win.SimTick(2600);
            T.Check(src.Sims.Count == 3 && src.Sims[2].AccKind == 0 && src.Sims[2].AccTier == 2, "a picked kind goes out");

            win.SimSelect(17); win.SimBox.Pick(0); win.SimTick(2900);
            T.Check(src.Sims.Count == 4 && src.Sims[3].AccTier == 0 && src.Sims[3].AccKind == 0, "tier none sends kind 0 (no accessory)");
            T.Check(win.SimTiles[16].Text == "종류 -" && win.SimTiles[17].Text == "장신구 없음", "tiles show that no accessory is worn");

            // 장신구표가 없으면 종류를 고를 수 없고 단계는 '없음'만 있다
            AdminWindow bare = new AdminWindow(new FakeAdmin(), RankCatalog());
            bare.SimSelect(16); T.Check(bare.SimBox.Items.Count == 0, "no accessory table: no kinds to pick");
            bare.SimSelect(17); T.Check(bare.SimBox.Items.Count == 1, "no accessory table: only 'none' for the tier");
        }

        /// <summary>전투력 탭: 열면 현재 값 요청, 도착한 값으로 입력 칸을 채우고, 편집하면 바뀐 입력만 다시 요청, 가중치는 바뀐 때만 덮어쓰기로 보낸다.</summary>
        /// <summary>관리 도구 창은 크게 열리고, 시험 탭은 최종 전투력 카드와 묶음(기본/판다/가중치/장비/장신구)별 한 줄 단추로 나뉜다.</summary>
        public static void SimLayout()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminWindow win = new AdminWindow(src, RankCatalog());
            m.Show(win); m.Update(1100);
            T.Check(win.Bounds.W == AdminWindow.WinW && win.Bounds.H == AdminWindow.WinH && win.Bounds.W > UiWindowSize.DialogW && win.Bounds.H > 590 && win.Bounds.H <= 720, "the admin window is larger than the dialog tier but still fits a 720p screen");
            win.Tabs.Selected = 6; win.Tabs.Changed(6);
            src.SimReply = SimReply(40, 2, 11, 2, 6, new double[] { 10, 5, 1, 0.5, 2, 20 }, 1234, 1000); src.SimSeq = 1;
            win.SimTick(2000); m.Update(2100);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("최종 전투력 (시험)") && c.HasText("1,234") && c.HasText("1,000") && c.HasText("+234.0"), "the banner shows the tested total, the current total and the difference");
            T.Check(c.HasText("기본") && c.HasText("판다") && c.HasText("가중치") && c.HasText("장비") && c.HasText("장신구"), "the inputs are grouped under category labels");
            IList<UiChoiceTile> t = win.SimTiles;
            T.Check(t.Count == 18 && t[0].Bounds.Y == t[3].Bounds.Y && t[3].Bounds.Y == t[4].Bounds.Y, "level, rank and skill count share the basic row");
            T.Check(t[1].Bounds.Y == t[2].Bounds.Y && t[1].Bounds.Y > t[0].Bounds.Y, "the pet inputs are on their own row below");
            T.Check(t[5].Bounds.Y == t[10].Bounds.Y && t[11].Bounds.Y == t[15].Bounds.Y && t[16].Bounds.Y == t[17].Bounds.Y && t[11].Bounds.Y > t[5].Bounds.Y && t[16].Bounds.Y > t[11].Bounds.Y, "weights, equipment and accessory each take a row");
            bool inside = true; foreach (UiChoiceTile k in t) if (k.Bounds.Right > 528f + 0.5f || k.Bounds.X < 0) inside = false;
            T.Check(inside, "every input button stays inside the page");
        }

        public static void CombatTab()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            FakeAdmin src = new FakeAdmin();
            AdminWindow win = new AdminWindow(src, RankCatalog());
            m.Show(win); m.Update(1100);
            T.Eq(8, win.Tabs.Tabs.Length, "eight tabs");
            T.Eq("시험", win.Tabs.Tabs[6], "the combat power test tab is before the server tab");
            T.Eq("서버 설정", win.Tabs.Tabs[7], "the server settings tab is last");
            T.Eq("아이템", win.Tabs.Tabs[2], "there is no equipment tab; equipment lives under the item tab");

            win.Tabs.Selected = 6; win.Tabs.Changed(6);
            T.Check(src.Sims.Count == 1 && src.Sims[0].UseCurrent && src.Sims[0].Weights == null && win.SimInitPending, "opening the tab asks the server for the hero's current values");
            T.Check(!win.Amount.Visible && !win.ApplyButton.Visible && !win.AddButton.Visible && win.SimBox.Visible, "the shared amount row is hidden, the sim select shows");

            double[] w0 = { 10, 5, 1, 0.5, 2, 20 };
            src.SimReply = SimReply(40, 2, 11, 2, 6, w0, 777, 777); src.SimSeq = 1;
            win.SimTick(2000);
            T.Check(!win.SimInitPending && win.SimValue(0) == 40 && win.SimValue(1) == 2 && win.SimValue(2) == 11 && win.SimValue(3) == 2 && win.SimValue(4) == 6, "defaults are the inputs that made the current power");
            T.Check(win.SimValue(5) == 1000 && win.SimValue(6) == 500 && win.SimValue(7) == 100 && win.SimValue(8) == 50 && win.SimValue(9) == 200 && win.SimValue(10) == 2000, "default weights are the server's (0.01 units)");
            T.Check(win.SimTiles[0].Text.Contains("40") && win.SimTiles[3].Text.Contains("2") && win.SimTiles[5].Text.Contains("10"), "tiles show the values");
            m.Update(2100); RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("777") && c.HasText("합계") && c.HasText("레벨 배율"), "the breakdown table is drawn with the totals");
            T.Eq(1, src.Sims.Count, "no extra request while nothing was edited");

            // 레벨 편집: 바뀐 입력으로 요청(가중치 덮어쓰기 없음)
            win.SimSelect(0);
            T.Check(win.SimBox.Visible && !win.SimField.Visible && win.SimBox.Selected == 39 && win.SimBox.Items[39] == "레벨 40", "level is picked from a select box showing the current value");
            win.SimBox.Pick(24);
            win.SimTick(2300);
            T.Check(src.Sims.Count == 2 && !src.Sims[1].UseCurrent && src.Sims[1].Level == 25 && src.Sims[1].PetTier == 2 && src.Sims[1].PetLevel == 11 && src.Sims[1].Rank == 2 && src.Sims[1].SkillCount == 6 && src.Sims[1].Weights == null, "editing the level re-requests with the edited inputs and no weight override");
            win.SimBox.Pick(25); win.SimTick(2350);
            T.Eq(2, src.Sims.Count, "requests are throttled (200 ms)");
            win.SimTick(2600);
            T.Check(src.Sims.Count == 3 && src.Sims[2].Level == 26, "the throttled edit goes out later");

            // 판다 단계 0 이면 판다 레벨은 0 으로 보낸다
            win.SimSelect(1); win.SimBox.Pick(0); win.SimTick(3000);
            T.Check(src.Sims.Count == 4 && src.Sims[3].PetTier == 0 && src.Sims[3].PetLevel == 0, "pet tier 0 sends pet level 0");

            // 가중치 편집: 바뀐 때만 덮어쓰기
            win.SimSelect(5); T.Check(!win.SimBox.Visible && win.SimField.Visible, "weights keep the number field"); win.SimField.Set(2500); win.SimTick(3300);
            T.Check(src.Sims.Count == 5 && src.Sims[4].Weights != null && src.Sims[4].Weights[0] == 25.0 && src.Sims[4].Weights[1] == 5.0 && src.Sims[4].Weights[5] == 20.0, "a changed weight is sent as an override of all six");
            win.SimField.Set(1000); win.SimTick(3600);
            T.Check(src.Sims.Count == 6 && src.Sims[5].Weights == null, "restoring the server weight drops the override");

            // 결과 갱신
            src.SimReply = SimReply(26, 0, 0, 2, 6, w0, 900, 777); src.SimSeq = 2;
            win.SimTick(3900);
            T.Check(win.SimResult.Simulated.Total == 900 && win.SimValue(0) == 26 && win.SimValue(1) == 0, "later results do not overwrite the user's inputs");

            // 현재 값으로: 다시 영웅의 값으로 되돌린다
            m.Update(4000);
            FindButtonAny(win, "현재 값으로").Click();
            T.Check(src.Sims.Count == 7 && src.Sims[6].UseCurrent && win.SimInitPending, "the reset button asks for the current values again");
            src.SimReply = SimReply(40, 2, 11, 2, 6, w0, 777, 777); src.SimSeq = 3;
            win.SimTick(4200);
            T.Check(win.SimValue(0) == 40 && win.SimValue(1) == 2 && win.SimValue(5) == 1000, "reset restores the hero's values and the server weights");

            // 실패 결과(꺼진 서버)
            src.SimReply = new ZcCombatSimRes { Result = 1 }; src.SimSeq = 4;
            win.SimTick(4400);
            m.Update(4500); c = new RecordingCanvas(); m.Draw(c);
            T.Check(win.SimResult.Result == 1 && c.HasText("관리 명령을 받지 않습니다"), "a Disabled result is shown as text");

            // 아이템 탭의 장비 분류: 부위 슬롯을 고르고 [지급]을 누를 때마다 한 개씩(자동 단계), 단계를 직접 고르면 그 단계, [장착] [해제] (가방 동작은 EquipUiTests.AdminSlots)
            src.Connected = true; src.Sent.Clear();
            win.Tabs.Selected = 2; win.Tabs.Changed(2);
            FindTile(win, "장비").Click();
            T.Check(win.EquipMode && !win.Amount.Visible && !win.ItemSelect.Visible && win.EquipTierBox.Items.Count == 7 && win.EquipTierBox.Selected == 0 && win.EquipSlotSel == 0 && win.EquipSlotAt(0).Selected, "equipment kind: ID/amount hidden, 5 slots, tier select (auto + 6), first slot selected");
            win.EquipGiveButton.Click();
            T.Check(src.Sent.Count == 1 && src.Sent[0] == "EquipGive,True,0,1", "give sends the selected slot and the next tier (1)");
            src.Sent.Clear(); win.EquipWearButton.Click();
            T.Check(src.Sent.Count == 1 && src.Sent[0] == "Equip,True,0,1", "giving also picks the given item, so [wear] right after wears it");
            win.EquipSlotAt(1).Click(); src.Sent.Clear(); win.EquipWearButton.Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("가방에서"), "wear without choosing an item from the bag sends nothing and says why");
            win.EquipSlotAt(3).Click(); win.EquipTierBox.Pick(5); src.Sent.Clear();
            win.EquipGiveButton.Click(); win.EquipOffButton.Click();
            T.Check(src.Sent.Count == 2 && src.Sent[0] == "EquipGive,True,3,5" && src.Sent[1] == "Equip,True,3,0", "boots tier 5: give sends tier 5, off sends tier 0");
            FindTile(win, "소모품").Click();
            T.Check(!win.EquipMode && win.Amount.Visible && win.ItemSelect.Visible, "leaving the equipment kind brings the ID/amount row back");

            // 접속 안 함
            src.Connected = false;
            win.Tabs.Selected = 0; win.Tabs.Changed(0); win.Tabs.Selected = 6; win.Tabs.Changed(6);
            T.Check(!win.SimInitPending && win.Note.Contains("접속"), "not connected: no pending request and a note");
        }

        static UiButton FindButtonAny(UiWidget root, string text)
        {
            foreach (UiWidget w in root.Children)
            {
                UiButton b = w as UiButton; if (b != null && b.Text == text && b.Visible) return b;
                UiButton d = FindButtonAny(w, text); if (d != null) return d;
            }
            return null;
        }

        internal static UiChoiceTile FindTile(UiWidget root, string text)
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
            T.Check(win.ItemKindIndex == 1 && FindTile(win, "장비").Selected && !FindTile(win, "전체").Selected && win.EquipMode && !win.ItemSelect.Visible && !win.AddButton.Visible && !win.SetButton.Visible, "the equipment kind switches to the slot panel (no id box, no add/set)");
            FindTile(win, "전체").Click();
            for (int pi = 0; pi < win.ItemSelect.Items.Count; ++pi) if (win.ItemSelect.Items[pi].Contains("숲 수호자의 활")) { win.ItemSelect.Pick(pi); break; }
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
            T.Check(c.HasText("아기 판다") && c.HasText("초록 판다") && c.HasText("푸른 판다") && c.HasText("보라 판다") && c.HasText("황금 판다"), "every pet tier is shown");
            T.Check(win.PetLevelSelect.Items.Count == 30 && win.PetKind == 1 && FindTile(win, "경험치") != null && FindTile(win, "레벨 지정") != null, "pet level select lists 1..30, level mode first");
            T.Check(Find(win, "지급").Enabled && win.ApplyButton.Enabled && win.ApplyButton.Visible, "pet actions stay gold before a tier is chosen");
            src.Sent.Clear(); ((UiButton)Find(win, "지급")).Click();
            T.Check(src.Sent.Count == 0 && win.Note.Contains("단계를 먼저"), "give without a tier sends nothing and says why");
            FindTile(win, "초록 판다").Click();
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
            pc.PetTiers.Add(new AdminCatalog.Entry { Id = 2, Name = "초록 판다" });
            UiManager m3 = new UiManager { Width = 1280, Height = 720 }; m3.Update(1000);
            AdminWindow pw = new AdminWindow(src, pc); m3.Show(pw); m3.Update(1100);
            pw.Tabs.Selected = 3; pw.Tabs.Changed(3); src.Sent.Clear();
            T.Check(pw.PetLevelSelect.Items[2].Contains("48"), "each pet level item shows its start exp (20+28)");
            FindTile(pw, "초록 판다").Click(); pw.PetLevelSelect.Pick(2);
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
            T.Check(Math.Abs(win.Amount.Bounds.Y - AdminWindow.AmountY) < 0.5f, "amount row is at the bottom on the hero tab");
            for (int tab = 1; tab <= 5; ++tab)
            {
                win.Tabs.Selected = tab; win.Tabs.Changed(tab); m.Update(1200 + tab);
                bool cs = tab == 1 || tab == 2;                                          // 재화, 아이템
                T.Check(win.AddButton.Visible == cs && win.SetButton.Visible == cs && win.ApplyButton.Visible == (tab == 3) && win.MailAddButton.Visible == (tab == 5), "buttons for tab " + tab);
                m.Close(AdminWindow.WindowId); m.Update(1300 + tab);                      // 이 탭에서 닫았다가 다시 연다
                win = (AdminWindow)m.Open(AdminWindow.WindowId); m.Update(1400 + tab);
                T.Check(win.Tabs.Selected == 0 && win.ApplyButton.Visible && !win.AddButton.Visible && !win.SetButton.Visible && !win.MailAddButton.Visible && Math.Abs(win.Amount.Bounds.Y - AdminWindow.AmountY) < 0.5f, "reopened after tab " + tab + ": hero tab state again");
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
            T.Check(win.MailPickSelect.Items.Count == 15 + 3 && win.MailPickSelect.Items[0].StartsWith("1001") && win.MailPickSelect.Items[1].StartsWith("1002"), "item list is the catalog");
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
            // 재화도 같이 담는다(목록의 아이템 뒤: 골드, 블루 다이아, 레드 다이아). 보낸 뒤에도 보상 목록은 그대로 남는다(아이템 2종)
            win.MailPickSelect.Pick(15); win.Amount.Set(5000); win.MailAddButton.Click();
            T.Check(win.MailRewards.Count == 3 && MailEntry.IsCurrencyKey(win.MailRewards[2].Key) && MailEntry.CurrencyOf(win.MailRewards[2].Key) == 1 && win.MailRewards[2].Value == 5000 && win.MailList.Items[2].Contains("골드") && win.MailList.Right[2] == "5,000", "gold can be added as a reward");
            win.Amount.Set(2000000000L); win.MailAddButton.Click();
            T.Check(win.MailRewards[2].Value == 999999999, "currency amount is capped at that currency's maximum");
            win.MailPickSelect.Pick(16); win.Amount.Set(100); win.MailAddButton.Click(); win.MailPickSelect.Pick(17); win.Amount.Set(100); win.MailAddButton.Click();
            T.Check(win.MailRewards.Count == 5 && MailEntry.CurrencyOf(win.MailRewards[3].Key) == 2 && MailEntry.CurrencyOf(win.MailRewards[4].Key) == 3, "blue and red diamonds can be added too");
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
