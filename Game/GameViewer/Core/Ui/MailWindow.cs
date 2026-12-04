//***************************************************************************
// MailWindow.cs : 우편함. 목록(안 읽음 점, 첨부 표시, 남은 기간), 상세(제목/상태 칩, 본문, 보상 목록 카드), 수령/모두 수령/읽은 우편 삭제.
// 첨부 수령은 전부 받거나 전부 못 받는다(가방 공간 부족이면 사유를 알리고 아무것도 바꾸지 않는다). 모든 변경은 IMailBackend 로 요청한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class MailWindow : UiWindow
    {
        public const string WindowId = "mail";
        private const float InnerW = UiWindowSize.SideW - 28, RowH = 32;
        private readonly UiMailbox _box;
        private readonly ItemCatalog _catalog;
        private readonly IMailBackend _backend;
        private readonly UiScrollList _list, _body, _rewards;
        private readonly UiLabel _title, _meta;
        private readonly DrawBox _decor, _emptyList;
        private readonly UiButton _claim, _claimAll, _deleteRead;
        private List<string> _lines = new List<string>();
        private List<UiMailRow> _rows = new List<UiMailRow>();
        private uint _selId;
        private bool _pending;

        /// <summary>그리기 함수를 받아 그리는 장식용 위젯(클릭은 통과한다).</summary>
        private sealed class DrawBox : UiWidget
        {
            public Action<IUiCanvas, UiRect> Fn;
            public DrawBox(UiRect bounds, Action<IUiCanvas, UiRect> fn) { Bounds = bounds; Fn = fn; }
            protected override void DrawSelf(IUiCanvas c, UiContext ctx) { if (Fn != null) Fn(c, AbsBounds); }
        }

        public MailWindow(UiMailbox box, ItemCatalog catalog, IMailBackend backend) : base(WindowId, "우편함", UiWindowSize.WideW, UiWindowSize.WideH)
        {
            _box = box; _catalog = catalog; _backend = backend;
            _list = Add(new UiScrollList(new UiRect(UiWindowSize.Pad, 42, 236, UiWindowSize.ListH), 62, delegate { return _box.Mails.Count; }));
            _list.DrawRow = DrawRow;
            _list.SelectChanged = OnSelect;
            _emptyList = Add(new DrawBox(new UiRect(UiWindowSize.Pad, 42, 236, UiWindowSize.ListH), DrawEmptyList));

            UiPanel det = Add(new UiPanel(new UiRect(UiWindowSize.SideX, 42, UiWindowSize.SideW, UiWindowSize.ListH)));
            _decor = det.Add(new DrawBox(new UiRect(0, 0, UiWindowSize.SideW, UiWindowSize.ListH), DrawDetail));
            _title = det.Add(new UiLabel("", new UiRect(66, 10, UiWindowSize.SideW - 66 - 16 - 86, 26), new UiTextStyle(17, UiTheme.TextTitle, UiAlign.Left, true)));
            _meta = det.Add(new UiLabel("", new UiRect(66, 36, UiWindowSize.SideW - 66 - 16, 16), new UiTextStyle(11, UiTheme.TextDim)));
            _body = det.Add(new UiScrollList(new UiRect(16, 68, UiWindowSize.SideW - 32, 66), 19, delegate { return _lines.Count; }) { Plain = true });
            _body.DrawRow = delegate (IUiCanvas c, int i, UiRect r, bool s, bool h) { c.Text(_lines[i], r, new UiTextStyle(13, UiTheme.Text)); };
            _rewards = det.Add(new UiScrollList(new UiRect(18, 174, InnerW - 8, RowH * 5), RowH, delegate { return _rows.Count; }) { Plain = true });
            _rewards.DrawRow = DrawRewardRow;
            _rewards.RowTooltip = RewardTip;
            _claim = det.Add(new UiButton("첨부 받기", new UiRect(UiWindowSize.SideW - 16 - 128, 352, 128, 34), DoClaim) { Style = UiButtonStyle.Primary });

            _claimAll = Add(new UiButton("모두 받기", new UiRect(UiWindowSize.Pad, UiWindowSize.RowY, 110, 28), DoClaimAll) { Style = UiButtonStyle.Primary });
            _deleteRead = Add(new UiButton("읽은 우편 삭제", new UiRect(134, UiWindowSize.RowY, 118, 28), delegate { ConfirmDeleteRead(); }));
            Add(new UiLabel("", new UiRect(UiWindowSize.SideX, UiWindowSize.RowY, UiWindowSize.SideW, 28), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Right))
            { TextFn = delegate { return "우편 " + _box.Mails.Count + "통 · 안 읽음 " + _box.Unread + " · 받을 첨부 " + _box.Unclaimed; } });
            _box.Changed += OnBoxChanged;
            Detail();
        }

        public UiScrollList List { get { return _list; } }
        public UiButton ClaimButton { get { return _claim; } }
        public UiButton ClaimAllButton { get { return _claimAll; } }
        /// <summary>상세의 보상 목록(보상이 없는 우편이면 숨는다).</summary>
        public UiScrollList Rewards { get { return _rewards; } }
        public IList<UiMailRow> RewardRows { get { return _rows; } }

        public override void OnOpen() { _backend.Refresh(); Detail(); }
        public override void OnClose() { _box.Changed -= OnBoxChanged; }

        private UiMail Selected { get { return _list.Selected >= 0 && _list.Selected < _box.Mails.Count ? _box.Mails[_list.Selected] : null; } }

        private void OnSelect(int i)
        {
            UiMail m = Selected;
            _selId = m != null ? m.Id : 0;
            _body.ScrollTo(0, true); _rewards.ScrollTo(0, true);
            if (m != null && !m.Read) _backend.Read(m.Id);
            Detail();
        }

        private void OnBoxChanged()
        {
            // 목록이 바뀌어도(삭제 등) 같은 우편을 계속 선택한다
            int idx = _selId == 0 ? -1 : _box.Mails.FindIndex(x => x.Id == _selId);
            _list.Selected = idx;
            if (idx < 0) _selId = 0;
            _list.ScrollTo(_list.Scroll);
            Detail();
        }

        // ---------------------------------------------------------------- 그리기 부품

        private static void Chip(IUiCanvas c, string text, UiRect r, int fill, int border, int color)
        {
            c.Gradient(r, fill, UiTheme.WithAlpha(fill, 0xC0), r.H * 0.5f);
            c.Stroke(r, border, 1.2f, r.H * 0.5f);
            c.Text(text, r, new UiTextStyle(11, color, UiAlign.Center, true));
        }

        /// <summary>가운데가 밝고 양끝이 옅어지는 금빛 가름선.</summary>
        private static void Divider(IUiCanvas c, float x, float y, float w)
        {
            const int N = 24;
            for (int i = 0; i < N; ++i)
            {
                float t = (i + 0.5f) / N, k = 1f - Math.Abs(t - 0.5f) * 2f;
                c.Line(x + w * i / N, y, x + w * (i + 1) / N + 1, y, UiTheme.WithAlpha(UiTheme.Accent, (int)(40 + 150 * k)), 1.4f);
            }
        }

        /// <summary>등급 테두리를 두른 아이콘 칸.</summary>
        private void Slot(IUiCanvas c, UiRect r, bool currency, uint id, bool dim)
        {
            ItemInfo info = currency ? null : _catalog.Get(id);
            int grade = info != null ? info.Grade : 0, edge = currency ? UiTheme.Gold : UiTheme.Grade(grade);
            c.Gradient(r, unchecked((int)0xFF1C222A), unchecked((int)0xFF0C1015), 5);
            c.Stroke(r, UiTheme.WithAlpha(edge, dim ? 0x60 : 0xE0), 1.6f, 5);
            c.Icon(currency ? UiIconKind.Currency : UiIconKind.Item, id, r.Inset(3, 3, 3, 3), grade);
        }

        /// <summary>둥근 메달: 바깥 빛 + 금테 + 어두운 바탕. 아이콘은 안쪽에 그린다.</summary>
        private static void Medal(IUiCanvas c, UiRect r, bool gold, bool glow)
        {
            if (glow) c.Fill(r.Inflate(5), UiTheme.WithAlpha(UiTheme.Gold, 0x24), r.W * 0.5f + 5);
            c.Gradient(r, unchecked((int)0xFF2A2F3A), unchecked((int)0xFF11141A), r.W * 0.5f);
            c.Stroke(r, gold ? UiTheme.WithAlpha(UiTheme.Gold, 0xE0) : unchecked((int)0x60FFFFFF), 1.6f, r.W * 0.5f);
            c.Stroke(r.Inset(3, 3, 3, 3), unchecked((int)0x28FFFFFF), 1f, r.W * 0.5f - 3);
        }

        private void DrawEmptyList(IUiCanvas c, UiRect r)
        {
            if (_box.Mails.Count > 0) return;
            UiRect m = new UiRect(r.CenterX - 40, r.Y + 112, 80, 80);
            Medal(c, m, false, false);
            c.Icon(UiIconKind.MailOpen, 0, m.Inset(14, 14, 14, 14), 0);
            c.Text("도착한 우편이 없습니다", new UiRect(r.X, r.Y + 206, r.W, 22), new UiTextStyle(14, UiTheme.Text, UiAlign.Center, true));
            c.Text("우편은 받은 날부터 정해진 기간 동안 보관됩니다.", new UiRect(r.X + 12, r.Y + 232, r.W - 24, 36), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Center, false, true));
        }

        private void DrawRow(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            if (i >= _box.Mails.Count) return;
            UiMail m = _box.Mails[i];
            UiRect card = r.Inset(3, 3, 3, 3);
            int top = sel ? UiTheme.SurfaceSelected : m.Claimable ? unchecked((int)0xFF39382F) : UiTheme.SurfaceRaised;
            c.Gradient(card, top, UiTheme.SurfaceDeep, 7);
            c.Stroke(card, sel ? UiTheme.WithAlpha(UiTheme.Gold, 0xB0) : hover ? unchecked((int)0xFFBDA16E) : UiTheme.BorderSlate, sel ? 1.4f : 1f, 7);
            if (sel || m.Claimable || !m.Read) c.Fill(new UiRect(card.X + 1, card.Y + 9, 3.5f, card.H - 18), sel || m.Claimable ? UiTheme.Gold : unchecked((int)0xFF83B8E8), 2);
            UiIconKind ik = m.Claimable ? UiIconKind.Gift : (m.Read ? UiIconKind.MailOpen : UiIconKind.Mail);
            UiRect ic = new UiRect(r.X + 10, r.Y + 11, 40, 40);
            Medal(c, ic, m.Claimable, m.Claimable && !m.Read);
            c.Icon(ik, 0, ic.Inset(5, 5, 5, 5), 0);
            int col = m.Read ? UiTheme.TextDim : UiTheme.Text;
            c.Text(m.Title, new UiRect(r.X + 60, r.Y + 9, r.W - 60 - 26, 20), new UiTextStyle(15, col, UiAlign.Left, !m.Read));
            bool soon = m.DaysLeft >= 0 && m.DaysLeft <= 3;
            string sub = m.DaysLeft < 0 ? "기한 없음" : m.DaysLeft == 0 ? "오늘 만료" : m.DaysLeft + "일 남음";
            c.Text(m.Sender + "  ·  " + sub, new UiRect(r.X + 60, r.Y + 34, r.W - 60 - (m.HasItems ? 56 : 12), 16), new UiTextStyle(12, soon ? UiTheme.Bad : UiTheme.TextDim));
            if (m.Claimable) Chip(c, "첨부", new UiRect(r.Right - 50, r.Y + 34, 40, 18), unchecked((int)0xFF5A4A24), UiTheme.Gold, UiTheme.Gold);
            else if (m.HasItems) Chip(c, "수령", new UiRect(r.Right - 50, r.Y + 34, 40, 18), unchecked((int)0xFF20301F), unchecked((int)0xFF5E8F5E), UiTheme.Good);
            if (!m.Read)
            {
                c.Fill(new UiRect(r.Right - 24, r.Y + 9, 14, 14), unchecked((int)0x40E0503F), 7);
                c.Fill(new UiRect(r.Right - 21, r.Y + 12, 8, 8), unchecked((int)0xFFE0503F), 4);
            }
        }

        private void DrawDetail(IUiCanvas c, UiRect r)
        {
            UiMail m = Selected;
            if (m == null)
            {
                UiRect me = new UiRect(r.CenterX - 46, r.Y + 120, 92, 92);
                Medal(c, me, true, true);
                c.Icon(UiIconKind.Mail, 0, me.Inset(14, 14, 14, 14), 0);
                c.Text("우편을 선택하세요", new UiRect(r.X, r.Y + 228, r.W, 24), new UiTextStyle(14, UiTheme.Text, UiAlign.Center, true));
                c.Text("왼쪽 목록에서 우편을 누르면 내용과 첨부가 보입니다.", new UiRect(r.X + 24, r.Y + 254, r.W - 48, 20), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Center));
                return;
            }
            // 제목줄 배경 띠 + 왼쪽 메달
            c.Gradient(new UiRect(r.X + 1, r.Y + 1, r.W - 2, 59), m.HasItems && !m.Claimed ? UiTheme.SurfaceSelected : UiTheme.SurfaceRaised, UiTheme.SurfaceDeep, 7);
            UiRect hm = new UiRect(r.X + 14, r.Y + 10, 40, 40);
            Medal(c, hm, m.Claimable, m.Claimable);
            c.Icon(m.Claimable ? UiIconKind.Gift : (m.Read ? UiIconKind.MailOpen : UiIconKind.Mail), 0, hm.Inset(5, 5, 5, 5), 0);
            // 제목줄 오른쪽 상태 칩
            UiRect chip = new UiRect(r.Right - 16 - 78, r.Y + 13, 78, 22);
            if (m.Claimed) Chip(c, "수령 완료", chip, unchecked((int)0xFF20301F), unchecked((int)0xFF5E8F5E), UiTheme.Good);
            else if (m.HasItems) Chip(c, "미수령", chip, unchecked((int)0xFF5A4A24), UiTheme.Gold, UiTheme.Gold);
            Divider(c, r.X + 16, r.Y + 60, r.W - 32);
            if (!m.HasItems) return;

            // 보상 카드
            UiRect card = new UiRect(r.X + 14, r.Y + 140, r.W - 28, 202);
            c.Gradient(card, UiTheme.SurfaceAlternate, unchecked((int)0xFF15202B), 7);
            c.Stroke(card, unchecked((int)0x70C8A55A), 1.2f, 7);
            c.Icon(UiIconKind.Gift, 0, new UiRect(card.X + 10, card.Y + 5, 20, 20), 0);
            c.Text("보상", new UiRect(card.X + 36, card.Y + 6, 60, 20), new UiTextStyle(13, UiTheme.TextTitle, UiAlign.Left, true));
            int n = 0; foreach (UiMailRow w in _rows) if (w.Kind == UiMailRow.Reward) ++n;
            c.Text(n + "종", new UiRect(card.Right - 66, card.Y + 6, 54, 20), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Right));
            c.Line(card.X + 10, card.Y + 28, card.Right - 10, card.Y + 28, unchecked((int)0x30FFFFFF), 1f);

            // 아래 안내
            string hint; int hc = UiTheme.TextDim;
            if (m.Claimed) { hint = "이미 받은 우편입니다."; hc = UiTheme.Good; }
            else if (m.DaysLeft >= 0 && m.DaysLeft <= 3) { hint = "기한이 곧 끝납니다. 잊지 말고 받으세요."; hc = UiTheme.Bad; }
            else hint = m.HasPackage ? "받으면 패키지를 얻고 즉시 보상이 지급됩니다." : "받은 보상은 가방과 지갑에 바로 들어갑니다.";
            c.Text(hint, new UiRect(r.X + 16, r.Y + 352, r.W - 32 - 140, 34), new UiTextStyle(11, hc, UiAlign.Left, false, true));
        }

        private void DrawRewardRow(IUiCanvas c, int i, UiRect r, bool s, bool h)
        {
            if (i >= _rows.Count) return;
            UiMailRow w = _rows[i];
            UiMail m = Selected;
            bool dim = m != null && m.Claimed;
            if (w.Kind == UiMailRow.Package)
            {
                c.Gradient(r.Inset(0, 3, 6, 3), unchecked((int)0x50F0C860), unchecked((int)0x18F0C860), 5);
                c.Icon(UiIconKind.Gift, 0, new UiRect(r.X + 6, r.Y + 5, 22, 22), 0);
                c.Text(w.Text, new UiRect(r.X + 38, r.Y, r.W - 50, r.H), new UiTextStyle(14, UiTheme.TextTitle, UiAlign.Left, true));
                return;
            }
            if (w.Kind == UiMailRow.Section)
            {
                UiTextStyle st = new UiTextStyle(11, UiTheme.Accent, UiAlign.Left, true);
                float tw, th; c.Measure(w.Text, st, 400, out tw, out th);
                c.Text(w.Text, new UiRect(r.X + 4, r.Y + 8, tw + 6, 18), st);
                c.Line(r.X + 12 + tw, r.Y + 17, r.Right - 10, r.Y + 17, unchecked((int)0x40C8A55A), 1f);
                return;
            }
            c.Fill(r.Inset(0, 2, 6, 2), (i & 1) == 0 ? UiTheme.SurfaceRaised : UiTheme.Surface, 4);
            float x = r.X + 6;
            if (w.Level > 0)
            {
                UiRect b = new UiRect(x, r.Y + 7, 42, 18);
                c.Gradient(b, unchecked((int)0xFF4A3C1C), unchecked((int)0xFF2A220F), 9);
                c.Stroke(b, UiTheme.WithAlpha(UiTheme.Gold, dim ? 0x60 : 0xC0), 1.2f, 9);
                c.Text("Lv " + w.Level, b, new UiTextStyle(11, dim ? UiTheme.TextDim : UiTheme.TextTitle, UiAlign.Center, true));
                x += 48;
            }
            Slot(c, new UiRect(x, r.Y + 3, 26, 26), w.IsCurrency, w.Id, dim);
            string name = w.IsCurrency ? UiWallet.Name(w.Id) : NameOf(w);
            ItemInfo info = w.IsCurrency ? null : _catalog.Get(w.Id);
            int nc = dim ? UiTheme.TextDim : w.IsCurrency ? UiTheme.Gold : UiTheme.Grade(info != null ? info.Grade : 0);
            c.Text(name, new UiRect(x + 34, r.Y, r.W - (x - r.X) - 34 - (dim ? 104 : 84), r.H), new UiTextStyle(13, nc, UiAlign.Left, false));
            string cnt = w.IsCurrency ? w.Count.ToString("N0", CultureInfo.InvariantCulture) : "x" + w.Count.ToString("N0", CultureInfo.InvariantCulture);
            c.Text(cnt, new UiRect(r.Right - 14 - 70, r.Y, 70, r.H), new UiTextStyle(13, dim ? UiTheme.TextDim : UiTheme.Text, UiAlign.Right, true));
            if (dim && w.Level == 0) c.Text("✓", new UiRect(r.Right - 14 - 70 - 20, r.Y, 18, r.H), new UiTextStyle(13, UiTheme.Good, UiAlign.Center, true));
        }

        private string NameOf(UiMailRow w)
        {
            ItemInfo i = _catalog.Get(w.Id);
            return i != null ? i.Name : w.Name.Length > 0 ? w.Name : "아이템 " + w.Id.ToString(CultureInfo.InvariantCulture);
        }

        private UiTooltip RewardTip(int i)
        {
            if (i < 0 || i >= _rows.Count || _rows[i].Kind != UiMailRow.Reward) return null;
            UiMailRow w = _rows[i];
            if (w.IsCurrency) return new UiTooltip().Add(UiWallet.Name(w.Id), UiTheme.Gold, 13).Add(w.Count.ToString("N0", CultureInfo.InvariantCulture), UiTheme.Text, 12);
            return UiBag.ItemTip(_catalog.Get(w.Id), w.Id, w.Count);
        }

        /// <summary>상세에 보여 줄 보상 줄: 모델에 상세 줄이 있으면 그대로, 없으면 첨부 목록(Items)으로 만든다.</summary>
        private static List<UiMailRow> RowsOf(UiMail m)
        {
            if (m.Rows.Count > 0) return new List<UiMailRow>(m.Rows);
            List<UiMailRow> l = new List<UiMailRow>();
            foreach (UiMailItem it in m.Items) l.Add(new UiMailRow { Kind = UiMailRow.Reward, IsCurrency = it.IsCurrency, Id = it.Id, Count = it.Count });
            return l;
        }

        private void Detail()
        {
            UiMail m = Selected;
            bool has = m != null;
            _title.Visible = _meta.Visible = _body.Visible = has;
            bool rw = has && m.HasItems;
            _rewards.Visible = _claim.Visible = rw;
            _claimAll.Enabled = !_pending && _box.Unclaimed > 0;
            _claimAll.Text = _pending ? "처리 중..." : "모두 받기";
            _deleteRead.Enabled = !_pending && _box.Mails.Exists(x => x.Read && !x.Claimable);
            _emptyList.Visible = _box.Mails.Count == 0;
            if (!has) return;
            _title.Text = m.Title;
            _meta.Text = m.Sender + "  ·  " + m.SentText + (m.DaysLeft < 0 ? "  ·  기한 없음" : m.DaysLeft == 0 ? "  ·  오늘 만료" : "  ·  " + m.DaysLeft + "일 남음");
            _lines = UiTextMetrics.Wrap(m.Message != null ? m.Message : m.Body, 13, InnerW - UiScrollList.BarW - 6);
            _rows = RowsOf(m);
            _body.Bounds = new UiRect(16, 68, UiWindowSize.SideW - 32, rw ? 66 : 300);
            _body.ScrollTo(_body.Scroll, true);
            _rewards.ScrollTo(_rewards.Scroll, true);
            _claim.Enabled = !_pending && m.Claimable;
            _claim.Text = m.Claimed ? "수령 완료" : _pending ? "처리 중..." : "첨부 받기";
        }

        private void Report(UiResult r)
        {
            _pending = false;
            Detail();
            UiManager mg = Manager;
            if (mg != null && r != null && r.Message.Length > 0) mg.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
        }

        private void DoClaim()
        {
            UiMail m = Selected;
            if (_pending || m == null || !m.Claimable) return;
            uint id = m.Id;
            _pending = true;
            Detail();
            _backend.Claim(id, Report);
        }

        private void DoClaimAll()
        {
            if (_pending || _box.Unclaimed <= 0) return;
            _pending = true;
            Detail();
            _backend.ClaimAll(Report);
        }

        private void DoDeleteRead()
        {
            if (_pending || !_box.Mails.Exists(x => x.Read && !x.Claimable)) return;
            _pending = true;
            Detail();
            _backend.DeleteRead(Report);
        }

        private void ConfirmDeleteRead()
        {
            UiManager mg = Manager;
            if (mg == null || _pending || !_deleteRead.Enabled) return;
            UiDialog.Confirm(mg, "읽은 우편 삭제", "읽은 우편을 모두 삭제합니다.\n받지 않은 첨부가 있는 우편은 지워지지 않습니다.", "삭제", DoDeleteRead, true);
        }

        public override bool OnKeyDown(int vk)
        {
            if (vk == 38) { _list.SelectRow(Math.Max(0, _list.Selected - 1)); return true; }
            if (vk == 40) { _list.SelectRow(_list.Selected + 1); return true; }
            if (vk == 13) { DoClaim(); return true; }
            return false;
        }
    }
}
