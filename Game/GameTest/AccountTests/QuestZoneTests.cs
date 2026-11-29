// 퀘스트 존 시험: 실제 BattleZone 에 플레이어를 넣고 패킷으로 받기/완료/포기/건너뛰기/대화/창 열기를 하며,
// 자동 시작/완료, 상태 목표(레벨), 위치 목표, 장비 보상, 가방이 차면 우편으로 보내기(우편함도 차면 보류, 자리가 나면 저절로 완료), 저장 상태, 재입장 복원을 확인한다.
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

internal static class QuestZoneTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public PlayerState? LastSaved;
        public int Saves;
        public void SendToGateway(ReadOnlySpan<byte> packet)
        {
            if (ZoneStateSave.TryRead(packet, out ZoneStateSave s)) { LastSaved = s.State; ++Saves; }
        }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }

        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }

        /// <summary>마지막 퀘스트 결과(op 가 같은 것).</summary>
        public ZcQuestRes? LastRes(ulong sid, QuestOp op)
        {
            ZcQuestRes? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == QuestPacketType.Res && ZcQuestRes.TryRead(s.Data, out ZcQuestRes v) && v.Op == (byte)op) r = v;
            return r;
        }

        public int ResCount(ulong sid, QuestOp op, uint questId)
        {
            int n = 0;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == QuestPacketType.Res && ZcQuestRes.TryRead(s.Data, out ZcQuestRes v) && v.Op == (byte)op && v.QuestId == questId) ++n;
            return n;
        }

        public ZcQuestNotify? LastNotify(ulong sid)
        {
            ZcQuestNotify? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == QuestPacketType.Notify && ZcQuestNotify.TryRead(s.Data, out ZcQuestNotify v)) r = v;
            return r;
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

    private const string Q = "{\"Quest\":[" +
        "{\"Id\":1,\"Category\":\"Tutorial\",\"Name\":\"창 열기\",\"Summary\":\"a\",\"Skippable\":true}," +
        "{\"Id\":2,\"Category\":\"Main\",\"Name\":\"대화\",\"Summary\":\"b\",\"PrereqId\":1,\"GiverNpcId\":7,\"TurnInNpcId\":7}," +
        "{\"Id\":3,\"Category\":\"Side\",\"Name\":\"레벨\",\"Summary\":\"c\",\"GiverNpcId\":7,\"TurnInNpcId\":7}," +
        "{\"Id\":4,\"Category\":\"Side\",\"Name\":\"도착\",\"Summary\":\"d\",\"GiverNpcId\":7,\"TurnInNpcId\":7}," +
        "{\"Id\":5,\"Category\":\"Side\",\"Name\":\"펫 창\",\"Summary\":\"e\",\"PrereqId\":2}," +
        "{\"Id\":6,\"Category\":\"Side\",\"Name\":\"영웅 창\",\"Summary\":\"f\",\"PrereqId\":5}," +
        "{\"Id\":7,\"Category\":\"Side\",\"Name\":\"먼 NPC\",\"Summary\":\"g\",\"GiverNpcId\":8,\"TurnInNpcId\":8}," +
        "{\"Id\":8,\"Category\":\"Side\",\"Name\":\"우편 창\",\"Summary\":\"h\",\"PrereqId\":6}," +
        "{\"Id\":9,\"Category\":\"Side\",\"Name\":\"상점 창\",\"Summary\":\"i\",\"PrereqId\":6}]}";
    private const string O = "{\"QuestObjective\":[" +
        "{\"QuestId\":1,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"inventory\",\"Text\":\"w\"}," +
        "{\"QuestId\":2,\"No\":1,\"Kind\":\"TalkNpc\",\"TargetId\":7,\"Text\":\"t\"}," +
        "{\"QuestId\":3,\"No\":1,\"Kind\":\"ReachLevel\",\"Count\":5,\"Text\":\"l\"}," +
        "{\"QuestId\":4,\"No\":1,\"Kind\":\"Reach\",\"Text\":\"r\",\"ZoneId\":0,\"X\":503.0,\"Y\":500.0,\"Radius\":5.0}," +
        "{\"QuestId\":5,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"w\"}," +
        "{\"QuestId\":6,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"hero\",\"Text\":\"w\"}," +
        "{\"QuestId\":7,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"inventory\",\"Text\":\"w\"}," +
        "{\"QuestId\":8,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"mail\",\"Text\":\"w\"}," +
        "{\"QuestId\":9,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"shop\",\"Text\":\"w\"}]}";
    private const string R = "{\"QuestReward\":[" +
        "{\"QuestId\":1,\"No\":1,\"CurrencyId\":1,\"Count\":10}," +
        "{\"QuestId\":2,\"No\":1,\"EquipSlot\":0,\"EquipTier\":1,\"Count\":1}," +
        "{\"QuestId\":3,\"No\":1,\"CurrencyId\":1,\"Count\":20}," +
        "{\"QuestId\":5,\"No\":1,\"ItemId\":1001,\"Count\":5}," +
        "{\"QuestId\":6,\"No\":1,\"ItemId\":1001,\"Count\":3}," +
        "{\"QuestId\":8,\"No\":1,\"ItemId\":1001,\"Count\":1}," +
        "{\"QuestId\":9,\"No\":1,\"ItemId\":1001,\"Count\":2}]}";

    private static readonly FieldInfo NowField = typeof(Zone).GetField("_nowMs", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo QuestUpdate = typeof(BattleZone).GetMethod("QuestUpdate", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly PropertyInfo LevelProp = typeof(ZonePlayer).GetProperty("Level")!;
    private static long _now = 5_000_000;

    /// <summary>시계를 ms 만큼 앞으로 보내고 퀘스트 틱을 한 번 돈다.</summary>
    private static void Tick(BattleZone zone, long ms = 600)
    {
        _now += ms;
        NowField.SetValue(zone, _now);
        QuestUpdate.Invoke(zone, null);
    }

    private static byte[] Req(QuestOp op, uint questId = 0, uint arg = 0) { byte[] b = new byte[ZcQuestReq.Size]; new ZcQuestReq { Op = (byte)op, QuestId = questId, Arg = arg }.Write(b); return b; }

    private static QuestResult? Do(BattleZone zone, Link link, ulong sid, QuestOp op, uint questId = 0, uint arg = 0)
    {
        zone.HandleClientPacket(sid, Req(op, questId, arg));
        ZcQuestRes? r = link.LastRes(sid, op);
        return r == null ? null : (QuestResult)r.Value.Result;
    }

    private static bool Active(ZonePlayer p, uint id) => p.Quest.Find(id) != null;
    private static bool Done(ZonePlayer p, uint id) => p.Quest.Done.ContainsKey(id);

    public static void Run()
    {
        string? data = FindData();
        HeroData? heroes = data == null ? null : GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = data == null ? null : GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data!, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data!, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data!, currencies);
        EquipData? equips = data == null ? null : GameDataLoader.LoadEquips(data);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null || equips == null) { Program.Check("퀘스트 존: GameData", false); return; }
        if (!QuestData.TryParse(Q, O, R, out QuestData quests, out string err)) { Program.Check("퀘스트 존: 표 읽기 " + err, false); return; }

        NpcData npcs = new NpcData();
        npcs.Add(new NpcData.Npc { Id = 7, ZoneId = 0, X = 503, Y = 500, Kind = NpcKind.Talk });        // 영웅이 입장하는 자리(500,500) 3 앞
        npcs.Add(new NpcData.Npc { Id = 8, ZoneId = 0, X = 900, Y = 900, Kind = NpcKind.Talk });        // 멀리 있는 NPC

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, null, pets, null, npcs);
        zone.GuardEnabled = false;
        zone.Quests = quests;
        zone.Equips = equips;
        NowField.SetValue(zone, _now);

        // ---- 입장: 자동 시작 퀘스트(1)가 시작되고 현황이 온다.
        const ulong S = 9401, C = 990601;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 1 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        ZcQuestNotify? n0 = link.LastNotify(S);
        Program.Check("퀘스트 존: 입장하면 자동 시작 퀘스트(1)만 시작하고 현황을 보낸다", n0 != null && n0.Value.ActiveCount == 1 && n0.Value.ActiveIds[0] == 1 && Active(p, 1) && !Active(p, 2));

        // ---- 클라이언트가 보내는 요청의 검증
        Program.Check("퀘스트 존: 자동 시작 퀘스트는 요청으로 받을 수 없다(NotAllowed)", Do(zone, link, S, QuestOp.Accept, 1, 0) == QuestResult.NotAllowed);
        Program.Check("퀘스트 존: 선행을 못 끝낸 퀘스트는 받을 수 없다", Do(zone, link, S, QuestOp.Accept, 2, 7) == QuestResult.PrereqMissing);
        Program.Check("퀘스트 존: 없는 퀘스트는 Unknown", Do(zone, link, S, QuestOp.Accept, 999, 7) == QuestResult.Unknown);
        Program.Check("퀘스트 존: 알 수 없는 창 번호는 Unknown", Do(zone, link, S, QuestOp.Window, 0, 99) == QuestResult.Unknown);
        zone.HandleClientPacket(S, new byte[] { 8, 0, 0, 0 });
        Program.Check("퀘스트 존: 짧은 요청은 무시한다(상태가 그대로)", Active(p, 1) && p.Quest.Active.Count == 1);

        // ---- 창 열기 -> 자동 완료 -> 보상(재화 10) -> 저장
        uint gold0 = p.Wallet.TryGetValue(1, out uint g) ? g : 0;
        int saves0 = link.Saves;
        Do(zone, link, S, QuestOp.Window, 0, 0);          // "inventory"
        Tick(zone);
        Program.Check("퀘스트 존: 창을 열면 자동 완료 퀘스트가 끝난다", !Active(p, 1) && Done(p, 1));
        Program.Check("퀘스트 존: 보상 재화가 들어온다", p.Wallet.TryGetValue(1, out uint g1) && g1 == gold0 + 10);
        Program.Check("퀘스트 존: 완료 알림과 현황 전체가 온다", link.ResCount(S, QuestOp.Completed, 1) == 1 && link.LastNotify(S)!.Value.DoneCount == 1);
        Program.Check("퀘스트 존: 완료하면 바로 저장하고 저장 상태에 끝낸 퀘스트가 들어 있다", link.Saves > saves0 && link.LastSaved != null && link.LastSaved.QuestsDone.Exists(d => d.QuestId == 1));

        // ---- NPC 로 받기/완료
        Program.Check("퀘스트 존: 받는 NPC 가 다르면 WrongNpc", Do(zone, link, S, QuestOp.Accept, 2, 8) == QuestResult.WrongNpc);
        Program.Check("퀘스트 존: 멀리 있는 NPC 에게서는 받을 수 없다(TooFar)", Do(zone, link, S, QuestOp.Accept, 7, 8) == QuestResult.TooFar);
        Program.Check("퀘스트 존: 가까운 NPC 에게서 받는다", Do(zone, link, S, QuestOp.Accept, 2, 7) == QuestResult.Ok && Active(p, 2));
        Program.Check("퀘스트 존: 같은 퀘스트를 또 받을 수 없다(AlreadyActive)", Do(zone, link, S, QuestOp.Accept, 2, 7) == QuestResult.AlreadyActive);
        Program.Check("퀘스트 존: 목표를 못 채우면 완료할 수 없다(NotFinished)", Do(zone, link, S, QuestOp.Complete, 2, 7) == QuestResult.NotFinished);
        Program.Check("퀘스트 존: 대화 목표는 멀리 있는 NPC 로는 채워지지 않는다", Do(zone, link, S, QuestOp.Talk, 0, 8) == QuestResult.TooFar && p.Quest.Find(2)!.Value[0] == 0);
        Do(zone, link, S, QuestOp.Talk, 0, 7);
        Tick(zone, 0);
        Program.Check("퀘스트 존: 가까운 NPC 와 대화하면 목표가 채워지고 목표 달성 알림이 온다", p.Quest.Find(2)!.Value[0] == 1 && link.ResCount(S, QuestOp.Ready, 2) == 1);
        Program.Check("퀘스트 존: 완료 NPC 가 다르면 WrongNpc", Do(zone, link, S, QuestOp.Complete, 2, 8) == QuestResult.WrongNpc);
        int equipNotes = link.Count(S, EquipPacketType.Notify);
        Program.Check("퀘스트 존: 완료하면 장비 보상(무기 1단계)을 갖게 되지만 입히지는 않는다", Do(zone, link, S, QuestOp.Complete, 2, 7) == QuestResult.Ok && Done(p, 2) && (p.EquipOwned[0] & 2) != 0 && p.Equip[0] == 0 && link.Count(S, EquipPacketType.Notify) == equipNotes + 1);
        Program.Check("퀘스트 존: 끝낸 퀘스트는 다시 받을 수 없고 완료도 안 된다", Do(zone, link, S, QuestOp.Accept, 2, 7) == QuestResult.AlreadyDone && Do(zone, link, S, QuestOp.Complete, 2, 7) == QuestResult.NotActive);
        Program.Check("퀘스트 존: 선행(2)을 끝내 NPC 없는 퀘스트(5)가 자동 시작했다", Active(p, 5));

        // ---- 상태 목표(레벨)
        Program.Check("퀘스트 존: 레벨 목표 퀘스트를 받는다", Do(zone, link, S, QuestOp.Accept, 3, 7) == QuestResult.Ok && p.Quest.Find(3)!.Value[0] == 1);
        LevelProp.SetValue(p, 5u);
        Tick(zone);
        Program.Check("퀘스트 존: 레벨이 오르면 훑기가 목표를 채우고 알린다", QuestBook.IsFinished(quests.Find(3)!, p.Quest.Find(3)!) && link.ResCount(S, QuestOp.Ready, 3) == 1);
        Program.Check("퀘스트 존: 레벨 목표를 완료하면 재화 보상", Do(zone, link, S, QuestOp.Complete, 3, 7) == QuestResult.Ok && p.Wallet[1] == gold0 + 30);

        // ---- 위치 목표: 입장 자리(500,500)는 목표 원(503,500 r5) 안이다.
        Program.Check("퀘스트 존: 위치 목표는 받는 즉시 서버가 본 위치로 채운다", Do(zone, link, S, QuestOp.Accept, 4, 7) == QuestResult.Ok && QuestBook.IsFinished(quests.Find(4)!, p.Quest.Find(4)!));
        Program.Check("퀘스트 존: 위치 목표 완료", Do(zone, link, S, QuestOp.Complete, 4, 7) == QuestResult.Ok);

        // ---- 포기: 본편/튜토리얼은 못 하고 서브는 된다.
        Program.Check("퀘스트 존: 먼 NPC 퀘스트는 받을 수 없다", Do(zone, link, S, QuestOp.Accept, 7, 8) == QuestResult.TooFar && !Active(p, 7));
        Program.Check("퀘스트 존: 진행 중이 아닌 퀘스트를 포기하면 NotActive", Do(zone, link, S, QuestOp.Abandon, 7) == QuestResult.NotActive);
        Program.Check("퀘스트 존: 건너뛸 첫 걸음이 없으면 NothingToSkip", Do(zone, link, S, QuestOp.Skip) == QuestResult.NothingToSkip);

        // ---- 가방이 차면 우편으로: 가방 칸을 모두 채운 뒤 퀘스트 5(자동 완료, 아이템 보상)를 끝낸다.
        for (uint id = 20000; p.Inventory.TryAdd(id, 1, out _); ++id) { }
        int mails0 = p.Mails.Count;
        Do(zone, link, S, QuestOp.Window, 0, 2);          // "pet"
        Tick(zone);
        Program.Check("퀘스트 존: 가방이 가득 차면 아이템 보상을 우편(아이템)으로 보내고 완료한다", Done(p, 5) && p.Mails.Count == mails0 + 1 && p.Mails[p.Mails.Count - 1].Kind == MailKind.Item
            && p.Mails[p.Mails.Count - 1].Rewards.Count == 1 && p.Mails[p.Mails.Count - 1].Rewards[0].Key == 1001 && p.Mails[p.Mails.Count - 1].Rewards[0].Value == 5 && link.LastRes(S, QuestOp.Completed)!.Value.Extra == 1);
        Program.Check("퀘스트 존: 우편으로 보냈어도 가방에는 들어가지 않았다", p.Inventory.GetCount(1001) == 0);

        // ---- 우편함도 가득이면 완료하지 않고 막았다고 한 번만 알린다. 자리가 나면 저절로 완료한다.
        while (p.Mails.Count < PlayerState.MaxMails)
            p.Mails.Add(new MailRecord { MailId = 900u + (uint)p.Mails.Count, Kind = MailKind.Item, ReceivedAt = 1, ExpireAt = 0, Title = "x" });
        Do(zone, link, S, QuestOp.Window, 0, 3);          // "hero"
        Tick(zone); Tick(zone); Tick(zone);
        Program.Check("퀘스트 존: 가방도 우편함도 가득이면 완료하지 않는다", Active(p, 6) && !Done(p, 6) && p.Mails.Count == PlayerState.MaxMails);
        Program.Check("퀘스트 존: 막혔다는 알림은 한 번만 간다", link.Sent.FindAll(s => s.Sid == S && s.Type == QuestPacketType.Res && ZcQuestRes.TryRead(s.Data, out ZcQuestRes v) && v.Op == (byte)QuestOp.Completed && v.QuestId == 6 && v.Result == (byte)QuestResult.BagFull).Count == 1);
        p.Mails.RemoveAt(p.Mails.Count - 1);
        Tick(zone);
        Program.Check("퀘스트 존: 우편함에 자리가 나면 다음 훑기에서 저절로 완료한다", Done(p, 6) && !Active(p, 6) && p.Mails.Count == PlayerState.MaxMails);

        // ---- 자동 완료가 동시에 둘 막혀도 알림은 퀘스트마다 한 번씩만 간다(번갈아 되풀이하지 않는다).
        Program.Check("퀘스트 존: 선행(6)을 끝내 NPC 없는 퀘스트 둘(8, 9)이 함께 자동 시작했다", Active(p, 8) && Active(p, 9));
        Do(zone, link, S, QuestOp.Window, 0, 4);          // "mail"
        Do(zone, link, S, QuestOp.Window, 0, 5);          // "shop"
        Tick(zone); Tick(zone); Tick(zone); Tick(zone);
        Program.Check("퀘스트 존: 둘 다 막혀도 알림은 각각 한 번뿐이다", Active(p, 8) && Active(p, 9) && link.ResCount(S, QuestOp.Completed, 8) == 1 && link.ResCount(S, QuestOp.Completed, 9) == 1);
        p.Mails.RemoveRange(p.Mails.Count - 2, 2);
        Tick(zone);
        Program.Check("퀘스트 존: 자리가 나면 막혔던 둘이 함께 완료한다", Done(p, 8) && Done(p, 9) && !Active(p, 8) && !Active(p, 9));

        // ---- 바뀐 것이 없으면 훑기를 건너뛰고, 상태 목표가 보는 모습이 바뀌면 다시 훑는다(상태 키로 판정).
        FieldInfo keyField = typeof(ZonePlayer).GetField("QuestStateKey", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Tick(zone); Tick(zone);
        ulong key = (ulong)keyField.GetValue(p)!;
        keyField.SetValue(p, 0UL);
        Tick(zone);
        Program.Check("퀘스트 존: 상태 키가 다르면 훑고 새 키를 적는다", key != 0 && (ulong)keyField.GetValue(p)! == key);
        keyField.SetValue(p, 12345UL);
        Tick(zone, 0);
        Program.Check("퀘스트 존: 훑을 때가 되지 않았으면(주기 전) 키를 건드리지 않는다", (ulong)keyField.GetValue(p)! == 12345UL);
        Tick(zone);
        Program.Check("퀘스트 존: 주기가 되면 키를 바로잡는다", (ulong)keyField.GetValue(p)! == key);

        // ---- 건너뛰기/포기용 새 캐릭터
        const ulong S2 = 9402, C2 = 990602;
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 1 });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("퀘스트 존: 건너뛰기는 건너뛸 수 있는 첫 걸음만 보상 없이 끝낸다", Do(zone, link, S2, QuestOp.Skip) == null && Done(p2, 1) && !Active(p2, 1) && (!p2.Wallet.TryGetValue(1, out uint g2) || g2 == 0) && link.LastRes(S2, QuestOp.Skipped)!.Value.Extra == 1);
        Program.Check("퀘스트 존: 건너뛰면 이어지는 NPC 퀘스트(2)를 받을 수 있다", Do(zone, link, S2, QuestOp.Accept, 2, 7) == QuestResult.Ok);
        Program.Check("퀘스트 존: 본편은 포기할 수 없다(NotAllowed)", Do(zone, link, S2, QuestOp.Abandon, 2) == QuestResult.NotAllowed && Active(p2, 2));
        Program.Check("퀘스트 존: 서브는 포기할 수 있다", Do(zone, link, S2, QuestOp.Accept, 3, 7) == QuestResult.Ok && Do(zone, link, S2, QuestOp.Abandon, 3) == QuestResult.Ok && !Active(p2, 3));
        Program.Check("퀘스트 존: 다른 캐릭터의 진행과 섞이지 않는다", Done(p, 3) && !Done(p2, 3) && p.Quest.Done.Count != p2.Quest.Done.Count);

        // ---- 퇴장 상태에서 재입장 복원
        zone.HandleLeave(S, C);
        PlayerState? saved = link.LastSaved;
        Program.Check("퀘스트 존: 퇴장 상태에 끝낸 퀘스트와 진행 중인 퀘스트가 모두 들어 있다", saved != null && saved.CharId == C && saved.QuestsDone.Count == 8 && saved.Quests.Count == 0);

        const ulong S3 = 9403;
        zone.HandleRestore(saved!);
        zone.HandleEnter(S3, C, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(C)!;
        Program.Check("퀘스트 존: 재입장하면 끝낸 퀘스트가 복원되고 다시 시작하지 않는다", Done(p3, 1) && Done(p3, 2) && Done(p3, 6) && p3.Quest.Active.Count == 0 && link.LastNotify(S3)!.Value.DoneCount == 8);
        Program.Check("퀘스트 존: 복원된 끝낸 퀘스트는 다시 받을 수 없다", Do(zone, link, S3, QuestOp.Accept, 2, 7) == QuestResult.AlreadyDone);

        // ---- 퀘스트 표가 없는 존은 저장된 기록을 건드리지 않고 돌려준다.
        PlayerState keep = new PlayerState { CharId = 990603, HeroId = 1, Level = 1 };
        QuestRecord rec = new QuestRecord(3, 20000); rec.Progress[0] = 2; keep.Quests.Add(rec);
        keep.QuestsDone.Add(new QuestDoneRecord(1, 19999));
        using BattleZone bare = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, null, pets, null, npcs);
        bare.GuardEnabled = false;
        bare.HandleRestore(keep);
        bare.HandleEnter(9404, 990603, 1);
        bare.HandleLeave(9404, 990603);
        PlayerState? back = link.LastSaved;
        Program.Check("퀘스트 존: 표가 없는 존은 저장된 퀘스트 기록을 지우지 않고 그대로 돌려준다", back != null && back.CharId == 990603 && back.Quests.Count == 1 && back.Quests[0].QuestId == 3 && back.Quests[0].Progress[0] == 2 && back.QuestsDone.Count == 1 && back.QuestsDone[0].QuestId == 1);

        RequestBucket();
    }

    /// <summary>퀘스트 요청은 구매와 따로 빈도를 제한한다(대화/창 열기 연타가 구매를 막지 않는다).</summary>
    private static void RequestBucket()
    {
        MethodInfo? classify = typeof(BattleZone).GetMethod("Classify", BindingFlags.NonPublic | BindingFlags.Static);
        Program.Check("퀘스트 존: 퀘스트 요청은 자기 종류(Quest)로 분류된다", classify != null && (RequestKind)classify.Invoke(null, new object[] { (ZonePacketType)QuestPacketType.Req })! == RequestKind.Quest);
        RequestLimits limits = new RequestLimits();
        Program.Check("퀘스트 존: 빈도 제한 표가 종류 수와 맞다", limits.Rate.Length == RequestGuard.KindCount && limits.Burst.Length == RequestGuard.KindCount && limits.Rate[(int)RequestKind.Quest] > 0 && limits.Burst[(int)RequestKind.Quest] >= limits.Rate[(int)RequestKind.Quest]);

        RequestGuard guard = new RequestGuard();
        ulong now = 1000;
        int purchases = 0;
        while (purchases < 1000 && guard.TryTake(RequestKind.Purchase, now, limits)) ++purchases;
        Program.Check("퀘스트 존: 구매 묶음을 다 써도 퀘스트 요청은 받아 준다", purchases == (int)limits.Burst[(int)RequestKind.Purchase] && guard.TryTake(RequestKind.Quest, now, limits));
        int quests = 1;
        while (quests < 1000 && guard.TryTake(RequestKind.Quest, now, limits)) ++quests;
        Program.Check("퀘스트 존: 퀘스트 요청은 버스트까지만 받고 그 뒤는 버린다", quests == (int)limits.Burst[(int)RequestKind.Quest] && !guard.TryTake(RequestKind.Quest, now, limits));
        Program.Check("퀘스트 존: 퀘스트 묶음이 비어도 구매 묶음은 자기 몫을 따로 보충한다", guard.TryTake(RequestKind.Purchase, now + 1000, limits));
    }
}
