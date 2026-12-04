// 주기 저장 시험: 바뀐 플레이어의 저장이 한 틱에 몰리지 않고 조각으로 나뉘어 나가며, 늦어도 간격 안에 모두 한 번씩 나간다.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.ZoneCommon;
using Game.GatewayServer;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class AutoSaveTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<ulong> Saved = new List<ulong>();
        public void SendToGateway(ReadOnlySpan<byte> packet)
        {
            if (ZoneStateSave.TryRead(packet, out ZoneStateSave s) && s.State.Interim)
                Saved.Add(s.State.CharId);
        }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) { }
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { }
    }

    // 연결이 끊긴(보내지 못하는) 링크: 퇴장 상태는 보내지지 않고, 연결이 돌아온 뒤에 나간다.
    private sealed class FlakyLink : IZoneLink
    {
        public bool Up;
        public readonly List<ulong> Final = new List<ulong>();
        public void SendToGateway(ReadOnlySpan<byte> packet) => TrySendToGateway(packet);
        public bool TrySendToGateway(ReadOnlySpan<byte> packet)
        {
            if (!Up)
                return false;
            if (ZoneStateSave.TryRead(packet, out ZoneStateSave s) && !s.State.Interim)
                Final.Add(s.State.CharId);
            return true;
        }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) { }
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "PetTier.json"))) return p;
        }
        return null;
    }

    private static readonly PropertyInfo Dirty = typeof(ZonePlayer).GetProperty("SaveDirty", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static bool IsDirty(ZonePlayer p) => (bool)Dirty.GetValue(p)!;
    private static void SetDirty(ZonePlayer p, bool v) => Dirty.SetValue(p, v);

    private static void CheckVersionWire()
    {
        PlayerState state = new PlayerState { CharId = 1, OwnershipEpoch = 11, SaveRevision = 3 };
        byte[] packet = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = state }.Write(packet);
        Program.Check("상태 버전 왕복", ZoneStateSave.TryRead(packet, out ZoneStateSave decoded) && decoded.State.OwnershipEpoch == 11 && decoded.State.SaveRevision == 3);
        Program.Check("Epoch 우선 비교", PlayerState.CompareVersion(state, new PlayerState { OwnershipEpoch = 10, SaveRevision = 999 }) > 0);
        Program.Check("Revision 비교", PlayerState.CompareVersion(state, new PlayerState { OwnershipEpoch = 11, SaveRevision = 4 }) < 0);
        PlayerState clone = Game.Persistence.PlayerStateCopy.Clone(state);
        Program.Check("상태 버전 복사", clone.OwnershipEpoch == 11 && clone.SaveRevision == 3);
        byte[] legacy = packet.AsSpan(0, packet.Length - PlayerState.VersionBlockSize).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(legacy, (ushort)legacy.Length);
        Program.Check("이전 저널 호환", ZoneStateSave.TryRead(legacy, out ZoneStateSave old) && old.State.OwnershipEpoch == 0 && old.State.SaveRevision == 0);
        Program.Check("잘린 버전 거부", !ZoneStateSave.TryRead(packet.AsSpan(0, packet.Length - 1), out _));
        Program.Check("저장 패킷을 복원으로 읽지 않는다", !ZoneStateRestore.TryRead(packet, out _));
        byte[] restore = new byte[ZoneStateRestore.PacketSize];
        new ZoneStateRestore { State = state }.Write(restore);
        Program.Check("복원 왕복 및 종류 검증", ZoneStateRestore.TryRead(restore, out ZoneStateRestore restored) && restored.State.CharId == 1 && !ZoneStateSave.TryRead(restore, out _));
        Program.Check("이전 저장 패킷도 종류 검증", !ZoneStateRestore.TryRead(legacy, out _));
        byte[] owned = new byte[ZoneOwnedSave.PacketSize];
        Guid transfer = Guid.NewGuid();
        new ZoneOwnedSave { State = state, TransferId = transfer, Release = true }.Write(owned);
        byte[] original = (byte[])owned.Clone();
        Program.Check("소유권 저장 왕복 및 원본 유지", ZoneOwnedSave.TryRead(owned, out ZoneOwnedSave ownedDecoded) && ownedDecoded.TransferId == transfer && ownedDecoded.State.SaveRevision == 3 && owned.AsSpan().SequenceEqual(original));
        state.SaveRevision = 0;
        byte[] ownedRestore = new byte[ZoneOwnedRestore.PacketSize];
        new ZoneOwnedRestore { State = state, TransferId = transfer }.Write(ownedRestore);
        Program.Check("소유권 복원 왕복", ZoneOwnedRestore.TryRead(ownedRestore, out ZoneOwnedRestore ownedRestored) && ownedRestored.TransferId == transfer && ownedRestored.State.OwnershipEpoch == 11);
    }

    private static void CheckSnapshotCopy()
    {
        PlayerState state = new PlayerState { CharId = 1, Interim = true };
        state.Wallet.Add(new KeyValuePair<uint, uint>(1, 100));
        state.Items.Add(new KeyValuePair<uint, uint>(9, 2));
        state.Items.Add(new KeyValuePair<uint, uint>(3, 4));
        state.Skills.Add(new KeyValuePair<uint, byte>(5, 1));
        MailRecord mail = new MailRecord { MailId = 1 };
        mail.Rewards.Add(new KeyValuePair<uint, uint>(7, 8));
        state.Mails.Add(mail);
        QuestRecord quest = new QuestRecord(1, 2);
        quest.Progress[0] = 3;
        state.Quests.Add(quest);
        PlayerState copy = Game.Persistence.PlayerStateCopy.Clone(state);
        state.Wallet.Clear();
        state.Items.Clear();
        state.Skills.Clear();
        mail.Rewards.Clear();
        quest.Progress[0] = 0;
        Program.Check("snapshot copy order and isolation", copy.Interim && copy.Wallet.Count == 1 && copy.Items.Count == 2 && copy.Items[0].Key == 9 && copy.Items[1].Key == 3 && copy.Skills.Count == 1 && copy.Mails[0].Rewards.Count == 1 && copy.Quests[0].Progress[0] == 3);
    }

    public static void Run()
    {
        CheckVersionWire();
        CheckSnapshotCopy();
        string? data = FindData();
        HeroData? heroes = data == null ? null : GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = data == null ? null : GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data!, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data!, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data!, currencies);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null) { Program.Check("주기 저장: GameData", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;

        const int N = 90;
        List<ZonePlayer> players = new List<ZonePlayer>();
        for (int i = 0; i < N; ++i)
        {
            ulong c = 770000UL + (ulong)i;
            zone.HandleCharName(c, "저장" + i);
            zone.HandleRestore(new PlayerState { CharId = c, HeroId = 1, Level = 5 });
            zone.HandleEnter(9700UL + (ulong)i, c, 1);
            players.Add((ZonePlayer)zone.FindEntityBase(c)!);
        }
        foreach (ZonePlayer p in players) SetDirty(p, true);
        link.Saved.Clear();

        MethodInfo auto = typeof(BattleZone).GetMethod("AutoSave", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo nowField = typeof(Zone).GetField("_nowMs", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ulong now = 1_000_000;
        nowField.SetValue(zone, (long)now);
        auto.Invoke(zone, null);
        int first = link.Saved.Count;
        Program.Check("주기 저장: 첫 조각은 전원이 아니라 일부만 저장", first > 0 && first < N / 2);

        auto.Invoke(zone, null);
        Program.Check("주기 저장: 같은 시각에 다시 불러도 더 저장하지 않는다", link.Saved.Count == first);

        for (int s = 1; s < 30; ++s)
        {
            now += 1000;
            nowField.SetValue(zone, (long)now);
            auto.Invoke(zone, null);
        }
        HashSet<ulong> once = new HashSet<ulong>(link.Saved);
        Program.Check("주기 저장: 한 바퀴(30초) 안에 바뀐 플레이어 전원이 한 번씩 저장", link.Saved.Count == N && once.Count == N);
        Program.Check("주기 저장: 저장한 플레이어는 변경 표시가 꺼진다", !players.Exists(IsDirty));

        SetDirty(players[0], true);
        int before = link.Saved.Count;
        for (int s = 0; s < 30; ++s)
        {
            now += 1000;
            nowField.SetValue(zone, (long)now);
            auto.Invoke(zone, null);
        }
        Program.Check("주기 저장: 다시 바뀐 플레이어는 다음 바퀴에 저장", link.Saved.Count == before + 1 && link.Saved[^1] == players[0].Id);
    }

    /// <summary>연결이 끊긴 동안 나간 플레이어의 최종 상태는 잃지 않고, 재등록 뒤 보낸다. 그 사이 같은 캐릭터가 다시 들어왔으면 보내지 않는다.</summary>
    public static void RunLinkDown()
    {
        string? data = FindData();
        HeroData? heroes = data == null ? null : GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = data == null ? null : GameDataLoader.LoadMonsters(data);
        if (heroes == null || monsters == null) { Program.Check("끊긴 링크: GameData", false); return; }

        FlakyLink link = new FlakyLink { Up = true };
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig());
        zone.GuardEnabled = false;

        zone.HandleEnter(9801, 880001, 1);
        zone.HandleEnter(9802, 880002, 1);
        Program.Check("끊긴 링크: 입장", zone.FindEntityBase(880001) != null && zone.FindEntityBase(880002) != null);

        link.Up = false;
        zone.HandleLeave(9801, 880001);
        zone.HandleLeave(9802, 880002);
        Program.Check("끊긴 링크: 보내지 못한 퇴장 상태는 나가지 않는다", link.Final.Count == 0);

        zone.HandleEnter(9803, 880002, 1);          // 같은 캐릭터가 다시 들어왔다: 더 새로운 상태가 있다
        zone.FlushOrphanStates();
        Program.Check("끊긴 링크: 재전송 실패 후에도 상태 유지", link.Final.Count == 0);
        link.Up = true;
        zone.FlushOrphanStates();
        int sent = link.Final.Count;
        zone.FlushOrphanStates();
        Program.Check("끊긴 링크: 송신 성공 후 중복 재전송 없음", link.Final.Count == sent);
        Program.Check("끊긴 링크: 재등록 뒤 잃은 상태를 보낸다", link.Final.Contains(880001));
        Program.Check("끊긴 링크: 그 사이 다시 들어온 캐릭터의 옛 상태는 보내지 않는다", !link.Final.Contains(880002));
    }

    /// <summary>다른 존에 이미 들어간 캐릭터에게 이전 존의 늦은 상태는 옛것이라 받지 않는다.</summary>
    public static void RunStaleState()
    {
        GatewayServerMain gw = new GatewayServerMain();
        MethodInfo stale = typeof(GatewayServerMain).GetMethod("IsSupersededZoneState", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo chars = typeof(GatewayServerMain).GetField("_chars", BindingFlags.NonPublic | BindingFlags.Instance)!;
        FieldInfo clients = typeof(GatewayServerMain).GetField("_clients", BindingFlags.NonPublic | BindingFlags.Instance)!;
        bool Check(uint from, ulong ch) => (bool)stale.Invoke(gw, new object[] { from, ch })!;

        Program.Check("옛 상태: 접속 기록이 없으면(끊긴 캐릭터) 늘 받는다", !Check(1, 990001));

        GatewayClientSession c = new GatewayClientSession(gw);
        ((System.Collections.Concurrent.ConcurrentDictionary<ulong, ulong>)chars.GetValue(gw)!)[990001] = c.ClientSessionId;
        ((System.Collections.Concurrent.ConcurrentDictionary<ulong, GatewayClientSession>)clients.GetValue(gw)!)[c.ClientSessionId] = c;
        Program.Check("옛 상태: 어느 존에도 없으면 받는다", !Check(1, 990001));

        typeof(GatewayClientSession).GetMethod("TryAssignZone", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(c, new object[] { 2u });
        Program.Check("옛 상태: 같은 존에서 온 것은 받는다", !Check(2, 990001));
        Program.Check("옛 상태: 다른 존에 들어가 있으면 이전 존의 상태는 버린다", Check(1, 990001));
    }
}
