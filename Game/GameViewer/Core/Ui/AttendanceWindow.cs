//***************************************************************************
// AttendanceWindow.cs : 출석 이벤트 창(위 탭은 일수별 7일/15일/30일처럼 있는 것만 나오고, 같은 일수의 이벤트가 여럿이면 그 탭 아래 서브탭에 이름으로 나열된다. 이벤트는 표에서 0~4개). 날짜 칸마다 그 날의 보상을 보여 주고, 받은 날/오늘 받을 날을 표시한다.
// 출석은 서버가 그날 첫 접속에 자동으로 해 준다(단추는 없다). 서버가 못 해 준 이벤트가 남아 있으면 창이 열릴 때 IAttendanceBackend 로 한 번 더 요청한다. 창이 열려 있는 동안 서버 상태가 바뀌면 칸이 따라 바뀐다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    /// <summary>출석 보상 한 줄.</summary>
    public sealed class UiAttendanceReward
    {
        public uint Day, Id, Count; public bool IsCurrency;
    }

    /// <summary>출석 이벤트. DaysDone/LastDay 는 서버가 알려 주는 기록이다.</summary>
    public sealed class UiAttendanceEvent
    {
        public uint Id, Days, DaysDone, LastDay; public string Name = "", Title = "", Desc = "";
        public readonly List<UiAttendanceReward> Rewards = new List<UiAttendanceReward>();

        public bool Finished { get { return DaysDone >= Days; } }
        /// <summary>오늘 이미 출석했는가(today 는 서버의 오늘 일 번호).</summary>
        public bool DoneToday(uint today) { return DaysDone > 0 && LastDay == today; }
        public bool CanCheckIn(uint today) { return !Finished && !DoneToday(today); }
        public List<UiAttendanceReward> RewardsOf(uint day) { List<UiAttendanceReward> l = new List<UiAttendanceReward>(); foreach (UiAttendanceReward r in Rewards) if (r.Day == day) l.Add(r); return l; }
    }

    public sealed class UiAttendance
    {
        public readonly List<UiAttendanceEvent> Events = new List<UiAttendanceEvent>();
        public uint Today;
        public string Notice = ""; public int NoticeSeq;       // 서버가 자동으로 출석해 준 알림(앱이 NoticeSeq 가 오르면 로그/토스트로 보인다)
        public int Version;                                 // 값이 바뀔 때 오른다(창이 칸을 다시 그린다)
        public UiAttendanceEvent Find(uint id) { foreach (UiAttendanceEvent e in Events) if (e.Id == id) return e; return null; }
        public int Claimable { get { int n = 0; foreach (UiAttendanceEvent e in Events) if (e.CanCheckIn(Today)) ++n; return n; } }
    }

    public interface IAttendanceBackend
    {
        void Refresh();                                                      // 창을 열 때: 서버에 현황을 다시 묻는다
        void CheckIn(uint eventId, Action<UiResult> done);                   // eventId 0 = 오늘 할 수 있는 이벤트 전부
        bool Pump();                                                         // 프레임마다: 서버 응답과 상태를 반영한다. 화면을 다시 계산해야 하면 true
    }

    /// <summary>서버 없이 창을 볼 때 쓰는 백엔드(메모리 안에서만 출석한다. 보상은 지급하지 않는다).</summary>
    public sealed class LocalAttendanceBackend : IAttendanceBackend
    {
        private readonly UiAttendance _m;
        public LocalAttendanceBackend(UiAttendance m) { _m = m; }
        public void Refresh() { }
        public bool Pump() { return false; }
        public void CheckIn(uint eventId, Action<UiResult> done)
        {
            int n = 0;
            foreach (UiAttendanceEvent e in _m.Events)
                if ((eventId == 0 || e.Id == eventId) && e.CanCheckIn(_m.Today)) { ++e.DaysDone; e.LastDay = _m.Today; ++n; }
            ++_m.Version;
            done(n > 0 ? UiResult.Success("출석했습니다") : UiResult.Fail("오늘은 이미 출석했습니다"));
        }
    }

    /// <summary>출석 이벤트 창.</summary>
    public sealed class AttendanceWindow : UiWindow
    {
        public const string WindowId = "attendance";
        private const int PerRow = 7;
        private const float WinH = 540, RowH = 100, InnerW = UiWindowSize.WideW - 2 * UiWindowSize.Pad;
        private const float BarY = WinH - UiWindowSize.Pad - 12, SubH = 28;

        private readonly UiAttendance _m;
        private readonly IAttendanceBackend _backend;
        private readonly UiTabBar _tabs;
        private readonly List<List<UiAttendanceEvent>> _groups = new List<List<UiAttendanceEvent>>();      // 일수별 묶음(일수 오름차순). 탭 하나가 묶음 하나다
        private readonly List<UiTabBar> _subs = new List<UiTabBar>();                                         // 묶음마다 서브탭(이벤트가 둘 이상인 묶음만 보인다)
        private readonly float _top, _gridTop;                                                                // 같은 일수가 여럿인 묶음이 있으면 서브탭 줄만큼 아래로 민다
        private readonly UiScrollList _grid;
        private readonly UiLabel _title, _desc, _status;
        private int _seen = -1;
        private long _nowMs;
        private bool _pending;
        private readonly List<UiAttendanceReward> _rowRewards = new List<UiAttendanceReward>();

        public AttendanceWindow(UiAttendance model, IAttendanceBackend backend) : base(WindowId, "출석 이벤트", UiWindowSize.WideW, WinH)
        {
            _m = model; _backend = backend;
            List<UiAttendanceEvent> sorted = new List<UiAttendanceEvent>(_m.Events);
            sorted.Sort(delegate (UiAttendanceEvent a, UiAttendanceEvent b) { int d = a.Days.CompareTo(b.Days); return d != 0 ? d : a.Id.CompareTo(b.Id); });
            foreach (UiAttendanceEvent e in sorted)
            {
                if (_groups.Count == 0 || _groups[_groups.Count - 1][0].Days != e.Days) _groups.Add(new List<UiAttendanceEvent>());
                _groups[_groups.Count - 1].Add(e);
            }
            bool anySub = false;
            foreach (List<UiAttendanceEvent> g in _groups) if (g.Count > 1) anySub = true;
            _top = 76 + (anySub ? SubH : 0); _gridTop = _top + 50;
            string[] names = new string[Math.Max(1, _groups.Count)];
            for (int i = 0; i < names.Length; ++i) names[i] = i < _groups.Count ? _groups[i][0].Days + "일" : "출석";
            _tabs = Add(new UiTabBar(names, new UiRect(UiWindowSize.Pad, 40, InnerW, 30), delegate (int i) { if (i >= 0 && i < _subs.Count) _subs[i].Selected = 0; ShowSubs(); _grid.ScrollTo(0, true); Refresh(); }));
            _tabs.Visible = _groups.Count > 0; _tabs.NotifyOnReselect = true;         // 위 탭을 (다시) 누르면 서브탭은 늘 첫 번째로 돌아간다
            for (int gi = 0; gi < _groups.Count; ++gi)
            {
                List<UiAttendanceEvent> g = _groups[gi];
                string[] sn = new string[g.Count];
                for (int k = 0; k < sn.Length; ++k) sn[k] = g[k].Name;
                UiTabBar sb = Add(new UiTabBar(sn, new UiRect(UiWindowSize.Pad + 6, 74, InnerW - 12, 24), delegate (int i) { _grid.ScrollTo(0, true); Refresh(); }));
                sb.Visible = false;
                _subs.Add(sb);
            }
            _title = Add(new UiLabel("", new UiRect(UiWindowSize.Pad + 12, _top, InnerW - 18, 24), new UiTextStyle(15, UiTheme.TextTitle, UiAlign.Left, true)));
            _desc = Add(new UiLabel("", new UiRect(UiWindowSize.Pad + 2, _top + 28, InnerW - 4, 18), new UiTextStyle(12, UiTheme.TextDim)));
            _grid = Add(new UiScrollList(new UiRect(UiWindowSize.Pad, _gridTop, InnerW, BarY - 26 - _gridTop), RowH, delegate { UiAttendanceEvent e = Current; return e == null ? 0 : (int)((e.Days + PerRow - 1) / PerRow); }) { Plain = true });
            _grid.DrawRow = DrawRow;
            _status = Add(new UiLabel("", new UiRect(UiWindowSize.Pad, BarY - 22, InnerW, 18), new UiTextStyle(12, UiTheme.Text, UiAlign.Right)));
            ShowSubs();
            Refresh();
        }

        /// <summary>위쪽 탭(일수별). 같은 일수의 이벤트가 여럿이면 <see cref="SubTabs"/> 가 이벤트를 나눈다.</summary>
        public UiTabBar Tabs { get { return _tabs; } }
        /// <summary>지금 고른 일수 탭의 서브탭(이벤트가 하나뿐이거나 이벤트가 없으면 null).</summary>
        public UiTabBar SubTabs { get { int g = _tabs == null ? -1 : _tabs.Selected; return g >= 0 && g < _subs.Count && _groups[g].Count > 1 ? _subs[g] : null; } }
        public int GroupCount { get { return _groups.Count; } }
        public UiAttendanceEvent Selected { get { return Current; } }

        private void ShowSubs()
        {
            for (int i = 0; i < _subs.Count; ++i) _subs[i].Visible = i == _tabs.Selected && _groups[i].Count > 1;
        }
        public UiScrollList Grid { get { return _grid; } }

        private UiAttendanceEvent Current
        {
            get
            {
                if (_tabs == null || _tabs.Selected < 0 || _tabs.Selected >= _groups.Count) return null;
                List<UiAttendanceEvent> g = _groups[_tabs.Selected];
                int k = _subs[_tabs.Selected].Selected;
                return g[k >= 0 && k < g.Count ? k : 0];
            }
        }

        public override void OnOpen()
        {
            _backend.Refresh();
            if (!_pending && _m.Claimable > 0) { _pending = true; _backend.CheckIn(0, Report); }          // 서버가 자동으로 못 해 준 이벤트(우편함이 가득했던 날 등)가 남았으면 여는 김에 한 번 더 요청한다
            Refresh();
        }

        public override void OnUpdate(UiContext ctx)
        {
            _nowMs = ctx.NowMs;
            bool changed = _backend.Pump();
            if (changed || _seen != _m.Version) Refresh();
        }

        private void Refresh()
        {
            _seen = _m.Version;
            UiAttendanceEvent e = Current;
            _title.Text = e != null ? (string.IsNullOrEmpty(e.Title) ? e.Name : e.Title) : "";
            _desc.Text = e != null ? e.Desc : "진행 중인 출석 이벤트가 없습니다.";
            _status.Text = e == null ? "" : Math.Min(e.DaysDone, e.Days) + " / " + e.Days + "일 출석 · " + (e.Days == 0 ? 0 : Math.Min(100.0, 100.0 * e.DaysDone / e.Days)).ToString("0.#", CultureInfo.InvariantCulture) + "%" + (e.Finished ? " · 완료" : _pending ? " · 처리 중..." : e.DoneToday(_m.Today) ? " · 오늘 출석 완료" : "");
        }

        private void Report(UiResult r)
        {
            _pending = false;
            UiManager mg = Manager;
            if (mg != null && r != null && r.Message.Length > 0) mg.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
            Refresh();
        }

        private static string RewardText(UiAttendanceReward r, bool shortForm)
        {
            string name = r.IsCurrency ? UiWallet.Name(r.Id) : "";
            return r.IsCurrency ? name + " " + r.Count.ToString("N0", CultureInfo.InvariantCulture) : "x" + r.Count.ToString("N0", CultureInfo.InvariantCulture);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            base.DrawSelf(c, ctx);
            UiRect w = AbsBounds;
            // 이벤트 머리글 띠(제목 글자 뒤): 금빛이 왼쪽에서 번져 나가는 띠
            UiRect band = new UiRect(w.X + UiWindowSize.Pad, w.Y + _top, InnerW, 24);
            c.Gradient(band, unchecked((int)0xFF3E392F), UiTheme.Surface, 5);
            c.Gradient(new UiRect(band.X, band.Y, band.W, band.H * 0.5f), unchecked((int)0x28FFFFFF), 0, 5);
            c.Fill(new UiRect(band.X, band.Y + 3, 3, band.H - 6), UiTheme.Gold, 1.5f);
            // 진행 막대(받은 날 / 총 일수)
            UiAttendanceEvent e = Current;
            UiRect bar = new UiRect(w.X + UiWindowSize.Pad, w.Y + BarY, InnerW, 12);
            c.Fill(bar.Offset(0, 1), unchecked((int)0x60000000), 5);
            c.Gradient(bar, unchecked((int)0xFF10141C), unchecked((int)0xFF1C2230), 5);
            if (e != null && e.Days > 0 && e.DaysDone > 0)
            {
                float f = Math.Min(1f, e.DaysDone / (float)e.Days);
                UiRect fill = new UiRect(bar.X + 1, bar.Y + 1, (bar.W - 2) * f, bar.H - 2);
                c.Gradient(fill, unchecked((int)0xFFFFE27A), unchecked((int)0xFFB08A50), Math.Min(4f, fill.W / 2));
                c.Gradient(new UiRect(fill.X, fill.Y, fill.W, fill.H * 0.45f), unchecked((int)0x40FFFFFF), 0, Math.Min(4f, fill.W / 2));
            }
            c.Stroke(bar, unchecked((int)0xA0C8A45A), 1f, 5);
        }

        private void DrawRow(IUiCanvas c, int row, UiRect r, bool sel, bool hover)
        {
            UiAttendanceEvent e = Current;
            if (e == null) return;
            float cw = (r.W - 6 * 4) / PerRow;
            float pulse = 0.5f + 0.5f * (float)Math.Sin(_nowMs / 320.0);
            for (int k = 0; k < PerRow; ++k)
            {
                uint day = (uint)(row * PerRow + k + 1);
                if (day > e.Days) break;
                UiRect cell = new UiRect(r.X + k * (cw + 4), r.Y + 2, cw, RowH - 6);
                bool done = day <= e.DaysDone;
                bool ready = day == e.DaysDone + 1 && e.CanCheckIn(_m.Today);
                bool today = done && day == e.DaysDone && e.DoneToday(_m.Today);
                List<UiAttendanceReward> rw = _rowRewards;
                rw.Clear();
                foreach (UiAttendanceReward reward in e.Rewards)
                    if (reward.Day == day) rw.Add(reward);
                bool bonus = day == e.Days || rw.Count > 1;

                // 칸 바탕: 위가 밝은 판. 받은 칸은 초록빛, 받을 칸은 금빛, 보너스 칸은 자줏빛 테두리
                int top = done ? unchecked((int)0xFF304C40) : ready ? unchecked((int)0xFF655236) : unchecked((int)0xFF2D3946);
                int bot = done ? unchecked((int)0xFF182E29) : ready ? unchecked((int)0xFF332C23) : unchecked((int)0xFF141F2A);
                c.Fill(cell.Offset(0, 2), unchecked((int)0x40000000), 7);
                c.Gradient(cell, top, bot, 7);
                c.Gradient(new UiRect(cell.X + 1, cell.Y + 1, cell.W - 2, cell.H * 0.35f), unchecked((int)0x2CFFFFFF), 0, 6);
                if (ready)
                {
                    c.Stroke(new UiRect(cell.X - 2, cell.Y - 2, cell.W + 4, cell.H + 4), UiTheme.WithAlpha(UiTheme.Gold, (int)(60 + 110 * pulse)), 2f, 9);
                    c.Stroke(cell, UiTheme.Gold, 2f, 7);
                }
                else if (done) c.Stroke(cell, unchecked((int)0xFF7FE090), 1.6f, 7);
                else if (bonus) c.Stroke(cell, unchecked((int)0xFFD0AD72), 1.5f, 7);
                else c.Stroke(cell, unchecked((int)0xFF52606C), 1f, 7);

                // 날짜 이름표
                UiRect chip = new UiRect(cell.X + cell.W / 2 - 17, cell.Y + 5, 34, 15);
                c.Fill(chip, unchecked((int)0x90080C14), 7.5f);
                c.Text(day + "일", chip, new UiTextStyle(11, ready || today ? UiTheme.TextTitle : done ? UiTheme.TextDim : UiTheme.Text, UiAlign.Center, true));
                if (bonus)                                                                                          // 보너스 칸: 오른쪽 위 자줏빛 리본
                {
                    UiRect rb = new UiRect(cell.Right - 24, cell.Y + 6, 22, 12);
                    c.Gradient(rb, unchecked((int)0xFFB99A65), unchecked((int)0xFF6B5232), 3);
                    c.Stroke(rb, unchecked((int)0xFF493923), 1f, 3);
                    c.Text("보너스", rb, new UiTextStyle(8, unchecked((int)0xFFFFFFFF), UiAlign.Center, true));
                }

                if (rw.Count > 0)
                {
                    UiAttendanceReward a = rw[0];
                    UiRect med = new UiRect(cell.X + (cell.W - 42) / 2, cell.Y + 23, 42, 42);                       // 보상 메달: 둥근 받침 위에 아이콘
                    c.Gradient(med, unchecked((int)0x50FFFFFF), unchecked((int)0x0CFFFFFF), 21);
                    c.Stroke(med, bonus ? unchecked((int)0xFFD0AD72) : unchecked((int)0x50FFFFFF), 1f, 21);
                    c.Icon(a.IsCurrency ? UiIconKind.Currency : UiIconKind.Item, a.Id, med.Inset(4, 4, 4, 4), 0);
                    if (done) c.Fill(med, unchecked((int)0x70101820), 21);
                    c.Text(RewardText(a, true), new UiRect(cell.X, cell.Y + 67, cell.W, 14), new UiTextStyle(10, done ? UiTheme.TextDim : UiTheme.Text, UiAlign.Center));
                    if (rw.Count > 1) c.Text("외 " + (rw.Count - 1) + "개", new UiRect(cell.X, cell.Y + 79, cell.W, 12), new UiTextStyle(9, UiTheme.TextDim, UiAlign.Center));
                }
                if (done)                                                                                           // 받은 칸: 메달 위에 큰 초록 체크 + '받음' 딱지
                {
                    UiRect ck = new UiRect(cell.X + cell.W / 2 - 16, cell.Y + 22, 32, 32);
                    c.Fill(new UiRect(ck.X - 4, ck.Y - 4, ck.W + 8, ck.H + 8), unchecked((int)0x30A0FFB0), 20);       // 은은한 초록 후광
                    c.Fill(ck.Offset(0, 2f), unchecked((int)0x90000000), 16);
                    c.Gradient(ck, unchecked((int)0xFF9BF2A8), unchecked((int)0xFF23913F), 16);
                    c.Gradient(new UiRect(ck.X + 3, ck.Y + 2, ck.W - 6, ck.H * 0.4f), unchecked((int)0x60FFFFFF), 0, 12);
                    c.Stroke(ck, unchecked((int)0xFFFFFFFF), 2f, 16);
                    c.Line(ck.X + 8, ck.Y + 16.5f, ck.X + 14, ck.Y + 22.5f, unchecked((int)0xFFFFFFFF), 3.6f);
                    c.Line(ck.X + 14, ck.Y + 22.5f, ck.X + 24.5f, ck.Y + 9.5f, unchecked((int)0xFFFFFFFF), 3.6f);
                    UiRect pill = new UiRect(cell.X + cell.W / 2 - 18, cell.Y + 53, 36, 13);
                    c.Fill(pill.Offset(0, 1), unchecked((int)0x80000000), 6.5f);
                    c.Gradient(pill, unchecked((int)0xFF47C262), unchecked((int)0xFF1C7A38), 6.5f);
                    c.Stroke(pill, unchecked((int)0xFFD8FFE0), 1f, 6.5f);
                    c.Text("받음", pill, new UiTextStyle(9, unchecked((int)0xFFFFFFFF), UiAlign.Center, true));
                }
                if (ready)
                {
                    UiRect tag = new UiRect(cell.X + 5, cell.Y + 52, cell.W - 10, 13);
                    c.Fill(tag, unchecked((int)0xEE493923), 3);
                    c.Text(_pending ? "처리 중" : "오늘", tag, new UiTextStyle(9, UiTheme.Gold, UiAlign.Center, true));
                }
                if (today)                                                                                          // 오늘 받은 칸 표시
                {
                    UiRect tag = new UiRect(cell.X + 6, cell.Y + 2, cell.W - 12, 3);
                    c.Gradient(tag, unchecked((int)0xFFFFE27A), unchecked((int)0xFFC4811C), 1.5f);
                }
            }
        }
    }
}
