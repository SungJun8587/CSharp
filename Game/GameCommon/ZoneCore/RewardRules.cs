// RewardRules.cs : 데이터 표의 보상 한 줄(재화 또는 소모품 아이템 + 개수)을 검사하는 공용 규칙. 성장/출석 같은 이벤트 표가 함께 쓴다.
using System.Collections.Generic;

namespace Game.ZoneCore;

public static class RewardRules
{
    /// <summary>
    /// 보상 한 줄을 검사한다: 재화(currencyId)와 아이템(itemId) 중 정확히 하나, 개수 1 이상, 재화는 알려진 무료 재화로 상한 이하, 아이템은 소모품 표에 있고 가방 한 종류의 상한 이하.
    /// 존 서버는 유료 재화를 줄 수 없다. 틀리면 false 와 사유(앞에 붙일 위치는 호출한 쪽이 붙인다).
    /// </summary>
    public static bool ValidateGrant(uint currencyId, uint itemId, uint count, CurrencyData currencies, ConsumableData consumables, uint maxItemStack, out string reason)
    {
        reason = string.Empty;
        if ((currencyId == 0) == (itemId == 0)) { reason = "exactly one of currency/item"; return false; }
        if (count < 1) { reason = "count must be >= 1"; return false; }
        if (currencyId != 0)
        {
            if (!currencies.Has(currencyId)) { reason = $"unknown currency {currencyId}"; return false; }
            if (currencies.IsPaid(currencyId)) { reason = $"paid currency {currencyId} cannot be granted by the zone server"; return false; }
            if (count > currencies.MaxOf(currencyId)) { reason = $"count above the currency cap {currencies.MaxOf(currencyId)}"; return false; }
        }
        else
        {
            if (consumables.Find(itemId) == null) { reason = $"item {itemId} is not in the Consumable table"; return false; }
            if (count > maxItemStack) { reason = $"count must be <= {maxItemStack}"; return false; }
        }
        return true;
    }

    /// <summary>아이템 합계에 count 를 더한다. 같은 종류의 합이 maxItemStack 을 넘으면 false(한 번에 줄 수 있는 묶음 검증용).</summary>
    public static bool AddItemSum(Dictionary<uint, ulong> sums, uint itemId, uint count, uint maxItemStack)
    {
        sums.TryGetValue(itemId, out ulong have);
        sums[itemId] = have + count;
        return sums[itemId] <= maxItemStack;
    }
}
