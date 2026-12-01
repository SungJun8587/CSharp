// 장신구 시험: Accessory.json/AccessoryDrop.json 형식/검증, 처치 보상(드롭, 경험치/공적치 보너스), 장착 요청(전투 중 금지), 능력치/전투력 반영, 저장/복원, 패킷 와이어.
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

internal static class AccessoryTests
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
        public ZcAccessoryWearRes? LastWear(ulong sid)
        {
            ZcAccessoryWearRes? r = null;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == AccessoryPacketType.WearRes && ZcAccessoryWearRes.TryRead(s.Data, out ZcAccessoryWearRes v)) r = v;
            return r;
        }
        public ZcHeroStatsNotify? LastHeroStats(ulong sid)
        {
            ZcHeroStatsNotify? r = null;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == HeroStatsPacketType.Notify && ZcHeroStatsNotify.TryRead(s.Data, out ZcHeroStatsNotify v)) r = v;
            return r;
        }
        public ZcAccessoryGainNotify? LastGain(ulong sid)
        {
            ZcAccessoryGainNotify? r = null;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == AccessoryPacketType.GainNotify && ZcAccessoryGainNotify.TryRead(s.Data, out ZcAccessoryGainNotify v)) r = v;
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
            if (File.Exists(Path.Combine(p, "PetTier.json")) && File.Exists(Path.Combine(p, "Accessory.json"))) return p;
        }
        return null;
    }

    public static void Run()
    {
        Wire();
        Data();
        Zone();
    }

    private static byte[] Bytes<T>(T v, int size) where T : IPacket
    {
        byte[] b = new byte[size];
        v.Write(b);
        return b;
    }

    private static void Wire()
    {
        byte[] owned = { 0x04, 0x10, 0x00, 0x48, 0x02, 0x00 };
        byte[] n = Bytes(ZcAccessoryNotify.From(3, 6, owned), ZcAccessoryNotify.Size);
        Program.Check("장신구 패킷: 현황 왕복(2081, 16바이트)", n.Length == 16 && BinaryPrimitives.ReadUInt16LittleEndian(n.AsSpan(2)) == 2081 && ZcAccessoryNotify.TryRead(n, out ZcAccessoryNotify rn)
            && rn.Kind == 3 && rn.Tier == 6 && rn.O0 == 0x04 && rn.O1 == 0x10 && rn.O3 == 0x48 && rn.O4 == 0x02 && rn.O5 == 0);
        byte[] q = Bytes(new ZcAccessoryWearReq { Kind = 2, Tier = 5 }, ZcAccessoryWearReq.Size);
        Program.Check("장신구 패킷: 장착 요청 왕복(2082)", q.Length == 8 && ZcAccessoryWearReq.TryRead(q, out ZcAccessoryWearReq rq) && rq.Kind == 2 && rq.Tier == 5 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(2)) == 2082);
        byte[] r = Bytes(new ZcAccessoryWearRes { Result = (byte)AccessoryWearResult.InCombat, Kind = 1, Tier = 4 }, ZcAccessoryWearRes.Size);
        Program.Check("장신구 패킷: 장착 결과 왕복(2083, 전투 중 코드 5)", ZcAccessoryWearRes.TryRead(r, out ZcAccessoryWearRes rr) && rr.Result == 5 && rr.Kind == 1 && rr.Tier == 4 && BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(2)) == 2083);
        byte[] g = Bytes(new ZcAccessoryGainNotify { Kind = 4, Tier = 2 }, ZcAccessoryGainNotify.Size);
        Program.Check("장신구 패킷: 획득 통지 왕복(2084)", ZcAccessoryGainNotify.TryRead(g, out ZcAccessoryGainNotify rg) && rg.Kind == 4 && rg.Tier == 2 && BinaryPrimitives.ReadUInt16LittleEndian(g.AsSpan(2)) == 2084);
        Program.Check("장신구 패킷: 짧은 패킷은 읽지 않는다", !ZcAccessoryNotify.TryRead(new byte[15], out _) && !ZcAccessoryWearReq.TryRead(new byte[7], out _) && !ZcAccessoryWearRes.TryRead(new byte[7], out _) && !ZcAccessoryGainNotify.TryRead(new byte[7], out _));

        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12, AccKind = 3, AccTier = 5 };
        st.AccOwned[3] = (1 << 2) | (1 << 5);
        st.AccOwned[0] = 1 << 1;
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("장신구 저장: 상태 패킷 왕복(낀 종류/단계와 종류별 갖고 있는 단계)", ok && got.State.AccKind == 3 && got.State.AccTier == 5 && got.State.AccOwned[3] == ((1 << 2) | (1 << 5)) && got.State.AccOwned[0] == (1 << 1) && got.State.AccOwned[1] == 0);
        int acc = buf.Length - PlayerState.GrowthBlockSize - PlayerState.EnhanceBlockSize - PlayerState.AttendanceBlockSize - PlayerState.QuestBlockSize - 8;        // 장신구 블록은 퀘스트 블록과 출석 블록 바로 앞 8바이트
        byte save = buf[acc];
        buf[acc] = PlayerState.AccessoryKinds;
        Program.Check("장신구 저장: 종류 번호가 범위를 벗어나면 거부", !ZoneStateSave.TryRead(buf, out _));
        buf[acc] = save; buf[acc + 1] = 7;
        Program.Check("장신구 저장: 단계가 6 을 넘으면 거부", !ZoneStateSave.TryRead(buf, out _));
        buf[acc + 1] = 5; buf[acc + 2] = 0x01;
        Program.Check("장신구 저장: 갖고 있는 단계 비트에 0 번 비트가 있으면 거부", !ZoneStateSave.TryRead(buf, out _));
        buf[acc + 2] = 0; buf[acc + 3] = 0x80;
        Program.Check("장신구 저장: 갖고 있는 단계 비트에 7 번 비트가 있으면 거부", !ZoneStateSave.TryRead(buf, out _));

        PlayerState clone = Game.Persistence.PlayerStateCopy.Clone(st);
        Program.Check("장신구 저장: 복사는 값을 그대로 옮기고 배열을 공유하지 않는다", clone.AccKind == 3 && clone.AccTier == 5 && clone.AccOwned[3] == st.AccOwned[3] && !ReferenceEquals(clone.AccOwned, st.AccOwned));
        ulong[] f0 = Game.Persistence.PlayerStateFingerprint.Compute(st);
        clone.AccTier = 2;
        ulong[] f1 = Game.Persistence.PlayerStateFingerprint.Compute(clone);
        clone.AccTier = 5; clone.AccOwned[4] = 1 << 3;
        ulong[] f2 = Game.Persistence.PlayerStateFingerprint.Compute(clone);
        Program.Check("장신구 저장: 낀 단계/갖고 있는 단계가 바뀌면 지문이 바뀐다(저장 대상)", f0[Game.Persistence.PlayerStateFingerprint.Equip] != f1[Game.Persistence.PlayerStateFingerprint.Equip]
            && f0[Game.Persistence.PlayerStateFingerprint.Equip] != f2[Game.Persistence.PlayerStateFingerprint.Equip]);
    }

    private static AccessoryRow Row(uint kind, uint tier, uint atk = 0, uint def = 0, uint hp = 0, uint mp = 0, uint exp = 0, uint merit = 0, uint speed = 0)
        => new AccessoryRow { Kind = kind, Tier = tier, Name = "t", AttackPermille = atk, DefensePermille = def, HpPermille = hp, MpPermille = mp, ExpPermille = exp, MeritPermille = merit, SpeedPermille = speed };

    /// <summary>표에서 한 종류의 행만 뺀 사본(그 종류가 표에서 빠진 서버를 흉내 낸다).</summary>
    private static AccessoryData WithoutKind(AccessoryData src, uint kind)
    {
        AccessoryData d = new AccessoryData();
        for (uint k = 0; k < AccessoryData.Kinds; ++k)
            for (uint t = 1; t <= AccessoryData.MaxTier; ++t)
                if (k != kind && src.Find(k, t) is AccessoryRow r)
                    d.Add(r);
        return d;
    }

    private static void Data()
    {
        string? dir = FindData();
        if (dir == null) { Program.Check("장신구 데이터: GameData", false); return; }
        MonsterData? monsters = GameDataLoader.LoadMonsters(dir);
        AccessoryData? acc = GameDataLoader.LoadAccessories(dir);
        if (monsters == null || acc == null) { Program.Check("장신구 데이터: 로드", false); return; }

        Program.Check("장신구 데이터: Accessory.json 을 읽는다(6종 x 6단계 = 36칸)", acc.Enabled && acc.Count == 36);
        string viewerCopy = Path.Combine(dir, "..", "GameTest", "GameViewer.Tests", "GameData", "Accessory.json");
        Program.Check("장신구 데이터: 뷰어 시험이 쓰는 Accessory.json 사본이 서버 파일과 같다(어긋나면 뷰어 시험이 다른 표를 본다)", !File.Exists(viewerCopy) || File.ReadAllBytes(viewerCopy).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, "Accessory.json"))));
        bool shape = true;
        for (uint t = 1; t <= 6; ++t)
        {
            shape &= acc.Find(0, t) is { AttackPermille: > 0, ExpPermille: 0, MeritPermille: 0 };                 // 반지: 공격
            shape &= acc.Find(1, t) is { DefensePermille: > 0, HpPermille: > 0, AttackPermille: 0 };              // 목걸이: 방어 + 체력
            shape &= acc.Find(2, t) is { MpPermille: > 0, AttackPermille: 0, HpPermille: 0 };                     // 귀걸이: MP
            shape &= acc.Find(3, t) is { ExpPermille: > 0, AttackPermille: 0, MpPermille: 0, MeritPermille: 0 };  // 부적: 경험치(능력치 없음 = 전투력 제외)
            shape &= acc.Find(4, t) is { MeritPermille: > 0, AttackPermille: 0, ExpPermille: 0 };                 // 징표: 공적치(능력치 없음)
            shape &= acc.Find(5, t) is { SpeedPermille: > 0, AttackPermille: 0, DefensePermille: 0, HpPermille: 0, MpPermille: 0, ExpPermille: 0, MeritPermille: 0 };   // 발찌: 이동 속도(능력치 없음 = 전투력 제외)
        }
        Program.Check("장신구 데이터: 반지=공격, 목걸이=방어+체력, 귀걸이=MP, 부적=경험치, 징표=공적치, 발찌=이동 속도", shape);

        AccessoryData t1 = new AccessoryData();
        Program.Check("장신구 데이터: 범위를 벗어난 행은 거절(종류 6, 단계 0/7, 빈 이름, 효과 없음, 능력치 10001, 획득 1001)",
            !t1.Add(Row(6, 1, atk: 5)) && !t1.Add(Row(0, 0, atk: 5)) && !t1.Add(Row(0, 7, atk: 5)) && !t1.Add(new AccessoryRow { Kind = 0, Tier = 1, Name = "", AttackPermille = 5 })
            && !t1.Add(Row(0, 1)) && !t1.Add(Row(0, 1, atk: 10001)) && !t1.Add(Row(3, 1, exp: 1001)) && !t1.Add(Row(4, 1, merit: 1001)) && !t1.Add(Row(5, 1, speed: 501)) && t1.Count == 0);
        Program.Check("장신구 데이터: 경계값은 받는다(능력치 10000, 획득 1000, 이동 속도 500)", t1.Add(Row(0, 1, atk: 10000)) && t1.Add(Row(3, 1, exp: 1000)) && t1.Add(Row(5, 1, speed: 500)) && t1.Count == 3 && t1.MaxSpeedPermille == 500);
        Program.Check("장신구 데이터: 같은 칸 중복은 거절", !t1.Add(Row(0, 1, atk: 10000)));
        AccessoryData mono = new AccessoryData();
        mono.Add(Row(1, 2, def: 50, hp: 50));
        Program.Check("장신구 데이터: 단계가 오르는데 효과가 줄면 거절(위/아래 단계 모두)", !mono.Add(Row(1, 3, def: 49, hp: 60)) && !mono.Add(Row(1, 1, def: 60, hp: 40)) && mono.Add(Row(1, 3, def: 50, hp: 50)) && mono.Add(Row(1, 1, def: 10, hp: 10)));

        CombatStats s = new CombatStats { Attack = 1000, Defense = 500, MaxHp = 2000, MaxMp = 300 };
        AccessoryData one = new AccessoryData();
        one.Add(Row(0, 1, atk: 100, def: 50, hp: 10, mp: 200));
        CombatStats b = one.ApplyHeroBonus(s, 0, 1);
        Program.Check("장신구 데이터: 능력치 보너스는 천분율로 더해진다", b.Attack == CombatStats.AddPermille(1000, 100) && b.Defense == CombatStats.AddPermille(500, 50) && b.MaxHp == CombatStats.AddPermille(2000, 10) && b.MaxMp == CombatStats.AddPermille(300, 200));
        CombatStats none1 = one.ApplyHeroBonus(s, 0, 0), none2 = one.ApplyHeroBonus(s, 1, 1);
        Program.Check("장신구 데이터: 안 낀 것(단계 0)/표에 없는 칸은 그대로", none1.Attack == 1000 && none2.Attack == 1000 && none1.MaxMp == 300);
        Program.Check("장신구 데이터: 획득 보너스 조회(없으면 0)", acc.ExpPermille(3, 1) > 0 && acc.ExpPermille(0, 1) == 0 && acc.ExpPermille(3, 0) == 0 && acc.MeritPermille(4, 6) > 0 && acc.MeritPermille(3, 6) == 0);
        uint carry = 0;
        Program.Check("장신구 데이터: 보너스 적용(100 +10% = 110, 나머지 0 / 0 은 0 / 보너스 없음은 그대로)",
            AccessoryData.Boost(100, 100, ref carry) == 110 && carry == 0 && AccessoryData.Boost(0, 500, ref carry) == 0 && AccessoryData.Boost(77, 0, ref carry) == 77 && carry == 0);
        carry = 0;
        uint sum = 0;
        for (int i = 0; i < 25; ++i) sum += AccessoryData.Boost(6, 80, ref carry);
        Program.Check("장신구 데이터: 작은 값도 나머지를 쌓아 합이 정확하다(경험치 6 의 +8% 를 25번 = 150 + 12 = 162, 나머지 0)", sum == 162 && carry == 0);
        carry = 0;
        uint first = AccessoryData.Boost(6, 80, ref carry), second = AccessoryData.Boost(6, 80, ref carry);
        Program.Check("장신구 데이터: 한 번에 0.48 은 정수로 못 주니 첫 번째는 6, 나머지는 480 으로 쌓인다", first == 6 && second == 6 && carry == 960);
        carry = 999;
        Program.Check("장신구 데이터: 보너스 적용은 uint 를 넘지 않는다", AccessoryData.Boost(uint.MaxValue, 1000, ref carry) == uint.MaxValue);

        AccessoryDropData d = GameDataLoader.LoadAccessoryDrops(dir, monsters, acc)!;
        Program.Check("장신구 드롭 데이터: DropGroup.json 의 장신구 행을 읽는다", d != null && d.Count > 0);
        if (d != null)
        {
            IReadOnlyList<AccessoryDropRow>? small = d.Find(1), boss = d.Find(122);
            uint maxSmall = 0, maxBoss = 0;
            bool inRange = small != null && boss != null;
            if (small != null) foreach (AccessoryDropRow r in small) { maxSmall = Math.Max(maxSmall, r.Tier); inRange &= r.ChancePermille >= 1 && r.ChancePermille <= 1000 && r.Kind == AccessoryDropRow.AnyKind; }
            if (boss != null) foreach (AccessoryDropRow r in boss) maxBoss = Math.Max(maxBoss, r.Tier);
            Program.Check("장신구 드롭 데이터: 약한 몬스터는 낮은 단계, 마지막 보스는 높은 단계(확률 1..1000)", inRange && maxSmall <= 2 && maxBoss == 6);
        }

        AccessoryDropData td = new AccessoryDropData();
        Program.Check("장신구 드롭 데이터: 범위를 벗어난 행은 거절(몬스터 0, 종류 6, 단계 0/7, 확률 0/1001)",
            !td.Add(new AccessoryDropRow { MonsterId = 0, Kind = 0, Tier = 1, ChancePermille = 10 }) && !td.Add(new AccessoryDropRow { MonsterId = 1, Kind = 6, Tier = 1, ChancePermille = 10 })
            && !td.Add(new AccessoryDropRow { MonsterId = 1, Kind = 0, Tier = 0, ChancePermille = 10 }) && !td.Add(new AccessoryDropRow { MonsterId = 1, Kind = 0, Tier = 7, ChancePermille = 10 })
            && !td.Add(new AccessoryDropRow { MonsterId = 1, Kind = 0, Tier = 1, ChancePermille = 0 }) && !td.Add(new AccessoryDropRow { MonsterId = 1, Kind = 0, Tier = 1, ChancePermille = 1001 }) && td.Count == 0);
        Program.Check("장신구 드롭 데이터: 종류 0~5 와 AnyKind(255)는 받는다", td.Add(new AccessoryDropRow { MonsterId = 1, Kind = 5, Tier = 6, ChancePermille = 1 }) && td.Add(new AccessoryDropRow { MonsterId = 1, Kind = AccessoryDropRow.AnyKind, Tier = 1, ChancePermille = 1000 }) && td.Count == 2);
        AccessoryDropData unknown = new AccessoryDropData();
        unknown.Add(new AccessoryDropRow { MonsterId = 999999, Kind = 0, Tier = 1, ChancePermille = 10 });
        Program.Check("장신구 드롭 데이터: 없는 몬스터는 검증 실패", !unknown.Validate(monsters, acc, out string e1) && e1.Contains("999999"));
        AccessoryDropData notIn = new AccessoryDropData();
        notIn.Add(new AccessoryDropRow { MonsterId = 1, Kind = 5, Tier = 1, ChancePermille = 10 });
        AccessoryData noAnklet = WithoutKind(acc, 5);
        Program.Check("장신구 드롭 데이터: Accessory 표에 없는 칸은 검증 실패, 표가 꺼져 있으면 칸 검사를 하지 않는다", notIn.Validate(monsters, acc, out _) && !notIn.Validate(monsters, noAnklet, out _) && notIn.Validate(monsters, new AccessoryData(), out _));

        string empty = Path.Combine(Path.GetTempPath(), "accessory_missing_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            AccessoryData? off = GameDataLoader.LoadAccessories(empty);
            Program.Check("장신구 데이터: 파일이 없으면 장신구 기능이 꺼진 빈 표", off != null && !off.Enabled && off.Count == 0);
            AccessoryDropData? noDrop = GameDataLoader.LoadAccessoryDrops(empty, monsters, off!);
            Program.Check("장신구 드롭 데이터: 파일이 없으면 떨어뜨리지 않는 빈 표", noDrop != null && noDrop.Count == 0 && noDrop.Find(1) == null);
            File.WriteAllText(Path.Combine(empty, "Accessory.json"), "{\"Accessory\":[{\"Kind\":0,\"Tier\":9,\"Name\":\"x\",\"AttackPermille\":5}]}");
            Program.Check("장신구 데이터: 값이 틀린 파일은 거절(구동 중단)", GameDataLoader.LoadAccessories(empty) == null);
            File.WriteAllText(Path.Combine(empty, "Accessory.json"), "{\"Accessory\":[]}");
            Program.Check("장신구 데이터: 행이 없는 파일은 기능 꺼짐", GameDataLoader.LoadAccessories(empty) is { Enabled: false });
            File.WriteAllText(Path.Combine(empty, "DropGroup.json"), "{\"DropGroup\":[{\"GroupId\":1,\"Kind\":4,\"RefId\":0,\"Tier\":9,\"ChancePermille\":5,\"MinCount\":1,\"MaxCount\":1,\"Rolls\":1}]}");
            Program.Check("장신구 드롭 데이터: 값이 틀린 파일은 거절", GameDataLoader.LoadAccessoryDrops(empty, monsters, acc) == null);
        }
        finally { Directory.Delete(empty, true); }
    }

    private static ulong CombatUntil(ZonePlayer p) => (ulong)typeof(ZonePlayer).GetProperty("CombatUntilMs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(p)!;

    private static byte[] WearReq(byte kind, byte tier) => Bytes(new ZcAccessoryWearReq { Kind = kind, Tier = tier }, ZcAccessoryWearReq.Size);

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("장신구 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        EquipData? equips = GameDataLoader.LoadEquips(data);
        AccessoryData? acc = GameDataLoader.LoadAccessories(data);
        RankData? ranks = levels == null ? null : GameDataLoader.LoadRanks(data, levels);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null || equips == null || acc == null || ranks == null) { Program.Check("장신구 존: 데이터 로드", false); return; }
        MonsterTemplate? tmpl = monsters.FindMonster(1);
        if (tmpl == null) { Program.Check("장신구 존: 몬스터 1", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.Equips = equips;
        zone.Accessories = acc;
        zone.Ranks = ranks;

        const ulong S = 9801, C = 990801;
        zone.HandleCharName(C, "장신구");
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 20 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        MethodInfo died = typeof(BattleZone).GetMethod("OnEntityDied", BindingFlags.NonPublic | BindingFlags.Instance)!;
        MethodInfo damaged = typeof(BattleZone).GetMethod("OnEntityDamaged", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo nowField = typeof(Zone).GetField("_nowMs", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ulong serial = 0x8000000000000200UL;
        void Kill(ZoneEntity? killer) => died.Invoke(zone, new object?[] { new Monster(++serial, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f), killer });
        void Hit() => damaged.Invoke(zone, new object?[] { null, p, 1 });
        void SetNow(long ms) => nowField.SetValue(zone, ms);

        Program.Check("장신구 존: 입장하면 장신구 현황(2081)을 한 번 받는다(아무것도 없음)", link.Count(S, AccessoryPacketType.Notify) == 1 && p.AccKind == 0 && p.AccTier == 0 && p.AccOwned[0] == 0);

        // 드롭: 반지 3단계(반드시) -> 갖게 되지만 끼지는 않는다. 현황이 획득 통지보다 먼저 가고 바로 저장한다.
        AccessoryDropData drops = new AccessoryDropData();
        drops.Add(new AccessoryDropRow { MonsterId = 1, Kind = 0, Tier = 3, ChancePermille = 1000 });
        zone.AccessoryDrops = drops;
        int notifies = link.Count(S, AccessoryPacketType.Notify), gains = link.Count(S, AccessoryPacketType.GainNotify);
        Kill(null);
        Program.Check("장신구 존: 처치자가 플레이어가 아니면 주지 않는다", p.AccOwned[0] == 0 && link.Count(S, AccessoryPacketType.GainNotify) == gains);
        Kill(p);
        Program.Check("장신구 존: 처치하면 반지 3단계를 갖게 된다(끼지는 않는다)", p.AccOwned[0] == (1 << 3) && p.AccTier == 0);
        Program.Check("장신구 존: 현황 1번 + 획득 통지 1번(종류 0, 단계 3), 현황이 먼저", link.Count(S, AccessoryPacketType.Notify) == notifies + 1 && link.Count(S, AccessoryPacketType.GainNotify) == gains + 1
            && link.LastGain(S) is ZcAccessoryGainNotify g && g.Kind == 0 && g.Tier == 3 && link.IndexOfLast(S, AccessoryPacketType.Notify) < link.IndexOfLast(S, AccessoryPacketType.GainNotify));
        Program.Check("장신구 존: 바로 Gateway 로 저장한다(Interim, 갖고 있는 단계 포함)", link.LastSave(C, out ZoneStateSave sv) && sv.State.Interim && sv.State.AccOwned[0] == (1 << 3) && sv.State.AccTier == 0);
        Kill(p);
        Program.Check("장신구 존: 이미 갖고 있는 종류/단계는 또 나오지 않는다(통지도 없다)", p.AccOwned[0] == (1 << 3) && link.Count(S, AccessoryPacketType.GainNotify) == gains + 1 && link.Count(S, AccessoryPacketType.Notify) == notifies + 1);

        // AnyKind: 표에 있는 종류(0~5) 중 아직 갖지 않은 종류만 나오고, 다 갖고 나면 더 나오지 않는다.
        AccessoryDropData any = new AccessoryDropData();
        any.Add(new AccessoryDropRow { MonsterId = 1, Kind = AccessoryDropRow.AnyKind, Tier = 2, ChancePermille = 1000 });
        zone.AccessoryDrops = any;
        HashSet<int> seen = new HashSet<int>();
        for (int i = 0; i < 6; ++i)
        {
            Kill(p);
            if (link.LastGain(S) is ZcAccessoryGainNotify ag) seen.Add(ag.Kind);
        }
        bool all = true;
        for (int k = 0; k < 6; ++k) all &= (p.AccOwned[k] & (1 << 2)) != 0;
        Program.Check("장신구 존: AnyKind 는 6번 잡으면 6종을 하나씩 모두 얻는다(겹치지 않는다)", all && seen.Count == 6);
        int before = link.Count(S, AccessoryPacketType.GainNotify);
        Kill(p);
        Program.Check("장신구 존: 그 단계를 모든 종류에서 갖고 있으면 더 나오지 않는다", link.Count(S, AccessoryPacketType.GainNotify) == before);

        zone.AccessoryDrops = new AccessoryDropData();
        int g1 = link.Count(S, AccessoryPacketType.GainNotify);
        Kill(p);
        Program.Check("장신구 존: 드롭표가 비어 있으면 아무것도 주지 않는다", link.Count(S, AccessoryPacketType.GainNotify) == g1);

        // 장착 요청
        zone.HandleClientPacket(S, WearReq(0, 7));
        Program.Check("장신구 장착: 단계 범위 밖은 Unknown", link.LastWear(S) is ZcAccessoryWearRes w0 && w0.Result == (byte)AccessoryWearResult.Unknown && p.AccTier == 0);
        zone.HandleClientPacket(S, WearReq(9, 1));
        Program.Check("장신구 장착: 없는 종류는 Unknown", link.LastWear(S) is ZcAccessoryWearRes w1 && w1.Result == (byte)AccessoryWearResult.Unknown);
        zone.HandleClientPacket(S, WearReq(0, 0));
        Program.Check("장신구 장착: 단계 0(벗기)은 지원하지 않는다(Unknown)", link.LastWear(S) is ZcAccessoryWearRes w1b && w1b.Result == (byte)AccessoryWearResult.Unknown);
        zone.HandleClientPacket(S, WearReq(0, 5));
        Program.Check("장신구 장착: 갖고 있지 않은 단계는 NotOwned(아무것도 바뀌지 않는다)", link.LastWear(S) is ZcAccessoryWearRes w2 && w2.Result == (byte)AccessoryWearResult.NotOwned && p.AccTier == 0);
        AccessoryData fullTable = zone.Accessories;
        zone.Accessories = WithoutKind(fullTable, 5);
        zone.HandleClientPacket(S, WearReq(5, 1));
        Program.Check("장신구 장착: 표에 없는 칸은 Unknown", link.LastWear(S) is ZcAccessoryWearRes w2b && w2b.Result == (byte)AccessoryWearResult.Unknown);
        zone.Accessories = fullTable;


        CombatStats b0 = p.CombatStats;
        uint power0 = p.CombatPower;
        int notifyBefore = link.Count(S, AccessoryPacketType.Notify);
        zone.HandleClientPacket(S, WearReq(0, 3));
        AccessoryRow ring3 = acc.Find(0, 3)!;
        Program.Check("장신구 장착: 갖고 있는 반지 3단계는 낀다(Ok, 결과에 종류/단계)", link.LastWear(S) is ZcAccessoryWearRes w3 && w3.Result == (byte)AccessoryWearResult.Ok && w3.Kind == 0 && w3.Tier == 3 && p.AccKind == 0 && p.AccTier == 3);
        Program.Check("장신구 장착: 공격력과 전투력이 바로 오른다(정확히 천분율)", p.CombatStats.Attack == CombatStats.AddPermille(b0.Attack, ring3.AttackPermille) && p.CombatPower > power0);
        Program.Check("장신구 장착: 현황을 다시 알리고 바로 저장한다(낀 종류/단계 포함)", link.Count(S, AccessoryPacketType.Notify) == notifyBefore + 1 && link.LastSave(C, out ZoneStateSave s2) && s2.State.AccKind == 0 && s2.State.AccTier == 3);
        zone.HandleClientPacket(S, WearReq(0, 3));
        Program.Check("장신구 장착: 이미 끼고 있으면 AlreadyWorn(통지도 저장도 없다)", link.LastWear(S) is ZcAccessoryWearRes w4 && w4.Result == (byte)AccessoryWearResult.AlreadyWorn && link.Count(S, AccessoryPacketType.Notify) == notifyBefore + 1);

        // 전투 중에는 바꿀 수 없다: 맞거나 때린 뒤 CombatLockMs 동안.
        SetNow(10000);
        Program.Check("장신구 장착: 전투한 적이 없으면 바로 바꿀 수 있다", CombatUntil(p) == 0 || CombatUntil(p) <= 10000);
        Hit();
        Program.Check("장신구 전투 제한: 맞으면 전투 중이 된다(끝 시각 = 지금 + 제한 시간)", CombatUntil(p) == 10000 + AccessoryData.CombatLockMs);
        zone.HandleClientPacket(S, WearReq(2, 2));
        Program.Check("장신구 전투 제한: 전투 중에는 InCombat(낀 것도 현황도 그대로)", link.LastWear(S) is ZcAccessoryWearRes w5 && w5.Result == (byte)AccessoryWearResult.InCombat && p.AccKind == 0 && p.AccTier == 3 && link.Count(S, AccessoryPacketType.Notify) == notifyBefore + 1);
        SetNow(10000 + (long)AccessoryData.CombatLockMs - 1);
        zone.HandleClientPacket(S, WearReq(2, 2));
        Program.Check("장신구 전투 제한: 제한 시간 1ms 전까지는 여전히 InCombat", link.LastWear(S) is ZcAccessoryWearRes w6 && w6.Result == (byte)AccessoryWearResult.InCombat);
        SetNow(10000 + (long)AccessoryData.CombatLockMs);
        CombatStats bRing = p.CombatStats;
        uint powerRing = p.CombatPower;
        zone.HandleClientPacket(S, WearReq(2, 2));
        AccessoryRow ear2 = acc.Find(2, 2)!;
        Program.Check("장신구 전투 제한: 제한 시간이 지나면 바꿀 수 있다(귀걸이 2단계)", link.LastWear(S) is ZcAccessoryWearRes w7 && w7.Result == (byte)AccessoryWearResult.Ok && p.AccKind == 2 && p.AccTier == 2);
        Program.Check("장신구 장착: 바꿔 끼면 반지는 벗겨지고 그대로 갖고 있다(공격력은 원래대로)", p.CombatStats.Attack == b0.Attack && (p.AccOwned[0] & (1 << 3)) != 0 && (p.AccOwned[2] & (1 << 2)) != 0);
        Program.Check("장신구 장착: 귀걸이는 최대 MP 만 올린다(MP 만 바뀌어도 반영된다)", p.CombatStats.MaxMp == CombatStats.AddPermille(b0.MaxMp, ear2.MpPermille) && p.CombatStats.MaxMp > b0.MaxMp && p.CombatStats.Attack == b0.Attack && p.CombatStats.MaxHp == b0.MaxHp);

        // 때리면(공격자) 전투 중이 된다.
        SetNow(40000);
        damaged.Invoke(zone, new object?[] { p, new Monster(++serial, tmpl, null, new Vec2 { X = 500, Y = 500 }, 0.0f), 1 });
        Program.Check("장신구 전투 제한: 때려도 전투 중이 된다", CombatUntil(p) == 40000 + AccessoryData.CombatLockMs);
        SetNow(60000);

        // 부적(경험치)/징표(공적치)는 능력치와 전투력에 아무 영향이 없다.
        CombatStats bEar = p.CombatStats;
        uint powerEar = p.CombatPower;
        zone.HandleClientPacket(S, WearReq(3, 2));
        AccessoryRow charm2 = acc.Find(3, 2)!;
        Program.Check("부적 장착: 능력치와 전투력은 그대로(경험치 보너스만)", link.LastWear(S) is ZcAccessoryWearRes w8 && w8.Result == (byte)AccessoryWearResult.Ok
            && p.CombatStats.Attack == b0.Attack && p.CombatStats.MaxHp == b0.MaxHp && p.CombatStats.MaxMp == b0.MaxMp && p.CombatPower == power0 && p.CombatPower <= powerEar);

        // 경험치: 낀 부적이 처치 경험치에 곱해진다. 공적치는 원래 경험치로 계산한다.
        uint monsterExp = levels.ExpOf(1);
        zone.AccessoryDrops = new AccessoryDropData();
        uint exp0 = p.Exp, lv0 = p.Level;
        const int Kills = 25;
        for (int i = 0; i < Kills; ++i) Kill(p);
        ulong expectExp = (ulong)Kills * monsterExp + (ulong)Kills * monsterExp * charm2.ExpPermille / 1000;
        Program.Check("부적 경험치: 처치 경험치에 부적 보너스가 곱해진다(나머지를 쌓아 25번의 합이 정확하다, 레벨이 그대로일 때)", monsterExp > 0 && charm2.ExpPermille > 0 && p.Level == lv0 && p.Exp - exp0 == expectExp);
        Program.Check("부적 경험치: 보너스가 실제로 더 준다(부적 없이 받는 양보다 많다)", expectExp > (ulong)Kills * monsterExp);

        // 징표: 공적치 보너스
        zone.AccessoryDrops = new AccessoryDropData();
        AccessoryDropData sealDrop = new AccessoryDropData();
        sealDrop.Add(new AccessoryDropRow { MonsterId = 1, Kind = 4, Tier = 6, ChancePermille = 1000 });
        zone.AccessoryDrops = sealDrop;
        Kill(p);                                                                                  // 징표 6단계를 얻는다
        zone.AccessoryDrops = new AccessoryDropData();
        zone.HandleClientPacket(S, WearReq(4, 6));
        AccessoryRow seal6 = acc.Find(4, 6)!;
        uint merit0 = p.Merit, exp1 = p.Exp;
        uint baseMerit = ranks.MeritFor(monsterExp, false);
        for (int i = 0; i < Kills; ++i) Kill(p);
        ulong expectMerit = (ulong)Kills * baseMerit + (ulong)Kills * baseMerit * seal6.MeritPermille / 1000;
        Program.Check("징표 공적치: 처치 공적치에 징표 보너스가 곱해진다(나머지를 쌓아 25번의 합이 정확하다)", link.LastWear(S) is ZcAccessoryWearRes w9 && w9.Result == (byte)AccessoryWearResult.Ok && baseMerit > 0 && p.Merit - merit0 == expectMerit);
        Program.Check("징표 경험치: 징표는 경험치를 바꾸지 않는다(원래 경험치 그대로)", p.Level != lv0 || p.Exp - exp1 == (ulong)Kills * monsterExp);

        // 사망 중에는 바꿀 수 없다.
        // (사망 상태 만들기는 존 내부 전투가 필요해 입장 직후의 상태 검사만 한다.)

        // 표가 꺼져 있으면 아무것도 주지도 끼지도 않는다.
        zone.Accessories = new AccessoryData();
        AccessoryDropData force = new AccessoryDropData();
        force.Add(new AccessoryDropRow { MonsterId = 1, Kind = 0, Tier = 1, ChancePermille = 1000 });
        zone.AccessoryDrops = force;
        int g2 = link.Count(S, AccessoryPacketType.GainNotify);
        byte ownedBefore = p.AccOwned[0];
        Kill(p);
        zone.HandleClientPacket(S, WearReq(0, 3));
        Program.Check("장신구 존: 표가 꺼져 있으면 드롭도 장착도 없다(Unknown)", link.Count(S, AccessoryPacketType.GainNotify) == g2 && p.AccOwned[0] == ownedBefore && link.LastWear(S) is ZcAccessoryWearRes wa && wa.Result == (byte)AccessoryWearResult.Unknown);
        zone.Accessories = acc;
        zone.AccessoryDrops = new AccessoryDropData();

        // 복원: 낀 장신구는 갖고 있는 것만 인정하고, 표에 없는 칸/범위 밖은 벗는다(갖고 있는 것은 남는다).
        const ulong S2 = 9802, C2 = 990802;
        zone.HandleCharName(C2, "복원");
        PlayerState rs = new PlayerState { CharId = C2, HeroId = 1, Level = 20, AccKind = 0, AccTier = 3 };
        rs.AccOwned[0] = (1 << 3) | 0x01;                          // 0 번 비트는 버린다
        zone.HandleRestore(rs);
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer r2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("장신구 복원: 갖고 있는 장신구는 그대로 끼고, 0 번 비트는 버린다", r2.AccKind == 0 && r2.AccTier == 3 && r2.AccOwned[0] == (1 << 3));
        Program.Check("장신구 복원: 끼고 입장하면 능력치/전투력에 이미 반영돼 있다", r2.CombatStats.Attack == CombatStats.AddPermille(b0.Attack, ring3.AttackPermille) && r2.CombatPower > power0);

        const ulong S3 = 9803, C3 = 990803;
        zone.HandleCharName(C3, "미보유");
        PlayerState bad = new PlayerState { CharId = C3, HeroId = 1, Level = 20, AccKind = 1, AccTier = 4 };
        bad.AccOwned[1] = 1 << 2;                                  // 4단계는 없다
        zone.HandleRestore(bad);
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer r3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        Program.Check("장신구 복원: 갖고 있지 않은 단계를 낀 것으로 저장돼 있으면 벗긴다(갖고 있는 것은 남는다)", r3.AccTier == 0 && r3.AccKind == 0 && r3.AccOwned[1] == (1 << 2));

        const ulong S4 = 9804, C4 = 990804;
        zone.HandleCharName(C4, "발찌");
        PlayerState anklet = new PlayerState { CharId = C4, HeroId = 1, Level = 20, AccKind = 5, AccTier = 1 };
        anklet.AccOwned[5] = 1 << 1;
        AccessoryData fullForRestore = zone.Accessories;
        zone.Accessories = WithoutKind(fullForRestore, 5);          // 발찌가 표에서 빠진 서버
        zone.HandleRestore(anklet);
        zone.HandleEnter(S4, C4, 1);
        ZonePlayer r4 = (ZonePlayer)zone.FindEntityBase(C4)!;
        Program.Check("장신구 복원: 표에 없는 칸이 된 장신구는 벗는다(갖고 있는 것은 남는다)", r4.AccTier == 0 && r4.AccOwned[5] == (1 << 1) && MathF.Abs(r4.Speed - heroes.Resolve(1)!.Speed) < 0.001f);
        zone.Accessories = fullForRestore;

        const ulong S6 = 9806, C6 = 990806;
        zone.HandleCharName(C6, "발찌복원");
        PlayerState wornAnk = new PlayerState { CharId = C6, HeroId = 1, Level = 20, AccKind = 5, AccTier = 2 };
        wornAnk.AccOwned[5] = 1 << 2;
        zone.HandleRestore(wornAnk);
        zone.HandleEnter(S6, C6, 1);
        ZonePlayer r6 = (ZonePlayer)zone.FindEntityBase(C6)!;
        Program.Check("장신구 복원: 낀 발찌는 입장하자마자 이동 속도에 반영된다(+5%)", r6.AccKind == 5 && r6.AccTier == 2 && MathF.Abs(r6.Speed - heroes.Resolve(1)!.Speed * 1.05f) < 0.001f);
        // 발찌: 영웅 기본 속도에 이동 속도 보너스가 곱해지고, 단계가 오르거나 다른 장신구로 바꾸면 따라간다. 전투력(능력치)은 바뀌지 않는다.
        float heroSpeed = heroes.Resolve(1)!.Speed;
        r6.AccOwned[5] |= (byte)((1 << 3) | (1 << 6));
        r6.AccOwned[0] |= 1 << 3;
        CombatStats beforeAnk = r6.CombatStats;
        int stats0 = link.Count(S6, HeroStatsPacketType.Notify);
        zone.HandleClientPacket(S6, WearReq(5, 3));
        Program.Check("장신구 발찌: 단계를 바꿔 끼면 이동 속도가 +8%(희귀)가 되고 능력치는 그대로다", link.LastWear(S6) is ZcAccessoryWearRes wAnk && wAnk.Result == 0 && r6.AccKind == 5 && r6.AccTier == 3
            && MathF.Abs(r6.Speed - heroSpeed * 1.08f) < 0.001f && r6.CombatStats.Attack == beforeAnk.Attack && r6.CombatStats.MaxHp == beforeAnk.MaxHp && r6.CombatStats.Defense == beforeAnk.Defense);
        Program.Check("장신구 발찌: 바뀐 속도를 ZcHeroStatsNotify 로 본인에게 알린다", link.Count(S6, HeroStatsPacketType.Notify) == stats0 + 1 && link.LastHeroStats(S6) is ZcHeroStatsNotify hs && MathF.Abs(hs.Speed - heroSpeed * 1.08f) < 0.001f);
        zone.HandleClientPacket(S6, WearReq(5, 6));
        Program.Check("장신구 발찌: 신화는 +20%", MathF.Abs(r6.Speed - heroSpeed * 1.20f) < 0.001f);
        zone.HandleClientPacket(S6, WearReq(0, 3));
        Program.Check("장신구 발찌: 다른 장신구로 바꾸면 기본 속도로 돌아온다", r6.AccKind == 0 && MathF.Abs(r6.Speed - heroSpeed) < 0.001f);
        Program.Check("장신구 발찌: 발찌 최대 보너스(+20%)를 최고 속도에 넣은 서버 시작 검증(AOI 시야/몬스터)을 통과한다", zone.ValidateMonsters(out string valErr) && valErr.Length == 0);

        // 표가 꺼진 서버는 저장된 값을 건드리지 않고 그대로 들고 있다가 다시 저장한다.
        zone.Accessories = new AccessoryData();
        const ulong S5 = 9805, C5 = 990805;
        zone.HandleCharName(C5, "꺼짐");
        PlayerState keep = new PlayerState { CharId = C5, HeroId = 1, Level = 20, AccKind = 0, AccTier = 3 };
        keep.AccOwned[0] = 1 << 3;
        zone.HandleRestore(keep);
        zone.HandleEnter(S5, C5, 1);
        ZonePlayer r5 = (ZonePlayer)zone.FindEntityBase(C5)!;
        Program.Check("장신구 복원: 표가 꺼진 서버는 값을 그대로 들고 있는다(접속만 해서 지워지지 않는다), 능력치에는 들어가지 않는다", r5.AccKind == 0 && r5.AccTier == 3 && r5.AccOwned[0] == (1 << 3) && r5.CombatStats.Attack == b0.Attack);
        zone.Accessories = acc;
    }
}
