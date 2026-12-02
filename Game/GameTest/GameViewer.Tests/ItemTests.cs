using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Audio;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using Core.Ui;
using GameViewer.Core.World;

namespace GameViewer.Tests
{
    /// <summary>가방 현황/소모품 사용 패킷, 월드 반영, 물약 단축키 선택, 데모의 물약 흉내.</summary>
    public static class ItemTests
    {
        const ulong Self = 100;

        static WorldModel NewWorld()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = new WorldModel(d, Self);
            w.InitSelf(10, 10, 1, 0);
            return w;
        }

        static void Apply(WorldModel w, byte[] pkt, long now) { w.Apply(ServerPackets.F(pkt), now); }

        static byte[] Inv(params uint[] idCount)
        {
            ZcInventoryNotify n = new ZcInventoryNotify { ItemIds = new uint[idCount.Length / 2], Counts = new uint[idCount.Length / 2] };
            for (int i = 0; i < idCount.Length / 2; ++i) { n.ItemIds[i] = idCount[i * 2]; n.Counts[i] = idCount[i * 2 + 1]; }
            return n.ToBytes();
        }

        static byte[] Res(byte result, uint item, uint remaining, uint group, uint cd)
        {
            return new ZcItemUseResNotify { Result = result, ItemId = item, Remaining = remaining, CooldownGroup = group, CooldownMs = cd }.ToBytes();
        }

