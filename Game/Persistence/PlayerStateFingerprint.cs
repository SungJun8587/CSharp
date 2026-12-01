// PlayerStateFingerprint.cs : PlayerState 를 저장 표(구역)별 64비트 지문으로 줄인다. 저장소가 "바뀐 표만 쓰기"에 쓴다(Core.Util.FingerprintCache).
using System;
using System.Collections.Generic;
using Core.Util;
using Game.ZoneCommon;

namespace Game.Persistence;

public static class PlayerStateFingerprint
{
    public const int Player = 0;      // players 행(영웅, 체력, 도착 지점, 레벨, 경험치)
    public const int Wallet = 1;      // player_currency
    public const int Skills = 2;      // player_skill
    public const int Items = 3;       // player_items
    public const int Pets = 4;        // player_pet (판다 펫: 단계별 레벨/경험치, 장착 여부)
    public const int ShopBuys = 5;    // player_shop_buy (상점 일일 구매 기록)
    public const int Packages = 6;    // player_package (패키지 구매 기록과 받은 보상)
    public const int Mails = 7;       // player_mail (우편함: 제목/내용/받은 때/기한/받은 때/보상)
    public const int Quests = 8;      // player_quest (퀘스트: 진행 중인 것의 진행과 끝낸 것)
    public const int Attendance = 9;  // player_attendance (출석 이벤트별 누적 출석 일수와 마지막 출석한 날)
    public const int Growth = 10;     // player_growth (성장 이벤트별 시작한 날, 누적 접속일, 마지막으로 센 날, 받은 보상 기록)
    public const int Equip = 11;      // player_equip (장비 부위/장신구 종류별 입은 단계와 갖고 있는 단계 비트)
    public const int Enhance = 12;    // player_enhance (부위별 강화 레벨과 연속 실패 횟수)
    public const int SectionCount = 13;

    public const uint PlayerBit = 1u << Player;
    public const uint WalletBit = 1u << Wallet;
    public const uint SkillsBit = 1u << Skills;
    public const uint ItemsBit = 1u << Items;
    public const uint PetsBit = 1u << Pets;
    public const uint ShopBuysBit = 1u << ShopBuys;
    public const uint PackagesBit = 1u << Packages;
    public const uint MailsBit = 1u << Mails;
    public const uint QuestsBit = 1u << Quests;
    public const uint AttendanceBit = 1u << Attendance;
    public const uint GrowthBit = 1u << Growth;
    public const uint EquipBit = 1u << Equip;
    public const uint EnhanceBit = 1u << Enhance;

    private static void AddText(ref Hash64 h, string s)
    {
        h.Add(s.Length);
        foreach (char c in s)
            h.Add((uint)c);
    }

