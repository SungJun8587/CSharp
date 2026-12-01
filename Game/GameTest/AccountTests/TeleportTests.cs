// 순간이동 캡슐 시험(서버): 검사 순서와 실패해도 수량/재사용 대기가 그대로인지, 성공하면 목적지 곁으로 가는지, 전투/기절/가까운 거리 차단.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class TeleportTests
{
    private sealed class RecordingLink : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public ZcTeleportRes Last(ulong sid)
        {
            ZcTeleportRes r = default;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == TeleportPacketType.Res) ZcTeleportRes.TryRead(s.Data, out r);
            return r;
        }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public ZcInventoryNotify LastInventory(ulong sid)
        {
            ZcInventoryNotify r = default;
            foreach (var s in Sent) if (s.Sid == sid && s.Type == ItemPacketType.Inventory) ZcInventoryNotify.TryRead(s.Data, out r);
            return r;
        }
        public int Count(ulong sid) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == TeleportPacketType.Res) ++n; return n; }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Consumable.json"))) return p;
        }
        return null;
    }

    private static void Combat(ZonePlayer pl, ulong until) => typeof(ZonePlayer).GetProperty("CombatUntilMs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(pl, until);

    public static void Run()
    {
        string? data = FindData();
        if (data == null) { Program.Check("순간이동 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null)
        {
            Program.Check("순간이동 존: 데이터 로드", false);
            return;
        }
        ConsumableTemplate? cap = cons.Find(1201);
        Program.Check("순간이동 데이터: 1201 은 Teleport 소모품", cap != null && cap.Teleport && cap.CooldownMs == 3000);

        RecordingLink link = new RecordingLink();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        BattleZone zone = null!;
        NpcData npcs = new NpcData();
        BattleZone NewZone()
        {
            BattleZone z = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop, npcs);
            z.GuardEnabled = false;
            return z;
        }
        // 존 번호를 알아야 같은 존 NPC 를 만들 수 있어서 먼저 존을 만든다.
        zone = NewZone();
        using BattleZone zoneHolder = zone;
        npcs.Add(new NpcData.Npc { Id = 1, ZoneId = zone.ZoneId, X = 700, Y = 500, Kind = NpcKind.Talk });      // 멀다(200)
        npcs.Add(new NpcData.Npc { Id = 2, ZoneId = zone.ZoneId, X = 510, Y = 500, Kind = NpcKind.Talk });      // 가깝다(10)
        npcs.Add(new NpcData.Npc { Id = 3, ZoneId = zone.ZoneId + 1, X = 700, Y = 500, Kind = NpcKind.Talk });  // 다른 존

        void Tp(ulong sid, byte kind, uint item, uint target, float x = 0, float y = 0)
        {
            byte[] b = new byte[ZcTeleportReq.Size];
            new ZcTeleportReq { Kind = kind, ItemId = item, TargetId = target, X = x, Y = y }.Write(b);
            zone.HandleClientPacket(sid, b);
        }

        const ulong S = 9901, C = 993001;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 12 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        Vec2 home = p.Pos;
        void Ready() { p.ItemReadyAt(cap!.CooldownKey) = 0; }
        void Reset() { Ready(); Combat(p, 0); }

        Tp(S, (byte)TeleportKind.Npc, 1201, 1);
        Program.Check("순간이동 존: 캡슐이 없으면 NotOwned", link.Last(S).Result == (byte)TeleportResult.NotOwned);
        p.Inventory.TryAdd(1201, 5, out _);
        Tp(S, (byte)TeleportKind.Npc, 1001, 1);
        Program.Check("순간이동 존: 캡슐이 아닌 아이템은 NotUsable(수량 그대로)", link.Last(S).Result == (byte)TeleportResult.NotUsable && p.Inventory.GetCount(1201) == 5);
        Tp(S, (byte)TeleportKind.Npc, 1201, 99);
        Program.Check("순간이동 존: 모르는 NPC 는 NoTarget, 수량/대기 그대로", link.Last(S).Result == (byte)TeleportResult.NoTarget && p.Inventory.GetCount(1201) == 5 && p.ItemReadyAt(cap!.CooldownKey) == 0);
        Tp(S, (byte)TeleportKind.Npc, 1201, 3);
        Program.Check("순간이동 존: 다른 존 NPC 는 NoTarget", link.Last(S).Result == (byte)TeleportResult.NoTarget);
        Tp(S, (byte)TeleportKind.Boss, 1201, 0, 100, 100);
        Program.Check("순간이동 존: 보스 출현 위치가 없으면 NoTarget", link.Last(S).Result == (byte)TeleportResult.NoTarget && p.Inventory.GetCount(1201) == 5);
        Tp(S, 77, 1201, 1);
        Program.Check("순간이동 존: 모르는 종류는 NoTarget", link.Last(S).Result == (byte)TeleportResult.NoTarget);

        Tp(S, (byte)TeleportKind.Npc, 1201, 2);
        Program.Check("순간이동 존: 가까운 NPC(10)는 TooClose, 수량/대기/위치 그대로", link.Last(S).Result == (byte)TeleportResult.TooClose && p.Inventory.GetCount(1201) == 5 && p.ItemReadyAt(cap.CooldownKey) == 0 && p.Pos.X == home.X && p.Pos.Y == home.Y);

        Combat(p, ulong.MaxValue);
        Tp(S, (byte)TeleportKind.Npc, 1201, 1);
        Program.Check("순간이동 존: 전투 중이면 InCombat, 수량/대기/위치 그대로", link.Last(S).Result == (byte)TeleportResult.InCombat && p.Inventory.GetCount(1201) == 5 && p.ItemReadyAt(cap.CooldownKey) == 0 && p.Pos.X == home.X);
        Combat(p, 0);

        StatusTemplate? stun = heroes.FindStatus(7);
        Program.Check("순간이동 데이터: 기절 상태 7", stun != null);
        if (stun != null)
        {
            zone.ApplyStatus(p, stun, p);
            Tp(S, (byte)TeleportKind.Npc, 1201, 1);
            Program.Check("순간이동 존: 기절 중이면 Disabled, 수량/대기/위치 그대로", link.Last(S).Result == (byte)TeleportResult.Disabled && p.Inventory.GetCount(1201) == 5 && p.ItemReadyAt(cap.CooldownKey) == 0 && p.Pos.X == home.X);
        }

        Reset();
        // 기절이 풀릴 때까지 기다리지 않도록 새 캐릭터로 정상 경로를 본다.
        const ulong S2 = 9902, C2 = 993002;
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 12 });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer q = (ZonePlayer)zone.FindEntityBase(C2)!;
        q.Inventory.TryAdd(1201, 2, out _);
        int invBefore = link.Count(S2, ItemPacketType.Inventory);
        Tp(S2, (byte)TeleportKind.Npc, 1201, 1);
        ZcTeleportRes r = link.Last(S2);
        Program.Check("순간이동 존: 성공하면 줄어든 가방 현황이 따라온다(뷰어 캡슐 개수 갱신)", link.Count(S2, ItemPacketType.Inventory) == invBefore + 1 && link.LastInventory(S2).Counts.Length > 0 && Array.IndexOf(link.LastInventory(S2).ItemIds, 1201u) >= 0 && link.LastInventory(S2).Counts[Array.IndexOf(link.LastInventory(S2).ItemIds, 1201u)] == 1);
        float dx = q.Pos.X - 700f, dy = q.Pos.Y - 500f, d = MathF.Sqrt(dx * dx + dy * dy);
        Program.Check("순간이동 존: 멀리 있는 NPC 곁으로 간다(2.4 둘레), 캡슐 1개 소모, 재사용 대기 시작", r.Result == 0 && r.Remaining == 1 && q.Inventory.GetCount(1201) == 1 && d >= 2.3f && d <= 5.0f && r.ItemId == 1201 && q.ItemReadyAt(cap.CooldownKey) > 0);
        int n = link.Count(S2);
        Tp(S2, (byte)TeleportKind.Npc, 1201, 1);
        Program.Check("순간이동 존: 바로 또 쓰면 Cooldown(남은 시간 안내), 수량 그대로", link.Last(S2).Result == (byte)TeleportResult.Cooldown && link.Last(S2).CooldownMs > 0 && link.Count(S2) == n + 1 && q.Inventory.GetCount(1201) == 1);
        q.ItemReadyAt(cap.CooldownKey) = 0;
        Tp(S2, (byte)TeleportKind.Npc, 1201, 1);
        Program.Check("순간이동 존: 이미 도착한 곳(가까움)은 TooClose, 수량 그대로", link.Last(S2).Result == (byte)TeleportResult.TooClose && q.Inventory.GetCount(1201) == 1);
        Tp(S2, (byte)TeleportKind.Npc, 1201, 2);
        Program.Check("순간이동 존: 다른 NPC(190 거리)로는 다시 갈 수 있다", link.Last(S2).Result == (byte)TeleportResult.Ok && q.Inventory.GetCount(1201) == 0);
        byte[] bad = new byte[ZcTeleportReq.Size];
        new ZcTeleportReq { Kind = (byte)TeleportKind.Boss, ItemId = 1201, X = float.NaN, Y = 0 }.Write(bad);
        int before = link.Count(S2);
        zone.HandleClientPacket(S2, bad);
        Program.Check("순간이동 존: 좌표가 NaN 이면 응답 없이 거절", link.Count(S2) == before);

        // 차원의 문지기: NPC 표에 없고 관문(ZoneLink)마다 뷰어가 세우므로 서버가 관문에서 그 자리를 계산한다.
        zone.SetGateLinks(new List<ZoneGateLink> { new ZoneGateLink { Edge = 'E', Pos = 500, Width = 24, TargetZone = zone.ZoneId + 1 } }, 0, 0, 1000, 1000);
        uint keeper = 0x40000000u + zone.ZoneId * 16u;
        q.Inventory.TryAdd(1201, 1, out _);
        q.ItemReadyAt(cap.CooldownKey) = 0;
        Tp(S2, (byte)TeleportKind.Npc, 1201, keeper + 1);
        Program.Check("순간이동 존: 없는 관문 순번의 문지기는 NoTarget, 수량 그대로", link.Last(S2).Result == (byte)TeleportResult.NoTarget && q.Inventory.GetCount(1201) == 1);
        Tp(S2, (byte)TeleportKind.Npc, 1201, 0x40000000u + (zone.ZoneId + 1) * 16u);
        Program.Check("순간이동 존: 다른 존의 문지기는 NoTarget", link.Last(S2).Result == (byte)TeleportResult.NoTarget && q.Inventory.GetCount(1201) == 1);
        Tp(S2, (byte)TeleportKind.Npc, 1201, keeper);
        float kx = q.Pos.X - 998.4f, ky = q.Pos.Y - 500f, kd = MathF.Sqrt(kx * kx + ky * ky);
        Program.Check("순간이동 존: 차원의 문지기 곁으로 간다(관문 안쪽 깊이 6 이내), 캡슐 1개 소모", link.Last(S2).Result == 0 && q.Inventory.GetCount(1201) == 0 && kd >= 2.3f && kd <= 5.0f && 1000f - q.Pos.X <= 6f);
    }
}
