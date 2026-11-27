using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    /// <summary>장신구: 패킷, 월드 모델, 효과 표(Accessory.json), 가방 장비 탭의 장신구(부위 보기/장착/전투 중 실패 문구), 영웅 창 장비 탭의 장신구 칸.</summary>
    public static class AccessoryUiTests
    {
        public static void Packets()
        {
            T.Eq((ushort)2081, ZcAccessoryNotify.Type, "accessory notify type"); T.Eq(16, ZcAccessoryNotify.Size, "accessory notify size");
            T.Eq((ushort)2082, ZcAccessoryWearReq.Type, "accessory wear req type"); T.Eq((ushort)2083, ZcAccessoryWearRes.Type, "accessory wear res type"); T.Eq((ushort)2084, ZcAccessoryGainNotify.Type, "accessory gain type");
            ZcAccessoryNotify n = new ZcAccessoryNotify { Kind = 3, Tier = 5 };
            n.Owned[0] = 1 << 2; n.Owned[3] = (1 << 5) | (1 << 1); n.Owned[5] = 1 << 6;
            byte[] b = n.ToBytes();
            ZcAccessoryNotify back = ZcAccessoryNotify.Parse(b);
            T.Check(b.Length == 16 && back.Kind == 3 && back.Tier == 5 && back.Owned[0] == 4 && back.Owned[3] == 0x22 && back.Owned[5] == 0x40 && back.Owned[1] == 0, "notify round trip");
            T.Check(b[4] == 3 && b[5] == 5 && b[8] == 4 && b[11] == 0x22 && b[13] == 0x40, "notify layout: kind at 4, tier at 5, owned from 8");
            byte[] req = ZcAccessoryWearReq.ToBytes(2, 4);
            T.Check(req.Length == 8 && (req[2] | (req[3] << 8)) == 2082 && req[4] == 2 && req[5] == 4, "wear request layout: kind at 4, tier at 5");
            ZcAccessoryWearRes res = ZcAccessoryWearRes.Parse(new ZcAccessoryWearRes { Result = 5, Kind = 1, Tier = 4 }.ToBytes());
            T.Check(res.Result == (byte)AccessoryWearResult.InCombat && res.Kind == 1 && res.Tier == 4, "wear result round trip (in combat = 5)");
            ZcAccessoryGainNotify g = ZcAccessoryGainNotify.Parse(new ZcAccessoryGainNotify { Kind = 4, Tier = 6 }.ToBytes());
            T.Check(g.Kind == 4 && g.Tier == 6, "gain notify round trip");
            bool bad = false; try { ZcAccessoryNotify.Parse(new byte[15]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short notify is rejected");
            T.Check(ZcAccessoryWearRes.Text((byte)AccessoryWearResult.InCombat).Contains("전투") && ZcAccessoryWearRes.Text(0) == "" && ZcAccessoryWearRes.Text((byte)AccessoryWearResult.NotOwned).Length > 0, "result texts: failures have text, success is empty");
        }

        static ViewerSession OfflineSession(List<byte[]> sent)
        {
            ViewerConfig c = new ViewerConfig(); c.DataDir = Program.Dir("GameData"); c.ZoneId = 1; c.HeroId = 1; c.CharId = 5;
            ViewerSession s = new ViewerSession(c, GameData.Load(c.DataDir, c.ZoneId));
            s.SendOverride = delegate (byte[] p) { sent.Add(p); return true; };
            s.EnterOffline(100, 100, "test", 1000);
            return s;
        }

        public static void World()
        {
            List<byte[]> sent = new List<byte[]>();
            ViewerSession s = OfflineSession(sent);
            T.Check(!s.World.AccessoryKnown && s.World.MyAccTier == 0, "unknown until the server tells");
            ZcAccessoryNotify n = new ZcAccessoryNotify { Kind = 2, Tier = 3 }; n.Owned[2] = 1 << 3; n.Owned[0] = 1 << 1;
            s.InjectFrame(Pk.F(n.ToBytes()), 1100);
            T.Check(s.World.AccessoryKnown && s.World.MyAccKind == 2 && s.World.MyAccTier == 3 && s.World.MyAccOwned[2] == 8 && s.World.MyAccOwned[0] == 2 && s.World.AccessorySeq == 1, "notify fills the model");
            s.InjectFrame(Pk.F(new ZcAccessoryGainNotify { Kind = 4, Tier = 2 }.ToBytes()), 1200);
            bool logged = false; foreach (LogLine l in s.World.Log) if (l.Text.Contains("장신구 획득") && l.Text.Contains("고급 징표")) logged = true;
            T.Check(logged, "a gain is logged with the item name");
            s.InjectFrame(Pk.F(new ZcAccessoryGainNotify { Kind = 9, Tier = 1 }.ToBytes()), 1300);
            s.InjectFrame(Pk.F(new ZcAccessoryGainNotify { Kind = 1, Tier = 0 }.ToBytes()), 1300);
            int gains = 0; foreach (LogLine l in s.World.Log) if (l.Text.Contains("장신구 획득")) ++gains;
            T.Eq(1, gains, "out-of-range gains are ignored");
            s.InjectFrame(Pk.F(new ZcAccessoryWearRes { Result = (byte)AccessoryWearResult.InCombat, Kind = 2, Tier = 3 }.ToBytes()), 1400);
            bool failLogged = false; foreach (LogLine l in s.World.Log) if (l.Text.Contains("장신구를 바꾸지 못했습니다") && l.Text.Contains("전투")) failLogged = true;
            T.Check(s.World.AccessoryWearSeq == 1 && s.World.LastAccessoryWear.Result == 5 && failLogged, "a failed wear is logged with the reason");
            sent.Clear();
            T.Check(s.WearAccessory(2, 3) && sent.Count == 1 && sent[0][4] == 2 && sent[0][5] == 3 && (sent[0][2] | (sent[0][3] << 8)) == 2082, "WearAccessory sends the request");
            T.Check(!s.WearAccessory(6, 1) && !s.WearAccessory(0, 0) && !s.WearAccessory(0, 7) && sent.Count == 1, "bad kind/tier is not sent");
        }

        public static void Table()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            T.Check(d.Accessories.Enabled && d.Accessories.Has(0, 1) && d.Accessories.Has(4, 6) && d.Accessories.Has(5, 1), "Accessory.json is loaded (6 kinds x 6 tiers, anklet included)");
            AccessoryBonus ring = d.Accessories.Get(0, 3), charm = d.Accessories.Get(3, 3), seal = d.Accessories.Get(4, 3);
            T.Check(ring.Attack > 0 && ring.AffectsPower && ring.Exp == 0, "ring: attack, affects power");
            T.Check(charm.Exp > 0 && !charm.AffectsPower, "charm: exp only, no power");
            T.Check(seal.Merit > 0 && !seal.AffectsPower, "seal: merit only, no power");
            T.Check(charm.Line().Contains("경험치") && ring.Line().Contains("공격력") && default(AccessoryBonus).Line() == "-", "effect lines name the effects; empty is a dash");
            GameData none = GameData.Load(name => name == "Accessory" ? null : System.IO.File.ReadAllText(System.IO.Path.Combine(Program.Dir("GameData"), name + ".json")), 1);
            T.Check(!none.Accessories.Enabled, "without Accessory.json the table is empty (the window says so)");
            GameData over = GameData.Load(name => name == "Accessory" ? "{\"Accessory\":[{\"Kind\":2,\"Tier\":4,\"Name\":\"x\",\"MpPermille\":999},{\"Kind\":9,\"Tier\":1,\"AttackPermille\":5}]}" : System.IO.File.ReadAllText(System.IO.Path.Combine(Program.Dir("GameData"), name + ".json")), 1);
            T.Check(over.Accessories.Has(2, 4) && over.Accessories.Get(2, 4).Mp == 999 && over.Accessories.HasKind(2) && !over.Accessories.HasKind(0), "a file replaces the table; rows out of range are skipped");
            T.Eq("반지", AccessoryNames.KindName(0), "kind name"); T.Eq("일반 반지", AccessoryNames.ItemName(0, 1), "item name matches the server row names"); T.Eq("신화 징표", AccessoryNames.ItemName(4, 6), "item name, mythic seal");
            T.Eq("?", AccessoryNames.KindName(9), "unknown kind");
        }

        static AccessoryTable Tbl()
        {
            AccessoryTable t = new AccessoryTable();
            for (int tier = 1; tier <= 6; ++tier) { t.Set(0, tier, new AccessoryBonus { Attack = (uint)(20 * tier) }); t.Set(3, tier, new AccessoryBonus { Exp = (uint)(50 * tier) }); }
            return t;
        }

        sealed class NoBag : IInventoryBackend
        {
            public void Move(int from, int to) { }
            public void Use(int slot, Action<UiResult> done) { }
            public void Discard(int slot, uint count, Action<UiResult> done) { }
            public void Sort() { }
        }

        /// <summary>가방의 장비 탭: 부위 보기(전체/무기/.../장신구)로 걸러 보고, 갖고 있는 장신구를 골라 [장착]한다(전투 중 실패 문구 포함).</summary>
        public static void Window()
        {
            UiAccessoryInfo info = new UiAccessoryInfo { Known = true, Table = Tbl() };
            info.Owned[0] = (1 << 2) | (1 << 3); info.Owned[3] = 1 << 2; info.Kind = 0; info.Tier = 3;
            FixedAccessorySource src = new FixedAccessorySource(info);
            UiEquipInfo e = new UiEquipInfo { Known = true };
            e.Owned[0] = 1 << 2; e.Worn[0] = 2;
            UiBag bag = new UiBag(ItemCatalog.Demo(), 24, 24);
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            List<string> wornEquip = new List<string>();
            InventoryWindow win = new InventoryWindow(bag, new UiWallet(), new NoBag(), delegate { return e; }, delegate (int s, int t) { wornEquip.Add(s + ":" + t); }, src);
            m.Show(win); m.Update(1100);
            T.Check(!win.SubTabs.Visible, "the part filter row only shows on the equipment tab");
            win.ShowTab(1);
            T.Check(win.SubTabs.Visible, "the equipment tab shows the part filter row");

            win.ShowSub(6);                                                         // 장신구
            win.Grid.SelectSlot(0);                                                 // 반지 2단계(갖고 있고 안 낌)
            T.Check(win.UseButton.Visible && win.UseButton.Enabled && win.UseButton.Text == "장착", "an owned accessory that is not worn can be worn from the bag");
            win.UseButton.Click();
            T.Check(src.WearCalls == 1 && src.LastKind == 0 && src.LastTier == 2 && wornEquip.Count == 0, "the wear button asks for that kind and tier (not the equipment wear)");
            win.Grid.SelectSlot(1);                                                 // 반지 3단계(끼고 있다)
            T.Check(win.UseButton.Visible && !win.UseButton.Enabled, "the worn accessory cannot be worn again");
            win.Grid.SelectSlot(2);                                                 // 부적 2단계
            win.Grid.Activate(2);
            T.Check(src.WearCalls == 2 && src.LastKind == 3 && src.LastTier == 2, "double click wears the accessory");
            win.Grid.SelectSlot(3);
            T.Check(!win.UseButton.Visible, "only three accessories are owned; the fourth cell is empty");

            src.Failure = ZcAccessoryWearRes.Text((byte)AccessoryWearResult.InCombat);
            win.Grid.SelectSlot(0); m.Update(1200);
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("전투 중에는"), "the last failure reason is shown in the info panel");
            src.Failure = "";
            m.Update(1300);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("공격력") && !c.HasText("전투 중에는"), "without a failure the panel shows the accessory effect");

            win.ShowSub(1);                                                         // 무기: 장신구는 감춘다
            win.Grid.SelectSlot(0);
            T.Check(win.UseButton.Visible && !win.UseButton.Enabled, "the weapon filter shows the worn weapon");
            win.Grid.SelectSlot(1);
            T.Check(!win.UseButton.Visible, "the weapon filter hides the accessories");
            win.ShowSub(0);                                                         // 전체: 장비 다음에 장신구
            win.Grid.SelectSlot(1);
            T.Check(win.UseButton.Visible && win.UseButton.Enabled, "the all filter lists the equipment first and then the accessories");

            info.Known = false;
            win.ShowSub(6); win.Grid.SelectSlot(0);
            T.Check(!win.UseButton.Visible, "while the accessory state is unknown no accessory cell exists");

            UiBagView noAcc = new UiBagView(bag, delegate { return e; });
            bag.Filter = ItemKind.Equip;
            T.Check(noAcc.Real(0) == -1, "a view without an accessory source stays equipment-only");
        }

        /// <summary>영웅 정보 창의 장비 탭: 장신구가 6번째 칸으로 나오고 장비 합계에 더해진다.</summary>
        public static void HeroTab()
        {
            UiEquipInfo e = new UiEquipInfo { Known = true, AccKnown = true, AccKind = 0, AccTier = 3, AccTable = Tbl() };
            e.AccOwned[0] = (1 << 3) | (1 << 5);
            e.Worn[0] = 2;
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            HeroWindow win = new HeroWindow(new FixedHeroInfo(new UiHeroInfo { Name = "전사", Level = 7 }), new FixedEquipSource(e));
            m.Show(win); win.ShowTab(HeroWindow.TabEquip); m.Update(1100);
            T.Check(win.EquipSlotAt(EquipNames.AccessorySlot).Tier == 3 && win.EquipSlotAt(EquipNames.AccessorySlot).Visible, "the accessory slot shows the worn tier");
            T.Check(win.EquipSlotAt(0).Tier == 2, "equipment slots are unchanged");
            win.SelectSlot(EquipNames.AccessorySlot);
            T.Check(win.SelectedSlot == EquipNames.AccessorySlot, "the accessory slot can be selected for its detail card");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("희귀 반지") && c.HasText("공격력") && c.HasText("장신구 희귀 반지"), "the detail card and the footer name the worn accessory");
            AccessoryBonus b = Tbl().Get(0, 3);
            T.Check(e.AccBonus().Attack == b.Attack && e.AccBonus().Defense == 0, "the accessory bonus feeds the equipment total");
            T.Check(e.Table.Total(e.Worn).Attack + e.AccBonus().Attack == (e.Table.Total(e.Worn) + e.AccBonus()).Attack, "the total is equipment plus accessory");
            e.AccTier = 0;
            T.Check(e.AccBonus().IsZero, "no accessory worn adds nothing");
            m.Update(1200);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("장신구 - 비어 있음") && c.HasText("장신구 없음"), "an empty accessory slot says so");
            e.AccKnown = false;
            m.Update(1300);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("받는 중"), "unknown accessory state says it is waiting");
        }

        public static void ServerSource()
        {
            List<byte[]> sent = new List<byte[]>();
            ViewerSession s = OfflineSession(sent);
            ServerAccessorySource src = new ServerAccessorySource(delegate { return s; });
            T.Check(!src.Get().Known && src.LastFailure() == "", "before the server tells, the source is unknown with no failure");
            ZcAccessoryNotify n = new ZcAccessoryNotify { Kind = 1, Tier = 2 }; n.Owned[1] = (1 << 2) | (1 << 5);
            s.InjectFrame(Pk.F(n.ToBytes()), 1100);
            UiAccessoryInfo i = src.Get();
            T.Check(i.Known && i.Kind == 1 && i.Tier == 2 && i.Owns(1, 5) && i.Owns(1, 2) && !i.Owns(1, 3) && i.IsWorn(1, 2) && !i.IsWorn(1, 5) && i.OwnedCount() == 2 && i.Table.Enabled, "the source mirrors the model and the data table");
            src.Wear(1, 5);
            T.Check(sent.Count > 0 && sent[sent.Count - 1][4] == 1 && sent[sent.Count - 1][5] == 5, "Wear sends the request through the session");
            s.InjectFrame(Pk.F(new ZcAccessoryWearRes { Result = (byte)AccessoryWearResult.InCombat, Kind = 1, Tier = 5 }.ToBytes()), 1200);
            T.Check(src.LastFailure().Contains("전투"), "a failed wear shows its reason");
            s.InjectFrame(Pk.F(new ZcAccessoryWearRes { Result = (byte)AccessoryWearResult.Ok, Kind = 1, Tier = 5 }.ToBytes()), 1300);
            T.Check(src.LastFailure() == "", "a later success clears the failure text");
        }
    }
}
