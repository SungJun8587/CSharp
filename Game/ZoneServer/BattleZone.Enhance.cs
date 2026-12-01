// BattleZone.Enhance.cs : 장비 강화와 승급.
// 강화: 부위 6칸(장비 5 + 장신구 묶음 1)마다 레벨 0~MaxLevel 을 올린다. 레벨은 단계(티어)를 바꿔도 이어지고, 그 부위의 장비 보너스에 곱해진다(StatsStaged).
//   한 번 시도 = 강화석 + 골드를 내고 굴림 -> 성공이면 +1, 실패면 연속 실패 +1(성공률 보정과 보장), FailDown 단계는 하한(Floor) 위에서 -1(보호권으로 막을 수 있다).
//   비용 확인 -> 굴림 -> 반영 -> 저장을 한 번에 하고 응답 전에 SaveNow 로 저장한다(접속을 끊어 결과를 물리는 재굴림을 막는다).
// 승급: 같은 부위/종류에서 갖고 있는 가장 높은 단계의 다음 단계를 조각과 골드로 얻는다(아래 단계 장비는 그대로 둔다).
using System;
using System.Security.Cryptography;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>강화표. 비어 있으면 강화 기능이 꺼진다. 구동 전에 정한다.</summary>
    public EnhanceData Enhance { get; set; } = new EnhanceData();

    /// <summary>승급표. 비어 있으면 승급 기능이 꺼진다. 구동 전에 정한다.</summary>
    public EquipUpgradeData EquipUpgrades { get; set; } = new EquipUpgradeData();

    // 강화 한도가 상태 패킷/장비 표의 한도, 승급 최대 단계가 장비/장신구의 최대 단계와 어긋나면 컴파일이 멈춘다(상수 나눗셈).
    private const int EnhanceLimitsMatch = 1 / (EnhanceData.Slots == PlayerState.EnhanceSlots && EnhanceData.LimitLevel == PlayerState.MaxEnhanceLevel && EnhanceData.AccessorySlot == EquipData.Slots && EnhanceData.Slots == EquipData.Slots + 1 && EquipUpgradeData.MaxTier == EquipData.MaxTier && EquipUpgradeData.MaxTier == AccessoryData.MaxTier ? 1 : 0);

    /// <summary>강화 굴림(0..999). 시험이 값을 고정하려고 바꾼다.</summary>
    public Func<uint>? EnhanceRoll { get; set; }

    // 확률 아이템이라 예측할 수 없는 난수(운영체제 난수)를 쓴다. 시험은 EnhanceRoll 로 값을 고정한다.
    private uint NextEnhanceRoll() => EnhanceRoll != null ? EnhanceRoll() : (uint)RandomNumberGenerator.GetInt32(1000);

    private ZcEnhanceNotify _enhanceNotify;

    private void SendEnhanceState(ZonePlayer player)
    {
        if (_enhanceNotify.Levels == null)
            _enhanceNotify = ZcEnhanceNotify.Create();
        ref ZcEnhanceNotify n = ref _enhanceNotify;     // 호출마다 배열을 새로 만들지 않는다(이 존의 틱 스레드에서만 쓴다)
        player.EnhanceLevel.CopyTo(n.Levels, 0);
        player.EnhanceFail.CopyTo(n.Streaks, 0);
        SendPacket(player, n);
    }

    /// <summary>입장 때 저장된 강화 레벨과 연속 실패를 복원한다. 강화표가 켜져 있으면 레벨을 표의 최대로 맞춘다. 표가 없는 서버는 값을 그대로 들고 있다가 다시 저장한다(진행이 지워지지 않는다).</summary>
    private void RestoreEnhance(ZonePlayer player, PlayerState? restore)
    {
        for (int i = 0; i < PlayerState.EnhanceSlots; ++i)
        {
            byte level = restore == null ? (byte)0 : restore.EnhanceLevel[i];
            if (Enhance.Enabled && level > Enhance.MaxLevel)
                level = (byte)Enhance.MaxLevel;
            player.EnhanceLevel[i] = level;
            player.EnhanceFail[i] = restore == null ? (byte)0 : restore.EnhanceFail[i];
        }
    }

    private static void SnapshotEnhance(ZonePlayer player, PlayerState st)
    {
        player.EnhanceLevel.CopyTo(st.EnhanceLevel, 0);
        player.EnhanceFail.CopyTo(st.EnhanceFail, 0);
    }

    private void HandleEnhanceStateReq(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcEnhanceStateReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        SendEnhanceState(player);
    }

    private void HandleEnhance(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcEnhanceReq.TryRead(packet, out ZcEnhanceReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        ZcEnhanceRes res = EnhanceOnce(player, req.Slot, req.Protect != 0);
        SendPacket(player, res);
        if (res.Result == (byte)EnhanceResult.Ok)
            SendEnhanceState(player);
    }

    private static bool OwnsAnyIn(ZonePlayer player, uint slot) => slot < EquipData.Slots ? player.EquipOwned[slot] != 0 : Array.Exists(player.AccOwned, b => b != 0);

    /// <summary>강화 한 번. 비용이 모자라거나 조건이 맞지 않으면 아무것도 바꾸지 않고 코드만 돌려준다.</summary>
    private ZcEnhanceRes EnhanceOnce(ZonePlayer player, uint slot, bool protect)
    {
        ZcEnhanceRes res = new ZcEnhanceRes { Slot = (byte)Math.Min(slot, 255u) };
        if (!Enhance.Enabled || slot >= EnhanceData.Slots)
        {
            res.Result = (byte)EnhanceResult.Unknown;
            return res;
        }
        res.Level = player.EnhanceLevel[slot];
        res.Streak = player.EnhanceFail[slot];
        if (!player.IsAlive || player.IsLeaving)
        {
            res.Result = (byte)EnhanceResult.Dead;
            return res;
        }
        if (!OwnsAnyIn(player, slot))
        {
            res.Result = (byte)EnhanceResult.NotOwned;
            return res;
        }
        uint level = player.EnhanceLevel[slot], streak = player.EnhanceFail[slot];
        EnhanceStep? row = Enhance.Find(level + 1);
        if (row == null)
        {
            res.Result = (byte)EnhanceResult.MaxLevel;
            return res;
        }
        if (player.Inventory.GetCount(row.StoneItemId) < row.Stones)
        {
            res.Result = (byte)EnhanceResult.NoStone;
            return res;
        }
        SpendCheck sc = CheckSpend(player, EnhanceData.GoldCurrencyId, row.Gold);
        if (sc != SpendCheck.Ok)
        {
            res.Result = (byte)(sc == SpendCheck.NotEnough ? EnhanceResult.NoGold : EnhanceResult.Unknown);
            return res;
        }
        if (!row.FailDown || level <= row.Floor)
            protect = false;                    // 떨어질 일이 없는 구간에서는 보호 요청을 무시한다(보호권을 요구하지도 쓰지도 않는다)
        if (protect && (row.ProtectItemId == 0 || player.Inventory.GetCount(row.ProtectItemId) < 1))
        {
            res.Result = (byte)EnhanceResult.NoProtect;
            return res;
        }

        uint rate = EnhanceData.EffectiveRate(row, streak);
        EnhanceData.Resolve(row, level, streak, NextEnhanceRoll(), protect, out uint newLevel, out uint newStreak, out bool success, out bool fell, out bool protectUsed);

        player.Inventory.TryRemove(row.StoneItemId, row.Stones, out _);
        if (row.Gold != 0)
            SpendCurrency(player, EnhanceData.GoldCurrencyId, row.Gold);
        if (protectUsed)
            player.Inventory.TryRemove(row.ProtectItemId, 1, out _);
        player.EnhanceLevel[slot] = (byte)newLevel;
        player.EnhanceFail[slot] = (byte)newStreak;
        player.SaveDirty = true;
        if (newLevel != level)
            ApplyHeroStats(player);             // 능력치와 전투력을 다시 계산한다

        res.Result = (byte)EnhanceResult.Ok;
        res.Success = success ? (byte)1 : (byte)0;
        res.Fell = fell ? (byte)1 : (byte)0;
        res.ProtectUsed = protectUsed ? (byte)1 : (byte)0;
        res.Level = (byte)newLevel;
        res.Streak = (byte)newStreak;
        res.Rate = (ushort)rate;
        SendInventory(player);
        SendCurrency(player, EnhanceData.GoldCurrencyId, 0);
        SaveNow(player);
        return res;
    }

    private void HandleUpgrade(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcUpgradeReq.TryRead(packet, out ZcUpgradeReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        SendPacket(player, UpgradeOnce(player, req.Category, req.Index));
    }

    /// <summary>승급 한 번: 갖고 있는 가장 높은 단계의 다음 단계를 얻는다(입지는 않는다). 조건이 맞지 않으면 아무것도 바꾸지 않는다.</summary>
    private ZcUpgradeRes UpgradeOnce(ZonePlayer player, uint category, uint index)
    {
        ZcUpgradeRes res = new ZcUpgradeRes { Category = (byte)Math.Min(category, 255u), Index = (byte)Math.Min(index, 255u) };
        bool equip = category == EquipUpgradeRow.CategoryEquip;
        if (!EquipUpgrades.Enabled || (!equip && category != EquipUpgradeRow.CategoryAccessory)
            || index >= (equip ? (uint)EquipData.Slots : (uint)AccessoryData.Kinds) || !(equip ? Equips.Enabled : Accessories.Enabled))
        {
            res.Result = (byte)UpgradeResult.Unknown;
            return res;
        }
        if (!player.IsAlive || player.IsLeaving)
        {
            res.Result = (byte)UpgradeResult.Dead;
            return res;
        }
        byte owned = equip ? player.EquipOwned[index] : player.AccOwned[index];
        int highest = TierBits.Highest(owned, EquipData.MaxTier);
        if (highest == 0)
        {
            res.Result = (byte)UpgradeResult.NeedLower;
            return res;
        }
        uint target = (uint)highest + 1;
        res.Tier = (byte)Math.Min(target, 255u);
        if (target > EquipData.MaxTier)
        {
            res.Result = (byte)UpgradeResult.AlreadyOwned;
            return res;
        }
        EquipUpgradeRow? row = EquipUpgrades.Find(category, target);
        if (row == null || !(equip ? Equips.CanWear(index, target) : Accessories.CanWear(index, target)))
        {
            res.Result = (byte)UpgradeResult.Unknown;
            return res;
        }
        if (player.Inventory.GetCount(row.PieceItemId) < row.Pieces)
        {
            res.Result = (byte)UpgradeResult.NoPiece;
            return res;
        }
        SpendCheck sc = CheckSpend(player, EnhanceData.GoldCurrencyId, row.Gold);
        if (sc != SpendCheck.Ok)
        {
            res.Result = (byte)(sc == SpendCheck.NotEnough ? UpgradeResult.NoGold : UpgradeResult.Unknown);
            return res;
        }

        player.Inventory.TryRemove(row.PieceItemId, row.Pieces, out _);
        if (row.Gold != 0)
            SpendCurrency(player, EnhanceData.GoldCurrencyId, row.Gold);
        if (equip)
            GiveEquip(player, index, target);
        else
            GiveAccessory(player, index, target);
        player.SaveDirty = true;
        res.Result = (byte)UpgradeResult.Ok;
        SendInventory(player);
        SendCurrency(player, EnhanceData.GoldCurrencyId, 0);
        if (equip)
        {
            SendEquip(player);
            SendPacket(player, new ZcEquipGainNotify { Slot = (byte)index, Tier = (byte)target });
        }
        else
        {
            SendAccessory(player);
            SendPacket(player, new ZcAccessoryGainNotify { Kind = (byte)index, Tier = (byte)target });
        }
        SaveNow(player);
        return res;
    }
}
