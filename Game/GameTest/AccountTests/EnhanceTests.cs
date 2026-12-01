// 강화/승급 시험: 규칙(성공률 보정, 보장, 하한, 보호권), 데이터 검증, 패킷/저장 상태, 존 연동(비용, 오류 코드, 능력치 반영, 저장/복원, 승급).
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

internal static class EnhanceTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcEnhanceRes LastRes(ulong sid)
        {
            ZcEnhanceRes r = default;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == EnhancePacketType.Res) ZcEnhanceRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcUpgradeRes LastUp(ulong sid)
        {
            ZcUpgradeRes r = default;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == EnhancePacketType.UpgradeRes) ZcUpgradeRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcEnhanceNotify LastState(ulong sid)
        {
            ZcEnhanceNotify r = ZcEnhanceNotify.Create();
            foreach (var s in Sent) if (s.Sid == sid && s.Type == EnhancePacketType.StateNotify) ZcEnhanceNotify.TryRead(s.Data, out r);
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Enhance.json"))) return p;
        }
        return null;
    }

    private static EnhanceStep L(uint lv, uint rate, bool down = false, uint floor = 0, uint step = 0, uint guar = 0)
        => new EnhanceStep { Level = lv, RatePermille = rate, StoneItemId = 1301, Stones = 1, Gold = 100, FailDown = down, Floor = floor, ProtectItemId = down ? 1303u : 0u, PityStepPermille = step, PityGuarantee = guar, BonusPermille = lv * 10 };

    public static void Run()
    {
        Rules();
        Wire();
        State();
        Zone();
    }

    private static void Rules()
    {
        byte tb = TierBits.With(TierBits.With(0, 1), 4);
        Program.Check("단계 비트: With/Has/Highest(없으면 0, 범위 밖 단계는 무시)", tb == 0b10010 && TierBits.Has(tb, 4) && !TierBits.Has(tb, 2) && !TierBits.Has(tb, 9) && TierBits.Highest(tb, 6) == 4 && TierBits.Highest(tb, 3) == 1 && TierBits.Highest(0, 6) == 0 && TierBits.With(tb, 9) == tb);
        EnhanceStep a = L(1, 500, step: 100, guar: 4);
        Program.Check("강화 규칙: 연속 실패마다 성공률이 오르고 천장에서 100%", EnhanceData.EffectiveRate(a, 0) == 500 && EnhanceData.EffectiveRate(a, 2) == 700 && EnhanceData.EffectiveRate(a, 4) == 1000 && EnhanceData.EffectiveRate(a, 9) == 1000);
        EnhanceData.Resolve(a, 3, 0, 499, false, out uint nl, out uint ns, out bool ok, out bool fell, out bool pu);
        Program.Check("강화 규칙: 굴림이 성공률보다 작으면 성공(+1, 연속 실패 0)", ok && nl == 4 && ns == 0 && !fell && !pu);
        EnhanceData.Resolve(a, 3, 0, 500, false, out nl, out ns, out ok, out fell, out pu);
        Program.Check("강화 규칙: 실패하면 연속 실패 +1, 레벨은 그대로(하락 없는 단계)", !ok && nl == 3 && ns == 1 && !fell);
        EnhanceData.Resolve(a, 3, 4, 999, false, out nl, out ns, out ok, out fell, out pu);
        Program.Check("강화 규칙: 보장 횟수에서는 어떤 굴림이라도 성공", ok && nl == 4 && ns == 0);
        EnhanceStep d = L(7, 300, down: true, floor: 5);
        EnhanceData.Resolve(d, 6, 0, 999, false, out nl, out ns, out ok, out fell, out pu);
        Program.Check("강화 규칙: 하락 단계에서 실패하면 -1, 연속 실패 +1", !ok && fell && nl == 5 && ns == 1 && !pu);
        EnhanceData.Resolve(d, 6, 0, 999, true, out nl, out ns, out ok, out fell, out pu);
        Program.Check("강화 규칙: 보호권을 쓰면 하락하지 않고 보호권을 소모한다", !ok && !fell && nl == 6 && pu);
        EnhanceStep d2 = L(6, 300, down: true, floor: 5);
        EnhanceData.Resolve(d2, 5, 0, 999, true, out nl, out ns, out ok, out fell, out pu);
        Program.Check("강화 규칙: 하한(+5)에서는 떨어지지 않으므로 보호권도 쓰지 않는다", !ok && !fell && nl == 5 && !pu);
        EnhanceData.Resolve(d, 6, 0, 0, true, out nl, out ns, out ok, out fell, out pu);
        Program.Check("강화 규칙: 성공하면 보호권을 쓰지 않는다", ok && !pu && nl == 7);
        Program.Check("강화 규칙: 보너스 배율 Scale", EnhanceData.Scale(100, 0) == 100 && EnhanceData.Scale(100, 500) == 150 && EnhanceData.Scale(333, 100) == 366);

        // 검증
        CurrencyData cur = new CurrencyData();
        ConsumableData con = new ConsumableData();
        EnhanceData bad = new EnhanceData();
        Program.Check("강화 검증: 빈 표는 통과(기능 꺼짐)", !bad.Enabled && bad.Validate(cur, con, GameConsts.MaxItemStack, out _));
        bad.Add(L(1, 1000));
        Program.Check("강화 검증: 없는 재료 아이템은 실패", !bad.Validate(cur, con, GameConsts.MaxItemStack, out _));
    }

    private static void Wire()
    {
        Program.Check("강화 패킷: 타입 번호 고정", EnhancePacketType.StateReq == 2103 && EnhancePacketType.StateNotify == 2104 && EnhancePacketType.Req == 2105 && EnhancePacketType.Res == 2106 && EnhancePacketType.UpgradeReq == 2107 && EnhancePacketType.UpgradeRes == 2108);
        Program.Check("강화 코드: 값 고정", (int)EnhanceResult.NoProtect == 6 && (int)EnhanceResult.NotOwned == 7 && (int)UpgradeResult.NoGold == 6 && (int)UpgradeResult.NeedLower == 3);
        byte[] q = new byte[ZcEnhanceReq.Size];
        new ZcEnhanceReq { Slot = 3, Protect = 1 }.Write(q);
        Program.Check("강화 패킷: 요청 왕복", ZcEnhanceReq.TryRead(q, out ZcEnhanceReq rq) && rq.Slot == 3 && rq.Protect == 1 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(2)) == 2105);
        byte[] r = new byte[ZcEnhanceRes.Size];
        new ZcEnhanceRes { Result = 0, Success = 1, Slot = 5, Level = 9, Streak = 2, Fell = 0, ProtectUsed = 1, Rate = 650 }.Write(r);
        Program.Check("강화 패킷: 결과 왕복", ZcEnhanceRes.TryRead(r, out ZcEnhanceRes rs) && rs.Success == 1 && rs.Slot == 5 && rs.Level == 9 && rs.Streak == 2 && rs.ProtectUsed == 1 && rs.Rate == 650);
        ZcEnhanceNotify n = ZcEnhanceNotify.Create();
        n.Levels[2] = 7; n.Streaks[5] = 3;
        byte[] nb = new byte[ZcEnhanceNotify.Size];
        n.Write(nb);
        Program.Check("강화 패킷: 현황 왕복", ZcEnhanceNotify.TryRead(nb, out ZcEnhanceNotify g) && g.Levels[2] == 7 && g.Streaks[5] == 3 && g.Levels.Length == 6);
        byte[] u = new byte[ZcUpgradeReq.Size];
        new ZcUpgradeReq { Category = 2, Index = 4 }.Write(u);
        Program.Check("승급 패킷: 요청 왕복", ZcUpgradeReq.TryRead(u, out ZcUpgradeReq ur) && ur.Category == 2 && ur.Index == 4);
        byte[] ub = new byte[ZcUpgradeRes.Size];
        new ZcUpgradeRes { Result = 5, Category = 1, Index = 2, Tier = 6 }.Write(ub);
        Program.Check("승급 패킷: 결과 왕복", ZcUpgradeRes.TryRead(ub, out ZcUpgradeRes us) && us.Result == 5 && us.Category == 1 && us.Index == 2 && us.Tier == 6);
    }

    private static void State()
    {
        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12 };
        st.EnhanceLevel[0] = 10; st.EnhanceLevel[5] = 4; st.EnhanceFail[5] = 3;
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("강화 저장: 와이어 왕복", ok && got.State.EnhanceLevel[0] == 10 && got.State.EnhanceLevel[5] == 4 && got.State.EnhanceFail[5] == 3);
        buf[buf.Length - PlayerState.EnhanceBlockSize] = (byte)(PlayerState.MaxEnhanceLevel + 1);
        Program.Check("강화 저장: 레벨이 한도를 넘으면 읽기 실패", !ZoneStateSave.TryRead(buf, out _));
        PlayerState copy = PlayerStateCopy.Clone(st);
        ulong[] a = PlayerStateFingerprint.Compute(st);
        Program.Check("강화 저장: 깊은 복사이고 지문이 같다", !ReferenceEquals(copy.EnhanceLevel, st.EnhanceLevel) && copy.EnhanceLevel[0] == 10 && PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Enhance] == a[PlayerStateFingerprint.Enhance]);
        copy.EnhanceLevel[1] = 1;
        ulong[] b = PlayerStateFingerprint.Compute(copy);
        Program.Check("강화 저장: 레벨이 바뀌면 강화 구역 지문만 달라진다", b[PlayerStateFingerprint.Enhance] != a[PlayerStateFingerprint.Enhance] && b[PlayerStateFingerprint.Equip] == a[PlayerStateFingerprint.Equip] && PlayerStateFingerprint.EnhanceBit == 1u << 12 && PlayerStateFingerprint.EquipBit == 1u << 11);
        copy = PlayerStateCopy.Clone(st);
        copy.EquipOwned[0] = 0b10;
        b = PlayerStateFingerprint.Compute(copy);
        Program.Check("장비 저장: 보유 비트가 바뀌면 장비 구역 지문만 달라진다", b[PlayerStateFingerprint.Equip] != a[PlayerStateFingerprint.Equip] && b[PlayerStateFingerprint.Enhance] == a[PlayerStateFingerprint.Enhance] && b[PlayerStateFingerprint.Player] == a[PlayerStateFingerprint.Player]);
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("강화 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        EquipData? equips = GameDataLoader.LoadEquips(data);
        AccessoryData? accs = GameDataLoader.LoadAccessories(data);
        var en = currencies == null || cons == null ? null : GameDataLoader.LoadEnhance(data, currencies, cons);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null || equips == null || accs == null || en == null)
        {
            Program.Check("강화 존: 데이터 로드", false);
            return;
        }
        EnhanceData table = en.Value.Item1;
        EquipUpgradeData ups = en.Value.Item2;
        Program.Check("강화 데이터: 10단계(재료/골드/하락/보호/보정/보장 검증 통과)", table.Enabled && table.MaxLevel == 10 && table.Find(1)!.RatePermille == 1000 && !table.Find(5)!.FailDown && table.Find(6)!.FailDown && table.Find(6)!.Floor == 5 && table.Find(10)!.PityGuarantee == 10 && table.BonusOf(10) == 700);
        Program.Check("승급 데이터: 장비/장신구 x 전설/신화 4행", ups.Enabled && ups.Count == 4 && ups.Find(1, 5)!.Pieces == 30 && ups.Find(2, 6)!.PieceItemId == 1312);
        EnhanceData notMat = new EnhanceData();
        EnhanceStep nl1 = L(1, 1000); nl1.StoneItemId = 1001;
        notMat.Add(nl1);
        Program.Check("강화 검증: 강화석이 Material 이 아니면 실패", !notMat.Validate(currencies, cons, GameConsts.MaxItemStack, out _) && table.Validate(currencies, cons, GameConsts.MaxItemStack, out _));
        Program.Check("승급 검증: 표의 단계가 장비/장신구 표에 있으면 통과, 표가 없으면 실패", GameDataLoader.ValidateUpgradeTargets(ups, equips, accs, out _) && !GameDataLoader.ValidateUpgradeTargets(ups, null, accs, out _) && !GameDataLoader.ValidateUpgradeTargets(ups, equips, null, out _));
        EquipUpgradeData oneEquip = new EquipUpgradeData();
        oneEquip.Add(new EquipUpgradeRow { Category = 1, Tier = 5, PieceItemId = 1311, Pieces = 1, Gold = 1 });
        Program.Check("승급 검증: 장비 표만 있어도 장비 행은 통과(장신구 행이 없으면 장신구 표는 필요 없다)", GameDataLoader.ValidateUpgradeTargets(oneEquip, equips, null, out _));
        Program.Check("재료: 강화석 등은 Material 소비 아이템", cons.Find(1301)!.Material && cons.Find(1303)!.Material && cons.Find(1312)!.Material);

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        BattleZone NewZone(bool on)
        {
            BattleZone z = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
            z.GuardEnabled = false;
            z.Equips = equips;
            z.Accessories = accs;
            if (on) { z.Enhance = table; z.EquipUpgrades = ups; }
            return z;
        }
        using BattleZone zone = NewZone(true);
        uint roll = 0;
        zone.EnhanceRoll = () => roll;
        void Enh(ulong sid, uint slot, bool protect)
        {
            byte[] b = new byte[ZcEnhanceReq.Size];
            new ZcEnhanceReq { Slot = (byte)slot, Protect = (byte)(protect ? 1 : 0) }.Write(b);
            zone.HandleClientPacket(sid, b);
        }
        void Up(ulong sid, uint cat, uint idx)
        {
            byte[] b = new byte[ZcUpgradeReq.Size];
            new ZcUpgradeReq { Category = (byte)cat, Index = (byte)idx }.Write(b);
            zone.HandleClientPacket(sid, b);
        }
        PlayerState Snap(BattleZone z, ZonePlayer pl) => (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(z, new object[] { pl })!;
        uint Gold(ZonePlayer pl) => pl.Wallet.TryGetValue(1, out uint g) ? g : 0;

        const ulong S = 9801, C = 992001;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 12 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        Program.Check("강화 존: 입장하면 강화 현황이 전부 0 으로 온다", link.LastState(S).Levels[0] == 0 && link.LastState(S).Streaks[5] == 0);

        Enh(S, 0, false);
        Program.Check("강화 존: 장비가 없으면 NotOwned", link.LastRes(S).Result == (byte)EnhanceResult.NotOwned);
        Enh(S, 9, false);
        Program.Check("강화 존: 없는 부위는 Unknown", link.LastRes(S).Result == (byte)EnhanceResult.Unknown);
        p.EquipOwned[0] |= 1 << 1;
        Enh(S, 0, false);
        Program.Check("강화 존: 재료가 없으면 NoStone", link.LastRes(S).Result == (byte)EnhanceResult.NoStone && p.EnhanceLevel[0] == 0);
        p.Inventory.TryAdd(1301, 200, out _);
        p.Inventory.TryAdd(1302, 200, out _);
        p.Inventory.TryAdd(1303, 3, out _);
        p.Wallet[1] = 100;
        Enh(S, 0, false);
        Program.Check("강화 존: 골드가 모자라면 NoGold, 재료는 그대로", link.LastRes(S).Result == (byte)EnhanceResult.NoGold && p.Inventory.GetCount(1301) == 200 && Gold(p) == 100);
        p.Wallet[1] = 10_000_000;

        Enh(S, 0, false);
        ZcEnhanceRes r = link.LastRes(S);
        Program.Check("강화 존: +1 은 100% 성공, 강화석 1개와 골드 700 소모, 현황 갱신", r.Result == 0 && r.Success == 1 && r.Level == 1 && r.Rate == 1000 && p.EnhanceLevel[0] == 1 && p.Inventory.GetCount(1301) == 199 && Gold(p) == 10_000_000 - 700 && link.LastState(S).Levels[0] == 1);

        // 능력치 반영
        PlayerState st0 = Snap(zone, p);
        Program.Check("강화 존: 저장 상태에 강화 레벨이 담긴다", st0.EnhanceLevel[0] == 1 && st0.EnhanceFail[0] == 0);

        // 실패/연속 실패/보정
        roll = 999;
        Enh(S, 0, false);        // +1 -> +2 시도(95%)
        r = link.LastRes(S);
        Program.Check("강화 존: 실패하면 레벨 유지, 연속 실패 1, 재료는 소모", r.Result == 0 && r.Success == 0 && r.Level == 1 && r.Streak == 1 && p.EnhanceFail[0] == 1 && p.Inventory.GetCount(1301) == 197);
        roll = 0;
        Enh(S, 0, false);
        Program.Check("강화 존: 성공하면 연속 실패가 0 으로", link.LastRes(S).Success == 1 && p.EnhanceLevel[0] == 2 && p.EnhanceFail[0] == 0);

        // 위험 구간 (+5 -> +6 은 하락 없음, +6 -> +7 부터 하락)
        p.EnhanceLevel[0] = 6;
        roll = 999;
        Enh(S, 0, true);
        r = link.LastRes(S);
        Program.Check("강화 존: 보호권을 쓰면 실패해도 레벨이 유지되고 보호권 1개 소모", r.Result == 0 && r.Success == 0 && r.Fell == 0 && r.ProtectUsed == 1 && p.EnhanceLevel[0] == 6 && p.Inventory.GetCount(1303) == 2);
        Enh(S, 0, false);
        r = link.LastRes(S);
        Program.Check("강화 존: 보호권 없이 실패하면 -1 하락", r.Fell == 1 && p.EnhanceLevel[0] == 5 && p.Inventory.GetCount(1303) == 2);
        p.EnhanceLevel[0] = 5;
        p.Inventory.TryRemove(1303, 2, out _);
        Enh(S, 0, true);
        Program.Check("강화 존: 하락 구간이 아닌데 보호권을 요청하면 무시하고 그냥 시도한다(보호권 없이도 Ok, 사용 안 함)", link.LastRes(S).Result == (byte)EnhanceResult.Ok && link.LastRes(S).ProtectUsed == 0 && p.EnhanceLevel[0] == 5 && p.Inventory.GetCount(1303) == 0);
        p.EnhanceLevel[0] = 6;
        Enh(S, 0, true);
        Program.Check("강화 존: 보호권이 없으면 NoProtect", link.LastRes(S).Result == (byte)EnhanceResult.NoProtect);

        // 최대 레벨
        p.EnhanceLevel[0] = 10;
        Enh(S, 0, false);
        Program.Check("강화 존: 최대 레벨이면 MaxLevel", link.LastRes(S).Result == (byte)EnhanceResult.MaxLevel);

        // 장신구 묶음(슬롯 5)
        Enh(S, 5, false);
        Program.Check("강화 존: 장신구가 하나도 없으면 NotOwned", link.LastRes(S).Result == (byte)EnhanceResult.NotOwned);
        p.AccOwned[2] |= 1 << 2;
        roll = 0;
        Enh(S, 5, false);
        Program.Check("강화 존: 장신구가 있으면 묶음 슬롯을 강화한다", link.LastRes(S).Result == 0 && p.EnhanceLevel[5] == 1);

        // 복원: 표 한도로 맞추고 값은 보존
        PlayerState st = new PlayerState { CharId = 992002, HeroId = 1, Level = 12 };
        st.EnhanceLevel[1] = 30; st.EnhanceLevel[2] = 4; st.EnhanceFail[2] = 2;
        zone.HandleRestore(st);
        zone.HandleEnter(9802, 992002, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(992002)!;
        Program.Check("강화 존: 복원 때 표의 최대 레벨로 맞추고 연속 실패를 보존한다", p2.EnhanceLevel[1] == 10 && p2.EnhanceLevel[2] == 4 && p2.EnhanceFail[2] == 2 && link.LastState(9802).Levels[2] == 4);
        using (BattleZone off = NewZone(false))
        {
            off.HandleRestore(st);
            off.HandleEnter(9803, 992002, 1);
            ZonePlayer p3 = (ZonePlayer)off.FindEntityBase(992002)!;
            Program.Check("강화 존: 표가 없는 서버는 값을 그대로 들고 있다가 다시 저장한다", p3.EnhanceLevel[1] == 30 && Snap(off, p3).EnhanceLevel[1] == 30);
            byte[] b = new byte[ZcEnhanceReq.Size];
            new ZcEnhanceReq { Slot = 0 }.Write(b);
            off.HandleClientPacket(9803, b);
            Program.Check("강화 존: 표가 없으면 강화 요청은 Unknown", link.LastRes(9803).Result == (byte)EnhanceResult.Unknown);
        }

        // 능력치: 강화 레벨이 오르면 전투력이 오른다
        p.EnhanceLevel[0] = 0;
        p.EquipOwned[0] |= 1 << 5; p.Equip[0] = 5;
        typeof(BattleZone).GetMethod("ApplyHeroStats", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p });
        int atk0 = p.CombatStats.Attack;
        p.EnhanceLevel[0] = 5;
        typeof(BattleZone).GetMethod("ApplyHeroStats", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p });
        Program.Check("강화 존: 강화 레벨이 오르면 무기 공격 보너스가 커진다", p.CombatStats.Attack > atk0);

        // 승급
        const ulong S4 = 9804, C4 = 992004;
        zone.HandleRestore(new PlayerState { CharId = C4, HeroId = 1, Level = 12 });
        zone.HandleEnter(S4, C4, 1);
        ZonePlayer q = (ZonePlayer)zone.FindEntityBase(C4)!;
        Up(S4, 1, 0);
        Program.Check("승급 존: 가진 장비가 없으면 NeedLower", link.LastUp(S4).Result == (byte)UpgradeResult.NeedLower);
        Up(S4, 3, 0);
        Program.Check("승급 존: 잘못된 분류는 Unknown", link.LastUp(S4).Result == (byte)UpgradeResult.Unknown);
        q.EquipOwned[0] = (byte)((1 << 1) | (1 << 4));          // 일반, 영웅
        Up(S4, 1, 0);
        Program.Check("승급 존: 조각이 없으면 NoPiece", link.LastUp(S4).Result == (byte)UpgradeResult.NoPiece && link.LastUp(S4).Tier == 5);
        q.Inventory.TryAdd(1311, 30, out _);
        q.Wallet[1] = 99_999;
        Up(S4, 1, 0);
        Program.Check("승급 존: 골드가 모자라면 NoGold, 조각은 그대로", link.LastUp(S4).Result == (byte)UpgradeResult.NoGold && q.Inventory.GetCount(1311) == 30);
        q.Wallet[1] = 150_000;
        Up(S4, 1, 0);
        Program.Check("승급 존: 영웅 다음인 전설을 얻고 조각 30, 골드 100000 이 줄어든다(아래 단계는 그대로)", link.LastUp(S4).Result == 0 && link.LastUp(S4).Tier == 5 && (q.EquipOwned[0] & (1 << 5)) != 0 && (q.EquipOwned[0] & (1 << 4)) != 0 && q.Inventory.GetCount(1311) == 0 && Gold(q) == 50_000);
        q.Inventory.TryAdd(1312, 60, out _);
        q.Wallet[1] = 600_000;
        Up(S4, 1, 0);
        Program.Check("승급 존: 전설 다음인 신화(조각 60, 골드 500000)", link.LastUp(S4).Result == 0 && link.LastUp(S4).Tier == 6 && (q.EquipOwned[0] & (1 << 6)) != 0 && Gold(q) == 100_000);
        Up(S4, 1, 0);
        Program.Check("승급 존: 이미 신화면 AlreadyOwned", link.LastUp(S4).Result == (byte)UpgradeResult.AlreadyOwned);
        q.AccOwned[3] = 1 << 4;
        q.Inventory.TryAdd(1311, 30, out _);
        q.Wallet[1] = 150_000;
        Up(S4, 2, 3);
        Program.Check("승급 존: 장신구도 종류를 골라 승급한다", link.LastUp(S4).Result == 0 && link.LastUp(S4).Tier == 5 && (q.AccOwned[3] & (1 << 5)) != 0);
        Program.Check("승급 존: 저장 상태에 새 단계가 담긴다", (Snap(zone, q).EquipOwned[0] & (1 << 6)) != 0);

        // 재료는 직접 쓸 수 없다
        int before = q.Inventory.GetCount(1311) > 0 ? 1 : 0;
        byte[] use = new byte[ZcItemUseReq.Size];
        new ZcItemUseReq { ItemId = 1311 }.Write(use);
        uint cnt = q.Inventory.GetCount(1311);
        zone.HandleClientPacket(S4, use);
        Program.Check("재료: 아이템 사용 요청으로는 소모되지 않는다", q.Inventory.GetCount(1311) == cnt);
    }
}
