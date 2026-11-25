//***************************************************************************
// UiListBox.cs : 항상 펼쳐 보이는 여러 줄 목록 상자. 줄을 누르면 선택이 켜지고 꺼진다(여러 줄 선택). 휠로 스크롤한다.
// 관리 창 우편 탭의 "담은 보상" 목록이 쓴다: 왼쪽 글(번호, 이름)과 오른쪽 글(개수)을 한 줄에 보여 준다.
//***************************************************************************
using System;
using System.Collections.Generic;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class UiListBox : UiWidget
    {
        public const float RowH = 22;
        public readonly List<string> Items = new List<string>();        // 줄의 왼쪽 글
        public readonly List<string> Right = new List<string>();        // 줄의 오른쪽 글(Items 와 같은 길이, 없으면 빈 글)
        public string Empty = "";                                       // 목록이 비었을 때 보이는 글
        public Action Changed;                                          // 선택이 바뀌면 불린다
        private readonly HashSet<int> _sel = new HashSet<int>();
        private float _scroll;
        private int _down = -1;
        private const float BarW = 6;

        public UiListBox(UiRect bounds) { Bounds = bounds; }
        public override bool HitSelf { get { return true; } }

        public int SelectedCount { get { return _sel.Count; } }
        public bool IsSelected(int i) { return _sel.Contains(i); }

        /// <summary>고른 줄 번호를 작은 것부터 돌려 준다.</summary>
        public List<int> SelectedIndices() { List<int> l = new List<int>(_sel); l.Sort(); return l; }

        /// <summary>목록을 새로 채운다. 줄 수가 줄어 범위를 벗어난 선택은 풀리고, 나머지 선택은 유지한다.</summary>
        public void Fill(IList<string> left, IList<string> right)
        {
            Items.Clear(); Right.Clear();
            for (int i = 0; i < left.Count; ++i) { Items.Add(left[i]); Right.Add(right != null && i < right.Count ? right[i] : ""); }
            if (_sel.RemoveWhere(delegate (int i) { return i >= Items.Count; }) > 0 && Changed != null) Changed();
            _scroll = Math.Max(0, Math.Min(MaxScroll, _scroll));
        }

        public void ClearSelection() { if (_sel.Count == 0) return; _sel.Clear(); if (Changed != null) Changed(); }
        public void Toggle(int i) { if (i < 0 || i >= Items.Count) return; if (!_sel.Remove(i)) _sel.Add(i); if (Changed != null) Changed(); }

        private float ViewH { get { return Bounds.H - 4; } }
        private float MaxScroll { get { return Math.Max(0, Items.Count * RowH - ViewH); } }
        private int RowAt(float ay) { float ly = ay - AbsBounds.Y - 2 + _scroll; if (ly < 0) return -1; int r = (int)(ly / RowH); return r < Items.Count ? r : -1; }

        public override bool OnPointerDown(float ax, float ay, int button) { if (button != 0) return false; _down = RowAt(ay); return true; }
        public override void OnPointerUp(float ax, float ay, int button)
        {
            if (button != 0) return;
            int row = AbsBounds.Contains(ax, ay) ? RowAt(ay) : -1;
            if (row >= 0 && row == _down) Toggle(row);
            _down = -1;
        }
        public override bool OnWheel(float ax, float ay, int delta) { if (MaxScroll <= 0) return false; _scroll = Math.Max(0, Math.Min(MaxScroll, _scroll - delta / 120f * RowH * 2)); return true; }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            c.Fill(r, unchecked((int)0xFF0A0D12), 4);
            c.Stroke(r, unchecked((int)0xFF4A5360), 1f, 4);
            if (Items.Count == 0) { c.Text(Empty, new UiRect(r.X + 10, r.Y, r.W - 20, r.H), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, false)); return; }
            c.PushClip(new UiRect(r.X + 1, r.Y + 2, r.W - 2, r.H - 4));
            int hover = IsHover(ctx) && r.Contains(ctx.PointerX, ctx.PointerY) ? RowAt(ctx.PointerY) : -1;
            bool bar = MaxScroll > 0;
            int first = Math.Max(0, (int)(_scroll / RowH)), last = Math.Min(Items.Count - 1, (int)((_scroll + ViewH) / RowH));
            float rw = r.W - 6 - (bar ? BarW + 2 : 0);
            for (int i = first; i <= last; ++i)
            {
                UiRect row = new UiRect(r.X + 3, r.Y + 2 + i * RowH - _scroll, rw, RowH - 2);
                bool on = _sel.Contains(i);
                UiDraw.Row(c, row, i, on, i == hover);
                int col = on ? UiTheme.Gold : UiTheme.Text;
                float rightW = Right[i].Length == 0 ? 0 : 84;
                c.Text(Items[i], new UiRect(row.X + 10, row.Y, row.W - 14 - rightW, row.H), new UiTextStyle(12, col));
                if (rightW > 0) c.Text(Right[i], new UiRect(row.Right - rightW - 8, row.Y, rightW, row.H), new UiTextStyle(12, col, UiAlign.Right));
            }
            c.PopClip();
            if (bar)
            {
                float th = Math.Max(20, ViewH * ViewH / (Items.Count * RowH)), f = _scroll / MaxScroll;
                c.Fill(new UiRect(r.Right - BarW - 3, r.Y + 2, BarW, ViewH), unchecked((int)0x50000000), 3);
                c.Fill(new UiRect(r.Right - BarW - 3, r.Y + 2 + (ViewH - th) * f, BarW, th), unchecked((int)0xFF8A919C), 3);
            }
        }
    }
}
