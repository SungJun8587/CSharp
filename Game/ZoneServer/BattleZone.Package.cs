// BattleZone.Package.cs : 패키지 상품(구매, 레벨 보상 받기)과 상점 상태 통지.
// 패키지는 캐릭터마다 한 번 산다. 보상은 재화/소모품이며 Level 이 0이면 구매 즉시, 아니면 영웅이 그 레벨 이상일 때 직접 받는다(받은 보상은 비트 마스크로 기록).
// 규칙: 요청 -> 패키지/사망/소유/레벨/재화 검사 -> 보상 전체가 들어갈 가방 공간 검사(모자라면 아무것도 바꾸지 않는다) -> 재화 차감 -> 보상 지급 -> 기록 -> 결과/재화/가방 통지 -> 즉시 저장.
// 재화, 가방, 패키지 기록은 같은 PlayerState 로 저장되므로 롤백되어도 함께 되돌아간다. 재화 보상이 보유 상한을 넘는 만큼은 버려진다(몬스터 보상과 같다).
using System;
using System.Collections.Generic;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private static int FindPackageRecord(ZonePlayer player, uint packageId)
    {
        for (int i = 0; i < player.Packages.Count; ++i)
            if (player.Packages[i].PackageId == packageId)
                return i;
        return -1;
    }

    private void SnapshotPackages(ZonePlayer player, PlayerState st)
    {
        if (_shop.PackageCount == 0)
        {
            // 패키지 표가 없는 서버: 입장 때 받은 기록(이미 산 패키지)을 그대로 돌려준다.
            RecordKeep.Return(player.PackagesKeep, st.Packages, PlayerState.MaxPackages);
            return;
        }
        foreach (PackageRecord r in player.Packages)
        {
            if (st.Packages.Count >= PlayerState.MaxPackages)
                break;
            st.Packages.Add(r);
        }
    }

    /// <summary>저장된 패키지 기록을 복원한다. 표에서 사라진 패키지의 기록은 버리고, 사라진 보상의 비트는 지운다.</summary>
    private void RestorePackages(ZonePlayer player, PlayerState? restore)
    {
        player.Packages.Clear();
        player.PackagesKeep = null;
        if (restore == null)
            return;
        if (_shop.PackageCount == 0)
        {
            player.PackagesKeep = RecordKeep.Keep(restore.Packages);
            return;
        }
        foreach (PackageRecord r in restore.Packages)
        {
            ShopData.Package? p = _shop.FindPackage(r.PackageId);
            if (p != null && player.Packages.Count < PlayerState.MaxPackages && FindPackageRecord(player, r.PackageId) < 0)
                player.Packages.Add(new PackageRecord(r.PackageId, r.ClaimedMask & p.AllBits));
        }
    }

    /// <summary>본인에게 상점 상태(일일 한도 상품의 남은 수, 산 패키지와 받은 보상)를 보낸다.</summary>
    private void SendShopState(ZonePlayer player)
    {
        uint today = TodayKst();
        ZcShopStateNotify n = ZcShopStateNotify.Create();
        foreach (uint id in _shop.LimitedProductIds())
        {
            if (n.LimitCount >= PlayerState.MaxShopLimits)
                break;
            ShopData.Product p = _shop.Find(id)!;
            uint used = BoughtToday(player, id, today);
            n.ProductIds[n.LimitCount] = id;
            n.Left[n.LimitCount] = used >= p.DailyLimit ? 0 : p.DailyLimit - used;
            ++n.LimitCount;
        }
        foreach (PackageRecord r in player.Packages)
        {
            if (n.PackageCount >= PlayerState.MaxPackages)
                break;
            n.PackageIds[n.PackageCount] = r.PackageId;
            n.ClaimedMasks[n.PackageCount] = r.ClaimedMask;
            ++n.PackageCount;
        }
        SendPacket(player, n);
    }

    private void HandleShopStateReq(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!AcceptParsedRequest(player, ZcShopStateReq.TryRead(packet, out _)))
            return;
        SendShopState(player);
    }

    private void SendPackageResult(ZonePlayer player, PackageOp op, PackageResult result, uint packageId, uint granted)
    {
        int i = FindPackageRecord(player, packageId);
        SendPacket(player, new ZcPackageRes { Op = (byte)op, Result = (byte)result, PackageId = packageId, ClaimedMask = i >= 0 ? player.Packages[i].ClaimedMask : 0u, Granted = granted });
    }

    private void HandlePackage(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!AcceptParsedRequest(player, ZcPackageReq.TryRead(packet, out ZcPackageReq req)))
            return;

        PackageOp op = (PackageOp)req.Op;
        ShopData.Package? pkg = _shop.FindPackage(req.PackageId);
        PackageResult r;
        uint granted = 0;
        if (op != PackageOp.Buy && op != PackageOp.Claim && op != PackageOp.ClaimAll)
            r = PackageResult.Unknown;
        else if (pkg == null)
            r = PackageResult.Unknown;
        else if (!player.IsAlive || player.IsLeaving)
            r = PackageResult.Dead;
        else
            r = op == PackageOp.Buy ? BuyPackage(player, pkg, out granted) : ClaimPackage(player, pkg, op == PackageOp.Claim ? req.No : 0u, out granted);

        SendPackageResult(player, op, r, req.PackageId, granted);
        if (r == PackageResult.Ok)
            SaveNow(player);
    }

    private PackageResult BuyPackage(ZonePlayer player, ShopData.Package pkg, out uint granted)
    {
        granted = 0;
        if (FindPackageRecord(player, pkg.Id) >= 0)
            return PackageResult.AlreadyOwned;
        if (player.Level < pkg.MinLevel)
            return PackageResult.LevelLow;
        SpendCheck sc = CheckSpend(player, pkg.CurrencyId, pkg.Price);
        if (sc != SpendCheck.Ok)
            return sc == SpendCheck.NotEnough ? PackageResult.NotEnough : PackageResult.Unknown;
        if (player.Packages.Count >= PlayerState.MaxPackages)
            return PackageResult.Unknown;       // 검증이 막으므로 오지 않는 경로

        List<ShopData.PackageReward> now = ImmediateRewards(pkg);
        if (!CanGrantRewards(player, now))
            return PackageResult.BagFull;

        SpendCurrency(player, pkg.CurrencyId, pkg.Price);
        SendCurrency(player, pkg.CurrencyId, 0);
        player.Packages.Add(new PackageRecord(pkg.Id, 0));
        granted = GrantRewards(player, pkg, now);
        player.SaveDirty = true;
        return PackageResult.Ok;
    }

    /// <summary>보상 하나(no 가 0이 아닐 때) 또는 지금 받을 수 있는 보상 전부(no 가 0일 때)를 받는다.</summary>
    private PackageResult ClaimPackage(ZonePlayer player, ShopData.Package pkg, uint no, out uint granted)
    {
        granted = 0;
        int idx = FindPackageRecord(player, pkg.Id);
        if (idx < 0)
            return PackageResult.NotOwned;
        uint mask = player.Packages[idx].ClaimedMask;

        using var todoLease = ListPool<ShopData.PackageReward>.Lease();
        List<ShopData.PackageReward> todo = todoLease.Value;
        if (no != 0)
        {
            ShopData.PackageReward? rw = pkg.FindReward(no);
            if (rw == null)
                return PackageResult.BadReward;
            if ((mask & rw.Bit) != 0)
                return PackageResult.AlreadyClaimed;
            if (player.Level < rw.Level)
                return PackageResult.LevelLow;
            todo.Add(rw);
        }
        else
        {
            foreach (ShopData.PackageReward rw in pkg.Rewards)
                if ((mask & rw.Bit) == 0 && player.Level >= rw.Level)
                    todo.Add(rw);
            if (todo.Count == 0)
                return PackageResult.NothingToClaim;
        }

        if (!CanGrantRewards(player, todo))
            return PackageResult.BagFull;
        granted = GrantRewards(player, pkg, todo);
        player.SaveDirty = true;
        return PackageResult.Ok;
    }

    /// <summary>패키지를 얻는 즉시 받는 보상(레벨 0). 구매와 우편 받기가 같이 쓴다.</summary>
    private static List<ShopData.PackageReward> ImmediateRewards(ShopData.Package pkg)
    {
        List<ShopData.PackageReward> now = new List<ShopData.PackageReward>();
        foreach (ShopData.PackageReward rw in pkg.Rewards)
            if (rw.Level == 0)
                now.Add(rw);
        return now;
    }

    /// <summary>보상 아이템이 가방에 전부 들어가는가(같은 아이템은 합쳐 본다).</summary>
    private static bool CanGrantRewards(ZonePlayer player, List<ShopData.PackageReward> rewards)
    {
        using var itemsLease = ListPool<KeyValuePair<uint, uint>>.Lease();
        FillPackageRewardItems(rewards, itemsLease.Value);
        return player.Inventory.CanAddAll(itemsLease.Value);
    }

    private static void FillPackageRewardItems(List<ShopData.PackageReward> rewards, List<KeyValuePair<uint, uint>> items)
    {
        foreach (ShopData.PackageReward rw in rewards)
            if (!rw.IsCurrency)
                items.Add(new KeyValuePair<uint, uint>(rw.ItemId, rw.Count));
    }

    /// <summary>보상을 지급하고 패키지 기록의 받은 마스크를 갱신한 뒤 재화/가방을 알린다. 가방 공간은 미리 확인했어야 한다. 받은 보상 수를 돌려준다.</summary>
    private uint GrantRewards(ZonePlayer player, ShopData.Package pkg, List<ShopData.PackageReward> rewards)
    {
        using var itemsLease = ListPool<KeyValuePair<uint, uint>>.Lease();
        List<KeyValuePair<uint, uint>> items = itemsLease.Value;
        FillPackageRewardItems(rewards, items);
        using var currenciesLease = ListPool<uint>.Lease();
        List<uint> currencies = currenciesLease.Value;
        int idx = FindPackageRecord(player, pkg.Id);
        uint mask = player.Packages[idx].ClaimedMask;
        foreach (ShopData.PackageReward rw in rewards)
        {
            mask |= rw.Bit;
            if (rw.IsCurrency)
            {
                AddCurrency(player, rw.CurrencyId, rw.Count);
                if (!currencies.Contains(rw.CurrencyId))
                    currencies.Add(rw.CurrencyId);
            }
        }
        player.Packages[idx] = new PackageRecord(pkg.Id, mask);
        if (items.Count != 0)
        {
            player.Inventory.AddAll(items);                 // CanGrantRewards 로 이미 확인했다
            SendInventory(player);
        }
        foreach (uint cid in currencies)
            SendCurrency(player, cid, 0);
        return (uint)rewards.Count;
    }
}
