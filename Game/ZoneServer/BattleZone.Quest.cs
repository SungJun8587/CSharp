// BattleZone.Quest.cs : 퀘스트(임무) 진행의 서버 판정.
// 클라이언트는 "받기/완료/포기/건너뛰기, NPC 와 대화했다, 창을 열었다"만 요청하고, 진행(처치/스킬/줍기/사용/구매/위치/레벨/계급/판다/장비)은 모두 서버가 센다.
// 규칙: 사건 훅은 진행을 세고 표시만 한다(QuestDirty) -> 존 틱의 QuestUpdate 가 상태 목표 동기화, 위치 판정, 자동 시작/완료, 알림을 한 곳에서 처리한다.
//       받기/완료는 요청 -> 사망/NPC/거리/선행/레벨 검사 -> 보상이 들어갈 자리 검사(가방이 차면 우편으로, 우편함도 차면 아무것도 바꾸지 않는다) -> 완료 기록 -> 보상 지급 -> 알림 -> 즉시 저장.
// 퀘스트 표가 비어 있는 서버는 저장된 퀘스트 기록을 건드리지 않고 그대로 들고 있다가 다시 저장한다(설정 실수로 표가 잠깐 빠져도 진행이 지워지지 않게).
using System;
using System.Collections.Generic;
using Core.Util;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>한 플레이어의 퀘스트 상태를 훑는 간격(ms). 이 안에 레벨/계급/판다/장비 변화와 위치 목표가 반영된다.</summary>
    private const ulong QuestScanMs = 500;

    /// <summary>위치 목표(Reach/EnterRegion)가 남은 플레이어의 훑기 간격(ms). 목표 원(반지름 5~32)을 이동 중에 건너뛰지 않을 만큼 짧다.</summary>
    private const ulong QuestPositionScanMs = 200;

    /// <summary>퀘스트 보상 우편의 보관 일수(MailRecord.AllowedDays 중 하나).</summary>
    private const uint QuestMailDays = 30;

    /// <summary>퀘스트 표(Quest.json). 로드가 끝나면 바꾸지 않는다.</summary>
    public QuestData Quests { get; set; } = new QuestData();

    // 퀘스트 표의 한도가 장비/장신구 표의 한도와 어긋나면 컴파일이 멈춘다(상수 나눗셈).
    private const int QuestLimitsMatch = 1 / ((QuestData.EquipSlots == EquipData.Slots && QuestData.EquipTiers == EquipData.MaxTier && QuestData.AccessoryKinds == AccessoryData.Kinds && QuestData.AccessoryTiers == AccessoryData.MaxTier) ? 1 : 0);

    private readonly QuestSnapshot _questSnap = new QuestSnapshot();
    private readonly List<uint> _questIds = new List<uint>();
    private readonly List<uint> _questDoneIds = new List<uint>();
    private readonly List<uint> _questReady = new List<uint>();
    private ZcQuestNotify _questNotify;

    // ------------------------------------------------------------------------------------------------
    // 저장 상태 <-> 퀘스트 책
    // ------------------------------------------------------------------------------------------------

    private void SnapshotQuests(ZonePlayer player, PlayerState st)
    {
        if (Quests.Count == 0)
        {
            // 표가 없는 서버: 입장 때 받은 기록을 그대로 돌려준다.
            if (player.QuestKeepActive != null)
                foreach (QuestRecord r in player.QuestKeepActive)
                    st.Quests.Add(r.Clone());
            if (player.QuestKeepDone != null)
                st.QuestsDone.AddRange(player.QuestKeepDone);
            return;
        }
        foreach (QuestBook.Progress p in player.Quest.Active)
        {
            if (st.Quests.Count >= PlayerState.MaxQuestActive)
                break;
            QuestRecord r = new QuestRecord((ushort)p.QuestId, (ushort)p.Day);
            p.Value.CopyTo(r.Progress, 0);
            st.Quests.Add(r);
        }
        foreach (uint id in SortedDone(player))
        {
            if (st.QuestsDone.Count >= PlayerState.MaxQuestDone)
                break;
            st.QuestsDone.Add(new QuestDoneRecord((ushort)id, (ushort)player.Quest.Done[id]));
        }
    }

    /// <summary>끝낸 퀘스트 ID 를 번호 순으로(사전의 순서는 지웠다 다시 넣으면 달라져서 저장 지문이 괜히 바뀐다).</summary>
    private List<uint> SortedDone(ZonePlayer p)
    {
        _questDoneIds.Clear();
        foreach (uint id in p.Quest.Done.Keys)
            _questDoneIds.Add(id);
        _questDoneIds.Sort();
        return _questDoneIds;
    }

    /// <summary>입장 때 저장된 퀘스트를 되살린다. 표에서 사라진 퀘스트/한도를 넘는 기록/지난 날의 일일은 QuestBook.Restore 가 버린다.</summary>
    private void RestoreQuests(ZonePlayer player, PlayerState? restore)
    {
        player.Quest.Clear();
        player.QuestKeepActive = null;
        player.QuestKeepDone = null;
        if (restore == null)
            return;
        if (Quests.Count == 0)
        {
            player.QuestKeepActive = restore.Quests.Count != 0 ? new List<QuestRecord>(restore.Quests) : null;
            player.QuestKeepDone = restore.QuestsDone.Count != 0 ? new List<QuestDoneRecord>(restore.QuestsDone) : null;
            return;
        }
        List<(uint Id, uint Day, ushort[] Value)> active = new List<(uint, uint, ushort[])>();
        foreach (QuestRecord r in restore.Quests)
            active.Add((r.QuestId, r.Day, r.Progress));
        List<(uint Id, uint Day)> done = new List<(uint, uint)>();
        foreach (QuestDoneRecord d in restore.QuestsDone)
            done.Add((d.QuestId, d.Day));
        player.Quest.Restore(Quests, TodayKst(), active, done);
    }

    /// <summary>입장을 마친 뒤: 지난 날 정리, 상태 목표 동기화, 자동 시작/완료를 하고 현황을 보낸다.</summary>
    private void QuestOnEnter(ZonePlayer player)
    {
        if (Quests.Count == 0)
            return;
        player.QuestNextMs = NowMs + (player.Id % QuestScanMs);        // 모두가 같은 틱에 훑지 않게 어긋나게 시작한다
        QuestScan(player, true);
        SendQuestNotify(player);
    }

    // ------------------------------------------------------------------------------------------------
    // 사건 훅(진행만 세고 표시한다. 알림/자동 완료는 QuestUpdate 가 한다)
    // ------------------------------------------------------------------------------------------------

    private void QuestCount(ZonePlayer player, QuestData.Kind kind, uint targetId, uint amount = 1)
    {
        if (Quests.Count == 0 || player.IsLeaving)
            return;
        player.Quest.Count(Quests, kind, targetId, amount);
        if (player.Quest.HasChanges)
            player.QuestDirty = true;           // 진행이 바뀐 때만 훑는다(관계없는 처치마다 훑지 않는다)
    }

    // ------------------------------------------------------------------------------------------------
    // 틱: 상태 동기화 / 위치 / 자동 시작과 완료 / 알림
    // ------------------------------------------------------------------------------------------------

    private void QuestUpdate()
    {
        if (Quests.Count == 0)
            return;
        ulong now = NowMs;
        foreach (ZonePlayer p in _sessionToPlayer.Values)
        {
            if (p.IsLeaving)
                continue;
            if (p.QuestDirty || now >= p.QuestNextMs)
            {
                try { QuestScan(p, false); }
                catch (Exception e)
                {
                    p.QuestDirty = false;
                    p.QuestNextMs = now + QuestScanMs;           // 한 명의 예외가 다른 플레이어의 훑기를 막거나 같은 틱에 되풀이되지 않게 한다
                    LogThrottle.Error("battlezone.quest-scan", 1000, "[BattleZone] exception in quest scan. zoneId={0}, charId={1}, what={2}", ZoneId, p.Id, e);
                }
            }
        }
    }

    private QuestSnapshot SnapshotForQuest(ZonePlayer p)
    {
        QuestSnapshot s = _questSnap;
        s.Level = p.Level;
        s.Rank = p.Rank;
        s.HighestPet = 0;
        for (uint tier = 1; tier <= (uint)PetRules.MaxTier; ++tier)
        {
            uint lv = p.Pets.LevelOf(tier);
            s.PetLevels[tier] = lv;
            if (lv != 0)
                s.HighestPet = tier;
        }
        for (int i = 0; i < s.EquipTiers.Length && i < p.Equip.Length; ++i)
            s.EquipTiers[i] = p.Equip[i];
        s.AccTier = p.AccTier;
        return s;
    }

    /// <summary>
    /// 한 플레이어의 퀘스트를 한 번 훑는다: 날이 바뀌었으면 일일을 정리하고, 상태 목표를 맞추고, 위치 목표를 판정하고, 열린 자동 시작 퀘스트를 시작하고,
    /// 목표를 다 채운 자동 완료 퀘스트를 끝낸다(연쇄로 이어지는 다음 퀘스트까지 한도 안에서 반복). 바뀐 것은 알린다. enter 이면 현황 전체는 호출한 쪽이 보낸다.
    /// </summary>
    private void QuestScan(ZonePlayer p, bool enter, bool structural = false)
    {
        p.QuestDirty = false;
        QuestBook book = p.Quest;
        uint today = TodayKst();

        if (p.QuestDay != today)
        {
            p.QuestDay = today;             // 날짜가 바뀐 때만 일일을 정리한다(진행/완료 기록을 매번 훑지 않는다)
            int rolled = book.Rollover(Quests, today);
            if (rolled != 0)
            {
                structural = true;
                if (!enter)
                    SendQuestRes(p, QuestOp.Expired, QuestResult.Ok, 0, (uint)rolled);
            }
        }

        for (int round = 0; round < 8; ++round)
        {
            QuestSnapshot snap = SnapshotForQuest(p);
            book.Sync(Quests, snap);
            if (p.IsAlive && book.WantsPosition(Quests, ZoneId))
                book.Position(Quests, ZoneId, p.Pos.X, p.Pos.Y);

            _questIds.Clear();
            if (book.AutoStart(Quests, p.Level, today, snap, _questIds) != 0)
            {
                structural = true;
                if (!enter)
                    foreach (uint id in _questIds)
                        SendQuestRes(p, QuestOp.Started, QuestResult.Ok, id, 0);
            }

            bool completedAny = false;
            _questIds.Clear();
            book.Finished(Quests, _questIds);
            for (int i = 0; i < _questIds.Count; ++i)
            {
                QuestData.Quest? q = Quests.Find(_questIds[i]);
                if (q == null || !q.AutoComplete)
                    continue;
                QuestResult r = CompleteQuest(p, q);
                if (r == QuestResult.Ok)
                {
                    completedAny = true;
                    structural = true;
                }
                else if (r == QuestResult.BagFull && (p.QuestBlocked ??= new List<uint>(2)).IndexOf(q.Id) < 0)
                {
                    p.QuestBlocked.Add(q.Id);         // 막혔다는 알림은 퀘스트마다 한 번만. 자리가 나면 이어지는 훑기에서 저절로 끝난다
                    if (!enter)
                        SendQuestRes(p, QuestOp.Completed, QuestResult.BagFull, q.Id, 0);
                }
            }
            if (!completedAny)
                break;
        }

        if (p.QuestBlocked != null)
        {
            p.QuestBlocked.RemoveAll(id => book.Find(id) == null);        // 끝났거나 사라진 퀘스트는 막힘 표시를 푼다
            if (p.QuestBlocked.Count == 0)
                p.QuestBlocked = null;
        }
        p.QuestNextMs = NowMs + (book.WantsPosition(Quests, ZoneId) ? QuestPositionScanMs : QuestScanMs);

        if (enter)
        {
            p.SaveDirty |= book.HasChanges;
            book.ClearChanges();            // 입장 직후의 현황 전체는 호출한 쪽이 보낸다
        }
        else
            FlushQuestChanges(p, structural);

        if (p.QuestSaveNow)
        {
            p.QuestSaveNow = false;
            SaveNow(p);                     // 연쇄로 여러 개를 끝내도 저장은 한 번(변경 표시를 모두 쓴 뒤에 저장해야 다시 켜지지 않는다)
        }
    }

    /// <summary>쌓인 변화를 알린다. 목록이 바뀐 일(시작/완료/포기/날 바뀜)이 있었으면 현황 전체를, 아니면 진행 한 줄씩을 보낸다. 새로 목표를 다 채운 퀘스트는 완료 NPC 로 가라고 알린다.</summary>
    private void FlushQuestChanges(ZonePlayer p, bool structural)
    {
        QuestBook book = p.Quest;
        if (!book.HasChanges && !structural)
            return;

        p.SaveDirty = true;
        List<uint> ready = _questReady;
        ready.Clear();
        foreach (QuestBook.Change c in book.Changes)
        {
            QuestBook.Progress? pr = book.Find(c.QuestId);
            QuestData.Quest? q = Quests.Find(c.QuestId);
            if (pr != null && q != null && !q.AutoComplete && QuestBook.IsFinished(q, pr) && !ready.Contains(q.Id))
                ready.Add(q.Id);
            if (!structural)
                SendPacket(p, new ZcQuestProgress { QuestId = c.QuestId, ObjectiveNo = (byte)c.ObjectiveNo, Value = c.Value });
        }
        book.ClearChanges();

        if (structural)
            SendQuestNotify(p);
        foreach (uint id in ready)
            SendQuestRes(p, QuestOp.Ready, QuestResult.Ok, id, 0);
    }

    // ------------------------------------------------------------------------------------------------
    // 알림
    // ------------------------------------------------------------------------------------------------

    private void SendQuestRes(ZonePlayer p, QuestOp op, QuestResult result, uint questId, uint extra)
        => SendPacket(p, new ZcQuestRes { Op = (byte)op, Result = (byte)result, QuestId = questId, Extra = extra });

    private void SendQuestNotify(ZonePlayer p)
    {
        if (_questNotify.ActiveIds == null)
            _questNotify = ZcQuestNotify.Create();
        ref ZcQuestNotify n = ref _questNotify;
        Array.Clear(n.ActiveIds);
        Array.Clear(n.DoneIds);
        for (int i = 0; i < n.Progress.Length; ++i)
            Array.Clear(n.Progress[i]);

        int a = 0;
        foreach (QuestBook.Progress pr in p.Quest.Active)
        {
            if (a >= PlayerState.MaxQuestActive)
                break;
            n.ActiveIds[a] = (ushort)pr.QuestId;
            pr.Value.CopyTo(n.Progress[a], 0);
            ++a;
        }
        int d = 0;
        foreach (uint id in SortedDone(p))
        {
            if (d >= PlayerState.MaxQuestDone)
                break;
            n.DoneIds[d++] = (ushort)id;
        }
        n.ActiveCount = a;
        n.DoneCount = d;
        SendPacket(p, n);
    }

    // ------------------------------------------------------------------------------------------------
    // 요청
    // ------------------------------------------------------------------------------------------------

    private void HandleQuest(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcQuestReq.TryRead(packet, out ZcQuestReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        if (player.IsLeaving)
            return;

        QuestOp op = (QuestOp)req.Op;
        QuestBook book = player.Quest;
        uint today = TodayKst();
        QuestResult r;
        uint extra = 0;
        bool silentOk = false;

        if (Quests.Count == 0 && op != QuestOp.Sync)
        {
            SendQuestRes(player, op, QuestResult.Unknown, req.QuestId, 0);
            return;
        }

        switch (op)
        {
            case QuestOp.Accept:
            {
                QuestData.Quest? q = Quests.Find(req.QuestId);
                if (q == null) { r = QuestResult.Unknown; break; }
                if (q.AutoStart) { r = QuestResult.NotAllowed; break; }
                if (req.Arg != q.GiverNpcId) { r = QuestResult.WrongNpc; break; }
                r = QuestNpcReach(player, q.GiverNpcId);
                if (r != QuestResult.Ok) break;
                r = (QuestResult)(byte)book.Accept(Quests, q.Id, player.Level, today, SnapshotForQuest(player));
                if (r == QuestResult.Ok)
                    QuestScan(player, false, true);          // 이미 이룬 상태 목표를 맞추고 현황 전체를 보낸다
                break;
            }
            case QuestOp.Complete:
            {
                QuestData.Quest? q = Quests.Find(req.QuestId);
                if (q == null) { r = QuestResult.Unknown; break; }
                if (q.AutoComplete) { r = QuestResult.NotAllowed; break; }
                if (book.Find(q.Id) == null) { r = QuestResult.NotActive; break; }
                if (req.Arg != q.TurnInNpcId) { r = QuestResult.WrongNpc; break; }
                r = QuestNpcReach(player, q.TurnInNpcId);
                if (r != QuestResult.Ok) break;
                r = CompleteQuest(player, q);
                if (r == QuestResult.Ok)
                    QuestScan(player, false, true);          // 이어지는 퀘스트의 자동 시작과 현황 전체
                break;
            }
            case QuestOp.Abandon:
                r = (QuestResult)(byte)book.Abandon(Quests, req.QuestId);
                if (r == QuestResult.Ok)
                {
                    player.SaveDirty = true;
                    FlushQuestChanges(player, true);
                }
                break;
            case QuestOp.Skip:
            {
                int n = book.SkipTutorial(Quests, today);
                if (n == 0) { r = QuestResult.NothingToSkip; break; }
                extra = (uint)n;
                r = QuestResult.Ok;
                SendQuestRes(player, QuestOp.Skipped, QuestResult.Ok, 0, extra);
                player.QuestSaveNow = true;
                QuestScan(player, false, true);
                silentOk = true;
                break;
            }
            case QuestOp.Talk:
                r = QuestNpcReach(player, req.Arg);
                if (r == QuestResult.Ok)
                {
                    QuestCount(player, QuestData.Kind.TalkNpc, req.Arg);
                    silentOk = true;
                }
                break;
            case QuestOp.Window:
                if (req.Arg >= (uint)QuestData.Windows.Length) { r = QuestResult.Unknown; break; }
                book.OpenWindow(Quests, QuestData.Windows[req.Arg]);
                if (book.HasChanges)
                    player.QuestDirty = true;
                r = QuestResult.Ok;
                silentOk = true;
                break;
            case QuestOp.Sync:
                SendQuestNotify(player);
                return;
            default:
                r = QuestResult.Unknown;
                break;
        }

        if (!(silentOk && r == QuestResult.Ok))
            SendQuestRes(player, op, r, req.QuestId, extra);
    }

    /// <summary>NPC 가 이 존에 있고 닿을 만큼 가까운가. 종류는 가리지 않는다(Talk/Shop/Promote/PetGift 모두 임무를 줄 수 있다).</summary>
    private QuestResult QuestNpcReach(ZonePlayer player, uint npcId)
    {
        NpcData.Npc? npc = _npcs.Find(npcId);
        if (npc == null)
            return QuestResult.Unknown;
        if (!player.IsAlive)
            return QuestResult.Dead;
        if (npc.ZoneId != ZoneId)
            return QuestResult.TooFar;
        return NearNpc(player, npc) ? QuestResult.Ok : QuestResult.TooFar;
    }

    // ------------------------------------------------------------------------------------------------
    // 완료와 보상
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 퀘스트를 끝내고 보상을 준다. 아이템 보상이 가방에 안 들어가면 우편으로 보낸다(우편함도 가득이면 아무것도 바꾸지 않고 BagFull).
    /// 목표를 다 채우지 않았으면 NotFinished. 성공하면 완료 기록, 보상 지급, 완료 알림, 저장까지 끝낸다.
    /// </summary>
    private QuestResult CompleteQuest(ZonePlayer p, QuestData.Quest q)
    {
        QuestBook book = p.Quest;
        QuestBook.Progress? pr = book.Find(q.Id);
        if (pr == null)
            return QuestResult.NotActive;
        if (!QuestBook.IsFinished(q, pr))
            return QuestResult.NotFinished;
        if (!p.IsAlive || p.IsLeaving)
            return QuestResult.Dead;

        IReadOnlyList<KeyValuePair<uint, uint>> items = q.ItemRewards;        // 같은 아이템끼리 합친 목록(표에서 한 번 만든다)

        bool mail = false;
        if (items.Count != 0 && !p.Inventory.CanAddAll(items))
        {
            uint now = NowUnix();
            if (SweepMails(p, now))
                SendMailBox(p);
            if (items.Count > MailRecord.MaxRewards || p.Mails.Count >= PlayerState.MaxMails)
                return QuestResult.BagFull;
            mail = true;
        }

        QuestBook.Result done = book.Complete(Quests, q.Id, TodayKst());
        if (done != QuestBook.Result.Ok)
            return (QuestResult)(byte)done;

        // 여기부터는 실패하지 않는다.
        bool equipChanged = false, accChanged = false;
        Dictionary<uint, uint> gained = new Dictionary<uint, uint>();
        foreach (QuestData.Reward rw in q.Rewards)
        {
            if (rw.IsCurrency)
            {
                gained.TryGetValue(rw.CurrencyId, out uint sum);
                gained[rw.CurrencyId] = sum + AddCurrency(p, rw.CurrencyId, rw.Count);
            }
            else if (rw.IsEquip)
            {
                if (Equips.Enabled && rw.EquipSlot < EquipData.Slots && rw.EquipTier <= EquipData.MaxTier && Equips.CanWear(rw.EquipSlot, rw.EquipTier))
                {
                    GiveEquip(p, rw.EquipSlot, rw.EquipTier);
                    equipChanged = true;
                }
            }
            else if (rw.IsAccessory)
            {
                if (Accessories.Enabled && rw.AccKind < AccessoryData.Kinds && rw.AccTier <= AccessoryData.MaxTier && Accessories.CanWear(rw.AccKind, rw.AccTier))
                {
                    GiveAccessory(p, rw.AccKind, rw.AccTier);
                    accChanged = true;
                }
            }
        }

        if (items.Count != 0)
        {
            if (mail)
                MailQuestItems(p, q, items);
            else
            {
                p.Inventory.TryAddAll(items);
                SendInventory(p);
                foreach (KeyValuePair<uint, uint> kv in items)
                    SendItemGain(p, kv.Key, kv.Value);
            }
        }
        foreach (KeyValuePair<uint, uint> g in gained)
            SendCurrency(p, g.Key, g.Value);
        if (equipChanged)
            SendEquip(p);
        if (accChanged)
            SendAccessory(p);
        foreach (QuestData.Reward rw in q.Rewards)
            if (rw.HeroExp)
                GrantExp(p, rw.Count);          // 레벨이 오르면 상태 목표는 다음 훑기에서 맞춘다

        p.QuestDirty = true;
        p.SaveDirty = true;
        p.QuestSaveNow = true;
        SendQuestRes(p, QuestOp.Completed, QuestResult.Ok, q.Id, mail ? 1u : 0u);
        return QuestResult.Ok;
    }

    /// <summary>가방에 못 넣는 아이템 보상을 우편(보관 QuestMailDays 일)으로 보낸다. 자리는 호출한 쪽이 확인했다.</summary>
    private void MailQuestItems(ZonePlayer p, QuestData.Quest q, IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        AddMail(p, MailKind.Item, QuestMailDays, "임무 보상", q.Name + " 보상입니다. 가방이 가득 차서 우편으로 보냈습니다.", items, NowUnix());
        SendMailBox(p);
    }
}
