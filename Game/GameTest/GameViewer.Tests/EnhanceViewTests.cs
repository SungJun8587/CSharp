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
    /// <summary>장비 강화/승급: 패킷 왕복, 월드 반영, 데이터 표, 재료 아이템, 창(부위 목록/성공률/비용/보호권/승급).</summary>
    public static class EnhanceViewTests
    {
        const ulong Self = 100;
        static long _now = 1000;

        static UiManager NewManager() { _now = 1000; UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(_now); return m; }
        static void Tick(UiManager m, long ms) { _now += ms; m.Update(_now); }
        static void ClickAt(UiManager m, float x, float y) { m.PointerMove(x, y); Tick(m, 16); m.PointerDown(x, y, 0); Tick(m, 30); m.PointerUp(x, y, 0); Tick(m, 30); }
        static void Click(UiManager m, UiWidget w) { ClickAt(m, w.AbsBounds.CenterX, w.AbsBounds.CenterY); }
        static void ClickRow(UiManager m, UiScrollList l, int row) { ClickAt(m, l.AbsBounds.X + 60, l.AbsBounds.Y + (row + 0.5f) * l.RowHeight - l.Scroll); }

        sealed class FakeBackend : IEnhanceBackend
        {
            public int Slot = -1, Cat = -1, Idx = -1; public bool Protect; public int Refreshes;
            public void Refresh() { ++Refreshes; }
            public bool Pump() { return false; }
            public void Enhance(int slot, bool protect, Action<UiResult> done) { Slot = slot; Protect = protect; done(UiResult.Success("ok")); }
            public void Upgrade(int category, int index, Action<UiResult> done) { Cat = category; Idx = index; done(UiResult.Success("ok")); }
        }

        static UiEnhance Model()
        {
            UiEnhance m = new UiEnhance();
            uint[] rate = { 1000, 900, 800, 700, 600, 500, 400 };
            for (uint lv = 1; lv <= 7; ++lv)
                m.Levels.Add(new EnhanceLevelRow { Level = lv, Rate = rate[lv - 1], StoneItemId = 1301, Stones = lv, Gold = lv * 100, FailDown = lv >= 6, Floor = lv >= 6 ? 5u : 0u, ProtectItemId = lv >= 6 ? 1303u : 0u, PityStep = 50, PityGuarantee = lv >= 6 ? lv : 0u, Bonus = lv * 70 });
            m.Upgrades.Add(new EquipUpgradeRow { Category = 1, Tier = 5, PieceItemId = 1311, Pieces = 30, Gold = 1000 });
            m.EquipOwned[0] = 1 << 4; m.AccOwned[1] = 1 << 5;
            return m;
        }

        public static void Packets()
        {
            byte[] sr = ZcEnhanceStateReq.ToBytes();
            T.Check(sr.Length == 4 && (sr[2] | (sr[3] << 8)) == 2103, "enhance state request: header only, type 2103");
            byte[] rq = ZcEnhanceReq.ToBytes(3, true);
            T.Check(rq.Length == 8 && (rq[2] | (rq[3] << 8)) == 2105 && rq[4] == 3 && rq[5] == 1, "enhance request: slot@4, protect@5, type 2105");
            byte[] uq = ZcUpgradeReq.ToBytes(2, 4);
            T.Check(uq.Length == 8 && (uq[2] | (uq[3] << 8)) == 2107 && uq[4] == 2 && uq[5] == 4, "upgrade request: category@4, index@5, type 2107");
            ZcEnhanceNotify n = new ZcEnhanceNotify(); n.Levels[2] = 7; n.Streaks[5] = 3;
            byte[] nb = n.ToBytes(); ZcEnhanceNotify g = ZcEnhanceNotify.Parse(nb);
            T.Check(nb.Length == 20 && (nb[2] | (nb[3] << 8)) == 2104 && nb[6] == 7 && nb[15] == 3 && g.Levels[2] == 7 && g.Streaks[5] == 3, "enhance state: levels@4, streaks@10 (20 bytes, type 2104)");
            byte[] rb = new ZcEnhanceRes { Result = 0, Success = 1, Slot = 5, Level = 9, Streak = 2, Fell = 0, ProtectUsed = 1, Rate = 650 }.ToBytes(); ZcEnhanceRes r = ZcEnhanceRes.Parse(rb);
            T.Check(rb.Length == 16 && (rb[2] | (rb[3] << 8)) == 2106 && r.Success == 1 && r.Slot == 5 && r.Level == 9 && r.Streak == 2 && r.ProtectUsed == 1 && r.Rate == 650 && rb[12] == (650 & 255), "enhance result: round trip, rate u16@12 (16 bytes, type 2106)");
            byte[] ub = new ZcUpgradeRes { Result = 5, Category = 1, Index = 2, Tier = 6 }.ToBytes(); ZcUpgradeRes u = ZcUpgradeRes.Parse(ub);
            T.Check(ub.Length == 8 && (ub[2] | (ub[3] << 8)) == 2108 && u.Result == 5 && u.Category == 1 && u.Index == 2 && u.Tier == 6, "upgrade result: round trip (8 bytes, type 2108)");
            T.Check(ZcEnhanceRes.Text(new ZcEnhanceRes { Result = 0, Success = 1, Level = 4 }).Contains("+4") && ZcEnhanceRes.Text(new ZcEnhanceRes { Result = 4 }).Contains("강화석") && ZcEnhanceRes.Text(new ZcEnhanceRes { Result = 0, Fell = 1, Level = 5 }).Contains("떨어졌") && ZcUpgradeRes.Text(new ZcUpgradeRes { Result = 5 }).Contains("조각"), "result texts");
        }

        public static void WorldApplies()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = new WorldModel(d, Self); w.InitSelf(10, 10, 1, 0);
            T.Check(!w.EnhanceKnown, "nothing known before the server tells");
            ZcEnhanceNotify n = new ZcEnhanceNotify(); n.Levels[0] = 6; n.Streaks[0] = 2;
            w.Apply(ServerPackets.F(n.ToBytes()), 100);
            T.Check(w.EnhanceKnown && w.EnhanceLevels[0] == 6 && w.EnhanceStreaks[0] == 2, "the enhance state is applied");
            w.Apply(ServerPackets.F(new ZcEnhanceRes { Result = 0, Success = 1, Slot = 0, Level = 7 }.ToBytes()), 200);
            w.Apply(ServerPackets.F(new ZcUpgradeRes { Result = 0, Category = 1, Index = 0, Tier = 5 }.ToBytes()), 300);
            T.Check(w.EnhanceSeq == 1 && w.LastEnhanceRes.Level == 7 && w.UpgradeSeq == 1 && w.LastUpgradeRes.Tier == 5, "results are kept with sequence numbers");
            w.Clear();
            T.Check(!w.EnhanceKnown && w.EnhanceLevels[0] == 0 && w.EnhanceSeq == 0 && w.LastEnhanceRes == null && w.LastUpgradeRes == null, "clearing the world forgets the enhance state");
        }

        public static void DataTable()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            T.Eq(10, d.EnhanceLevels.Count, "ten enhance levels");
            T.Eq(4, d.EquipUpgrades.Count, "four upgrade rows (equipment/accessory x legend/myth)");
            if (d.EnhanceLevels.Count != 10) return;
            T.Check(d.EnhanceLevels[0].Level == 1 && d.EnhanceLevels[9].Level == 10 && d.EnhanceLevels[5].FailDown && d.EnhanceLevels[5].Floor == 5 && !d.EnhanceLevels[4].FailDown && d.EnhanceLevels[9].PityGuarantee == 10, "level order and fall rules");
            ConsumableInfoRow c; T.Check(d.Consumables.TryGetValue(1301, out c) && c.Material && d.Consumables.TryGetValue(1312, out c) && c.Material, "materials are flagged");
            ItemCatalog cat = new ItemCatalog(); cat.AddConsumables(d);
            ItemInfo ii = cat.Get(1301);
            T.Check(ii != null && ii.Kind == ItemKind.Material && !ii.Usable, "a material cannot be used from the bag");
        }

        public static void Rules()
        {
            EnhanceLevelRow l = new EnhanceLevelRow { Rate = 500, PityStep = 100, PityGuarantee = 4 };
            T.Check(UiEnhance.EffectiveRate(l, 0) == 500 && UiEnhance.EffectiveRate(l, 2) == 700 && UiEnhance.EffectiveRate(l, 4) == 1000, "pity raises the rate and the guarantee makes it certain (same as the server)");
            UiEnhance m = Model();
            T.Check(m.Owns(0) && !m.Owns(1) && m.Owns(5) && m.Highest(1, 0) == 4 && m.Highest(2, 1) == 5 && m.Highest(1, 3) == 0, "ownership by slot");
        }

        public static void Window()
        {
            UiManager mg = NewManager();
            UiEnhance m = Model();
            m.Level[0] = 5; m.Streak[0] = 2;
            uint stones = 10, protect = 0, gold = 5000, pieces = 0;
            m.Count = delegate (uint id) { return id == 1301 ? stones : id == 1303 ? protect : id == 1311 ? pieces : 0u; };
            m.Gold = delegate { return gold; };
            FakeBackend be = new FakeBackend();
            EnhanceWindow w = (EnhanceWindow)mg.Show(new EnhanceWindow(m, ItemCatalog.Demo(), be));
            Tick(mg, 100);
            T.Check(be.Refreshes >= 1 && w.Tabs.Tabs.Length == 2 && w.List.Count() == 6, "opening asks the server; six slots are listed");
            T.Check(w.ActionButton.Enabled && !w.ProtectBox.Visible, "slot 0 (+5 -> +6): enough stones and gold; at the floor level nothing can fall, so no protect box");
            m.Level[0] = 6; ++m.Version; Tick(mg, 50);
            T.Check(w.ProtectBox.Visible && !w.ProtectBox.Checked && w.ActionButton.Enabled, "+6 -> +7 can fall: the protect box appears");
            Click(mg, w.ActionButton);
            T.Check(be.Slot == 0 && !be.Protect, "the enhance button asks for slot 0 without protect");
            protect = 2; ++m.Version; Tick(mg, 50);
            Click(mg, w.ProtectBox);
            Click(mg, w.ActionButton);
            T.Check(be.Protect, "with a protect ticket the checkbox is used");
            stones = 0; ++m.Version; Tick(mg, 50);
            T.Check(!w.ActionButton.Enabled, "no stones: the button is disabled");
            stones = 10; gold = 0; ++m.Version; Tick(mg, 50);
            T.Check(!w.ActionButton.Enabled, "no gold: the button is disabled");
            gold = 5000; ++m.Version; Tick(mg, 50);
            ClickRow(mg, w.List, 1);
            T.Check(w.SelectedRow == 1 && !w.ActionButton.Enabled, "a slot without equipment cannot be enhanced");
            ClickRow(mg, w.List, 5);
            T.Check(w.SelectedRow == 5 && w.ActionButton.Enabled, "the accessory bundle is enhanced when any accessory is owned");
            m.Level[5] = 7; ++m.Version; Tick(mg, 50);
            T.Check(!w.ActionButton.Enabled, "max level: nothing to enhance");
            RecordingCanvas c = new RecordingCanvas(); mg.Draw(c);
            T.Check(c.Count("scale") == c.Count("unscale") && c.Count("clip") == c.Count("unclip"), "drawing keeps push/pop balanced");
            ClickRow(mg, w.List, 0);
            AttendanceViewTests.DumpWindow(mg, "enhance_tab");
            // 승급 탭
            w.Tabs.Select(1); Tick(mg, 50);
            T.Check(w.List.Count() == 11 && w.SelectedRow == 0 && !w.ActionButton.Enabled && !w.ProtectBox.Visible, "upgrade tab lists 5 equipment slots and 6 accessory kinds; no pieces -> disabled");
            pieces = 30; gold = 1000; ++m.Version; Tick(mg, 50);
            T.Check(w.ActionButton.Enabled, "legend upgrade is enabled with 30 pieces and the gold");
            Click(mg, w.ActionButton);
            T.Check(be.Cat == 1 && be.Idx == 0, "upgrade asks for category 1, slot 0");
            ClickRow(mg, w.List, 5 + 1);
            T.Check(!w.ActionButton.Enabled, "an accessory at the top tier cannot be upgraded");
            AttendanceViewTests.DumpWindow(mg, "enhance_upgrade_tab");
            // 표가 없을 때
            UiManager m2 = NewManager();
            UiEnhance none = new UiEnhance();
            EnhanceWindow w0 = (EnhanceWindow)m2.Show(new EnhanceWindow(none, ItemCatalog.Demo(), new LocalEnhanceBackend()));
            Tick(m2, 50);
            RecordingCanvas c0 = new RecordingCanvas(); m2.Draw(c0);
            T.Check(!w0.ActionButton.Enabled && c0.Count("scale") == c0.Count("unscale"), "with no table the window still draws and nothing can be done");
        }
    }
}