    /// <summary>구역별 지문. 저장 대상이 되는 모든 값(순서 포함)이 들어간다. CharId 는 키라서 넣지 않는다.</summary>
    public static ulong[] Compute(PlayerState s)
    {
        ulong[] h = new ulong[SectionCount];

        Hash64 p = Hash64.Create();
        p.Add(s.HeroId); p.Add(s.HasVitals); p.Add(s.Hp); p.Add(s.Mp);
        p.Add(s.ArrivalZone); p.Add(s.ArrivalX); p.Add(s.ArrivalY); p.Add(s.Level); p.Add(s.Exp); p.Add(s.Rank); p.Add(s.Merit); p.Add((uint)s.BagStep);
        h[Player] = p.Value;

        Hash64 eq = Hash64.Create();
        for (int n = 0; n < s.Equip.Length; ++n) { eq.Add((uint)s.Equip[n]); eq.Add((uint)s.EquipOwned[n]); }
        eq.Add((uint)s.AccKind); eq.Add((uint)s.AccTier);
        for (int n = 0; n < s.AccOwned.Length; ++n) eq.Add((uint)s.AccOwned[n]);
        h[Equip] = eq.Value;

        Hash64 en = Hash64.Create();
        for (int n = 0; n < s.EnhanceLevel.Length; ++n) { en.Add((uint)s.EnhanceLevel[n]); en.Add((uint)s.EnhanceFail[n]); }
        h[Enhance] = en.Value;

        Hash64 w = Hash64.Create();
        w.Add(s.Wallet.Count);
        foreach (KeyValuePair<uint, uint> kv in s.Wallet) { w.Add(kv.Key); w.Add(kv.Value); }
        h[Wallet] = w.Value;

        Hash64 k = Hash64.Create();
        k.Add(s.Skills.Count);
        foreach (KeyValuePair<uint, byte> kv in s.Skills) { k.Add(kv.Key); k.Add((uint)kv.Value); }
        h[Skills] = k.Value;

        Hash64 i = Hash64.Create();
        i.Add(s.Items.Count);
        for (int n = 0; n < s.Items.Count; ++n) { i.Add(s.Items[n].Key); i.Add(s.Items[n].Value); }       // 칸 번호는 목록 순서라 순서가 곧 칸이다
        h[Items] = i.Value;

        Hash64 e = Hash64.Create();
        e.Add(s.EquippedPet); e.Add(s.Pets.Count);
        for (int n = 0; n < s.Pets.Count; ++n) { e.Add((uint)s.Pets[n].Tier); e.Add((uint)s.Pets[n].Level); e.Add(s.Pets[n].Exp); }
        h[Pets] = e.Value;

        Hash64 b = Hash64.Create();
        b.Add(s.ShopBuys.Count);
        for (int n = 0; n < s.ShopBuys.Count; ++n) { b.Add(s.ShopBuys[n].ProductId); b.Add(s.ShopBuys[n].Day); b.Add(s.ShopBuys[n].Count); }
        h[ShopBuys] = b.Value;

        Hash64 g = Hash64.Create();
        g.Add(s.Packages.Count);
        for (int n = 0; n < s.Packages.Count; ++n) { g.Add(s.Packages[n].PackageId); g.Add(s.Packages[n].ClaimedMask); }
        h[Packages] = g.Value;

        Hash64 m = Hash64.Create();
        m.Add(s.Mails.Count);
        for (int n = 0; n < s.Mails.Count; ++n)
        {
            MailRecord r = s.Mails[n];
            m.Add(r.MailId); m.Add((uint)r.Kind); m.Add(r.Read); m.Add(r.ReceivedAt); m.Add(r.ExpireAt); m.Add(r.ClaimedAt);
            AddText(ref m, r.Title); AddText(ref m, r.Body);
            m.Add(r.Rewards.Count);
            foreach (KeyValuePair<uint, uint> kv in r.Rewards) { m.Add(kv.Key); m.Add(kv.Value); }
        }
        h[Mails] = m.Value;

        Hash64 q = Hash64.Create();
        q.Add(s.Quests.Count);
        for (int n = 0; n < s.Quests.Count; ++n)
        {
            QuestRecord r = s.Quests[n];
            q.Add((uint)r.QuestId); q.Add((uint)r.Day);
            for (int pi = 0; pi < r.Progress.Length; ++pi) q.Add((uint)r.Progress[pi]);
        }
        q.Add(s.QuestsDone.Count);
        for (int n = 0; n < s.QuestsDone.Count; ++n) { q.Add((uint)s.QuestsDone[n].QuestId); q.Add((uint)s.QuestsDone[n].Day); }
        h[Quests] = q.Value;

        Hash64 at = Hash64.Create();
        at.Add(s.Attendance.Count);
        for (int n = 0; n < s.Attendance.Count; ++n) { at.Add(s.Attendance[n].EventId); at.Add(s.Attendance[n].DaysDone); at.Add(s.Attendance[n].LastDay); }
        h[Attendance] = at.Value;

        Hash64 gr = Hash64.Create();
        gr.Add(s.Growth.Count);
        for (int n = 0; n < s.Growth.Count; ++n) { GrowthRecord r = s.Growth[n]; gr.Add(r.EventId); gr.Add(r.StartDay); gr.Add(r.DaysDone); gr.Add(r.LastDay); gr.Add(r.ClaimedMask); }
        h[Growth] = gr.Value;

        return h;
    }
}
