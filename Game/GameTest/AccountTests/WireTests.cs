// 서버(GameCommon/ZoneCommon)와 뷰어(GameViewer/Core/Protocol)가 각자 손으로 쓴 패킷이 같은 바이트 배열을 주고받는지,
// 그리고 장비 내장 기본표가 같은 값인지 확인한다. 한쪽 레이아웃만 바꾸면 여기서 바로 드러난다.
using System;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneServer;
using V = GameViewer.Core.Protocol;
using VL = GameViewer.Core.Logic;

namespace Game.AccountTests;

internal static class WireTests
{
    private static byte[] Bytes<T>(T packet) where T : struct, IPacket
    {
        byte[] b = new byte[T.PacketSize];
        packet.Write(b);
        return b;
    }

    public static void Run()
    {
        HeaderValidation();
        EquipDefault();
        Equip();
        Rank();
        Exp();
        Currency();
        CombatPower();
        HeroStats();
        Admin();
    }

    private static void HeaderValidation()
    {
        byte[] packet = new byte[8];
        PacketIO.WriteHeader(packet, packet.Length, 123);
        Program.Check("header: Core size and id", Core.Net.PacketHeader.ReadSize(packet) == packet.Length && Core.Net.PacketHeader.ReadId(packet) == 123);
        Program.Check("header: valid length and type", PacketIO.HasValidHeader(packet, 123));
        Program.Check("header: wrong type", !PacketIO.HasValidHeader(packet, 124));
        Program.Check("header: truncated body", !PacketIO.HasValidHeader(packet.AsSpan(0, 7)));
        for (int i = 0; i < PacketIO.HeaderSize; ++i)
            Program.Check("header: short " + i, !PacketIO.HasValidHeader(packet.AsSpan(0, i), 123));
        PacketIO.WriteHeader(packet, 7, 123);
        Program.Check("header: trailing byte", !PacketIO.HasValidHeader(packet));
        byte[] oversized = new byte[65536];
        Program.Check("header: oversized", !PacketIO.HasValidHeader(oversized));
    }

    private static void EquipDefault()
    {
        VL.EquipBonusTable v = VL.EquipBonusTable.CreateDefault();
        bool same = true;
        foreach (EquipRow r in EquipDefaults.Rows())
        {
            VL.EquipBonus b = v.Get((int)r.Slot, (int)r.Tier);
            same &= b.Attack == r.AttackPermille && b.Defense == r.DefensePermille && b.Hp == r.HpPermille && b.Mp == r.MpPermille;
        }
        Program.Check("교차: 뷰어 장비 기본표가 서버 내장 기본표와 같다(30칸)", same && VL.EquipBonusTable.Slots == EquipData.Slots && VL.EquipBonusTable.MaxTier == EquipData.MaxTier);
    }

