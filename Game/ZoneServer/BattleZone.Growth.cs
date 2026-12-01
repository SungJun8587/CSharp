// BattleZone.Growth.cs : 성장 이벤트(누적 접속일/레벨 목표). 이벤트를 처음 본 날(KST 일 번호)이 시작일이고, 기간(Days, 0 이면 상시) 안에서 하루에 한 번 접속일이 오른다.
// 보상 한 줄이 목표 하나이며 직접 받는다: 요청 -> 이벤트/사망/기간/목표/받은 기록 검사 -> 아이템 보상이 가방에 안 들어가면 우편으로(우편함도 가득이면 아무것도 바꾸지 않고 MailFull)
// -> 받은 기록 갱신, 보상 지급 -> 저장 -> 결과/재화/가방/우편/현황 통지. 기간이 끝난 이벤트는 받을 수 없고(Closed) 받지 못한 보상은 사라진다(늦게 접속해도 소급해 주지 않는다).
// 기록은 PlayerState.Growth 로 캐릭터와 함께 저장된다. 성장 표가 없으면 기능이 꺼진다.
using System;
using System.Collections.Generic;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    // 성장 표의 한도가 상태 패킷의 한도와 어긋나면 컴파일이 멈춘다(상수 나눗셈).
    private const int GrowthLimitsMatch = 1 / (GrowthData.MaxEvents == PlayerState.MaxGrowth && GrowthData.CondDay == GrowthRules.CondDay && GrowthData.CondLevel == GrowthRules.CondLevel ? 1 : 0);

    /// <summary>성장 이벤트 표. 로드가 끝난 뒤 한 번 정한다(비어 있으면 성장 이벤트 기능이 꺼진다).</summary>
    public GrowthData Growth { get; set; } = new GrowthData();

    private static int FindGrowthRecord(ZonePlayer player, uint eventId)
    {
        for (int i = 0; i < player.Growth.Count; ++i)
            if (player.Growth[i].EventId == eventId)
                return i;
        return -1;
    }

    private void SnapshotGrowth(ZonePlayer player, PlayerState st)
    {
        if (!Growth.Enabled)
        {
            // 표가 없는 서버: 입장 때 받은 기록을 그대로 돌려준다(설정 실수로 표가 잠깐 빠져도 진행이 지워지지 않는다).
            RecordKeep.Return(player.GrowthKeep, st.Growth, PlayerState.MaxGrowth);
            return;
        }
        foreach (GrowthRecord r in player.Growth)
        {
            if (st.Growth.Count >= PlayerState.MaxGrowth)
                break;
            st.Growth.Add(r);
        }
    }

    /// <summary>저장된 성장 기록을 복원한다. 표에서 사라진 이벤트의 기록은 버리고, 받은 기록은 이벤트가 가진 보상 번호 비트만 남긴다.</summary>
    private void RestoreGrowth(ZonePlayer player, PlayerState? restore)
    {
        player.Growth.Clear();
        player.GrowthKeep = null;
        if (restore == null)
            return;
        if (!Growth.Enabled)
        {
            player.GrowthKeep = RecordKeep.Keep(restore.Growth);
            return;
        }
        foreach (GrowthRecord r in restore.Growth)
        {
            GrowthData.Event? e = Growth.Find(r.EventId);
            if (e != null && player.Growth.Count < PlayerState.MaxGrowth && FindGrowthRecord(player, r.EventId) < 0)
                player.Growth.Add(new GrowthRecord(r.EventId, r.StartDay, Math.Min(r.DaysDone, GrowthRules.MaxDaysDone), r.LastDay, r.ClaimedMask & (e.AllBits)));
        }
    }

    private ZcGrowthNotify _growthNotify;
    private readonly List<GrowthData.Reward> _growthTodo = new List<GrowthData.Reward>();        // 받기 한 번의 대상 목록(요청마다 새로 만들지 않는다, 존 스레드에서만 쓴다)

    /// <summary>본인에게 성장 이벤트 현황(오늘의 KST 일 번호와 이벤트별 기록)을 보낸다. 표가 없으면 보내지 않는다.</summary>
    private void SendGrowthState(ZonePlayer player)
    {
        if (!Growth.Enabled)
            return;
        if (_growthNotify.EventIds == null)
            _growthNotify = ZcGrowthNotify.Create();
        ref ZcGrowthNotify n = ref _growthNotify;       // 호출마다 배열을 새로 만들지 않는다(이 존의 틱 스레드에서만 쓴다)
        n.Count = 0;
        n.Today = TodayKst();
        foreach (GrowthRecord r in player.Growth)
        {
            if (n.Count >= PlayerState.MaxGrowth)
                break;
            n.EventIds[n.Count] = r.EventId;
            n.StartDays[n.Count] = r.StartDay;
            n.DaysDone[n.Count] = r.DaysDone;
            n.LastDays[n.Count] = r.LastDay;
            n.Masks[n.Count] = r.ClaimedMask;
            ++n.Count;
        }
        SendPacket(player, n);
    }

    /// <summary>
    /// 이벤트마다: 기록이 없으면 오늘을 시작일로 만들고, 기간 안이고 오늘 아직 안 셌으면 접속일을 하루 올린다.
    /// 입장, 현황 요청, 받기 요청 때 부른다(자정을 넘겨 접속해 있어도 다음 요청에 반영된다). 바뀌었으면 true.
    /// </summary>
    private bool TouchGrowth(ZonePlayer player)
    {
        if (!Growth.Enabled)
            return false;
        uint today = TodayKst();
        bool changed = false;
        foreach (GrowthData.Event e in Growth.Events)
        {
            int idx = FindGrowthRecord(player, e.Id);
            if (idx < 0)
            {
                if (player.Growth.Count >= PlayerState.MaxGrowth)
                    continue;
                player.Growth.Add(new GrowthRecord(e.Id, today, 0, 0, 0));
                idx = player.Growth.Count - 1;
                changed = true;
            }
            GrowthRecord rec = player.Growth[idx];
            if (GrowthRules.CanCountToday(e.Days, rec.StartDay, rec.LastDay, today))
            {
                rec.DaysDone = Math.Min(rec.DaysDone + 1, GrowthRules.MaxDaysDone);
                rec.LastDay = today;
                player.Growth[idx] = rec;
                changed = true;
            }
        }
        if (changed)
            player.SaveDirty = true;
        return changed;
    }

    private void HandleGrowthStateReq(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcGrowthStateReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        TouchGrowth(player);
        SendGrowthState(player);
    }

    private void HandleGrowth(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcGrowthReq.TryRead(packet, out ZcGrowthReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint granted = 0;
        bool mailed = false;
        GrowthResult r = !player.IsAlive || player.IsLeaving ? GrowthResult.Dead : ClaimGrowth(player, req.EventId, req.No, out granted, out mailed);
        SendPacket(player, new ZcGrowthRes { Result = (byte)r, Mailed = (byte)(mailed ? 1 : 0), EventId = req.EventId, Granted = granted });
        if (r != GrowthResult.Ok)
        {
            if (r != GrowthResult.Dead && r != GrowthResult.Unknown)
                SendGrowthState(player);                        // 받지 못해도 날짜가 넘어가 접속일이 오른 것을 알린다
            return;
        }
        SendGrowthState(player);
        SaveNow(player);
    }

    /// <summary>eventId 의 보상 no(0 이면 지금 받을 수 있는 전부)를 받는다.</summary>
    private GrowthResult ClaimGrowth(ZonePlayer player, uint eventId, uint no, out uint granted, out bool mailed)
    {
        granted = 0;
        mailed = false;
        if (!Growth.Enabled)
            return GrowthResult.Unknown;
        GrowthData.Event? e = Growth.Find(eventId);
        if (e == null)
            return GrowthResult.Unknown;
        TouchGrowth(player);                                    // 자정을 넘겨 접속해 있으면 오늘 접속일을 먼저 센다
        int idx = FindGrowthRecord(player, e.Id);
        if (idx < 0)
            return GrowthResult.Unknown;
        GrowthRecord rec = player.Growth[idx];
        if (GrowthRules.IsClosed(e.Days, rec.StartDay, TodayKst()))
            return GrowthResult.Closed;

        List<GrowthData.Reward> todo = _growthTodo;
        todo.Clear();
        if (no != 0)
        {
            GrowthData.Reward? rw = e.FindReward(no);
            if (rw == null)
                return GrowthResult.BadReward;
            if ((rec.ClaimedMask & rw.Bit) != 0)
                return GrowthResult.AlreadyClaimed;
            if (!GrowthRules.IsReached(rw.Cond, rw.Target, rec.DaysDone, player.Level))
                return GrowthResult.NotYet;
            todo.Add(rw);
        }
        else
        {
            foreach (GrowthData.Reward rw in e.Rewards)
                if ((rec.ClaimedMask & rw.Bit) == 0 && GrowthRules.IsReached(rw.Cond, rw.Target, rec.DaysDone, player.Level))
                    todo.Add(rw);
            if (todo.Count == 0)
                return GrowthResult.Nothing;
        }

        _bundle.Clear();
        uint bits = 0;
        foreach (GrowthData.Reward rw in todo)
        {
            bits |= rw.Bit;
            _bundle.Add(rw.IsCurrency, rw.IsCurrency ? rw.CurrencyId : rw.ItemId, rw.Count);
        }
        IReadOnlyList<KeyValuePair<uint, uint>> items = _bundle.Items();
        if (!TryReserveItems(player, items, out mailed))
            return GrowthResult.MailFull;

        // 여기부터는 실패하지 않는다.
        rec.ClaimedMask |= bits;
        player.Growth[idx] = rec;
        foreach (KeyValuePair<uint, uint> kv in _bundle.Currencies)
            SendCurrency(player, kv.Key, AddCurrency(player, kv.Key, kv.Value));
        DeliverItems(player, items, mailed, "성장 이벤트 보상", "성장 이벤트(" + e.Name + ") 보상입니다. 가방이 가득 차서 우편으로 보냈습니다.");
        granted = (uint)todo.Count;
        player.SaveDirty = true;
        return GrowthResult.Ok;
    }
}
