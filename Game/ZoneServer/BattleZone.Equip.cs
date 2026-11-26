// BattleZone.Equip.cs : 장비(부위 5칸 x 단계 6). 장착한 장비는 영웅 능력치 보너스로 들어간다(StatsStaged: 레벨 배율 -> 판다 -> 장비 -> 계급).
// 이 파일은 장비 데이터, 장비 지급과 부위별 장착 단계 바꾸기(관리 명령), 저장한 장비의 복원을 둔다. 장비를 얻는 다른 경로는 아직 연결되지 않았다.
// 장비(입은 단계와 갖고 있는 단계)는 PlayerState 로 저장되며 players 표의 equip_worn/equip_owned 열에 들어간다.
using System;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    public EquipData Equips { get; set; } = new EquipData();

    /// <summary>모든 부위를 뜻하는 arg(한 벌 지급, 전체 해제).</summary>
    public const uint AllSlots = 255;

    /// <summary>내 장비 현황(입은 단계와 갖고 있는 단계)을 알린다.</summary>
    private void SendEquip(ZonePlayer player) => SendPacket(player, ZcEquipNotify.From(player.Equip, player.EquipOwned));

    /// <summary>
    /// 입장 때 저장된 장비를 복원한다. 갖고 있는 단계는 1~6 비트만 남기고, 입은 단계는 갖고 있는 것만 인정한다. 장비 표가 켜져 있는데 표에 없는 칸이 된 장비는 벗긴다(갖고 있는 것은 남는다).
    /// 표가 없는(꺼진) 서버는 값을 건드리지 않고 그대로 들고 있다가 다시 저장한다: 설정 실수로 Equip 표가 잠깐 빠져도 접속만 해서 장비가 지워지지 않게 한다.
    /// </summary>
    private void RestoreEquip(ZonePlayer player, PlayerState? restore)
    {
        for (int s = 0; s < EquipData.Slots; ++s)
        {
            byte owned = restore == null ? (byte)0 : (byte)(restore.EquipOwned[s] & 0x7E);
            byte worn = restore == null ? (byte)0 : restore.Equip[s];
            if (worn > EquipData.MaxTier || (worn != 0 && (owned & (1 << worn)) == 0) || (Equips.Enabled && !Equips.CanWear((uint)s, worn)))
                worn = 0;
            player.EquipOwned[s] = owned;
            player.Equip[s] = worn;
        }
    }

    private static bool Owns(ZonePlayer player, uint slot, uint tier) => (player.EquipOwned[slot] & (1 << (int)tier)) != 0;

    /// <summary>
    /// 장비를 준다(arg = 부위, 255 = 모든 부위 한 벌, value = 단계 1~6). 입지는 않는다. 표에 없는 칸은 BadArg, 표가 꺼져 있으면 NoData,
    /// 이미 갖고 있으면 NoEffect(한 벌은 하나라도 새로 받았을 때만 Ok, value = 새로 받은 수).
    /// </summary>
    private AdminResult AdminEquipGive(ZonePlayer player, uint slot, long tier, out long value)
    {
        value = 0;
        if ((slot >= EquipData.Slots && slot != AllSlots) || tier < 1 || tier > EquipData.MaxTier)
            return AdminResult.BadArg;
        if (!Equips.Enabled)
            return AdminResult.NoData;
        uint from = slot == AllSlots ? 0u : slot, to = slot == AllSlots ? EquipData.Slots - 1 : slot;
        long given = 0;
        for (uint s = from; s <= to; ++s)
        {
            if (!Equips.CanWear(s, (uint)tier))
            {
                if (slot != AllSlots)
                    return AdminResult.BadArg;
                continue;
            }
            if (Owns(player, s, (uint)tier))
                continue;
            player.EquipOwned[s] |= (byte)(1 << (int)tier);
            player.SaveDirty = true;
            ++given;
        }
        value = slot == AllSlots ? given : tier;
        if (given == 0)
            return AdminResult.NoEffect;
        SendEquip(player);
        return AdminResult.Ok;
    }

    /// <summary>부위(arg)에 장착한 단계를 바꾼다(value 0 = 해제, 1~6 = 단계. arg 255 는 해제만). 갖고 있지 않은 단계는 Unknown, 표에 없는 칸은 BadArg, 표가 꺼져 있으면 NoData, 그대로면 NoEffect.</summary>
    private AdminResult AdminEquip(ZonePlayer player, uint slot, long tier, out long value)
    {
        value = slot < EquipData.Slots ? player.Equip[slot] : 0;
        if (slot == AllSlots)
        {
            if (tier != 0)
                return AdminResult.BadArg;
            long cleared = 0;
            for (int s = 0; s < EquipData.Slots; ++s)
                if (player.Equip[s] != 0) { player.Equip[s] = 0; ++cleared; }
            if (cleared == 0)
                return AdminResult.NoEffect;
            player.SaveDirty = true;
            ApplyHeroStats(player);
            SendEquip(player);
            value = cleared;
            return AdminResult.Ok;
        }
        if (slot >= EquipData.Slots || tier < 0 || tier > EquipData.MaxTier)
            return AdminResult.BadArg;
        if (!Equips.Enabled)
            return AdminResult.NoData;
        if (!Equips.CanWear(slot, (uint)tier))
            return AdminResult.BadArg;
        if (tier > 0 && !Owns(player, slot, (uint)tier))
            return AdminResult.Unknown;
        if (player.Equip[slot] == tier)
            return AdminResult.NoEffect;

        player.Equip[slot] = (byte)tier;
        player.SaveDirty = true;
        ApplyHeroStats(player);
        SendEquip(player);
        value = tier;
        return AdminResult.Ok;
    }
}
