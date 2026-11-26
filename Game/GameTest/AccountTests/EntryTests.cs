// 방어 공식(퍼센트 감쇠)과 존 입장 최소 레벨 시험.
using System;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class EntryTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<byte[]> ToGateway = new List<byte[]>();
        public void SendToGateway(ReadOnlySpan<byte> packet) => ToGateway.Add(packet.ToArray());
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) { }
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { }
        public ZoneEnterRes LastEnter()
        {
            ZoneEnterRes r = default;
            foreach (byte[] p in ToGateway) if (ZoneEnterRes.TryRead(p, out ZoneEnterRes x)) r = x;
            return r;
        }
        public int Saves(ulong charId)
        {
            int n = 0;
            foreach (byte[] p in ToGateway) if (ZoneStateSave.TryRead(p, out ZoneStateSave s) && s.State.CharId == charId) ++n;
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
        // 방어: 피해 = 원피해 × K / (K + 방어)
        uint k = GameConsts.DefenseConstant;
        Program.Check("방어: 방어 0이면 원피해 그대로", SkillRules.Mitigate(100, 0, 1) == 100);
        Program.Check("방어: 방어가 K이면 절반", SkillRules.Mitigate(100, (int)k, 1) == 50);
        Program.Check("방어: 방어가 커도 최소 피해", SkillRules.Mitigate(100, 100000000, 1) == 1 && SkillRules.Mitigate(1, 50, 3) == 3);
        Program.Check("방어: 음수 방어는 0으로 본다", SkillRules.Mitigate(100, -50, 1) == 100);
        Program.Check("방어: 아주 큰 피해도 넘치지 않는다", SkillRules.Mitigate(long.MaxValue, 0, 1) == int.MaxValue && SkillRules.Mitigate(0, 0, 1) == 1);
        Program.Check("방어: 높을수록 피해가 줄고 같은 방어 차이는 클래스 편차를 줄인다",
            SkillRules.Mitigate(100, 30, 1) < SkillRules.Mitigate(100, 5, 1) && SkillRules.Mitigate(100, 30, 1) >= 80);

        string? data = FindData();
        if (data == null) { Program.Check("입장: GameData", false); return; }
        ZoneRuleFile.TryLoad(data, out ZoneRuleFile? rules);
        Program.Check("입장: 실제 데이터의 제한(존 0/1 없음, 존 2는 5, 표에 없는 존은 없음)", rules != null && rules.MinLevelOf(0) == 0 && rules.MinLevelOf(1) == 0 && rules.MinLevelOf(2) == 5 && rules.MinLevelOf(10) == 0 && rules.MinLevelOf(99) == 0);

        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        if (heroes == null || monsters == null || levels == null) { Program.Check("입장: 데이터 로드", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels);
        zone.GuardEnabled = false;
        zone.EntryMinLevel = 10;

        zone.HandleRestore(new PlayerState { CharId = 990701, HeroId = 1, Level = 9 });
        zone.HandleEnter(9701, 990701, 1);
        ZoneEnterRes r = link.LastEnter();
        Program.Check("입장: 레벨이 모자라면 거부(LevelTooLow)", r.Success == 0 && r.Reason == (byte)ZoneEnterResult.LevelTooLow && zone.FindEntityBase(990701) == null);
        Program.Check("입장: 거부해도 상태를 Gateway에 돌려보낸다", link.Saves(990701) == 1);

        zone.HandleRestore(new PlayerState { CharId = 990702, HeroId = 1, Level = 10 });
        zone.HandleEnter(9702, 990702, 1);
        Program.Check("입장: 최소 레벨이면 입장", link.LastEnter().Success == 1 && zone.FindEntityBase(990702) != null);

        zone.HandleEnter(9703, 990703, 1);
        Program.Check("입장: 보관 상태가 없는 새 캐릭터는 1레벨로 본다", link.LastEnter().Success == 0 && link.LastEnter().Reason == (byte)ZoneEnterResult.LevelTooLow && link.Saves(990703) == 0);

        zone.EntryMinLevel = 0;
        zone.HandleEnter(9704, 990704, 1);
        Program.Check("입장: 제한이 0이면 아무나 입장", link.LastEnter().Success == 1);
    }
}
