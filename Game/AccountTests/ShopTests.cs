// 상점 시험: 패킷/저장 상태 왕복, 데이터 검증, 존 연동(구매, 일일 한도와 날짜 경계, 가방/재화 거부, 경험치 물약).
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

internal static class ShopTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcShopBuyRes Last(ulong sid)
        {
            ZcShopBuyRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == ShopPacketType.BuyRes)
                    ZcShopBuyRes.TryRead(s.Data, out r);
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
        Validation();
        Zone();
    }

    private static void Wire()
    {
        byte[] b = new byte[ZcShopBuyReq.Size];
        new ZcShopBuyReq { ProductId = 7, Quantity = 3 }.Write(b);
        Program.Check("상점 패킷: 구매 요청 왕복", ZcShopBuyReq.TryRead(b, out ZcShopBuyReq q) && q.ProductId == 7 && q.Quantity == 3 && BinaryPrimitives.ReadUInt16LittleEndian(b) == b.Length);
        byte[] r = new byte[ZcShopBuyRes.Size];
        new ZcShopBuyRes { Result = (byte)ShopBuyResult.LimitReached, ProductId = 7, Quantity = 0, DailyLeft = 2 }.Write(r);
        Program.Check("상점 패킷: 결과 왕복", ZcShopBuyRes.TryRead(r, out ZcShopBuyRes s) && s.Result == 5 && s.ProductId == 7 && s.DailyLeft == 2);
        Program.Check("상점 결과 코드: 값 고정", (int)ShopBuyResult.Ok == 0 && (int)ShopBuyResult.Unknown == 1 && (int)ShopBuyResult.BadQuantity == 2 && (int)ShopBuyResult.Dead == 3 && (int)ShopBuyResult.NotEnough == 4 && (int)ShopBuyResult.LimitReached == 5 && (int)ShopBuyResult.BagFull == 6);

        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12 };
        st.ShopBuys.Add(new ShopBuyRecord(1, 20000, 3));
        st.ShopBuys.Add(new ShopBuyRecord(2, 20000, 5));
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("상점 저장: 구매 기록 와이어 왕복", ok && got.State.ShopBuys.Count == 2 && got.State.ShopBuys[0].ProductId == 1 && got.State.ShopBuys[0].Day == 20000 && got.State.ShopBuys[1].Count == 5);
        int countPos = buf.Length - (4 + PlayerState.MaxShopLimits * 12);
        buf[countPos] = (byte)(PlayerState.MaxShopLimits + 1);
        Program.Check("상점 저장: 깨진 개수는 거부", !ZoneStateSave.TryRead(buf, out _));
        PlayerState copy = PlayerStateCopy.Clone(st);
        Program.Check("상점 저장: 복사/지문에 구매 기록이 들어간다", copy.ShopBuys.Count == 2
            && PlayerStateFingerprint.Compute(st)[PlayerStateFingerprint.ShopBuys] == PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.ShopBuys]
            && (copy.ShopBuys[0] = new ShopBuyRecord(1, 20000, 4)) is var _
            && PlayerStateFingerprint.Compute(st)[PlayerStateFingerprint.ShopBuys] != PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.ShopBuys]);
    }

    private static void Validation()
    {
        CurrencyData cur = new CurrencyData();
        cur.AddCurrency(new CurrencyData.Currency { Id = 1, Name = "gold", MaxAmount = 1000 });
        cur.AddCurrency(new CurrencyData.Currency { Id = 2, Name = "paid", MaxAmount = 1000, Paid = true });
        ConsumableData con = new ConsumableData();
        con.Add(new ConsumableTemplate { ItemId = 10, Name = "p", HeroExp = 5 });
        ShopData Make(Action<ShopData.Product> tweak)
        {
            ShopData d = new ShopData();
            ShopData.Product p = new ShopData.Product { Id = 1, ItemId = 10, Count = 1, CurrencyId = 1, Price = 10 };
            tweak(p);
            d.Add(p);
            return d;
        }
        bool Valid(ShopData d) => d.Validate(cur, con, 9999, 2, out _);
        Program.Check("상점 검증: 정상", Valid(Make(p => { })));
        Program.Check("상점 검증: 없는 재화 거부", !Valid(Make(p => p.CurrencyId = 9)));
        Program.Check("상점 검증: 유료 재화 거부", !Valid(Make(p => p.CurrencyId = 2)));
        Program.Check("상점 검증: 가격 0/상한 초과 거부", !Valid(Make(p => p.Price = 0)) && !Valid(Make(p => p.Price = 1001)) && Valid(Make(p => p.Price = 1000)));
        Program.Check("상점 검증: 소모품이 아닌 아이템 거부", !Valid(Make(p => p.ItemId = 11)));
        Program.Check("상점 검증: 수량 범위", !Valid(Make(p => p.Count = 0)) && !Valid(Make(p => p.Count = 10000)));
        ShopData many = new ShopData();
        for (uint i = 1; i <= 3; ++i)
            many.Add(new ShopData.Product { Id = i, ItemId = 10, Count = 1, CurrencyId = 1, Price = 1, DailyLimit = 1 });
        Program.Check("상점 검증: 일일 한도 상품 수가 추적 한도를 넘으면 거부", !many.Validate(cur, con, 9999, 2, out _) && many.Validate(cur, con, 9999, 3, out _));
        Program.Check("상점 검증: 중복/0 ID 거부", !new ShopData().Add(new ShopData.Product { Id = 0 }));
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("상점 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null)
        {
            Program.Check("상점 존: 데이터 로드", false);
            return;
        }
        Program.Check("상점 데이터: 레드 다이아는 유료가 아니고 상품은 한도가 있다", !currencies.IsPaid(3) && shop.Count >= 2 && shop.Find(1)!.DailyLimit == 5);

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        zone.GuardEnabled = false;                          // 빠르게 연달아 요청해도 빈도 제한에 걸리지 않게 한다
        long now = 20000L * 86400 - 9 * 3600 + 3600;        // KST 20000 일 00:00 + 1시간
        zone.UnixSeconds = () => now;

        const ulong S = 9301, C = 990501;
        PlayerState st = new PlayerState { CharId = C, HeroId = 1, Level = 12 };
        st.Wallet.Add(new KeyValuePair<uint, uint>(3, 100));
        zone.HandleRestore(st);
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        void Buy(uint product, ushort qty)
        {
            byte[] b = new byte[ZcShopBuyReq.Size];
            new ZcShopBuyReq { ProductId = product, Quantity = qty }.Write(b);
            zone.HandleClientPacket(S, b);
        }

        Buy(1, 2);
        ZcShopBuyRes r = link.Last(S);
        Program.Check("상점 존: 구매하면 재화 차감, 아이템 지급, 남은 한도 통지", r.Result == 0 && r.Quantity == 2 && r.DailyLeft == 3 && p.Wallet[3] == 60 && p.Inventory.GetCount(1101) == 2);
        Buy(1, 4);
        r = link.Last(S);
        Program.Check("상점 존: 한도를 넘는 수량은 거부(아무것도 바뀌지 않는다)", r.Result == (byte)ShopBuyResult.LimitReached && r.DailyLeft == 3 && p.Wallet[3] == 60 && p.Inventory.GetCount(1101) == 2);
        Buy(1, 3);
        Buy(1, 1);
        r = link.Last(S);
        Program.Check("상점 존: 한도를 모두 쓰면 거부", r.Result == (byte)ShopBuyResult.LimitReached && r.DailyLeft == 0 && p.Wallet[3] == 0 && p.Inventory.GetCount(1101) == 5);

        now += 24 * 3600;
        p.Wallet[3] = 100;
        Buy(1, 1);
        r = link.Last(S);
        Program.Check("상점 존: 날짜(KST)가 바뀌면 한도가 초기화된다", r.Result == 0 && r.DailyLeft == 4 && p.ShopBuys.Count == 1 && p.ShopBuys[0].Day == 20001);

        Buy(99, 1);
        Program.Check("상점 존: 없는 상품", link.Last(S).Result == (byte)ShopBuyResult.Unknown);
        Buy(1, 0);
        Program.Check("상점 존: 수량 0", link.Last(S).Result == (byte)ShopBuyResult.BadQuantity);
        Buy(1, 100);
        Program.Check("상점 존: 수량 상한 초과", link.Last(S).Result == (byte)ShopBuyResult.BadQuantity);
        p.Wallet[3] = 5;
        Buy(2, 1);
        Program.Check("상점 존: 재화 부족", link.Last(S).Result == (byte)ShopBuyResult.NotEnough && p.Wallet[3] == 5);

        // 저장 상태에 구매 기록이 담기고 복원된다.
        PlayerState snap = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p })!;
        Program.Check("상점 존: 스냅샷에 구매 기록이 담긴다", snap.ShopBuys.Count == 1 && snap.ShopBuys[0].ProductId == 1 && snap.ShopBuys[0].Count == 1);

        // 경험치 물약.
        MethodInfo tick = typeof(Zone).GetMethod("RunTick", BindingFlags.NonPublic | BindingFlags.Instance)!;
        void Use(uint itemId)
        {
            byte[] use = new byte[ZcItemUseReq.Size];
            new ZcItemUseReq { ItemId = itemId }.Write(use);
            zone.HandleClientPacket(S, use);
        }
        uint lv0 = p.Level, exp0 = p.Exp;
        Use(1101);
        Program.Check("경험치 물약: 영웅 경험치가 오르고 물약이 줄어든다", (p.Level > lv0 || p.Exp > exp0) && p.Inventory.GetCount(1101) == 5);

        p.Wallet[3] = 100;
        Buy(2, 1);
        for (int i2 = 0; i2 < 40; ++i2) tick.Invoke(zone, null);       // 같은 재사용 대기 묶음이라 1초를 흘린다
        byte lvPet0 = (byte)p.Pets.LevelOf(1); uint petExp0 = p.Pets.ExpOf(1);
        Use(1102);
        Program.Check("경험치 물약: 판다 경험치가 오르고 물약이 줄어든다", p.Pets.Equipped == 1 && (p.Pets.LevelOf(1) > lvPet0 || p.Pets.ExpOf(1) > petExp0) && p.Inventory.GetCount(1102) == 0);

        p.Pets.Equip(0);
        Buy(2, 1);
        for (int i2 = 0; i2 < 40; ++i2) tick.Invoke(zone, null);
        Use(1102);
        Program.Check("경험치 물약: 판다를 장착하지 않으면 효과 없음(물약 유지)", p.Inventory.GetCount(1102) == 1);

        typeof(ZonePlayer).GetProperty("Level")!.GetSetMethod(true)!.Invoke(p, new object[] { levels.MaxLevel });
        Use(1101);
        Program.Check("경험치 물약: 영웅이 최대 레벨이면 효과 없음(물약 유지)", p.Inventory.GetCount(1101) == 5);
    }
}
