// NPC 선물 시험: 패킷 왕복/값 고정, 데이터 로드 검증, 존 연동(자동 지급 중단, 거리/레벨/보유 검증, 처음 받으면 장착, 저장 상태).
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class NpcTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public NpcGiftResult? LastResult(ulong sid)
        {
            NpcGiftResult? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == NpcPacketType.GiftRes && ZcNpcGiftRes.TryRead(s.Data, out ZcNpcGiftRes n)) r = (NpcGiftResult)n.Result;
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "PetTier.json")) && File.Exists(Path.Combine(p, "Npc.json"))) return p;
        }
        return null;
    }

    private static byte[] Req(uint npc) { byte[] b = new byte[ZcNpcGiftReq.Size]; new ZcNpcGiftReq { NpcId = npc }.Write(b); return b; }

    public static void Run()
    {
        Wire();
        Data();
        Zone();
    }

    private static void Wire()
    {
        byte[] b = Req(77);
        Program.Check("NPC 패킷: 요청 왕복과 타입 번호", ZcNpcGiftReq.TryRead(b, out ZcNpcGiftReq r) && r.NpcId == 77 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)) == NpcPacketType.GiftReq && NpcPacketType.GiftReq == 2066 && NpcPacketType.GiftRes == 2067);
        byte[] o = new byte[ZcNpcGiftRes.Size]; new ZcNpcGiftRes { NpcId = 5, Result = (byte)NpcGiftResult.TooFar, Tier = 1 }.Write(o);
        Program.Check("NPC 패킷: 결과 왕복", ZcNpcGiftRes.TryRead(o, out ZcNpcGiftRes res) && res.NpcId == 5 && res.Result == 2 && res.Tier == 1);
        Program.Check("NPC 결과 코드: 값 고정(뷰어와 같은 표)", (int)NpcGiftResult.Ok == 0 && (int)NpcGiftResult.Unknown == 1 && (int)NpcGiftResult.TooFar == 2 && (int)NpcGiftResult.Dead == 3 && (int)NpcGiftResult.LevelTooLow == 4 && (int)NpcGiftResult.AlreadyOwned == 5);
        Program.Check("NPC 패킷: 짧은 패킷은 읽지 않는다", !ZcNpcGiftReq.TryRead(new byte[4], out _) && !ZcNpcGiftRes.TryRead(new byte[8], out _));
    }

    private static void Data()
    {
        NpcData d = new NpcData();
        Program.Check("NPC 데이터: 추가/조회/중복 거부", d.Add(new NpcData.Npc { Id = 1, ZoneId = 1, PetTier = 1, Kind = NpcKind.PetGift }) && !d.Add(new NpcData.Npc { Id = 1 }) && !d.Add(new NpcData.Npc { Id = 0 }) && d.Find(1) != null && d.Find(2) == null);
        Program.Check("NPC 데이터: 선물 NPC 만 판다 단계를 가진다(Talk 에 단계, 선물에 0 은 거절)", !new NpcData().Add(new NpcData.Npc { Id = 1, Kind = NpcKind.Talk, PetTier = 1 }) && !new NpcData().Add(new NpcData.Npc { Id = 1, Kind = NpcKind.PetGift, PetTier = 0 }) && new NpcData().Add(new NpcData.Npc { Id = 1, Kind = NpcKind.Shop }));
        Program.Check("NPC 데이터: 선물 단계만 자동 지급 제외", d.IsGiftTier(1) && !d.IsGiftTier(2));
        string? data = FindData();
        if (data == null) { Program.Check("NPC 데이터: GameData", false); return; }
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        NpcData? loaded = pets == null ? null : GameDataLoader.LoadNpcs(data, pets);
        Program.Check("NPC 데이터: Npc.json 로드(죽림 노인이 존 1 에서 1단계 판다를 준다)", loaded != null && loaded.Find(1) != null && loaded.Find(1)!.ZoneId == 1 && loaded.Find(1)!.PetTier == 1 && loaded.IsGiftTier(1));
        Program.Check("NPC 데이터: 이야기만 하는 NPC(Talk), 상인(Shop), 훈련교관(Promote)은 선물 단계가 없다", loaded != null && loaded.Find(2) != null && loaded.Find(2)!.ZoneId == 2 && loaded.Find(2)!.PetTier == 0 && loaded.Find(3) != null && loaded.Find(3)!.ZoneId == 1 && loaded.Find(3)!.PetTier == 0 && loaded.Find(4) != null && loaded.Find(4)!.Kind == NpcKind.Promote && loaded.Find(4)!.ZoneId == 1 && loaded.Find(4)!.PetTier == 0 && loaded.Find(5) != null && loaded.Find(5)!.Kind == NpcKind.Talk && loaded.Find(5)!.ZoneId == 1 && loaded.Find(5)!.PetTier == 0 && loaded.Find(6) != null && loaded.Find(6)!.Kind == NpcKind.Talk && loaded.Find(6)!.ZoneId == 2 && loaded.Find(6)!.PetTier == 0 && loaded.Find(7) != null && loaded.Find(7)!.Kind == NpcKind.Promote && loaded.Find(7)!.ZoneId == 2 && loaded.Find(8) != null && loaded.Find(8)!.Kind == NpcKind.Talk && loaded.Find(8)!.ZoneId == 2 && loaded.Count == 8);
        Program.Check("NPC 데이터: 없는 파일은 빈 데이터로 구동", GameDataLoader.LoadNpcs(Path.Combine(Path.GetTempPath(), "no-npc-" + Guid.NewGuid().ToString("N")), pets!) is NpcData empty && empty.Count == 0);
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
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null) { Program.Check("NPC 존: 데이터 로드", false); return; }

        NpcData npcs = new NpcData();
        npcs.Add(new NpcData.Npc { Id = 7, ZoneId = 0, X = 503, Y = 500, PetTier = 1, MinLevel = 10, Kind = NpcKind.PetGift });       // 영웅이 입장하는 자리(500,500) 3 앞
        npcs.Add(new NpcData.Npc { Id = 8, ZoneId = 0, X = 900, Y = 900, PetTier = 1, MinLevel = 10, Kind = NpcKind.PetGift });       // 멀리 있는 NPC
        npcs.Add(new NpcData.Npc { Id = 9, ZoneId = 5, X = 500, Y = 500, PetTier = 1, MinLevel = 10, Kind = NpcKind.PetGift });       // 다른 존의 NPC

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, drops, levels, currencies, null, null, pets, null, npcs);

        // 레벨 10 이어도 NPC 가 주는 1단계는 자동으로 받지 못한다.
        const ulong S1 = 9301, C1 = 990501;
        zone.HandleRestore(new PlayerState { CharId = C1, HeroId = 1, Level = 10 });
        zone.HandleEnter(S1, C1, 1);
        ZonePlayer p1 = (ZonePlayer)zone.FindEntityBase(C1)!;
        Program.Check("NPC 존: NPC 가 주는 판다는 레벨이 되어도 자동 지급하지 않는다", !p1.Pets.Owns(1) && p1.Pets.Equipped == 0);

        // 거리/존/없는 NPC
        zone.HandleClientPacket(S1, Req(8));
        Program.Check("NPC 존: 멀리 있는 NPC 는 거절(TooFar)", link.LastResult(S1) == NpcGiftResult.TooFar && !p1.Pets.Owns(1));
        zone.HandleClientPacket(S1, Req(9));
        Program.Check("NPC 존: 다른 존의 NPC 는 거절(Unknown)", link.LastResult(S1) == NpcGiftResult.Unknown && !p1.Pets.Owns(1));
        zone.HandleClientPacket(S1, Req(404));
        Program.Check("NPC 존: 없는 NPC 는 거절(Unknown)", link.LastResult(S1) == NpcGiftResult.Unknown);

        // 성공: 받고 장착, 보유 현황 통지
        int books = link.Count(S1, PetPacketType.Notify);
        zone.HandleClientPacket(S1, Req(7));
        Program.Check("NPC 존: 가까이서 받으면 지급+자동 장착+보유 통지", link.LastResult(S1) == NpcGiftResult.Ok && p1.Pets.Owns(1) && p1.Pets.Equipped == 1 && link.Count(S1, PetPacketType.Notify) == books + 1);
        zone.HandleClientPacket(S1, Req(7));
        Program.Check("NPC 존: 두 번 받을 수 없다(AlreadyOwned)", link.LastResult(S1) == NpcGiftResult.AlreadyOwned);

        // 레벨 부족
        const ulong S2 = 9302, C2 = 990502;
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 3 });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        zone.HandleClientPacket(S2, Req(7));
        Program.Check("NPC 존: 레벨이 모자라면 거절(LevelTooLow)", link.LastResult(S2) == NpcGiftResult.LevelTooLow && !p2.Pets.Owns(1));

        // 이미 판다를 가진 채(예전에 자동 지급을 받은 캐릭터)로 입장하면 그대로 유지된다.
        const ulong S3 = 9303, C3 = 990503;
        PlayerState old = new PlayerState { CharId = C3, HeroId = 1, Level = 12, EquippedPet = 1 };
        old.Pets.Add(new PetRecord { Tier = 1, Level = 2, Exp = 5 });
        zone.HandleRestore(old);
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        Program.Check("NPC 존: 이미 가진 판다는 입장 뒤에도 유지(레벨/장착)", p3.Pets.Owns(1) && p3.Pets.LevelOf(1) == 2 && p3.Pets.Equipped == 1);
    }
}
