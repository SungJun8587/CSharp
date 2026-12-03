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
        public ZcPackageRes LastPackage(ulong sid)
        {
            ZcPackageRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PackagePacketType.Res)
                    ZcPackageRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcShopStateNotify LastState(ulong sid)
        {
            ZcShopStateNotify r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PackagePacketType.StateNotify)
                    ZcShopStateNotify.TryRead(s.Data, out r);
            return r;
        }
        public int StateCount(ulong sid)
        {
            int n = 0;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PackagePacketType.StateNotify)
                    ++n;
            return n;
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
        PackageWire();
        PackageValidation();
        PackageZone();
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
        int countPos = buf.Length - (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize) - PlayerState.MailBlockSize - (4 + PlayerState.MaxPackages * 8) - (4 + PlayerState.MaxShopLimits * 12);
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

    // ------------------------------------------------------------------ 패키지

    private static void PackageWire()
    {
        Program.Check("패키지 패킷: 타입 번호 고정", PackagePacketType.Req == 2056 && PackagePacketType.Res == 2057 && PackagePacketType.StateReq == 2058 && PackagePacketType.StateNotify == 2059);
        Program.Check("패키지 코드: 값 고정", (int)PackageOp.Buy == 1 && (int)PackageOp.Claim == 2 && (int)PackageOp.ClaimAll == 3
            && (int)PackageResult.Ok == 0 && (int)PackageResult.Unknown == 1 && (int)PackageResult.Dead == 2 && (int)PackageResult.AlreadyOwned == 3 && (int)PackageResult.NotOwned == 4 && (int)PackageResult.LevelLow == 5
            && (int)PackageResult.NotEnough == 6 && (int)PackageResult.BagFull == 7 && (int)PackageResult.BadReward == 8 && (int)PackageResult.AlreadyClaimed == 9 && (int)PackageResult.NothingToClaim == 10);
        byte[] b = new byte[ZcPackageReq.Size];
        new ZcPackageReq { Op = (byte)PackageOp.Claim, PackageId = 7, No = 3 }.Write(b);
        Program.Check("패키지 패킷: 요청 왕복", ZcPackageReq.TryRead(b, out ZcPackageReq q) && q.Op == 2 && q.PackageId == 7 && q.No == 3 && BinaryPrimitives.ReadUInt16LittleEndian(b) == b.Length && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)) == 2056);
        byte[] r = new byte[ZcPackageRes.Size];
        new ZcPackageRes { Op = 2, Result = (byte)PackageResult.LevelLow, PackageId = 7, ClaimedMask = 0b1011, Granted = 2 }.Write(r);
        Program.Check("패키지 패킷: 결과 왕복", ZcPackageRes.TryRead(r, out ZcPackageRes s) && s.Op == 2 && s.Result == 5 && s.PackageId == 7 && s.ClaimedMask == 0b1011 && s.Granted == 2);

        ZcShopStateNotify n = ZcShopStateNotify.Create();
        n.LimitCount = 2; n.ProductIds[0] = 1; n.Left[0] = 3; n.ProductIds[1] = 2; n.Left[1] = 0;
        n.PackageCount = 1; n.PackageIds[0] = 9; n.ClaimedMasks[0] = 0xF0F0;
        byte[] nb = new byte[ZcShopStateNotify.Size];
        n.Write(nb);
        bool ok = ZcShopStateNotify.TryRead(nb, out ZcShopStateNotify g);
        Program.Check("패키지 패킷: 상점 상태 왕복", ok && ZcShopStateNotify.Size == 136 && g.LimitCount == 2 && g.ProductIds[1] == 2 && g.Left[0] == 3 && g.PackageCount == 1 && g.PackageIds[0] == 9 && g.ClaimedMasks[0] == 0xF0F0);
        nb[4] = (byte)(PlayerState.MaxShopLimits + 1);
        Program.Check("패키지 패킷: 깨진 상태 개수는 거부", !ZcShopStateNotify.TryRead(nb, out _));
        byte[] sq = new byte[ZcShopStateReq.Size];
        new ZcShopStateReq().Write(sq);
        Program.Check("패키지 패킷: 상태 요청", ZcShopStateReq.TryRead(sq, out _) && BinaryPrimitives.ReadUInt16LittleEndian(sq.AsSpan(2)) == 2058);

        PlayerState st = new PlayerState { CharId = 8, HeroId = 1, Level = 20 };
        st.Packages.Add(new PackageRecord(2, 0b1011));
        st.Packages.Add(new PackageRecord(3, 1));
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok2 = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("패키지 저장: 와이어 왕복(우편 블록 앞까지 760)", ok2 && ZoneStateSave.PacketSize == 760 + PlayerState.NoSlotReserve * 8 + PlayerState.MailBlockSize + (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize) && got.State.Packages.Count == 2 && got.State.Packages[0].PackageId == 2 && got.State.Packages[0].ClaimedMask == 0b1011 && got.State.Packages[1].PackageId == 3);
        buf[buf.Length - (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize) - PlayerState.MailBlockSize - (4 + PlayerState.MaxPackages * 8)] = (byte)(PlayerState.MaxPackages + 1);
        Program.Check("패키지 저장: 깨진 개수는 거부", !ZoneStateSave.TryRead(buf, out _));
        PlayerState copy = PlayerStateCopy.Clone(st);
        ulong before = PlayerStateFingerprint.Compute(st)[PlayerStateFingerprint.Packages];
        Program.Check("패키지 저장: 복사/지문에 패키지 기록이 들어간다", copy.Packages.Count == 2 && before == PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Packages]
            && PlayerStateFingerprint.SectionCount == 13 && PlayerStateFingerprint.PackagesBit == 1u << 6
            && (copy.Packages[0] = new PackageRecord(2, 0b1111)) is var _
            && before != PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Packages]);
    }

    private static void PackageValidation()
    {
        CurrencyData cur = new CurrencyData();
        cur.AddCurrency(new CurrencyData.Currency { Id = 1, Name = "gold", MaxAmount = 1000 });
        cur.AddCurrency(new CurrencyData.Currency { Id = 2, Name = "paid", MaxAmount = 1000, Paid = true });
        ConsumableData con = new ConsumableData();
        con.Add(new ConsumableTemplate { ItemId = 10, Name = "p", HeroExp = 5 });
        ShopData Make(Action<ShopData.Package> tweak)
        {
            ShopData d = new ShopData();
            ShopData.Package p = new ShopData.Package { Id = 1, Name = "pkg", CurrencyId = 1, Price = 10 };
            p.Rewards.Add(new ShopData.PackageReward { No = 1, Level = 0, ItemId = 10, Count = 2 });
            p.Rewards.Add(new ShopData.PackageReward { No = 2, Level = 5, CurrencyId = 1, Count = 100 });
            tweak(p);
            d.AddPackage(p);
            return d;
        }
        bool Valid(ShopData d, uint maxLevel = 50, int maxPackages = 8) => d.ValidatePackages(cur, con, maxLevel, 9999, maxPackages, out _);
        Program.Check("패키지 검증: 정상", Valid(Make(p => { })));
        Program.Check("패키지 검증: 이름이 비면 거부", !Valid(Make(p => p.Name = "")));
        Program.Check("패키지 검증: 없는/유료 가격 재화 거부", !Valid(Make(p => p.CurrencyId = 9)) && !Valid(Make(p => p.CurrencyId = 2)));
        Program.Check("패키지 검증: 가격 0/상한 초과 거부", !Valid(Make(p => p.Price = 0)) && !Valid(Make(p => p.Price = 1001)) && Valid(Make(p => p.Price = 1000)));
        Program.Check("패키지 검증: 최소 레벨은 최대 레벨 이하", !Valid(Make(p => p.MinLevel = 51)) && Valid(Make(p => p.MinLevel = 50)) && Valid(Make(p => p.MinLevel = 99), 0));
        Program.Check("패키지 검증: 보상이 없거나 33개면 거부", !Valid(Make(p => p.Rewards.Clear())) && !Valid(Make(p => { p.Rewards.Clear(); for (uint i = 1; i <= 33; ++i) p.Rewards.Add(new ShopData.PackageReward { No = i == 33 ? 32u : i, ItemId = 10, Count = 1 }); })));
        Program.Check("패키지 검증: 보상 번호 범위/중복", !Valid(Make(p => p.Rewards[0].No = 0)) && !Valid(Make(p => p.Rewards[0].No = 33)) && !Valid(Make(p => p.Rewards[1].No = 1)));
        Program.Check("패키지 검증: 보상은 재화/아이템 중 정확히 하나", !Valid(Make(p => p.Rewards[0].CurrencyId = 1)) && !Valid(Make(p => { p.Rewards[0].ItemId = 0; })));
        Program.Check("패키지 검증: 보상 수량", !Valid(Make(p => p.Rewards[0].Count = 0)) && !Valid(Make(p => p.Rewards[0].Count = 10000)) && !Valid(Make(p => p.Rewards[1].Count = 1001)));
        Program.Check("패키지 검증: 소모품이 아닌 아이템/없는·유료 재화 보상 거부", !Valid(Make(p => p.Rewards[0].ItemId = 11)) && !Valid(Make(p => p.Rewards[1].CurrencyId = 9)) && !Valid(Make(p => p.Rewards[1].CurrencyId = 2)));
        Program.Check("패키지 검증: 보상 레벨은 최대 레벨 이하", !Valid(Make(p => p.Rewards[1].Level = 51)) && Valid(Make(p => p.Rewards[1].Level = 50)) && Valid(Make(p => p.Rewards[1].Level = 99), 0));
        ShopData many = new ShopData();
        for (uint i = 1; i <= 3; ++i)
        {
            ShopData.Package p = new ShopData.Package { Id = i, Name = "p", CurrencyId = 1, Price = 1 };
            p.Rewards.Add(new ShopData.PackageReward { No = 1, ItemId = 10, Count = 1 });
            many.AddPackage(p);
        }
        Program.Check("패키지 검증: 패키지 수가 추적 한도를 넘으면 거부", !Valid(many, 50, 2) && Valid(many, 50, 3));
        Program.Check("패키지 검증: 중복/0 ID 거부", !new ShopData().AddPackage(new ShopData.Package { Id = 0 }) && !many.AddPackage(new ShopData.Package { Id = 1 }));
        ShopData.Package full = new ShopData.Package();
        full.Rewards.Add(new ShopData.PackageReward { No = 1, Level = 0 });
        full.Rewards.Add(new ShopData.PackageReward { No = 3, Level = 9 });
        Program.Check("패키지 보상 비트: 번호-1 번 비트", full.AllBits == 0b101 && full.ImmediateBits == 0b1 && full.FindReward(3)!.Bit == 4 && full.FindReward(2) == null);
    }

    private static void PackageZone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("패키지 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons, levels);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null)
        {
            Program.Check("패키지 존: 데이터 로드", false);
            return;
        }
        ShopData.Package? starter = shop.FindPackage(1), growth = shop.FindPackage(2), panda = shop.FindPackage(3);
        Program.Check("패키지 데이터: 시작/성장/판다 패키지가 로드된다", shop.PackageCount == 3 && starter != null && growth != null && panda != null
            && starter.Rewards.Count == 4 && starter.ImmediateBits == 0b1111 && growth.Rewards.Count == 10 && growth.ImmediateBits == 0 && growth.FindReward(10)!.Level == 50 && growth.FindReward(10)!.CurrencyId == 3
            && panda.CurrencyId == 3 && panda.MinLevel == 10 && panda.ImmediateBits == 1);
        Program.Check("패키지 데이터: 가격 재화는 모두 유료가 아니다", !currencies.IsPaid(starter!.CurrencyId) && !currencies.IsPaid(growth!.CurrencyId) && !currencies.IsPaid(panda!.CurrencyId));
        Program.Check("상점 데이터: 골드 물약 상품", shop.Find(3)!.CurrencyId == 1 && shop.Find(3)!.ItemId == 1001 && shop.Find(3)!.DailyLimit == 0 && shop.Find(6)!.ItemId == 1005 && shop.LimitedProductIds().Count == 2);

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        zone.GuardEnabled = false;
        long now = 20000L * 86400 - 9 * 3600 + 3600;
        zone.UnixSeconds = () => now;

        const ulong S = 9401, C = 990601, S2 = 9402, C2 = 990602;
        PlayerState st = new PlayerState { CharId = C, HeroId = 1, Level = 12 };
        st.Wallet.Add(new KeyValuePair<uint, uint>(1, 40000));
        st.Wallet.Add(new KeyValuePair<uint, uint>(3, 200));
        zone.HandleRestore(st);
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        ZcShopStateNotify s0 = link.LastState(S);
        Program.Check("패키지 존: 입장하면 상점 상태를 받는다(한도 상품 남은 수, 산 패키지 없음)", link.StateCount(S) == 1 && s0.LimitCount == 2 && s0.ProductIds[0] == 1 && s0.Left[0] == 5 && s0.ProductIds[1] == 2 && s0.Left[1] == 5 && s0.PackageCount == 0);

        void Send(ulong sid, PackageOp op, uint pkg, uint no = 0)
        {
            byte[] b = new byte[ZcPackageReq.Size];
            new ZcPackageReq { Op = (byte)op, PackageId = pkg, No = no }.Write(b);
            zone.HandleClientPacket(sid, b);
        }
        PackageResult Last(ulong sid = S) => (PackageResult)link.LastPackage(sid).Result;

        // 구매: 즉시 보상을 받고 재화가 줄며 기록이 생긴다.
        Send(S, PackageOp.Buy, 1);
        ZcPackageRes r = link.LastPackage(S);
        Program.Check("패키지 존: 시작 패키지 구매 -> 재화 차감, 즉시 보상 4종 지급, 기록", r.Result == 0 && r.Op == 1 && r.Granted == 4 && r.ClaimedMask == 0b1111
            && p.Wallet[1] == 38500 && p.Inventory.GetCount(1001) == 30 && p.Inventory.GetCount(1002) == 30 && p.Inventory.GetCount(1003) == 10 && p.Inventory.GetCount(1101) == 3
            && p.Packages.Count == 1 && p.Packages[0].PackageId == 1 && p.Packages[0].ClaimedMask == 0b1111);
        Send(S, PackageOp.Buy, 1);
        Program.Check("패키지 존: 이미 산 패키지는 거부(아무것도 바뀌지 않는다)", Last() == PackageResult.AlreadyOwned && p.Wallet[1] == 38500 && p.Inventory.GetCount(1001) == 30 && p.Packages.Count == 1);

        Send(S, PackageOp.Buy, 2);
        r = link.LastPackage(S);
        Program.Check("패키지 존: 성장 패키지 구매 -> 즉시 보상 없음, 보상은 직접 받는다", r.Result == 0 && r.Granted == 0 && r.ClaimedMask == 0 && p.Wallet[1] == 8500 && p.Packages.Count == 2 && p.Inventory.GetCount(1101) == 3);

        // 보상 하나 받기
        Send(S, PackageOp.Claim, 2, 1);
        r = link.LastPackage(S);
        Program.Check("패키지 존: 레벨 보상 받기(레벨 5, 영웅 경험치 물약 2개)", r.Result == 0 && r.Op == 2 && r.Granted == 1 && r.ClaimedMask == 0b1 && p.Inventory.GetCount(1101) == 5);
        Send(S, PackageOp.Claim, 2, 1);
        Program.Check("패키지 존: 받은 보상은 다시 못 받는다", Last() == PackageResult.AlreadyClaimed && p.Inventory.GetCount(1101) == 5 && link.LastPackage(S).ClaimedMask == 0b1);
        Send(S, PackageOp.Claim, 2, 4);
        Program.Check("패키지 존: 레벨이 모자라면 거부(레벨 20 보상, 영웅 12)", Last() == PackageResult.LevelLow && p.Wallet[3] == 200);
        Send(S, PackageOp.Claim, 2, 99);
        Program.Check("패키지 존: 없는 보상 번호", Last() == PackageResult.BadReward);
        Send(S, PackageOp.Claim, 3, 1);
        Program.Check("패키지 존: 사지 않은 패키지의 보상은 받을 수 없다", Last() == PackageResult.NotOwned);
        Send(S, PackageOp.Claim, 99, 1);
        Program.Check("패키지 존: 없는 패키지", Last() == PackageResult.Unknown);
        Send(S, (PackageOp)9, 2, 1);
        Program.Check("패키지 존: 알 수 없는 요청 종류", Last() == PackageResult.Unknown);

        // 모두 받기
        Send(S, PackageOp.ClaimAll, 2);
        r = link.LastPackage(S);
        Program.Check("패키지 존: 모두 받기 -> 받을 수 있는 보상만(레벨 10 레드 다이아 30)", r.Result == 0 && r.Op == 3 && r.Granted == 1 && r.ClaimedMask == 0b11 && p.Wallet[3] == 230);
        Send(S, PackageOp.ClaimAll, 2);
        Program.Check("패키지 존: 받을 보상이 없으면 거부", Last() == PackageResult.NothingToClaim && p.Wallet[3] == 230);
        typeof(ZonePlayer).GetProperty("Level")!.GetSetMethod(true)!.Invoke(p, new object[] { 20u });
        Send(S, PackageOp.ClaimAll, 2);
        r = link.LastPackage(S);
        Program.Check("패키지 존: 레벨이 오르면 새 보상을 한꺼번에(레벨 15 물약 5개 + 레벨 20 레드 다이아 50)", r.Result == 0 && r.Granted == 2 && r.ClaimedMask == 0b1111 && p.Wallet[3] == 280 && p.Inventory.GetCount(1102) == 5);

        // 재화로 사는 패키지(레드 다이아 150, 최소 레벨 10)
        Send(S, PackageOp.Buy, 3);
        r = link.LastPackage(S);
        Program.Check("패키지 존: 레드 다이아 패키지 구매 + 즉시 보상", r.Result == 0 && r.Granted == 1 && p.Wallet[3] == 130 && p.Inventory.GetCount(1102) == 10 && p.Packages.Count == 3);

        // 상태 요청 -> 산 패키지와 받은 보상이 온다
        int before = link.StateCount(S);
        byte[] sreq = new byte[ZcShopStateReq.Size];
        new ZcShopStateReq().Write(sreq);
        zone.HandleClientPacket(S, sreq);
        ZcShopStateNotify s1 = link.LastState(S);
        Program.Check("패키지 존: 상점 상태 요청 -> 산 패키지와 받은 보상 마스크", link.StateCount(S) == before + 1 && s1.PackageCount == 3 && s1.PackageIds[0] == 1 && s1.ClaimedMasks[0] == 0b1111 && s1.PackageIds[1] == 2 && s1.ClaimedMasks[1] == 0b1111 && s1.PackageIds[2] == 3 && s1.ClaimedMasks[2] == 1);

        // 저장 상태에 패키지 기록이 담기고 복원된다(표에서 사라진 패키지는 버리고, 사라진 보상 비트는 지운다).
        PlayerState snap = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p })!;
        Program.Check("패키지 존: 스냅샷에 패키지 기록이 담긴다", snap.Packages.Count == 3 && snap.Packages[1].PackageId == 2 && snap.Packages[1].ClaimedMask == 0b1111);

        PlayerState st2 = new PlayerState { CharId = C2, HeroId = 1, Level = 5 };
        st2.Packages.Add(new PackageRecord(1, 0xFFFFFFFF));
        st2.Packages.Add(new PackageRecord(99, 1));
        st2.Packages.Add(new PackageRecord(1, 0));
        zone.HandleRestore(st2);
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer q = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("패키지 존: 복원 -> 없는 패키지 버림, 없는 보상 비트 지움, 중복 기록 버림", q.Packages.Count == 1 && q.Packages[0].PackageId == 1 && q.Packages[0].ClaimedMask == 0b1111);
        ZcShopStateNotify s2 = link.LastState(S2);
        Program.Check("패키지 존: 복원한 기록이 입장 상태 통지에 들어간다", s2.PackageCount == 1 && s2.PackageIds[0] == 1 && s2.ClaimedMasks[0] == 0b1111);

        // 레벨 5, 골드 0 -> 거부 사유
        Send(S2, PackageOp.Buy, 3);
        Program.Check("패키지 존: 최소 레벨 미달(판다 패키지는 10 이상)", Last(S2) == PackageResult.LevelLow && q.Packages.Count == 1);
        Send(S2, PackageOp.Buy, 2);
        Program.Check("패키지 존: 재화 부족(아무것도 바뀌지 않는다)", Last(S2) == PackageResult.NotEnough && q.Packages.Count == 1 && !q.Wallet.ContainsKey(1));

        // 가방이 모자라면 아무것도 바뀌지 않는다: 24칸을 채운 가방 / 한 종류 최대 수량 초과
        PlayerState st3 = new PlayerState { CharId = 990603, HeroId = 1, Level = 12 };
        st3.Wallet.Add(new KeyValuePair<uint, uint>(1, 5000));
        zone.HandleRestore(st3);
        zone.HandleEnter(9403, 990603, 1);
        ZonePlayer f = (ZonePlayer)zone.FindEntityBase(990603)!;
        for (uint id = 9001; f.Inventory.SlotCount < f.Inventory.Capacity; ++id)
            f.Inventory.TryAdd(id, 1, out _);
        Send(9403, PackageOp.Buy, 1);
        Program.Check("패키지 존: 가방 칸이 모자라면 거부(재화, 가방, 기록 그대로)", Last(9403) == PackageResult.BagFull && f.Wallet[1] == 5000 && f.Packages.Count == 0 && f.Inventory.GetCount(1001) == 0);
        PlayerState st4 = new PlayerState { CharId = 990604, HeroId = 1, Level = 12 };
        st4.Wallet.Add(new KeyValuePair<uint, uint>(1, 5000));
        st4.Items.Add(new KeyValuePair<uint, uint>(1001, GameConsts.MaxItemStack - 5));
        zone.HandleRestore(st4);
        zone.HandleEnter(9404, 990604, 1);
        ZonePlayer g = (ZonePlayer)zone.FindEntityBase(990604)!;
        Send(9404, PackageOp.Buy, 1);
        Program.Check("패키지 존: 한 종류 최대 수량을 넘으면 거부", Last(9404) == PackageResult.BagFull && g.Wallet[1] == 5000 && g.Packages.Count == 0 && g.Inventory.GetCount(1001) == GameConsts.MaxItemStack - 5);
        // 보상 받기도 마찬가지로 전부 받거나 아무것도 못 받는다.
        PlayerState st5 = new PlayerState { CharId = 990605, HeroId = 1, Level = 50 };
        st5.Packages.Add(new PackageRecord(2, 0));
        st5.Items.Add(new KeyValuePair<uint, uint>(1102, GameConsts.MaxItemStack - 1));
        zone.HandleRestore(st5);
        zone.HandleEnter(9405, 990605, 1);
        ZonePlayer h = (ZonePlayer)zone.FindEntityBase(990605)!;
        Send(9405, PackageOp.ClaimAll, 2);
        Program.Check("패키지 존: 모두 받기가 가방에 안 들어가면 아무것도 받지 않는다", Last(9405) == PackageResult.BagFull && h.Packages[0].ClaimedMask == 0 && h.Inventory.GetCount(1102) == GameConsts.MaxItemStack - 1 && !h.Wallet.ContainsKey(3));
        Send(9405, PackageOp.Claim, 2, 2);
        Program.Check("패키지 존: 재화 보상은 가방과 무관하게 받는다(레벨 10 레드 다이아 30)", Last(9405) == PackageResult.Ok && h.Wallet[3] == 30 && h.Packages[0].ClaimedMask == 0b10);
        // 재화 보상은 보유 상한에서 멈춘다.
        h.Wallet[3] = 999990;
        Send(9405, PackageOp.Claim, 2, 4);
        Program.Check("패키지 존: 재화 보상이 보유 상한을 넘는 만큼은 버린다", Last(9405) == PackageResult.Ok && h.Wallet[3] == 999999);
    }
}