        static uint U32(byte[] b, int o) { return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)); }

        public static void Packets()
        {
            byte[] req = ZcItemUseReq.ToBytes(1003);
            T.Eq(8, req.Length, "use request size");
            T.Eq(2040, req[2] | (req[3] << 8), "use request type");
            T.Eq(1003, (int)U32(req, 4), "use request item id");

            byte[] res = Res(ItemUseResult.Cooldown, 1003, 4, 1, 750);
            T.Eq(24, res.Length, "use result size (same as the server's ZcItemUseResNotify.Size)");
            T.Eq(2041, res[2] | (res[3] << 8), "use result type");
            T.Check(res[4] == ItemUseResult.Cooldown && U32(res, 8) == 1003 && U32(res, 12) == 4 && U32(res, 16) == 1 && U32(res, 20) == 750, "use result layout: result@4 item@8 remaining@12 group@16 cooldown@20");
            ZcItemUseResNotify back = ZcItemUseResNotify.Parse(res);
            T.Check(back.Result == ItemUseResult.Cooldown && back.ItemId == 1003 && back.Remaining == 4 && back.CooldownGroup == 1 && back.CooldownMs == 750, "use result round trip");

            byte[] inv = Inv(1001, 3, 1002, 9);
            T.Eq(408, inv.Length, "inventory size (8 + 50 entries x 8, same as the server's ZcInventoryNotify.Size)");
            T.Eq(2042, inv[2] | (inv[3] << 8), "inventory type");
            T.Check(inv[4] == 2 && U32(inv, 8) == 1001 && U32(inv, 12) == 3 && U32(inv, 16) == 1002 && U32(inv, 20) == 9, "inventory layout: count@4 then (item, count) pairs from @8");
            ZcInventoryNotify ib = ZcInventoryNotify.Parse(inv);
            T.Check(ib.ItemIds.Length == 2 && ib.ItemIds[1] == 1002 && ib.Counts[0] == 3, "inventory round trip");
            byte[] bad = (byte[])inv.Clone(); bad[4] = 51;
            bool threw = false; try { ZcInventoryNotify.Parse(bad); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "an inventory with too many entries is rejected");

            // 가방 확장 단계는 가방 현황의 헤더(@5)에 실린다
            ZcInventoryNotify withStep = new ZcInventoryNotify { BagStep = 2, ItemIds = new uint[] { 1001 }, Counts = new uint[] { 3 } };
            byte[] ws = withStep.ToBytes();
            T.Check(ws[4] == 1 && ws[5] == 2, "inventory layout: count@4 bagStep@5");
            T.Eq(2, ZcInventoryNotify.Parse(ws).BagStep, "inventory bag step round trip");

            // 가방 확장 요청/결과(2089/2090)와 규칙
            byte[] expandReq = ZcBagExpandReq.ToBytes();
            T.Check(expandReq.Length == 4 && (expandReq[2] | (expandReq[3] << 8)) == 2089, "bag expand request: header only, type 2089");
            byte[] eres = new ZcBagExpandRes { Result = 0, Step = 2, Slots = 36, NextCost = 150 }.ToBytes();
            T.Eq(12, eres.Length, "bag expand result size (same as the server's ZcBagExpandRes.Size)");
            T.Eq(2090, eres[2] | (eres[3] << 8), "bag expand result type");
            ZcBagExpandRes eb = ZcBagExpandRes.Parse(eres);
            T.Check(eb.Result == 0 && eb.Step == 2 && eb.Slots == 36 && eb.NextCost == 150, "bag expand result round trip");
            T.Check(BagRules.MaxStep == 3 && BagRules.SlotsAt(0) == 24 && BagRules.SlotsAt(3) == 42 && BagRules.SlotsAt(9) == 42, "bag rules: 24 -> 30 -> 36 -> 42, clamped");
            T.Check(BagRules.CostToNext(0) == 50 && BagRules.CostToNext(1) == 100 && BagRules.CostToNext(2) == 150 && BagRules.CostToNext(3) == 0, "bag expand cost is base x step, 0 at the end");
        }

        public static void WorldApplies()
        {
            WorldModel w = NewWorld();
            T.Check(!w.ItemsKnown && w.ItemCount(1001) == 0, "nothing known before the server tells");
            Apply(w, Inv(1001, 3, 1002, 1, 1003, 1), 100);
            T.Check(w.ItemsKnown && w.ItemCount(1001) == 3 && w.ItemCount(1002) == 1 && w.ItemCount(1004) == 0, "the bag snapshot is applied");

            Apply(w, new ZcItemGainNotify { ItemId = 1001, Count = 2, Total = 5 }.ToBytes(), 200);
            T.Eq(5, (int)w.ItemCount(1001), "picking up updates the total");

            Apply(w, Res(ItemUseResult.Ok, 1001, 4, 1, 1000), 1000);
            T.Eq(4, (int)w.ItemCount(1001), "a successful use drops the count");
            T.Check(w.ItemCooldownLeftMs(1001, 1000) == 1000 && w.ItemCooldownLeftMs(1001, 1400) == 600 && w.ItemCooldownLeftMs(1001, 2000) == 0, "the cooldown counts down and ends");
            T.Eq(0, (int)w.ItemCooldownLeftMs(1003, 1400), "an item whose group the client has not seen yet is not blocked here (the server decides)");
            T.Eq(0, (int)w.ItemCooldownLeftMs(1002, 1400), "another group is not blocked");

            int logs = w.Log.Count;
            Apply(w, Res(ItemUseResult.Cooldown, 1003, 1, 1, 300), 1500);
            T.Check(w.ItemCount(1003) == 1 && w.LastItemResult == ItemUseResult.Cooldown && w.LastItemId == 1003 && w.Log.Count == logs + 1, "a refused use keeps the count and logs why");
            T.Eq(300, (int)w.ItemCooldownLeftMs(1003, 1500), "the remaining time comes from the refusal");

            Apply(w, Res(ItemUseResult.Ok, 1002, 0, 2, 1000), 3000);
            T.Check(w.ItemCount(1002) == 0 && !w.Items.ContainsKey(1002), "a used-up item leaves the bag");

            w.Clear();
            T.Check(!w.ItemsKnown && w.Items.Count == 0 && w.ItemCooldownLeftMs(1001, 3100) == 0, "clearing the world forgets the bag and cooldowns");
        }

        public static void PotionPick()
        {
            WorldModel w = NewWorld();
            T.Eq(1001, (int)PotionBar.Pick(w, true), "an empty bag still points at the basic hp potion");
            Apply(w, Inv(1003, 2), 0);
            T.Eq(1003, (int)PotionBar.Pick(w, true), "the advanced potion is used when it is all there is");
            Apply(w, Inv(1001, 1, 1003, 2, 1002, 4), 0);
            T.Eq(1001, (int)PotionBar.Pick(w, true), "the basic potion goes first");
            T.Eq(3, (int)PotionBar.Total(w, true), "hp potions are totalled across grades");
            T.Eq(1002, (int)PotionBar.Pick(w, false), "mana potion");
            T.Eq(4, (int)PotionBar.Total(w, false), "mana potions are totalled");

            KeyBindings k = new KeyBindings();
            T.Check(k.Get(BindAction.PotionHp) != k.Get(BindAction.PotionMp) && KeyBindings.ActionName(BindAction.PotionHp) == "체력 물약" && KeyBindings.ActionName(BindAction.PotionMp) == "마나 물약", "the two potion actions have their own keys and names");
        }

        /// <summary>일반/고급 물약 선택 규칙(정책별), 설정 저장/복원, 기준 아래에서 자동으로 한 번만 쓰는지.</summary>
        public static void PotionPolicyAndAuto()
        {
            WorldModel w = NewWorld();
            Apply(w, Inv(1001, 3, 1003, 2, 1002, 4, 1005, 1), 0);
            T.Eq(1001, (int)PotionBar.Pick(w, true, PotionPolicy.NormalFirst, 100), "normal first picks the normal hp potion");
            T.Eq(1003, (int)PotionBar.Pick(w, true, PotionPolicy.GrandFirst, 100), "grand first picks the grand hp potion");
            T.Eq(1005, (int)PotionBar.Pick(w, false, PotionPolicy.GrandFirst, 100), "grand first picks the grand mana potion");
            T.Eq(1001, (int)PotionBar.Pick(w, true, PotionPolicy.GrandWhenCritical, 60), "critical policy keeps normal potions while healthy");
            T.Eq(1003, (int)PotionBar.Pick(w, true, PotionPolicy.GrandWhenCritical, PotionBar.CriticalPercent), "critical policy switches to the grand potion at the critical line");
            Apply(w, Inv(1003, 2), 0);
            T.Eq(1003, (int)PotionBar.Pick(w, true, PotionPolicy.NormalFirst, 100), "normal first falls back to the grand potion when there is no normal one");
            T.Check(PotionBar.IsGrand(1003) && PotionBar.IsGrand(1005) && !PotionBar.IsGrand(1001) && !PotionBar.IsGrand(1002), "grand potions are told apart");

            ViewSettings st = new ViewSettings();
            T.Check(st.AutoPotionHp && st.AutoPotionMp && st.AutoPotionHpPercent == 50 && st.AutoPotionMpPercent == 30 && st.PotionPolicy == PotionPolicy.NormalFirst, "auto potion defaults");
            st.AutoPotionHp = false; st.AutoPotionMpPercent = 55; st.PotionPolicy = PotionPolicy.GrandWhenCritical;
            ViewSettings back = new ViewSettings(); T.Check(back.FromJson(st.ToJson()), "settings json parses");
            T.Check(!back.AutoPotionHp && back.AutoPotionMp && back.AutoPotionMpPercent == 55 && back.PotionPolicy == PotionPolicy.GrandWhenCritical, "auto potion settings survive a round trip");
            back.AutoPotionHpPercent = 5; back.AutoPotionMpPercent = 500; back.Normalize();
            T.Check(back.AutoPotionHpPercent == 10 && back.AutoPotionMpPercent == 90, "thresholds are clamped to 10..90");

            ViewerConfig c = new ViewerConfig(); c.DataDir = Program.Dir("GameData"); c.ZoneId = 1; c.HeroId = 1; c.CharId = 5;
            ViewerSession s = new ViewerSession(c, GameData.Load(c.DataDir, c.ZoneId));
            List<uint> used = new List<uint>();
            s.SendOverride = delegate (byte[] p) { if (p.Length >= ZcItemUseReq.Size && (p[2] | (p[3] << 8)) == ZcItemUseReq.Type) used.Add(U32(p, 4)); return true; };
            long now = 200000;
            s.EnterOffline(100, 100, "test", now);
            AutoPotion ap = new AutoPotion(s);
            ViewSettings cfg = new ViewSettings();
            Apply(s.World, Inv(1001, 5, 1003, 2, 1002, 5, 1005, 1), now);
            Entity me = s.World.Self; me.MaxHp = 1000; me.Hp = 900; s.World.MyMaxMp = 100; s.World.MyMp = 100;
            ap.Update(cfg, now); T.Eq(0, used.Count, "nothing is used while hp and mp are above the lines");
            me.Hp = 400; ap.Update(cfg, now);
            T.Check(used.Count == 1 && used[0] == 1001, "below the hp line the normal potion is used");
            ap.Update(cfg, now + 100); T.Eq(1, used.Count, "the same request is not repeated while waiting for the server");
            ap.Update(cfg, now + AutoPotion.RetryMs + 1); T.Eq(2, used.Count, "it tries again after the retry interval");
            cfg.AutoPotionHp = false; ap.Update(cfg, now + 5000); T.Eq(2, used.Count, "turning auto hp off stops it");
            cfg.AutoPotionHp = true; cfg.PotionPolicy = PotionPolicy.GrandFirst; me.Hp = 200; ap.Update(cfg, now + 9000);
            T.Check(used.Count == 3 && used[2] == 1003, "grand first uses the grand potion");
            s.World.MyMp = 20; ap.Update(cfg, now + 9000);
            T.Check(used.Count == 4 && used[3] == 1005, "below the mp line the grand mana potion is used (grand first)");
            me.Hp = 1000; cfg.AutoPotionMp = false; s.World.MyMp = 5; ap.Update(cfg, now + 20000); T.Eq(4, used.Count, "turning auto mp off stops it");
            me.Dead = true; me.Hp = 0; cfg.AutoPotionMp = true; ap.Update(cfg, now + 30000); T.Eq(4, used.Count, "nothing is used while dead");
        }

        public static void PickupFlow()
        {
            ViewerConfig c = new ViewerConfig(); c.DataDir = Program.Dir("GameData"); c.ZoneId = 1; c.HeroId = 1; c.CharId = 5;
            ViewerSession s = new ViewerSession(c, GameData.Load(c.DataDir, c.ZoneId));
            List<ulong> picked = new List<ulong>();
            int moves = 0;
            s.SendOverride = delegate (byte[] p)
            {
                int type = p[2] | (p[3] << 8);
                if (type == (int)ZonePacketType.ZcPickupReq) picked.Add(BitConverter.ToUInt64(p, 4));
                else if (type == (int)ZonePacketType.ZcMoveReq) ++moves;
                return true;
            };
            long now = 300000;
            s.EnterOffline(100, 100, "test", now);
            Entity me = s.World.Self; float mx, my; me.PosAt(now, out mx, out my);
            Func<ulong, float, float, Entity> drop = delegate (ulong id, float dx, float dy)
            {
                Entity e = new Entity { Id = id, Type = (byte)EntityType.Item, TemplateId = 1001, MaxHp = 2, X = mx + dx, Y = my + dy };
                s.World.Entities[id] = e; return e;
            };
            ItemPicker pk = new ItemPicker(s);
            ViewSettings cfg = new ViewSettings();

            drop(900001, 1.0f, 0f); drop(900002, 12f, 0f);
            pk.Update(cfg, now);
            T.Check(picked.Count == 1 && picked[0] == 900001, "auto pickup takes the item next to me and ignores the far one");
            pk.Update(cfg, now + 100); T.Eq(1, picked.Count, "the same request is not repeated while waiting for the server");
            pk.Update(cfg, now + ItemPicker.RetryMs + 1); T.Eq(2, picked.Count, "it asks again after the retry interval if the item is still there");
            cfg.AutoPickup = false; pk.Update(cfg, now + 5000); T.Eq(2, picked.Count, "turning auto pickup off stops it");

            // 서버가 거부하면 한동안 다시 요청하지 않는다
            cfg.AutoPickup = true;
            Apply(s.World, new ZcPickupRejectNotify { EntityId = 900001, Reason = PickupRejectReason.NotOwner }.ToBytes(), now + 6000);
            T.Check(s.World.PickupBlocked(900001, now + 6100), "a refused item is blocked for a while");
            pk.Update(cfg, now + 6100); T.Eq(2, picked.Count, "a blocked item is not requested again");
            pk.Update(cfg, now + 9100); T.Eq(3, picked.Count, "it is requested again once the block ends");
            s.World.Entities.Remove(900001);

            // 줍지 못하는 아이템(판다 먹이 등)은 사라질 때까지 다시 요청하지 않고, 사라지면 기록을 비운다
            drop(900007, 1.0f, 0f);
            Apply(s.World, new ZcPickupRejectNotify { EntityId = 900007, Reason = PickupRejectReason.NotFound }.ToBytes(), now + 6000);
            T.Check(s.World.PickupBlocked(900007, now + 6000 + 3600000), "a refused food item stays blocked while it lies there");
            int pre = picked.Count; pk.Update(cfg, now + 30000);
            T.Check(picked.Count == pre || picked[picked.Count - 1] != 900007, "it is not requested again");
            Apply(s.World, new ZcDespawnNotify { EntityId = 900007 }.ToBytes(), now + 31000);
            T.Check(!s.World.PickupBlocked(900007, now + 31000), "the block is dropped when the item disappears");

            // 눌러서 줍기: 멀면 걸어가고, 닿으면 줍기를 요청한다
            cfg.AutoPickup = false;
            int before = moves;
            pk.Request(900002, now + 10000); pk.Update(cfg, now + 10000);
            T.Check(moves == before + 1 && pk.Target == 900002 && picked.Count == 3, "a far item makes me walk toward it first");
            pk.Update(cfg, now + 10100); T.Eq(before + 1, moves, "the destination is not re-sent every frame");
            pk.Update(cfg, now + 10000 + ItemPicker.MoveRetryMs + 1); T.Eq(before + 2, moves, "but it is re-sent after the move retry interval");
            s.World.Entities[900002].X = mx + 1.5f;
            pk.Update(cfg, now + 11000);
            T.Check(picked.Count == 4 && picked[3] == 900002, "once in reach the pickup is requested");
            s.World.Entities.Remove(900002);
            pk.Update(cfg, now + 12000); T.Eq(0, (int)pk.Target, "the target is dropped when the item disappears");

            // 가방이 가득 찼다는 거부는 알림 로그를 남긴다
            drop(900003, 1.0f, 0f);
            Apply(s.World, new ZcPickupRejectNotify { EntityId = 900003, Reason = PickupRejectReason.InventoryFull }.ToBytes(), now + 13000);
            bool logged = false; foreach (LogLine l in s.World.Log) if (l.Text.IndexOf("가득") >= 0) logged = true;
            T.Check(logged, "a full bag is announced in the log");
            T.Check(new ViewSettings().AutoPickup, "auto pickup is on by default");
            ViewSettings st = new ViewSettings(); st.AutoPickup = false;
            ViewSettings back = new ViewSettings(); back.FromJson(st.ToJson());
            T.Check(!back.AutoPickup, "auto pickup setting survives a round trip");
        }

        public static void PickupFx()
        {
            WorldModel w = NewWorld();
            long now = 400000;
            Entity me = w.Self; float mx, my; me.PosAt(now, out mx, out my);
            Func<ulong, uint, float, Entity> drop = delegate (ulong id, uint item, float dx)
            {
                Entity e = new Entity { Id = id, Type = (byte)EntityType.Item, TemplateId = item, MaxHp = 2, X = mx + dx, Y = my };
                w.Entities[id] = e; return e;
            };
            // 내 근처에서 사라지고 같은 아이템의 획득 통지가 오면 "내가 주웠다"
            drop(910001, 1001, 1.5f);
            Apply(w, new ZcDespawnNotify { EntityId = 910001 }.ToBytes(), now);
            T.Eq(1, w.ItemFlies.Count, "an item vanishing next to me starts a fly effect");
            T.Check(!w.ItemFlies[0].Mine, "it is not mine until the server confirms");
            Apply(w, new ZcItemGainNotify { ItemId = 1001, Count = 2, Total = 7 }.ToBytes(), now + 40);
            T.Check(w.ItemFlies[0].Mine, "the gain notice makes the fly effect mine");
            T.Eq(1, w.Toasts.Items.Count, "a gain adds a toast");
            int grade;
            T.Check(w.TakePickupSound(out grade) && grade == 0, "a common item asks for the common pickup sound");
            T.Check(!w.TakePickupSound(out grade), "the sound request is consumed");

            // 같은 아이템을 연달아 얻으면 한 줄에 합친다. 다른 아이템은 새 줄
            Apply(w, new ZcItemGainNotify { ItemId = 1001, Count = 1, Total = 8 }.ToBytes(), now + 500);
            T.Check(w.Toasts.Items.Count == 1 && w.Toasts.Items[0].Count == 3, "the same item merges into one toast");
            Apply(w, new ZcItemGainNotify { ItemId = 1003, Count = 1, Total = 1 }.ToBytes(), now + 600);
            T.Eq(2, w.Toasts.Items.Count, "another item gets its own toast");
            T.Check(w.TakePickupSound(out grade) && grade == 1, "a better item asks for the better sound");
            w.Update(now + 600 + ItemToasts.LifeMs + 10); T.Eq(0, w.Toasts.Items.Count, "toasts expire");
            w.Update(now + ItemFly.LifeMs + 100); T.Eq(0, w.ItemFlies.Count, "fly effects are cleaned up");

            // 먼 곳에서 사라지거나 내가 얻지 않은 아이템은 내 것으로 확정되지 않는다
            drop(910002, 1001, 30f);
            Apply(w, new ZcDespawnNotify { EntityId = 910002 }.ToBytes(), now + 2000);
            T.Eq(0, w.ItemFlies.Count, "an item vanishing far away has no fly effect");
            drop(910003, 1002, 2f);
            Apply(w, new ZcDespawnNotify { EntityId = 910003 }.ToBytes(), now + 3000);
            Apply(w, new ZcItemGainNotify { ItemId = 1001, Count = 1, Total = 9 }.ToBytes(), now + 3040);
            T.Check(w.ItemFlies.Count == 1 && !w.ItemFlies[0].Mine, "a gain of a different item does not claim it");

            // 토스트 상한
            ItemToasts tt = new ItemToasts();
            for (uint i = 1; i <= 9; ++i) tt.Add(5000 + i, 1, now);
            T.Eq(ItemToasts.MaxCount, tt.Items.Count, "the toast list is capped");

            // 효과음 4종
            foreach (SfxKind k in new SfxKind[] { SfxKind.PickupCommon, SfxKind.PickupGood, SfxKind.PickupRare, SfxKind.PickupEpic })
                T.Check(SfxSynth.Make(k, SfxSynth.DefaultRate).Length > 500, k + " synthesizes");
        }

        public static void ServerBag()
        {
            UiBag bag = new UiBag(ItemCatalog.Demo(), 30, 24);
            int changes = 0; bag.Changed += delegate { ++changes; };
            Dictionary<uint, uint> own = new Dictionary<uint, uint>();
            own[1001] = 150; own[1002] = 5; own[2001] = 1;
            bag.SyncFrom(own);
            T.Check(bag.CountOf(1001) == 150 && bag.CountOf(1002) == 5 && bag.CountOf(2001) == 1, "the bag shows what the server says");
            T.Eq(4, bag.Used, "150 potions (stack 99) take two slots");
            T.Eq(1, changes, "one sync is one change notice");
            bag.SyncFrom(own); T.Eq(1, changes, "syncing the same list again changes nothing");

            // 칸 위치는 지켜지고 수량만 바뀐다
            int slot1002 = -1; for (int i = 0; i < 24; ++i) if (bag.Id[i] == 1002) slot1002 = i;
            bag.Move(slot1002, 20);
            own[1002] = 3; own[3001] = 7;
            bag.SyncFrom(own);
            T.Check(bag.Id[20] == 1002 && bag.Cnt[20] == 3, "a moved item stays where I put it and only its count changes");
            T.Eq(7, (int)bag.CountOf(3001), "a new item is added");
            own.Remove(1001);
            bag.SyncFrom(own);
            T.Check(bag.CountOf(1001) == 0 && bag.CountOf(1002) == 3, "an item the server no longer lists disappears from every slot");
            bag.Clear(); T.Eq(0, bag.Used, "clear empties the bag");

            // 서버 백엔드: 소모품은 서버에 사용을 요청하고, 장비/버리기는 이유를 알려 주며 막는다
            ViewerConfig c = new ViewerConfig(); c.DataDir = Program.Dir("GameData"); c.ZoneId = 1; c.HeroId = 1; c.CharId = 5;
            ViewerSession s = new ViewerSession(c, GameData.Load(c.DataDir, c.ZoneId));
            List<uint> used = new List<uint>();
            s.SendOverride = delegate (byte[] p) { if (p.Length >= ZcItemUseReq.Size && (p[2] | (p[3] << 8)) == ZcItemUseReq.Type) used.Add(U32(p, 4)); return true; };
            s.EnterOffline(100, 100, "test", 500000);
            ServerInventoryBackend be = new ServerInventoryBackend(bag, delegate { return s; });
            own.Clear(); own[1001] = 4; own[2001] = 1; bag.SyncFrom(own);
            int p1001 = -1, p2001 = -1; for (int i = 0; i < 24; ++i) { if (bag.Id[i] == 1001) p1001 = i; if (bag.Id[i] == 2001) p2001 = i; }
            UiResult r = null;
            be.Use(p1001, delegate (UiResult x) { r = x; });
            T.Check(r != null && r.Ok && used.Count == 1 && used[0] == 1001, "using a potion asks the server");
            be.Use(p2001, delegate (UiResult x) { r = x; });
            T.Check(!r.Ok && r.Message.Length > 0 && used.Count == 1, "equipment is refused with a reason and nothing is sent");
            be.Discard(p1001, 1, delegate (UiResult x) { r = x; });
            T.Check(!r.Ok && r.Message.Length > 0 && bag.CountOf(1001) == 4, "discarding is refused and nothing is lost");

            // 월드 모델: 보유 목록이 바뀌면 버전이 오르고, 얻은 아이템은 연출 큐로 나온다
            WorldModel w = NewWorld();
            int v0 = w.ItemsVersion;
            Apply(w, Inv(1001, 3), 1000); T.Check(w.ItemsVersion > v0, "an inventory notice bumps the version");
            int v1 = w.ItemsVersion;
            Apply(w, new ZcItemGainNotify { ItemId = 1001, Count = 2, Total = 5 }.ToBytes(), 2000);
            T.Check(w.ItemsVersion > v1, "a gain bumps the version");
            List<uint> ev = new List<uint>(); w.TakeGainEvents(ev);
            T.Check(ev.Count == 1 && ev[0] == 1001, "the gain is queued for the fly-to-bag effect");
            ev.Clear(); w.TakeGainEvents(ev); T.Eq(0, ev.Count, "the queue is emptied when taken");
        }

        public static void CoinFx()
        {
            WorldModel w = NewWorld();
            long now = 600000;
            Entity me = w.Self; float mx, my; me.PosAt(now, out mx, out my);
            Entity mob = new Entity { Id = 777, Type = (byte)EntityType.Monster, TemplateId = 1, MaxHp = 100, Hp = 100, X = mx + 4f, Y = my + 3f };
            w.Entities[777] = mob;
            Apply(w, new ZcDeathNotify { EntityId = 777, KillerId = Self }.ToBytes(), now);
            Apply(w, new ZcCurrencyNotify { CurrencyId = ZcCurrencyNotify.Gold, Amount = 120, Gained = 120 }.ToBytes(), now + 20);
            List<CoinEvent> ev = new List<CoinEvent>(); w.TakeCoinEvents(ev);
            T.Check(ev.Count == 1 && ev[0].Gained == 120 && ev[0].CurrencyId == ZcCurrencyNotify.Gold, "a gold gain is queued as a coin event");
            T.Check(Math.Abs(ev[0].X - (mx + 4f)) < 0.01f && Math.Abs(ev[0].Y - (my + 3f)) < 0.01f, "the coins start where the monster I killed fell");
            ev.Clear(); w.TakeCoinEvents(ev); T.Eq(0, ev.Count, "the queue is emptied when taken");
            uint g;
            T.Check(w.TakeCoinSound(out g) && g == 120, "the coin sound asks for the biggest gain");
            T.Check(!w.TakeCoinSound(out g), "the sound request is consumed");

            // 처치와 상관없는 획득(오래 지난 뒤)은 내 위치에서 시작한다. 0 획득(입장 때의 현황)은 연출하지 않는다
            Apply(w, new ZcCurrencyNotify { CurrencyId = ZcCurrencyNotify.Gold, Amount = 130, Gained = 10 }.ToBytes(), now + 10000);
            w.TakeCoinEvents(ev);
            T.Check(ev.Count == 1 && Math.Abs(ev[0].X - mx) < 0.01f && Math.Abs(ev[0].Y - my) < 0.01f, "a gain long after a kill starts at my own position");
            ev.Clear();
            Apply(w, new ZcCurrencyNotify { CurrencyId = ZcCurrencyNotify.Gold, Amount = 130, Gained = 0 }.ToBytes(), now + 11000);
            w.TakeCoinEvents(ev); T.Eq(0, ev.Count, "a balance update without a gain has no effect");
            T.Check(SfxSynth.Make(SfxKind.CoinGain, SfxSynth.DefaultRate).Length > 500 && SfxSynth.Make(SfxKind.CoinBig, SfxSynth.DefaultRate).Length > 500, "coin sounds synthesize");

            // 가방 단추 반짝임
            UiDock dock = new UiDock();
            dock.Add("가방", UiIconKind.Bag, null);
            T.Eq(0, (int)(dock.FlashLevel(0, 1000) * 100), "no flash before one is asked for");
            dock.Flash(0, 1000, unchecked((int)0xFF6FD66F));
            T.Check(dock.FlashLevel(0, 1000) > 0.99f, "the flash starts at full strength");
            float mid = dock.FlashLevel(0, 1000 + UiDock.FlashMs / 2);
            T.Check(mid > 0.4f && mid < 0.6f, "it fades out over its duration");
            T.Eq(0, (int)(dock.FlashLevel(0, 1000 + UiDock.FlashMs + 1) * 100), "it is gone after the duration");
            dock.Flash(5, 1000, 0); T.Eq(0, (int)(dock.FlashLevel(5, 1000) * 100), "a button that does not exist is ignored");
            T.Eq(0, dock.Items[0].Accent, "a dock button has no accent color until one is set (drawn as gold)");
            dock.Add("스킬", UiIconKind.Book, null).Accent = unchecked((int)0xFFB985FF);
            T.Check(dock.Items[1].Accent == unchecked((int)0xFFB985FF) && dock.Items[1].Icon == UiIconKind.Book, "a dock button keeps its accent color and icon");
        }

        public static void DemoPotions()
        {
            ViewerConfig cfg = new ViewerConfig(); cfg.DataDir = Program.Dir("GameData"); cfg.HeroId = 1; cfg.CharId = 5000;
            GameData d = GameData.Load(cfg.DataDir, cfg.ZoneId);
            ViewerSession s = new ViewerSession(cfg, d);
            DemoDirector demo = new DemoDirector(s);
            long now = 80000; demo.Start(now);
            Action<int> run = delegate (int n) { for (int i = 0; i < n; ++i) { now += 16; demo.Update(now); s.Update(now); } };
            run(2);
            T.Check(s.World.ItemsKnown && s.World.ItemCount(1001) == 12 && s.World.ItemCount(1002) == 5 && s.World.ItemCount(1003) == 3, "the demo starts with a small bag");

            s.UseItem(1001); run(2);
            T.Check(s.World.ItemCount(1001) == 12 && s.World.LastItemResult == ItemUseResult.NoEffect, "a potion at full hp is refused and not spent");
            s.UseItem(1002); run(2);
            T.Check(s.World.ItemCount(1002) == 5 && s.World.LastItemResult == ItemUseResult.NoEffect, "the demo has no mp, so a mana potion does nothing");
            s.UseItem(4242); run(2);
            T.Check(s.World.LastItemResult == ItemUseResult.NotUsable, "an unknown item is refused");

            s.UseItem(1003); run(2);
            T.Check(s.World.ItemCount(1003) == 2 && s.World.LastItemResult == ItemUseResult.Ok && s.World.ItemCooldownLeftMs(1003, now) > 0, "the advanced potion works at full hp (it also gives a buff) and starts the cooldown");
            T.Check(s.World.Self.HasStatus(16), "the defense buff shows on me");
            s.UseItem(1001); run(2);
            T.Check(s.World.ItemCount(1001) == 12 && s.World.LastItemResult == ItemUseResult.Cooldown, "hp potions share one cooldown");
            run(200);
            T.Check(!s.World.Self.HasStatus(16), "the buff ends after three seconds");
        }
    }
}
