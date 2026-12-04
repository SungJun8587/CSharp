// BattleZone.Rewards.cs : 아이템 보상 지급의 공통 규칙(퀘스트, 출석이 같이 쓴다).
// 규칙: 가방에 다 들어가면 가방으로, 안 들어가면 보상 전체를 우편(RewardMailDays 일 보관)으로 보낸다. 우편함도 가득이면 아무것도 바꾸지 않는다.
// TryReserveItems 는 자리만 확인하고, DeliverItems 는 실패하지 않으므로 둘 사이에서 실패할 수 있는 일은 DeliverItems 앞에서 끝내 둔다.
using System.Collections.Generic;
using Game.ZoneCommon;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>가방이 차서 우편으로 보내는 보상의 보관 일수(MailRecord.AllowedDays 중 하나).</summary>
    private const uint RewardMailDays = 30;

    private void GrantCurrencyRewards(ZonePlayer player, IReadOnlyDictionary<uint, uint> currencies)
    {
        foreach (KeyValuePair<uint, uint> kv in currencies)
            SendCurrency(player, kv.Key, AddCurrency(player, kv.Key, kv.Value));
    }

    private readonly RewardBundle _bundle = new RewardBundle();      // 보상 합산용(이 존의 틱 스레드에서만 쓰고 쓸 때마다 비운다)

    /// <summary>
    /// 아이템 보상을 받을 자리를 확인한다(같은 아이템은 합쳐 본다). 가방에 들어가면 true(mailed=false), 안 들어가도 우편함에 자리가 있으면 true(mailed=true),
    /// 둘 다 안 되면 false. 만료된 우편은 먼저 정리한다(그 밖에는 아무것도 바꾸지 않는다).
    /// </summary>
    private bool TryReserveItems(ZonePlayer p, IReadOnlyList<KeyValuePair<uint, uint>> items, out bool mailed)
    {
        mailed = false;
        if (items.Count == 0 || p.Inventory.CanAddAll(items))
            return true;
        if (SweepMails(p, NowUnix()))
            SendMailBox(p);
        if (items.Count > MailRecord.MaxRewards || p.Mails.Count >= PlayerState.MaxMails || !Inventory.Claimable(items))
            return false;                                       // 마지막 조건: 한 종류의 합이 MaxItemStack 을 넘는 우편은 영영 받을 수 없으므로 만들지 않는다
        mailed = true;
        return true;
    }

    /// <summary>TryReserveItems 로 확인한 보상을 준다(mailed 이면 우편으로, 아니면 가방에 넣고 가방/획득을 알린다). 실패하지 않는다.</summary>
    private void DeliverItems(ZonePlayer p, IReadOnlyList<KeyValuePair<uint, uint>> items, bool mailed, string mailTitle, string mailBody)
    {
        if (items.Count == 0)
            return;
        if (mailed)
        {
            AddMail(p, MailKind.Item, RewardMailDays, mailTitle, mailBody, items, NowUnix());
            SendMailBox(p);
            return;
        }
        p.Inventory.AddAll(items);
        SendInventory(p);
        foreach (KeyValuePair<uint, uint> kv in items)
            SendItemGain(p, kv.Key, kv.Value);
    }
}