    private static void Equip()
    {
        byte[] worn = { 1, 2, 3, 4, 5 }, owned = { 0x0E, 0x10, 0x20, 0x40, 0x7E };
        byte[] wire = Bytes(ZcEquipNotify.From(worn, owned));
        V.ZcEquipNotify p = V.ZcEquipNotify.Parse(wire);
        Program.Check("교차: 장비 현황 서버 -> 뷰어", wire.Length == V.ZcEquipNotify.Size && Array.TrueForAll(new[] { 0, 1, 2, 3, 4 }, i => p.Worn[i] == worn[i] && p.Owned[i] == owned[i]));
        Program.Check("교차: 장비 현황 뷰어 -> 서버", ZcEquipNotify.TryRead(p.ToBytes(), out ZcEquipNotify back) && Bytes(back).AsSpan().SequenceEqual(wire));

        Program.Check("교차: 장비 장착 요청 뷰어 -> 서버", ZcEquipWearReq.TryRead(V.ZcEquipWearReq.ToBytes(3, 5), out ZcEquipWearReq rq) && rq.Slot == 3 && rq.Tier == 5 && V.ZcEquipWearReq.Size == ZcEquipWearReq.Size);
        byte[] res = Bytes(new ZcEquipWearRes { Result = 4, Slot = 2, Tier = 6 });
        V.ZcEquipWearRes pr = V.ZcEquipWearRes.Parse(res);
        Program.Check("교차: 장비 장착 결과 서버 -> 뷰어 -> 서버", pr.Result == 4 && pr.Slot == 2 && pr.Tier == 6 && ZcEquipWearRes.TryRead(pr.ToBytes(), out ZcEquipWearRes rb) && rb.Result == 4 && rb.Slot == 2 && rb.Tier == 6);
        byte[] gain = Bytes(new ZcEquipGainNotify { Slot = 1, Tier = 4 });
        V.ZcEquipGainNotify pg = V.ZcEquipGainNotify.Parse(gain);
        Program.Check("교차: 장비 획득 통지 서버 -> 뷰어 -> 서버", pg.Slot == 1 && pg.Tier == 4 && ZcEquipGainNotify.TryRead(pg.ToBytes(), out ZcEquipGainNotify gb) && gb.Slot == 1 && gb.Tier == 4);

        byte[] aowned = { 0x0E, 0x10, 0x20, 0x40, 0x7E, 0x04 };
        byte[] awire = Bytes(ZcAccessoryNotify.From(3, 5, aowned));
        V.ZcAccessoryNotify ap = V.ZcAccessoryNotify.Parse(awire);
        Program.Check("교차: 장신구 현황 서버 -> 뷰어 -> 서버", awire.Length == V.ZcAccessoryNotify.Size && ap.Kind == 3 && ap.Tier == 5 && Array.TrueForAll(new[] { 0, 1, 2, 3, 4, 5 }, i => ap.Owned[i] == aowned[i])
            && ZcAccessoryNotify.TryRead(ap.ToBytes(), out ZcAccessoryNotify aback) && Bytes(aback).AsSpan().SequenceEqual(awire));
        Program.Check("교차: 장신구 장착 요청 뷰어 -> 서버", ZcAccessoryWearReq.TryRead(V.ZcAccessoryWearReq.ToBytes(2, 4), out ZcAccessoryWearReq arq) && arq.Kind == 2 && arq.Tier == 4 && V.ZcAccessoryWearReq.Size == ZcAccessoryWearReq.Size);
        byte[] ares = Bytes(new ZcAccessoryWearRes { Result = (byte)AccessoryWearResult.InCombat, Kind = 1, Tier = 6 });
        V.ZcAccessoryWearRes apr = V.ZcAccessoryWearRes.Parse(ares);
        Program.Check("교차: 장신구 장착 결과 서버 -> 뷰어 -> 서버(결과 코드 값이 같다)", apr.Result == (byte)V.AccessoryWearResult.InCombat && (byte)V.AccessoryWearResult.InCombat == (byte)AccessoryWearResult.InCombat
            && apr.Kind == 1 && apr.Tier == 6 && ZcAccessoryWearRes.TryRead(apr.ToBytes(), out ZcAccessoryWearRes arb) && arb.Result == 5 && arb.Kind == 1 && arb.Tier == 6);
        byte[] again = Bytes(new ZcAccessoryGainNotify { Kind = 4, Tier = 2 });
        V.ZcAccessoryGainNotify apg = V.ZcAccessoryGainNotify.Parse(again);
        Program.Check("교차: 장신구 획득 통지 서버 -> 뷰어 -> 서버", apg.Kind == 4 && apg.Tier == 2 && ZcAccessoryGainNotify.TryRead(apg.ToBytes(), out ZcAccessoryGainNotify agb) && agb.Kind == 4 && agb.Tier == 2);
    }

    private static void Rank()
    {
        byte[] wire = Bytes(new ZcRankNotify { Rank = 4, Merit = 123456 });
        V.ZcRankNotify p = V.ZcRankNotify.Parse(wire);
        Program.Check("교차: 계급 서버 -> 뷰어", p.Rank == 4 && p.Merit == 123456 && wire.Length == V.ZcRankNotify.Size);
        Program.Check("교차: 계급 뷰어 -> 서버", ZcRankNotify.TryRead(p.ToBytes(), out ZcRankNotify b) && b.Rank == 4 && b.Merit == 123456);

        byte[] res = Bytes(new ZcRankPromoteRes { NpcId = 77, Result = 2, Rank = 5 });
        V.ZcRankPromoteRes pr = V.ZcRankPromoteRes.Parse(res);
        Program.Check("교차: 승급 결과 서버 -> 뷰어 -> 서버", pr.NpcId == 77 && pr.Result == 2 && pr.Rank == 5 && ZcRankPromoteRes.TryRead(pr.ToBytes(), out ZcRankPromoteRes rb) && rb.NpcId == 77 && rb.Result == 2 && rb.Rank == 5);
        Program.Check("교차: 승급 요청 뷰어 -> 서버", ZcRankPromoteReq.TryRead(V.ZcRankPromoteReq.ToBytes(9001), out ZcRankPromoteReq rq) && rq.NpcId == 9001);
    }

