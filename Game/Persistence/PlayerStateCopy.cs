// PlayerStateCopy.cs : PlayerState 복사. 저장소가 호출한 쪽의 객체를 그대로 들고 있지 않게 한다.
using System;
using System.Collections.Generic;
using Game.ZoneCommon;

namespace Game.Persistence;

public static class PlayerStateCopy
{
    public static PlayerState Clone(PlayerState s)
    {
        PlayerState c = new PlayerState
        {
            OwnershipEpoch = s.OwnershipEpoch,
            SaveRevision = s.SaveRevision,
            Interim = s.Interim, CharId = s.CharId, HeroId = s.HeroId, HasVitals = s.HasVitals, Hp = s.Hp, Mp = s.Mp,
            ArrivalZone = s.ArrivalZone, ArrivalX = s.ArrivalX, ArrivalY = s.ArrivalY, Level = s.Level, Exp = s.Exp, Rank = s.Rank, Merit = s.Merit, BagStep = s.BagStep,
        };
        foreach (KeyValuePair<uint, uint> kv in s.Wallet)
            c.Wallet.Add(kv);
        foreach (KeyValuePair<uint, uint> kv in s.Items)
            c.Items.Add(kv);
        foreach (KeyValuePair<uint, byte> kv in s.Skills)
            c.Skills.Add(kv);
        c.Pets.AddRange(s.Pets);
        c.ShopBuys.AddRange(s.ShopBuys);
        c.Packages.AddRange(s.Packages);
        foreach (MailRecord m in s.Mails)
            c.Mails.Add(m.Clone());
        s.Equip.CopyTo(c.Equip, 0);
        s.EquipOwned.CopyTo(c.EquipOwned, 0);
        c.AccKind = s.AccKind;
        c.AccTier = s.AccTier;
        s.AccOwned.CopyTo(c.AccOwned, 0);
        c.EquippedPet = s.EquippedPet;
        foreach (QuestRecord q in s.Quests)
            c.Quests.Add(q.Clone());
        c.QuestsDone.AddRange(s.QuestsDone);
        c.Attendance.AddRange(s.Attendance);
        c.Growth.AddRange(s.Growth);
        Array.Copy(s.EnhanceLevel, c.EnhanceLevel, PlayerState.EnhanceSlots);
        Array.Copy(s.EnhanceFail, c.EnhanceFail, PlayerState.EnhanceSlots);
        return c;
    }
}
