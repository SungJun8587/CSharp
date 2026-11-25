// 전투력 시험: 계산식/가중치 검증/JSON 로더/패킷(서버-뷰어 레이아웃)/존 연동(입장, 레벨 업, 스킬 구매 때 통지). 네트워크 없이 BattleZone 을 직접 구동한다.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;
using ViewerCp = GameViewer.Core.Protocol.ZcCombatPowerNotify;
using ViewerHs = GameViewer.Core.Protocol.ZcHeroStatsNotify;
using ServerHs = Game.ZoneCommon.ZcHeroStatsNotify;

namespace Game.AccountTests;

internal static class CombatPowerTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong clientSessionId, ReadOnlySpan<byte> packet)
            => Sent.Add((clientSessionId, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> clientSessionIds, ReadOnlySpan<byte> packet)
        {
            foreach (ulong id in clientSessionIds) SendToClient(id, packet);
        }

        public List<uint> CombatPowers(ulong sid)
        {
            List<uint> r = new List<uint>();
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == CombatPowerPacketType.Notify && Game.ZoneCommon.ZcCombatPowerNotify.TryRead(s.Data, out Game.ZoneCommon.ZcCombatPowerNotify n))
                    r.Add(n.CombatPower);
            return r;
        }

        public List<ServerHs> HeroStats(ulong sid)
        {
            List<ServerHs> r = new List<ServerHs>();
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == HeroStatsPacketType.Notify && ServerHs.TryRead(s.Data, out ServerHs n))
                    r.Add(n);
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Hero.json")))
                return p;
        }
        return null;
    }

    private static CombatStats Warrior() => new CombatStats { MaxHp = 150, Attack = 12, Defense = 3, AttackRange = 2.5f, AttackIntervalMs = 800, MaxMp = 100, HpRegen = 2, MpRegen = 8 };

    public static void Run()
    {
        Calculation();
        Validation();
        Loader();
        MonsterFormula();
        Wire();
        ZoneFlow();
    }

    private static void Calculation()
    {
        CombatPowerData d = new CombatPowerData();
        // 초당 공격력 12*1000/800 = 15 -> 150, 방어 3*5 = 15, 체력 150, MP 100*0.5 = 50, 회복 (2+8)*2 = 20, 스킬 6*20 = 120
        Program.Check("전투력: 기본 가중치 계산(전사, 스킬 6개) = 505", d.Calculate(Warrior(), 6) == 505u);
        Program.Check("전투력: 스킬이 늘면 SkillWeight 만큼 는다", d.Calculate(Warrior(), 7) - d.Calculate(Warrior(), 6) == 20u);

        CombatStats slow = Warrior(); slow.AttackIntervalMs = 1600;
        Program.Check("전투력: 공격 간격이 2배면 공격 항목이 절반", d.Calculate(Warrior(), 0) - d.Calculate(slow, 0) == 75u);

        CombatStats zeroInterval = Warrior(); zeroInterval.AttackIntervalMs = 0;
        Program.Check("전투력: 공격 간격 0도 안전(1ms 로 본다)", d.Calculate(zeroInterval, 0) > 0);

        CombatStats neg = new CombatStats { MaxHp = -5, Attack = -3, Defense = -1, AttackIntervalMs = 1000, MaxMp = -1, HpRegen = -1, MpRegen = -1 };
        Program.Check("전투력: 음수 능력치와 음수 스킬 수는 0으로 본다", d.Calculate(neg, -4) == 0u);

        CombatPowerData zero = new CombatPowerData { OffenseWeight = 0, DefenseWeight = 0, MaxHpWeight = 0, MaxMpWeight = 0, RegenWeight = 0, SkillWeight = 0 };
        Program.Check("전투력: 가중치가 모두 0이면 0", zero.Calculate(Warrior(), 6) == 0u);

        CombatPowerData onlyHp = new CombatPowerData { OffenseWeight = 0, DefenseWeight = 0, MaxHpWeight = 2.5, MaxMpWeight = 0, RegenWeight = 0, SkillWeight = 0 };
        Program.Check("전투력: 소수 가중치는 버림(150*2.5 = 375)", onlyHp.Calculate(Warrior(), 6) == 375u);

        CombatStats big = new CombatStats { MaxHp = int.MaxValue, Attack = int.MaxValue, Defense = int.MaxValue, AttackIntervalMs = 1, MaxMp = int.MaxValue };
        CombatPowerData huge = new CombatPowerData { OffenseWeight = CombatPowerData.MaxWeight, MaxHpWeight = CombatPowerData.MaxWeight };
        Program.Check("전투력: 아주 큰 값은 uint 상한으로 묶는다", huge.Calculate(big, 100) == uint.MaxValue);
    }

    private static void Validation()
    {
        Program.Check("전투력 검증: 기본 가중치는 유효", new CombatPowerData().Validate(out _));
        Program.Check("전투력 검증: 음수 거부", !new CombatPowerData { DefenseWeight = -0.1 }.Validate(out string e1) && e1.Contains("DefenseWeight"));
        Program.Check("전투력 검증: NaN 거부", !new CombatPowerData { MaxHpWeight = double.NaN }.Validate(out string e2) && e2.Contains("MaxHpWeight"));
        Program.Check("전투력 검증: 무한대 거부", !new CombatPowerData { SkillWeight = double.PositiveInfinity }.Validate(out _));
        Program.Check("전투력 검증: 상한 초과 거부", !new CombatPowerData { OffenseWeight = CombatPowerData.MaxWeight + 1 }.Validate(out _));
        Program.Check("전투력 검증: 상한과 0은 허용", new CombatPowerData { OffenseWeight = CombatPowerData.MaxWeight, MaxMpWeight = 0 }.Validate(out _));
    }

    private static void Loader()
    {
        string dir = Path.Combine(Path.GetTempPath(), "combat_power_" + Environment.ProcessId + "_" + Environment.TickCount64);
        Directory.CreateDirectory(dir);
        try
        {
            CombatPowerData? missing = GameDataLoader.LoadCombatPower(dir);
            Program.Check("전투력 로더: 파일이 없으면 기본 가중치", missing != null && missing.OffenseWeight == 10.0 && missing.SkillWeight == 20.0);

            string path = Path.Combine(dir, GameDataLoader.CombatPowerFileName);
            File.WriteAllText(path, "{ \"OffenseWeight\": 3.5, \"SkillWeight\": 0 }");
            CombatPowerData? partial = GameDataLoader.LoadCombatPower(dir);
            Program.Check("전투력 로더: 적은 키만 바뀌고 나머지는 기본값", partial != null && partial.OffenseWeight == 3.5 && partial.SkillWeight == 0 && partial.MaxHpWeight == 1.0);

            File.WriteAllText(path, "{ \"OffenseWeight\": 1, \"Typo\": 2 }");
            Program.Check("전투력 로더: 모르는 키는 거부(오타가 조용히 묻히지 않는다)", GameDataLoader.LoadCombatPower(dir) == null);

            File.WriteAllText(path, "{ \"OffenseWeight\": -1 }");
            Program.Check("전투력 로더: 범위를 벗어난 값은 거부", GameDataLoader.LoadCombatPower(dir) == null);

            File.WriteAllText(path, "{ \"OffenseWeight\": \"abc\" }");
            Program.Check("전투력 로더: 숫자가 아닌 값은 거부", GameDataLoader.LoadCombatPower(dir) == null);

            File.WriteAllText(path, "not json");
            Program.Check("전투력 로더: 깨진 JSON 은 거부", GameDataLoader.LoadCombatPower(dir) == null);
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        string? data = FindData();
        CombatPowerData? shipped = data == null ? null : GameDataLoader.LoadCombatPower(data);
        Program.Check("전투력 로더: 배포용 GameData/CombatPower.json 이 읽히고 유효", shipped != null && shipped.Validate(out _));
    }

    /// <summary>뷰어의 몬스터 전투력(강함 표시용)이 서버 식과 같은 값을 내는지, 서버/뷰어 가중치 파일을 같이 읽어 맞춰 본다.</summary>
    private static void MonsterFormula()
    {
        CombatPowerData server = new CombatPowerData();
        GameViewer.Core.Logic.CombatPowerRule viewer = new GameViewer.Core.Logic.CombatPowerRule();
        bool same = true;
        int[][] cases = { new[] { 12, 3, 150, 800 }, new[] { 0, 0, 1, 1000 }, new[] { 500, 40, 90000, 1500 }, new[] { 7, 0, 33, 0 } };
        foreach (int[] c in cases)
        {
            CombatStats st = new CombatStats { Attack = c[0], Defense = c[1], MaxHp = c[2], AttackIntervalMs = (uint)c[3] };
            same &= server.Calculate(st, 0) == viewer.OfMonster(c[0], c[1], c[2], (uint)c[3]);
        }
        Program.Check("전투력: 뷰어의 몬스터 전투력이 서버 식과 같다(MP/회복/스킬 0)", same);
        string? dir = null;
        for (string? d = AppContext.BaseDirectory; d != null && dir == null; d = Path.GetDirectoryName(d))
            if (File.Exists(Path.Combine(d, "GameData", "CombatPower.json"))) dir = Path.Combine(d, "GameData");
        if (dir != null)
        {
            GameViewer.Core.Data.GameData gd = GameViewer.Core.Data.GameData.Load(name => { string f = Path.Combine(dir, name + ".json"); return File.Exists(f) ? File.ReadAllText(f) : null; }, 1);
            CombatPowerData? shipped = GameDataLoader.LoadCombatPower(dir);
            Program.Check("전투력: 뷰어가 읽은 가중치가 서버가 읽은 가중치와 같다", shipped != null && gd.CombatPower.OffenseWeight == shipped.OffenseWeight && gd.CombatPower.DefenseWeight == shipped.DefenseWeight && gd.CombatPower.MaxHpWeight == shipped.MaxHpWeight);
        }
    }

    private static void Wire()
    {
        byte[] server = new byte[Game.ZoneCommon.ZcCombatPowerNotify.Size];
        new Game.ZoneCommon.ZcCombatPowerNotify { CombatPower = 123456 }.Write(server);
        Program.Check("전투력 패킷: 서버가 쓴 것을 뷰어가 읽는다", ViewerCp.Parse(server).CombatPower == 123456);

        byte[] viewer = new ViewerCp { CombatPower = uint.MaxValue }.ToBytes();
        Program.Check("전투력 패킷: 뷰어가 쓴 것을 서버가 읽는다", Game.ZoneCommon.ZcCombatPowerNotify.TryRead(viewer, out Game.ZoneCommon.ZcCombatPowerNotify back) && back.CombatPower == uint.MaxValue);
        Program.Check("전투력 패킷: 타입 번호와 크기가 같다",
            ViewerCp.Type == CombatPowerPacketType.Notify && ViewerCp.Size == Game.ZoneCommon.ZcCombatPowerNotify.Size
            && BinaryPrimitives.ReadUInt16LittleEndian(server) == server.Length && BinaryPrimitives.ReadUInt16LittleEndian(server.AsSpan(2)) == CombatPowerPacketType.Notify);
        Program.Check("전투력 패킷: 짧은 패킷은 서버가 거부", !Game.ZoneCommon.ZcCombatPowerNotify.TryRead(new byte[7], out _));

        ServerHs hs = new ServerHs { MaxHp = 1200, MaxMp = 300, Attack = 55, Defense = 20, HpRegen = 4, MpRegen = 2, AttackIntervalMs = 800, AttackRange = 2.5f, Speed = 6f };
        byte[] hsBytes = new byte[ServerHs.Size];
        hs.Write(hsBytes);
        ViewerHs vh = ViewerHs.Parse(hsBytes);
        Program.Check("영웅 능력치 패킷: 서버가 쓴 것을 뷰어가 읽는다", vh.MaxHp == 1200 && vh.MaxMp == 300 && vh.Attack == 55 && vh.Defense == 20 && vh.HpRegen == 4 && vh.MpRegen == 2 && vh.AttackIntervalMs == 800 && vh.AttackRange == 2.5f && vh.Speed == 6f);
        Program.Check("영웅 능력치 패킷: 뷰어가 쓴 것을 서버가 읽는다", ServerHs.TryRead(vh.ToBytes(), out ServerHs hsBack) && hsBack.Attack == 55 && hsBack.Speed == 6f);
        Program.Check("영웅 능력치 패킷: 타입 번호와 크기가 같다",
            ViewerHs.Type == HeroStatsPacketType.Notify && ViewerHs.Size == ServerHs.Size && hsBytes.Length == 40
            && BinaryPrimitives.ReadUInt16LittleEndian(hsBytes) == hsBytes.Length && BinaryPrimitives.ReadUInt16LittleEndian(hsBytes.AsSpan(2)) == HeroStatsPacketType.Notify);
        Program.Check("영웅 능력치 패킷: 짧은 패킷은 서버가 거부", !ServerHs.TryRead(new byte[39], out _));

        bool malformed = false;
        try { ViewerCp.Parse(new byte[5]); }
        catch (GameViewer.Core.Protocol.PacketFormatException) { malformed = true; }
        Program.Check("전투력 패킷: 짧은 패킷은 뷰어가 PacketFormatException", malformed);
    }

    private static void ZoneFlow()
    {
        string? data = FindData();
        if (data == null)
        {
            Program.Check("전투력 존 연동: GameData 폴더를 찾았다", false);
            return;
        }

        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        if (heroes == null || monsters == null || levels == null || currencies == null)
        {
            Program.Check("전투력 존 연동: 데이터 로드", false);
            return;
        }

        CombatPowerData rules = new CombatPowerData();
        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, rules);

        // 레벨 1 입장: 전투력을 한 번 받고, 값은 서버가 가진 능력치/스킬로 계산한 것과 같다.
        const ulong Sid1 = 9101, Char1 = 880401;
        zone.HandleEnter(Sid1, Char1, 1);
        ZonePlayer p1 = (ZonePlayer)zone.FindEntityBase(Char1)!;
        List<uint> got = link.CombatPowers(Sid1);
        uint expect1 = rules.Calculate(p1.CombatStats, p1.Skills.Count);
        List<ServerHs> hs1 = link.HeroStats(Sid1);
        Program.Check("영웅 능력치 존 연동: 입장 때 한 번 통지, 값은 서버의 전투 능력치",
            hs1.Count == 1 && hs1[0].Attack == p1.CombatStats.Attack && hs1[0].Defense == p1.CombatStats.Defense && hs1[0].MaxHp == p1.CombatStats.MaxHp
            && hs1[0].MaxMp == p1.CombatStats.MaxMp && hs1[0].AttackIntervalMs == (uint)p1.CombatStats.AttackIntervalMs && hs1[0].Speed > 0);
        Program.Check("전투력 존 연동: 입장 때 한 번 통지", got.Count == 1 && got[0] == expect1 && expect1 > 0 && p1.CombatPower == expect1);

        // 레벨 업: 능력치 배율과 새 무료 스킬이 반영된 새 값이 한 번만 통지된다.
        MethodInfo grant = typeof(BattleZone).GetMethod("GrantExp", BindingFlags.NonPublic | BindingFlags.Instance)!;
        grant.Invoke(zone, new object[] { p1, levels.ExpToNext(1) });
        got = link.CombatPowers(Sid1);
        uint expect2 = rules.Calculate(p1.CombatStats, p1.Skills.Count);
        List<ServerHs> hs2 = link.HeroStats(Sid1);
        Program.Check("영웅 능력치 존 연동: 레벨 업 때 오른 능력치를 한 번 통지", hs2.Count == 2 && hs2[1].Attack == p1.CombatStats.Attack && hs2[1].MaxHp == p1.CombatStats.MaxHp && hs2[1].MaxHp > hs1[0].MaxHp);
        Program.Check("전투력 존 연동: 레벨 업 때 오른 값을 한 번 통지", p1.Level == 2 && got.Count == 2 && got[1] == expect2 && expect2 > expect1);

        // 경험치만 오르고 레벨이 그대로면 통지하지 않는다.
        grant.Invoke(zone, new object[] { p1, 1u });
        Program.Check("전투력 존 연동: 레벨이 그대로면 통지하지 않는다", p1.Level == 2 && link.CombatPowers(Sid1).Count == 2 && link.HeroStats(Sid1).Count == 2);

        // 높은 레벨로 복원 입장: 저장된 레벨의 능력치로 계산한다.
        const ulong Sid2 = 9102, Char2 = 880402;
        uint high = Math.Min(levels.MaxLevel, 10u);
        PlayerState seed = new PlayerState { CharId = Char2, HeroId = 1, Level = high };
        zone.HandleRestore(seed);
        zone.HandleEnter(Sid2, Char2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(Char2)!;
        got = link.CombatPowers(Sid2);
        Program.Check("전투력 존 연동: 복원 입장은 저장된 레벨의 전투력", p2.Level == high && got.Count == 1 && got[0] == rules.Calculate(p2.CombatStats, p2.Skills.Count) && got[0] > expect1);

        // 상점 스킬 구매: 보유 스킬이 하나 늘어 SkillWeight 만큼만 오르고, 거부된 구매(이미 보유)는 통지하지 않는다.
        uint price60 = 0;
        foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "HeroSkill.json"))).RootElement.GetProperty("HeroSkill").EnumerateArray())
            if (r.GetProperty("HeroId").GetUInt32() == 1 && r.GetProperty("SkillId").GetUInt32() == 60)
                price60 = r.GetProperty("Price").GetUInt32();
        const ulong Sid3 = 9103, Char3 = 880403;
        PlayerState buyer = new PlayerState { CharId = Char3, HeroId = 1, Level = SkillRules.SlotUnlockLevel(7) };
        buyer.Wallet.Add(new KeyValuePair<uint, uint>(1, price60 + 2000));
        zone.HandleRestore(buyer);
        zone.HandleEnter(Sid3, Char3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(Char3)!;
        uint before = link.CombatPowers(Sid3)[0];
        int owned = p3.Skills.Count;

        byte[] buy = new byte[Game.ZoneCommon.ZcSkillBuyReq.Size];
        new Game.ZoneCommon.ZcSkillBuyReq { SkillId = 60 }.Write(buy);
        zone.HandleClientPacket(Sid3, buy);
        got = link.CombatPowers(Sid3);
        Program.Check("전투력 존 연동: 스킬을 사면 SkillWeight 만큼 오른 값을 통지", price60 > 0 && p3.Skills.Count == owned + 1 && got.Count == 2 && got[1] - before == 20u && p3.CombatPower == got[1]);

        zone.HandleClientPacket(Sid3, buy);     // 이미 보유
        Program.Check("전투력 존 연동: 거부된 구매는 통지하지 않는다", link.CombatPowers(Sid3).Count == 2);
    }
}
