// 장비 시험: Equip.json 형식/검증, 부위 5칸 x 단계 6 보너스, 영웅 능력치 단계(레벨 배율 -> 판다 -> 장비 -> 계급), 관리 명령(Equip) 장착/해제/오류,
// 전투력과 전투력 시험이 장비를 따른다. 장비 저장(상태 패킷 왕복, 복원 보정, 스냅숏)은 Persist 에서 다룬다. 장비를 얻는 다른 경로는 아직 없다.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class EquipTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public readonly List<byte[]> Gateway = new List<byte[]>();
        public void SendToGateway(ReadOnlySpan<byte> packet) => Gateway.Add(packet.ToArray());
        public bool LastSave(ulong charId, out PlayerState st)
        {
            st = null!;
            for (int i = Gateway.Count - 1; i >= 0; --i)
                if (ZoneStateSave.TryRead(Gateway[i], out ZoneStateSave g) && g.State.CharId == charId) { st = g.State; return true; }
            return false;
        }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcAdminRes LastAdmin(ulong sid)
        {
            ZcAdminRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == AdminPacketType.Res)
                    ZcAdminRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcCombatSimRes LastSim(ulong sid)
        {
            ZcCombatSimRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == CombatSimPacketType.Res)
                    ZcCombatSimRes.TryRead(s.Data, out r);
            return r;
        }
        public uint LastPower(ulong sid)
        {
            uint v = 0;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == CombatPowerPacketType.Notify && ZcCombatPowerNotify.TryRead(s.Data, out ZcCombatPowerNotify n)) v = n.CombatPower;
            return v;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "PetTier.json")) && File.Exists(Path.Combine(p, "Equip.json"))) return p;
        }
        return null;
    }

    private static EquipRow Row(uint slot, uint tier, uint atk = 0, uint def = 0, uint hp = 0, uint mp = 0, string name = "장비")
        => new EquipRow { Slot = slot, Tier = tier, Name = name, AttackPermille = atk, DefensePermille = def, HpPermille = hp, MpPermille = mp };

    public static void Run()
    {
        Data();
        Table();
        Zone();
        Persist();
    }

    private static void Data()
    {
        string? dir = FindData();
        if (dir == null) { Program.Check("장비: GameData", false); return; }
        EquipData? d = GameDataLoader.LoadEquips(dir);
        Program.Check("장비표: Equip.json 을 읽는다(부위 5 x 단계 6 = 30칸)", d != null && d.Enabled && d.Count == EquipData.Slots * EquipData.MaxTier);
        if (d == null) return;

        bool all = true, mono = true;
        for (uint s = 0; s < EquipData.Slots; ++s)
            for (uint t = 1; t <= EquipData.MaxTier; ++t)
            {
                EquipRow? r = d.Find(s, t);
                all &= r != null && r.Name.Length != 0;
                if (r != null && t > 1) { EquipRow? p = d.Find(s, t - 1); mono &= p != null && r.AttackPermille >= p.AttackPermille && r.DefensePermille >= p.DefensePermille && r.HpPermille >= p.HpPermille && r.MpPermille >= p.MpPermille; }
            }
        Program.Check("장비표: 모든 칸에 이름이 있고 단계가 오르면 보너스가 줄지 않는다", all && mono);
        Program.Check("장비표: 이름은 단계 이름 + 부위(일반 무기 ... 신화 장갑)", d.Find(0, 1)!.Name == "일반 무기" && d.Find(2, 2)!.Name == "고급 투구" && d.Find(1, 3)!.Name == "희귀 갑옷" && d.Find(3, 4)!.Name == "영웅 신발" && d.Find(4, 5)!.Name == "전설 장갑" && d.Find(0, 6)!.Name == "신화 무기");
        Program.Check("장비표: 부위별 주 능력치 - 무기 공격, 갑옷 체력/방어, 투구 방어/체력, 신발 방어/MP, 장갑 공격/체력",
            d.Find(0, 5)!.AttackPermille > 0 && d.Find(0, 5)!.DefensePermille == 0 && d.Find(1, 5)!.HpPermille > d.Find(1, 5)!.DefensePermille && d.Find(1, 5)!.AttackPermille == 0
            && d.Find(2, 5)!.DefensePermille > d.Find(2, 5)!.HpPermille && d.Find(3, 5)!.MpPermille > 0 && d.Find(4, 5)!.AttackPermille > 0 && d.Find(4, 5)!.HpPermille > 0);
        bool same = true;
        foreach (EquipRow r in EquipDefaults.Rows())
        {
            EquipRow? f = d.Find(r.Slot, r.Tier);
            same &= f != null && f.Name == r.Name && f.AttackPermille == r.AttackPermille && f.DefensePermille == r.DefensePermille && f.HpPermille == r.HpPermille && f.MpPermille == r.MpPermille;
        }
        Program.Check("장비표: 내장 기본표가 Equip.json 과 같다(30칸)", same && EquipDefaults.Rows().Length == 30);
        string empty = Path.Combine(Path.GetTempPath(), "equip_missing_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            EquipData? none = GameDataLoader.LoadEquips(empty);
            Program.Check("장비표: Equip.json 이 없어도 내장 기본표로 켜진다(지급/장착이 NoData 로 막히지 않는다)", none != null && none.Enabled && none.Count == 30 && none.Find(0, 1)!.Name == "일반 무기");
        }
        finally { Directory.Delete(empty, true); }
        Program.Check("장비표: 신화(6)는 전설(5)보다 높고 상승폭은 소폭(무기 공격 25% 이내)", d.Find(0, 6)!.AttackPermille > d.Find(0, 5)!.AttackPermille && d.Find(0, 6)!.AttackPermille * 100 <= d.Find(0, 5)!.AttackPermille * 125);
    }

    private static void Table()
    {
        EquipData d = new EquipData();
        Program.Check("장비표: 비어 있으면 꺼져 있고 보너스는 그대로", !d.Enabled && d.ApplyHeroBonus(new CombatStats { MaxHp = 100, Attack = 10, Defense = 5, MaxMp = 50 }, new byte[] { 1, 1, 1, 1, 1 }).Attack == 10);
        Program.Check("장비표: 범위를 벗어난 부위/단계, 빈 이름, 큰 보너스는 거절", !d.Add(Row(5, 1)) && !d.Add(Row(0, 0)) && !d.Add(Row(0, 7)) && !d.Add(Row(0, 1, name: "")) && !d.Add(Row(0, 1, atk: 10001)) && !d.Enabled);
        Program.Check("장비표: 칸을 더하고 같은 칸은 거절", d.Add(Row(0, 2, atk: 100)) && !d.Add(Row(0, 2, atk: 100)) && d.Count == 1);
        Program.Check("장비표: 단계가 오르는데 보너스가 줄거나 내리는데 늘면 거절(어느 순서로 넣어도)", !d.Add(Row(0, 3, atk: 90)) && !d.Add(Row(0, 1, atk: 110)) && d.Add(Row(0, 3, atk: 100)) && d.Add(Row(0, 1, atk: 100)));
        Program.Check("장비표: 장착 가능 판정(해제는 항상, 표에 없는 칸은 불가)", d.CanWear(0, 0) && d.CanWear(4, 0) && d.CanWear(0, 2) && !d.CanWear(0, 4) && !d.CanWear(1, 2) && !d.CanWear(5, 0));

        EquipData e = new EquipData();
        e.Add(Row(0, 1, atk: 100)); e.Add(Row(1, 1, def: 50, hp: 200)); e.Add(Row(3, 1, def: 30, mp: 100));
        CombatStats b = new CombatStats { MaxHp = 1000, Attack = 100, Defense = 100, MaxMp = 200 };
        CombatStats s = e.ApplyHeroBonus(b, new byte[] { 1, 1, 0, 1, 0 });
        Program.Check("장비 보너스: 부위별 천분율을 모아 한 번에 더한다(공격 +10%, 방어 +8%, 체력 +20%, MP +10%)", s.Attack == 110 && s.Defense == 108 && s.MaxHp == 1200 && s.MaxMp == 220);
        s = e.ApplyHeroBonus(b, new byte[] { 0, 0, 0, 0, 0 });
        Program.Check("장비 보너스: 아무것도 입지 않으면 그대로", s.Attack == 100 && s.Defense == 100 && s.MaxHp == 1000 && s.MaxMp == 200);
        s = e.ApplyHeroBonus(b, new byte[] { 1, 0, 0, 0, 0, 1, 1 });
        Program.Check("장비 보너스: 표에 없는 칸과 부위 수를 넘는 값은 무시한다", s.Attack == 110 && s.Defense == 100 && s.MaxHp == 1000);
        Program.Check("장비 보너스: 공격 간격/사거리 등은 바꾸지 않는다", s.AttackIntervalMs == b.AttackIntervalMs && s.AttackRange == b.AttackRange);
    }

    private static bool AllOwned(ZonePlayer p, int tier) { for (int i = 0; i < p.EquipOwned.Length; ++i) if ((p.EquipOwned[i] & (1 << tier)) == 0) return false; return true; }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("장비 구역: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        EquipData? equips = GameDataLoader.LoadEquips(data);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null || equips == null) { Program.Check("장비 구역: 데이터 로드", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.Equips = equips;
        const ulong S = 9601, C = 990801;
        zone.HandleCharName(C, "장비병");
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 20 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        ZcAdminRes Op(AdminOp op, uint slot, long tier)
        {
            byte[] buf = new byte[ZcAdminReq.Size];
            new ZcAdminReq { Op = (byte)op, Set = true, Arg = slot, Value = tier }.Write(buf);
            zone.HandleClientPacket(S, buf);
            return link.LastAdmin(S);
        }

        // 지급하고 입는다(입는 쪽의 결과를 돌려준다). 지급이 거절되는 값(범위 밖)은 그대로 입어 보게 한다
        ZcAdminRes Do(uint slot, long tier)
        {
            if (tier >= 1) Op(AdminOp.EquipGive, slot, tier);
            return Op(AdminOp.Equip, slot, tier);
        }

        Program.Check("장비 관리 코드: 값 고정(장착 11, 지급 12)", (int)AdminOp.Equip == 11 && (int)AdminOp.EquipGive == 12);
        Program.Check("장비: 꺼져 있으면 Disabled, 아무것도 입지 않는다", Do(0, 3).Result == (byte)AdminResult.Disabled && p.Equip[0] == 0);
        zone.AdminEnabled = true;

        CombatStats b0 = p.CombatStats;
        uint power0 = p.CombatPower;
        Program.Check("장비: 처음에는 모든 부위가 비어 있다", p.Equip[0] == 0 && p.Equip[1] == 0 && p.Equip[2] == 0 && p.Equip[3] == 0 && p.Equip[4] == 0);

        ZcAdminRes r = Do(0, 3);
        EquipRow w3 = equips.Find(0, 3)!;
        Program.Check("장비: 무기 3단계 장착 - 성공, 값은 장착 단계", r.Result == (byte)AdminResult.Ok && r.Value == 3 && p.Equip[0] == 3);
        Program.Check("장비: 무기는 공격력만 올린다(표의 천분율만큼, 방어/체력은 그대로)", p.CombatStats.Attack == CombatStats.AddPermille(b0.Attack, w3.AttackPermille) && p.CombatStats.Defense == b0.Defense && p.CombatStats.MaxHp == b0.MaxHp);
        Program.Check("장비: 전투력이 오른다", p.CombatPower > power0 && link.LastPower(S) == p.CombatPower);

        CombatStats one = p.CombatStats;
        Do(1, 3);
        Do(2, 3);
        Program.Check("장비: 갑옷/투구를 더하면 체력과 방어가 오른다(공격은 그대로)", p.CombatStats.MaxHp > one.MaxHp && p.CombatStats.Defense > one.Defense && p.CombatStats.Attack == one.Attack);

        // 같은 입력으로 직접 계산한 값과 같다(레벨 배율 -> 장비)
        CombatStats scaled = levels.Scale(heroes.Resolve(1)!.Stats, 20);
        uint pt = p.Pets.Equipped;
        CombatStats withPet = pt != 0 ? pets.ApplyHeroBonus(scaled, pt, p.Pets.LevelOf(pt)) : scaled;
        CombatStats expect = equips.ApplyHeroBonus(withPet, p.Equip);
        Program.Check("장비: 영웅 능력치 = 레벨 배율 -> 판다 -> 장비 보너스 순서(계급 표는 꺼져 있음)", p.Rank == 0 && p.CombatStats.MaxHp == expect.MaxHp && p.CombatStats.Attack == expect.Attack && p.CombatStats.Defense == expect.Defense && p.CombatStats.MaxMp == expect.MaxMp);

        Program.Check("장비: 같은 단계를 다시 장착하면 NoEffect", Do(0, 3).Result == (byte)AdminResult.NoEffect);
        Do(0, 6);
        Program.Check("장비: 단계를 올려 바꾼다(6단계 무기가 3단계보다 공격력이 높다)", p.Equip[0] == 6 && p.CombatStats.Attack > one.Attack);
        Do(0, 0);
        Program.Check("장비: 해제하면 그 부위의 보너스가 사라진다", p.Equip[0] == 0 && p.CombatStats.Attack == b0.Attack);

        Program.Check("장비: 부위가 범위 밖이면 BadArg", Do(5, 1).Result == (byte)AdminResult.BadArg && Do(250, 1).Result == (byte)AdminResult.BadArg);
        Program.Check("장비: 단계가 범위 밖이면 BadArg(장착은 그대로)", Do(1, 7).Result == (byte)AdminResult.BadArg && Do(1, -1).Result == (byte)AdminResult.BadArg && p.Equip[1] == 3);

        // 지급과 장착: 갖고 있는 장비만 입는다
        Do(1, 0); Do(2, 0);
        link.Sent.Clear();
        Op(AdminOp.EquipGive, 2, 5);
        ZcEquipNotify last = default; bool got = false;
        foreach ((ulong Sid, ushort Type, byte[] Data) m in link.Sent) if (m.Type == EquipPacketType.Notify && ZcEquipNotify.TryRead(m.Data, out last)) got = true;
        Program.Check("장비 현황: 지급하면 현황 패킷(2077)이 나간다(갖고 있는 단계 비트 포함, 입은 것은 그대로)", got && EquipPacketType.Notify == 2077 && (last.O2 & (1 << 5)) != 0 && last.E2 == 0);
        link.Sent.Clear();
        Op(AdminOp.Equip, 2, 5);
        got = false;
        foreach ((ulong Sid, ushort Type, byte[] Data) m in link.Sent) if (m.Type == EquipPacketType.Notify && ZcEquipNotify.TryRead(m.Data, out last)) got = true;
        Program.Check("장비 현황: 장착하면 입은 단계가 현황 패킷에 실린다", got && last.E2 == 5 && (last.O2 & (1 << 5)) != 0);
        Do(2, 0);
        Program.Check("장비 지급: 갖고 있지 않은 단계는 입지 못한다(Unknown, 장착은 그대로)", Op(AdminOp.Equip, 3, 2).Result == (byte)AdminResult.Unknown && p.Equip[3] == 0);
        ZcAdminRes g = Op(AdminOp.EquipGive, 3, 2);
        Program.Check("장비 지급: 신발 2단계 지급 - 성공, 값은 단계, 입지는 않는다", g.Result == (byte)AdminResult.Ok && g.Value == 2 && p.Equip[3] == 0 && (p.EquipOwned[3] & (1 << 2)) != 0);
        Program.Check("장비 지급: 이미 갖고 있으면 NoEffect", Op(AdminOp.EquipGive, 3, 2).Result == (byte)AdminResult.NoEffect);
        Program.Check("장비 지급: 지급한 단계는 입을 수 있다(2단계), 다른 단계(3)는 아직 못 입는다", Op(AdminOp.Equip, 3, 2).Result == (byte)AdminResult.Ok && p.Equip[3] == 2 && Op(AdminOp.Equip, 3, 3).Result == (byte)AdminResult.Unknown);
        Program.Check("장비 지급: 부위/단계가 범위 밖이면 BadArg", Op(AdminOp.EquipGive, 5, 1).Result == (byte)AdminResult.BadArg && Op(AdminOp.EquipGive, 0, 0).Result == (byte)AdminResult.BadArg && Op(AdminOp.EquipGive, 0, 7).Result == (byte)AdminResult.BadArg);
        Do(3, 0);
        ZcAdminRes set = Op(AdminOp.EquipGive, BattleZone.AllSlots, 4);
        Program.Check("장비 지급: 한 벌(255)은 모든 부위의 그 단계를 준다(값 = 새로 받은 수)", set.Result == (byte)AdminResult.Ok && set.Value >= 1 && AllOwned(p, 4) && p.Equip[0] == 0);
        Program.Check("장비 지급: 한 벌을 다시 주면 NoEffect", Op(AdminOp.EquipGive, BattleZone.AllSlots, 4).Result == (byte)AdminResult.NoEffect);
        Op(AdminOp.Equip, 0, 4); Op(AdminOp.Equip, 1, 4);
        Program.Check("장비 해제: 전체 해제(255)는 입은 부위를 모두 벗긴다(값 = 벗은 수)", Op(AdminOp.Equip, BattleZone.AllSlots, 0).Result == (byte)AdminResult.Ok && p.Equip[0] == 0 && p.Equip[1] == 0 && p.CombatStats.Attack == b0.Attack && Op(AdminOp.Equip, BattleZone.AllSlots, 0).Result == (byte)AdminResult.NoEffect);
        Program.Check("장비 해제: 전체 해제에 단계를 주면 BadArg", Op(AdminOp.Equip, BattleZone.AllSlots, 2).Result == (byte)AdminResult.BadArg);
        Program.Check("장비 지급: 갖고 있는 것은 벗어도 그대로다(다시 입을 수 있다)", Op(AdminOp.Equip, 0, 4).Result == (byte)AdminResult.Ok && p.Equip[0] == 4);
        Do(0, 0);

        // 전투력 시험은 입고 있는 장비를 따른다(레벨/판다/계급 입력만 바꿔 본다)
        byte[] qb = new byte[ZcCombatSimReq.Size];
        new ZcCombatSimReq { Flags = ZcCombatSimReq.FlagUseCurrent }.Write(qb);
        zone.HandleClientPacket(S, qb);
        ZcCombatSimRes sim = link.LastSim(S);
        Program.Check("장비: 전투력 시험(현재 값) = 지금 전투력(장비 포함)", sim.Result == 0 && sim.Simulated.Total == p.CombatPower && sim.Final.Attack == p.CombatStats.Attack && sim.Final.MaxHp == p.CombatStats.MaxHp);
    }

    /// <summary>장비 저장: 상태 패킷 왕복과 검증, 복사/지문, 입장 때 복원(보정 포함), 스냅숏.</summary>
    private static void Persist()
    {
        PlayerState a = new PlayerState { CharId = 7, HeroId = 1, Level = 5 };
        a.Equip[0] = 3; a.Equip[3] = 6; a.EquipOwned[0] = (1 << 1) | (1 << 3); a.EquipOwned[3] = 1 << 6; a.EquipOwned[4] = 1 << 2;
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = a }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("장비 저장: 상태 패킷 왕복(입은 단계와 갖고 있는 단계)", ok && got.State.Equip[0] == 3 && got.State.Equip[3] == 6 && got.State.Equip[1] == 0 && got.State.EquipOwned[0] == ((1 << 1) | (1 << 3)) && got.State.EquipOwned[3] == 1 << 6 && got.State.EquipOwned[4] == 1 << 2);
        int eq = buf.Length - PlayerState.GrowthBlockSize - PlayerState.EnhanceBlockSize - PlayerState.AttendanceBlockSize - PlayerState.QuestBlockSize - 8 - 12;       // 장비 블록(12바이트)은 장신구 블록(8바이트) 바로 앞이고, 둘은 퀘스트 블록과 출석 블록 바로 앞이다
        byte[] bad = (byte[])buf.Clone(); bad[eq] = 7;
        byte[] bad2 = (byte[])bad.Clone(); bad2[eq] = 0; bad2[eq + 5] = 0x01;
        Program.Check("장비 저장: 단계 7이나 0 번 비트는 거절", !ZoneStateSave.TryRead(bad, out _) && !ZoneStateSave.TryRead(bad2, out _));
        PlayerState c = Game.Persistence.PlayerStateCopy.Clone(a);
        Program.Check("장비 저장: 복사가 배열을 따로 갖는다", c.Equip[3] == 6 && c.EquipOwned[0] == a.EquipOwned[0] && !ReferenceEquals(c.Equip, a.Equip));
        ulong[] h1 = Game.Persistence.PlayerStateFingerprint.Compute(a);
        c.Equip[3] = 0;
        ulong[] h2 = Game.Persistence.PlayerStateFingerprint.Compute(c);
        Program.Check("장비 저장: 장비가 바뀌면 장비 구역 지문이 바뀐다", h1[Game.Persistence.PlayerStateFingerprint.Equip] != h2[Game.Persistence.PlayerStateFingerprint.Equip]);

        string? data = FindData();
        if (data == null) { Program.Check("장비 저장: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        EquipData? equips = GameDataLoader.LoadEquips(data);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null || equips == null) { Program.Check("장비 저장: 데이터 로드", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.Equips = equips;
        zone.AdminEnabled = true;
        System.Reflection.MethodInfo snap = typeof(BattleZone).GetMethod("SnapshotOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        // 저장된 장비를 입장 때 복원한다. 갖고 있지 않은 단계를 입은 부위(1)와 범위 밖 단계(2)는 벗기고, 갖고 있는 단계의 잘못된 비트는 지운다
        const ulong S = 9611, C = 990811;
        PlayerState r = new PlayerState { CharId = C, HeroId = 1, Level = 20 };
        r.Equip[0] = 3; r.EquipOwned[0] = (1 << 3) | (1 << 5);
        r.Equip[1] = 2; r.EquipOwned[1] = 1 << 4;
        r.Equip[2] = 9; r.EquipOwned[2] = 0xFF;
        zone.HandleCharName(C, "저장병");
        zone.HandleRestore(r);
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        Program.Check("장비 복원: 입은 단계와 갖고 있는 단계가 돌아온다", p.Equip[0] == 3 && p.EquipOwned[0] == ((1 << 3) | (1 << 5)));
        Program.Check("장비 복원: 갖고 있지 않은 단계는 벗기되 갖고 있는 단계는 남긴다", p.Equip[1] == 0 && p.EquipOwned[1] == 1 << 4);
        Program.Check("장비 복원: 범위 밖 입은 단계는 벗기고 갖고 있는 단계 비트는 1~6 만 남긴다", p.Equip[2] == 0 && p.EquipOwned[2] == 0x7E);
        EquipRow w3 = equips.Find(0, 3)!;
        Program.Check("장비 복원: 복원한 장비가 능력치에 들어간다(공격력이 장비 없는 영웅보다 높다)", p.CombatStats.Attack > levels.Scale(heroes.Resolve(1)!.Stats, 20).Attack || w3.AttackPermille == 0);

        // 관리 명령으로 장비가 바뀌면 그 자리에서 저장 요청이 나가고(명령마다 한 번) 저장 상태에 입은/갖고 있는 단계가 담긴다
        link.Gateway.Clear();
        byte[] req = new byte[ZcAdminReq.Size];
        new ZcAdminReq { Op = (byte)AdminOp.EquipGive, Set = true, Arg = 4, Value = 2 }.Write(req); zone.HandleClientPacket(S, req);
        Program.Check("장비 저장: 지급하면 바로 저장 요청이 나가고 갖고 있는 단계가 담긴다", link.LastSave(C, out PlayerState st) && st.EquipOwned[4] == 1 << 2 && st.Equip[4] == 0 && st.Equip[0] == 3);
        link.Gateway.Clear();
        new ZcAdminReq { Op = (byte)AdminOp.Equip, Set = true, Arg = 4, Value = 2 }.Write(req); zone.HandleClientPacket(S, req);
        Program.Check("장비 저장: 장착하면 바로 저장되고 입은 단계가 담긴다", link.LastSave(C, out st) && st.Equip[4] == 2 && st.Equip[0] == 3 && st.EquipOwned[0] == ((1 << 3) | (1 << 5)));
        link.Gateway.Clear();
        new ZcAdminReq { Op = (byte)AdminOp.Equip, Set = true, Arg = BattleZone.AllSlots, Value = 0 }.Write(req); zone.HandleClientPacket(S, req);
        Program.Check("장비 저장: 전체 해제도 저장되고 갖고 있는 단계는 남는다", link.LastSave(C, out st) && st.Equip[0] == 0 && st.Equip[4] == 0 && st.EquipOwned[0] == ((1 << 3) | (1 << 5)) && st.EquipOwned[4] == 1 << 2);
        link.Gateway.Clear();
        new ZcAdminReq { Op = (byte)AdminOp.EquipGive, Set = true, Arg = 4, Value = 2 }.Write(req); zone.HandleClientPacket(S, req);
        Program.Check("장비 저장: 이미 갖고 있는 장비를 다시 주면(NoEffect) 저장하지 않는다", !link.LastSave(C, out _));

        // 새 캐릭터(저장된 상태 없음)는 빈 장비로 시작한다
        const ulong S2 = 9612, C2 = 990812;
        zone.HandleCharName(C2, "새병");
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer q = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("장비 복원: 저장된 상태가 없으면 빈 장비", (q.Equip[0] | q.Equip[1] | q.Equip[2] | q.Equip[3] | q.Equip[4]) == 0 && q.EquipOwned[0] == 0);

        // 장비 표가 꺼진 서버는 저장된 값을 건드리지 않는다(Equip.json 이 잠깐 빠져도 접속만으로 장비가 지워지지 않는다)
        using BattleZone off = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        off.GuardEnabled = false;
        off.Equips = new EquipData();
        const ulong S3 = 9613, C3 = 990813;
        PlayerState r3 = new PlayerState { CharId = C3, HeroId = 1, Level = 20 };
        r3.Equip[0] = 3; r3.EquipOwned[0] = 1 << 3;
        off.HandleCharName(C3, "꺼짐병");
        off.HandleRestore(r3);
        off.HandleEnter(S3, C3, 1);
        ZonePlayer o = (ZonePlayer)off.FindEntityBase(C3)!;
        PlayerState os = (PlayerState)snap.Invoke(off, new object[] { o })!;
        Program.Check("장비 복원: 장비 표가 꺼져 있어도 저장된 장비를 그대로 들고 있다가 다시 저장한다", o.Equip[0] == 3 && os.Equip[0] == 3 && os.EquipOwned[0] == 1 << 3);

        // 게이트웨이 연결이 끊기면 플레이어를 내보내되 마지막 상태는 쥐고 있다가, 재등록 뒤에 보낸다(끊긴 동안 보낸 저장은 버려지므로)
        link.Gateway.Clear();
        zone.HandleGatewayReset();
        Program.Check("연결 단절: 내보낸 플레이어의 상태는 연결이 없는 동안 보내지 않는다", !link.LastSave(C, out _) && zone.FindEntityBase(C) == null);
        zone.FlushOrphanStates();
        Program.Check("연결 단절: 재등록 뒤 보류한 상태(장비 포함)를 한 번 보낸다", link.LastSave(C, out PlayerState lost) && lost.Interim && lost.ArrivalZone == 0 && lost.EquipOwned[4] == 1 << 2 && lost.Equip[0] == 0 && lost.EquipOwned[0] == ((1 << 3) | (1 << 5)) && link.LastSave(C2, out _));
        link.Gateway.Clear();
        zone.FlushOrphanStates();
        Program.Check("연결 단절: 보낸 뒤에는 다시 보내지 않는다", link.Gateway.Count == 0);

        // 보류 중 같은 캐릭터가 다시 들어와 있으면 더 새로운 상태가 있으므로 보내지 않는다
        zone.HandleCharName(C, "저장병");
        zone.HandleEnter(S, C, 1);
        zone.HandleGatewayReset();
        zone.HandleCharName(C, "저장병");
        zone.HandleEnter(S, C, 1);
        link.Gateway.Clear();
        zone.FlushOrphanStates();
        Program.Check("연결 단절: 이미 다시 들어온 캐릭터의 보류 상태는 버린다", !link.LastSave(C, out _));
    }
}
