//***************************************************************************
// UiLists.cs : 데이터가 많은 위젯 - 슬롯 격자(가방/스킬 칸), 스크롤 목록(상점/우편 목록).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Core.Ui
{
    public struct UiSlotView
    {
        public uint ItemId;         // 0 이면 빈 칸
        public uint Count;
        public int Grade;
        public bool Locked;         // 아직 열리지 않은 칸
        public bool Dimmed;         // 탭 필터에서 제외된 칸(위치는 그대로 두고 어둡게)
        public UiIconKind Icon;     // None 이면 Item
        public bool Filled { get { return ItemId != 0 || Icon == UiIconKind.Equip; } }       // 장비 칸의 ItemId 는 부위 번호(0 = 무기)라 0 이어도 찬 칸이다
    }

    public interface IUiSlotSource
    {
        int SlotCount { get; }
        UiSlotView GetSlot(int index);
        UiTooltip GetSlotTooltip(int index);
    }

    /// <summary>칸 격자. 클릭=선택, 더블클릭/우클릭=사용, 끌어 놓기=이동/교환. 끌어 놓기를 받을 칸은 Dropped 로 알린다.</summary>
    public sealed class UiSlotGrid : UiWidget, IUiDropTarget
    {
        public override bool WantsHand { get { return Enabled; } }
        public int Columns = 6;
        public bool PremiumInventory; // opt-in: only the inventory uses the new skin
        public float Cell = 48, Gap = 4;
        /// <summary>한 번에 보이는 줄 수(0 = 모두). 칸이 더 많으면 휠로 줄 단위로 넘기고 오른쪽에 가는 막대를 그린다.</summary>
        public int ViewRows;
        public IUiSlotSource Source;
        public int Selected = -1;
        public Action<int> SelectChanged;
        public Action<int> Activate;
        public Action<UiDragPayload, int> Dropped;
        public Action<UiDragPayload> DroppedOutside;
        public const float DragThreshold = 6;
        public const long DoubleClickMs = 350;
        private int _top;                                                    // 맨 위에 보이는 줄
        private int _downIdx = -1;
        private float _downX, _downY;
        private int _lastClickIdx = -1;
        private long _lastClickMs = -10000;

        public UiSlotGrid(float x, float y, int columns, IUiSlotSource source)
        {
            Columns = columns; Source = source;
            Bounds = new UiRect(x, y, 0, 0);
            Fit();
        }

        public int Rows { get { return Source == null || Columns <= 0 ? 0 : (int)((Math.Max(0, Source.SlotCount) + (long)Columns - 1) / Columns); } }

        /// <summary>칸 수에 맞춰 크기를 다시 잡는다.</summary>
        public void Fit()
        {
            int rows = VisRows;
            ClampTop();
            Bounds = new UiRect(Bounds.X, Bounds.Y, Math.Max(0, Columns * Cell + (Columns - 1) * Gap), Math.Max(0, rows * Cell + (rows - 1) * Gap));
        }

        private int VisRows { get { int r = Rows; return ViewRows > 0 && r > ViewRows ? ViewRows : r; } }
        private int MaxTop { get { return Math.Max(0, Rows - VisRows); } }
        private void ClampTop() { _top = Math.Max(0, Math.Min(MaxTop, _top)); }

        /// <summary>칸 i 가 있는 줄이 보이도록 넘긴다.</summary>
        public void EnsureVisible(int i)
        {
            if (Source == null || i < 0 || i >= Source.SlotCount || Columns <= 0) return;
            int row = i / Columns, vis = VisRows;
            if (row < _top) _top = row; else if (row >= _top + vis) _top = row - vis + 1;
            ClampTop();
        }

        public override bool OnWheel(float ax, float ay, int delta)
        {
            if (!Enabled || delta == 0 || MaxTop <= 0) return false;
            _top += delta > 0 ? -1 : 1; ClampTop();
            return true;
        }

        public override bool HitSelf { get { return true; } }

        public UiRect SlotRect(int i)
        {
            int cx = i % Columns, cy = i / Columns - _top;
            return new UiRect(AbsX + cx * (Cell + Gap), AbsY + cy * (Cell + Gap), Cell, Cell);
        }

        public int SlotAt(float ax, float ay)
        {
            if (Source == null || Columns <= 0 || Cell <= 0 || Cell + Gap <= 0) return -1;
            ClampTop();
            float lx = ax - AbsX, ly = ay - AbsY;
            if (lx < 0 || ly < 0) return -1;
            float step = Cell + Gap;
            int cx = (int)(lx / step), cy = (int)(ly / step);
            if (cx >= Columns || cy >= VisRows || lx - cx * step >= Cell || ly - cy * step >= Cell) return -1;
            int i = (cy + _top) * Columns + cx;
            return i < Source.SlotCount ? i : -1;
        }

        private long Now { get { UiManager m = Manager; return m != null ? m.Ctx.NowMs : 0; } }

        public void SelectSlot(int i)
        {
            if (i < -1 || (i >= 0 && (Source == null || i >= Source.SlotCount))) return;
            if (i == Selected) return;
            Selected = i; EnsureVisible(i);
            if (SelectChanged != null) SelectChanged(i);
        }

        public override bool OnPointerDown(float ax, float ay, int button)
        {
            if (!Enabled) return false;
            int i = SlotAt(ax, ay);
            if (i < 0) return false;
            UiSlotView v = Source.GetSlot(i);
            if (v.Locked) return true;
            if (button == 1) { SelectSlot(i); if (v.Filled && Activate != null) Activate(i); return true; }
            if (button != 0) return false;
            SelectSlot(i);
            long now = Now;
            if (v.Filled && i == _lastClickIdx && now - _lastClickMs <= DoubleClickMs && Activate != null) { _lastClickIdx = -1; Activate(i); }
            else { _lastClickIdx = i; _lastClickMs = now; }
            _downIdx = v.Filled ? i : -1; _downX = ax; _downY = ay;
            return true;
        }

        public override void OnPointerMove(float ax, float ay)
        {
            if (!Enabled || Source == null || _downIdx < 0 || _downIdx >= Source.SlotCount) { _downIdx = -1; return; }
            float dx = ax - _downX, dy = ay - _downY;
            if (dx * dx + dy * dy < DragThreshold * DragThreshold) return;
            UiManager m = Manager;
            UiSlotView v = Source.GetSlot(_downIdx);
            if (m != null && v.Filled && !v.Locked)
                m.BeginDrag(this, new UiDragPayload { Source = this, Index = _downIdx, ItemId = v.ItemId, Count = v.Count, Icon = v.Icon == UiIconKind.None ? UiIconKind.Item : v.Icon, Grade = v.Grade });
            _downIdx = -1;
        }

        public override void OnPointerUp(float ax, float ay, int button) { _downIdx = -1; }

        public bool CanDrop(UiDragPayload p, float ax, float ay)
        {
            int i = SlotAt(ax, ay);
            return Enabled && i >= 0 && !Source.GetSlot(i).Locked;
        }

        public void Drop(UiDragPayload p, float ax, float ay)
        {
            int i = SlotAt(ax, ay);
            if (Enabled && i >= 0 && !Source.GetSlot(i).Locked && Dropped != null) Dropped(p, i);
        }

        public override void OnDragEnd(UiDragPayload p, bool dropped, float ax, float ay)
        {
            if (!dropped && DroppedOutside != null) DroppedOutside(p);
        }

        public override object TooltipKey(float ax, float ay)
        {
            int i = SlotAt(ax, ay);
            return i >= 0 && Source.GetSlot(i).Filled ? (object)i : null;
        }

        public override UiTooltip BuildTooltip(object key) { return Source != null && key is int i && i >= 0 && i < Source.SlotCount ? Source.GetSlotTooltip(i) : null; }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            if (Source == null || Columns <= 0 || Cell <= 0) return;
            ClampTop();
            UiManager m = Manager;
            UiDragPayload drag = m != null ? m.Drag : null;
            int hover = IsHover(ctx) ? SlotAt(ctx.PointerX, ctx.PointerY) : -1;
            int n = Source.SlotCount;
            int from = _top * Columns, to = Math.Min(n, (_top + VisRows) * Columns);
            for (int i = from; i < to; ++i)
            {
                UiRect r = SlotRect(i);
                UiSlotView v = Source.GetSlot(i);
                UiDraw.SlotFrame(c, r, v.Filled, v.Grade);
                if (PremiumInventory)
                {
                    if (!v.Filled) c.Gradient(r.Inset(2, 2, 2, 2), unchecked((int)0xFF202D3A), UiTheme.SurfaceInset, 5);
                    c.Stroke(r.Inflate(-1), v.Filled ? UiTheme.Grade(v.Grade) : unchecked((int)0xFF77674E), v.Filled ? 1.6f : 1f, 5);
                }
                if (v.Filled)
                {
                    bool beingDragged = drag != null && drag.Source == this && drag.Index == i;
                    c.Icon(v.Icon == UiIconKind.None ? UiIconKind.Item : v.Icon, v.ItemId, r.Inset(5, 5, 5, 5), v.Grade);
                    if (v.Count > 1)
                    {
                        string s = v.Count.ToString(PremiumInventory ? "N0" : "D", CultureInfo.InvariantCulture);
                        if (PremiumInventory && s.Length > 8) s = v.Count.ToString(CultureInfo.InvariantCulture);
                        UiRect t = new UiRect(r.X, r.Bottom - 20, r.W - 4, 18);
                        if (PremiumInventory) c.Fill(new UiRect(r.X + 3, r.Bottom - 20, r.W - 6, 18), unchecked((int)0xE0101720), 3);
                        float font = UiTextMetrics.Fit(s, 14, t.W - 3, t.H);
                        c.Text(s, t.Offset(1, 1), new UiTextStyle(font, unchecked((int)0xFF000000), UiAlign.Right, true));
                        c.Text(s, t, new UiTextStyle(font, unchecked((int)0xFFFFFFFF), UiAlign.Right, true));
                    }
                    if (beingDragged) c.Fill(r, unchecked((int)0xB0000000), 5);
                }
                if (v.Locked)
                {
                    c.Fill(r, unchecked((int)0xC0000000), 5);
                    c.Line(r.X + 14, r.Y + 14, r.Right - 14, r.Bottom - 14, UiTheme.Disabled, 2);
                    c.Line(r.Right - 14, r.Y + 14, r.X + 14, r.Bottom - 14, UiTheme.Disabled, 2);
                }
                else if (v.Dimmed) c.Fill(r, unchecked((int)0x98000000), 5);
                if (i == hover && !v.Locked) c.Fill(r, UiTheme.Hover, 5);
                if (i == Selected) c.Stroke(r.Inflate(0.5f), PremiumInventory ? unchecked((int)0xFFF1D49A) : UiTheme.Select, 2.2f, 5);
                // 끌어 온 것을 놓을 수 있는 칸 표시
                if (drag != null && i == hover && !v.Locked) c.Stroke(r.Inflate(0.5f), UiTheme.Good, 2.2f, 5);
            }
            if (MaxTop > 0)                                                  // 넘길 줄이 있으면 오른쪽에 가는 막대로 위치를 보인다
            {
                UiRect ab = AbsBounds;
                float x = ab.Right + 5, th = Math.Min(ab.H, Math.Max(20, ab.H * VisRows / (float)Rows));
                c.Fill(new UiRect(x, ab.Y, 4, ab.H), UiTheme.SurfaceInset, 2);
                c.Fill(new UiRect(x, ab.Y + (ab.H - th) * _top / MaxTop, 4, th), UiTheme.SelectionGold, 2);
            }
        }
    }

    /// <summary>세로 스크롤 목록. 행 그리기는 DrawRow 가 한다. 휠, 스크롤바 끌기, 부드러운 스크롤을 지원한다.</summary>
    public sealed class UiScrollList : UiWidget
    {
        public override bool WantsHand { get { return Enabled; } }
        public float RowHeight = 40;
        public Func<int> Count;
        public Action<IUiCanvas, int, UiRect, bool, bool> DrawRow;        // (canvas, 행 번호, 영역, 선택됨, 마우스 올림)
        public int Selected = -1;
        public Action<int> SelectChanged;
        public Action<int> Activate;
        public Func<int, UiTooltip> RowTooltip;
        /// <summary>true 면 행 배경/선택/올림 표시 없이 내용만 그리고 스크롤만 한다(본문 읽기).</summary>
        public bool Plain;
        public Action<int> RowClick;                                       // Plain 목록에서 행을 눌렀을 때(선택은 하지 않는다)
        public float Scroll;                                               // 현재 위 오프셋(px)
        private float _target;
        private long _lastMs;
        private bool _thumbDrag;
        private float _thumbGrab;
        private int _lastClickRow = -1;
        private long _lastClickMs = -10000;
        public const float BarW = 8;

        public UiScrollList(UiRect bounds, float rowHeight, Func<int> count)
        {
            Bounds = bounds; RowHeight = rowHeight; Count = count;
        }

        public override bool HitSelf { get { return true; } }
        private int N { get { return Count != null ? Math.Max(0, Count()) : 0; } }
        public float MaxScroll { get { return Math.Max(0, N * RowHeight - Bounds.H); } }
        private long Now { get { UiManager m = Manager; return m != null ? m.Ctx.NowMs : 0; } }

        public void ScrollTo(float y, bool immediate = false)
        {
            _target = Math.Max(0, Math.Min(MaxScroll, y));
            if (immediate) Scroll = _target;
        }

        public void EnsureVisible(int row)
        {
            if (row < 0 || row >= N || RowHeight <= 0) return;
            float top = row * RowHeight, bot = top + RowHeight;
            if (top < _target) ScrollTo(top);
            else if (bot > _target + Bounds.H) ScrollTo(bot - Bounds.H);
        }

        public void SelectRow(int i, bool ensureVisible = true)
        {
            int n = N;
            if (i >= n) i = n - 1;
            if (i < -1) i = -1;
            if (i == Selected) return;
            Selected = i;
            if (ensureVisible) EnsureVisible(i);
            if (SelectChanged != null) SelectChanged(i);
        }

        public int RowAt(float ay)
        {
            if (RowHeight <= 0 || ay < AbsY || ay >= AbsY + Bounds.H) return -1;
            float ly = ay - AbsY + Scroll;
            if (ly < 0) return -1;
            int i = (int)(ly / RowHeight);
            return i < N ? i : -1;
        }

        private bool HasBar { get { return MaxScroll > 0; } }

        private UiRect Thumb() { return Thumb(N); }

        private UiRect Thumb(int n)
        {
            UiRect r = AbsBounds;
            float total = Math.Max(1, n * RowHeight);
            float max = Math.Max(0, total - r.H);
            float th = Math.Min(r.H, Math.Max(24, r.H * r.H / total));
            float f = max > 0 ? Math.Clamp(Scroll / max, 0f, 1f) : 0;
            return new UiRect(r.Right - BarW, r.Y + (r.H - th) * f, BarW, th);
        }

        public override bool OnPointerDown(float ax, float ay, int button)
        {
            if (!Enabled || button != 0) return false;
            UiRect r = AbsBounds;
            if (HasBar && ax >= r.Right - BarW - 2)
            {
                UiRect t = Thumb();
                if (t.Contains(ax, ay)) { _thumbDrag = true; _thumbGrab = ay - t.Y; }
                else ScrollTo(_target + (ay < t.Y ? -r.H : r.H));            // 트랙을 누르면 한 쪽씩
                return true;
            }
            if (Plain) { int pr = RowAt(ay); if (pr >= 0 && RowClick != null) RowClick(pr); return true; }
            int row = RowAt(ay);
            if (row < 0) return true;
            SelectRow(row, false);
            long now = Now;
            if (row == _lastClickRow && now - _lastClickMs <= UiSlotGrid.DoubleClickMs && Activate != null) { _lastClickRow = -1; Activate(row); }
            else { _lastClickRow = row; _lastClickMs = now; }
            return true;
        }

        public override void OnPointerMove(float ax, float ay)
        {
            if (!Enabled) { _thumbDrag = false; return; }
            if (!_thumbDrag) return;
            UiRect r = AbsBounds, t = Thumb();
            float span = r.H - t.H;
            if (span <= 0) return;
            float f = (ay - _thumbGrab - r.Y) / span;
            ScrollTo(Math.Max(0, Math.Min(1, f)) * MaxScroll, true);
        }

        public override void OnPointerUp(float ax, float ay, int button) { _thumbDrag = false; }

        public override bool OnWheel(float ax, float ay, int delta)
        {
            if (!Enabled || delta == 0 || MaxScroll <= 0) return false;
            ScrollTo(_target - delta / 120f * RowHeight * 1.5f);
            return true;
        }

        public override object TooltipKey(float ax, float ay)
        {
            if (RowTooltip == null) return null;
            int row = RowAt(ay);
            return row >= 0 && (!HasBar || ax < AbsX + Bounds.W - BarW - 2) ? (object)row : null;
        }
        public override UiTooltip BuildTooltip(object key) { return RowTooltip != null && key is int i && i >= 0 && i < N ? RowTooltip(i) : null; }

        public override void OnUpdate(UiContext ctx)
        {
            long now = ctx.NowMs;
            float max = MaxScroll;
            _target = Math.Clamp(_target, 0f, max);
            Scroll = Math.Clamp(Scroll, 0f, max);
            if (!Enabled || max <= 0) _thumbDrag = false;
            if (_thumbDrag) _target = Scroll;
            else
            {
                float dt = _lastMs == 0 ? 16 : Math.Clamp(now - _lastMs, 0L, 100L);
                float k = 1 - (float)Math.Pow(0.5, dt / 45.0);                // 반감기 45ms 의 부드러운 따라가기
                Scroll += (_target - Scroll) * k;
                if (Math.Abs(_target - Scroll) < 0.3f) Scroll = _target;
            }
            _lastMs = now;
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            int n = N;
            if (RowHeight <= 0 || r.W <= 0 || r.H <= 0) return;
            Scroll = Math.Clamp(Scroll, 0f, Math.Max(0, n * RowHeight - r.H));
            bool hasBar = n * RowHeight - Bounds.H > 0;      // N(= Count 델리게이트)을 프레임마다 한 번만 부른다
            c.PushClip(r);
            int hover = IsHover(ctx) ? RowAt(ctx.PointerY) : -1;
            if (hover >= 0 && ctx.PointerX >= r.Right - BarW - 2 && hasBar) hover = -1;
            int first = Math.Max(0, (int)(Scroll / RowHeight));
            int last = Math.Min(n - 1, (int)((Scroll + r.H) / RowHeight));
            for (int i = first; i <= last; ++i)
            {
                UiRect row = new UiRect(r.X, r.Y + i * RowHeight - Scroll, r.W - (hasBar ? BarW + 2 : 0), RowHeight - 2);
                bool sel = !Plain && i == Selected;
                if (!Plain) UiDraw.Row(c, row, i, sel, i == hover);
                if (DrawRow != null) DrawRow(c, i, row, sel, i == hover);
            }
            c.PopClip();
            if (hasBar)
            {
                c.Fill(new UiRect(r.Right - BarW, r.Y, BarW, r.H), UiTheme.SurfaceInset, 4);
                UiRect t = Thumb(n);
                c.Gradient(t, _thumbDrag ? UiTheme.Gold : UiTheme.SelectionGold, _thumbDrag ? UiTheme.BorderMetal : UiTheme.BorderMutedGold, 4);
                c.Stroke(t, unchecked((int)0x80000000), 1, 4);
            }
        }
    }
}
