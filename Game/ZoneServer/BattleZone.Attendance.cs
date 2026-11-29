// BattleZone.Attendance.cs : 출석 이벤트(7/15/30일). 이벤트마다 하루(KST 자정 기준)에 한 번 출석하고, 누적 출석 일수째의 보상을 받는다.
// 규칙: 요청 -> 이벤트/사망/오늘 출석 여부 검사 -> 아이템 보상이 가방에 안 들어가면 우편으로(우편함도 가득이면 아무것도 바꾸지 않고 MailFull) -> 출석 기록 갱신, 보상 지급 -> 저장 -> 결과/재화/가방/우편/현황 통지.
// 빠진 날이 있어도 누적 일수는 줄지 않고, 모든 날을 받은 이벤트는 끝난다(캐릭터마다 한 번). 이벤트 표(Attendance)가 없으면 기능이 꺼진다.
// 출석 기록은 PlayerState.Attendance 로 캐릭터와 함께 저장되므로 재접속/존 이동 뒤에도 유지된다.
using System;
using System.Collections.Generic;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    // 출석 표의 한도가 상태 패킷/출석 규칙의 한도와 어긋나면 컴파일이 멈춘다(상수 나눗셈).
    private const int AttendanceLimitsMatch = 1 / (AttendanceData.MaxEvents == PlayerState.MaxAttendance && AttendanceData.MaxDays == AttendanceRules.MaxDays ? 1 : 0);

    /// <summary>출석 이벤트 표. 로드가 끝난 뒤 한 번 정한다(비어 있으면 출석 기능이 꺼진다).</summary>
    public AttendanceData Attendance { get; set; } = new AttendanceData();

    private static int FindAttendanceRecord(ZonePlayer player, uint eventId)
    {
        for (int i = 0; i < player.Attendance.Count; ++i)
            if (player.Attendance[i].EventId == eventId)
                return i;
        return -1;
    }

    private void SnapshotAttendance(ZonePlayer player, PlayerState st)
    {
        if (!Attendance.Enabled)
        {
            // 표가 없는 서버: 입장 때 받은 기록을 그대로 돌려준다(설정 실수로 표가 잠깐 빠져도 진행이 지워지지 않는다).
            RecordKeep.Return(player.AttendanceKeep, st.Attendance, PlayerState.MaxAttendance);
            return;
        }
        foreach (AttendanceRecord r in player.Attendance)
        {
            if (st.Attendance.Count >= PlayerState.MaxAttendance)
                break;
            st.Attendance.Add(r);
        }
    }

    /// <summary>저장된 출석 기록을 복원한다. 표에서 사라진 이벤트의 기록은 버리고, 일수가 이벤트의 총 일수를 넘으면 맞춘다.</summary>
    private void RestoreAttendance(ZonePlayer player, PlayerState? restore)
    {
        player.Attendance.Clear();
        player.AttendanceKeep = null;
        if (restore == null)
            return;
        if (!Attendance.Enabled)
        {
            player.AttendanceKeep = RecordKeep.Keep(restore.Attendance);
            return;
        }
        foreach (AttendanceRecord r in restore.Attendance)
        {
            AttendanceData.Event? e = Attendance.Find(r.EventId);
            if (e != null && player.Attendance.Count < PlayerState.MaxAttendance && FindAttendanceRecord(player, r.EventId) < 0)
                player.Attendance.Add(new AttendanceRecord(r.EventId, Math.Min(r.DaysDone, e.Days), r.LastDay));
        }
    }

    private ZcAttendanceNotify _attendanceNotify;

    /// <summary>본인에게 출석 현황(오늘의 KST 일 번호와 이벤트별 누적 일수/마지막 출석한 날)을 보낸다. 표가 없으면 보내지 않는다.</summary>
    private void SendAttendanceState(ZonePlayer player)
    {
        if (!Attendance.Enabled)
            return;
        if (_attendanceNotify.EventIds == null)
            _attendanceNotify = ZcAttendanceNotify.Create();
        ref ZcAttendanceNotify n = ref _attendanceNotify;       // 호출마다 배열을 새로 만들지 않는다(이 존의 틱 스레드에서만 쓴다)
        n.Count = 0;
        n.Today = TodayKst();
        foreach (AttendanceRecord r in player.Attendance)
        {
            if (n.Count >= PlayerState.MaxAttendance)
                break;
            n.EventIds[n.Count] = r.EventId;
            n.DaysDone[n.Count] = r.DaysDone;
            n.LastDays[n.Count] = r.LastDay;
            ++n.Count;
        }
        SendPacket(player, n);
    }

    /// <summary>입장 때 오늘 출석할 수 있는 이벤트 전부에 자동으로 출석한다(그날 첫 접속). 우편함까지 가득이면 조용히 넘어가고 창에서 직접 할 수 있다. 끄면 출석은 요청으로만 한다.</summary>
    public bool AutoCheckIn { get; set; } = true;

    private void AutoAttendance(ZonePlayer player)
    {
        if (!AutoCheckIn || !Attendance.Enabled || !player.IsAlive || player.IsLeaving)
            return;
        if (CheckIn(player, 0, out uint advanced, out bool mailed) != AttendanceResult.Ok)
            return;
        SendPacket(player, new ZcAttendanceRes { Result = (byte)AttendanceResult.Ok, Mailed = (byte)(mailed ? 1 : 0), EventId = 0, Advanced = advanced });
    }

    private void HandleAttendanceStateReq(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcAttendanceStateReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }
        SendAttendanceState(player);
    }

    private void HandleAttendance(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcAttendanceReq.TryRead(packet, out ZcAttendanceReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint advanced = 0;
        bool mailed = false;
        AttendanceResult r = !player.IsAlive || player.IsLeaving ? AttendanceResult.Dead : CheckIn(player, req.EventId, out advanced, out mailed);
        SendPacket(player, new ZcAttendanceRes { Result = (byte)r, Mailed = (byte)(mailed ? 1 : 0), EventId = req.EventId, Advanced = advanced });
        if (r != AttendanceResult.Ok)
            return;
        SendAttendanceState(player);
        SaveNow(player);
    }

    /// <summary>eventId 의 이벤트(0 이면 오늘 출석할 수 있는 이벤트 전부)에 출석하고 보상을 준다.</summary>
    private AttendanceResult CheckIn(ZonePlayer player, uint eventId, out uint advanced, out bool mailed)
    {
        advanced = 0;
        mailed = false;
        if (!Attendance.Enabled)
            return AttendanceResult.Unknown;

        List<AttendanceData.Event> targets = new List<AttendanceData.Event>();
        if (eventId == 0)
            targets.AddRange(Attendance.Events);
        else
        {
            AttendanceData.Event? one = Attendance.Find(eventId);
            if (one == null)
                return AttendanceResult.Unknown;
            targets.Add(one);
        }

        uint today = TodayKst();
        List<AttendanceData.Event> todo = new List<AttendanceData.Event>();
        bool anyOpen = false;                                   // 아직 끝나지 않은 이벤트가 있는가(오늘 이미 했더라도)
        foreach (AttendanceData.Event e in targets)
        {
            int idx = FindAttendanceRecord(player, e.Id);
            uint done = idx >= 0 ? player.Attendance[idx].DaysDone : 0u;
            uint last = idx >= 0 ? player.Attendance[idx].LastDay : 0u;
            if (done < e.Days)
                anyOpen = true;
            if (AttendanceRules.CanCheckIn(done, last, e.Days, today))
                todo.Add(e);
        }
        if (todo.Count == 0)
            return anyOpen ? AttendanceResult.AlreadyToday : AttendanceResult.Finished;

        // 이번에 받는 보상(재화는 종류별 합, 아이템은 종류별 합)
        Dictionary<uint, uint> currencies = new Dictionary<uint, uint>();
        Dictionary<uint, uint> itemSums = new Dictionary<uint, uint>();
        foreach (AttendanceData.Event e in todo)
        {
            int idx = FindAttendanceRecord(player, e.Id);
            uint day = (idx >= 0 ? player.Attendance[idx].DaysDone : 0u) + 1;
            foreach (AttendanceData.Reward rw in e.RewardsOf(day))
            {
                Dictionary<uint, uint> sums = rw.IsCurrency ? currencies : itemSums;
                uint key = rw.IsCurrency ? rw.CurrencyId : rw.ItemId;
                sums.TryGetValue(key, out uint have);
                sums[key] = have + rw.Count;
            }
        }
        // 한 날의 같은 아이템 합은 데이터 검증이 MaxItemStack 이하로 막지만, 여러 이벤트가 겹친 날의 합은 가방/우편 확인(TryReserveItems)이 거른다.
        List<KeyValuePair<uint, uint>> items = new List<KeyValuePair<uint, uint>>(itemSums);
        if (!TryReserveItems(player, items, out mailed))
            return AttendanceResult.MailFull;

        // 여기부터는 실패하지 않는다.
        foreach (AttendanceData.Event e in todo)
        {
            int idx = FindAttendanceRecord(player, e.Id);
            if (idx >= 0)
                player.Attendance[idx] = new AttendanceRecord(e.Id, player.Attendance[idx].DaysDone + 1, today);
            else
                player.Attendance.Add(new AttendanceRecord(e.Id, 1, today));
            ++advanced;
        }
        foreach (KeyValuePair<uint, uint> kv in currencies)
            SendCurrency(player, kv.Key, AddCurrency(player, kv.Key, kv.Value));
        DeliverItems(player, items, mailed, "출석 보상", "출석 이벤트 보상입니다. 가방이 가득 차서 우편으로 보냈습니다.");
        player.SaveDirty = true;
        return AttendanceResult.Ok;
    }
}
