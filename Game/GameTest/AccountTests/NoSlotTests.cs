// 칸 없음(NoSlot) 소모품 시험: 표 로드, 가방 칸 계산(추가/한꺼번에 추가/우편 수령), 상한은 그대로.
using System;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class NoSlotTests
{
    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Consumable.json"))) return p;
        }
        return null;
    }

    private static KeyValuePair<uint, uint>[] Items(params (uint Id, uint Count)[] v)
    {
        KeyValuePair<uint, uint>[] a = new KeyValuePair<uint, uint>[v.Length];
        for (int i = 0; i < v.Length; ++i)
            a[i] = new KeyValuePair<uint, uint>(v[i].Id, v[i].Count);
        return a;
    }

    public static void Run()
    {
        Console.WriteLine("[noslot]");

        // 표: 일반 체력/마나 물약만 칸이 없다(고급 물약/재료/캡슐은 그대로 칸을 쓴다).
        string? data = FindData();
        HeroData? heroes = data == null ? null : GameDataLoader.LoadHeroes(data);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data!, heroes);
        Program.Check("칸 없음: 표 — 1001/1002 만 NoSlot", cons != null
            && cons.Find(1001)?.NoSlot == true && cons.Find(1002)?.NoSlot == true
            && cons.Find(1003)?.NoSlot == false && cons.Find(1005)?.NoSlot == false && cons.Find(1301)?.NoSlot == false);

        Program.Check("칸 없음: 종류 수 상한이 저장/통지의 여유 자리와 같다", ConsumableData.MaxNoSlot == PlayerState.NoSlotReserve);

        ConsumableData bad = new ConsumableData();
        bad.Add(new ConsumableTemplate { ItemId = 9001, Name = "x", Material = true, NoSlot = true });
        Program.Check("칸 없음: 검증 — 재료/캡슐과 같이 쓸 수 없다", !bad.Validate(null, out _));

        // 가방 계산: 가득 찬 가방(2칸)에서도 칸 없음 아이템은 들어가고, 다른 아이템은 막힌다.
        Inventory inv = new Inventory { Capacity = 2, NoSlot = id => id == 1001 || id == 1002 };
        inv.TryAdd(5000, 1, out _);
        inv.TryAdd(5001, 1, out _);
        Program.Check("칸 없음: 가득 찬 가방에도 일반 물약이 들어간다", inv.TryAdd(1001, 10, out uint t1) && t1 == 10 && inv.TryAdd(1002, 5, out _) && inv.SlotCount == 2);
        Program.Check("칸 없음: 그래도 다른 새 아이템은 가방 가득으로 막힌다", !inv.TryAdd(1003, 1, out _) && inv.GetCount(1003) == 0);
        Program.Check("칸 없음: 한 종류 확인 — 칸 없음은 통과, 칸 쓰는 새 아이템은 불가", inv.CanAddAll(Items((1001, 3))) && !inv.CanAddAll(Items((1003, 3))));
        Program.Check("칸 없음: 여러 종류 확인 — 물약만이면 통과, 섞여도 칸 쓰는 것이 넘치면 불가",
            inv.CanAddAll(Items((1001, 3), (1002, 3))) && !inv.CanAddAll(Items((1001, 3), (1003, 1))));
        Program.Check("칸 없음: 보관 상한(MaxItemStack)은 그대로 — 넘으면 막힌다", !inv.TryAdd(1001, GameConsts.MaxItemStack, out _) && !inv.CanAddAll(Items((1001, GameConsts.MaxItemStack))));

        // 칸이 비면 칸 쓰는 새 아이템이 들어가고, 물약은 칸 수에 영향이 없다.
        inv.TryRemove(5001, 1, out _);
        Program.Check("칸 없음: 칸이 하나 비면 새 아이템이 들어가고 물약 수는 칸 수에 세지 않는다", inv.TryAdd(1003, 1, out _) && inv.SlotCount == 2 && inv.GetCount(1001) == 10);

        // 끝까지 확장한 가방(42칸)이 가득 찬 채 물약을 가져도 저장/통지가 잘리지 않는다.
        Inventory full = new Inventory { Capacity = (int)GameConsts.MaxInventorySlots, NoSlot = id => id == 1001 || id == 1002 };
        for (uint i = 0; i < GameConsts.MaxInventorySlots; ++i)
            full.TryAdd(5000 + i, 1, out _);
        full.TryAdd(1001, 300, out _);
        full.TryAdd(1002, 200, out _);
        List<KeyValuePair<uint, uint>> saved = new List<KeyValuePair<uint, uint>>();
        full.CopyTo(saved, PlayerState.MaxItems);
        Program.Check("칸 없음: 42칸 가득 + 물약 2종도 저장 목록에 모두 담긴다", saved.Count == (int)GameConsts.MaxInventorySlots + 2 && full.SlotCount == (int)GameConsts.MaxInventorySlots);
        uint[] ids = new uint[saved.Count], cnts = new uint[saved.Count];
        for (int i = 0; i < saved.Count; ++i) { ids[i] = saved[i].Key; cnts[i] = saved[i].Value; }
        byte[] buf = new byte[ZcInventoryNotify.Size];
        new ZcInventoryNotify { Count = saved.Count, BagStep = 3, ItemIds = ids, Counts = cnts }.Write(buf);
        Program.Check("칸 없음: 가방 통지에도 모두 실린다", ZcInventoryNotify.TryRead(buf, out ZcInventoryNotify back) && back.Count == saved.Count);

        // 연결하지 않으면(기본) 모든 아이템이 칸을 쓴다.
        Inventory plain = new Inventory { Capacity = 1 };
        plain.TryAdd(5000, 1, out _);
        Program.Check("칸 없음: 연결하지 않으면 모든 아이템이 칸을 쓴다", !plain.TryAdd(1001, 1, out _));
    }
}
