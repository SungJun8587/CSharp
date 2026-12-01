using System;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    /// <summary>순간이동 캡슐: 패킷(뷰어 <-> 서버 레이아웃), 월드 반영, 데이터 표, 사용 조건.</summary>
    public static class TeleportTests
    {
        public static void Packets()
        {
            byte[] rq = GameViewer.Core.Protocol.ZcTeleportReq.ToBytes(GameViewer.Core.Protocol.TeleportKind.Boss, 1201, 7, 12.5f, -3.25f);
            T.Check(rq.Length == 24 && (rq[2] | (rq[3] << 8)) == 2095 && rq[4] == 2, "teleport request: 24 bytes, type 2095, kind@4");
            Game.ZoneCommon.ZcTeleportReq sv;
            bool ok = Game.ZoneCommon.ZcTeleportReq.TryRead(rq, out sv);
            T.Check(ok && sv.Kind == 2 && sv.ItemId == 1201 && sv.TargetId == 7 && Math.Abs(sv.X - 12.5f) < 1e-4f && Math.Abs(sv.Y + 3.25f) < 1e-4f, "the server reads what the viewer wrote");
            byte[] rs = new Game.ZoneCommon.ZcTeleportRes { Result = 4, ItemId = 1201, Remaining = 9, CooldownMs = 1500 }.ToArrayForTest();
            ZcTeleportRes r = ZcTeleportRes.Parse(rs);
            T.Check(rs.Length == 20 && (rs[2] | (rs[3] << 8)) == 2096 && r.Result == 4 && r.ItemId == 1201 && r.Remaining == 9 && r.CooldownMs == 1500, "the viewer reads what the server wrote");
            T.Check(TeleportResult.Text(0) == "" && TeleportResult.Text(1).Length > 0 && TeleportResult.Text(99).Length > 0 && TeleportResult.Text(TeleportResult.Disabled).Length > 0 && TeleportResult.Disabled == (byte)Game.ZoneCommon.TeleportResult.Disabled && TeleportResult.InCombat == (byte)Game.ZoneCommon.TeleportResult.InCombat && TeleportResult.TooClose == (byte)Game.ZoneCommon.TeleportResult.TooClose && TeleportResult.Text(TeleportResult.InCombat).Length > 0 && TeleportResult.Text(TeleportResult.TooClose).Length > 0, "result texts");
        }

        static byte[] ToArrayForTest(this Game.ZoneCommon.ZcTeleportRes p) { byte[] b = new byte[Game.ZoneCommon.ZcTeleportRes.Size]; p.Write(b); return b; }

        public static void WorldApplies()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = new WorldModel(d, 100);
            w.InitSelf(10, 10, 1, 0);
            T.Check(w.LastTeleport == null && w.TeleportSeq == 0, "nothing before the server answers");
            w.Apply(ServerPackets.F(new ZcTeleportRes { Result = 3, ItemId = 1201, Remaining = 5 }.ToBytes()), 100);
            T.Check(w.TeleportSeq == 1 && w.LastTeleport != null && w.LastTeleport.Result == 3, "the result is kept with a sequence number");
        }

        public static void DataAndText()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            ConsumableInfoRow row;
            T.Check(d.Consumables.TryGetValue(TeleportScroll.ItemId, out row) && row.Teleport && row.HpHeal == 0 && row.HeroExp == 0, "item 1201 is a teleport scroll with no other effect");
            ItemCatalog c = new ItemCatalog();
            c.AddConsumables(d);
            ItemInfo info = c.Get(TeleportScroll.ItemId);
            T.Check(info != null && info.Desc.Contains("순간이동"), "the item description explains the teleport");
        }

        public static void Applicable()
        {
            T.Check(!TeleportScroll.Applicable(null), "no rush, no teleport");
            BossRush r = new BossRush(null);
            T.Check(!TeleportScroll.Applicable(r), "an idle rush does not offer the scroll");
        }
    }
}
