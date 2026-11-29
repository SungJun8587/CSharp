// BattleZone.Shop.cs : 상점 구매. 재화로 소모품을 사며, 일일 한도가 있는 상품은 오늘 산 수를 캐릭터 상태에 기록한다.
// 규칙: 요청 -> 상품/수량/사망/일일 한도/재화 검사 -> 가방에 넣기(실패하면 아무것도 바꾸지 않는다) -> 재화 차감 -> 구매 기록 -> 결과/재화/가방 통지 -> 즉시 저장.
// 재화, 가방, 구매 기록은 같은 PlayerState 로 저장되므로 롤백되어도 함께 되돌아간다. 유료 재화는 상품 검증에서 걸러지므로 이 경로에서 차감하는 재화는 모두 존 서버 재화다.
using System;
using System.Collections.Generic;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>KST(UTC+9) 기준 일 번호. 날짜는 존 서버의 시계로 정한다.</summary>
    private uint TodayKst() => (uint)((UnixSeconds() + 9 * 3600) / 86400);

    private static void SnapshotShopBuys(ZonePlayer player, PlayerState st)
    {
        foreach (ShopBuyRecord r in player.ShopBuys)
        {
            if (st.ShopBuys.Count >= PlayerState.MaxShopLimits)
                break;
            st.ShopBuys.Add(r);
        }
    }

    /// <summary>저장된 구매 기록을 복원한다. 표에서 사라졌거나 한도가 없어진 상품의 기록은 버린다.</summary>
    private void RestoreShopBuys(ZonePlayer player, PlayerState? restore)
    {
        player.ShopBuys.Clear();
        if (restore == null)
            return;
        foreach (ShopBuyRecord r in restore.ShopBuys)
        {
            ShopData.Product? p = _shop.Find(r.ProductId);
            if (p != null && p.DailyLimit != 0 && r.Count != 0 && player.ShopBuys.Count < PlayerState.MaxShopLimits)
                player.ShopBuys.Add(r);
        }
    }

    /// <summary>오늘 이 상품을 산 묶음 수.</summary>
    private static uint BoughtToday(ZonePlayer player, uint productId, uint today)
    {
        foreach (ShopBuyRecord r in player.ShopBuys)
            if (r.ProductId == productId && r.Day == today)
                return r.Count;
        return 0;
    }

    private void SendShopBuyResult(ZonePlayer player, ShopBuyResult result, uint productId, uint quantity, ShopData.Product? product, uint today)
    {
        uint left = uint.MaxValue;
        if (product != null && product.DailyLimit != 0)
        {
            uint used = BoughtToday(player, productId, today);
            left = used >= product.DailyLimit ? 0 : product.DailyLimit - used;
        }
        SendPacket(player, new ZcShopBuyRes { Result = (byte)result, ProductId = productId, Quantity = quantity, DailyLeft = left });
    }

    private void HandleShopBuy(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcShopBuyReq.TryRead(packet, out ZcShopBuyReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint today = TodayKst();
        ShopData.Product? p = _shop.Find(req.ProductId);
        ShopBuyResult r = BuyProduct(player, p, req.Quantity, today, out uint currencyId, out uint itemId);
        SendShopBuyResult(player, r, req.ProductId, r == ShopBuyResult.Ok ? req.Quantity : 0u, p, today);
        if (r != ShopBuyResult.Ok)
            return;

        SendCurrency(player, currencyId, 0);
        SendItemGain(player, itemId, p!.Count * req.Quantity);
        QuestCount(player, QuestData.Kind.BuyItem, itemId, p.Count * req.Quantity);
        SaveNow(player);
    }

    private ShopBuyResult BuyProduct(ZonePlayer player, ShopData.Product? p, uint quantity, uint today, out uint currencyId, out uint itemId)
    {
        currencyId = 0;
        itemId = 0;
        if (p == null)
            return ShopBuyResult.Unknown;
        if (quantity == 0 || quantity > ShopData.MaxQuantity)
            return ShopBuyResult.BadQuantity;
        if (!player.IsAlive || player.IsLeaving)
            return ShopBuyResult.Dead;

        uint used = BoughtToday(player, p.Id, today);
        if (p.DailyLimit != 0 && (ulong)used + quantity > p.DailyLimit)
            return ShopBuyResult.LimitReached;

        ulong cost = (ulong)p.Price * quantity;
        SpendCheck sc = CheckSpend(player, p.CurrencyId, cost);
        if (sc != SpendCheck.Ok)
            return sc == SpendCheck.NotEnough ? ShopBuyResult.NotEnough : ShopBuyResult.Unknown;

        ulong count = (ulong)p.Count * quantity;
        if (count > GameConsts.MaxItemStack || !player.Inventory.TryAdd(p.ItemId, (uint)count, out _))
            return ShopBuyResult.BagFull;

        SpendCurrency(player, p.CurrencyId, cost);
        if (p.DailyLimit != 0)
            RecordShopBuy(player, p.Id, today, used + quantity);
        player.SaveDirty = true;
        currencyId = p.CurrencyId;
        itemId = p.ItemId;
        return ShopBuyResult.Ok;
    }

    /// <summary>오늘 구매 수를 기록한다. 날짜가 지난 기록은 함께 지운다(상품 수가 MaxShopLimits 이하로 검증되므로 칸이 모자라지 않는다).</summary>
    private static void RecordShopBuy(ZonePlayer player, uint productId, uint today, uint total)
    {
        List<ShopBuyRecord> list = player.ShopBuys;
        for (int i = list.Count - 1; i >= 0; --i)
            if (list[i].Day != today && list[i].ProductId != productId)
                list.RemoveAt(i);
        for (int i = 0; i < list.Count; ++i)
        {
            if (list[i].ProductId == productId)
            {
                list[i] = new ShopBuyRecord(productId, today, total);
                return;
            }
        }
        list.Add(new ShopBuyRecord(productId, today, total));
    }
}
