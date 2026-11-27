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

namespace GameViewer.Tests
{
    /// <summary>장비: 현황 패킷, 월드 모델, 부위 슬롯(장비 창과 관리 창 장비 탭), 장비 이름/색.</summary>
    public static class EquipUiTests
    {
        sealed class FakeAdmin : IUiAdminSource
        {
            public List<string> Sent = new List<string>();
            public bool Send(AdminOp op, bool set, uint arg, long value) { Sent.Add(op + "," + set + "," + arg + "," + value); return true; }
            public string Result(out bool ok) { ok = true; return ""; }
            public bool SendMail(MailKind kind, byte days, string title, string body, IList<KeyValuePair<uint, uint>> rewards) { return true; }
            public bool SendCombatSim(CombatSimInput q) { return true; }
            public ZcCombatSimRes CombatSim(out int seq) { seq = 0; return null; }
        }

        static List<RecordingCanvas.Op> Icons(RecordingCanvas c)
        {
            List<RecordingCanvas.Op> l = new List<RecordingCanvas.Op>();
            foreach (RecordingCanvas.Op o in c.Ops) if (o.K == "icon" && o.Icon == UiIconKind.Equip) l.Add(o);
            return l;
        }

        public static void Packets()
        {
            T.Eq(20, ZcEquipNotify.Size, "equip notify size");
            T.Eq((ushort)2077, ZcEquipNotify.Type, "equip notify type");
            ZcEquipNotify p = new ZcEquipNotify();
            p.Worn[0] = 3; p.Worn[4] = 6; p.Owned[0] = (1 << 3) | (1 << 1); p.Owned[2] = 1 << 5;
            byte[] b = p.ToBytes();
            T.Eq(20, b.Length, "equip notify bytes");
            ZcEquipNotify q = ZcEquipNotify.Parse(b);
            T.Check(q.Worn[0] == 3 && q.Worn[4] == 6 && q.Worn[1] == 0 && q.Owned[0] == 10 && q.Owned[2] == 32, "equip notify round trip");
            T.Check(b[4] == 3 && b[8] == 6 && b[12] == 10 && b[14] == 32, "layout: worn at 4..8, owned at 12..16");
            bool bad = false; try { ZcEquipNotify.Parse(new byte[8]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short equip notify is rejected");
        }

        public static void World()
        {
            WorldModel w = new WorldModel(GameData.Load(Program.Dir("GameData"), 1), 100);
            T.Check(!w.EquipKnown && w.MyEquip[0] == 0, "equip unknown before the server tells");
            ZcEquipNotify p = new ZcEquipNotify();
            p.Worn[1] = 4; p.Owned[1] = (1 << 4) | (1 << 2);
            int seq = w.EquipSeq;
            w.Apply(Pk.F(p.ToBytes()), 100);
            T.Check(w.EquipKnown && w.MyEquip[1] == 4 && w.MyEquipOwned[1] == 20 && w.EquipSeq == seq + 1, "equip notify fills my equipment");
            p.Worn[1] = 0;
            w.Apply(Pk.F(p.ToBytes()), 200);
            T.Check(w.MyEquip[1] == 0 && w.MyEquipOwned[1] == 20, "taking it off keeps it owned");
        }

        public static void Table()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            GameViewer.Core.Logic.EquipBonusTable def = GameViewer.Core.Logic.EquipBonusTable.CreateDefault();
            bool same = true, has = true;
            for (int s = 0; s < 5; ++s)
                for (int t = 1; t <= 6; ++t)
                {
                    GameViewer.Core.Logic.EquipBonus a = d.Equips.Get(s, t), b = def.Get(s, t);
                    has &= d.Equips.Has(s, t) && def.Has(s, t);
                    same &= a.Attack == b.Attack && a.Defense == b.Defense && a.Hp == b.Hp && a.Mp == b.Mp;
                }
            T.Check(has && same, "the built-in table equals GameData/Equip.json (30 cells)");
            GameData none = GameData.Load(name => name == "Equip" ? null : File.ReadAllText(Path.Combine(Program.Dir("GameData"), name + ".json")), 1);
            T.Check(none.Equips.Get(0, 4).Attack == 150, "without Equip.json the built-in table is used");
            GameData over = GameData.Load(name => name == "Equip" ? "{\"Equip\":[{\"Slot\":0,\"Tier\":4,\"Name\":\"x\",\"AttackPermille\":999}]}" : File.ReadAllText(Path.Combine(Program.Dir("GameData"), name + ".json")), 1);
            T.Check(over.Equips.Get(0, 4).Attack == 999 && over.Equips.Get(0, 3).Attack == 100, "a file cell overrides that cell only");
        }

        public static void BagTab()
        {
            ItemCatalog cat = ItemCatalog.Demo();
            UiBag bag = new UiBag(cat, 24, 24);
            UiEquipInfo e = new UiEquipInfo { Known = true };
            e.Owned[0] = (1 << 2) | (1 << 6); e.Owned[3] = 1 << 4; e.Worn[0] = 6;
            UiBagView vw = new UiBagView(bag, delegate { return e; });
            bag.Filter = ItemKind.Equip;
            int items = 0;
            for (int i = 0; i < bag.Unlocked; ++i) if (vw.Real(i) >= 0) ++items;
            int s0, t0;
            T.Check(vw.Equip(items, out s0, out t0) && s0 == 0 && t0 == 2, "equipment tab lists owned equipment after the catalog items (weapon tier 2 first)");
            UiSlotView v = vw.GetSlot(items);
            T.Check(v.Filled && v.ItemId == 0 && v.Icon == UiIconKind.Equip && v.Grade == 2, "a weapon (slot 0) still counts as a filled cell");
            T.Check(vw.Equip(items + 1, out s0, out t0) && t0 == 6 && vw.Equip(items + 2, out s0, out t0) && s0 == 3 && t0 == 4 && !vw.Equip(items + 3, out s0, out t0), "three owned pieces, then empty cells");
            T.Check(vw.Real(items) == -1 && vw.GetSlotTooltip(items + 1) != null, "equipment cells are not bag cells but have a tooltip");
            bag.Filter = ItemKind.Consumable;
            T.Check(!vw.Equip(items, out s0, out t0), "other tabs show no equipment");
            bag.Filter = null;
            T.Check(!vw.Equip(0, out s0, out t0), "the all tab shows no equipment");
        }

        public static void GainPackets()
        {
            T.Eq((ushort)2078, ZcEquipWearReq.Type, "wear req type"); T.Eq((ushort)2079, ZcEquipWearRes.Type, "wear res type"); T.Eq((ushort)2080, ZcEquipGainNotify.Type, "gain type");
            byte[] req = ZcEquipWearReq.ToBytes(2, 5);
            T.Check(req.Length == 8 && (req[2] | (req[3] << 8)) == 2078 && req[4] == 2 && req[5] == 5, "wear request layout: slot at 4, tier at 5");
            ZcEquipWearRes res = ZcEquipWearRes.Parse(new ZcEquipWearRes { Result = 2, Slot = 1, Tier = 4 }.ToBytes());
            T.Check(res.Result == 2 && res.Slot == 1 && res.Tier == 4, "wear result round trip");
            ZcEquipGainNotify g = ZcEquipGainNotify.Parse(new ZcEquipGainNotify { Slot = 4, Tier = 6 }.ToBytes());
            T.Check(g.Slot == 4 && g.Tier == 6, "gain notify round trip");
            bool bad = false; try { ZcEquipGainNotify.Parse(new byte[6]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short gain notify is rejected");
            T.Check(ZcEquipWearRes.Text((byte)EquipWearResult.NotOwned).Length > 0 && ZcEquipWearRes.Text(0) == "", "result texts: failures have text, success is empty");
        }

        static ViewerSession OfflineSession(List<byte[]> sent)
        {
            ViewerConfig c = new ViewerConfig(); c.DataDir = Program.Dir("GameData"); c.ZoneId = 1; c.HeroId = 1; c.CharId = 5;
            ViewerSession s = new ViewerSession(c, GameData.Load(c.DataDir, c.ZoneId));
            s.SendOverride = delegate (byte[] p) { sent.Add(p); return true; };
            s.EnterOffline(100, 100, "test", 1000);
            return s;
        }

        static void Notify(ViewerSession s, byte[] worn, byte[] owned, long now)
        {
            ZcEquipNotify n = new ZcEquipNotify();
            Array.Copy(worn, n.Worn, worn.Length); Array.Copy(owned, n.Owned, owned.Length);
            s.InjectFrame(Pk.F(n.ToBytes()), now);
        }

        public static void GainWorld()
        {
            List<byte[]> sent = new List<byte[]>();
            ViewerSession s = OfflineSession(sent);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 0, Tier = 3 }.ToBytes()), 1100);
            T.Check(s.World.EquipGains.Count == 1 && s.World.EquipGains.Peek().Tier == 3, "a gain is queued for the prompt");
            for (int i = 0; i < 40; ++i) s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 1, Tier = 1 }.ToBytes()), 1200 + i);
            T.Check(s.World.EquipGains.Count == WorldModel.MaxEquipGains, "the queue is capped (oldest dropped)");
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 9, Tier = 1 }.ToBytes()), 1300);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 1, Tier = 0 }.ToBytes()), 1300);
            T.Check(s.World.EquipGains.Count == WorldModel.MaxEquipGains, "a gain with a bad slot or tier is ignored");
            s.InjectFrame(Pk.F(new ZcEquipWearRes { Result = (byte)EquipWearResult.NotOwned, Slot = 0, Tier = 5 }.ToBytes()), 1400);
            T.Check(s.World.LastEquipWear != null && s.World.LastEquipWear.Result == 2 && s.World.EquipWearSeq == 1, "a wear result is kept");

            T.Check(s.WearEquip(0, 3) && sent.Count == 1 && sent[0][4] == 0 && sent[0][5] == 3, "WearEquip sends the request");
            T.Check(!s.WearEquip(5, 3) && !s.WearEquip(0, 0) && !s.WearEquip(0, 7) && sent.Count == 1, "bad slot or tier is not sent");
        }

        public static void GainPrompt()
        {
            List<byte[]> sent = new List<byte[]>();
            ViewerSession s = OfflineSession(sent);
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            ViewerSession cur = s;
            EquipGainPrompt prompt = new EquipGainPrompt(delegate { return cur; }, m);

            // 더 좋은 장비를 얻으면 묻는다
            Notify(s, new byte[] { 1, 0, 0, 0, 0 }, new byte[] { (1 << 1) | (1 << 3), 0, 0, 0, 0 }, 1100);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 0, Tier = 3 }.ToBytes()), 1100);
            prompt.Update();
            EquipGainWindow win = m.Find(EquipGainWindow.WindowId) as EquipGainWindow;
            T.Check(win != null && win.Slot == 0 && win.Tier == 3 && win.WornTier == 1 && !win.Modal, "a better piece opens a non-modal prompt");
            T.Check(win.Bounds.X > m.Width / 2 && win.Bounds.Y > m.Height / 2, "the prompt sits at the lower right, out of the way");
            T.Check(win.CurrentText().Contains("일반 무기") && win.DiffText().Contains("공격력 +") && win.DiffText().Contains("%"), "it shows the current piece and the attack gain");
            T.Check(s.World.EquipGains.Count == 0, "the queue is drained");
            win.WearButton.Click();
            T.Check(sent.Count == 1 && sent[0][4] == 0 && sent[0][5] == 3 && m.Find(EquipGainWindow.WindowId) == null, "[장착] sends the wear request and closes the prompt");

            // 같거나 낮은 단계, 갖고 있지 않은 단계는 묻지 않는다
            Notify(s, new byte[] { 3, 0, 0, 0, 0 }, new byte[] { (1 << 1) | (1 << 3), 0, 0, 0, 0 }, 1200);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 0, Tier = 3 }.ToBytes()), 1200);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 0, Tier = 1 }.ToBytes()), 1200);
            prompt.Update();
            T.Check(m.Find(EquipGainWindow.WindowId) == null && prompt.PendingCount == 0, "the same or a lower tier is not asked about");

            // 빈 부위는 아무 단계든 묻는다. 같은 부위에서 여러 번 얻으면 마지막 것만 묻는다
            Notify(s, new byte[] { 3, 0, 0, 0, 0 }, new byte[] { 1 << 3, 1 << 2, 0, 1 << 4, 0 }, 1300);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 1, Tier = 2 }.ToBytes()), 1300);
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 3, Tier = 4 }.ToBytes()), 1300);
            prompt.Update();
            win = m.Find(EquipGainWindow.WindowId) as EquipGainWindow;
            T.Check(win != null && win.Slot == 1 && win.Tier == 2 && win.CurrentText().Contains("없음") && prompt.PendingCount == 1, "an empty slot is asked about, one prompt at a time (the other waits)");
            win.LaterButton.Click();
            T.Check(m.Find(EquipGainWindow.WindowId) == null && sent.Count == 1, "[나중에] only closes (nothing is sent)");
            prompt.Update();
            win = m.Find(EquipGainWindow.WindowId) as EquipGainWindow;
            T.Check(win != null && win.Slot == 3 && win.Tier == 4, "the next one is asked after the first is closed");

            // 열려 있는 동안 같거나 더 좋은 것을 입으면 저절로 닫힌다
            Notify(s, new byte[] { 3, 0, 0, 4, 0 }, new byte[] { 1 << 3, 1 << 2, 0, 1 << 4, 0 }, 1400);
            prompt.Update();
            T.Check(m.Find(EquipGainWindow.WindowId) == null, "the prompt closes itself once that piece is worn");

            // 존을 떠나면 비운다
            s.InjectFrame(Pk.F(new ZcEquipGainNotify { Slot = 2, Tier = 1 }.ToBytes()), 1500);
            Notify(s, new byte[] { 3, 0, 0, 4, 0 }, new byte[] { 1 << 3, 1 << 2, 1 << 1, 1 << 4, 0 }, 1500);
            prompt.Update();
            T.Check(m.Find(EquipGainWindow.WindowId) != null, "another gain opens a prompt again");
            cur = null;                                    // 존에서 나갔다(세션이 없다)
            prompt.Update();
            T.Check(m.Find(EquipGainWindow.WindowId) == null && prompt.PendingCount == 0, "losing the session closes the prompt and clears the queue");
        }

        public static void BagWear()
        {
            ItemCatalog cat = ItemCatalog.Demo();
            UiBag bag = new UiBag(cat, 24, 24);
            UiEquipInfo e = new UiEquipInfo { Known = true };
            e.Owned[0] = (1 << 2) | (1 << 6); e.Worn[0] = 6;
            List<string> worn = new List<string>();
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            InventoryWindow win = new InventoryWindow(bag, new UiWallet(), new NoBackend(), delegate { return e; }, delegate (int s, int t) { worn.Add(s + ":" + t); });
            m.Show(win);
            bag.Filter = ItemKind.Equip;
            UiBagView vw = new UiBagView(bag, delegate { return e; });
            int items = 0;
            for (int i = 0; i < bag.Unlocked; ++i) if (vw.Real(i) >= 0) ++items;
            win.Grid.SelectSlot(items);                  // 무기 2단계(입고 있지 않다)
            T.Check(win.UseButton.Visible && win.UseButton.Enabled && win.UseButton.Text == "장착", "an owned piece that is not worn can be worn from the bag");
            win.UseButton.Click();
            T.Check(worn.Count == 1 && worn[0] == "0:2", "the wear button asks for that slot and tier");
            win.Grid.Activate(items);
            T.Check(worn.Count == 2, "double click / right click wears it too");
            win.Grid.SelectSlot(items + 1);              // 무기 6단계(입고 있다)
            T.Check(win.UseButton.Visible && !win.UseButton.Enabled, "the worn piece cannot be worn again (button disabled)");
            win.Grid.Activate(items + 1);
            T.Check(worn.Count == 2, "activating the worn piece does nothing");
            InventoryWindow viewOnly = new InventoryWindow(bag, new UiWallet(), new NoBackend(), delegate { return e; });
            m.Show(viewOnly);
            viewOnly.Grid.SelectSlot(items);
            T.Check(!viewOnly.UseButton.Visible, "without a wear action the equipment cell stays view-only");
        }

        sealed class NoBackend : IInventoryBackend
        {
            public void Move(int from, int to) { }
            public void Use(int slot, Action<UiResult> done) { }
            public void Discard(int slot, uint count, Action<UiResult> done) { }
            public void Sort() { }
        }

        public static void Names()
        {
            T.Eq("영웅 무기", EquipNames.ItemName(0, 4), "item name = tier + slot, like Equip.json");
            T.Eq("신화 장갑", EquipNames.ItemName(4, 6), "mythic gloves");
            T.Eq("투구", EquipNames.ItemName(2, 0), "no tier: the slot name");
            T.Check(EquipNames.Color(0) != EquipNames.Color(1) && EquipNames.Color(5) != EquipNames.Color(6), "tiers have their own colors");
        }

        public static void Window()
        {
            UiEquipInfo info = new UiEquipInfo();
            FixedEquipSource src = new FixedEquipSource(info);
            UiPowerInfo pw = new UiPowerInfo { Known = true, Total = 4321 };
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            HeroWindow win = new HeroWindow(new FixedHeroInfo(new UiHeroInfo { Name = "전사", Level = 7 }), src, new FixedPowerSource(pw));
            m.Show(win); m.Update(1100);
            T.Check(win.Bounds.W == UiWindowSize.TallW && win.Bounds.H == UiWindowSize.HeroH && UiWindowSize.HeroH > UiWindowSize.TallH, "the hero window keeps the tall width and grows by the tab row");
            T.Check(win.Tabs.Tabs.Length == 3 && win.Tabs.Tabs[0] == "일반" && win.Tabs.Tabs[1] == "장비" && win.Tabs.Tabs[2] == "전투력", "tabs: general, equipment, combat power");
            T.Eq(HeroWindow.TabGeneral, win.Tab, "opens on the general tab");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("전사") && c.HasText("Lv 7") && Icons(c).Count == 0 && !win.EquipSlotAt(0).Visible, "general tab: hero info only, no equipment slots");

            win.Tabs.Selected = HeroWindow.TabEquip; win.Tabs.Changed(HeroWindow.TabEquip); m.Update(1200);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(!c.HasText("Lv 7") && c.HasText("정보를 받는 중"), "equipment tab replaces the hero info; unknown state says it is waiting");
            List<RecordingCanvas.Op> icons = Icons(c);
            T.Check(icons.Count == 6, "six slots (five equipment parts and the accessory) always draw an icon (empty silhouettes too)");
            bool allEmpty = true; foreach (RecordingCanvas.Op o in icons) if (o.Grade != 0) allEmpty = false;
            T.Check(allEmpty && c.HasText("무기") && c.HasText("투구") && c.HasText("갑옷") && c.HasText("신발") && c.HasText("장갑"), "empty slots show the faint silhouette and the slot name");

            info.Known = true; info.Worn[0] = 3; info.Worn[2] = 6; info.Owned[0] = (1 << 3) | (1 << 1); info.Owned[2] = 1 << 6;
            c = new RecordingCanvas(); m.Draw(c);
            icons = Icons(c);
            int w0 = -1, w2 = -1, w1 = -1;
            foreach (RecordingCanvas.Op o in icons) { if (o.Id == 0) w0 = o.Grade; if (o.Id == 1) w1 = o.Grade; if (o.Id == 2) w2 = o.Grade; }
            T.Check(w0 == 3 && w2 == 6 && w1 == 0, "a worn item fills its slot with that item's icon (slot id, tier as grade)");
            T.Check(c.HasText("희귀 무기") && c.HasText("입은 장비 2 / 5") && c.HasText("갖고 있는 장비 3개"), "the first slot (weapon) is shown by default; the footer counts worn and owned");
            T.Check(c.HasText("공격력") && c.HasText("+10%") && c.HasText("+5%p") && c.HasText("다음 단계 영웅 무기: 공격력 +15%") && c.HasText("장비 합계"), "the selected slot shows its stat bar with the value and the gain of the next tier, the next tier line, and the total of everything worn");
            T.Eq(3, win.EquipSlotAt(0).Tier, "slot tier follows the source");
            UiEquipSlot helmet = win.EquipSlotAt(2), weapon = win.EquipSlotAt(0), armor = win.EquipSlotAt(1), gloves = win.EquipSlotAt(4), boots = win.EquipSlotAt(3);
            T.Check(helmet.Bounds.Y < weapon.Bounds.Y && weapon.Bounds.Y == armor.Bounds.Y && armor.Bounds.Y == gloves.Bounds.Y && boots.Bounds.Y > armor.Bounds.Y && weapon.Bounds.X < armor.Bounds.X && armor.Bounds.X < gloves.Bounds.X, "layout: helmet on top, weapon - armor - gloves in the middle, boots at the bottom");
            T.Check(boots.AbsBounds.Bottom < win.AbsBounds.Bottom, "the slots fit inside the window");

            ClickAt(m, helmet.AbsBounds); m.Update(1250);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(win.SelectedSlot == 2 && helmet.Selected && !weapon.Selected, "clicking a slot selects it");
            T.Check(c.HasText("신화 투구") && c.HasText("방어력") && c.HasText("+20.8%") && c.HasText("체력") && c.HasText("+10.4%") && c.HasText("가장 높은 단계입니다.") && !c.HasText("%p"), "the helmet's stats show; the top tier says there is no next tier and no gain");
            ClickAt(m, armor.AbsBounds); m.Update(1260);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("갑옷 - 비어 있음") && c.HasText("입은 장비가 없습니다."), "an empty slot says so");
            info.Owned[1] = (1 << 1) | (1 << 3);
            string[] dl = HeroEquipView.DetailLines(info, 1);
            T.Eq("갖고 있는 단계: 일반, 희귀", dl[2], "an empty slot lists the tiers you own");
            T.Eq("공격력 +10%", HeroEquipView.DetailLines(info, 0)[1], "weapon tier 3 is +10% attack");
            T.Eq("방어력 +1.8%  체력 +3.6%", ((GameViewer.Core.Logic.EquipBonusTable.CreateDefault()).Get(1, 1)).Line(), "two stats on one line; fractions keep one decimal");
            UiEquipInfo unknown = new UiEquipInfo();
            T.Check(HeroEquipView.DetailLines(unknown, 0)[1].Contains("받는 중"), "unknown equipment: waiting message");

            win.Tabs.Selected = HeroWindow.TabPower; win.Tabs.Changed(HeroWindow.TabPower); m.Update(1300);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(Icons(c).Count == 0 && !win.EquipSlotAt(0).Visible && c.HasText("4,321"), "combat power tab shows the power window's content and hides the slots");
            win.ShowTab(HeroWindow.TabEquip);
            T.Check(win.Tab == HeroWindow.TabEquip && win.EquipSlotAt(0).Visible && win.Tabs.Selected == 1, "ShowTab switches tabs from code (the dock button uses it)");
            DumpScenes(m, win, info);
            win.ShowTab(9);
            T.Eq(HeroWindow.TabGeneral, win.Tab, "an unknown tab falls back to general");
        }

        // 환경변수 UI_DUMP_DIR 가 있으면 장비 탭의 대표 장면을 JSON 으로 저장한다(렌더러로 PNG 를 만들어 레이아웃을 눈으로 확인한다).
        private static void DumpScenes(UiManager m, HeroWindow win, UiEquipInfo info)
        {
            string dir = Environment.GetEnvironmentVariable("UI_DUMP_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            System.IO.Directory.CreateDirectory(dir);
            info.Known = true;
            byte[] worn = { 5, 5, 5, 6, 6 };
            for (int k = 0; k < 5; ++k) { info.Worn[k] = worn[k]; info.Owned[k] = (byte)((1 << worn[k]) | (1 << 2)); }
            win.SelectSlot(0); m.Update(1400);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            c.Dump(System.IO.Path.Combine(dir, "hero_equip_full.json"), m.Width, m.Height);
            info.Worn[1] = 0; info.Owned[1] = 1 << 3; win.SelectSlot(1); m.Update(1500);
            c = new RecordingCanvas(); m.Draw(c);
            c.Dump(System.IO.Path.Combine(dir, "hero_equip_empty.json"), m.Width, m.Height);
            info.Worn[1] = 2; info.Owned[1] = 1 << 2; win.SelectSlot(3); m.Update(1600);
            c = new RecordingCanvas(); m.Draw(c);
            c.Dump(System.IO.Path.Combine(dir, "hero_equip_two.json"), m.Width, m.Height);
        }

        public static void MapNpc()
        {
            GameViewer.Core.Data.NpcRow a = new GameViewer.Core.Data.NpcRow { Id = 1, Name = "가", X = 100, Y = 100 };
            GameViewer.Core.Data.NpcRow b = new GameViewer.Core.Data.NpcRow { Id = 2, Name = "나", X = 110, Y = 100 };
            List<GameViewer.Core.Data.NpcRow> npcs = new List<GameViewer.Core.Data.NpcRow> { a, b };
            GameViewer.Core.Logic.MapProjection mp = new GameViewer.Core.Logic.MapProjection { PanelX = 0, PanelY = 0, PanelW = 400, PanelH = 400, WorldMinX = 0, WorldMinY = 0, WorldMaxX = 400, WorldMaxY = 400, Zoom = 1, CenterX = 200, CenterY = 200 };
            float ax = mp.ToScreenX(100), ay = mp.ToScreenY(100);
            T.Check(GameViewer.Core.Logic.NpcLogic.AtMapPoint(npcs, mp, ax, ay) == a, "a click on the marker finds the NPC");
            T.Check(GameViewer.Core.Logic.NpcLogic.AtMapPoint(npcs, mp, ax + 3, ay + 3) == a, "a few pixels off still counts");
            T.Check(GameViewer.Core.Logic.NpcLogic.AtMapPoint(npcs, mp, ax + 80, ay) == null, "far from any marker: no NPC (the click moves the hero instead)");
            T.Check(GameViewer.Core.Logic.NpcLogic.AtMapPoint(npcs, mp, mp.ToScreenX(110) - 1, ay) == b, "the nearest marker wins when two are close");
            mp.Zoom = 4; mp.CenterX = 100; mp.CenterY = 100; mp.Clamp();
            T.Check(GameViewer.Core.Logic.NpcLogic.AtMapPoint(npcs, mp, mp.ToScreenX(100), mp.ToScreenY(100)) == a, "works when zoomed in");
            T.Check(GameViewer.Core.Logic.NpcLogic.AtMapPoint(new List<GameViewer.Core.Data.NpcRow>(), mp, 5, 5) == null, "no NPCs: nothing");
        }

        static void ClickAt(UiManager m, UiRect r)
        {
            float x = r.X + r.W / 2, y = r.Y + r.H / 2;
            m.PointerMove(x, y); m.PointerDown(x, y, 0); m.Update(0); m.PointerUp(x, y, 0);
        }

        public static void AdminSlots()
        {
            UiEquipInfo info = new UiEquipInfo { Known = true };
            info.Worn[3] = 2; info.Owned[3] = (1 << 2) | (1 << 4); info.Owned[0] = 1 << 1;
            List<string> sent = new List<string>();
            FakeAdmin src = new FakeAdmin { Sent = sent };
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            AdminWindow win = new AdminWindow(src);
            win.EquipSource = new FixedEquipSource(info);
            m.Show(win); m.Update(1100);
            win.Tabs.Selected = 2; win.Tabs.Changed(2); AdminClientTests.FindTile(win, "장비").Click(); m.Update(1200);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            List<RecordingCanvas.Op> icons = Icons(c);
            int boots = -1; foreach (RecordingCanvas.Op o in icons) if (o.Id == 3 && o.Grade == 2) boots = 2;
            T.Check(boots == 2, "equip tab: the boots slot shows the worn tier");
            T.Check(win.EquipSlotAt(0).Selected && !win.EquipSlotAt(3).Selected && win.EquipSlotSel == 0, "the first slot starts selected");
            T.Eq(1, win.EquipBag.Tiers().Count, "bag: weapon has one owned item (tier 2)");
            win.EquipSlotAt(3).Click();
            T.Check(win.EquipSlotSel == 3 && win.EquipSlotAt(3).Selected && !win.EquipSlotAt(0).Selected, "clicking a slot picks that part");
            List<int> t = win.EquipBag.Tiers();
            T.Check(t.Count == 2 && t[0] == 2 && t[1] == 4, "bag lists the boots you own, lowest tier first");
            m.Update(1300); c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("착용") && c.HasText("입고 있음: 고급 신발"), "the worn one is marked and named in the bag header");

            // 가방에서 두 번째(단계 4)를 눌러 고르고 [장착]: 지금 입은 단계 2를 4로 바꾸는 요청이 간다(교체)
            sent.Clear();
            win.EquipWearButton.Click();
            T.Check(sent.Count == 0 && win.Note.Contains("가방에서"), "wear with nothing chosen asks to choose from the bag");
            ClickAt(m, UiEquipBag.Cell(win.EquipBag.AbsBounds, 1));
            T.Eq(4, win.EquipBag.Selected, "clicking a bag cell selects that tier");
            win.EquipWearButton.Click();
            T.Check(sent.Count == 1 && sent[0] == "Equip,True,3,4", "wear sends the chosen tier for that slot (replacing the worn one)");

            // 장착/해제/지급은 아랫변 끝까지 눌린다(부모 판의 범위가 버튼보다 작아 아래쪽이 먹지 않던 문제)
            foreach (UiButton bt in new[] { win.EquipWearButton, win.EquipOffButton, win.EquipGiveButton })
            {
                UiRect br = bt.AbsBounds;
                T.Check(bt.Bounds.H >= 36, "equip buttons are tall enough to hit comfortably: " + bt.Text);
                T.Check(win.HitTest(br.X + br.W / 2, br.Y + br.H - 1) == bt && win.HitTest(br.X + 2, br.Y + br.H - 1) == bt, "the bottom edge of the button is clickable: " + bt.Text);
            }
            win.EquipSlotAt(0).Click();
            T.Check(win.EquipBag.Selected == 0, "changing the slot clears the chosen item");

            AdminWindow bare = new AdminWindow(new FakeAdmin { Sent = sent });
            m.Show(bare); m.Update(1500);
            bare.Tabs.Selected = 2; bare.Tabs.Changed(2); AdminClientTests.FindTile(bare, "장비").Click();
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(Icons(c).Count == 5 && bare.EquipBag.Tiers().Count == 0, "without an equipment source the slots still draw (empty)");
        }

        /// <summary>[지급]을 누를 때마다 그 부위의 다음(없는) 단계가 지급되고, 모두 있으면 보내지 않는다. 직접 고른 단계는 그대로 쓴다.</summary>
        public static void AdminAutoTier()
        {
            UiEquipInfo info = new UiEquipInfo { Known = true };
            info.Owned[0] = (1 << 1) | (1 << 2);                       // 무기: 1, 2 단계 보유
            for (int t = 1; t <= 6; ++t) info.Owned[1] |= (byte)(1 << t);   // 갑옷: 전부 보유
            List<string> sent = new List<string>();
            UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(1000);
            AdminWindow win = new AdminWindow(new FakeAdmin { Sent = sent }) { EquipSource = new FixedEquipSource(info) };
            m.Show(win); m.Update(1100);
            win.Tabs.Selected = 2; win.Tabs.Changed(2); AdminClientTests.FindTile(win, "장비").Click();
            win.EquipGiveButton.Click();
            T.Check(sent.Count == 1 && sent[0] == "EquipGive,True,0,3", "auto: the weapon gets its next tier (3)");
            sent.Clear(); win.EquipSlotAt(1).Click(); win.EquipGiveButton.Click();
            T.Check(sent.Count == 0 && win.Note.Contains("모든 단계"), "auto: a slot that owns every tier sends nothing and says so");
            win.EquipSlotAt(0).Click(); win.EquipTierBox.Pick(6); win.EquipGiveButton.Click();
            T.Check(sent.Count == 1 && sent[0] == "EquipGive,True,0,6", "a tier picked by hand is given as chosen");
        }
    }
}
