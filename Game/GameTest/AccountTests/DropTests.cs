// 드롭 시험: Drop.json 로드(대나무 줄과 Rolls), Rolls 검증, 한 줄이 한 번의 사망에 여러 지면 아이템을 만드는 것. 네트워크 없이 BattleZone 을 직접 구동한다.
using System;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class DropTests
{
    private const uint Bamboo = 5001, GoldBamboo = 5002;

    private sealed class NullLink : IZoneLink
    {
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong clientSessionId, ReadOnlySpan<byte> packet) { }
        public void SendToClients(ReadOnlySpan<ulong> clientSessionIds, ReadOnlySpan<byte> packet) { }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "DropGroup.json")))
                return p;
        }
        return null;
    }

    public static void Run()
    {
        string? data = FindData();
        HeroData? heroes = data == null ? null : GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = data == null ? null : GameDataLoader.LoadMonsters(data);
        DropData? table = monsters == null ? null : GameDataLoader.LoadDrops(data!, monsters);
        if (heroes == null || monsters == null || table == null)
        {
            Program.Check("드롭: 데이터 로드", false);
            return;
        }
        Program.Check("드롭: DropGroup.json 로드(택일/독립/Rolls 포함, 검증 통과)", table.EntryCount > 0);

        // 대나무 줄: 모든 일반 몬스터에 일반(5001)/황금(5002) 대나무가 있고, 일반은 한 번에 여러 개가 떨어질 수 있다(Rolls > 1).
        IReadOnlyList<DropEntry>? slime = table.Find(1);
        DropEntry? b = null, g = null;
        if (slime != null)
            foreach (DropEntry e in slime)
            {
                if (e.ItemId == Bamboo) b = e;
                if (e.ItemId == GoldBamboo) g = e;
            }
        Program.Check("드롭: 슬라임에 대나무 줄이 있고 여러 번 굴린다", b != null && g != null && b.Rolls > 1 && g.ChancePermille < b.ChancePermille);
        IReadOnlyList<DropEntry>? potion = table.Find(3);
        bool oldRowsKeepOneRoll = false;
        if (potion != null)
            foreach (DropEntry e in potion)
                if (e.ItemId == 1004) oldRowsKeepOneRoll = e.Rolls == 1;
        Program.Check("드롭: 기존 줄은 Rolls 1이라 동작이 그대로", oldRowsKeepOneRoll);

        // 택일: HP/MP/캡슐은 한 번의 사망에 최대 하나이므로 택일 행이고(독립 줄에는 없다), 구간 합이 1000 이하이며 수량은 1개다.
        IReadOnlyList<DropEntry>? pick = table.FindPick(1);
        uint pickSum = 0;
        bool pickOk = pick != null && pick.Count == 3, none = true;
        if (pick != null)
            foreach (DropEntry e in pick) { pickSum += e.ChancePermille; pickOk &= e.MinCount == 1 && e.MaxCount == 1 && (e.ItemId == 1001 || e.ItemId == 1002 || e.ItemId == 1201); }
        foreach (DropEntry e in slime ?? new List<DropEntry>())
            none &= e.ItemId != 1001 && e.ItemId != 1002 && e.ItemId != 1201;
        Program.Check("드롭: 슬라임은 HP/MP/캡슐 택일(합 1000 이하, 1개)이고 대나무는 따로 굴린다", pickOk && pickSum <= 1000 && none);
        IReadOnlyList<DropEntry>? boss = table.FindPick(122);
        Program.Check("드롭: 보스는 캡슐을 택일로 높은 확률로 준다", boss != null && boss.Count == 1 && boss[0].ItemId == 1201 && boss[0].ChancePermille > pick![2].ChancePermille);

        // 택일 검증: 합이 1000을 넘으면 거부, 1000이면 통과.
        DropData pv = new DropData();
        pv.AddPick(2, new DropEntry { ItemId = 1001, ChancePermille = 600, MinCount = 1, MaxCount = 1 });
        pv.AddPick(2, new DropEntry { ItemId = 1002, ChancePermille = 401, MinCount = 1, MaxCount = 1 });
        Program.Check("택일 검증: 합이 1000을 넘으면 거부", !pv.Validate(monsters, out _));
        pv = new DropData();
        pv.AddPick(2, new DropEntry { ItemId = 1001, ChancePermille = 600, MinCount = 1, MaxCount = 1 });
        pv.AddPick(2, new DropEntry { ItemId = 1002, ChancePermille = 400, MinCount = 1, MaxCount = 1 });
        Program.Check("택일 검증: 합이 1000이면 통과", pv.Validate(monsters, out _));

        // 검증: Rolls 0 과 상한 초과는 거부, 상한 값은 통과.
        DropData v = new DropData();
        v.Add(2, new DropEntry { ItemId = Bamboo, ChancePermille = 100, Rolls = 0 });
        Program.Check("드롭 검증: Rolls 0 은 거부", !v.Validate(monsters, out _));
        v = new DropData();
        v.Add(2, new DropEntry { ItemId = Bamboo, ChancePermille = 100, Rolls = DropData.MaxDropRolls + 1 });
        Program.Check("드롭 검증: 상한 초과는 거부", !v.Validate(monsters, out _));
        v = new DropData();
        v.Add(2, new DropEntry { ItemId = Bamboo, ChancePermille = 100, Rolls = DropData.MaxDropRolls });
        Program.Check("드롭 검증: 상한 값은 통과", v.Validate(monsters, out _));

        // 존 동작: 확률 1000 이면 Rolls 만큼 별도 지면 아이템이 생긴다. 줄 여러 개(Rolls 1 + Rolls 3)는 각자 독립이다.
        MonsterTemplate? tmpl = monsters.FindMonster(2);
        if (tmpl == null)
        {
            Program.Check("드롭: 몬스터 2 템플릿", false);
            return;
        }
        DropData custom = new DropData();
        custom.Add(2, new DropEntry { ItemId = Bamboo, ChancePermille = 1000, MinCount = 1, MaxCount = 1, Rolls = 5 });
        custom.Add(2, new DropEntry { ItemId = GoldBamboo, ChancePermille = 1000, MinCount = 2, MaxCount = 2, Rolls = 1 });
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, new NullLink(), new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, custom);
        Monster m = new Monster(0x8000000000000001UL, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f);
        zone.Drops.OnMonsterDied(m, null);
        Program.Check("드롭: 확률 1000, Rolls 5 + 1줄 = 지면 아이템 6개", zone.Drops.GroundCount == 6 && zone.Drops.Dropped == 6);

        DropData none = new DropData();
        none.Add(2, new DropEntry { ItemId = Bamboo, ChancePermille = 1, Rolls = 1 });
        using BattleZone zone2 = new BattleZone(cfg, new NullLink(), new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, none);
        int total = 0;
        for (int i = 0; i < 200; ++i)
        {
            zone2.Drops.OnMonsterDied(new Monster(0x8000000000000100UL + (ulong)i, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f), null);
            total = zone2.Drops.GroundCount;
        }
        Program.Check("드롭: 확률 1/1000 은 거의 떨어지지 않는다", total <= 5);

        // 실제 표로 한 번 굴려 보기: 슬라임을 여러 번 잡으면 일반 대나무(평균 0.6개)가 나온다.
        using BattleZone zone3 = new BattleZone(cfg, new NullLink(), new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, table);
        MonsterTemplate? slimeT = monsters.FindMonster(1);
        if (slimeT != null)
        {
            for (int i = 0; i < 100; ++i)
                zone3.Drops.OnMonsterDied(new Monster(0x8000000000001000UL + (ulong)i, slimeT, null, new Vec2 { X = 500, Y = 500 }, 0.0f), null);
            Program.Check("드롭: 실제 표로 슬라임 100마리를 잡으면 아이템이 나온다", zone3.Drops.Dropped > 0);
        }
    }
}
