﻿﻿// 관리 도구 시험: 계급 수정(Rank/Merit)과 전투력 시험(ZcCombatSimReq/Res). 패킷 왕복, 항목 합 = 전투력, 현재 값 기본값 = 실제 전투력,
// 시험은 캐릭터를 바꾸지 않고 같은 입력으로 실제로 바꿨을 때의 전투력과 같다, 가중치 덮어쓰기와 검증, 계급 승급/강등/공적치.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;

namespace Game.AccountTests;

internal static class CombatSimTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public ZcCombatSimRes LastSim(ulong sid)
        {
            ZcCombatSimRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == CombatSimPacketType.Res)
                    ZcCombatSimRes.TryRead(s.Data, out r);
            return r;
        }
        public ZcAdminRes LastAdmin(ulong sid)
        {
            ZcAdminRes r = default;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == AdminPacketType.Res)
                    ZcAdminRes.TryRead(s.Data, out r);
            return r;
        }
        public uint LastPower(ulong sid)
        {
            uint v = 0;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == CombatPowerPacketType.Notify && ZcCombatPowerNotify.TryRead(s.Data, out ZcCombatPowerNotify n)) v = n.CombatPower;
            return v;
        }
        public ZcRankNotify? LastRank(ulong sid)
        {
            ZcRankNotify? r = null;
            foreach (var s in Sent)
                if (s.Sid == sid && s.Type == RankPacketType.Notify && ZcRankNotify.TryRead(s.Data, out ZcRankNotify n)) r = n;
            return r;
        }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "PetTier.json")) && File.Exists(Path.Combine(p, "Rank.json"))) return p;
        }
        return null;
    }

    private static RankRow Row(uint rank, string name, uint level, uint merit, uint atk = 0, uint def = 0, uint hp = 0)
        => new RankRow { Rank = rank, Name = name, MinLevel = level, Merit = merit, AttackPermille = atk, DefensePermille = def, HpPermille = hp };

    public static void Run()
    {
        Wire();
        Explain();
        Zone();
    }

    private static void Wire()
    {
        Program.Check("전투력 시험 패킷: 번호 고정(2071/2072)과 크기", CombatSimPacketType.Req == 2071 && CombatSimPacketType.Res == 2072 && ZcCombatSimReq.Size == 76 && ZcCombatSimRes.Size == 272);
        Program.Check("관리 코드: 계급/공적치 값 고정(뷰어와 같은 표)", (int)AdminOp.Rank == 9 && (int)AdminOp.Merit == 10);

        byte[] b = new byte[ZcCombatSimReq.Size];
        new ZcCombatSimReq { Flags = 3, PetTier = 4, Rank = 12, Level = 33, PetLevel = 7, SkillCount = 5, Offense = 1.5, Defense = 2.25, Hp = 3, Mp = 0.5, Regen = 2, Skill = 40, Equip = new byte[] { 1, 2, 3, 4, 5 }, AccKind = 5, AccTier = 6 }.Write(b);
        bool ok = ZcCombatSimReq.TryRead(b, out ZcCombatSimReq q);
        Program.Check("전투력 시험 패킷: 요청 왕복", ok && q.UseCurrent && q.HasWeights && q.PetTier == 4 && q.Rank == 12 && q.Level == 33 && q.PetLevel == 7 && q.SkillCount == 5
            && q.Offense == 1.5 && q.Defense == 2.25 && q.Hp == 3 && q.Mp == 0.5 && q.Regen == 2 && q.Skill == 40 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)) == 2071
            && q.Equip!.AsSpan().SequenceEqual(new byte[] { 1, 2, 3, 4, 5 }) && q.AccKind == 5 && q.AccTier == 6);

        ZcCombatSimRes r = new ZcCombatSimRes
        {
            Result = 0, PetTier = 2, Rank = 9, Level = 40, PetLevel = 11, SkillCount = 6, AttackIntervalMs = 800, HpRegen = 3, MpRegen = 4,
            Base = new CombatSimStage { MaxHp = 1, Attack = 2, Defense = 3, MaxMp = 4 }, Scaled = new CombatSimStage { MaxHp = 5, Attack = 6, Defense = 7, MaxMp = 8 },
            WithPet = new CombatSimStage { MaxHp = 9, Attack = 10, Defense = 11, MaxMp = 12 }, WithEquip = new CombatSimStage { MaxHp = 17, Attack = 18, Defense = 19, MaxMp = 20 }, Final = new CombatSimStage { MaxHp = 13, Attack = 14, Defense = 15, MaxMp = 16 },
            Equip = new byte[] { 6, 5, 4, 3, 2 }, AccKind = 4, AccTier = 3,
            WOffense = 10, WDefense = 5, WHp = 1, WMp = 0.5, WRegen = 2, WSkill = 20,
            Simulated = new CombatSimTerms { Offense = 1.25, Defense = 2, Hp = 3, Mp = 4, Regen = 5, Skill = 6, Total = 21 },
            Current = new CombatSimTerms { Offense = 7, Defense = 8, Hp = 9, Mp = 10, Regen = 11, Skill = 12, Total = 57 },
        };
        byte[] rb = new byte[ZcCombatSimRes.Size];
        r.Write(rb);
        ok = ZcCombatSimRes.TryRead(rb, out ZcCombatSimRes g);
        Program.Check("전투력 시험 패킷: 결과 왕복", ok && g.PetTier == 2 && g.Rank == 9 && g.Level == 40 && g.PetLevel == 11 && g.SkillCount == 6 && g.AttackIntervalMs == 800 && g.HpRegen == 3 && g.MpRegen == 4
            && g.Base.MaxHp == 1 && g.Scaled.Attack == 6 && g.WithPet.Defense == 11 && g.WithEquip.Attack == 18 && g.Final.MaxMp == 16 && g.WOffense == 10 && g.WSkill == 20
            && g.Equip!.AsSpan().SequenceEqual(new byte[] { 6, 5, 4, 3, 2 }) && g.AccKind == 4 && g.AccTier == 3
            && g.Simulated.Offense == 1.25 && g.Simulated.Total == 21 && g.Current.Skill == 12 && g.Current.Total == 57 && BinaryPrimitives.ReadUInt16LittleEndian(rb.AsSpan(2)) == 2072);
        // 뷰어의 패킷 코드와 바이트가 맞는지(서버가 쓴 결과를 뷰어가 읽고, 뷰어가 쓴 요청을 서버가 읽는다)
        GameViewer.Core.Protocol.ZcCombatSimRes vr = GameViewer.Core.Protocol.ZcCombatSimRes.Parse(rb);
        Program.Check("전투력 시험 패킷: 뷰어가 서버의 결과를 같은 값으로 읽는다", vr.PetTier == 2 && vr.Rank == 9 && vr.Level == 40 && vr.PetLevel == 11 && vr.SkillCount == 6 && vr.AttackIntervalMs == 800 && vr.HpRegen == 3 && vr.MpRegen == 4
            && vr.Base.MaxHp == 1 && vr.Scaled.Attack == 6 && vr.WithPet.Defense == 11 && vr.WithEquip.Attack == 18 && vr.Final.MaxMp == 16 && vr.Weights[0] == 10 && vr.Weights[5] == 20
            && vr.Equip.AsSpan().SequenceEqual(new byte[] { 6, 5, 4, 3, 2 }) && vr.AccKind == 4 && vr.AccTier == 3
            && vr.Simulated.Terms[0] == 1.25 && vr.Simulated.Terms[5] == 6 && vr.Simulated.Total == 21 && vr.Current.Terms[5] == 12 && vr.Current.Total == 57);
        byte[] vq = GameViewer.Core.Protocol.ZcCombatSimReq.ToBytes(new GameViewer.Core.Protocol.CombatSimInput { Level = 33, PetTier = 4, PetLevel = 7, Rank = 12, SkillCount = 5, Weights = new[] { 1.5, 2.25, 3, 0.5, 2, 40 }, Equip = new uint[] { 1, 2, 3, 4, 5 }, AccKind = 5, AccTier = 6 });
        Program.Check("전투력 시험 패킷: 서버가 뷰어의 요청을 같은 값으로 읽는다", ZcCombatSimReq.TryRead(vq, out ZcCombatSimReq sq) && !sq.UseCurrent && sq.HasWeights && sq.Level == 33 && sq.PetTier == 4 && sq.PetLevel == 7 && sq.Rank == 12 && sq.SkillCount == 5
            && sq.Offense == 1.5 && sq.Defense == 2.25 && sq.Hp == 3 && sq.Mp == 0.5 && sq.Regen == 2 && sq.Skill == 40
            && sq.Equip!.AsSpan().SequenceEqual(new byte[] { 1, 2, 3, 4, 5 }) && sq.AccKind == 5 && sq.AccTier == 6);
        Program.Check("전투력 시험 패킷: 짧은 패킷은 거부", !ZcCombatSimReq.TryRead(new byte[75], out _) && !ZcCombatSimRes.TryRead(new byte[271], out _));
    }

    private static void Explain()
    {
        CombatPowerData d = new CombatPowerData { OffenseWeight = 7.5, DefenseWeight = 3.25, MaxHpWeight = 0.75, MaxMpWeight = 1.5, RegenWeight = 2.5, SkillWeight = 33 };
        CombatStats[] samples =
        {
            new CombatStats { MaxHp = 1234, Attack = 77, Defense = 31, AttackIntervalMs = 850, MaxMp = 90, HpRegen = 3, MpRegen = 2 },
            new CombatStats { MaxHp = 1, Attack = 0, Defense = 0, AttackIntervalMs = 0 },
            new CombatStats { MaxHp = -5, Attack = -3, Defense = -1, AttackIntervalMs = 1, MaxMp = -2, HpRegen = -1, MpRegen = -1 },
            new CombatStats { MaxHp = int.MaxValue, Attack = int.MaxValue, Defense = int.MaxValue, AttackIntervalMs = 1, MaxMp = int.MaxValue },
        };
        bool same = true;
        foreach (CombatStats s in samples)
            foreach (int skills in new[] { 0, 3, -1, 100 })
                same &= d.Explain(s, skills).Total == d.Calculate(s, skills);
        Program.Check("전투력 항목: 항목 합(Explain.Total) 은 Calculate 와 항상 같다", same);

        CombatPowerData.Breakdown e = d.Explain(samples[0], 4);
        Program.Check("전투력 항목: 항목별 점수(공격 77*1000/850*7.5, 방어, 체력, MP, 회복, 스킬)",
            Math.Abs(e.Offense - 77 * 1000.0 / 850 * 7.5) < 1e-9 && e.Defense == 31 * 3.25 && e.Hp == 1234 * 0.75 && e.Mp == 90 * 1.5 && e.Regen == 5 * 2.5 && e.Skill == 4 * 33);
    }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("전투력 시험: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        if (heroes == null || monsters == null || levels == null || currencies == null || pets == null) { Program.Check("전투력 시험: 데이터 로드", false); return; }

        RankData ranks = new RankData();
        ranks.Add(Row(0, "훈련병", 1, 0));
        ranks.Add(Row(1, "이병", 1, 0, 500, 500, 500));
        ranks.Add(Row(2, "일병", 5, 100, 1000, 1000, 1000));
        CombatPowerData weights = new CombatPowerData { OffenseWeight = 7, DefenseWeight = 3, MaxHpWeight = 2, MaxMpWeight = 1, RegenWeight = 4, SkillWeight = 50 };

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.Ranks = ranks;
        const ulong S = 9501, C = 990701;
        zone.HandleCharName(C, "병사");
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 6 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;

        ZcCombatSimRes Sim(ZcCombatSimReq q)
        {
            byte[] buf = new byte[ZcCombatSimReq.Size];
            q.Write(buf);
            zone.HandleClientPacket(S, buf);
            return link.LastSim(S);
        }
        ZcAdminRes Do(AdminOp op, uint arg = 0, long value = 0, bool set = false)
        {
            byte[] buf = new byte[ZcAdminReq.Size];
            new ZcAdminReq { Op = (byte)op, Set = set, Arg = arg, Value = value }.Write(buf);
            zone.HandleClientPacket(S, buf);
            return link.LastAdmin(S);
        }
        ZcCombatSimReq Cur() => new ZcCombatSimReq { Flags = ZcCombatSimReq.FlagUseCurrent };

        // 꺼져 있으면: 내 현재 값만 보는 UseCurrent 는 답하고, 입력을 바꿔 보는 시험은 거절한다
        ZcCombatSimRes res = Sim(Cur());
        Program.Check("전투력 시험: 꺼져 있어도 UseCurrent 는 답한다(지금 전투력과 같다)", res.Result == (byte)AdminResult.Ok && res.Level == p.Level && res.Current.Total == p.CombatPower && p.CombatPower > 0);
        res = Sim(new ZcCombatSimReq { Level = 5, PetTier = 0, Rank = 0, SkillCount = 1 });
        Program.Check("전투력 시험: 꺼져 있으면 입력을 바꾼 시험은 Disabled(다른 값은 0)", res.Result == (byte)AdminResult.Disabled && res.Level == 0 && res.Simulated.Total == 0);
        Program.Check("계급 수정: 꺼져 있으면 Disabled, 계급은 그대로", Do(AdminOp.Rank, 0, 2, true).Result == (byte)AdminResult.Disabled && p.Rank == 0);
        zone.AdminEnabled = true;

        // 기본값 = 영웅의 현재 값: 실제로 받은 전투력과 같다
        uint power = p.CombatPower;
        res = Sim(Cur());
        Program.Check("전투력 시험: 현재 값 기본 - 입력이 영웅의 현재 레벨/판다/계급/스킬 수", res.Result == 0 && res.Level == p.Level && res.PetTier == p.Pets.Equipped
            && res.PetLevel == (p.Pets.Equipped != 0 ? p.Pets.LevelOf(p.Pets.Equipped) : 0u) && res.Rank == p.Rank && res.SkillCount == (uint)p.Skills.Count);
        Program.Check("전투력 시험: 현재 값 기본 - 시험 전투력 = 지금 전투력 = 영웅이 받은 전투력", power != 0 && res.Simulated.Total == power && res.Current.Total == power && link.LastPower(S) == power);
        Program.Check("전투력 시험: 현재 값 기본 - 최종 능력치가 영웅의 실제 능력치", res.Final.MaxHp == p.CombatStats.MaxHp && res.Final.Attack == p.CombatStats.Attack && res.Final.Defense == p.CombatStats.Defense
            && res.Final.MaxMp == p.CombatStats.MaxMp && res.AttackIntervalMs == p.CombatStats.AttackIntervalMs);
        Program.Check("전투력 시험: 현재 값 기본 - 가중치는 서버 가중치", res.WOffense == 7 && res.WDefense == 3 && res.WHp == 2 && res.WMp == 1 && res.WRegen == 4 && res.WSkill == 50);
        Program.Check("전투력 시험: 항목 합이 합계(소수점 아래만 버림)", Math.Abs(res.Simulated.Offense + res.Simulated.Defense + res.Simulated.Hp + res.Simulated.Mp + res.Simulated.Regen + res.Simulated.Skill - res.Simulated.Total) < 1.0);
        Program.Check("전투력 시험: 단계가 이어진다(기본 -> 레벨 배율 -> 판다 -> 계급)", res.Base.Attack > 0 && res.Scaled.Attack >= res.Base.Attack && res.WithPet.MaxHp >= res.Scaled.MaxHp && res.WithPet.Attack == res.Scaled.Attack
            && res.Final.Attack == res.WithPet.Attack && res.Final.MaxHp == res.WithPet.MaxHp);
        Program.Check("전투력 시험: UseCurrent 면 요청에 든 가중치/입력은 무시", Sim(new ZcCombatSimReq { Flags = 3, Level = 1, Rank = 2, SkillCount = 999, Offense = 1 }).Simulated.Total == power);

        // 임의 입력: 캐릭터는 바뀌지 않는다
        int sent = link.Sent.Count;
        byte lvl = (byte)Math.Min(levels.MaxLevel, 30);
        res = Sim(new ZcCombatSimReq { Level = lvl, PetTier = 0, Rank = 2, SkillCount = (uint)p.Skills.Count });
        bool untouched = p.Level == 6 && p.Rank == 0 && p.CombatPower == power && link.Sent.Count == sent + 1;      // 보낸 패킷은 결과 하나뿐(전투력/능력치 통지 없음)
        Program.Check("전투력 시험: 임의 입력은 캐릭터를 바꾸지 않는다(레벨/계급/전투력 그대로, 결과 패킷 하나만 나간다)", res.Result == 0 && res.Level == lvl && res.Rank == 2 && res.PetTier == 0 && res.PetLevel == 0 && untouched);
        Program.Check("전투력 시험: 레벨과 계급을 올리면 전투력이 오르고 \"지금\" 값은 그대로", res.Simulated.Total > power && res.Current.Total == power);
        uint predicted = res.Simulated.Total;

        // 같은 입력으로 실제로 바꾸면 같은 전투력이 나온다(실제 경로와 시험 경로가 같은 식)
        int skillsBefore = p.Skills.Count;
        Do(AdminOp.HeroLevel, 0, lvl, true);
        Do(AdminOp.Rank, 0, 2, true);
        bool sameSkills = p.Skills.Count == skillsBefore;
        Program.Check("전투력 시험: 같은 입력으로 실제로 바꾸면 알려 준 전투력과 같다(스킬 수가 같을 때)", !sameSkills || (p.Level == lvl && p.Rank == 2 && p.CombatPower == predicted && link.LastPower(S) == predicted));
        res = Sim(new ZcCombatSimReq { Level = p.Level, PetTier = (byte)p.Pets.Equipped, PetLevel = p.Pets.Equipped != 0 ? p.Pets.LevelOf(p.Pets.Equipped) : 0u, Rank = p.Rank, SkillCount = (uint)p.Skills.Count });
        Program.Check("전투력 시험: 바꾼 뒤 그 입력으로 다시 시험해도 받은 전투력과 같다", res.Result == 0 && res.Simulated.Total == p.CombatPower && res.Simulated.Total == link.LastPower(S));

        // 판다: 장착한 판다의 단계/레벨을 입력하면 판다 보정 단계가 달라진다
        res = Sim(new ZcCombatSimReq { Level = 10, PetTier = 3, PetLevel = pets.MaxLevel, Rank = 0, SkillCount = 0 });
        ZcCombatSimRes noPet = Sim(new ZcCombatSimReq { Level = 10, PetTier = 0, PetLevel = 9, Rank = 0, SkillCount = 0 });
        Program.Check("전투력 시험: 판다 단계를 넣으면 판다 보정이 단계에 들어가고, 단계 0 이면 판다 레벨은 0 으로 본다", res.Result == 0 && res.PetTier == 3 && res.PetLevel == pets.MaxLevel && res.WithPet.MaxHp > res.Scaled.MaxHp
            && noPet.PetTier == 0 && noPet.PetLevel == 0 && noPet.WithPet.MaxHp == noPet.Scaled.MaxHp);

        // 가중치 덮어쓰기: 시험 결과만 바뀌고 "지금" 값(서버 가중치)은 그대로
        power = p.CombatPower;
        res = Sim(new ZcCombatSimReq { Flags = ZcCombatSimReq.FlagHasWeights, Level = p.Level, Rank = p.Rank, SkillCount = 4, Offense = 0, Defense = 0, Hp = 0, Mp = 0, Regen = 0, Skill = 25.5 });
        Program.Check("전투력 시험: 가중치를 덮어쓰면 시험 결과가 그 가중치로 계산된다(스킬 4 x 25.5 = 102)", res.Result == 0 && res.Simulated.Total == 102 && res.WSkill == 25.5 && res.WOffense == 0 && res.Simulated.Skill == 102);
        Program.Check("전투력 시험: 덮어쓴 가중치는 임시 - 지금 전투력과 캐릭터는 그대로", res.Current.Total == power && p.CombatPower == power);
        res = Sim(new ZcCombatSimReq { Level = p.Level, PetTier = (byte)p.Pets.Equipped, PetLevel = p.Pets.Equipped != 0 ? p.Pets.LevelOf(p.Pets.Equipped) : 0u, Rank = p.Rank, SkillCount = (uint)p.Skills.Count, Offense = 999 });
        Program.Check("전투력 시험: HasWeights 가 없으면 요청의 가중치는 무시하고 서버 가중치를 쓴다", res.Result == 0 && res.WOffense == 7 && res.Simulated.Total == power);
        foreach (double bad in new[] { -1.0, double.NaN, double.PositiveInfinity, CombatPowerData.MaxWeight + 1 })
        {
            res = Sim(new ZcCombatSimReq { Flags = ZcCombatSimReq.FlagHasWeights, Level = 5, Offense = 1, Defense = bad });
            Program.Check("전투력 시험: 범위 밖 가중치는 BadArg(" + bad + ")", res.Result == (byte)AdminResult.BadArg);
        }
        res = Sim(new ZcCombatSimReq { Flags = ZcCombatSimReq.FlagHasWeights, Level = 5, Offense = CombatPowerData.MaxWeight, Defense = CombatPowerData.MaxWeight, Hp = CombatPowerData.MaxWeight, Mp = CombatPowerData.MaxWeight, Regen = CombatPowerData.MaxWeight, Skill = CombatPowerData.MaxWeight });
        Program.Check("전투력 시험: 가중치 상한(1,000,000)은 허용, 합계는 uint 범위에서 멈춘다", res.Result == 0 && res.Simulated.Total <= uint.MaxValue);

        // 입력 검증
        Program.Check("전투력 시험: 레벨 0 / 최대 레벨 초과는 BadArg", Sim(new ZcCombatSimReq { Level = 0 }).Result == (byte)AdminResult.BadArg && Sim(new ZcCombatSimReq { Level = levels.MaxLevel + 1 }).Result == (byte)AdminResult.BadArg);
        Program.Check("전투력 시험: 없는 판다 단계 / 판다 레벨 0 / 최대 판다 레벨 초과는 BadArg", Sim(new ZcCombatSimReq { Level = 5, PetTier = 9, PetLevel = 1 }).Result == (byte)AdminResult.BadArg
            && Sim(new ZcCombatSimReq { Level = 5, PetTier = 1, PetLevel = 0 }).Result == (byte)AdminResult.BadArg && Sim(new ZcCombatSimReq { Level = 5, PetTier = 1, PetLevel = pets.MaxLevel + 1 }).Result == (byte)AdminResult.BadArg);
        Program.Check("전투력 시험: 계급표에 없는 계급 / 스킬 수 상한 초과는 BadArg", Sim(new ZcCombatSimReq { Level = 5, Rank = 3 }).Result == (byte)AdminResult.BadArg && Sim(new ZcCombatSimReq { Level = 5, SkillCount = 10001 }).Result == (byte)AdminResult.BadArg);
        res = Sim(new ZcCombatSimReq { Level = 5, Rank = 3 });
        Program.Check("전투력 시험: 실패 결과의 나머지 칸은 0", res.Level == 0 && res.Simulated.Total == 0 && res.Final.Attack == 0);

        // 장비/장신구 가정(what-if): 표가 꺼져 있으면 입은 것이 없어야 하고, 켜지면 표에 있는 칸만 받는다.
        uint powerNow = p.CombatPower;
        Program.Check("전투력 시험: 장비/장신구 표가 꺼져 있으면 입은 것을 넣으면 BadArg",
            Sim(new ZcCombatSimReq { Level = 6, Equip = new byte[] { 3, 0, 0, 0, 0 } }).Result == (byte)AdminResult.BadArg && Sim(new ZcCombatSimReq { Level = 6, AccKind = 0, AccTier = 2 }).Result == (byte)AdminResult.BadArg);
        zone.Equips = GameDataLoader.LoadEquips(data)!;
        zone.Accessories = GameDataLoader.LoadAccessories(data)!;
        res = Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank });
        ZcCombatSimRes plain = res;
        Program.Check("전투력 시험: 장비/장신구를 안 넣으면 그 단계는 판다 단계와 같다", plain.Result == 0 && plain.WithEquip.Attack == plain.WithPet.Attack && plain.WithEquip.MaxHp == plain.WithPet.MaxHp
            && plain.Equip!.All(x => x == 0) && plain.AccTier == 0 && plain.AccKind == 0);
        res = Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank, Equip = new byte[] { 6, 6, 6, 6, 6 } });
        ZcCombatSimRes geared = res;
        Program.Check("전투력 시험: 신화 장비 한 벌을 가정하면 공격/방어/체력이 오르고 전투력이 오른다(캐릭터는 그대로)",
            geared.Result == 0 && geared.WithEquip.Attack > plain.WithPet.Attack && geared.WithEquip.Defense > plain.WithPet.Defense && geared.WithEquip.MaxHp > plain.WithPet.MaxHp
            && geared.Simulated.Total > plain.Simulated.Total && geared.Current.Total == plain.Current.Total && p.CombatPower == powerNow && p.Equip.All(x => x == 0)
            && geared.Equip!.SequenceEqual(new byte[] { 6, 6, 6, 6, 6 }));
        res = Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank, AccKind = 0, AccTier = 6 });
        Program.Check("전투력 시험: 반지(공격)를 가정하면 공격만 오르고, 부적(경험치)은 전투력을 바꾸지 않는다",
            res.Result == 0 && res.WithEquip.Attack > plain.WithPet.Attack && res.WithEquip.MaxHp == plain.WithPet.MaxHp && res.AccKind == 0 && res.AccTier == 6
            && Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank, AccKind = 3, AccTier = 6 }) is { Result: 0 } charm && charm.Simulated.Total == plain.Simulated.Total && charm.WithEquip.Attack == plain.WithPet.Attack);
        res = Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank, AccKind = 5, AccTier = 6 });
        Program.Check("전투력 시험: 발찌(이동 속도)는 전투력을 바꾸지 않는다", res.Result == 0 && res.Simulated.Total == plain.Simulated.Total && res.AccKind == 5 && res.AccTier == 6);
        res = Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank, Equip = new byte[] { 6, 6, 6, 6, 6 }, AccKind = 1, AccTier = 6 });
        Program.Check("전투력 시험: 장비와 장신구를 함께 가정하면 둘의 보너스가 같은 단계에 겹쳐 더해진다", res.Result == 0 && res.WithEquip.Defense > geared.WithEquip.Defense && res.WithEquip.MaxHp > geared.WithEquip.MaxHp && res.Final.Attack >= res.WithEquip.Attack);
        Program.Check("전투력 시험: 단계 0 이면 장신구 종류는 무시된다(종류 3 + 단계 0 = 안 낌)", Sim(new ZcCombatSimReq { Level = p.Level, Rank = p.Rank, AccKind = 3, AccTier = 0 }) is { Result: 0, AccKind: 0, AccTier: 0 });
        Program.Check("전투력 시험: 표에 없는 장비 단계(7)/장신구 단계(7)/종류(6)는 BadArg",
            Sim(new ZcCombatSimReq { Level = p.Level, Equip = new byte[] { 7, 0, 0, 0, 0 } }).Result == (byte)AdminResult.BadArg
            && Sim(new ZcCombatSimReq { Level = p.Level, AccKind = 0, AccTier = 7 }).Result == (byte)AdminResult.BadArg && Sim(new ZcCombatSimReq { Level = p.Level, AccKind = 6, AccTier = 1 }).Result == (byte)AdminResult.BadArg);
        Program.Check("전투력 시험: 가정 시험이 결과를 어긋나게 하지 않는다(UseCurrent 는 실제 입은 것을 그대로)", Sim(Cur()) is { Result: 0 } cur0 && cur0.Equip!.All(x => x == 0) && cur0.Simulated.Total == (uint)p.CombatPower);
        zone.Equips = new EquipData();
        zone.Accessories = new AccessoryData();

        // 사망 중에도 읽기 전용이라 된다
        System.Reflection.FieldInfo dead = typeof(ZoneEntity).GetField("_dead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        dead.SetValue(p, true);
        Program.Check("전투력 시험: 사망 중에도 볼 수 있다(읽기 전용)", Sim(Cur()).Result == 0);
        Program.Check("계급 수정: 사망 중에는 Dead(능력치를 다시 계산하므로)", Do(AdminOp.Rank, 0, 1, true).Result == (byte)AdminResult.Dead && p.Rank == 2);
        Program.Check("공적치 수정: 사망 중에도 된다", Do(AdminOp.Merit, 0, 5, true).Result == 0);
        dead.SetValue(p, false);

        RankTests_Rank(zone, link, p, ranks, S, Do);
        RankTests_Disabled(heroes, monsters, levels, currencies, pets, weights);
    }

    private static void RankTests_Rank(BattleZone zone, Link link, ZonePlayer p, RankData ranks, ulong S, Func<AdminOp, uint, long, bool, ZcAdminRes> Do)
    {
        // 계급 수정: 승급/강등, 조건(레벨/공적치) 무시, 통지, 능력치 보너스
        Do(AdminOp.Rank, 0, 0, true);
        Do(AdminOp.Merit, 0, 0, true);
        Do(AdminOp.HeroLevel, 0, 1, true);                              // 계급 조건(일병은 레벨 5)을 만족하지 못하는 상태에서도 된다
        int atk0 = p.CombatStats.Attack;
        int ranksNotes = link.Count(S, RankPacketType.Notify), names = link.Count(S, PlayerNamePacketType.Notify);
        ZcAdminRes res = Do(AdminOp.Rank, 0, 2, true);
        Program.Check("계급 수정: 레벨/공적치 조건 없이 일병(2)으로 올린다", res.Result == 0 && res.Value == 2 && p.Rank == 2 && p.Merit == 0);
        Program.Check("계급 수정: 계급 통지 + 이름(계급) 방송 + 능력치 보너스(+100%)", link.Count(S, RankPacketType.Notify) == ranksNotes + 1 && link.Count(S, PlayerNamePacketType.Notify) == names + 1
            && link.LastRank(S)!.Value.Rank == 2 && p.CombatStats.Attack >= atk0 * 2 - 1);
        Program.Check("계급 수정: 같은 계급은 NoEffect(통지 없음)", Do(AdminOp.Rank, 0, 2, true).Result == (byte)AdminResult.NoEffect && link.Count(S, RankPacketType.Notify) == ranksNotes + 1);
        res = Do(AdminOp.Rank, 1, 2, true);
        Program.Check("계급 수정: 공적치 맞춤(arg 1) - 같은 계급이어도 공적치가 필요치(100)로 맞춰진다", res.Result == 0 && p.Merit == 100 && link.LastRank(S)!.Value.Merit == 100);
        Program.Check("계급 수정: 맞춤까지 같으면 NoEffect", Do(AdminOp.Rank, 1, 2, true).Result == (byte)AdminResult.NoEffect);
        res = Do(AdminOp.Rank, 0, 1, true);
        Program.Check("계급 수정: 강등도 된다(공적치는 맞춤을 켜지 않으면 그대로)", res.Result == 0 && p.Rank == 1 && p.Merit == 100 && p.CombatStats.Attack < atk0 * 2 - 1);
        res = Do(AdminOp.Rank, 1, 0, true);
        Program.Check("계급 수정: 강등 + 맞춤이면 공적치도 그 계급 필요치(0)로", res.Result == 0 && p.Rank == 0 && p.Merit == 0 && p.CombatStats.Attack == atk0);
        Program.Check("계급 수정: 표에 없는 번호/음수/255 초과는 BadArg, 계급은 그대로", Do(AdminOp.Rank, 0, 3, true).Result == (byte)AdminResult.BadArg && Do(AdminOp.Rank, 0, -1, true).Result == (byte)AdminResult.BadArg
            && Do(AdminOp.Rank, 0, 256, true).Result == (byte)AdminResult.BadArg && p.Rank == 0);
        Do(AdminOp.Rank, 0, 2, true);
        Program.Check("계급 수정: 전투력도 갱신해서 알린다", link.LastPower(S) == p.CombatPower && p.CombatPower != 0);

        // 공적치
        Do(AdminOp.Merit, 0, 0, true);
        res = Do(AdminOp.Merit, 0, 250, false);
        Program.Check("공적치 수정: 더하기(통지, 계급은 그대로)", res.Result == 0 && res.Value == 250 && p.Merit == 250 && p.Rank == 2 && link.LastRank(S)!.Value.Merit == 250);
        res = Do(AdminOp.Merit, 0, -1000, false);
        Program.Check("공적치 수정: 0 아래로 내려가지 않는다", res.Result == 0 && p.Merit == 0);
        Program.Check("공적치 수정: 바뀐 게 없으면 NoEffect", Do(AdminOp.Merit, 0, -5, false).Result == (byte)AdminResult.NoEffect);
        res = Do(AdminOp.Merit, 0, 7000000000L, true);
        Program.Check("공적치 수정: 상한(uint)에서 멈춘다", res.Result == 0 && p.Merit == uint.MaxValue);
        Do(AdminOp.Merit, 0, 123, true);
        Program.Check("공적치 수정: 지정", p.Merit == 123);
    }

    private static void RankTests_Disabled(HeroData heroes, MonsterData monsters, LevelData levels, CurrencyData currencies, PetData pets, CombatPowerData weights)
    {
        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, null, weights, pets);
        zone.GuardEnabled = false;
        zone.AdminEnabled = true;
        const ulong S = 9502, C = 990702;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 3 });
        zone.HandleEnter(S, C, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!;
        byte[] buf = new byte[ZcAdminReq.Size];
        new ZcAdminReq { Op = (byte)AdminOp.Rank, Set = true, Value = 1 }.Write(buf);
        zone.HandleClientPacket(S, buf);
        Program.Check("계급 수정: 계급표가 꺼진 서버는 NoEffect", link.LastAdmin(S).Result == (byte)AdminResult.NoEffect && p.Rank == 0);
        new ZcAdminReq { Op = (byte)AdminOp.Merit, Set = true, Value = 10 }.Write(buf);
        zone.HandleClientPacket(S, buf);
        Program.Check("공적치 수정: 계급표가 꺼진 서버는 NoEffect", link.LastAdmin(S).Result == (byte)AdminResult.NoEffect && p.Merit == 0);
        byte[] sb = new byte[ZcCombatSimReq.Size];
        new ZcCombatSimReq { Flags = ZcCombatSimReq.FlagUseCurrent }.Write(sb);
        zone.HandleClientPacket(S, sb);
        ZcCombatSimRes res = link.LastSim(S);
        Program.Check("전투력 시험: 계급표가 꺼진 서버도 된다(계급 0, 합계 = 받은 전투력)", res.Result == 0 && res.Rank == 0 && res.Simulated.Total == p.CombatPower);
        new ZcCombatSimReq { Level = 3, Rank = 1 }.Write(sb);
        zone.HandleClientPacket(S, sb);
        Program.Check("전투력 시험: 계급표가 꺼진 서버에서 0 이 아닌 계급 입력은 BadArg", link.LastSim(S).Result == (byte)AdminResult.BadArg);
    }
}
