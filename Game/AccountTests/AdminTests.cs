// 관리(치트) 시험: 패킷 왕복, 꺼져 있으면 거절, 켜면 재화/아이템/레벨/경험치/판다/상점 기록이 바뀌고 상한/검증을 지킨다.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class AdminTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public int Gateway;
        public void SendToGateway(ReadOnlySpan<byte> packet) { ++Gateway; }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcAdminRes Last(ulong sid)
        {
            ZcAdminRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == AdminPacketType.Res)
                    ZcAdminRes.TryRead(s.Data, out r);
            return r;
        }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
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
        byte[] b = new byte[ZcAdminReq.Size];
        new ZcAdminReq { Op = (byte)AdminOp.Currency, Set = true, Arg = 3, Value = -5 }.Write(b);
        Program.Check("관리 패킷: 요청 왕복", ZcAdminReq.TryRead(b, out ZcAdminReq q) && q.Op == 1 && q.Set && q.Arg == 3 && q.Value == -5 && BinaryPrimitives.ReadUInt16LittleEndian(b) == b.Length);
        byte[] r = new byte[ZcAdminRes.Size];
        new ZcAdminRes { Op = 2, Result = (byte)AdminResult.Full, Value = 1234567890123L }.Write(r);
        Program.Check("관리 패킷: 결과 왕복", ZcAdminRes.TryRead(r, out ZcAdminRes s) && s.Op == 2 && s.Result == 4 && s.Value == 1234567890123L);
        Program.Check("관리 코드: 값 고정(뷰어와 같은 표)", (int)AdminOp.Currency == 1 && (int)AdminOp.Item == 2 && (int)AdminOp.HeroLevel == 3 && (int)AdminOp.HeroExp == 4 && (int)AdminOp.PetGive == 5 && (int)AdminOp.PetLevel == 6 && (int)AdminOp.PetExp == 7 && (int)AdminOp.ShopReset == 8
            && (int)AdminResult.Ok == 0 && (int)AdminResult.Disabled == 1 && (int)AdminResult.BadArg == 2 && (int)AdminResult.Unknown == 3 && (int)AdminResult.Full == 4 && (int)AdminResult.NoEffect == 5 && (int)AdminResult.Dead == 6);

        string? data = FindData();
        if (data == null) { Program.Check("관리: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null) { Program.Check("관리: 데이터 로드", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        zone.GuardEnabled = false;
        const ulong S = 9401, C = 990601;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 5 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        ZcAdminRes Do(AdminOp op, uint arg = 0, long value = 0, bool set = false)
        {
            byte[] buf = new byte[ZcAdminReq.Size];
            new ZcAdminReq { Op = (byte)op, Set = set, Arg = arg, Value = value }.Write(buf);
            zone.HandleClientPacket(S, buf);
            return link.Last(S);
        }

        ZcAdminRes res = Do(AdminOp.Currency, 1, 500);
        Program.Check("관리: 꺼져 있으면 Disabled, 아무것도 바뀌지 않는다", res.Result == (byte)AdminResult.Disabled && !p.Wallet.ContainsKey(1));
        zone.AdminEnabled = true;

        res = Do(AdminOp.Currency, 1, 500);
        Program.Check("관리: 재화 더하기", res.Result == 0 && res.Value == 500 && p.Wallet[1] == 500);
        Do(AdminOp.Currency, 1, -9999);
        Program.Check("관리: 재화는 0 아래로 내려가지 않는다", p.Wallet[1] == 0);
        Do(AdminOp.Currency, 1, 99999999999L, true);
        Program.Check("관리: 재화는 상한에서 멈춘다", p.Wallet[1] == currencies.MaxOf(1));
        res = Do(AdminOp.Currency, 3, 50, true);
        Program.Check("관리: 재화 지정(레드 다이아)", res.Result == 0 && p.Wallet[3] == 50);
        res = Do(AdminOp.Currency, 3, -1, true);
        Program.Check("관리: 지정은 음수 불가", res.Result == (byte)AdminResult.BadArg && p.Wallet[3] == 50);
        res = Do(AdminOp.Currency, 77, 5);
        Program.Check("관리: 없는 재화는 Unknown", res.Result == (byte)AdminResult.Unknown && !p.Wallet.ContainsKey(77));

        res = Do(AdminOp.Item, 1001, 10);
        Program.Check("관리: 아이템 지급", res.Result == 0 && res.Value == 10 && p.Inventory.GetCount(1001) == 10);
        Do(AdminOp.Item, 1001, -3);
        Program.Check("관리: 아이템 빼기", p.Inventory.GetCount(1001) == 7);
        Do(AdminOp.Item, 1001, 0, true);
        Program.Check("관리: 아이템을 0으로 지정하면 칸이 비워진다", p.Inventory.GetCount(1001) == 0 && p.Inventory.SlotCount == 0);
        Do(AdminOp.Item, 1001, 99999);
        Program.Check("관리: 아이템은 최대 수량에서 멈춘다", p.Inventory.GetCount(1001) == GameConsts.MaxItemStack);
        Do(AdminOp.Currency, 1, 700, true);
        Do(AdminOp.Currency, 1, long.MaxValue);
        Program.Check("관리: 아주 큰 더하기는 넘치지 않고 상한에서 멈춘다(0 으로 돌아가지 않는다)", p.Wallet[1] == currencies.MaxOf(1));
        Do(AdminOp.Currency, 1, 0, true);
        Do(AdminOp.Currency, 1, long.MinValue);
        Program.Check("관리: 아주 큰 빼기는 0 에서 멈춘다", p.Wallet[1] == 0);
        Do(AdminOp.Item, 1001, 5, true);
        Do(AdminOp.Item, 1001, long.MaxValue);
        Program.Check("관리: 아이템도 넘치지 않는다", p.Inventory.GetCount(1001) == GameConsts.MaxItemStack);
        Do(AdminOp.Item, 1001, 0, true);
        int g0 = link.Gateway;
        Do(AdminOp.Currency, 1, 10);
        Program.Check("관리: 명령 하나에 저장은 한 번", link.Gateway - g0 == 1);
        res = Do(AdminOp.Currency, 1, 10, true);
        res = Do(AdminOp.Item, 0, 1);
        Program.Check("관리: 아이템 ID 0 은 BadArg", res.Result == (byte)AdminResult.BadArg);

        res = Do(AdminOp.HeroLevel, 0, 20, true);
        Program.Check("관리: 영웅 레벨 지정(경험치 0, 무료 판다 지급)", res.Value == 20 && p.Level == 20 && p.Exp == 0 && p.Pets.Owns(1) && !p.Pets.Owns(2));
        Do(AdminOp.HeroLevel, 0, 3, true);
        Program.Check("관리: 레벨을 내릴 수 있다(지급한 판다는 유지)", p.Level == 3 && p.Pets.Owns(1));
        Do(AdminOp.HeroLevel, 0, 4);
        Program.Check("관리: 레벨 더하기", p.Level == 7);
        Do(AdminOp.HeroLevel, 0, 9999, true);
        Program.Check("관리: 레벨은 표 최대로 보정", p.Level == levels.MaxLevel);
        res = Do(AdminOp.HeroLevel, 0, 0, true);
        Program.Check("관리: 레벨 0 은 BadArg", res.Result == (byte)AdminResult.BadArg && p.Level == levels.MaxLevel);
        res = Do(AdminOp.HeroExp, 0, 5);
        Program.Check("관리: 최대 레벨이면 경험치는 NoEffect", res.Result == (byte)AdminResult.NoEffect);
        Do(AdminOp.HeroLevel, 0, 10, true);
        res = Do(AdminOp.HeroExp, 0, 5);
        Program.Check("관리: 경험치", res.Result == 0 && p.Level == 10 && p.Exp == 5 && res.Value == 5);
        res = Do(AdminOp.HeroExp, 0, -2);
        Program.Check("관리: 경험치 줄이기", res.Result == 0 && p.Level == 10 && p.Exp == 3 && res.Value == 3);
        res = Do(AdminOp.HeroExp, 0, -1000);
        Program.Check("관리: 경험치는 0 아래로 내려가지 않고 레벨도 유지", res.Result == 0 && p.Level == 10 && p.Exp == 0);
        res = Do(AdminOp.HeroExp, 0, 0);
        Program.Check("관리: 경험치 0 은 BadArg", res.Result == (byte)AdminResult.BadArg);
        res = Do(AdminOp.HeroLevel, 7, 12, true);
        Program.Check("관리: 레벨과 경험치를 함께 지정", res.Result == 0 && p.Level == 12 && p.Exp == 7);
        Do(AdminOp.HeroLevel, 4000000000u, 12, true);
        Program.Check("관리: 경험치는 그 레벨의 필요량 미만으로 보정", p.Level == 12 && p.Exp == levels.ExpToNext(12) - 1);
        Do(AdminOp.HeroLevel, 50, 9999, true);
        Program.Check("관리: 최대 레벨에서는 경험치 0", p.Level == levels.MaxLevel && p.Exp == 0);
        Do(AdminOp.HeroLevel, 0, 10, true);

        res = Do(AdminOp.PetGive, 3);
        Program.Check("관리: 판다 지급", res.Result == 0 && p.Pets.Owns(3));
        res = Do(AdminOp.PetGive, 3);
        Program.Check("관리: 이미 있으면 NoEffect", res.Result == (byte)AdminResult.NoEffect);
        res = Do(AdminOp.PetGive, 9);
        Program.Check("관리: 없는 단계는 Unknown", res.Result == (byte)AdminResult.Unknown);
        res = Do(AdminOp.PetLevel, 3, 7);
        Program.Check("관리: 판다 레벨 지정", res.Result == 0 && p.Pets.LevelOf(3) == 7 && p.Pets.ExpOf(3) == 0 && res.Value == 7);
        res = Do(AdminOp.PetLevel, 3, 7 | (5L << 16));
        Program.Check("관리: 판다 레벨과 그 레벨 안 경험치를 함께 지정", res.Result == 0 && p.Pets.LevelOf(3) == 7 && p.Pets.ExpOf(3) == 5);
        res = Do(AdminOp.PetExp, 3, -2);
        Program.Check("관리: 판다 경험치 줄이기", res.Result == 0 && p.Pets.LevelOf(3) == 7 && p.Pets.ExpOf(3) == 3 && res.Value == 3);
        res = Do(AdminOp.PetExp, 3, -1000);
        Program.Check("관리: 판다 경험치는 0 아래로 내려가지 않고 레벨도 유지", res.Result == 0 && p.Pets.LevelOf(3) == 7 && p.Pets.ExpOf(3) == 0);
        res = Do(AdminOp.PetExp, 3, 0);
        Program.Check("관리: 판다 경험치 0 은 BadArg", res.Result == (byte)AdminResult.BadArg);
        Do(AdminOp.PetLevel, 3, 7 | (4000000000L << 16));
        Program.Check("관리: 판다 경험치는 그 레벨의 필요량 미만으로 보정", p.Pets.LevelOf(3) == 7 && p.Pets.ExpOf(3) == pets.ExpToNext(7) - 1);
        Do(AdminOp.PetLevel, 3, 7);
        res = Do(AdminOp.PetGive, 4);
        long e3 = p.Pets.ExpOf(3);
        res = Do(AdminOp.PetExp, 4, 1);
        Program.Check("관리: 판다 경험치는 지정한 단계에 간다(장착한 판다와 달라도)", res.Result == 0 && p.Pets.Owns(4) && (p.Pets.ExpOf(4) == 1 || p.Pets.LevelOf(4) > 1) && p.Pets.ExpOf(3) == e3);
        res = Do(AdminOp.PetExp, 5, 1);
        Program.Check("관리: 갖고 있지 않은 단계의 경험치는 NoEffect", res.Result == (byte)AdminResult.NoEffect);
        res = Do(AdminOp.PetLevel, 5, 7);
        Program.Check("관리: 갖고 있지 않은 판다는 Unknown", res.Result == (byte)AdminResult.Unknown && !p.Pets.Owns(5));
        res = Do(AdminOp.PetExp, 0, 3);
        Program.Check("관리: 장착한 판다 경험치", res.Result == 0 && (p.Pets.ExpOf(p.Pets.Equipped) == 3 || p.Pets.LevelOf(p.Pets.Equipped) > 1));
        p.Pets.Equip(0);
        res = Do(AdminOp.PetExp, 0, 3);
        Program.Check("관리: 장착한 판다가 없으면 NoEffect", res.Result == (byte)AdminResult.NoEffect);

        System.Reflection.FieldInfo dead = typeof(ZoneEntity).GetField("_dead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        dead.SetValue(p, true);
        uint lvBefore = p.Level;
        res = Do(AdminOp.HeroLevel, 0, 5, true);
        Program.Check("관리: 사망 중 레벨 지정은 Dead(체력이 채워지지 않게)", res.Result == (byte)AdminResult.Dead && p.Level == lvBefore);
        res = Do(AdminOp.Currency, 1, 5, true);
        Program.Check("관리: 사망 중에도 재화는 바꿀 수 있다", res.Result == 0 && p.Wallet[1] == 5);
        dead.SetValue(p, false);

        // 줍기: 물약은 줍히고, 존을 떠나는 중이면 줍히지 않는다(지면에서만 사라지는 일이 없게)
        GroundItem? potion = zone.Drops.SpawnItem(1001, 2, p.Pos, 0);
        byte[] pickBuf = new byte[ZcPickupReq.Size];
        new ZcPickupReq { EntityId = potion!.Id }.Write(pickBuf);
        p.MarkLeaving();
        zone.HandleClientPacket(S, pickBuf);
        Program.Check("줍기: 존을 떠나는 중에는 줍히지 않는다(아이템이 지면에 남는다)", p.Inventory.GetCount(1001) == 0 && zone.Drops.GroundCount == 1);
        typeof(ZonePlayer).GetField("_leaving", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(p, false);
        zone.HandleClientPacket(S, pickBuf);
        Program.Check("줍기: 물약을 줍는다", p.Inventory.GetCount(1001) == 2 && zone.Drops.GroundCount == 0);

        p.ShopBuys.Add(new ShopBuyRecord(1, 1, 2));
        res = Do(AdminOp.ShopReset);
        Program.Check("관리: 상점 구매 기록 초기화", res.Result == 0 && p.ShopBuys.Count == 0);
        res = Do((AdminOp)99);
        Program.Check("관리: 모르는 명령은 BadArg", res.Result == (byte)AdminResult.BadArg);
        Program.Check("관리: 재화/가방/판다 통지를 다시 보냈다", link.Count(S, 2033) >= 4 && link.Count(S, ItemPacketType.Inventory) >= 4 && link.Count(S, PetPacketType.Notify) >= 3);
    }
}