    private static void Exp()
    {
        byte[] wire = Bytes(new ZcExpNotify { Level = 31, Flags = ZcExpNotify.FlagLevelUp | ZcExpNotify.FlagMaxLevel, Exp = 4000, ExpToNext = 9000, Gained = 55 });
        V.ZcExpNotify p = V.ZcExpNotify.Parse(wire);
        Program.Check("교차: 경험치 서버 -> 뷰어", p.Level == 31 && p.LevelUp && p.MaxLevel && p.Exp == 4000 && p.ExpToNext == 9000 && p.Gained == 55);
        Program.Check("교차: 경험치 뷰어 -> 서버", ZcExpNotify.TryRead(p.ToBytes(), out ZcExpNotify b) && b.Level == 31 && b.Flags == 3 && b.Exp == 4000 && b.ExpToNext == 9000 && b.Gained == 55);
    }

    private static void Currency()
    {
        byte[] wire = Bytes(new ZcCurrencyNotify { CurrencyId = 3, Amount = 999, Gained = 12 });
        V.ZcCurrencyNotify p = V.ZcCurrencyNotify.Parse(wire);
        Program.Check("교차: 재화 서버 -> 뷰어 -> 서버", p.CurrencyId == 3 && p.Amount == 999 && p.Gained == 12 && ZcCurrencyNotify.TryRead(p.ToBytes(), out ZcCurrencyNotify b) && b.CurrencyId == 3 && b.Amount == 999 && b.Gained == 12);
    }

    private static void CombatPower()
    {
        byte[] wire = Bytes(new ZcCombatPowerNotify { CombatPower = 123456 });
        V.ZcCombatPowerNotify p = V.ZcCombatPowerNotify.Parse(wire);
        Program.Check("교차: 전투력 서버 -> 뷰어 -> 서버", p.CombatPower == 123456 && ZcCombatPowerNotify.TryRead(p.ToBytes(), out ZcCombatPowerNotify b) && b.CombatPower == 123456);
    }

    private static void HeroStats()
    {
        ZcHeroStatsNotify s = new ZcHeroStatsNotify { MaxHp = 1000, MaxMp = 200, Attack = 55, Defense = 44, HpRegen = 3, MpRegen = 2, AttackIntervalMs = 800, AttackRange = 2.5f, Speed = 4.5f };
        byte[] wire = Bytes(s);
        V.ZcHeroStatsNotify p = V.ZcHeroStatsNotify.Parse(wire);
        Program.Check("교차: 영웅 능력치 서버 -> 뷰어", p.MaxHp == 1000 && p.MaxMp == 200 && p.Attack == 55 && p.Defense == 44 && p.HpRegen == 3 && p.MpRegen == 2 && p.AttackIntervalMs == 800 && p.AttackRange == 2.5f && p.Speed == 4.5f);
        Program.Check("교차: 영웅 능력치 뷰어 -> 서버(같은 바이트)", p.ToBytes().AsSpan().SequenceEqual(wire));
    }

    private static void Admin()
    {
        byte[] req = V.ZcAdminReq.ToBytes(V.AdminOp.Equip, true, 4, -1234567890123L);
        Program.Check("교차: 관리 요청 뷰어 -> 서버", ZcAdminReq.TryRead(req, out ZcAdminReq r) && r.Op == (byte)V.AdminOp.Equip && r.Set && r.Arg == 4 && r.Value == -1234567890123L);
        byte[] wire = Bytes(new ZcAdminRes { Op = 11, Result = 3, Value = -42 });
        V.ZcAdminRes p = V.ZcAdminRes.Parse(wire);
        Program.Check("교차: 관리 결과 서버 -> 뷰어 -> 서버", p.Op == 11 && p.Result == 3 && p.Value == -42 && ZcAdminRes.TryRead(p.ToBytes(), out ZcAdminRes b) && b.Op == 11 && b.Result == 3 && b.Value == -42);
    }
}
