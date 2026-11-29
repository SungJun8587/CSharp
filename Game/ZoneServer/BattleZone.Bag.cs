// BattleZone.Bag.cs : 가방 확장. 재화(GameConsts.BagExpandCurrencyId)를 내고 가방을 한 단계(BagExpandSlots 칸) 늘린다.
// 규칙: 요청 -> 사망/단계 한도/재화 검사 -> 재화 차감 -> 단계 올림(칸 수 반영) -> 저장 -> 결과/재화/가방 통지. 비용은 BagRules.CostToNext(n 번째 확장 = 기본 비용 x n)다.
// 단계는 PlayerState.BagStep 으로 캐릭터와 함께 저장되므로 재접속/존 이동 뒤에도 유지된다. 한 번 늘린 칸은 줄지 않는다.
using System;
using Game.Generated;
using Game.ZoneCommon;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private void SendBagExpandResult(ZonePlayer player, BagExpandResult result)
    {
        SendPacket(player, new ZcBagExpandRes
        {
            Result = (byte)result,
            Step = player.BagStep,
            Slots = (byte)BagRules.SlotsAt(player.BagStep),
            NextCost = BagRules.CostToNext(player.BagStep),
        });
    }

    private void HandleBagExpand(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcBagExpandReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        BagExpandResult r = ExpandBag(player);
        SendBagExpandResult(player, r);
        if (r != BagExpandResult.Ok)
            return;

        SendCurrency(player, GameConsts.BagExpandCurrencyId, 0);
        SendInventory(player);
        SaveNow(player);
    }

    private BagExpandResult ExpandBag(ZonePlayer player)
    {
        if (!player.IsAlive || player.IsLeaving)
            return BagExpandResult.Dead;
        int step = player.BagStep;
        uint cost = BagRules.CostToNext(step);
        if (step >= BagRules.MaxStep)
            return BagExpandResult.MaxStep;
        SpendCheck sc = CheckSpend(player, GameConsts.BagExpandCurrencyId, cost);
        if (sc == SpendCheck.NotEnough)
            return BagExpandResult.NotEnough;
        if (sc != SpendCheck.Ok)
            return BagExpandResult.Unknown;

        SpendCurrency(player, GameConsts.BagExpandCurrencyId, cost);
        player.SetBagStep(step + 1);
        return BagExpandResult.Ok;
    }
}
