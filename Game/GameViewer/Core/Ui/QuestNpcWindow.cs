//***************************************************************************
// QuestNpcWindow.cs : NPC 가 내주는 퀘스트 대화창. 왼쪽에 NPC 초상, 오른쪽에 퀘스트의 이야기(받을 때) 또는 마무리 말(완료할 때)과 목표/보상을 보인다.
// 이 NPC 가 완료 NPC 인 퀘스트(완료할 수 있는 것)가 먼저, 그 다음 이 NPC 가 주는 퀘스트(받을 수 있는 것) 순서다. 여러 건이면 [다음 퀘스트] 로 넘긴다.
// 받기/완료는 서버가 판정한다(거리, 선행, 레벨, 가방). 성공해서 목록이 바뀌면 다음 건을 보이고, 더 없으면 창이 닫힌다.
// NPC 에게 판다 선물/상점 같은 본래 대화가 있으면 [다른 이야기] 로 대화창을 연다.
//***************************************************************************
using System;
using System.Collections.Generic;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class QuestNpcWindow : UiWindow
    {
        public const string WindowId = "questnpc";
        private const float W = 560, H = 340, PortraitW = 128, TextX = 164;
        private enum Kind { Text, Heading, Bullet, Reward }
        private sealed class Row { public Kind Kind; public string Text = ""; public int Argb = UiTheme.Text; public UiQuestReward Reward; }

        private readonly UiQuestLog _log;
        private readonly IQuestBackend _backend;
        private readonly UiNpcTalk _talk;
        private readonly Action _openTalk;
        private readonly UiLabel _head, _count;
        private readonly UiScrollList _body;
        private readonly UiButton _act, _next, _later, _other;
        private readonly List<Row> _rows = new List<Row>();
        private readonly HashSet<uint> _hidden = new HashSet<uint>();          // 방금 성공한 퀘스트(서버 현황이 오기 전에 다시 누르지 않게 가린다)
        private List<UiQuest> _offers = new List<UiQuest>();
        private int _index;
        private bool _waiting;
        private uint _focus;                  // 처음 한 번만: 이 퀘스트를 먼저 보인다

        public QuestNpcWindow(UiQuestLog log, IQuestBackend backend, UiNpcTalk talk, Action openTalk) : base(WindowId, talk.Npc != null ? talk.Npc.Name : "NPC", W, H)
        {
            _log = log; _backend = backend; _talk = talk; _openTalk = openTalk;
            Data.NpcRow n = talk.Npc;
            Add(new UiNpcPortrait(new UiRect(20, UiWindow.TitleH + 16, PortraitW, 170)) { Look = n != null ? n.Look : 0, Accent = n != null ? n.AccentArgb : unchecked((int)0xFFFFD664), Title = n != null ? n.TitleShown : "" });
            _head = Add(new UiLabel("", new UiRect(TextX, UiWindow.TitleH + 12, W - TextX - 80, 22), new UiTextStyle(15, UiTheme.TextTitle, UiAlign.Left, true)));
            _count = Add(new UiLabel("", new UiRect(W - 22 - 70, UiWindow.TitleH + 14, 70, 18), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Right)));
            _body = Add(new UiScrollList(new UiRect(TextX, UiWindow.TitleH + 40, W - TextX - 22, 184), 19, delegate { return _rows.Count; }) { Plain = true });
            _body.DrawRow = DrawRow;
            float by = H - 50;
            _act = Add(new UiButton("수락", new UiRect(W - 22 - 120, by, 120, 32), Act) { Style = UiButtonStyle.Primary });
            _later = Add(new UiButton("나중에", new UiRect(W - 22 - 252, by, 120, 32), Close));
            float sy = UiWindow.TitleH + 16 + 170 + 10;          // 초상 아래(왼쪽 칸)에 둘을 세로로 놓아 오른쪽 단추와 겹치지 않게 한다
            _next = Add(new UiButton("다음 퀘스트", new UiRect(20, sy, PortraitW, 28), Next));
            _other = Add(new UiButton("다른 이야기", new UiRect(20, sy + 34, PortraitW, 28), Other));
            _focus = talk.FocusQuest; talk.FocusQuest = 0;
            _log.Changed += Rebuild;
            Rebuild();
        }

        public UiButton ActButton { get { return _act; } }
        public UiButton NextButton { get { return _next; } }
        public UiButton LaterButton { get { return _later; } }
        public UiButton OtherButton { get { return _other; } }
        public int OfferCount { get { return _offers.Count; } }
        public UiQuest Current { get { return _offers.Count == 0 ? null : _offers[_index % _offers.Count]; } }
        public int RowCount { get { return _rows.Count; } }

        public override void OnClose() { _log.Changed -= Rebuild; }

        /// <summary>이 NPC 가 지금 내줄 퀘스트가 있는가(NPC 를 눌렀을 때 이 창을 열지 대화창을 열지 가린다).</summary>
        public static bool HasOffers(UiQuestLog log, uint npcId) { return log.OffersOf(npcId).Count > 0; }

        /// <summary>이 NPC 의 일 중 대화창이 필요한 것(바로 하지 않는 것)이 있는가.</summary>
        public static bool HasDialogOffers(UiQuestLog log, uint npcId) { foreach (UiQuest q in log.OffersOf(npcId)) if (QuestQuick.NeedsDialog(q)) return true; return false; }

        private void Rebuild()
        {
            uint keep = _focus != 0 ? _focus : Current != null ? Current.Id : 0;
            _focus = 0;
            _offers = _log.OffersOf(_talk.Npc != null ? _talk.Npc.Id : 0);
            _offers.RemoveAll(q => _hidden.Contains(q.Id) || (_talk.QuickQuests && !QuestQuick.NeedsDialog(q)));
            if (_offers.Count == 0) { _rows.Clear(); Close(); return; }
            int at = keep == 0 ? -1 : _offers.FindIndex(q => q.Id == keep);
            _index = at >= 0 ? at : Math.Min(_index, _offers.Count - 1);
            UiQuest q2 = Current;
            bool turnIn = q2.State == UiQuestState.Ready;
            _head.Text = (turnIn ? "[완료] " : "[" + q2.CategoryName + "] ") + q2.Name;
            _count.Text = _offers.Count > 1 ? (_index + 1) + " / " + _offers.Count : "";
            _rows.Clear();
            foreach (string page in (turnIn ? q2.Done : q2.Story)) AddWrapped(page);
            if (!turnIn && q2.Objectives.Count > 0)
            {
                _rows.Add(new Row { Kind = Kind.Heading, Text = "목표" });
                foreach (UiQuestObjective o in q2.Objectives) _rows.Add(new Row { Kind = Kind.Bullet, Text = o.Text + (o.Count > 1 ? " (" + o.Count + ")" : "") });
            }
            if (q2.Rewards.Count > 0)
            {
                if (_rows.Count > 0 && _rows[_rows.Count - 1].Text.Length > 0) _rows.Add(new Row { Kind = Kind.Text, Text = "" });          // 목표와 보상 사이를 띄운다
                _rows.Add(new Row { Kind = Kind.Heading, Text = "보상" });
                for (int ri = 0; ri < q2.Rewards.Count; ++ri) _rows.Add(new Row { Kind = Kind.Reward, Text = q2.Rewards[ri], Reward = ri < q2.RewardRows.Count ? q2.RewardRows[ri] : null });
            }
            _body.ScrollTo(0, true);
            _act.Text = _waiting ? "처리 중..." : turnIn ? "완료" : "수락";
            _act.Enabled = !_waiting;
            _next.Visible = _offers.Count > 1;
            _next.Enabled = !_waiting;
            _other.Enabled = !_waiting;
            _other.Visible = _openTalk != null;
        }

        private void AddWrapped(string text)
        {
            foreach (string t in UiTextMetrics.Wrap(text, 14, 330)) _rows.Add(new Row { Kind = Kind.Text, Text = t });
            _rows.Add(new Row { Kind = Kind.Text, Text = "" });
        }

        private void DrawRow(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            if (i >= _rows.Count) return;
            Row row = _rows[i];
            if (row.Kind == Kind.Heading)
            {
                c.Fill(new UiRect(r.X, r.Y + 1, r.W, r.H - 2), unchecked((int)0xFF293541), 3);
                c.Fill(new UiRect(r.X, r.Y + 3, 3, r.H - 6), UiTheme.Gold, 1);
                c.Text(row.Text, new UiRect(r.X + 8, r.Y, r.W - 8, r.H), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, true));
            }
            else if (row.Kind == Kind.Bullet) c.Text("· " + row.Text, r, new UiTextStyle(13, UiTheme.Text));
            else if (row.Kind == Kind.Reward)
            {
                UiQuestReward rw = row.Reward;
                if (rw != null && rw.Icon != UiIconKind.None) { c.Icon(rw.Icon, rw.Id, new UiRect(r.X + 2, r.Y + 1, 17, 17), rw.Grade); c.Text(row.Text, new UiRect(r.X + 26, r.Y, r.W - 26, r.H), new UiTextStyle(13, UiTheme.Text)); }
                else if (rw != null && rw.Badge.Length > 0)
                {
                    c.Fill(new UiRect(r.X + 1, r.Y + 2, 24, 15), unchecked((int)0x40F0C860), 4);
                    c.Text(rw.Badge, new UiRect(r.X + 1, r.Y + 2, 24, 15), new UiTextStyle(9, UiTheme.Gold, UiAlign.Center, true));
                    c.Text(row.Text, new UiRect(r.X + 26, r.Y, r.W - 26, r.H), new UiTextStyle(13, UiTheme.Text));
                }
                else c.Text("· " + row.Text, r, new UiTextStyle(13, UiTheme.Text));
            }
            else c.Text(row.Text, r, new UiTextStyle(14, row.Argb));
        }

        private void Next() { if (!_waiting && _offers.Count > 1) { _index = (_index + 1) % _offers.Count; Rebuild(); } }

        private void Other()
        {
            if (_waiting || _openTalk == null) return;
            Close();
            _openTalk();
        }

        private void Act()
        {
            UiQuest q = Current;
            if (q == null || _waiting || (q.State != UiQuestState.Ready && q.State != UiQuestState.Open)) return;
            uint npc = _talk.Npc != null ? _talk.Npc.Id : 0;
            uint id = q.Id;
            _waiting = true; _act.Enabled = false;
            _act.Text = "처리 중...";
            _next.Enabled = false;
            _other.Enabled = false;
            Action<UiResult> done = delegate (UiResult r)
            {
                _waiting = false;
                UiManager mg = Manager;
                if (mg != null && r != null && r.Message.Length > 0) mg.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
                if (r != null && r.Ok) _hidden.Add(id);
                if (Manager != null) Rebuild();             // 창이 이미 닫혔으면 건드리지 않는다
            };
            if (q.State == UiQuestState.Ready) _backend.Complete(id, npc, done); else _backend.Accept(id, npc, done);
        }

        public override bool OnKeyDown(int vk)
        {
            if ((vk == 13 || vk == 32) && _act.Enabled) { Act(); return true; }
            return false;
        }
    }
}
