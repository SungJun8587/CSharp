// 계급 시험: 데이터 검증(번호/조건/보너스/공적치), 패킷 왕복, 저장 상태 왕복, 존 연동(진급 판정과 통지, 능력치 보너스, 복원 보정).
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class RankTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public RankPromoteResult? LastResult(ulong sid)
        {
            RankPromoteResult? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == RankPacketType.PromoteRes && ZcRankPromoteRes.TryRead(s.Data, out ZcRankPromoteRes n)) r = (RankPromoteResult)n.Result;
            return r;
        }
        public ZcRankNotify? LastRank(ulong sid)
        {
            ZcRankNotify? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == RankPacketType.Notify && ZcRankNotify.TryRead(s.Data, out ZcRankNotify n)) r = n;
            return r;
        }
        public ZcPlayerNameNotify? LastName(ulong sid)
        {
            ZcPlayerNameNotify? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PlayerNamePacketType.Notify && ZcPlayerNameNotify.TryRead(s.Data, out ZcPlayerNameNotify n)) r = n;
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "PetTier.json")) && File.Exists(Path.Combine(p, "Rank.json"))) return p;
        }
        return null;
    }

    private static byte[] Req(uint npc) { byte[] b = new byte[ZcRankPromoteReq.Size]; new ZcRankPromoteReq { NpcId = npc }.Write(b); return b; }

    private static RankRow Row(uint rank, string name, uint level, uint merit, uint atk = 0, uint def = 0, uint hp = 0)
        => new RankRow { Rank = rank, Name = name, MinLevel = level, Merit = merit, AttackPermille = atk, DefensePermille = def, HpPermille = hp };

    public static void Run()
    {
        Wire();
        Data();
        Zone();
        Loading();
    }

    private static void Wire()
    {
        byte[] b = new byte[ZcRankNotify.Size];
        new ZcRankNotify { Rank = 5, Merit = 123456 }.Write(b);
        Program.Check("계급 패킷: 통지 왕복(2068, 12바이트)", b.Length == 12 && ZcRankNotify.TryRead(b, out ZcRankNotify n) && n.Rank == 5 && n.Merit == 123456 && RankPacketType.Notify == 2068);
        byte[] q = new byte[ZcRankPromoteReq.Size];
        new ZcRankPromoteReq { NpcId = 77 }.Write(q);
        Program.Check("계급 패킷: 요청 왕복(2069, 8바이트)", q.Length == 8 && ZcRankPromoteReq.TryRead(q, out ZcRankPromoteReq rq) && rq.NpcId == 77 && RankPacketType.PromoteReq == 2069);
        byte[] r = new byte[ZcRankPromoteRes.Size];
        new ZcRankPromoteRes { NpcId = 9, Result = (byte)RankPromoteResult.MeritTooLow, Rank = 3 }.Write(r);
        Program.Check("계급 패킷: 결과 왕복(2070, 12바이트)", r.Length == 12 && ZcRankPromoteRes.TryRead(r, out ZcRankPromoteRes rs) && rs.NpcId == 9 && rs.Result == 5 && rs.Rank == 3 && RankPacketType.PromoteRes == 2070);
        Program.Check("계급 패킷: 결과 코드 값 고정(뷰어와 같은 표)", (int)RankPromoteResult.Ok == 0 && (int)RankPromoteResult.Unknown == 1 && (int)RankPromoteResult.TooFar == 2 && (int)RankPromoteResult.Dead == 3 && (int)RankPromoteResult.LevelTooLow == 4 && (int)RankPromoteResult.MeritTooLow == 5 && (int)RankPromoteResult.MaxRank == 6);
        Program.Check("계급 패킷: 짧은 패킷은 거부", !ZcRankNotify.TryRead(new byte[8], out _) && !ZcRankPromoteReq.TryRead(new byte[4], out _) && !ZcRankPromoteRes.TryRead(new byte[10], out _));

        byte[] nb = new byte[ZcPlayerNameNotify.Size];
        new ZcPlayerNameNotify { EntityId = 42, Name = "홍길동", Rank = 7 }.Write(nb);
        Program.Check("이름 통지: 계급이 이름 뒤에 실려 왕복(48바이트)", ZcPlayerNameNotify.Size == 48 && ZcPlayerNameNotify.TryRead(nb, out ZcPlayerNameNotify nn) && nn.EntityId == 42 && nn.Name == "홍길동" && nn.Rank == 7);

        PlayerState st = new PlayerState { CharId = 3, HeroId = 1, Level = 12, Rank = 4, Merit = 987654 };
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("계급 저장: 상태 패킷 왕복(계급/공적치)", ok && got.State.Rank == 4 && got.State.Merit == 987654 && got.State.Level == 12);
        PlayerState copy = Game.Persistence.PlayerStateCopy.Clone(st);
        Program.Check("계급 저장: 복사본에 계급/공적치", copy.Rank == 4 && copy.Merit == 987654);
        ulong[] h1 = Game.Persistence.PlayerStateFingerprint.Compute(st);
        PlayerState moved = Game.Persistence.PlayerStateCopy.Clone(st); moved.Merit += 1;
        ulong[] h2 = Game.Persistence.PlayerStateFingerprint.Compute(moved);
        Program.Check("계급 저장: 공적치가 바뀌면 지문이 달라진다", h1[0] != h2[0]);
    }

    private static void Data()
    {
        RankData d = new RankData();
        Program.Check("계급 데이터: 비어 있으면 꺼져 있다", !d.Enabled && d.Clamp(5) == 0 && d.Find(0) == null);
        Program.Check("계급 데이터: 첫 계급은 번호 0, 조건/보너스 없음", !d.Add(Row(1, "이병", 1, 0)) && !d.Add(Row(0, "훈련병", 1, 5)) && !d.Add(Row(0, "", 1, 0)) && d.Add(Row(0, "훈련병", 1, 0)));
        Program.Check("계급 데이터: 번호는 빠짐없이 이어진다", !d.Add(Row(2, "일병", 5, 100)) && d.Add(Row(1, "이병", 1, 0, 10, 10, 10)) && d.Add(Row(2, "일병", 5, 100, 20, 20, 20)));
        Program.Check("계급 데이터: 레벨/공적치/보너스는 줄지 않는다", !d.Add(Row(3, "상병", 4, 200)) && !d.Add(Row(3, "상병", 6, 50)) && !d.Add(Row(3, "상병", 6, 200, 10)) && d.Add(Row(3, "상병", 8, 100, 30, 30, 30)));
        Program.Check("계급 데이터: 보너스 상한", !d.Add(Row(4, "병장", 9, 300, 10001)));
        Program.Check("계급 데이터: 조회/보정", d.Count == 4 && d.Find(2)!.Name == "일병" && d.Find(4) == null && d.Clamp(9) == 3 && d.Clamp(2) == 2);
        Program.Check("계급 데이터: 공적치 규칙(나누는 값 10, 보스 20배, 경험치 0 이면 0)", d.MeritFor(0, false) == 0 && d.MeritFor(0, true) == 0 && d.MeritFor(1, false) == 1 && d.MeritFor(9, false) == 1 && d.MeritFor(55, false) == 5 && d.MeritFor(55, true) == 100);
        Program.Check("계급 데이터: 규칙 값 검증", !d.SetRule(0, 5) && !d.SetRule(5, 0) && !d.SetRule(5, 10001) && d.SetRule(50, 2) && d.MeritFor(100, false) == 2 && d.MeritFor(100, true) == 4);
        CombatStats s = new CombatStats { MaxHp = 10000, Attack = 1000, Defense = 500 };
        CombatStats b = d.ApplyHeroBonus(s, 2);
        Program.Check("계급 데이터: 보너스는 천분율로 공격/방어/체력에 더해진다", b.Attack == 1020 && b.Defense == 510 && b.MaxHp == 10200 && d.ApplyHeroBonus(s, 0).Attack == 1000 && d.ApplyHeroBonus(s, 99).Attack == 1000);

        string? data = FindData();
        if (data == null) { Program.Check("계급 데이터: GameData", false); return; }
        RankData? loaded = GameDataLoader.LoadRanks(data);
        Program.Check("계급 데이터: Rank.json 로드(훈련병부터 시작, 첫 진급은 레벨 1/공적치 0)", loaded != null && loaded.Count >= 2 && loaded.Find(0)!.Name == "훈련병" && loaded.Find(1)!.Name == "이병" && loaded.Find(1)!.Merit == 0 && loaded.Find(1)!.MinLevel <= 1);
        Program.Check("계급 데이터: Rank.json 은 20단계(원사 다음이 준위, 그 다음이 소위, 끝이 대장)", loaded != null && loaded.Count == 20 && loaded.Find(8)!.Name == "원사" && loaded.Find(9)!.Name == "준위" && loaded.Find(10)!.Name == "소위" && loaded.Find(19)!.Name == "대장");
        Program.Check("계급 데이터: 없는 파일은 계급 기능 꺼짐", GameDataLoader.LoadRanks(Path.Combine(Path.GetTempPath(), "no-rank-" + Guid.NewGuid().ToString("N"))) is RankData empty && !empty.Enabled);
    }

    private static void Loading()
    {
        string root = Path.Combine(Path.GetTempPath(), "rank-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string? data = FindData();
            if (data == null) return;
            MonsterData? monsters = GameDataLoader.LoadMonsters(data);
            CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
            PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
            LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
            if (pets == null || levels == null) { Program.Check("계급 로드: 데이터", false); return; }

            string Npc(string row) { File.WriteAllText(Path.Combine(root, "Npc.json"), "{\"Npc\":[" + row + "]}"); return root; }
            Program.Check("NPC 로드: 모르는 Kind(오타)는 거절", GameDataLoader.LoadNpcs(Npc("{\"Id\":1,\"ZoneId\":1,\"X\":1,\"Y\":1,\"Kind\":\"Promot\"}"), pets) == null);
            Program.Check("NPC 로드: Kind 가 비면 이야기 NPC, 대소문자는 무시", GameDataLoader.LoadNpcs(Npc("{\"Id\":1,\"ZoneId\":1,\"X\":1,\"Y\":1},{\"Id\":2,\"ZoneId\":1,\"X\":1,\"Y\":1,\"Kind\":\"promote\"}"), pets) is NpcData ok && ok.Find(1)!.Kind == NpcKind.Talk && ok.Find(2)!.Kind == NpcKind.Promote && ok.HasKind(NpcKind.Promote) && !ok.HasKind(NpcKind.Shop));
            Program.Check("NPC 로드: 숫자 Kind(범위 밖)는 거절", GameDataLoader.LoadNpcs(Npc("{\"Id\":1,\"ZoneId\":1,\"X\":1,\"Y\":1,\"Kind\":\"9\"}"), pets) == null);
            Program.Check("NPC 로드: 위치가 무한대/NaN 이면 모든 종류에서 거절(거리 검사가 통과해 버린다)", GameDataLoader.LoadNpcs(Npc("{\"Id\":1,\"ZoneId\":1,\"X\":1e999,\"Y\":1,\"Kind\":\"Promote\"}"), pets) == null);

            File.Delete(Path.Combine(root, "Npc.json"));
            string max = levels.MaxLevel.ToString();
            string over = (levels.MaxLevel + 1).ToString();
            File.WriteAllText(Path.Combine(root, "Rank.json"), "{\"Rank\":[{\"Rank\":0,\"Name\":\"가\",\"MinLevel\":1},{\"Rank\":1,\"Name\":\"나\",\"MinLevel\":" + max + "}]}");
            Program.Check("계급 로드: 최고 레벨까지의 조건은 통과", GameDataLoader.LoadRanks(root, levels) is RankData good && good.Count == 2);
            File.WriteAllText(Path.Combine(root, "Rank.json"), "{\"Rank\":[{\"Rank\":0,\"Name\":\"가\",\"MinLevel\":1},{\"Rank\":1,\"Name\":\"나\",\"MinLevel\":" + over + "}]}");
            Program.Check("계급 로드: 최고 레벨을 넘는 조건은 거절(도달할 수 없는 계급)", GameDataLoader.LoadRanks(root, levels) == null);
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) return;
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        DropData? drops = monsters == null ? null : GameDataLoader.LoadDrops(data, monsters);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null) { Program.Check("계급 존: 데이터 로드", false); return; }

        NpcData npcs = new NpcData();
        npcs.Add(new NpcData.Npc { Id = 21, ZoneId = 0, X = 503, Y = 500, Kind = NpcKind.Promote });           // 영웅이 입장하는 자리(500,500) 3 앞
        npcs.Add(new NpcData.Npc { Id = 22, ZoneId = 0, X = 503, Y = 500, Kind = NpcKind.Talk });                          // 진급 NPC 가 아니다
        npcs.Add(new NpcData.Npc { Id = 23, ZoneId = 0, X = 900, Y = 900, Kind = NpcKind.Promote });          // 멀리 있는 진급 NPC
        npcs.Add(new NpcData.Npc { Id = 24, ZoneId = 5, X = 500, Y = 500, Kind = NpcKind.Promote });          // 다른 존의 진급 NPC

        RankData ranks = new RankData();
        ranks.Add(Row(0, "훈련병", 1, 0));
        ranks.Add(Row(1, "이병", 1, 0, 500, 500, 500));
        ranks.Add(Row(2, "일병", 5, 100, 1000, 1000, 1000));

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, drops, levels, currencies, null, null, pets, null, npcs);
        zone.Ranks = ranks;

        // 새 캐릭터는 훈련병으로 입장하고 계급 통지를 받는다.
        const ulong S1 = 9401, C1 = 990601;
        zone.HandleCharName(C1, "병사");
        zone.HandleRestore(new PlayerState { CharId = C1, HeroId = 1, Level = 1 });
        zone.HandleEnter(S1, C1, 1);
        ZonePlayer p1 = (ZonePlayer)zone.FindEntityBase(C1)!;
        Program.Check("계급 존: 새 캐릭터는 훈련병(0)/공적치 0 으로 시작, 입장 때 계급 통지", p1.Rank == 0 && p1.Merit == 0 && link.LastRank(S1) is ZcRankNotify rn && rn.Rank == 0);
        int baseAttack = p1.CombatStats.Attack;

        // 판정: 없는 NPC / 진급 NPC 가 아님 / 다른 존 / 멀리
        zone.HandleClientPacket(S1, Req(404));
        Program.Check("계급 존: 없는 NPC 는 거절(Unknown)", link.LastResult(S1) == RankPromoteResult.Unknown && p1.Rank == 0);
        zone.HandleClientPacket(S1, Req(22));
        Program.Check("계급 존: 진급 NPC 가 아니면 거절(Unknown)", link.LastResult(S1) == RankPromoteResult.Unknown && p1.Rank == 0);
        zone.HandleClientPacket(S1, Req(24));
        Program.Check("계급 존: 다른 존의 NPC 는 거절(Unknown)", link.LastResult(S1) == RankPromoteResult.Unknown && p1.Rank == 0);
        zone.HandleClientPacket(S1, Req(23));
        Program.Check("계급 존: 멀리 있는 NPC 는 거절(TooFar)", link.LastResult(S1) == RankPromoteResult.TooFar && p1.Rank == 0);

        // 성공: 훈련병 -> 이병(레벨 1, 공적치 0). 결과 + 계급 통지 + 이름 통지 + 능력치 보너스.
        int notes = link.Count(S1, RankPacketType.Notify), names = link.Count(S1, PlayerNamePacketType.Notify);
        zone.HandleClientPacket(S1, Req(21));
        Program.Check("계급 존: 훈련교관을 만나면 이병으로 진급", link.LastResult(S1) == RankPromoteResult.Ok && p1.Rank == 1 && link.LastRank(S1) is ZcRankNotify rn1 && rn1.Rank == 1 && link.Count(S1, RankPacketType.Notify) == notes + 1);
        Program.Check("계급 존: 진급하면 주변(본인 포함)에 이름과 계급을 다시 알린다", p1.Name == "병사" && link.Count(S1, PlayerNamePacketType.Notify) == names + 1 && link.LastName(S1)!.Value.Rank == 1 && link.LastName(S1)!.Value.Name == "병사");
        Program.Check("계급 존: 계급 보너스가 공격력에 들어간다(+50%)", p1.CombatStats.Attack == baseAttack + baseAttack * 500 / 1000);

        // 다음 진급: 레벨/공적치
        zone.HandleClientPacket(S1, Req(21));
        Program.Check("계급 존: 레벨이 모자라면 거절(LevelTooLow)", link.LastResult(S1) == RankPromoteResult.LevelTooLow && p1.Rank == 1);

        const ulong S2 = 9402, C2 = 990602;
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 6, Rank = 1, Merit = 99 });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("계급 존: 저장된 계급/공적치를 복원", p2.Rank == 1 && p2.Merit == 99 && link.LastRank(S2) is ZcRankNotify rn2 && rn2.Rank == 1 && rn2.Merit == 99);
        zone.HandleClientPacket(S2, Req(21));
        Program.Check("계급 존: 공적치가 모자라면 거절(MeritTooLow)", link.LastResult(S2) == RankPromoteResult.MeritTooLow && p2.Rank == 1);
        const ulong S5 = 9405, C5 = 990605;
        zone.HandleRestore(new PlayerState { CharId = C5, HeroId = 1, Level = 6, Rank = 1, Merit = 100 });
        zone.HandleEnter(S5, C5, 1);
        ZonePlayer p5 = (ZonePlayer)zone.FindEntityBase(C5)!;
        zone.HandleClientPacket(S5, Req(21));
        Program.Check("계급 존: 공적치가 차면 일병으로 진급(공적치는 줄지 않는다)", link.LastResult(S5) == RankPromoteResult.Ok && p5.Rank == 2 && p5.Merit == 100);
        zone.HandleClientPacket(S5, Req(21));
        Program.Check("계급 존: 최고 계급이면 거절(MaxRank)", link.LastResult(S5) == RankPromoteResult.MaxRank && p5.Rank == 2);

        // 처치 연동: 몬스터를 잡으면 경험치와 같은 길로 공적치가 쌓이고, 본인에게만 통지한다(보스는 배수).
        MonsterTemplate? tmpl = null;
        for (uint mid = 1; mid < 200 && tmpl == null; ++mid)
            if (monsters.FindMonster(mid) is MonsterTemplate mt && levels.ExpOf(mid) > 0) tmpl = mt;
        MethodInfo died = typeof(BattleZone).GetMethod("OnEntityDied", BindingFlags.NonPublic | BindingFlags.Instance)!;
        if (tmpl == null) Program.Check("계급 존: 경험치가 있는 몬스터를 찾음", false);
        else
        {
            Monster slain = new Monster(0x8000000000000001UL, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f);
            uint before = p5.Merit; int notes5 = link.Count(S5, RankPacketType.Notify), notes1 = link.Count(S1, RankPacketType.Notify);
            uint expect = ranks.MeritFor(levels.ExpOf(tmpl.Id), false);
            died.Invoke(zone, new object[] { slain, p5 });
            Program.Check("계급 존: 처치하면 공적치가 쌓이고 본인에게만 통지", expect >= 1 && p5.Merit == before + expect && link.Count(S5, RankPacketType.Notify) == notes5 + 1 && link.LastRank(S5)!.Value.Merit == p5.Merit && link.Count(S1, RankPacketType.Notify) == notes1);
            Monster summoned = new Monster(0x8000000000000002UL, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f);
            before = p5.Merit;
            died.Invoke(zone, new object[] { summoned, null! });
            Program.Check("계급 존: 처치자가 없으면(플레이어가 아니면) 공적치가 쌓이지 않는다", p5.Merit == before);
        }

        // 표가 줄어 넘치는 저장 값은 보정한다.
        const ulong S3 = 9403, C3 = 990603;
        zone.HandleRestore(new PlayerState { CharId = C3, HeroId = 1, Level = 3, Rank = 20, Merit = 5 });
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        Program.Check("계급 존: 표에 없는 계급은 가장 높은 계급으로 보정", p3.Rank == 2);

        // 계급 데이터가 없는 존: 기능이 꺼져 있다.
        RecordingLink link2 = new RecordingLink();
        using BattleZone off = new BattleZone(cfg, link2, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, drops, levels, currencies, null, null, pets, null, npcs);
        const ulong S4 = 9404, C4 = 990604;
        off.HandleRestore(new PlayerState { CharId = C4, HeroId = 1, Level = 6, Rank = 3, Merit = 900 });
        off.HandleEnter(S4, C4, 1);
        ZonePlayer p4 = (ZonePlayer)off.FindEntityBase(C4)!;
        off.HandleClientPacket(S4, Req(21));
        Program.Check("계급 존: 계급 데이터가 없으면 통지도 진급도 없고, 저장된 계급/공적치는 지우지 않고 들고 있다", p4.Rank == 3 && p4.Merit == 900 && link2.Count(S4, RankPacketType.Notify) == 0 && link2.LastResult(S4) == RankPromoteResult.Unknown);
    }
}
