// 판다 펫 시험: 데이터 검증/로드, PlayerPets 경험치·레벨, 영웅 보정, 저장 상태 왕복, 존 연동(무료 지급, 구매/장착, 먹이 섭취, 줍기 거부).
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class PetTests
{
    private static ulong TargetOf(ZonePlayer p) => (ulong)typeof(ZonePlayer).GetProperty("PetTargetId", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(p)!;

    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public List<byte> Results(ulong sid)
        {
            List<byte> r = new List<byte>();
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PetPacketType.Result && ZcPetResNotify.TryRead(s.Data, out ZcPetResNotify n)) r.Add(n.Result);
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Pet.xlsx")) || File.Exists(Path.Combine(p, "PetTier.json"))) return p;
        }
        return null;
    }

    private static PetData Small()
    {
        PetData d = new PetData();
        d.AddTier(new PetTierTemplate { Tier = 1, Name = "a", UnlockLevel = 2, Attack = 10, AttackIntervalMs = 1000, HpBonusPermille = 100, DefenseBonusPermille = 100 });
        d.AddLevel(new PetData.LevelRow { Level = 1, ExpToNext = 10, StatPercent = 100, BonusPermille = 500 });
        d.AddLevel(new PetData.LevelRow { Level = 2, ExpToNext = 20, StatPercent = 150, BonusPermille = 800 });
        d.AddLevel(new PetData.LevelRow { Level = 3, ExpToNext = 0, StatPercent = 200, BonusPermille = 1000 });
        d.AddFood(5001, 4);
        return d;
    }

    public static void Run()
    {
        Model();
        Wire();
        Zone();
    }

    private static void Model()
    {
        PetData d = Small();
        Program.Check("판다: 작은 표 구성", d.Enabled && d.MaxLevel == 3 && d.IsFood(5001) && !d.IsFood(1) && d.FoodExp(5001) == 4);

        PlayerPets p = new PlayerPets();
        Program.Check("판다: 소유/장착", p.Add(1) && !p.Add(1) && p.Equip(1) && p.Equipped == 1 && p.Equip(2) == false && p.Equip(0) && p.Equipped == 0);
        p.Equip(1);
        Program.Check("판다: 먹이 경험치로 레벨업(10 필요, 4+4+4)", p.AddExp(d, 4, out bool l1) && !l1 && p.AddExp(d, 4, out l1) && !l1 && p.AddExp(d, 4, out l1) && l1 && p.LevelOf(1) == 2 && p.ExpOf(1) == 2);
        p.AddExp(d, 1000, out bool top);
        Program.Check("판다: 최대 레벨에서 멈추고 더 먹지 않는다", top && p.LevelOf(1) == 3 && p.ExpOf(1) == 0 && !p.CanEat(d) && !p.AddExp(d, 5, out _));

        PlayerPets r = new PlayerPets();
        Program.Check("판다: 복원은 범위를 보정", r.Restore(d, 1, 99, 12345) && r.LevelOf(1) == 3 && r.ExpOf(1) == 0 && !r.Restore(d, 9, 1, 0) && !r.Restore(d, 1, 1, 0));

        CombatStats s = new CombatStats { MaxHp = 1000, Defense = 100, Attack = 50, AttackIntervalMs = 1000 };
        CombatStats b = d.ApplyHeroBonus(s, 1, 3);
        Program.Check("판다 보정: 최대 레벨은 티어‰ 전부(체력 +10%)", b.MaxHp == 1100 && b.Defense == 110 && b.Attack == 50);
        Program.Check("판다 보정: 레벨 1은 BonusPermille 만큼만(체력 +5%)", d.ApplyHeroBonus(s, 1, 1).MaxHp == 1050);
        Program.Check("판다 보정: 모르는 단계는 변화 없음", d.ApplyHeroBonus(s, 4, 1).MaxHp == 1000);
        Program.Check("판다 공격력: 레벨 배율", d.AttackOf(1, 1) == 10 && d.AttackOf(1, 3) == 20);

        CurrencyData cur = new CurrencyData();
        Program.Check("판다 검증: 작은 표는 유효", d.Validate(cur, out _));
        PetData bad = new PetData();
        bad.AddTier(new PetTierTemplate { Tier = 1, Name = "a", UnlockLevel = 1, Attack = 1, AttackIntervalMs = 1000 });
        Program.Check("판다 검증: 레벨 표가 없으면 거부", !bad.Validate(cur, out _));

        string? data = FindData();
        if (data == null) { Program.Check("판다 로더: GameData 를 찾았다", false); return; }
        MonsterData? m = GameDataLoader.LoadMonsters(data);
        CurrencyData? c = m == null ? null : GameDataLoader.LoadCurrencies(data, m);
        PetData? shipped = c == null ? null : GameDataLoader.LoadPets(data, c);
        Program.Check("판다 로더: 배포용 JSON 로드/유효(5단계, 70레벨, 먹이 2종)", shipped != null && shipped.Enabled && shipped.MaxLevel == 70 && shipped.FindTier(5) != null && shipped.IsFood(5001) && shipped.FoodExp(5002) == 5);
        Program.Check("판다 로더: 파일이 없는 폴더는 비활성", c != null && GameDataLoader.LoadPets(Path.GetTempPath() + "no_such_pet_dir", c) is { Enabled: false });
    }

    private static byte[] Write(ZcPetAttackNotify n) { byte[] b = new byte[ZcPetAttackNotify.Size]; n.Write(b); return b; }

    private static void Wire()
    {
        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12, EquippedPet = 2 };
        st.Pets.Add(new PetRecord { Tier = 1, Level = 3, Exp = 40 });
        st.Pets.Add(new PetRecord { Tier = 2, Level = 1, Exp = 0 });
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        Program.Check("판다 저장: 크기(우편 블록 앞까지 760)", ZoneStateSave.PacketSize == 760 + PlayerState.NoSlotReserve * 8 + PlayerState.MailBlockSize + (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize));
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        PlayerState back = got.State;
        Program.Check("판다 저장: 와이어 왕복", ok && back.EquippedPet == 2 && back.Pets.Count == 2 && back.Pets[0].Tier == 1 && back.Pets[0].Level == 3 && back.Pets[0].Exp == 40);
        int petCountPos = buf.Length - (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize) - PlayerState.MailBlockSize - (4 + PlayerState.MaxPackages * 8) - (4 + PlayerState.MaxShopLimits * 12) - 4 - PlayerState.MaxPets * 8 + 1;       // 펫 블록은 구매 기록/패키지 블록 앞이다
        buf[petCountPos] = 9;     // count > MaxPets
        Program.Check("판다 저장: 깨진 개수는 거부", !ZoneStateSave.TryRead(buf, out _));
        ZcPetFeedNotify f = new ZcPetFeedNotify { FoodEntityId = 5, ItemId = 5001, Tier = 1, Level = 2, Gained = 4, Exp = 2, ExpToNext = 20, X = 1, Y = 2, ArriveMs = 300 };
        byte[] fb = new byte[ZcPetFeedNotify.Size];
        f.Write(fb);
        Program.Check("판다 먹이 패킷: 왕복", ZcPetFeedNotify.TryRead(fb, out ZcPetFeedNotify g) && g.FoodEntityId == 5 && g.Gained == 4 && g.ArriveMs == 300 && BinaryPrimitives.ReadUInt16LittleEndian(fb) == fb.Length);
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("판다 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        DropData? drops = monsters == null ? null : GameDataLoader.LoadDrops(data, monsters);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null)
        {
            Program.Check("판다 존: 데이터 로드", false);
            return;
        }

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, drops, levels, currencies, null, null, pets);
        MethodInfo tick = typeof(Zone).GetMethod("RunTick", BindingFlags.NonPublic | BindingFlags.Instance)!;

        // 무료 지급: 레벨 10 미만은 없고, 10 이 되면 1단계를 받아 장착한다.
        const ulong S1 = 9201, C1 = 990401;
        zone.HandleRestore(new PlayerState { CharId = C1, HeroId = 1, Level = 10 });
        zone.HandleEnter(S1, C1, 1);
        ZonePlayer p1 = (ZonePlayer)zone.FindEntityBase(C1)!;
        Program.Check("판다 존: 레벨 10 복원 입장은 1단계 무료 지급+장착", p1.Pets.Owns(1) && p1.Pets.Equipped == 1 && link.Count(S1, PetPacketType.Notify) == 1);

        // 장착한 판다 보정이 능력치에 반영된다(판다 없이 계산한 값보다 크다).
        HeroTemplate hero = heroes.Resolve(p1.HeroId)!;
        CombatStats plain = levels.Scale(hero.Stats, 10);
        Program.Check("판다 존: 레벨 1 판다 보정은 정수 내림으로 작아도 음수/초과는 없다", p1.CombatStats.MaxHp >= plain.MaxHp && p1.CombatStats.Attack == plain.Attack);

        const ulong S3 = 9203, C3 = 990403;
        PlayerState maxed = new PlayerState { CharId = C3, HeroId = 1, Level = 10, EquippedPet = 1 };
        maxed.Pets.Add(new PetRecord { Tier = 1, Level = (byte)pets.MaxLevel, Exp = 0 });
        zone.HandleRestore(maxed);
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        Program.Check("판다 존: 최대 레벨 판다는 최대 체력/방어를 올리고 공격력은 그대로", p3.CombatStats.MaxHp > plain.MaxHp && p3.CombatStats.Defense >= plain.Defense && p3.CombatStats.Attack == plain.Attack);

        // 공격: 영웅이 몬스터를 때리면 장착한 판다가 그 몬스터를 따로 공격한다(영웅이 출처).
        object monsterSys = typeof(BattleZone).GetField("_monsters", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(zone)!;
        MethodInfo summon = monsterSys.GetType().GetMethod("SpawnSummon")!;
        Monster? foe = (Monster?)summon.Invoke(monsterSys, new object[] { 1u, p3.Pos, 0.0f, 0UL, 0UL });
        Program.Check("판다 공격: 시험용 몬스터 생성", foe != null);
        if (foe != null)
        {
            int hp0 = foe.Hp;
            zone.DealDamage(foe, p3, 1);                  // 영웅이 한 대 때려 싸움이 시작된다
            int afterHero = foe.Hp;
            tick.Invoke(zone, null);
            int attacks = link.Count(S3, PetPacketType.AttackNotify);
            Program.Check("판다 공격: 첫 틱에 통지를 보내지만 피해는 아직 적용하지 않는다(연출이 닿은 뒤)", attacks == 1 && foe.Hp == afterHero && afterHero == hp0 - 1);
            for (int i = 0; i < 25; ++i) tick.Invoke(zone, null);
            Program.Check("판다 공격: 지연이 지나면 피해가 적용된다(영웅 출처)", link.Count(S3, PetPacketType.AttackNotify) == 1 && foe.Hp < afterHero);
            Program.Check("판다 공격: 통지는 주인에게만 보낸다", link.Count(S1, PetPacketType.AttackNotify) == 0);
            for (int i = 0; i < 6; ++i) tick.Invoke(zone, null);      // 간격(3000ms) 안이라 더 공격하지 않는다
            Program.Check("판다 공격: 공격 간격 안에서는 쉰다", link.Count(S3, PetPacketType.AttackNotify) == 1);
            for (int i = 0; i < 50; ++i) tick.Invoke(zone, null);      // 3초 넘김
            Program.Check("판다 공격: 간격이 지나면 다시 공격", link.Count(S3, PetPacketType.AttackNotify) >= 2 || !foe.IsAlive);
            // 판다를 해제하면 공격하지 않는다.
            Monster? target = foe.IsAlive ? foe : (Monster?)summon.Invoke(monsterSys, new object[] { 1u, p3.Pos, 0.0f, 0UL, 0UL });       // 공격을 받다가 죽었을 수 있다
            p3.Pets.Equip(0);
            int n = link.Count(S3, PetPacketType.AttackNotify);
            zone.DealDamage(target!, p3, 1);
            for (int i = 0; i < 80; ++i) tick.Invoke(zone, null);
            Program.Check("판다 공격: 장착 해제하면 공격하지 않는다", link.Count(S3, PetPacketType.AttackNotify) == n);
        }
        // 타깃 고정: 영웅이 때린 몬스터를 노리다가 다른 몬스터에게 맞아도 노리는 대상이 바뀌지 않는다.
        Monster? foeA = (Monster?)summon.Invoke(monsterSys, new object[] { 1u, p3.Pos, 0.0f, 0UL, 0UL });
        Monster? foeB = (Monster?)summon.Invoke(monsterSys, new object[] { 1u, p3.Pos, 0.0f, 0UL, 0UL });
        if (foeA != null && foeB != null)
        {
            p3.Pets.Equip(1);
            zone.DealDamage(foeA, p3, 1);
            ulong first = TargetOf(p3);
            zone.DealDamage(p3, foeB, 1);
            Program.Check("판다 타깃: 영웅이 때린 대상을 노린다", first == foeA.Id);
            Program.Check("판다 타깃: 다른 몬스터에게 맞아도 노리는 대상을 바꾸지 않는다", TargetOf(p3) == foeA.Id);
            zone.DealDamage(foeB, p3, 1);
            Program.Check("판다 타깃: 영웅이 새 대상을 때리면 바뀐다", TargetOf(p3) == foeB.Id);
        }
        Program.Check("판다 상수: 단계 수가 저장 상태/패킷과 같다", PetRules.MaxTier == PlayerState.MaxPets && ZcPetNotify.MaxEntries == PlayerState.MaxPets);
        Program.Check("판다 결과 코드: 값 고정(뷰어와 같은 표)", (int)PetOpResult.Ok == 0 && (int)PetOpResult.Unknown == 1 && (int)PetOpResult.NotOwned == 2 && (int)PetOpResult.AlreadyOwned == 3 && (int)PetOpResult.LevelTooLow == 4 && (int)PetOpResult.NotEnough == 5 && (int)PetOpResult.NotForSale == 6 && (int)PetOpResult.PaidOnly == 7 && (int)PetOpResult.Dead == 8);
        Program.Check("판다 공격 패킷: 왕복", ZcPetAttackNotify.TryRead(Write(new ZcPetAttackNotify { OwnerId = 1, TargetId = 2, Tier = 3, Damage = 44 }), out ZcPetAttackNotify an) && an.OwnerId == 1 && an.TargetId == 2 && an.Tier == 3 && an.Damage == 44);

        // 먹이: 소유 시간에는 처치자의 판다가 먹고 경험치를 얻는다.
        ulong beforeExp = p1.Pets.ExpOf(1);
        GroundItem? food = zone.Drops.SpawnItem(5001, 1, p1.Pos, p1.Id);
        for (int i = 0; i < 6; ++i) tick.Invoke(zone, null);
        Program.Check("판다 존: 장착 판다가 대나무를 먹는다(경험치+1, 지면에서 사라짐, 통지)",
            food != null && p1.Pets.ExpOf(1) == beforeExp + 1 && zone.Drops.GroundCount == 0 && link.Count(S1, PetPacketType.FeedNotify) == 1);

        // 수량 n 은 n 개 몫.
        zone.Drops.SpawnItem(5002, 3, p1.Pos, p1.Id);
        ulong e0 = p1.Pets.ExpOf(1); uint lv0 = p1.Pets.LevelOf(1);
        for (int i = 0; i < 6; ++i) tick.Invoke(zone, null);
        Program.Check("판다 존: 황금 대나무 3개는 15", p1.Pets.LevelOf(1) > lv0 || p1.Pets.ExpOf(1) == e0 + 15);

        // 줍기: 먹이는 영웅이 주울 수 없다.
        GroundItem? food2 = zone.Drops.SpawnItem(5001, 1, new Vec2 { X = p1.Pos.X + 40, Y = p1.Pos.Y + 40 }, 0);
        int invBefore = p1.Inventory.SlotCount;
        byte[] pick = new byte[ZcPickupReq.Size];
        new ZcPickupReq { EntityId = food2!.Id }.Write(pick);
        zone.HandleClientPacket(S1, pick);
        Program.Check("판다 존: 영웅은 대나무를 줍지 못한다", p1.Inventory.SlotCount == invBefore && zone.Drops.GroundCount >= 1);

        // 구매/장착 결과.
        byte[] buy2 = new byte[ZcPetBuyReq.Size]; new ZcPetBuyReq { Tier = 2 }.Write(buy2);
        byte[] buy4 = new byte[ZcPetBuyReq.Size]; new ZcPetBuyReq { Tier = 4 }.Write(buy4);
        byte[] eq5 = new byte[ZcPetEquipReq.Size]; new ZcPetEquipReq { Tier = 5 }.Write(eq5);
        byte[] eq1 = new byte[ZcPetEquipReq.Size]; new ZcPetEquipReq { Tier = 1 }.Write(eq1);
        zone.HandleClientPacket(S1, buy2);
        zone.HandleClientPacket(S1, buy4);
        zone.HandleClientPacket(S1, eq5);
        zone.HandleClientPacket(S1, eq1);
        List<byte> res = link.Results(S1);
        Program.Check("판다 존: 레벨 부족/유료 전용/미보유 거부, 이미 장착은 Ok", res.Count == 4 && res[0] == (byte)PetOpResult.LevelTooLow && res[1] == (byte)PetOpResult.LevelTooLow && res[2] == (byte)PetOpResult.NotOwned && p1.Pets.Equipped == 1);

        const ulong S2 = 9202, C2 = 990402;
        PlayerState rich = new PlayerState { CharId = C2, HeroId = 1, Level = 25 };
        rich.Wallet.Add(new KeyValuePair<uint, uint>(3, 1000));       // 레드 다이아
        zone.HandleRestore(rich);
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        zone.HandleClientPacket(S2, buy2);
        List<byte> r2 = link.Results(S2);
        Program.Check("판다 존: 재화로 2단계를 사면 소유, 재화 차감", r2.Count == 1 && r2[0] == (byte)PetOpResult.Ok && p2.Pets.Owns(2) && p2.Wallet[3] == 800);
        zone.HandleClientPacket(S2, buy2);
        Program.Check("판다 존: 이미 보유는 AlreadyOwned", link.Results(S2)[1] == (byte)PetOpResult.AlreadyOwned);

        byte[] eq2 = new byte[ZcPetEquipReq.Size]; new ZcPetEquipReq { Tier = 2 }.Write(eq2);
        int hpBefore = p2.CombatStats.MaxHp;
        zone.HandleClientPacket(S2, eq2);
        Program.Check("판다 존: 장착 교체", p2.Pets.Equipped == 2 && link.Results(S2)[2] == (byte)PetOpResult.Ok);

        // 저장: 스냅샷에 판다가 담긴다.
        PlayerState snap = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p2 })!;
        Program.Check("판다 존: 스냅샷에 보유/장착이 담긴다", snap.EquippedPet == 2 && snap.Pets.Count == 2 && snap.Pets.Exists(x => x.Tier == 2));
    }
}
