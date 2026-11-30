// 장비 드롭 시험: EquipDrop.json 형식/검증, 처치 보상으로 장비 보유(보유 단계 제외, AnySlot, 알림 순서, 저장), 플레이어 장착 요청(ZcEquipWearReq/Res), 패킷 와이어.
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

internal static class EquipDropTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public readonly List<byte[]> Gateway = new List<byte[]>();
        public void SendToGateway(ReadOnlySpan<byte> packet) => Gateway.Add(packet.ToArray());
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public int IndexOfLast(ulong sid, ushort type) { int at = -1; for (int i = 0; i < Sent.Count; ++i) if (Sent[i].Sid == sid && Sent[i].Type == type) at = i; return at; }
        public ZcEquipWearRes? LastWear(ulong sid)
        {
            ZcEquipWearRes? r = null;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == EquipPacketType.WearRes && ZcEquipWearRes.TryRead(s.Data, out ZcEquipWearRes v)) r = v;
            return r;
        }
        public ZcEquipGainNotify? LastGain(ulong sid)
        {
            ZcEquipGainNotify? r = null;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == EquipPacketType.GainNotify && ZcEquipGainNotify.TryRead(s.Data, out ZcEquipGainNotify v)) r = v;
            return r;
        }
        public bool LastSave(ulong charId, out ZoneStateSave save)
        {
            save = default;
            for (int i = Gateway.Count - 1; i >= 0; --i)
                if (ZoneStateSave.TryRead(Gateway[i], out ZoneStateSave g) && g.State.CharId == charId) { save = g; return true; }
            return false;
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

    public static void Run()
    {
        Wire();
        Data();
        Zone();
    }

    private static void Wire()
    {
        byte[] b = new byte[ZcEquipWearReq.Size];
        new ZcEquipWearReq { Slot = 2, Tier = 5 }.Write(b);
        Program.Check("장비 드롭 패킷: 장착 요청 왕복(2078, 8바이트)", b.Length == 8 && ZcEquipWearReq.TryRead(b, out ZcEquipWearReq q) && q.Slot == 2 && q.Tier == 5 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)) == 2078 && EquipPacketType.WearReq == 2078);
        byte[] r = new byte[ZcEquipWearRes.Size];
        new ZcEquipWearRes { Result = (byte)EquipWearResult.NotOwned, Slot = 1, Tier = 4 }.Write(r);
        Program.Check("장비 드롭 패킷: 장착 결과 왕복(2079)", ZcEquipWearRes.TryRead(r, out ZcEquipWearRes rr) && rr.Result == 2 && rr.Slot == 1 && rr.Tier == 4 && BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(2)) == 2079 && EquipPacketType.WearRes == 2079);
        byte[] g = new byte[ZcEquipGainNotify.Size];
        new ZcEquipGainNotify { Slot = 4, Tier = 6 }.Write(g);
        Program.Check("장비 드롭 패킷: 획득 통지 왕복(2080)", ZcEquipGainNotify.TryRead(g, out ZcEquipGainNotify gg) && gg.Slot == 4 && gg.Tier == 6 && BinaryPrimitives.ReadUInt16LittleEndian(g.AsSpan(2)) == 2080 && EquipPacketType.GainNotify == 2080);
        Program.Check("장비 드롭 패킷: 결과 코드 값 고정(뷰어와 같은 표)", (int)EquipWearResult.Ok == 0 && (int)EquipWearResult.Unknown == 1 && (int)EquipWearResult.NotOwned == 2 && (int)EquipWearResult.Dead == 3 && (int)EquipWearResult.AlreadyWorn == 4);
        Program.Check("장비 드롭 패킷: 짧은 패킷은 읽지 않는다", !ZcEquipWearReq.TryRead(new byte[7], out _) && !ZcEquipWearRes.TryRead(new byte[7], out _) && !ZcEquipGainNotify.TryRead(new byte[7], out _));
    }

    private static void Data()
    {
        string? dir = FindData();
        if (dir == null) { Program.Check("장비 드롭 데이터: GameData", false); return; }
        MonsterData? monsters = GameDataLoader.LoadMonsters(dir);
        EquipData? equips = GameDataLoader.LoadEquips(dir);
        if (monsters == null || equips == null) { Program.Check("장비 드롭 데이터: 로드", false); return; }

        EquipDropData? d = GameDataLoader.LoadEquipDrops(dir, monsters, equips);
        Program.Check("장비 드롭 데이터: DropGroup.json 의 장비 행을 읽는다", d != null && d.Count > 0);
        if (d != null)
        {
            bool strongerBoss = true;
            IReadOnlyList<EquipDropRow>? small = d.Find(1), boss = d.Find(122);
            Program.Check("장비 드롭 데이터: 약한 몬스터는 낮은 단계, 보스는 높은 단계", small != null && boss != null && MaxTier(small) <= 2 && MaxTier(boss) >= 5);
            foreach (IReadOnlyList<EquipDropRow>? l in new[] { small, boss })
                if (l != null) foreach (EquipDropRow row in l) strongerBoss &= row.ChancePermille >= 1 && row.ChancePermille <= 1000;
            Program.Check("장비 드롭 데이터: 확률은 1..1000", strongerBoss);
        }

        EquipDropData t = new EquipDropData();
        Program.Check("장비 드롭 데이터: 범위를 벗어난 행은 거절(몬스터 0, 부위 5, 단계 0/7, 확률 0/1001)",
            !t.Add(new EquipDropRow { MonsterId = 0, Slot = 0, Tier = 1, ChancePermille = 10 }) && !t.Add(new EquipDropRow { MonsterId = 1, Slot = 5, Tier = 1, ChancePermille = 10 })
            && !t.Add(new EquipDropRow { MonsterId = 1, Slot = 0, Tier = 0, ChancePermille = 10 }) && !t.Add(new EquipDropRow { MonsterId = 1, Slot = 0, Tier = 7, ChancePermille = 10 })
            && !t.Add(new EquipDropRow { MonsterId = 1, Slot = 0, Tier = 1, ChancePermille = 0 }) && !t.Add(new EquipDropRow { MonsterId = 1, Slot = 0, Tier = 1, ChancePermille = 1001 }) && t.Count == 0);
        Program.Check("장비 드롭 데이터: 부위 0~4 와 AnySlot(255)은 받는다", t.Add(new EquipDropRow { MonsterId = 1, Slot = 4, Tier = 6, ChancePermille = 1 }) && t.Add(new EquipDropRow { MonsterId = 1, Slot = EquipDropRow.AnySlot, Tier = 1, ChancePermille = 1000 }) && t.Count == 2);
        Program.Check("장비 드롭 데이터: 몬스터가 표에 있으면 통과", t.Validate(monsters, equips, out _));
        EquipDropData unknown = new EquipDropData();
        unknown.Add(new EquipDropRow { MonsterId = 999999, Slot = 0, Tier = 1, ChancePermille = 10 });
        Program.Check("장비 드롭 데이터: 없는 몬스터는 검증 실패", !unknown.Validate(monsters, equips, out string e1) && e1.Contains("999999"));
        EquipData one = new EquipData();
        one.Add(new EquipRow { Slot = 0, Tier = 1, Name = "일반 무기" });
        EquipDropData notInTable = new EquipDropData();
        notInTable.Add(new EquipDropRow { MonsterId = 1, Slot = 1, Tier = 1, ChancePermille = 10 });
        Program.Check("장비 드롭 데이터: Equip 표에 없는 칸은 검증 실패(AnySlot 은 한 칸이라도 있으면 통과)", !notInTable.Validate(monsters, one, out _)
            && DropAny(monsters, one, 1, true) && DropAny(monsters, one, 2, false));

        string empty = Path.Combine(Path.GetTempPath(), "equipdrop_missing_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            EquipDropData? none = GameDataLoader.LoadEquipDrops(empty, monsters, equips);
            Program.Check("장비 드롭 데이터: 파일이 없으면 장비를 떨어뜨리지 않는 빈 표", none != null && none.Count == 0 && none.Find(1) == null);
            File.WriteAllText(Path.Combine(empty, "DropGroup.json"), "{\"DropGroup\":[{\"GroupId\":1,\"Kind\":3,\"RefId\":0,\"Tier\":9,\"ChancePermille\":5,\"MinCount\":1,\"MaxCount\":1,\"Rolls\":1}]}");
            Program.Check("장비 드롭 데이터: 값이 틀린 파일은 거절(구동 중단)", GameDataLoader.LoadEquipDrops(empty, monsters, equips) == null);
        }
        finally { Directory.Delete(empty, true); }
    }

    private static bool DropAny(MonsterData monsters, EquipData equips, uint tier, bool expect)
    {
        EquipDropData d = new EquipDropData();
        d.Add(new EquipDropRow { MonsterId = 1, Slot = EquipDropRow.AnySlot, Tier = tier, ChancePermille = 10 });
        return d.Validate(monsters, equips, out _) == expect;
    }

    private static uint MaxTier(IReadOnlyList<EquipDropRow> rows) { uint m = 0; foreach (EquipDropRow r in rows) m = Math.Max(m, r.Tier); return m; }

    private static byte[] WearReq(byte slot, byte tier) { byte[] b = new byte[ZcEquipWearReq.Size]; new ZcEquipWearReq { Slot = slot, Tier = tier }.Write(b); return b; }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("장비 드롭 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        EquipData? equips = GameDataLoader.LoadEquips(data);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null || equips == null) { Program.Check("장비 드롭 존: 데이터 로드", false); return; }
        MonsterTemplate? tmpl = monsters.FindMonster(1);
        if (tmpl == null) { Program.Check("장비 드롭 존: 몬스터 1", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.Equips = equips;
        EquipDropData drops = new EquipDropData();
        drops.Add(new EquipDropRow { MonsterId = 1, Slot = 0, Tier = 3, ChancePermille = 1000 });          // 무기 3단계(반드시)
        zone.EquipDrops = drops;

        const ulong S = 9701, C = 990901;
        zone.HandleCharName(C, "사냥꾼");
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 20 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        MethodInfo died = typeof(BattleZone).GetMethod("OnEntityDied", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ulong serial = 0x8000000000000100UL;
        void Kill(ZoneEntity? killer) => died.Invoke(zone, new object?[] { new Monster(++serial, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f), killer });

        Program.Check("장비 드롭 존: 처음에는 아무것도 갖고 있지 않다", p.EquipOwned[0] == 0 && p.Equip[0] == 0);
        int notifies = link.Count(S, EquipPacketType.Notify), gains = link.Count(S, EquipPacketType.GainNotify);
        Kill(null);
        Program.Check("장비 드롭 존: 처치자가 플레이어가 아니면 장비를 주지 않는다", p.EquipOwned[0] == 0 && link.Count(S, EquipPacketType.GainNotify) == gains);

        Kill(p);
        Program.Check("장비 드롭 존: 처치하면 무기 3단계를 갖게 된다(입지는 않는다)", p.EquipOwned[0] == (1 << 3) && p.Equip[0] == 0);
        Program.Check("장비 드롭 존: 장비 현황 1번 + 획득 통지 1번(부위 0, 단계 3)", link.Count(S, EquipPacketType.Notify) == notifies + 1 && link.Count(S, EquipPacketType.GainNotify) == gains + 1 && link.LastGain(S) is ZcEquipGainNotify g && g.Slot == 0 && g.Tier == 3);
        Program.Check("장비 드롭 존: 현황이 획득 통지보다 먼저 간다(뷰어가 갖고 있는지 보고 묻는다)", link.IndexOfLast(S, EquipPacketType.Notify) < link.IndexOfLast(S, EquipPacketType.GainNotify));
        Program.Check("장비 드롭 존: 바로 Gateway 로 저장한다(Interim, 갖고 있는 단계 포함)", link.LastSave(C, out ZoneStateSave save) && save.State.Interim && save.State.EquipOwned[0] == (1 << 3) && save.State.Equip[0] == 0);

        Kill(p);
        Program.Check("장비 드롭 존: 이미 갖고 있는 부위/단계는 또 나오지 않는다(통지도 없다)", p.EquipOwned[0] == (1 << 3) && link.Count(S, EquipPacketType.GainNotify) == gains + 1 && link.Count(S, EquipPacketType.Notify) == notifies + 1);

        // 한 벌(AnySlot): 아직 갖지 않은 부위만 나오고, 다 갖고 나면 더 나오지 않는다.
        EquipDropData any = new EquipDropData();
        any.Add(new EquipDropRow { MonsterId = 1, Slot = EquipDropRow.AnySlot, Tier = 2, ChancePermille = 1000 });
        zone.EquipDrops = any;
        HashSet<int> seen = new HashSet<int>();
        for (int i = 0; i < 5; ++i)
        {
            Kill(p);
            if (link.LastGain(S) is ZcEquipGainNotify ag) seen.Add(ag.Slot);
        }
        bool all = true;
        for (int s = 0; s < EquipData.Slots; ++s) all &= (p.EquipOwned[s] & (1 << 2)) != 0;
        Program.Check("장비 드롭 존: AnySlot 은 5번 잡으면 5부위를 하나씩 모두 얻는다(겹치지 않는다)", all && seen.Count == EquipData.Slots);
        int before = link.Count(S, EquipPacketType.GainNotify);
        Kill(p);
        Program.Check("장비 드롭 존: 그 단계를 모든 부위에서 갖고 있으면 더 나오지 않는다", link.Count(S, EquipPacketType.GainNotify) == before);

        // 여러 줄이 한 번에 맞으면 현황은 한 번, 획득 통지는 칸마다.
        EquipDropData multi = new EquipDropData();
        multi.Add(new EquipDropRow { MonsterId = 1, Slot = 1, Tier = 4, ChancePermille = 1000 });
        multi.Add(new EquipDropRow { MonsterId = 1, Slot = 2, Tier = 4, ChancePermille = 1000 });
        multi.Add(new EquipDropRow { MonsterId = 1, Slot = 2, Tier = 4, ChancePermille = 1000 });        // 같은 칸이 한 번에 두 번 맞아도 한 번만
        zone.EquipDrops = multi;
        int n0 = link.Count(S, EquipPacketType.Notify), g0 = link.Count(S, EquipPacketType.GainNotify);
        Kill(p);
        Program.Check("장비 드롭 존: 한 번에 여러 칸 - 현황 1번, 획득 통지 2번(같은 칸 중복은 한 번)", link.Count(S, EquipPacketType.Notify) == n0 + 1 && link.Count(S, EquipPacketType.GainNotify) == g0 + 2 && (p.EquipOwned[1] & (1 << 4)) != 0 && (p.EquipOwned[2] & (1 << 4)) != 0);

        // 장비 표가 꺼져 있거나 드롭표가 없으면 주지 않는다.
        zone.EquipDrops = new EquipDropData();
        int g1 = link.Count(S, EquipPacketType.GainNotify);
        Kill(p);
        Program.Check("장비 드롭 존: 드롭표가 비어 있으면 아무것도 주지 않는다", link.Count(S, EquipPacketType.GainNotify) == g1);

        // 장착 요청
        zone.HandleClientPacket(S, WearReq(0, 7));
        Program.Check("장비 장착: 단계 범위 밖은 Unknown", link.LastWear(S) is ZcEquipWearRes w0 && w0.Result == (byte)EquipWearResult.Unknown && p.Equip[0] == 0);
        zone.HandleClientPacket(S, WearReq(9, 1));
        Program.Check("장비 장착: 없는 부위는 Unknown", link.LastWear(S) is ZcEquipWearRes w1 && w1.Result == (byte)EquipWearResult.Unknown);
        zone.HandleClientPacket(S, WearReq(0, 5));
        Program.Check("장비 장착: 갖고 있지 않은 단계는 NotOwned(아무것도 바뀌지 않는다)", link.LastWear(S) is ZcEquipWearRes w2 && w2.Result == (byte)EquipWearResult.NotOwned && p.Equip[0] == 0);

        CombatStats b0 = p.CombatStats;
        uint power0 = p.CombatPower;
        int notifyBefore = link.Count(S, EquipPacketType.Notify);
        zone.HandleClientPacket(S, WearReq(0, 3));
        EquipRow w3 = equips.Find(0, 3)!;
        Program.Check("장비 장착: 갖고 있는 무기 3단계는 입는다(Ok, 결과에 부위/단계)", link.LastWear(S) is ZcEquipWearRes w4 && w4.Result == (byte)EquipWearResult.Ok && w4.Slot == 0 && w4.Tier == 3 && p.Equip[0] == 3);
        Program.Check("장비 장착: 공격력과 전투력이 바로 오른다", p.CombatStats.Attack == CombatStats.AddPermille(b0.Attack, w3.AttackPermille) && p.CombatPower > power0);
        Program.Check("장비 장착: 장비 현황을 다시 알리고 바로 저장한다(입은 단계 포함)", link.Count(S, EquipPacketType.Notify) == notifyBefore + 1 && link.LastSave(C, out ZoneStateSave s2) && s2.State.Equip[0] == 3);
        zone.HandleClientPacket(S, WearReq(0, 3));
        Program.Check("장비 장착: 이미 입고 있으면 AlreadyWorn(통지도 저장도 없다)", link.LastWear(S) is ZcEquipWearRes w5 && w5.Result == (byte)EquipWearResult.AlreadyWorn && link.Count(S, EquipPacketType.Notify) == notifyBefore + 1);

        // 더 높은 단계로 바꿔 입으면 전의 것은 벗겨지고 그대로 갖고 있다.
        EquipDropData up = new EquipDropData();
        up.Add(new EquipDropRow { MonsterId = 1, Slot = 0, Tier = 5, ChancePermille = 1000 });
        zone.EquipDrops = up;
        Kill(p);
        zone.HandleClientPacket(S, WearReq(0, 5));
        Program.Check("장비 장착: 더 높은 단계로 바꿔 입는다(3단계는 갖고 있는 채 벗겨진다)", p.Equip[0] == 5 && (p.EquipOwned[0] & (1 << 3)) != 0 && (p.EquipOwned[0] & (1 << 5)) != 0);

        // 사망 중에는 바꿀 수 없다.
        zone.DealDamage(p, null, int.MaxValue / 2);
        if (!p.IsAlive)
        {
            zone.HandleClientPacket(S, WearReq(0, 3));
            Program.Check("장비 장착: 사망 중에는 Dead", link.LastWear(S) is ZcEquipWearRes w6 && w6.Result == (byte)EquipWearResult.Dead && p.Equip[0] == 5);
        }
        else Program.Check("장비 장착: 사망 시험용 피해가 통하지 않음", false);

        // 장비 표가 꺼진 존
        Link link2 = new Link();
        using BattleZone off = new BattleZone(cfg, link2, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        off.GuardEnabled = false;
        off.Equips = new EquipData();
        off.EquipDrops = multi;
        const ulong S2 = 9702, C2 = 990902;
        off.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 20 });
        off.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)off.FindEntityBase(C2)!;
        died.Invoke(off, new object?[] { new Monster(0x8000000000000900UL, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f), p2 });
        off.HandleClientPacket(S2, WearReq(1, 4));
        Program.Check("장비 드롭 존: 장비 표가 꺼져 있으면 얻지도 입지도 못한다", p2.EquipOwned[1] == 0 && link2.Count(S2, EquipPacketType.GainNotify) == 0 && link2.LastWear(S2) is ZcEquipWearRes w7 && w7.Result == (byte)EquipWearResult.Unknown);
    }
}
