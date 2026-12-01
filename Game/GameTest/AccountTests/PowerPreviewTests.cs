// 전투력 미리보기 시험: 패킷 형식, 관리 명령이 꺼져 있어도 답한다, 지금 값 = 영웅이 받은 전투력,
// 판다 장착/한 레벨 업 미리보기가 실제로 그렇게 했을 때의 전투력 변화와 같다, 최대 레벨 표시, 모르는 종류/짧은 패킷.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class PowerPreviewTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == PowerPreviewPacketType.Res) ++n; return n; }
        public ZcPowerInfoRes LastInfo(ulong sid)
        {
            ZcPowerInfoRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PowerInfoPacketType.Res)
                    ZcPowerInfoRes.TryRead(s.Data, out r);
            return r;
        }
        public int InfoCount(ulong sid) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == PowerInfoPacketType.Res) ++n; return n; }
        public ZcPowerPreviewRes Last(ulong sid)
        {
            ZcPowerPreviewRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == PowerPreviewPacketType.Res)
                    ZcPowerPreviewRes.TryRead(s.Data, out r);
            return r;
        }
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

    public static void Run()
    {
        Packets();
        Zone();
        Info();
    }

    private static void Packets()
    {
        byte[] q = new byte[ZcPowerPreviewReq.Size];
        new ZcPowerPreviewReq { Kind = (byte)PowerPreviewKind.Pets }.Write(q);
        Program.Check("미리보기 요청: 크기 8, 타입 2073, 종류 1", q.Length == 8 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(0)) == 8 && BinaryPrimitives.ReadUInt16LittleEndian(q.AsSpan(2)) == 2073 && q[4] == 1
            && ZcPowerPreviewReq.TryRead(q, out ZcPowerPreviewReq qr) && qr.Kind == 1 && !ZcPowerPreviewReq.TryRead(q.AsSpan(0, 7), out _));

        ZcPowerPreviewRes res = new ZcPowerPreviewRes
        {
            Result = 0, Kind = 1, Count = 2, Current = 12345,
            Pets = new[] { new PowerPreviewPet { Tier = 1, Flags = 0, EquipDelta = 0, LevelDelta = 45 }, new PowerPreviewPet { Tier = 3, Flags = PowerPreviewPet.FlagMaxLevel, EquipDelta = -120, LevelDelta = -120 } },
        };
        byte[] b = new byte[ZcPowerPreviewRes.Size];
        res.Write(b);
        Program.Check("미리보기 응답: 크기 72, 타입 2074", b.Length == 72 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(0)) == 72 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)) == 2074);
        bool ok = ZcPowerPreviewRes.TryRead(b, out ZcPowerPreviewRes g);
        Program.Check("미리보기 응답: 왕복(음수 변화와 최대 레벨 표시 포함)", ok && g.Count == 2 && g.Current == 12345 && g.Pets![0].LevelDelta == 45 && g.Pets[1].Tier == 3 && g.Pets[1].EquipDelta == -120
            && (g.Pets[1].Flags & PowerPreviewPet.FlagMaxLevel) != 0);
        b[6] = 6;
        Program.Check("미리보기 응답: 칸 수가 최대를 넘으면 거절한다", !ZcPowerPreviewRes.TryRead(b, out _));
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("미리보기 구역: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null) { Program.Check("미리보기 구역: 데이터 로드", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        const ulong S = 9701, C = 990901;
        zone.HandleCharName(C, "미리보기병");
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 20 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        ZcPowerPreviewRes Ask(byte kind = (byte)PowerPreviewKind.Pets)
        {
            byte[] q = new byte[ZcPowerPreviewReq.Size];
            new ZcPowerPreviewReq { Kind = kind }.Write(q);
            zone.HandleClientPacket(S, q);
            return link.Last(S);
        }
        void Admin(AdminOp op, uint arg, long value)
        {
            byte[] buf = new byte[ZcAdminReq.Size];
            new ZcAdminReq { Op = (byte)op, Set = true, Arg = arg, Value = value }.Write(buf);
            zone.HandleClientPacket(S, buf);
        }
        void Equip(uint tier)
        {
            byte[] buf = new byte[ZcPetEquipReq.Size];
            new ZcPetEquipReq { Tier = (byte)tier }.Write(buf);
            zone.HandleClientPacket(S, buf);
        }
        static PowerPreviewPet Find(ZcPowerPreviewRes r, uint tier)
        {
            for (int i = 0; r.Pets != null && i < r.Count; ++i) if (r.Pets[i].Tier == tier) return r.Pets[i];
            return default;
        }

        Program.Check("미리보기: 관리 명령이 꺼져 있어도 답한다(지금 값 = 영웅이 받은 전투력)", !zone.AdminEnabled && Ask().Result == 0 && link.Last(S).Current == p.CombatPower && p.CombatPower > 0);

        uint equipped = p.Pets.Equipped;
        Program.Check("미리보기: 장착한 판다가 있고 그 판다의 장착 변화는 0이다", equipped != 0 && Find(Ask(), equipped).Tier == equipped && Find(link.Last(S), equipped).EquipDelta == 0);

        // 판다 하나를 더 준다(관리 명령은 시험 준비용으로만 켠다). 미리보기는 그 판다를 장착했을 때의 실제 변화와 같아야 한다.
        zone.AdminEnabled = true;
        uint other = 0;
        for (uint t = 1; t <= (uint)PetRules.MaxTier && other == 0; ++t)
            if (t != equipped && pets.FindTier(t) != null && !p.Pets.Owns(t)) { Admin(AdminOp.PetGive, t, 0); if (p.Pets.Owns(t)) other = t; }
        zone.AdminEnabled = false;
        if (other == 0) { Program.Check("미리보기: 장착해 볼 다른 판다를 준비했다", false); return; }

        uint before = p.CombatPower;
        PowerPreviewPet pe = Find(Ask(), other);
        Program.Check("미리보기: 다른 판다가 목록에 있고 지금 값이 그대로다", pe.Tier == other && link.Last(S).Current == before);
        Equip(other);
        Program.Check("미리보기: 장착 변화 예측 = 실제로 장착했을 때의 전투력 변화", p.Pets.Equipped == other && (long)p.CombatPower - before == pe.EquipDelta);

        // 한 레벨 오르면: 예측 = 실제로 올렸을 때의 변화
        before = p.CombatPower;
        PowerPreviewPet pl = Find(Ask(), other);
        uint lv = p.Pets.LevelOf(other);
        Program.Check("미리보기: 장착 중인 판다는 장착 변화 0, 최대 레벨이 아니면 오를 수 있다", pl.EquipDelta == 0 && (pl.Flags & PowerPreviewPet.FlagMaxLevel) == 0 && lv < pets.MaxLevel);
        zone.AdminEnabled = true;
        Admin(AdminOp.PetLevel, other, lv + 1);
        zone.AdminEnabled = false;
        Program.Check("미리보기: 한 레벨 변화 예측 = 실제로 올렸을 때의 전투력 변화", p.Pets.LevelOf(other) == lv + 1 && (long)p.CombatPower - before == pl.LevelDelta);

        // 최대 레벨이면 표시가 켜지고 레벨 변화는 장착 변화와 같다(오를 레벨이 없다)
        zone.AdminEnabled = true;
        Admin(AdminOp.PetLevel, other, pets.MaxLevel);
        zone.AdminEnabled = false;
        PowerPreviewPet pm = Find(Ask(), other);
        Program.Check("미리보기: 최대 레벨 표시", p.Pets.LevelOf(other) == pets.MaxLevel && (pm.Flags & PowerPreviewPet.FlagMaxLevel) != 0 && pm.LevelDelta == pm.EquipDelta);

        // 되돌려 보는 쪽: 처음 판다로 바꾸면 변화가 음수일 수 있다 -> 부호 있는 값으로 온다
        before = p.CombatPower;
        PowerPreviewPet back = Find(Ask(), equipped);
        Equip(equipped);
        Program.Check("미리보기: 낮아지는 변화는 음수로 온다(실제와 같다)", p.Pets.Equipped == equipped && (long)p.CombatPower - before == back.EquipDelta && back.EquipDelta < 0);

        int n = link.Count(S);
        Ask(9);
        ZcPowerPreviewRes bad = link.Last(S);
        Program.Check("미리보기: 모르는 종류는 BadKind 만 돌려준다", link.Count(S) == n + 1 && bad.Result == (byte)PowerPreviewResult.BadKind && bad.Count == 0 && bad.Current == 0);

        zone.HandleClientPacket(S, new byte[] { 6, 0, 0x19, 0x08, 1, 0 });
        Program.Check("미리보기: 짧은 요청은 응답 없이 버린다", link.Count(S) == n + 1);
    }

    private static void Info()
    {
        // 패킷
        ZcPowerInfoRes info = new ZcPowerInfoRes
        {
            Result = 0, Count = 2, Current = 9000, Stage0 = 5000, Stage1 = 6000, Stage2 = 7000, Stage3 = 7000, Stage4 = 8000,
            Terms = new CombatSimTerms { Offense = 4000.5, Defense = 2000, Hp = 1500, Mp = 500, Regen = 500, Skill = 500, Total = 9000 },
            Paths = new[] { new PowerInfoPath { Kind = (byte)PowerPathKind.PetEquip, Arg = 3, Delta = 321 }, new PowerInfoPath { Kind = (byte)PowerPathKind.Rank, Arg = 2, Delta = 45 } },
        };
        byte[] b = new byte[ZcPowerInfoRes.Size];
        info.Write(b);
        Program.Check("전투력 정보: 크기 124, 타입 2076", b.Length == 124 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(0)) == 124 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)) == 2076);
        bool ok = ZcPowerInfoRes.TryRead(b, out ZcPowerInfoRes g);
        Program.Check("전투력 정보: 왕복(단계, 항목, 길)", ok && g.Current == 9000 && g.Stage3 == 7000 && g.Stage4 == 8000 && g.Terms.Offense == 4000.5 && g.Terms.Total == 9000 && g.Count == 2
            && g.Paths![0].Kind == 3 && g.Paths[0].Arg == 3 && g.Paths[0].Delta == 321 && g.Paths[1].Kind == 4 && g.Paths[1].Delta == 45);
        byte[] rq = new byte[ZcPowerInfoReq.Size];
        new ZcPowerInfoReq().Write(rq);
        Program.Check("전투력 정보 요청: 크기 8, 타입 2075", rq.Length == 8 && BinaryPrimitives.ReadUInt16LittleEndian(rq.AsSpan(2)) == 2075 && ZcPowerInfoReq.TryRead(rq, out _) && !ZcPowerInfoReq.TryRead(rq.AsSpan(0, 7), out _));
        b[5] = 6;
        Program.Check("전투력 정보: 길 수가 최대를 넘으면 거절한다", !ZcPowerInfoRes.TryRead(b, out _));

        string? data = FindData();
        if (data == null) { Program.Check("전투력 정보 구역: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        EquipData? equips = GameDataLoader.LoadEquips(data);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null || equips == null) { Program.Check("전투력 정보 구역: 데이터 로드", false); return; }

        RankData ranks = new RankData();
        ranks.Add(new RankRow { Rank = 0, Name = "훈련병", MinLevel = 1 });
        ranks.Add(new RankRow { Rank = 1, Name = "이병", MinLevel = 1, Merit = 0, AttackPermille = 500, DefensePermille = 500, HpPermille = 500 });
        ranks.Add(new RankRow { Rank = 2, Name = "일병", MinLevel = 5, Merit = 100, AttackPermille = 1000, DefensePermille = 1000, HpPermille = 1000 });

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 10, DefenseWeight = 5, MaxHpWeight = 1, MaxMpWeight = 0.5, RegenWeight = 2, SkillWeight = 20 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.Ranks = ranks;
        zone.Equips = equips;
        const ulong S = 9702, C = 990902;
        zone.HandleCharName(C, "정보병");
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 20 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        ZcPowerInfoRes Ask()
        {
            byte[] q = new byte[ZcPowerInfoReq.Size];
            new ZcPowerInfoReq().Write(q);
            zone.HandleClientPacket(S, q);
            return link.LastInfo(S);
        }
        void Admin(AdminOp op, uint arg, long value)
        {
            byte[] buf = new byte[ZcAdminReq.Size];
            new ZcAdminReq { Op = (byte)op, Set = true, Arg = arg, Value = value }.Write(buf);
            zone.HandleClientPacket(S, buf);
        }
        static PowerInfoPath Path(ZcPowerInfoRes r, PowerPathKind kind, uint arg = 0)
        {
            for (int i = 0; r.Paths != null && i < r.Count; ++i) if (r.Paths[i].Kind == (byte)kind && r.Paths[i].Arg == arg) return r.Paths[i];
            return default;
        }

        ZcPowerInfoRes a = Ask();
        Program.Check("전투력 정보: 관리 명령이 꺼져 있어도 답하고 지금 값 = 영웅이 받은 전투력", !zone.AdminEnabled && a.Result == 0 && a.Current == p.CombatPower && a.Current > 0 && a.Terms.Total == a.Current);
        Program.Check("전투력 정보: 단계가 올라갈수록 전투력이 줄지 않는다(기본 <= 레벨 <= 판다 <= 장비 <= 계급 <= 지금)", a.Stage0 <= a.Stage1 && a.Stage1 <= a.Stage2 && a.Stage2 <= a.Stage3 && a.Stage3 <= a.Stage4 && a.Stage4 <= a.Current);
        Program.Check("전투력 정보: 레벨 20 영웅은 레벨에서 전투력이 오르고(판다는 1레벨이라 보정이 정수 0으로 내림될 수 있다) 장비/계급은 0 이다", a.Stage1 > a.Stage0 && a.Stage2 >= a.Stage1 && a.Stage3 == a.Stage2 && a.Stage4 == a.Stage3);
        long skillPart = (long)a.Current - a.Stage4;
        Program.Check("전투력 정보: 스킬 몫 = 지금 - 최종 단계(스킬 수 x 가중치와 같다)", skillPart >= 0 && Math.Abs(skillPart - p.Skills.Count * weights.SkillWeight) <= 1);
        bool sorted = a.Count > 0 && a.Count <= ZcPowerInfoRes.MaxPaths, positive = true;
        for (int i = 0; i < a.Count; ++i) { positive &= a.Paths![i].Delta > 0; if (i > 0) sorted &= a.Paths[i - 1].Delta >= a.Paths[i].Delta; }
        Program.Check("전투력 정보: 길은 모두 전투력이 오르는 것이고 큰 순서다", sorted && positive);

        // 길마다 예측 = 실제로 그렇게 했을 때의 전투력 변화
        PowerInfoPath lv = Path(a, PowerPathKind.HeroLevel);
        PowerInfoPath rk = Path(a, PowerPathKind.Rank, 1);
        uint before = p.CombatPower;
        zone.AdminEnabled = true;
        Admin(AdminOp.HeroLevel, 0, p.Level + 1);
        zone.AdminEnabled = false;
        Program.Check("전투력 정보: 레벨 업 길의 예측 = 실제 변화", lv.Kind == (byte)PowerPathKind.HeroLevel && p.Level == 21 && (long)p.CombatPower - before == lv.Delta);

        a = Ask();
        rk = Path(a, PowerPathKind.Rank, 1);
        before = p.CombatPower;
        zone.AdminEnabled = true;
        Admin(AdminOp.Rank, 0, 1);
        zone.AdminEnabled = false;
        Program.Check("전투력 정보: 진급 길의 예측(다음 계급 번호 포함) = 실제 변화", rk.Kind == (byte)PowerPathKind.Rank && p.Rank == 1 && (long)p.CombatPower - before == rk.Delta);
        a = Ask();
        Program.Check("전투력 정보: 진급한 뒤에는 그 계급 길이 없고 다음 계급(2)이 나온다", Path(a, PowerPathKind.Rank, 1).Kind == 0 && Path(a, PowerPathKind.Rank, 2).Kind == (byte)PowerPathKind.Rank && a.Stage4 > a.Stage3);

        uint tier = p.Pets.Equipped;
        PowerInfoPath pl = Path(a, PowerPathKind.PetLevel, tier);
        before = p.CombatPower;
        zone.AdminEnabled = true;
        Admin(AdminOp.PetLevel, tier, p.Pets.LevelOf(tier) + 1);
        zone.AdminEnabled = false;
        Program.Check("전투력 정보: 장착한 판다 레벨 업 길의 예측 = 실제 변화", pl.Kind == (byte)PowerPathKind.PetLevel && (long)p.CombatPower - before == pl.Delta);

        // 장비: 입으면 장비 단계에서 오른다(길에는 아직 나오지 않는다 - 장비를 얻는 경로가 없다)
        a = Ask();
        uint s3 = a.Stage3, s2 = a.Stage2;
        zone.AdminEnabled = true;
        Admin(AdminOp.EquipGive, 0, 3);
        Admin(AdminOp.Equip, 0, 3);
        zone.AdminEnabled = false;
        a = Ask();
        Program.Check("전투력 정보: 장비를 입으면 장비 단계 몫이 생긴다(판다 단계는 그대로)", s3 == s2 && a.Stage2 == s2 && a.Stage3 > a.Stage2 && a.Stage4 >= a.Stage3 && a.Current == p.CombatPower);

        // 최대 레벨 영웅은 레벨 업 길이 없다
        zone.AdminEnabled = true;
        Admin(AdminOp.HeroLevel, 0, levels.MaxLevel);
        zone.AdminEnabled = false;
        Program.Check("전투력 정보: 최대 레벨이면 레벨 업 길이 없다", p.Level == levels.MaxLevel && Path(Ask(), PowerPathKind.HeroLevel).Kind == 0);

        int n = link.InfoCount(S);
        zone.HandleClientPacket(S, new byte[] { 6, 0, 0x1B, 0x08, 0, 0 });
        Program.Check("전투력 정보: 짧은 요청은 응답 없이 버린다", link.InfoCount(S) == n);
    }
}
