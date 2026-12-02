// 가방 확장 시험: 패킷/규칙, 저장 상태 왕복(단계), 존 연동(칸 수, 비용, 재화 부족, 끝까지 늘림, 복원).
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;
using Game.Persistence;

namespace Game.AccountTests;

internal static class BagTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcBagExpandRes LastRes(ulong sid)
        {
            ZcBagExpandRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == BagPacketType.ExpandRes)
                    ZcBagExpandRes.TryRead(s.Data, out r);
            return r;
        }
        public int Count(ulong sid, ushort type)
        {
            int n = 0;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == type)
                    ++n;
            return n;
        }
        public ZcInventoryNotify LastInventory(ulong sid)
        {
            ZcInventoryNotify r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == ItemPacketType.Inventory)
                    ZcInventoryNotify.TryRead(s.Data, out r);
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Shop.json"))) return p;
        }
        return null;
    }

    public static void Run()
    {
        Wire();
        State();
        Zone();
    }

    private static void Wire()
    {
        Program.Check("가방 확장 패킷: 타입 번호 고정", BagPacketType.ExpandReq == 2089 && BagPacketType.ExpandRes == 2090);
        Program.Check("가방 확장 코드: 값 고정", (int)BagExpandResult.Ok == 0 && (int)BagExpandResult.MaxStep == 1 && (int)BagExpandResult.NotEnough == 2 && (int)BagExpandResult.Dead == 3 && (int)BagExpandResult.Unknown == 4);
        byte[] q = new byte[ZcBagExpandReq.Size];
        new ZcBagExpandReq().Write(q);
        Program.Check("가방 확장 패킷: 요청은 머리글뿐", q.Length == 4 && BinaryPrimitives.ReadUInt16LittleEndian(q) == 4 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(2)) == 2089 && ZcBagExpandReq.TryRead(q, out _));
        byte[] r = new byte[ZcBagExpandRes.Size];
        new ZcBagExpandRes { Result = (byte)BagExpandResult.NotEnough, Step = 2, Slots = 36, NextCost = 150 }.Write(r);
        Program.Check("가방 확장 패킷: 결과 왕복", ZcBagExpandRes.TryRead(r, out ZcBagExpandRes s) && s.Result == 2 && s.Step == 2 && s.Slots == 36 && s.NextCost == 150 && BinaryPrimitives.ReadUInt16LittleEndian(r) == r.Length);

        Program.Check("가방 규칙: 24 -> 30 -> 36 -> 42, 범위 밖은 보정", BagRules.MaxStep == 3 && BagRules.SlotsAt(0) == 24 && BagRules.SlotsAt(1) == 30 && BagRules.SlotsAt(3) == 42 && BagRules.SlotsAt(99) == 42 && BagRules.SlotsAt(-1) == 24);
        Program.Check("가방 규칙: 비용은 기본값 x 단계(50/100/150), 끝에서는 0", BagRules.CostToNext(0) == 50 && BagRules.CostToNext(1) == 100 && BagRules.CostToNext(2) == 150 && BagRules.CostToNext(3) == 0);
        Program.Check("가방 규칙: 가장 큰 칸 수가 저장/통지 크기와 맞다", GameConsts.MaxInventorySlots == 42 && PlayerState.MaxItems >= GameConsts.MaxInventorySlots + PlayerState.NoSlotReserve && ZcInventoryNotify.MaxEntries == (int)GameConsts.MaxInventorySlots + PlayerState.NoSlotReserve && GameConsts.BagExpandCurrencyId == 3);

        ZcInventoryNotify n = new ZcInventoryNotify { Count = 1, BagStep = 2, ItemIds = new uint[] { 1001 }, Counts = new uint[] { 3 } };
        byte[] nb = new byte[ZcInventoryNotify.Size];
        n.Write(nb);
        Program.Check("가방 현황: 확장 단계가 머리글(@5)에 실려 왕복한다", nb[5] == 2 && ZcInventoryNotify.TryRead(nb, out ZcInventoryNotify g) && g.BagStep == 2 && g.Count == 1 && g.ItemIds[0] == 1001);
    }

    private static void State()
    {
        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12, BagStep = 2 };
        for (uint i = 0; i < 36; ++i)
            st.Items.Add(new KeyValuePair<uint, uint>(5000 + i, i + 1));
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("가방 저장: 단계와 확장한 칸의 아이템이 와이어로 왕복한다", ok && got.State.BagStep == 2 && got.State.Items.Count == 36 && got.State.Items[35].Key == 5035 && got.State.Items[35].Value == 36);

        PlayerState big = new PlayerState { CharId = 8, HeroId = 1, BagStep = 200 };
        byte[] b2 = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = big }.Write(b2);
        Program.Check("가방 저장: 범위를 벗어난 단계는 최대 단계로 보정된다", ZoneStateSave.TryRead(b2, out ZoneStateSave g2) && g2.State.BagStep == BagRules.MaxStep);

        PlayerState copy = PlayerStateCopy.Clone(st);
        ulong[] a = PlayerStateFingerprint.Compute(st);
        ulong[] c = PlayerStateFingerprint.Compute(copy);
        Program.Check("가방 저장: 복사본에 단계가 들어가고 지문이 같다", copy.BagStep == 2 && a[PlayerStateFingerprint.Player] == c[PlayerStateFingerprint.Player]);
        copy.BagStep = 3;
        Program.Check("가방 저장: 단계가 바뀌면 플레이어 구역 지문이 달라진다(저장 대상이 된다)", PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Player] != a[PlayerStateFingerprint.Player]);
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("가방 확장 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null)
        {
            Program.Check("가방 확장 존: 데이터 로드", false);
            return;
        }

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        zone.GuardEnabled = false;
        zone.UnixSeconds = () => 20000L * 86400;

        const ulong S = 9401, C = 990601;
        PlayerState st = new PlayerState { CharId = C, HeroId = 1, Level = 12 };
        st.Wallet.Add(new KeyValuePair<uint, uint>(3, 120));
        for (uint i = 0; i < 24; ++i)
            st.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        zone.HandleRestore(st);
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        Program.Check("가방 확장 존: 새 캐릭터는 24칸이고 입장 때 단계 0 을 알린다", p.BagStep == 0 && p.Inventory.Capacity == 24 && p.Inventory.SlotCount == 24 && link.LastInventory(S).BagStep == 0);
        Program.Check("가방 확장 존: 가득 찬 24칸에는 새 종류를 못 넣는다", !p.Inventory.TryAdd(6000, 1, out _));

        void Expand()
        {
            byte[] b = new byte[ZcBagExpandReq.Size];
            new ZcBagExpandReq().Write(b);
            zone.HandleClientPacket(S, b);
        }

        Expand();
        ZcBagExpandRes r = link.LastRes(S);
        Program.Check("가방 확장 존: 첫 확장은 50 을 내고 30칸이 된다", r.Result == 0 && r.Step == 1 && r.Slots == 30 && r.NextCost == 100 && p.BagStep == 1 && p.Inventory.Capacity == 30 && p.Wallet[3] == 70);
        Program.Check("가방 확장 존: 성공하면 가방 현황(단계 1)과 재화 통지가 따라온다", link.LastInventory(S).BagStep == 1 && link.Count(S, ItemPacketType.Inventory) == 2 && link.Count(S, CurrencyPacketType.Notify) >= 1);
        Program.Check("가방 확장 존: 늘어난 칸에 새 종류를 넣을 수 있다(기존 아이템은 그대로)", p.Inventory.TryAdd(6000, 1, out _) && p.Inventory.SlotCount == 25 && p.Inventory.GetCount(5000) == 1);

        Expand();
        r = link.LastRes(S);
        Program.Check("가방 확장 존: 재화가 모자라면 거부하고 아무것도 바뀌지 않는다(두 번째는 100 필요)", r.Result == (byte)BagExpandResult.NotEnough && r.Step == 1 && r.Slots == 30 && r.NextCost == 100 && p.BagStep == 1 && p.Wallet[3] == 70 && link.Count(S, ItemPacketType.Inventory) == 2);

        p.Wallet[3] = 1000;
        Expand(); Expand();
        r = link.LastRes(S);
        Program.Check("가방 확장 존: 100 + 150 을 내고 42칸이 된다", r.Result == 0 && r.Step == 3 && r.Slots == 42 && r.NextCost == 0 && p.BagStep == 3 && p.Inventory.Capacity == 42 && p.Wallet[3] == 1000 - 100 - 150);

        Expand();
        r = link.LastRes(S);
        Program.Check("가방 확장 존: 끝까지 늘렸으면 거부(재화 유지)", r.Result == (byte)BagExpandResult.MaxStep && r.Step == 3 && p.Wallet[3] == 750 && p.BagStep == 3);

        // 저장 상태에 단계가 담기고, 단계에 맞는 칸 수로 복원된다.
        PlayerState snap = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p })!;
        Program.Check("가방 확장 존: 스냅샷에 단계가 담긴다", snap.BagStep == 3 && snap.Items.Count == 25);

        const ulong S2 = 9402, C2 = 990602;
        PlayerState st2 = new PlayerState { CharId = C2, HeroId = 1, Level = 12, BagStep = 2 };
        for (uint i = 0; i < 36; ++i)
            st2.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        zone.HandleRestore(st2);
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("가방 확장 존: 복원하면 단계에 맞는 칸 수(36)로 모든 아이템이 돌아온다", p2.BagStep == 2 && p2.Inventory.Capacity == 36 && p2.Inventory.SlotCount == 36 && link.LastInventory(S2).BagStep == 2 && link.LastInventory(S2).Count == 36);
        Program.Check("가방 확장 존: 36칸이 찬 뒤에는 새 종류를 못 넣는다", !p2.Inventory.TryAdd(6000, 1, out _));

        const ulong S3 = 9403, C3 = 990603;
        PlayerState st3 = new PlayerState { CharId = C3, HeroId = 1, Level = 12 };
        zone.HandleRestore(st3);
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        byte[] bq = new byte[ZcBagExpandReq.Size];
        new ZcBagExpandReq().Write(bq);
        zone.HandleClientPacket(S3, bq);
        Program.Check("가방 확장 존: 재화가 없는 새 캐릭터는 거부된다", link.LastRes(S3).Result == (byte)BagExpandResult.NotEnough && p3.BagStep == 0 && p3.Inventory.Capacity == 24);
    }
}
