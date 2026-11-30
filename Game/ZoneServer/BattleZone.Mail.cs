// BattleZone.Mail.cs : 우편함(받기/읽기/지우기)과 관리 명령으로 우편 보내기.
// 우편은 PlayerState 의 한 구역(Mails)으로 재화/가방과 함께 저장된다. 받기는 "가방 공간 검사 -> 지급 -> 받은 때 기록 -> 즉시 저장" 순서라 아이템과 우편 기록이 같이 저장된다.
// 단품 우편은 가방에 아이템을 넣고(보상 번호에 CurrencyFlag 가 있으면 재화를 지갑에 더한다), 패키지 우편은 그 패키지를 구매한 것과 같이 얻는다(구매 즉시 보상은 바로 받고 레벨 보상은 상점에서 받는다). 이미 가진 패키지는 건너뛴다.
// 기한이 지난 우편은 우편함을 읽거나 바꿀 때 지운다. 보내기는 AdminEnabled 가 켜져 있을 때만 하고, 받는 캐릭터는 이 존에 접속해 있어야 한다.
using System;
using System.Collections.Generic;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private uint NowUnix() => (uint)Math.Clamp(UnixSeconds(), 0L, (long)uint.MaxValue);

    private static void SnapshotMails(ZonePlayer player, PlayerState st)
    {
        foreach (MailRecord m in player.Mails)
        {
            if (st.Mails.Count >= PlayerState.MaxMails)
                break;
            st.Mails.Add(m.Clone());
        }
    }

    /// <summary>저장된 우편함을 복원한다. 기한이 지난 우편은 버린다.</summary>
    private void RestoreMails(ZonePlayer player, PlayerState? restore)
    {
        player.Mails.Clear();
        player.NextMailId = 1;
        if (restore == null)
            return;
        uint now = NowUnix();
        foreach (MailRecord m in restore.Mails)
        {
            if (player.Mails.Count >= PlayerState.MaxMails || m.IsExpired(now))
                continue;
            player.Mails.Add(m.Clone());
        }
        if (player.Mails.Count != restore.Mails.Count)
            player.SaveDirty = true;
    }

    /// <summary>기한이 지난 우편을 지운다. 지웠으면 true.</summary>
    private static bool SweepMails(ZonePlayer player, uint now)
    {
        int removed = player.Mails.RemoveAll(m => m.IsExpired(now));
        if (removed != 0)
            player.SaveDirty = true;
        return removed != 0;
    }

    private void SendMailBox(ZonePlayer player) => SendPacket(player, new ZcMailNotify { Now = NowUnix(), Mails = player.Mails });

    private static MailRecord? FindMail(ZonePlayer player, uint mailId)
    {
        foreach (MailRecord m in player.Mails)
            if (m.MailId == mailId)
                return m;
        return null;
    }

    private void HandleMailList(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcMailListReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        SweepMails(player, NowUnix());
        SendMailBox(player);
    }

    private void HandleMail(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcMailReq.TryRead(packet, out ZcMailReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint now = NowUnix();
        bool changed = SweepMails(player, now);
        MailOp op = (MailOp)req.Op;
        MailResult r;
        uint count = 0;
        if (player.IsLeaving)
            r = MailResult.Leaving;
        else if (op == MailOp.Read)
        {
            MailRecord? m = FindMail(player, req.MailId);
            r = m == null ? MailResult.NotFound : MailResult.Ok;
            if (m != null && !m.Read)
            {
                m.Read = true;      // 클라이언트는 읽음 표시를 바로 바꿔 두므로 우편함(3KB)을 다시 보내지 않는다
                player.SaveDirty = true;
            }
        }
        else if (op == MailOp.Claim)
        {
            MailRecord? m = FindMail(player, req.MailId);
            r = m == null ? MailResult.NotFound : ClaimMail(player, m, now);
            if (r == MailResult.Ok)
                count = 1;
            changed |= r == MailResult.Ok || r == MailResult.AlreadyOwned;
        }
        else if (op == MailOp.ClaimAll)
        {
            r = ClaimAllMails(player, now, out count, out bool touched);
            changed |= touched;
        }
        else if (op == MailOp.DeleteRead)
        {
            count = (uint)player.Mails.RemoveAll(m => m.Read && m.Claimed);
            r = count != 0 ? MailResult.Ok : MailResult.NothingToClaim;
            if (count != 0)
            {
                player.SaveDirty = true;
                changed = true;
            }
        }
        else
            r = MailResult.Unknown;

        SendPacket(player, new ZcMailRes { Op = req.Op, Result = (byte)r, MailId = req.MailId, Count = count });
        if (changed)
            SendMailBox(player);
        if ((op == MailOp.Claim || op == MailOp.ClaimAll) && (r == MailResult.Ok || changed))
            SaveNow(player);
    }

    /// <summary>받을 수 있는 우편을 앞에서부터 받는다. 가방이 차는 등 하나가 막히면 거기서 멈춘다(앞에서 받은 것은 그대로).</summary>
    private MailResult ClaimAllMails(ZonePlayer player, uint now, out uint count, out bool touched)
    {
        count = 0;
        touched = false;
        MailResult first = MailResult.NothingToClaim;
        foreach (MailRecord m in player.Mails)
        {
            if (m.Claimed)
                continue;
            MailResult r = ClaimMail(player, m, now);
            if (r == MailResult.Ok)
            {
                ++count;
                touched = true;
                continue;
            }
            touched |= r == MailResult.AlreadyOwned;
            if (first == MailResult.NothingToClaim)
                first = r;
            if (r == MailResult.BagFull || r == MailResult.SlotFull)
                break;
        }
        return count != 0 ? MailResult.Ok : first;
    }

    /// <summary>
    /// 우편 하나의 보상을 받는다. 실패하면 아무것도 바꾸지 않는다. 다만 받을 패키지를 이미 모두 갖고 있거나 없는 패키지뿐이면(AlreadyOwned)
    /// 그 우편은 영영 받을 수 없으므로 "받은 우편"으로 바꿔 지울 수 있게 한다(무제한 우편이 우편함 칸을 막지 않도록).
    /// </summary>
    private MailResult ClaimMail(ZonePlayer player, MailRecord m, uint now)
    {
        if (m.Claimed)
            return MailResult.AlreadyClaimed;
        if (m.IsExpired(now))
            return MailResult.Expired;

        if (m.Kind == MailKind.Item)
        {
            // 보상은 아이템과 재화(번호에 CurrencyFlag)가 섞여 있다. 가방 공간을 먼저 보고(재화는 가방을 쓰지 않는다) 전부 주거나 아무것도 주지 않는다.
            List<KeyValuePair<uint, uint>> items = new List<KeyValuePair<uint, uint>>(m.Rewards.Count);
            foreach (KeyValuePair<uint, uint> r in m.Rewards)
                if (!MailRecord.IsCurrencyKey(r.Key))
                    items.Add(r);
            if (items.Count != 0 && !player.Inventory.CanAddAll(items))
                return MailResult.BagFull;
            if (items.Count != 0)
            {
                player.Inventory.AddAll(items);
                SendInventory(player);
            }
            foreach (KeyValuePair<uint, uint> r in m.Rewards)
            {
                if (!MailRecord.IsCurrencyKey(r.Key))
                    continue;
                uint cid = MailRecord.CurrencyOf(r.Key), gained = AddCurrency(player, cid, r.Value);      // 보유 상한을 넘는 만큼은 버린다(몬스터 보상과 같다)
                if (gained != 0)
                    SendCurrency(player, cid, gained);
            }
        }
        else
        {
            List<ShopData.Package> fresh = new List<ShopData.Package>();
            foreach (KeyValuePair<uint, uint> r in m.Rewards)
            {
                ShopData.Package? pkg = _shop.FindPackage(r.Key);
                if (pkg != null && FindPackageRecord(player, pkg.Id) < 0 && !fresh.Contains(pkg))
                    fresh.Add(pkg);
            }
            if (fresh.Count == 0)
            {
                m.ClaimedAt = now;
                m.Read = true;
                player.SaveDirty = true;
                return MailResult.AlreadyOwned;
            }
            if (player.Packages.Count + fresh.Count > PlayerState.MaxPackages)
                return MailResult.SlotFull;
            List<ShopData.PackageReward> all = new List<ShopData.PackageReward>();
            foreach (ShopData.Package pkg in fresh)
                all.AddRange(ImmediateRewards(pkg));
            if (!CanGrantRewards(player, all))
                return MailResult.BagFull;
            foreach (ShopData.Package pkg in fresh)
            {
                player.Packages.Add(new PackageRecord(pkg.Id, 0));
                GrantRewards(player, pkg, ImmediateRewards(pkg));
            }
            SendShopState(player);
        }
        m.ClaimedAt = now;
        m.Read = true;
        player.SaveDirty = true;
        return MailResult.Ok;
    }

    // ------------------------------------------------------------------------------------------------
    // 우편 보내기(관리)
    // ------------------------------------------------------------------------------------------------

    private void HandleMailSend(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcMailSendReq.TryRead(packet, out ZcMailSendReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint mailId = 0;
        MailSendResult r = !AdminEnabled ? MailSendResult.Disabled : SendMail(player, req, out mailId);
        if (AdminEnabled)
            LogManager.Warning("[BattleZone] mail send. zoneId={0}, charId={1}, target={2}, kind={3}, days={4}, rewards={5}, result={6}", ZoneId, player.Id, req.TargetCharId, req.Kind, req.Days, req.Rewards.Count, r);
        SendPacket(player, new ZcMailSendRes { Result = (byte)r, MailId = mailId });
    }

    /// <summary>우편함에 우편 한 통을 넣는다(빈 칸은 호출한 쪽이 확인했다). 번호는 접속 동안 올라가기만 한다. 패키지 우편의 보상은 (패키지 번호, 1)로 적는다. 운영 명령과 퀘스트 보상이 같이 쓴다.</summary>
    private static MailRecord AddMail(ZonePlayer to, MailKind kind, uint days, string title, string? body, IEnumerable<KeyValuePair<uint, uint>> rewards, uint now)
    {
        uint id = Math.Max(to.NextMailId, 1u);          // 지운 우편의 번호를 다시 쓰지 않는다(접속 동안)
        foreach (MailRecord m in to.Mails)
            id = Math.Max(id, m.MailId + 1);
        to.NextMailId = id + 1;
        MailRecord mail = new MailRecord
        {
            MailId = id, Kind = kind, ReceivedAt = now, ExpireAt = days == 0 ? 0u : now + days * 86400u,
            Title = MailRecord.Fit(title, MailRecord.TitleBytes), Body = MailRecord.Fit(body, MailRecord.BodyBytes),
        };
        foreach (KeyValuePair<uint, uint> r in rewards)
            mail.Rewards.Add(kind == MailKind.Package ? new KeyValuePair<uint, uint>(r.Key, 1u) : r);
        to.Mails.Add(mail);
        return mail;
    }

    private MailSendResult SendMail(ZonePlayer from, in ZcMailSendReq q, out uint mailId)
    {
        mailId = 0;
        MailKind kind = (MailKind)q.Kind;
        string title = (q.Title ?? "").Trim();
        if ((kind != MailKind.Package && kind != MailKind.Item) || Array.IndexOf(MailRecord.AllowedDays, (uint)q.Days) < 0
            || title.Length == 0 || q.Rewards.Count == 0 || q.Rewards.Count > MailRecord.MaxRewards)
            return MailSendResult.BadArg;

        HashSet<uint> seen = new HashSet<uint>();
        foreach (KeyValuePair<uint, uint> r in q.Rewards)
        {
            if (r.Key == 0 || !seen.Add(r.Key))
                return MailSendResult.BadArg;
            if (kind == MailKind.Package)
            {
                if (_shop.FindPackage(r.Key) == null)
                    return MailSendResult.NoPackage;
            }
            else if (MailRecord.IsCurrencyKey(r.Key))
            {
                uint max = _currencies.MaxOf(MailRecord.CurrencyOf(r.Key));        // 표에 없는 재화는 0 이라 거절된다
                if (r.Value == 0 || r.Value > max)
                    return MailSendResult.BadArg;
            }
            else if (r.Value == 0 || r.Value > GameConsts.MaxItemStack)
                return MailSendResult.BadArg;
        }

        ZonePlayer? to = q.TargetCharId == 0 ? from : FindEntity(q.TargetCharId) as ZonePlayer;
        if (to == null || to.IsLeaving)
            return MailSendResult.NotFound;
        uint now = NowUnix();
        bool swept = SweepMails(to, now);
        if (to.Mails.Count >= PlayerState.MaxMails)
        {
            if (swept)
                SendMailBox(to);
            return MailSendResult.MailboxFull;
        }

        MailRecord mail = AddMail(to, kind, q.Days, title, q.Body, q.Rewards, now);
        to.SaveDirty = true;
        SaveNow(to);
        SendMailBox(to);
        mailId = mail.MailId;
        return MailSendResult.Ok;
    }
}
