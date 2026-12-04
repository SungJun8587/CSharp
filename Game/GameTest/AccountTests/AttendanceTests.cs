// 출석 이벤트 시험: 패킷/규칙, 저장 상태 왕복, 데이터 검증, 존 연동(보상, 하루 한 번, 누적, 우편 넘침, 끝난 이벤트, 복원).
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

internal static class AttendanceTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcAttendanceRes LastRes(ulong sid)
        {
            ZcAttendanceRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == AttendancePacketType.Res)
                    ZcAttendanceRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcAttendanceNotify LastState(ulong sid)
        {
            ZcAttendanceNotify r = ZcAttendanceNotify.Create();
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == AttendancePacketType.StateNotify)
                    ZcAttendanceNotify.TryRead(s.Data, out r);
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Attendance.json"))) return p;
        }
        return null;
    }

    public static void Run()
    {
        Wire();
        State();
        Zone();
        Shared();
    }

    private static void Wire()
    {
        Program.Check("출석 패킷: 타입 번호 고정", AttendancePacketType.StateReq == 2091 && AttendancePacketType.StateNotify == 2092 && AttendancePacketType.Req == 2093 && AttendancePacketType.Res == 2094);
        Program.Check("출석 코드: 값 고정", (int)AttendanceResult.Ok == 0 && (int)AttendanceResult.Unknown == 1 && (int)AttendanceResult.Dead == 2 && (int)AttendanceResult.AlreadyToday == 3 && (int)AttendanceResult.Finished == 4 && (int)AttendanceResult.MailFull == 5);
        byte[] q = new byte[ZcAttendanceReq.Size];
        new ZcAttendanceReq { EventId = 3 }.Write(q);
        Program.Check("출석 패킷: 요청 왕복", ZcAttendanceReq.TryRead(q, out ZcAttendanceReq rq) && rq.EventId == 3 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(2)) == 2093);
        byte[] r = new byte[ZcAttendanceRes.Size];
        new ZcAttendanceRes { Result = 5, Mailed = 1, EventId = 2, Advanced = 3 }.Write(r);
        Program.Check("출석 패킷: 결과 왕복", ZcAttendanceRes.TryRead(r, out ZcAttendanceRes rs) && rs.Result == 5 && rs.Mailed == 1 && rs.EventId == 2 && rs.Advanced == 3);
        ZcAttendanceNotify n = ZcAttendanceNotify.Create();
        n.Today = 20000; n.Count = 2;
        n.EventIds[0] = 1; n.DaysDone[0] = 4; n.LastDays[0] = 19999;
        n.EventIds[1] = 3; n.DaysDone[1] = 30; n.LastDays[1] = 20000;
        byte[] nb = new byte[ZcAttendanceNotify.Size];
        n.Write(nb);
        Program.Check("출석 패킷: 현황 왕복", ZcAttendanceNotify.TryRead(nb, out ZcAttendanceNotify g) && g.Count == 2 && g.Today == 20000 && g.EventIds[1] == 3 && g.DaysDone[1] == 30 && g.LastDays[0] == 19999);
        Program.Check("출석 규칙: 하루 한 번, 끝나면 못 한다", AttendanceRules.CanCheckIn(0, 0, 7, 100) && !AttendanceRules.CanCheckIn(3, 100, 7, 100) && AttendanceRules.CanCheckIn(3, 90, 7, 100) && !AttendanceRules.CanCheckIn(7, 90, 7, 100));
    }

    private static void State()
    {
        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12 };
        st.Attendance.Add(new AttendanceRecord(1, 4, 20001));
        st.Attendance.Add(new AttendanceRecord(3, 30, 19990));
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("출석 저장: 와이어 왕복", ok && got.State.Attendance.Count == 2 && got.State.Attendance[0].EventId == 1 && got.State.Attendance[0].DaysDone == 4 && got.State.Attendance[0].LastDay == 20001 && got.State.Attendance[1].DaysDone == 30);
        PlayerState copy = PlayerStateCopy.Clone(st);
        ulong[] a = PlayerStateFingerprint.Compute(st);
        Program.Check("출석 저장: 복사본이 깊은 복사이고 지문이 같다", copy.Attendance.Count == 2 && !ReferenceEquals(copy.Attendance, st.Attendance) && PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Attendance] == a[PlayerStateFingerprint.Attendance]);
        copy.Attendance[0] = new AttendanceRecord(1, 5, 20002);
        Program.Check("출석 저장: 기록이 바뀌면 출석 구역 지문이 달라진다", PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Attendance] != a[PlayerStateFingerprint.Attendance]);
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("출석 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        AttendanceData? att = currencies == null || cons == null ? null : GameDataLoader.LoadAttendance(data, currencies, cons);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null || att == null)
        {
            Program.Check("출석 존: 데이터 로드", false);
            return;
        }
        Program.Check("출석 데이터: 7/15/30일과 복귀 7일/성장 15일 다섯 이벤트, 모든 날에 보상이 있다(검증 통과)", att.Count == 5 && att.Find(1)!.Days == 7 && att.Find(2)!.Days == 15 && att.Find(3)!.Days == 30 && att.Find(4)!.Days == 7 && att.Find(5)!.Days == 15);
        bool redOk = true;
        foreach (AttendanceData.Event e in att.Events)
            foreach (AttendanceData.Reward rw in e.Rewards)
                if (rw.CurrencyId == 3 && rw.Count > 50) redOk = false;
        Program.Check("출석 데이터: 레드 다이아 보상은 한 번에 50 이하", redOk);

        AttendanceData bad = new AttendanceData();
        AttendanceData.Event be = new AttendanceData.Event { Id = 1, Name = "x", Days = 2 };
        be.Rewards.Add(new AttendanceData.Reward { Day = 1, CurrencyId = 1, Count = 1 });
        bad.Add(be);
        Program.Check("출석 검증: 보상이 없는 날이 있으면 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, out _));
        be.Rewards.Add(new AttendanceData.Reward { Day = 2, CurrencyId = 2, Count = 1 });
        Program.Check("출석 검증: 유료 재화 보상은 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, out _));
        be.Rewards[1].CurrencyId = 1;
        Program.Check("출석 검증: 올바른 표는 통과", bad.Validate(currencies, cons, GameConsts.MaxItemStack, out _));

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        zone.GuardEnabled = false;
        zone.Attendance = att;
        zone.AutoCheckIn = false;          // 아래는 요청으로 하는 출석 규칙을 본다. 입장 때 자동 출석은 맨 끝에서 따로 본다.
        long day = 20000;
        zone.UnixSeconds = () => day * 86400 - 9 * 3600 + 3600;      // KST 해당 일 번호의 01:00
        void Check(ulong sid, uint eventId)
        {
            byte[] b = new byte[ZcAttendanceReq.Size];
            new ZcAttendanceReq { EventId = eventId }.Write(b);
            zone.HandleClientPacket(sid, b);
        }

        const ulong S = 9501, C = 990701;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 12 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        Program.Check("출석 존: 입장 때 출석 현황(오늘 번호, 기록 없음)이 온다", link.LastState(S).Today == (uint)day && link.LastState(S).Count == 0);

        uint gold0 = p.Wallet.TryGetValue(1, out uint g0) ? g0 : 0;
        Check(S, 1);
        ZcAttendanceRes r = link.LastRes(S);
        Program.Check("출석 존: 7일 이벤트 1일째는 골드 1000", r.Result == 0 && r.Advanced == 1 && r.Mailed == 0 && p.Wallet[1] - gold0 == 1000 && link.LastState(S).Count == 1 && link.LastState(S).DaysDone[0] == 1);
        Check(S, 1);
        Program.Check("출석 존: 같은 날 다시 하면 거부(보상 그대로)", link.LastRes(S).Result == (byte)AttendanceResult.AlreadyToday && p.Wallet[1] - gold0 == 1000);
        Check(S, 99);
        Program.Check("출석 존: 없는 이벤트는 Unknown", link.LastRes(S).Result == (byte)AttendanceResult.Unknown);

        day += 3;      // 이틀 빠져도 누적 일수는 그대로 이어진다
        Check(S, 1);
        Program.Check("출석 존: 빠진 날이 있어도 2일째로 이어지고 물약 10개를 받는다", link.LastRes(S).Result == 0 && p.Inventory.GetCount(1001) == 10 && link.LastState(S).DaysDone[0] == 2 && link.LastState(S).LastDays[0] == (uint)day);

        day += 1;
        Check(S, 0);
        r = link.LastRes(S);
        ZcAttendanceNotify ns = link.LastState(S);
        Program.Check("출석 존: 0 은 이벤트 전부에 한 번에 출석한다(1번 7일 3일째, 나머지 네 이벤트는 1일째)", r.Result == 0 && r.Advanced == 5 && ns.Count == 5 && ns.DaysDone[0] == 3 && ns.DaysDone[1] == 1 && ns.DaysDone[2] == 1 && ns.DaysDone[3] == 1 && ns.DaysDone[4] == 1);
        Check(S, 0);
        Program.Check("출석 존: 전부 요청도 오늘 할 것이 없으면 AlreadyToday", link.LastRes(S).Result == (byte)AttendanceResult.AlreadyToday);

        // 저장 상태에 담기고 복원된다.
        PlayerState snap = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p })!;
        Program.Check("출석 존: 스냅샷에 기록이 담긴다", snap.Attendance.Count == 5 && snap.Attendance[0].DaysDone == 3);
        const ulong S2 = 9502, C2 = 990702;
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 12, Attendance = { new AttendanceRecord(1, 6, (uint)day - 1), new AttendanceRecord(77, 5, 1) } });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("출석 존: 복원하면 기록이 돌아오고 표에 없는 이벤트 기록은 버린다", p2.Attendance.Count == 1 && p2.Attendance[0].DaysDone == 6 && link.LastState(S2).Count == 1);
        long bag = p2.Wallet.TryGetValue(3, out uint rd0) ? rd0 : 0;
        Check(S2, 1);
        Program.Check("출석 존: 7일째(마지막 날)에 레드 다이아 10 과 골드 5000", link.LastRes(S2).Result == 0 && p2.Wallet[3] - bag == 10 && p2.Attendance[0].DaysDone == 7);
        day += 1;
        Check(S2, 1);
        Program.Check("출석 존: 모든 날을 받은 이벤트는 Finished", link.LastRes(S2).Result == (byte)AttendanceResult.Finished);

        // 가방이 가득하면 아이템 보상은 우편으로 간다.
        const ulong S3 = 9503, C3 = 990703;
        PlayerState st3 = new PlayerState { CharId = C3, HeroId = 1, Level = 12 };
        for (uint i = 0; i < 24; ++i)
            st3.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        st3.Attendance.Add(new AttendanceRecord(4, 1, (uint)day - 1));          // 4번 이벤트 2일째 보상은 고급 체력 물약(가방 칸을 쓴다)
        zone.HandleRestore(st3);
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        Check(S3, 4);
        Program.Check("출석 존: 가방이 가득하면 칸을 쓰는 보상은 우편으로 가고 출석은 올라간다", link.LastRes(S3).Result == 0 && link.LastRes(S3).Mailed == 1 && p3.Mails.Count == 1 && p3.Inventory.GetCount(1003) == 0 && p3.Attendance[0].DaysDone == 2);

        // 일반 물약은 칸을 쓰지 않으니 가방이 가득해도 바로 받는다(우편으로 가지 않는다).
        const ulong S3b = 9513, C3b = 990713;
        PlayerState st3b = new PlayerState { CharId = C3b, HeroId = 1, Level = 12 };
        for (uint i = 0; i < 24; ++i)
            st3b.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        st3b.Attendance.Add(new AttendanceRecord(1, 1, (uint)day - 1));
        zone.HandleRestore(st3b);
        zone.HandleEnter(S3b, C3b, 1);
        ZonePlayer p3b = (ZonePlayer)zone.FindEntityBase(C3b)!;
        Check(S3b, 1);
        Program.Check("출석 존: 가방이 가득해도 일반 물약 보상은 바로 받는다(칸 없음)", link.LastRes(S3b).Result == 0 && link.LastRes(S3b).Mailed == 0 && p3b.Mails.Count == 0 && p3b.Inventory.GetCount(1001) == 10 && p3b.Inventory.SlotCount == 24);

        // 우편함도 가득이면 아무것도 바뀌지 않는다.
        const ulong S4 = 9504, C4 = 990704;
        PlayerState st4 = new PlayerState { CharId = C4, HeroId = 1, Level = 12 };
        for (uint i = 0; i < 24; ++i)
            st4.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        st4.Attendance.Add(new AttendanceRecord(4, 1, (uint)day - 1));
        for (int i = 0; i < PlayerState.MaxMails; ++i)
            st4.Mails.Add(new MailRecord { MailId = (uint)(i + 1), Kind = MailKind.Item, ExpireAt = 0 });
        zone.HandleRestore(st4);
        zone.HandleEnter(S4, C4, 1);
        ZonePlayer p4 = (ZonePlayer)zone.FindEntityBase(C4)!;
        Check(S4, 4);
        Program.Check("출석 존: 우편함도 가득이면 MailFull 이고 출석이 올라가지 않는다", link.LastRes(S4).Result == (byte)AttendanceResult.MailFull && p4.Attendance[0].DaysDone == 1 && p4.Mails.Count == PlayerState.MaxMails);

        // 출석 표가 없는 서버는 저장된 기록을 지우지 않고 그대로 돌려준다.
        using BattleZone bare = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        bare.GuardEnabled = false;
        bare.UnixSeconds = zone.UnixSeconds;
        const ulong S5 = 9505, C5 = 990705;
        bare.HandleRestore(new PlayerState { CharId = C5, HeroId = 1, Level = 12, Attendance = { new AttendanceRecord(1, 3, 20001), new AttendanceRecord(77, 5, 1) } });
        bare.HandleEnter(S5, C5, 1);
        ZonePlayer p5 = (ZonePlayer)bare.FindEntityBase(C5)!;
        PlayerState snap5 = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(bare, new object[] { p5 })!;
        Program.Check("출석 존: 표가 없는 서버는 기록을 그대로 돌려준다(진행이 지워지지 않는다)", snap5.Attendance.Count == 2 && snap5.Attendance[0].DaysDone == 3 && snap5.Attendance[1].EventId == 77);

        // 그날 첫 접속이면 입장 때 오늘 할 수 있는 출석을 자동으로 한다(다시 입장하거나 요청해도 오늘은 더 없다).
        using BattleZone auto = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        auto.GuardEnabled = false;
        auto.Attendance = att;
        auto.UnixSeconds = zone.UnixSeconds;
        const ulong S6 = 9506, C6 = 990706;
        auto.HandleRestore(new PlayerState { CharId = C6, HeroId = 1, Level = 12 });
        auto.HandleEnter(S6, C6, 1);
        ZonePlayer p6 = (ZonePlayer)auto.FindEntityBase(C6)!;
        ZcAttendanceNotify ns6 = link.LastState(S6);
        Program.Check("출석 자동: 첫 접속이면 입장 때 이벤트 전부에 출석하고 결과가 온다", link.LastRes(S6).Result == 0 && link.LastRes(S6).Advanced == 5 && ns6.Count == 5 && ns6.DaysDone[0] == 1 && p6.Wallet[1] >= 1000);
        byte[] again = new byte[ZcAttendanceReq.Size];
        new ZcAttendanceReq { EventId = 0 }.Write(again);
        auto.HandleClientPacket(S6, again);
        Program.Check("출석 자동: 같은 날 직접 요청하면 이미 출석(두 번 받지 않는다)", link.LastRes(S6).Result == (byte)AttendanceResult.AlreadyToday && p6.Attendance[0].DaysDone == 1);
        PlayerState snap6 = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(auto, new object[] { p6 })!;
        const ulong S7 = 9507, C7 = 990707;
        snap6.CharId = C7;
        auto.HandleRestore(snap6);            // 같은 날의 기록을 가지고 다시 입장(존 이동/재접속): 자동 출석이 또 일어나지 않는다
        auto.HandleEnter(S7, C7, 1);
        ZonePlayer p7 = (ZonePlayer)auto.FindEntityBase(C7)!;
        Program.Check("출석 자동: 이미 출석한 기록으로 오늘 다시 들어오면 자동 출석이 없다", p7.Attendance.Count == 5 && p7.Attendance[0].DaysDone == 1 && link.LastRes(S7).Advanced == 0 && link.LastRes(S7).Result == 0 && link.LastRes(S7).EventId == 0);

        AttendanceData over = new AttendanceData();
        AttendanceData.Event oe = new AttendanceData.Event { Id = 1, Name = "x", Days = 1 };
        oe.Rewards.Add(new AttendanceData.Reward { Day = 1, ItemId = 1001, Count = 6000 });
        oe.Rewards.Add(new AttendanceData.Reward { Day = 1, ItemId = 1001, Count = 6000 });
        over.Add(oe);
        Program.Check("출석 검증: 같은 날 같은 아이템 합이 가방 상한을 넘으면 실패", !over.Validate(currencies, cons, GameConsts.MaxItemStack, out _));
    }

    /// <summary>퀘스트/출석/패키지/가방이 같이 쓰는 규칙: 표가 없는 서버의 기록 보존, 보상 합계 검증, 장비 보상 참조 검증, 가방 한 종류 확인.</summary>
    private static void Shared()
    {
        string? data = FindData();
        if (data == null) { Program.Check("공용 규칙: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null) { Program.Check("공용 규칙: 데이터 로드", false); return; }

        // 패키지 표가 없는 서버는 산 패키지 기록을 지우지 않는다.
        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, new ShopData());
        zone.GuardEnabled = false;
        zone.UnixSeconds = () => 20000L * 86400;
        const ulong S = 9601, C = 990801;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 12, Packages = { new PackageRecord(2, 0b1011) } });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        PlayerState snap = (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p })!;
        Program.Check("공용 규칙: 패키지 표가 없는 서버는 산 패키지 기록을 그대로 돌려준다", snap.Packages.Count == 1 && snap.Packages[0].PackageId == 2 && snap.Packages[0].ClaimedMask == 0b1011);

        // 퀘스트 보상 검증: 같은 아이템 줄의 합, 장비 보상 참조
        QuestData MakeQuest(params uint[] itemCounts)
        {
            QuestData d = new QuestData();
            QuestData.Quest q = new QuestData.Quest { Id = 1, Category = QuestData.CategoryMain, Name = "x", Summary = "y" };
            q.Objectives.Add(new QuestData.Objective { No = 1, Kind = QuestData.Kind.Kill, Count = 1, Text = "t" });
            uint no = 1;
            foreach (uint c in itemCounts)
                q.Rewards.Add(new QuestData.Reward { No = no++, ItemId = 1001, Count = c });
            d.Add(q);
            return d;
        }
        QuestRefs refs = new QuestRefs();
        Program.Check("공용 규칙: 퀘스트 같은 아이템 보상 합이 상한 이하면 통과", MakeQuest(6000, 3999).Validate(refs, currencies, cons, GameConsts.MaxItemStack, out _));
        Program.Check("공용 규칙: 퀘스트 같은 아이템 보상 합이 상한을 넘으면 실패", !MakeQuest(6000, 6000).Validate(refs, currencies, cons, GameConsts.MaxItemStack, out _));
        QuestData eq = MakeQuest();
        eq.Find(1)!.Rewards.Add(new QuestData.Reward { No = 1, EquipSlot = 0, EquipTier = 1, Count = 1 });
        Program.Check("공용 규칙: 장비 표가 줄 수 없는 장비 보상은 실패, 줄 수 있으면 통과", eq.Validate(refs, currencies, cons, GameConsts.MaxItemStack, out _)
            && !eq.Validate(new QuestRefs { HasEquip = (a, b) => false }, currencies, cons, GameConsts.MaxItemStack, out _));

        // 가방: 한 종류 확인(합치는 표 없이)과 여러 종류 확인이 같은 답을 낸다.
        Inventory inv = new Inventory { Capacity = 2 };
        inv.TryAdd(1001, 9990, out _);
        inv.TryAdd(1002, 1, out _);
        KeyValuePair<uint, uint>[] one(uint id, uint n) => new[] { new KeyValuePair<uint, uint>(id, n) };
        Program.Check("공용 규칙: 우편 수령 가능 모양 — 같은 아이템 합이 상한을 넘거나 0 이 있으면 불가", Inventory.Claimable(one(1001, GameConsts.MaxItemStack))
            && !Inventory.Claimable(new[] { new KeyValuePair<uint, uint>(1001, 6000), new KeyValuePair<uint, uint>(1001, 6000) })
            && !Inventory.Claimable(one(1001, 0)) && Inventory.Claimable(new[] { new KeyValuePair<uint, uint>(1001, 5000), new KeyValuePair<uint, uint>(1002, 5000) }));
        Program.Check("Empty reward succeeds", inv.TryAddAll(Array.Empty<KeyValuePair<uint, uint>>()));
        Program.Check("Duplicate stack overflow is atomic", !inv.TryAddAll(new[] { new KeyValuePair<uint, uint>(1001, 5), new KeyValuePair<uint, uint>(1001, 5) }) && inv.GetCount(1001) == 9990);
        Program.Check("Mixed invalid reward is atomic", !inv.TryAddAll(new[] { new KeyValuePair<uint, uint>(1002, 2), new KeyValuePair<uint, uint>(0, 1) }) && inv.GetCount(1002) == 1);
        Program.Check("공용 규칙: 한 종류 확인 — 상한/칸 수/0 개 판정", inv.CanAddAll(one(1001, 9)) && !inv.CanAddAll(one(1001, 10)) && !inv.CanAddAll(one(1003, 1)) && !inv.CanAddAll(one(1001, 0)) && inv.CanAddAll(one(1002, 5)));
    }
}
