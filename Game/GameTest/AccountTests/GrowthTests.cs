// 성장 이벤트 시험: 패킷/규칙, 저장 상태 왕복, 데이터 검증, 존 연동(시작일/접속일, 목표별 받기, 우편 넘침, 기간 종료(소급 없음), 복원, 표 없는 서버).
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

internal static class GrowthTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcGrowthRes LastRes(ulong sid)
        {
            ZcGrowthRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == GrowthPacketType.Res)
                    ZcGrowthRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcGrowthNotify LastState(ulong sid)
        {
            ZcGrowthNotify r = ZcGrowthNotify.Create();
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == GrowthPacketType.StateNotify)
                    ZcGrowthNotify.TryRead(s.Data, out r);
            return r;
        }
        public int Count(ulong sid, ushort type)
        {
            int n = 0;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == type) ++n;
            return n;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Growth.json"))) return p;
        }
        return null;
    }

    public static void Run()
    {
        Wire();
        State();
        Zone();
    }

    private static void Wire()
    {
        Program.Check("성장 패킷: 타입 번호 고정", GrowthPacketType.StateReq == 2099 && GrowthPacketType.StateNotify == 2100 && GrowthPacketType.Req == 2101 && GrowthPacketType.Res == 2102);
        Program.Check("성장 코드: 값 고정", (int)GrowthResult.Ok == 0 && (int)GrowthResult.Unknown == 1 && (int)GrowthResult.Dead == 2 && (int)GrowthResult.BadReward == 3 && (int)GrowthResult.AlreadyClaimed == 4 && (int)GrowthResult.NotYet == 5 && (int)GrowthResult.Closed == 6 && (int)GrowthResult.Nothing == 7 && (int)GrowthResult.MailFull == 8);
        byte[] q = new byte[ZcGrowthReq.Size];
        new ZcGrowthReq { EventId = 2, No = 5 }.Write(q);
        Program.Check("성장 패킷: 요청 왕복", ZcGrowthReq.TryRead(q, out ZcGrowthReq rq) && rq.EventId == 2 && rq.No == 5 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(2)) == 2101);
        byte[] r = new byte[ZcGrowthRes.Size];
        new ZcGrowthRes { Result = 8, Mailed = 1, EventId = 2, Granted = 3 }.Write(r);
        Program.Check("성장 패킷: 결과 왕복", ZcGrowthRes.TryRead(r, out ZcGrowthRes rs) && rs.Result == 8 && rs.Mailed == 1 && rs.EventId == 2 && rs.Granted == 3);
        ZcGrowthNotify n = ZcGrowthNotify.Create();
        n.Today = 20000; n.Count = 2;
        n.EventIds[0] = 1; n.StartDays[0] = 19990; n.DaysDone[0] = 4; n.LastDays[0] = 20000; n.Masks[0] = 0b101;
        n.EventIds[1] = 2; n.StartDays[1] = 19000; n.DaysDone[1] = 9; n.LastDays[1] = 19999; n.Masks[1] = 0x80000001;
        byte[] nb = new byte[ZcGrowthNotify.Size];
        n.Write(nb);
        Program.Check("성장 패킷: 현황 왕복", ZcGrowthNotify.TryRead(nb, out ZcGrowthNotify g) && g.Count == 2 && g.Today == 20000 && g.EventIds[1] == 2 && g.StartDays[0] == 19990 && g.DaysDone[0] == 4 && g.LastDays[1] == 19999 && g.Masks[0] == 0b101 && g.Masks[1] == 0x80000001);
        Program.Check("성장 규칙: 기간은 시작한 날을 1일째로 센다", !GrowthRules.IsClosed(7, 100, 100) && !GrowthRules.IsClosed(7, 100, 106) && GrowthRules.IsClosed(7, 100, 107) && !GrowthRules.IsClosed(0, 100, 99999)
            && GrowthRules.DaysLeft(7, 100, 100) == 7 && GrowthRules.DaysLeft(7, 100, 106) == 1 && GrowthRules.DaysLeft(7, 100, 107) == 0 && GrowthRules.DaysLeft(0, 100, 200) == -1);
        Program.Check("성장 규칙: 접속일은 하루 한 번, 기간이 끝나면 세지 않는다", GrowthRules.CanCountToday(7, 100, 0, 100) && !GrowthRules.CanCountToday(7, 100, 100, 100) && GrowthRules.CanCountToday(7, 100, 100, 101) && !GrowthRules.CanCountToday(7, 100, 106, 107) && GrowthRules.CanCountToday(0, 100, 106, 500));
        Program.Check("성장 규칙: 목표 판정", GrowthRules.IsReached(GrowthRules.CondDay, 3, 3, 1) && !GrowthRules.IsReached(GrowthRules.CondDay, 3, 2, 99) && GrowthRules.IsReached(GrowthRules.CondLevel, 10, 0, 10) && !GrowthRules.IsReached(GrowthRules.CondLevel, 10, 99, 9) && !GrowthRules.IsReached(9, 1, 99, 99));
    }

    private static void State()
    {
        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 12 };
        st.Growth.Add(new GrowthRecord(1, 19990, 4, 20001, 0b1011));
        st.Growth.Add(new GrowthRecord(2, 19000, 9, 19999, 0x80000005));
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("성장 저장: 와이어 왕복", ok && got.State.Growth.Count == 2 && got.State.Growth[0].EventId == 1 && got.State.Growth[0].StartDay == 19990 && got.State.Growth[0].DaysDone == 4 && got.State.Growth[0].LastDay == 20001 && got.State.Growth[0].ClaimedMask == 0b1011 && got.State.Growth[1].ClaimedMask == 0x80000005);
        PlayerState copy = PlayerStateCopy.Clone(st);
        ulong[] a = PlayerStateFingerprint.Compute(st);
        Program.Check("성장 저장: 복사본이 깊은 복사이고 지문이 같다", copy.Growth.Count == 2 && !ReferenceEquals(copy.Growth, st.Growth) && PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Growth] == a[PlayerStateFingerprint.Growth]);
        copy.Growth[0] = new GrowthRecord(1, 19990, 4, 20001, 0b1111);
        ulong[] b = PlayerStateFingerprint.Compute(copy);
        Program.Check("성장 저장: 기록이 바뀌면 성장 구역 지문만 달라진다", b[PlayerStateFingerprint.Growth] != a[PlayerStateFingerprint.Growth] && b[PlayerStateFingerprint.Attendance] == a[PlayerStateFingerprint.Attendance] && PlayerStateFingerprint.SectionCount == 13 && PlayerStateFingerprint.GrowthBit == 1u << 10);
        Program.Check("성장 저장: 상태 패킷이 전송 상한(8192) 안이다", ZoneStateSave.PacketSize < 8192);
        byte[] bad = (byte[])buf.Clone();
        PlayerState full = new PlayerState { CharId = 8, HeroId = 1, Level = 1 };
        for (uint i = 1; i <= PlayerState.MaxGrowth; ++i) full.Growth.Add(new GrowthRecord(i, 1, 1, 1, 1));
        full.Growth.Add(new GrowthRecord(99, 1, 1, 1, 1));
        byte[] fb = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = full }.Write(fb);
        Program.Check("성장 저장: 칸 수를 넘는 기록은 잘라서 쓴다", ZoneStateSave.TryRead(fb, out ZoneStateSave gf) && gf.State.Growth.Count == PlayerState.MaxGrowth && bad.Length == fb.Length);
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("성장 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        GrowthData? gr = currencies == null || cons == null ? null : GameDataLoader.LoadGrowth(data, currencies, cons, levels);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null || gr == null)
        {
            Program.Check("성장 존: 데이터 로드", false);
            return;
        }
        Program.Check("성장 데이터: 기간 7일 이벤트와 기간 없는 이벤트(검증 통과)", gr.Count == 2 && gr.Find(1)!.Days == 7 && gr.Find(2)!.Days == 0 && gr.Find(1)!.Rewards.Count == 8 && gr.Find(2)!.Rewards.Count == 14);

        // 공용 보상 규칙(RewardRules): 성장/출석 표가 함께 쓴다
        Program.Check("보상 규칙: 재화 하나나 아이템 하나만, 개수 1 이상", RewardRules.ValidateGrant(1, 0, 10, currencies, cons, GameConsts.MaxItemStack, out _) && RewardRules.ValidateGrant(0, 1001, 1, currencies, cons, GameConsts.MaxItemStack, out _)
            && !RewardRules.ValidateGrant(1, 1001, 1, currencies, cons, GameConsts.MaxItemStack, out _) && !RewardRules.ValidateGrant(0, 0, 1, currencies, cons, GameConsts.MaxItemStack, out _) && !RewardRules.ValidateGrant(1, 0, 0, currencies, cons, GameConsts.MaxItemStack, out _));
        Program.Check("보상 규칙: 유료 재화/없는 재화/없는 아이템/스택 상한 초과는 거절", !RewardRules.ValidateGrant(2, 0, 1, currencies, cons, GameConsts.MaxItemStack, out _) && !RewardRules.ValidateGrant(999, 0, 1, currencies, cons, GameConsts.MaxItemStack, out _)
            && !RewardRules.ValidateGrant(0, 99999, 1, currencies, cons, GameConsts.MaxItemStack, out _) && !RewardRules.ValidateGrant(0, 1001, GameConsts.MaxItemStack + 1, currencies, cons, GameConsts.MaxItemStack, out _));
        Dictionary<uint, ulong> sumTest = new Dictionary<uint, ulong>();
        Program.Check("보상 규칙: 같은 아이템 합계가 상한을 넘으면 false", RewardRules.AddItemSum(sumTest, 1001, 5000, 9999) && !RewardRules.AddItemSum(sumTest, 1001, 5000, 9999) && RewardRules.AddItemSum(sumTest, 1002, 9999, 9999));

        // 검증
        GrowthData bad = new GrowthData();
        GrowthData.Event be = new GrowthData.Event { Id = 1, Name = "x", Days = 3 };
        bad.Add(be);
        Program.Check("성장 검증: 보상이 없으면 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards.Add(new GrowthData.Reward { No = 1, Cond = GrowthData.CondDay, Target = 4, CurrencyId = 1, Count = 1 });
        Program.Check("성장 검증: 접속일 목표가 기간을 넘으면 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards[0].Target = 3;
        Program.Check("성장 검증: 올바른 표는 통과", bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards.Add(new GrowthData.Reward { No = 1, Cond = GrowthData.CondLevel, Target = 2, CurrencyId = 1, Count = 1 });
        Program.Check("성장 검증: 보상 번호가 겹치면 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards[1].No = 2; be.Rewards[1].Target = levels.MaxLevel + 1;
        Program.Check("성장 검증: 레벨 목표가 최대 레벨을 넘으면 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards[1].Target = 2; be.Rewards[1].CurrencyId = 2;
        Program.Check("성장 검증: 유료 재화 보상은 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards[1].CurrencyId = 0; be.Rewards[1].ItemId = 1001; be.Rewards[1].Count = 6000;
        be.Rewards.Add(new GrowthData.Reward { No = 3, Cond = GrowthData.CondLevel, Target = 3, ItemId = 1001, Count = 6000 });
        Program.Check("성장 검증: 같은 아이템 합이 가방 상한을 넘으면 실패", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));
        be.Rewards[2].No = 32;
        Program.Check("성장 검증: 보상 번호는 31 까지", !bad.Validate(currencies, cons, GameConsts.MaxItemStack, levels.MaxLevel, out _));

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        BattleZone NewZone(GrowthData? table)
        {
            BattleZone z = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
            z.GuardEnabled = false;
            if (table != null) z.Growth = table;
            return z;
        }
        using BattleZone zone = NewZone(gr);
        long day = 20000;
        zone.UnixSeconds = () => day * 86400 - 9 * 3600 + 3600;      // KST 해당 일 번호의 01:00
        void Claim(ulong sid, uint eventId, uint no)
        {
            byte[] b = new byte[ZcGrowthReq.Size];
            new ZcGrowthReq { EventId = eventId, No = no }.Write(b);
            zone.HandleClientPacket(sid, b);
        }
        void StateReq(ulong sid)
        {
            byte[] b = new byte[ZcGrowthStateReq.Size];
            new ZcGrowthStateReq().Write(b);
            zone.HandleClientPacket(sid, b);
        }
        PlayerState Snap(BattleZone z, ZonePlayer pl) => (PlayerState)typeof(BattleZone).GetMethod("SnapshotOf", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(z, new object[] { pl })!;
        uint Gold(ZonePlayer pl) => pl.Wallet.TryGetValue(1, out uint g) ? g : 0;
        uint Red(ZonePlayer pl) => pl.Wallet.TryGetValue(3, out uint g) ? g : 0;

        // 첫 접속: 시작일이 오늘이고 접속일 1
        const ulong S = 9701, C = 991001;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 12 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        ZcGrowthNotify ns = link.LastState(S);
        Program.Check("성장 존: 첫 접속이면 두 이벤트의 시작일이 오늘이고 접속일 1 이다", ns.Today == (uint)day && ns.Count == 2 && ns.EventIds[0] == 1 && ns.StartDays[0] == (uint)day && ns.DaysDone[0] == 1 && ns.LastDays[0] == (uint)day && ns.Masks[0] == 0 && ns.EventIds[1] == 2 && ns.DaysDone[1] == 1);
        StateReq(S);
        Program.Check("성장 존: 같은 날 현황을 다시 요청해도 접속일은 그대로", link.LastState(S).DaysDone[0] == 1 && p.Growth.Count == 2);

        // 받기
        uint gold0 = Gold(p);
        Claim(S, 1, 1);
        Program.Check("성장 존: 1일째 보상(골드 1000)을 받는다", link.LastRes(S).Result == 0 && link.LastRes(S).Granted == 1 && Gold(p) - gold0 == 1000 && link.LastState(S).Masks[0] == 1);
        Claim(S, 1, 1);
        Program.Check("성장 존: 받은 보상은 AlreadyClaimed", link.LastRes(S).Result == (byte)GrowthResult.AlreadyClaimed && Gold(p) - gold0 == 1000);
        Claim(S, 1, 2);
        Program.Check("성장 존: 2일째 목표는 NotYet", link.LastRes(S).Result == (byte)GrowthResult.NotYet && p.Inventory.GetCount(1001) == 0);
        Claim(S, 1, 40);
        Program.Check("성장 존: 없는 보상 번호는 BadReward", link.LastRes(S).Result == (byte)GrowthResult.BadReward);
        Claim(S, 99, 1);
        Program.Check("성장 존: 없는 이벤트는 Unknown", link.LastRes(S).Result == (byte)GrowthResult.Unknown);

        // 0 = 지금 받을 수 있는 전부(레벨 12: 레벨 5, 10 목표 달성)
        Claim(S, 1, 0);
        Program.Check("성장 존: 번호 0 은 달성한 보상 전부(레벨 5, 10 보상)를 받는다", link.LastRes(S).Result == 0 && link.LastRes(S).Granted == 2 && p.Inventory.GetCount(1003) == 5 && p.Inventory.GetCount(1101) == 3 && link.LastState(S).Masks[0] == (1u | 4u | 16u));
        Claim(S, 1, 0);
        Program.Check("성장 존: 더 받을 것이 없으면 Nothing", link.LastRes(S).Result == (byte)GrowthResult.Nothing);
        Claim(S, 2, 0);
        Program.Check("성장 존: 기간 없는 이벤트의 레벨 5, 10 보상도 받는다(골드 3000, 물약 10)", link.LastRes(S).Result == 0 && link.LastRes(S).Granted == 2 && Gold(p) - gold0 == 4000 && p.Inventory.GetCount(1003) == 15);

        // 다음 날 현황을 요청하면 접속일이 오른다(자정을 넘겨 접속해 있어도 반영)
        day += 1;
        StateReq(S);
        Program.Check("성장 존: 다음 날 현황 요청에 접속일이 2가 된다", link.LastState(S).DaysDone[0] == 2 && link.LastState(S).LastDays[0] == (uint)day);
        Claim(S, 1, 2);
        Program.Check("성장 존: 2일째 보상(물약 10)을 받는다", link.LastRes(S).Result == 0 && p.Inventory.GetCount(1001) == 10);
        day += 3;          // 빠진 날이 있어도 누적은 하루씩만 오른다
        Claim(S, 1, 6);
        Program.Check("성장 존: 접속일은 빠진 날을 채우지 않는다(빠진 날은 건너뛰고 하루만 오른다, 5일째 목표는 못 채움)", link.LastRes(S).Result == (byte)GrowthResult.NotYet && link.LastState(S).DaysDone[0] == 3);
        StateReq(S);
        Program.Check("성장 존: 빠진 날은 채워지지 않고 현황 요청 때 하루만 오른다", link.LastState(S).DaysDone[0] == 3);

        // 레벨이 오르면 현황이 온다
        int before = link.Count(S, GrowthPacketType.StateNotify);
        typeof(BattleZone).GetMethod("GrantExp", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(zone, new object[] { p, 100000u });
        Program.Check("성장 존: 레벨이 오르면 성장 현황을 다시 보낸다", p.Level > 12 && link.Count(S, GrowthPacketType.StateNotify) > before);

        // 저장/복원
        PlayerState snap = Snap(zone, p);
        Program.Check("성장 존: 스냅샷에 기록이 담긴다", snap.Growth.Count == 2 && snap.Growth[0].EventId == 1 && snap.Growth[0].DaysDone == 3 && snap.Growth[0].ClaimedMask == (1u | 2u | 4u | 16u));
        const ulong S2 = 9702, C2 = 991002;
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 12, Growth = { new GrowthRecord(1, (uint)day - 2, 2, (uint)day - 1, 0xFF), new GrowthRecord(77, 1, 5, 1, 1) } });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("성장 존: 복원하면 기록이 돌아오고, 표에 없는 이벤트는 버리고, 없던 이벤트는 새로 시작한다", p2.Growth.Count == 2 && p2.Growth[0].EventId == 1 && p2.Growth[0].DaysDone == 3 && p2.Growth[0].ClaimedMask == (0xFFu & gr.Find(1)!.AllBits) && p2.Growth[1].EventId == 2 && p2.Growth[1].StartDay == (uint)day && p2.Growth[1].DaysDone == 1);

        // 기간이 끝난 뒤 늦게 접속하면: 받을 수 없고 정산(우편/재화)도 없다. 시작한 지 8일 지나 접속일 7(목표를 모두 채움), 레벨 12
        const ulong S3 = 9703, C3 = 991003;
        zone.HandleRestore(new PlayerState { CharId = C3, HeroId = 1, Level = 12, Growth = { new GrowthRecord(1, (uint)day - 8, 7, (uint)day - 1, 0) } });
        zone.HandleEnter(S3, C3, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C3)!;
        GrowthRecord r3 = p3.Growth[0];
        Program.Check("성장 종료: 늦게 접속해도 보상을 소급해 주지 않는다(우편 없음, 재화 없음, 받은 기록 그대로)", p3.Mails.Count == 0 && Gold(p3) == 0 && Red(p3) == 0 && r3.ClaimedMask == 0 && r3.DaysDone == 7);
        Program.Check("성장 종료: 접속일은 더 오르지 않는다", r3.LastDay == (uint)day - 1 && link.LastState(S3).Masks[0] == 0);
        Claim(S3, 1, 7);
        Program.Check("성장 종료: 기간이 끝난 이벤트는 받을 수 없다(Closed)", link.LastRes(S3).Result == (byte)GrowthResult.Closed && p3.Mails.Count == 0);
        Claim(S3, 1, 0);
        Program.Check("성장 종료: 전부 받기도 Closed", link.LastRes(S3).Result == (byte)GrowthResult.Closed);

        // 가방이 가득이면 아이템 보상이 우편으로 가고, 우편함도 가득이면 MailFull 로 아무것도 바뀌지 않는다
        const ulong S5 = 9706, C5 = 991006;
        PlayerState st5 = new PlayerState { CharId = C5, HeroId = 1, Level = 12, Growth = { new GrowthRecord(1, (uint)day, 1, (uint)day, 0) } };
        for (uint i = 0; i < 24; ++i)
            st5.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        zone.HandleRestore(st5);
        zone.HandleEnter(S5, C5, 1);
        ZonePlayer p5 = (ZonePlayer)zone.FindEntityBase(C5)!;
        Claim(S5, 1, 3);
        Program.Check("성장 존: 가방이 가득이면 레벨 5 보상(물약)이 우편으로 간다", link.LastRes(S5).Result == 0 && link.LastRes(S5).Mailed == 1 && p5.Mails.Count == 1 && p5.Inventory.GetCount(1003) == 0 && (p5.Growth[0].ClaimedMask & 4) != 0);
        const ulong S6 = 9707, C6 = 991007;
        PlayerState st6 = new PlayerState { CharId = C6, HeroId = 1, Level = 12, Growth = { new GrowthRecord(1, (uint)day, 1, (uint)day, 0) } };
        for (uint i = 0; i < 24; ++i)
            st6.Items.Add(new KeyValuePair<uint, uint>(5000 + i, 1));
        for (int i = 0; i < PlayerState.MaxMails; ++i)
            st6.Mails.Add(new MailRecord { MailId = (uint)(i + 1), Kind = MailKind.Item, ExpireAt = 0 });
        zone.HandleRestore(st6);
        zone.HandleEnter(S6, C6, 1);
        ZonePlayer p6 = (ZonePlayer)zone.FindEntityBase(C6)!;
        Claim(S6, 1, 3);
        Program.Check("성장 존: 우편함도 가득이면 MailFull 이고 받은 기록이 바뀌지 않는다", link.LastRes(S6).Result == (byte)GrowthResult.MailFull && p6.Growth[0].ClaimedMask == 0 && p6.Mails.Count == PlayerState.MaxMails);

        // 표가 없는 서버는 저장된 기록을 지우지 않고 그대로 돌려준다
        using BattleZone bare = NewZone(null);
        bare.UnixSeconds = zone.UnixSeconds;
        const ulong S7 = 9708, C7 = 991008;
        bare.HandleRestore(new PlayerState { CharId = C7, HeroId = 1, Level = 12, Growth = { new GrowthRecord(1, 19990, 3, 20001, 5), new GrowthRecord(77, 1, 5, 1, 1) } });
        bare.HandleEnter(S7, C7, 1);
        ZonePlayer p7 = (ZonePlayer)bare.FindEntityBase(C7)!;
        PlayerState snap7 = Snap(bare, p7);
        Program.Check("성장 존: 표가 없는 서버는 기록을 그대로 돌려준다(진행이 지워지지 않는다)", snap7.Growth.Count == 2 && snap7.Growth[0].DaysDone == 3 && snap7.Growth[0].ClaimedMask == 5 && snap7.Growth[1].EventId == 77 && link.Count(S7, GrowthPacketType.StateNotify) == 0);
    }
}
