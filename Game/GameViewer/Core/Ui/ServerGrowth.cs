//***************************************************************************
// ServerGrowth.cs : 성장 이벤트를 서버와 연결하는 IGrowthBackend.
// 이벤트 목록은 데이터 표(Growth/GrowthReward)로, 시작일/접속일/받은 보상 표시와 오늘 번호는 World 의 성장 현황을 Pump 에서 모델에 옮겨 적는다.
// 받기 요청을 보내고 서버 응답(World.LastGrowthRes)이 오면 done 을 부른다. 레벨은 World.MyLevel 을 쓴다.
//***************************************************************************
using System;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    public sealed class ServerGrowthBackend : IGrowthBackend
    {
        private readonly UiGrowth _m;
        private readonly Func<ViewerSession> _session;
        private Action<UiResult> _done; private int _seq;

        public ServerGrowthBackend(UiGrowth model, Func<ViewerSession> session) { _m = model; _session = session; }

        /// <summary>데이터 표로 이벤트 목록을 다시 만든다. 접속(또는 존 이동)으로 데이터가 바뀔 때 부른다.</summary>
        public void SyncData(GameData data)
        {
            _m.Events.Clear();
            if (data != null)
                foreach (GrowthEventRow r in data.GrowthEvents)
                {
                    UiGrowthEvent e = new UiGrowthEvent { Id = r.Id, Name = r.Name, Title = string.IsNullOrEmpty(r.Title) ? r.Name : r.Title, Desc = r.Desc, Days = r.Days };
                    foreach (GrowthRewardRow w in r.Rewards) e.Rewards.Add(new UiGrowthReward { No = w.No, Cond = w.Cond, Target = w.Target, IsCurrency = w.IsCurrency, Id = w.IsCurrency ? w.CurrencyId : w.ItemId, Count = w.Count });
                    e.Rewards.Sort(delegate (UiGrowthReward a, UiGrowthReward b) { return a.No.CompareTo(b.No); });
                    _m.Events.Add(e);
                }
            ++_m.Version;
        }

        private static bool Live(ViewerSession s) { return s != null && s.State == SessionState.InZone; }

        public void Refresh() { ViewerSession s = _session(); if (Live(s)) s.RequestGrowthState(); }

        public void Claim(uint eventId, uint no, Action<UiResult> done)
        {
            ViewerSession s = _session();
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_done != null) { done(UiResult.Fail("이전 요청을 처리하는 중입니다")); return; }
            _seq = s.World.GrowthSeq; _done = done;
            if (!s.ClaimGrowth(eventId, no)) { _done = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        public bool Pump()
        {
            ViewerSession s = _session();
            bool changed = false;
            if (!Live(s))
            {
                if (_done != null) { Action<UiResult> d = _done; _done = null; d(UiResult.Fail("서버와 연결이 끊겼습니다")); changed = true; }
                return changed;
            }
            WorldModel w = s.World;
            uint level = (uint)Math.Max(1, w.MyLevel);
            bool diff = _m.Level != level;
            _m.Level = level;
            if (w.GrowthKnown)
            {
                diff |= _m.Today != w.GrowthToday;
                foreach (UiGrowthEvent e in _m.Events)
                {
                    uint start = 0, done = 0, last = 0, mask = 0;
                    foreach (GrowthEntry x in w.Growth) if (x.EventId == e.Id) { start = x.StartDay; done = x.DaysDone; last = x.LastDay; mask = x.Mask; break; }
                    if (e.StartDay != start || e.DaysDone != done || e.LastDay != last || e.Mask != mask) { e.StartDay = start; e.DaysDone = done; e.LastDay = last; e.Mask = mask; diff = true; }
                }
                _m.Today = w.GrowthToday;
            }
            if (diff) { ++_m.Version; changed = true; }
            if (_done != null && w.GrowthSeq != _seq && w.LastGrowthRes != null)
            {
                ZcGrowthRes r = w.LastGrowthRes; Action<UiResult> d = _done; _done = null;
                string text = ZcGrowthRes.Text(r);
                d(r.Result == (byte)GrowthResult.Ok ? UiResult.Success(text) : UiResult.Fail(text));
                changed = true;
            }
            return changed;
        }
    }
}
