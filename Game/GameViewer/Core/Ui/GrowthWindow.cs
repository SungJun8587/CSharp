//***************************************************************************
// GrowthWindow.cs : 성장 이벤트 창. 위 탭은 이벤트(표에서 0~6개), 아래는 보상 목록이다. 보상마다 목표(접속 N일 / 레벨 N)와 진행도, 받기 상태를 보여 주고
// 받을 수 있는 줄을 누르거나 [모두 받기]를 누르면 직접 받는다(가방이 가득하면 아이템은 서버가 우편으로 보낸다). 기간 이벤트는 남은 일수를, 끝난 이벤트는 '종료'를 보인다.
// 목표 판정(접속일/레벨)과 기간 계산은 서버의 GrowthRules 와 같은 규칙이며 서버가 모두 확인한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    /// <summary>성장 보상 한 줄. Cond 1 = 누적 접속일, 2 = 레벨.</summary>
    public sealed class UiGrowthReward
    {
        public uint No, Cond, Target, Id, Count; public bool IsCurrency;
    }

    /// <summary>성장 이벤트. StartDay/DaysDone/LastDay/Mask 는 서버가 알려 주는 기록이다.</summary>
    public sealed class UiGrowthEvent
    {
        public const uint CondDay = 1, CondLevel = 2;

        public uint Id, Days, StartDay, DaysDone, LastDay, Mask; public string Name = "", Title = "", Desc = "";
        public readonly List<UiGrowthReward> Rewards = new List<UiGrowthReward>();

        public bool Timed { get { return Days > 0; } }
        /// <summary>기간이 끝났는가(시작한 날이 1일째, today 는 서버의 오늘 일 번호). 기록이 없으면(StartDay 0) 끝나지 않았다.</summary>
        public bool Closed(uint today) { return Days > 0 && StartDay > 0 && today >= StartDay && today - StartDay >= Days; }
        /// <summary>남은 일수(오늘 포함). 기간이 없으면 -1, 끝났으면 0.</summary>
        public int DaysLeft(uint today) { if (Days == 0) return -1; if (StartDay == 0) return (int)Days; if (Closed(today)) return 0; return (int)(Days - (today >= StartDay ? today - StartDay : 0)); }
        public bool Reached(UiGrowthReward r, uint level) { return r.Cond == CondDay ? DaysDone >= r.Target : r.Cond == CondLevel && level >= r.Target; }
        public bool Claimed(UiGrowthReward r) { return (Mask & (1u << (int)(r.No - 1))) != 0; }
        public bool CanClaim(UiGrowthReward r, uint level, uint today) { return !Closed(today) && !Claimed(r) && Reached(r, level); }
        public int ClaimableCount(uint level, uint today) { int n = 0; foreach (UiGrowthReward r in Rewards) if (CanClaim(r, level, today)) ++n; return n; }
        public int ClaimedCount { get { int n = 0; foreach (UiGrowthReward r in Rewards) if (Claimed(r)) ++n; return n; } }
        public UiGrowthReward Find(uint no) { foreach (UiGrowthReward r in Rewards) if (r.No == no) return r; return null; }
    }

    public sealed class UiGrowth
    {
        public readonly List<UiGrowthEvent> Events = new List<UiGrowthEvent>();
        public uint Today, Level = 1;
        public int Version;                                 // 값이 바뀔 때 오른다(창이 줄을 다시 그린다)
        public UiGrowthEvent Find(uint id) { foreach (UiGrowthEvent e in Events) if (e.Id == id) return e; return null; }
        /// <summary>지금 받을 수 있는 보상 수(도크의 표시).</summary>
        public int Claimable { get { int n = 0; foreach (UiGrowthEvent e in Events) n += e.ClaimableCount(Level, Today); return n; } }
    }

    public interface IGrowthBackend
    {
        void Refresh();                                                      // 창을 열 때: 서버에 현황을 다시 묻는다
        void Claim(uint eventId, uint no, Action<UiResult> done);            // no 0 = 지금 받을 수 있는 전부
        bool Pump();                                                         // 프레임마다: 서버 응답과 상태를 반영한다. 화면을 다시 계산해야 하면 true
    }

    /// <summary>서버 없이 창을 볼 때 쓰는 백엔드(메모리 안에서만 받는다. 보상은 지급하지 않는다).</summary>
    public sealed class LocalGrowthBackend : IGrowthBackend
    {
        private readonly UiGrowth _m;
        public LocalGrowthBackend(UiGrowth m) { _m = m; }
        public void Refresh() { }
        public bool Pump() { return false; }
        public void Claim(uint eventId, uint no, Action<UiResult> done)
        {
            UiGrowthEvent e = _m.Find(eventId);
            int n = 0;
            if (e != null)
                foreach (UiGrowthReward r in e.Rewards)
                    if ((no == 0 || r.No == no) && e.CanClaim(r, _m.Level, _m.Today)) { e.Mask |= 1u << (int)(r.No - 1); ++n; }
            ++_m.Version;
            done(n > 0 ? UiResult.Success("보상을 받았습니다") : UiResult.Fail("지금 받을 수 있는 보상이 없습니다"));
        }
    }

    /// <summary>성장 이벤트 창.</summary>
    public sealed class GrowthWindow : UiWindow
    {
        public const string WindowId = "growth";
        private const float WinH = 540, RowH = 56, InnerW = UiWindowSize.WideW - 2 * UiWindowSize.Pad;
        private const float BarY = WinH - UiWindowSize.Pad - 34;

        private readonly UiGrowth _m;
        private readonly ItemCatalog _catalog;
        private readonly IGrowthBackend _backend;
        private readonly UiTabBar _tabs;
        private readonly UiScrollList _list;
        private readonly UiLabel _title, _desc, _status;
        private readonly UiButton _claimAll;
        private int _seen = -1;
        private long _nowMs;
        private bool _pending;

        public GrowthWindow(UiGrowth model, ItemCatalog catalog, IGrowthBackend backend) : base(WindowId, "성장 이벤트", UiWindowSize.WideW, WinH)
        {
            _m = model; _catalog = catalog; _backend = backend;
            string[] names = new string[Math.Max(1, _m.Events.Count)];
            for (int i = 0; i < names.Length; ++i) names[i] = i < _m.Events.Count ? _m.Events[i].Name : "성장";
            _tabs = Add(new UiTabBar(names, new UiRect(UiWindowSize.Pad, 40, InnerW, 30), delegate (int i) { _list.ScrollTo(0, true); Refresh(); }));
            _tabs.Visible = _m.Events.Count > 0;
            _title = Add(new UiLabel("", new UiRect(UiWindowSize.Pad + 76, 76, InnerW - 76 - 130, 24), new UiTextStyle(15, UiTheme.TextTitle, UiAlign.Left, true)));
            _desc = Add(new UiLabel("", new UiRect(UiWindowSize.Pad + 70, 104, InnerW - 72, 36), new UiTextStyle(12, UiTheme.TextDim)));
            _list = Add(new UiScrollList(new UiRect(UiWindowSize.Pad, 146, InnerW, BarY - 154), RowH, delegate { UiGrowthEvent e = Current; return e == null ? 0 : e.Rewards.Count; }));
            _list.DrawRow = DrawRow;
            _list.SelectChanged = delegate (int row) { ClaimRow(row); _list.Selected = -1; };          // 줄을 누르면 받기(선택 표시는 남기지 않아 같은 줄을 다시 누를 수 있다)
            _status = Add(new UiLabel("", new UiRect(UiWindowSize.Pad + 2, BarY + 8, InnerW - 150, 18), new UiTextStyle(12, UiTheme.Text)));
            _claimAll = Add(new UiButton("모두 받기", new UiRect(UiWindowSize.Pad + InnerW - 128, BarY + 2, 128, 30), delegate { UiGrowthEvent e = Current; if (e != null && e.ClaimableCount(_m.Level, _m.Today) > 0) RequestClaim(e.Id, 0); }) { Style = UiButtonStyle.Primary });
            Refresh();
        }

        public UiTabBar Tabs { get { return _tabs; } }
        public UiScrollList List { get { return _list; } }
        public UiButton ClaimAllButton { get { return _claimAll; } }
        public UiGrowthEvent Selected { get { return Current; } }

        private UiGrowthEvent Current { get { return _tabs == null || _tabs.Selected < 0 || _tabs.Selected >= _m.Events.Count ? null : _m.Events[_tabs.Selected]; } }

        public override void OnOpen() { _backend.Refresh(); Refresh(); }

        public override void OnUpdate(UiContext ctx)
        {
            _nowMs = ctx.NowMs;
            bool changed = _backend.Pump();
            if (changed || _seen != _m.Version) Refresh();
        }

        private void ClaimRow(int row)
        {
            UiGrowthEvent e = Current;
            if (e == null || row < 0 || row >= e.Rewards.Count) return;
            UiGrowthReward r = e.Rewards[row];
            if (e.CanClaim(r, _m.Level, _m.Today)) RequestClaim(e.Id, r.No);
        }

        private void RequestClaim(uint eventId, uint no)
        {
            if (_pending) return;
            _pending = true;
            Refresh();
            _backend.Claim(eventId, no, Report);
        }

        private void Report(UiResult r)
        {
            _pending = false;
            UiManager mg = Manager;
            if (mg != null && r != null && r.Message.Length > 0) mg.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
            Refresh();
        }

        private void Refresh()
        {
            _seen = _m.Version;
            UiGrowthEvent e = Current;
            _title.Text = e != null ? (string.IsNullOrEmpty(e.Title) ? e.Name : e.Title) : "";
            _desc.Text = e != null ? e.Desc : "";
            if (e == null) _status.Text = "";
            else
            {
                string s = "접속 " + e.DaysDone + "일 · 레벨 " + _m.Level + " · 받은 보상 " + e.ClaimedCount + " / " + e.Rewards.Count + " (" + (e.Rewards.Count == 0 ? 0 : 100 * e.ClaimedCount / e.Rewards.Count) + "%)";
                _status.Text = s;
            }
            _claimAll.Text = _pending ? "처리 중..." : "모두 받기";
            _claimAll.Enabled = !_pending && e != null && e.ClaimableCount(_m.Level, _m.Today) > 0;
        }

        private string RewardName(UiGrowthReward r)
        {
            if (r.IsCurrency) return UiWallet.Name(r.Id) + " " + r.Count.ToString("N0", CultureInfo.InvariantCulture);
            ItemInfo i = _catalog != null ? _catalog.Get(r.Id) : null;
            return (i != null ? i.Name : "아이템 " + r.Id) + " x" + r.Count.ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string GoalText(UiGrowthReward r) { return r.Cond == UiGrowthEvent.CondDay ? "접속 " + r.Target + "일째" : "레벨 " + r.Target + " 달성"; }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            base.DrawSelf(c, ctx);
            UiRect w = AbsBounds;
            UiGrowthEvent e = Current;
            if (e == null)
            {
                // 빈 화면: 큰 아이콘과 안내 문구
                UiRect area = new UiRect(w.X + UiWindowSize.Pad, w.Y + 76, InnerW, BarY - 84);
                c.Gradient(new UiRect(area.X, area.CenterY - 120, area.W, 240), unchecked((int)0x00000000), unchecked((int)0x18B88A32), 0);
                c.Icon(UiIconKind.Growth, 0, new UiRect(area.CenterX - 56, area.CenterY - 110, 112, 112), 0);
                c.Text("진행 중인 성장 이벤트가 없습니다", new UiRect(area.X, area.CenterY + 14, area.W, 24), new UiTextStyle(16, UiTheme.TextTitle, UiAlign.Center, true));
                c.Text("새 이벤트가 열리면 접속일과 레벨에 따른 보상이 여기에 나타납니다.", new UiRect(area.X, area.CenterY + 42, area.W, 20), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Center));
                return;
            }
            UiRect band = new UiRect(w.X + UiWindowSize.Pad + 66, w.Y + 76, InnerW - 66, 24);
            c.Gradient(band, unchecked((int)0xFF42392D), UiTheme.Surface, 5);
            c.Gradient(new UiRect(band.X, band.Y, band.W, band.H * 0.5f), unchecked((int)0x28FFFFFF), 0, 5);
            c.Fill(new UiRect(band.X, band.Y + 3, 3, band.H - 6), UiTheme.Gold, 1.5f);
            c.Icon(UiIconKind.Growth, 0, new UiRect(w.X + UiWindowSize.Pad + 2, w.Y + 74, 62, 62), 0);          // 이벤트 머리 아이콘
            // 기간 딱지(오른쪽): 남은 일수 / 종료 / 상시
            string t; int bg, border, fg;
            if (!e.Timed) { t = "상시"; bg = unchecked((int)0xFF20301F); border = unchecked((int)0xFF5E8F5E); fg = UiTheme.Good; }
            else if (e.Closed(_m.Today)) { t = "종료"; bg = unchecked((int)0xFF2A2A2A); border = unchecked((int)0xFF707070); fg = UiTheme.TextDim; }
            else { int left = e.DaysLeft(_m.Today); t = "남은 기간 " + left + "일"; bg = unchecked((int)0xFF5A4A24); border = UiTheme.Gold; fg = UiTheme.Gold; }
            UiRect chip = new UiRect(band.Right - 118, band.Y + 3, 112, 18);
            c.Fill(chip, bg, 9); c.Stroke(chip, border, 1f, 9);
            c.Text(t, chip, new UiTextStyle(11, fg, UiAlign.Center, true));
            // 아래 진행 막대(받은 보상 / 전체)
            UiRect bar = new UiRect(w.X + UiWindowSize.Pad, w.Y + BarY - 6, InnerW, 8);
            c.Fill(bar.Offset(0, 1), unchecked((int)0x60000000), 4);
            c.Gradient(bar, unchecked((int)0xFF10141C), unchecked((int)0xFF1C2230), 4);
            int done = e.ClaimedCount;
            if (e.Rewards.Count > 0 && done > 0)
            {
                float f = Math.Min(1f, done / (float)e.Rewards.Count);
                UiRect fill = new UiRect(bar.X + 1, bar.Y + 1, (bar.W - 2) * f, bar.H - 2);
                c.Gradient(fill, unchecked((int)0xFFFFE27A), unchecked((int)0xFFC4811C), 3);
            }
            c.Stroke(bar, unchecked((int)0xA0C8A45A), 1f, 4);
        }

        private void DrawRow(IUiCanvas c, int row, UiRect r, bool sel, bool hover)
        {
            UiGrowthEvent e = Current;
            if (e == null || row >= e.Rewards.Count) return;
            UiGrowthReward rw = e.Rewards[row];
            bool closed = e.Closed(_m.Today);
            bool claimed = e.Claimed(rw), reached = e.Reached(rw, _m.Level);
            bool ready = !claimed && reached && !closed;
            bool missed = !claimed && closed;                                  // 기간이 끝나 받지 못하게 된 보상
            float pulse = 0.5f + 0.5f * (float)Math.Sin(_nowMs / 320.0);
            UiRect card = new UiRect(r.X + 2, r.Y + 3, r.W - 4, r.H - 6);
            int top = claimed ? unchecked((int)0xFF29483B) : ready ? unchecked((int)0xFF51432F) : UiTheme.SurfaceRaised;
            int bot = claimed ? unchecked((int)0xFF192D26) : ready ? unchecked((int)0xFF30291F) : unchecked((int)0xFF17222D);
            c.Fill(card.Offset(0, 2), unchecked((int)0x40000000), 7);
            c.Gradient(card, top, bot, 7);
            c.Gradient(new UiRect(card.X + 1, card.Y + 1, card.W - 2, card.H * 0.35f), unchecked((int)0x2CFFFFFF), 0, 6);
            if (ready)
            {
                c.Stroke(new UiRect(card.X - 2, card.Y - 2, card.W + 4, card.H + 4), UiTheme.WithAlpha(UiTheme.Gold, (int)(60 + 110 * pulse)), 2f, 9);
                c.Stroke(card, UiTheme.Gold, 2f, 7);
            }
            else if (claimed) c.Stroke(card, unchecked((int)0xFF7FE090), 1.4f, 7);
            else c.Stroke(card, hover ? UiTheme.Gold : unchecked((int)0xFF53616D), 1f, 7);

            // 보상 메달
            UiRect med = new UiRect(card.X + 8, card.Y + 6, 38, 38);
            c.Gradient(med, unchecked((int)0x50FFFFFF), unchecked((int)0x0CFFFFFF), 19);
            c.Stroke(med, unchecked((int)0x50FFFFFF), 1f, 19);
            c.Icon(rw.IsCurrency ? UiIconKind.Currency : UiIconKind.Item, rw.Id, med.Inset(4, 4, 4, 4), 0);
            if (claimed || missed) c.Fill(med, unchecked((int)0x70101820), 19);

            // 목표와 보상 이름
            c.Text(GoalText(rw), new UiRect(card.X + 56, card.Y + 6, 220, 18), new UiTextStyle(13, claimed ? UiTheme.TextDim : UiTheme.TextTitle, UiAlign.Left, true));
            c.Text(RewardName(rw), new UiRect(card.X + 56, card.Y + 27, 280, 16), new UiTextStyle(12, claimed ? UiTheme.TextDim : UiTheme.Text, UiAlign.Left));

            // 진행도(받지 않은 줄만): 접속일은 n/목표, 레벨은 현재/목표
            if (!claimed)
            {
                uint cur = rw.Cond == UiGrowthEvent.CondDay ? e.DaysDone : _m.Level;
                c.Text(Math.Min(cur, rw.Target) + " / " + rw.Target, new UiRect(card.Right - 250, card.Y + 6, 90, 16), new UiTextStyle(11, reached ? UiTheme.Good : UiTheme.TextDim, UiAlign.Right));
            }

            // 오른쪽 상태 딱지
            UiRect pill = new UiRect(card.Right - 104, card.Y + 12, 94, 28);
            string label; int pt, pb, pbd, pf;
            if (claimed) { label = "받음"; pt = unchecked((int)0xFF47C262); pb = unchecked((int)0xFF1C7A38); pbd = unchecked((int)0xFFD8FFE0); pf = unchecked((int)0xFFFFFFFF); }
            else if (ready) { label = _pending ? "처리 중" : "받기"; pt = unchecked((int)0xFFFFE27A); pb = unchecked((int)0xFFC4811C); pbd = unchecked((int)0xFFFFF1B0); pf = unchecked((int)0xFF3A2506); }
            else if (missed) { label = "기간 종료"; pt = unchecked((int)0xFF50555F); pb = unchecked((int)0xFF30343C); pbd = unchecked((int)0xFF707070); pf = UiTheme.TextDim; }
            else { label = "미달성"; pt = unchecked((int)0xFF3C4458); pb = unchecked((int)0xFF262C3A); pbd = unchecked((int)0x60FFFFFF); pf = UiTheme.TextDim; }
            c.Fill(pill.Offset(0, 1), unchecked((int)0x80000000), 7);
            c.Gradient(pill, pt, pb, 7);
            c.Stroke(pill, pbd, 1f, 7);
            c.Text(label, pill, new UiTextStyle(12, pf, UiAlign.Center, true));
        }
    }
}
