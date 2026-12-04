//***************************************************************************
// QuestWindow.cs : 퀘스트 창. 왼쪽에 목록(완료할 수 있음, 진행 중, 지금 받을 수 있음 순), 오른쪽에 선택한 퀘스트의 목표(진행), 보상, 이야기를 보인다.
// 받기와 완료는 NPC 에게 가서 하므로(서버가 거리를 검사한다) 이 창에는 없다. 이 창에서는 포기(서브/일일)와 첫 걸음 건너뛰기만 한다.
// 모든 변경은 IQuestBackend 로 요청하고, 결과는 서버가 알려 주는 현황으로 목록이 바뀐다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class QuestWindow : UiWindow
    {
        public const string WindowId = "quest";
        private enum Line { Blank, Title, Meta, Text, Heading, Objective, Reward, Tip }
        private sealed class DetailLine { public Line Kind; public string Text = ""; public uint Value, Count; public int Obj = -1; public bool Done; public int Argb = UiTheme.Text; public UiIconKind Icon; public uint Id; public int Grade; public string Badge = ""; }

        private readonly UiQuestLog _log;
        private readonly IQuestBackend _backend;
        private readonly UiScrollList _list, _detail;
        private readonly UiLabel _empty;
        private readonly UiButton _abandon, _skip, _go;
        private readonly IQuestGuide _guide;
        private QuestSpot _spot;                    // 고른 퀘스트의 안내 지점(없으면 null = 가기 단추를 감춘다)
        private readonly List<DetailLine> _lines = new List<DetailLine>();
        private uint _selId;

        public QuestWindow(UiQuestLog log, IQuestBackend backend, IQuestGuide guide = null) : base(WindowId, "퀘스트", UiWindowSize.WideW, UiWindowSize.WideH)
        {
            _log = log; _backend = backend; _guide = guide ?? new NoQuestGuide();
            _list = Add(new UiScrollList(new UiRect(UiWindowSize.Pad, 42, 236, UiWindowSize.ListH), 52, delegate { return _log.Quests.Count; }));
            _list.DrawRow = DrawRow;
            _list.SelectChanged = OnSelect;
            UiPanel det = Add(new UiPanel(new UiRect(UiWindowSize.SideX, 42, UiWindowSize.SideW, UiWindowSize.ListH - 36)));
            _detail = det.Add(new UiScrollList(new UiRect(10, 8, UiWindowSize.SideW - 20, UiWindowSize.ListH - 36 - 16), 19, delegate { return _lines.Count; }) { Plain = true });
            _detail.DrawRow = DrawDetail;
            _detail.RowClick = OnDetailClick;
            _empty = Add(new UiLabel("", new UiRect(UiWindowSize.SideX, 220, UiWindowSize.SideW, 40), new UiTextStyle(13, UiTheme.TextDim, UiAlign.Center, false, true)));
            _go = Add(new UiButton("", new UiRect(UiWindowSize.SideX, 42 + UiWindowSize.ListH - 28, UiWindowSize.SideW, 28), GoToSpot) { Visible = false, Style = UiButtonStyle.Primary });
            _abandon = Add(new UiButton("포기", new UiRect(UiWindowSize.Pad, UiWindowSize.RowY, 80, 28), ConfirmAbandon) { Style = UiButtonStyle.Danger });
            _skip = Add(new UiButton("첫 걸음 건너뛰기", new UiRect(102, UiWindowSize.RowY, 150, 28), ConfirmSkip));
            Add(new UiLabel("", new UiRect(UiWindowSize.SideX, UiWindowSize.RowY, UiWindowSize.SideW, 28), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Right))
            { TextFn = delegate { return "진행 중 " + _log.ActiveCount + " · 완료 가능 " + _log.ReadyCount + " · 받을 수 있음 " + _log.OpenCount; } });
            _log.Changed += OnLogChanged;
            OnLogChanged();               // 첫 항목을 고르고 상세를 만든다
        }

        public UiScrollList List { get { return _list; } }
        public UiButton AbandonButton { get { return _abandon; } }
        public UiButton SkipButton { get { return _skip; } }
        public UiButton GoButton { get { return _go; } }
        public uint SelectedId { get { return _selId; } }
        public int DetailLineCount { get { return _lines.Count; } }

        public override void OnOpen() { _backend.Refresh(); OnLogChanged(); }
        public override void OnClose() { _log.Changed -= OnLogChanged; }

        /// <summary>그 퀘스트를 목록에서 고른다(추적창의 줄을 눌렀을 때). 목록에 없으면 그대로 둔다.</summary>
        public void Select(uint questId)
        {
            int i = _log.Quests.FindIndex(x => x.Id == questId);
            if (i >= 0) _list.SelectRow(i);
        }

        private UiQuest Selected { get { return _list.Selected >= 0 && _list.Selected < _log.Quests.Count ? _log.Quests[_list.Selected] : null; } }

        private void OnSelect(int i)
        {
            UiQuest q = Selected;
            _selId = q != null ? q.Id : 0;
            _detail.ScrollTo(0, true);
            Rebuild();
        }

        private void OnLogChanged()
        {
            // 목록이 바뀌어도(진행, 완료 등) 같은 퀘스트를 계속 선택한다. 없어졌으면 첫 항목을 고른다
            int idx = _selId == 0 ? -1 : _log.Quests.FindIndex(x => x.Id == _selId);
            if (idx < 0 && _log.Quests.Count > 0) idx = 0;
            _list.Selected = idx;
            _selId = idx >= 0 ? _log.Quests[idx].Id : 0;
            _list.ScrollTo(_list.Scroll);
            Rebuild();
        }

        internal static int CategoryColor(string c)
        {
            switch (c)
            {
                case "Main": return unchecked((int)0xFFF0C860);
                case "Side": return unchecked((int)0xFF7FC8A0);
                case "Daily": return unchecked((int)0xFF6EAAFF);
                default: return unchecked((int)0xFFD6A0FF);
            }
        }

        private void DrawRow(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            if (i >= _log.Quests.Count) return;
            UiQuest q = _log.Quests[i];
            int accent = q.State == UiQuestState.Ready ? UiTheme.Good : CategoryColor(q.Category);
            UiRect card = new UiRect(r.X + 2, r.Y + 2, r.W - 4, r.H - 4);
            c.Gradient(card, sel ? unchecked((int)0xFF493D2D) : UiTheme.SurfaceAlternate, unchecked((int)0xFF17222D), 4);
            c.Stroke(card, sel ? unchecked((int)0xFFE4C58D) : unchecked((int)0xFF43515D), 1, 4);
            c.Fill(new UiRect(r.X + 3, r.Y + 6, 3, r.H - 12), accent, 1);
            if (hover && !sel) c.Stroke(card, accent, 1, 4);
            c.Text("[" + q.CategoryName + "]", new UiRect(r.X + 8, r.Y + 6, 50, 18), new UiTextStyle(12, CategoryColor(q.Category), UiAlign.Left, true));
            c.Text(q.Name, new UiRect(r.X + 58, r.Y + 5, r.W - 58 - 24, 20), new UiTextStyle(15, q.State == UiQuestState.Open ? UiTheme.TextDim : UiTheme.Text, UiAlign.Left, q.State == UiQuestState.Ready));
            string sub; int col = UiTheme.TextDim;
            if (q.State == UiQuestState.Ready) { sub = q.TurnInNpcId != 0 ? "완료 가능 - " + q.TurnIn : "완료 가능"; col = UiTheme.Good; }
            else if (q.State == UiQuestState.Active) sub = "진행 " + Done(q) + "/" + q.Objectives.Count + " · " + (Math.Max(0f, Math.Min(1f, q.Progress)) * 100f).ToString("0.0", CultureInfo.InvariantCulture) + "%";
            else { sub = "받을 수 있음 - " + q.Giver + (q.MinLevel > 1 ? " (Lv " + q.MinLevel + ")" : ""); col = UiTheme.Gold; }
            c.Text(sub, new UiRect(r.X + 10, r.Y + 24, r.W - 24, 16), new UiTextStyle(12, col));
            if (q.State == UiQuestState.Ready) c.Fill(new UiRect(r.Right - 16, r.Y + 9, 8, 8), UiTheme.Good, 4);
            if (q.IsActive) DrawBar(c, new UiRect(r.X + 10, r.Y + r.H - 8, r.W - 24, 3), q.Progress, q.State == UiQuestState.Ready ? UiTheme.Good : CategoryColor(q.Category));
        }

        /// <summary>얇은 진행 막대(바탕 + 채운 부분). 0 이면 바탕만 보인다.</summary>
        internal static void DrawBar(IUiCanvas c, UiRect r, float frac, int argb)
        {
            if (r.W <= 0f || r.H <= 0f) return;
            c.Fill(r, unchecked((int)0xFF0E1721), r.H / 2);
            float width = r.W * Math.Min(1f, frac);
            if (width > 0f) c.Fill(new UiRect(r.X, r.Y, width, r.H), argb, Math.Min(width, r.H) / 2);
        }

        /// <summary>창 목록에 보일 진행 값(받을 수 있는 퀘스트는 아직 0).</summary>
        private static uint Shown(UiQuestObjective o, UiQuest q) { return q.State == UiQuestState.Open ? 0 : Math.Min(o.Value, o.Count); }

        private static int Done(UiQuest q) { int n = 0; foreach (UiQuestObjective o in q.Objectives) if (o.Done) ++n; return n; }

        private void DrawDetail(IUiCanvas c, int i, UiRect r, bool s, bool h)
        {
            if (i >= _lines.Count) return;
            DetailLine l = _lines[i];
            switch (l.Kind)
            {
                case Line.Title: c.Text(l.Text, r, new UiTextStyle(16, l.Argb, UiAlign.Left, true)); break;
                case Line.Meta: c.Text(l.Text, r, new UiTextStyle(11, UiTheme.TextDim)); break;
                case Line.Heading:
                    c.Fill(new UiRect(r.X, r.Y + 1, r.W, r.H - 2), unchecked((int)0xFF293541), 3);
                    c.Fill(new UiRect(r.X, r.Y + 3, 3, r.H - 6), UiTheme.Gold, 1);
                    c.Text(l.Text, new UiRect(r.X + 8, r.Y, r.W - 8, r.H), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, true)); break;
                case Line.Text: c.Text(l.Text, r, new UiTextStyle(13, l.Argb)); break;
                case Line.Tip: c.Text(l.Text, new UiRect(r.X + 20, r.Y, r.W - 20, r.H), new UiTextStyle(12, UiTheme.TextDim)); break;
                case Line.Reward:
                    if (l.Icon != UiIconKind.None) { c.Icon(l.Icon, l.Id, new UiRect(r.X + 2, r.Y + 1, 17, 17), l.Grade); c.Text(l.Text, new UiRect(r.X + 26, r.Y, r.W - 26, r.H), new UiTextStyle(13, UiTheme.Text)); }
                    else if (l.Badge.Length > 0)
                    {
                        c.Fill(new UiRect(r.X + 1, r.Y + 2, 24, 15), unchecked((int)0x40F0C860), 4);
                        c.Text(l.Badge, new UiRect(r.X + 1, r.Y + 2, 24, 15), new UiTextStyle(9, UiTheme.Gold, UiAlign.Center, true));
                        c.Text(l.Text, new UiRect(r.X + 26, r.Y, r.W - 26, r.H), new UiTextStyle(13, UiTheme.Text));
                    }
                    else c.Text("· " + l.Text, r, new UiTextStyle(13, UiTheme.Text));
                    break;
                case Line.Objective:
                    if (h && !l.Done) c.Fill(r, unchecked((int)0xFF293541), 3);
                    c.Text(l.Done ? "✔" : "○", new UiRect(r.X, r.Y, 18, r.H), new UiTextStyle(13, l.Done ? UiTheme.Good : UiTheme.TextDim, UiAlign.Center));
                    c.Text(l.Text, new UiRect(r.X + 20, r.Y, r.W - 20 - (l.Count > 1 ? 66 + 62 : 4), r.H), new UiTextStyle(13, l.Done ? UiTheme.TextDim : UiTheme.Text));
                    if (l.Count > 1) DrawBar(c, new UiRect(r.Right - 66 - 58, r.Y + (r.H - 5) / 2, 54, 5), l.Count == 0 ? 1f : l.Value / (float)l.Count, l.Done ? UiTheme.Good : UiTheme.Gold);
                    if (l.Count > 1) c.Text(l.Value.ToString(CultureInfo.InvariantCulture) + " / " + l.Count.ToString(CultureInfo.InvariantCulture), new UiRect(r.Right - 66, r.Y, 62, r.H), new UiTextStyle(12, l.Done ? UiTheme.Good : UiTheme.Text, UiAlign.Right));
                    break;
            }
        }

        private void Rebuild()
        {
            UiQuest q = Selected;
            bool has = q != null;
            _lines.Clear();
            if (has)
            {
                _lines.Add(new DetailLine { Kind = Line.Title, Text = q.Name, Argb = q.State == UiQuestState.Ready ? UiTheme.Good : UiTheme.TextTitle });
                string meta = "[" + q.CategoryName + "]" + (q.MinLevel > 1 ? "  Lv " + q.MinLevel + " 이상" : "");
                if (q.State == UiQuestState.Open) { if (q.Giver.Length > 0) meta += "  받는 곳: " + q.Giver; }
                else if (q.TurnInNpcId != 0) meta += "  완료: " + q.TurnIn;
                if (q.Daily) meta += "  매일 초기화";
                _lines.Add(new DetailLine { Kind = Line.Meta, Text = meta });
                AddWrapped(Line.Text, q.Summary, UiTheme.Text);
                _lines.Add(new DetailLine { Kind = Line.Blank });
                if (q.Objectives.Count > 0)
                {
                    _lines.Add(new DetailLine { Kind = Line.Heading, Text = "목표" });
                    foreach (UiQuestObjective o in q.Objectives)
                    {
                        bool done = q.State != UiQuestState.Open && o.Done;
                        _lines.Add(new DetailLine { Kind = Line.Objective, Text = o.Text, Value = Shown(o, q), Count = o.Count, Done = done, Obj = q.Objectives.IndexOf(o) });
                        if (q.State == UiQuestState.Active && !done && o.Tip.Length > 0)         // 진행 중인 목표의 도움말(처음 한 번 알린 뒤에도 여기서 다시 읽는다)
                            foreach (string t in UiTextMetrics.Wrap(QuestGuide.ExpandTip(o.Tip, _log.Keys), 12, 308)) _lines.Add(new DetailLine { Kind = Line.Tip, Text = t });
                    }
                    _lines.Add(new DetailLine { Kind = Line.Blank });
                }
                if (q.Rewards.Count > 0)
                {
                    _lines.Add(new DetailLine { Kind = Line.Heading, Text = "보상" });
                    for (int ri = 0; ri < q.Rewards.Count; ++ri)
                    {
                        UiQuestReward rr = ri < q.RewardRows.Count ? q.RewardRows[ri] : null;
                        _lines.Add(new DetailLine { Kind = Line.Reward, Text = q.Rewards[ri], Icon = rr != null ? rr.Icon : UiIconKind.None, Id = rr != null ? rr.Id : 0, Grade = rr != null ? rr.Grade : 0, Badge = rr != null ? rr.Badge : "" });
                    }
                    _lines.Add(new DetailLine { Kind = Line.Blank });
                }
                if (q.Story.Length > 0)
                {
                    _lines.Add(new DetailLine { Kind = Line.Heading, Text = "이야기" });
                    foreach (string page in q.Story) AddWrapped(Line.Text, page, UiTheme.TextDim);
                }
            }
            _detail.ScrollTo(_detail.Scroll);
            _detail.Visible = has;
            _empty.Visible = !has;
            _empty.Text = _log.Quests.Count == 0 ? (_log.Known ? "지금 진행하거나 받을 수 있는 퀘스트가 없습니다." : "퀘스트 현황을 받아 오는 중입니다.") : "퀘스트를 선택하세요.";
            _abandon.Enabled = has && q.IsActive && q.CanAbandon;
            _skip.Visible = _log.CanSkip;
            _spot = has ? _guide.SpotOf(q) : null;
            _go.Visible = _spot != null;
            if (_spot != null) _go.Text = _spot.Label;
        }

        /// <summary>진행 중인 목표 줄을 누르면 그 목표를 하러 간다(처치 목표는 그 몬스터에게). 가는 길이 보이도록 창을 닫는다.</summary>
        private void OnDetailClick(int i)
        {
            UiQuest q = Selected;
            if (q == null || q.State != UiQuestState.Active || i < 0 || i >= _lines.Count) return;
            DetailLine l = _lines[i];
            if (l.Kind != Line.Objective || l.Done || l.Obj < 0) return;
            _guide.GoObjective(q, l.Obj);
            UiManager mg = Manager;
            if (mg != null) mg.Close(WindowId);
        }

        private void GoToSpot()
        {
            QuestSpot s = _spot;
            if (s == null) return;
            _guide.Go(s);
            UiManager mg = Manager;
            if (mg != null) mg.Close(WindowId);               // 가는 길이 보이도록 창을 닫는다
        }

        private void AddWrapped(Line kind, string text, int argb)
        {
            foreach (string t in UiTextMetrics.Wrap(text, 13, 330)) _lines.Add(new DetailLine { Kind = kind, Text = t, Argb = argb });
        }

        private void Report(UiResult r)
        {
            UiManager mg = Manager;
            if (mg != null && r != null && r.Message.Length > 0) mg.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
        }

        private void ConfirmAbandon()
        {
            UiQuest q = Selected;
            UiManager mg = Manager;
            if (q == null || mg == null || !q.IsActive || !q.CanAbandon) return;
            uint id = q.Id;
            UiDialog.Confirm(mg, "퀘스트 포기", "'" + q.Name + "' 퀘스트를 포기합니다.\n지금까지의 진행은 사라지고, 다시 받아야 합니다.", "포기", delegate { _backend.Abandon(id, Report); }, true);
        }

        private void ConfirmSkip()
        {
            UiManager mg = Manager;
            if (mg == null) return;
            UiDialog.Confirm(mg, "첫 걸음 건너뛰기", "남은 첫 걸음 퀘스트를 모두 끝낸 것으로 처리합니다.\n보상은 받지 못합니다.", "건너뛰기", delegate { _backend.Skip(Report); }, true);
        }

        public override bool OnKeyDown(int vk)
        {
            if (vk == 38) { _list.SelectRow(Math.Max(0, _list.Selected - 1)); return true; }
            if (vk == 40) { _list.SelectRow(_list.Selected + 1); return true; }
            return false;
        }
    }
}
