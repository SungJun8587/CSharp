// BattleZone.Items.cs : 가방 현황 통지와 소모품(물약) 사용. 보유 수량, 재사용 대기, 효과는 모두 서버가 정하며 클라이언트 요청은 검증한다.
// 규칙: 사용 요청 -> 사망/정의/보유/재사용 대기/효과 유무 검사 -> 수량 차감 -> 체력·MP 즉시 회복 + 상태 효과(본인) + 경험치(영웅/장착한 판다) -> 재사용 대기 기록 -> 결과 통지.
// 검사를 통과하지 못하면 수량도 재사용 대기도 건드리지 않는다. 재사용 대기는 CooldownGroup 이 같은 소모품끼리 공유한다.
using System;
using System.Collections.Generic;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>본인에게 가방 전체 현황을 보낸다(입장 때).</summary>
    private void SendInventory(ZonePlayer player)
    {
        List<KeyValuePair<uint, uint>> items = new List<KeyValuePair<uint, uint>>();
        player.Inventory.CopyTo(items, ZcInventoryNotify.MaxEntries);
        int n = items.Count;
        uint[] ids = new uint[n];
        uint[] counts = new uint[n];
        for (int i = 0; i < n; ++i)
        {
            ids[i] = items[i].Key;
            counts[i] = items[i].Value;
        }
        SendPacket(player, new ZcInventoryNotify { Count = n, BagStep = player.BagStep, ItemIds = ids, Counts = counts });
    }

    private void SendItemUseResult(ZonePlayer player, ItemUseResult result, uint itemId, uint cooldownGroup = 0, uint cooldownMs = 0)
    {
        SendPacket(player, new ZcItemUseResNotify
        {
            Result = (byte)result,
            ItemId = itemId,
            Remaining = player.Inventory.GetCount(itemId),
            CooldownGroup = cooldownGroup,
            CooldownMs = cooldownMs,
        });
    }

    private enum ConsumableGate { Ok, Dead, NotUsable, NotOwned, Cooldown }

    /// <summary>
    /// 소모품 사용/순간이동 캡슐이 함께 쓰는 사전 검사. 죽었거나 나가는 중 -> 정의 없음/종류 불일치(teleport 가 true 면 캡슐만, false 면 캡슐과 재료를 뺀 것) -> 미보유 -> 재사용 대기 순서이며,
    /// 어느 검사든 통과하지 못하면 수량과 재사용 대기를 건드리지 않는다. 대기 중이면 cooldownLeft 에 남은 ms. 성공하면 item 은 null 이 아니다.
    /// </summary>
    private ConsumableGate CheckConsumable(ZonePlayer player, uint itemId, bool teleport, out ConsumableTemplate? item, out ulong now, out uint cooldownLeft)
    {
        now = NowMs;
        cooldownLeft = 0;
        item = _consumables.Find(itemId);
        if (player.IsLeaving || !player.IsAlive)
            return ConsumableGate.Dead;
        if (item == null || (teleport ? !item.Teleport : item.Teleport || item.Material))      // 캡슐은 ZcTeleportReq 로만, 재료는 쓸 수 없다
            return ConsumableGate.NotUsable;
        if (player.Inventory.GetCount(itemId) == 0)
            return ConsumableGate.NotOwned;
        ulong readyAt = player.ItemReadyAt(item.CooldownKey);
        if (now < readyAt)
        {
            cooldownLeft = (uint)Math.Min(readyAt - now, uint.MaxValue);
            return ConsumableGate.Cooldown;
        }
        return ConsumableGate.Ok;
    }

    /// <summary>소모품 사용 요청. 결과는 요청한 본인에게만 알리고, 회복/상태 효과는 기존 통지(ZcHealNotify/ZcStatusNotify/ZcStatNotify)로 나간다.</summary>
    /// <summary>아이템을 얻었다고 본인에게 알린다(알림에는 지금 보유 수가 담긴다). 줍기/상점/퀘스트 보상이 같이 쓴다.</summary>
    private void SendItemGain(ZonePlayer player, uint itemId, uint count)
        => SendPacket(player, new ZcItemGainNotify { ItemId = itemId, Count = count, Total = player.Inventory.GetCount(itemId) });

    private void HandleItemUse(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcItemUseReq.TryRead(packet, out ZcItemUseReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint itemId = req.ItemId;
        ConsumableGate gate = CheckConsumable(player, itemId, teleport: false, out ConsumableTemplate? found, out ulong now, out uint cooldownLeft);
        if (gate != ConsumableGate.Ok)
        {
            SendItemUseResult(player, gate switch
            {
                ConsumableGate.Dead => ItemUseResult.Dead,
                ConsumableGate.NotOwned => ItemUseResult.NotOwned,
                ConsumableGate.Cooldown => ItemUseResult.Cooldown,
                _ => ItemUseResult.NotUsable,
            }, itemId, found?.CooldownGroup ?? 0, cooldownLeft);
            return;
        }
        ConsumableTemplate item = found!;

        StatusTemplate? status = item.StatusId != 0 ? FindStatusTemplate(item.StatusId) : null;
        StatusTemplate? hot = item.HotStatusId != 0 ? FindStatusTemplate(item.HotStatusId) : null;
        bool heals = (item.HpHeal > 0 || hot != null) && player.Hp < player.CombatStats.MaxHp;
        bool restores = item.MpHeal > 0 && player.MaxMp > 0 && player.Mp < player.MaxMp;
        bool heroExp = item.HeroExp > 0 && _levels.MaxLevel != 0 && player.Level < _levels.MaxLevel;
        bool petExp = item.PetExp > 0 && _pets.Enabled && player.Pets.CanEat(_pets);
        if (!heals && !restores && status == null && !heroExp && !petExp)
        {
            SendItemUseResult(player, ItemUseResult.NoEffect, itemId, item.CooldownGroup);
            return;
        }

        player.Inventory.TryRemove(itemId, 1, out _);
        player.ItemReadyAt(item.CooldownKey) = now + item.CooldownMs;
        player.SaveDirty = true;

        if (heals)
        {
            if (item.HpHeal > 0)
                Heal(player, item.HpHeal);
            if (hot != null)
                ApplyStatus(player, hot, player);       // 즉시 회복 뒤 이어지는 지속 회복
        }
        if (restores)
            RestoreMp(player, item.MpHeal);
        if (status != null)
            ApplyStatus(player, status, player);
        if (heroExp)
            GrantExp(player, item.HeroExp);
        if (petExp && player.Pets.AddExp(_pets, item.PetExp, out bool petLevelUp))
        {
            SendPetBook(player);
            if (petLevelUp)
            {
                ApplyHeroStats(player);              // 판다 레벨이 영웅 능력치 보정에 들어간다
                SaveNow(player);
            }
        }

        QuestCount(player, QuestData.Kind.UseItem, itemId);
        SendItemUseResult(player, ItemUseResult.Ok, itemId, item.CooldownGroup, item.CooldownMs);
    }
}
