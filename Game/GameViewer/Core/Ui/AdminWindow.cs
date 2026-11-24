//***************************************************************************
// AdminWindow.cs : 운영/시험용 관리 창(치트). 영웅 / 재화 / 아이템 / 판다 / 기타 탭에서 값을 고르고 [더하기/지정] 을 누르면 서버로 관리 패킷을 보낸다.
// 재화와 판다는 데이터 표(Currency, PetTier, PetLevel)에 있는 것을 모두 단추(아이콘)로 늘어놓고, 고르면 실행 단추가 켜진다.
// 서버의 AdminCommands 설정이 꺼져 있으면 서버가 Disabled 로 거절한다. 이 창은 ViewerConfig.AdminTool 이 켜져 있을 때만 독에 나온다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    /// <summary>관리 명령을 보내고 마지막 결과를 읽는 창구. 서버 연결 구현은 ServerAdminSource, 시험은 가짜를 쓴다.</summary>
    public interface IUiAdminSource
    {
        bool Send(AdminOp op, bool set, uint arg, long value);
        /// <summary>마지막 명령의 결과 글(없으면 빈 글). 실패면 Ok=false.</summary>
        string Result(out bool ok);
    }

    /// <summary>숫자 입력 칸: 값 + 증감 단추 줄. 글 입력 위젯이 없어서 단추로 값을 만든다.</summary>
    public sealed class UiNumberField : UiWidget
    {
        public long Value, Min, Max;
        public float ReserveRight;                          // 값 칸 오른쪽에 비워 둘 폭(옆에 단추를 놓을 때)
        private readonly string _title;
        private readonly Func<long, string> _fmt;

        public UiNumberField(string title, UiRect bounds, long min, long max, long value, long[] steps)
        {
            _title = title; Bounds = bounds; Min = min; Max = max; Value = Math.Max(min, Math.Min(max, value));
            _fmt = delegate (long v) { return v.ToString("N0", CultureInfo.InvariantCulture); };
            float bw = (bounds.W - 4 * (steps.Length - 1)) / steps.Length;
            for (int i = 0; i < steps.Length; ++i)
            {
                long st = steps[i];
                string t = (st > 0 ? "+" : "−") + Math.Abs(st).ToString("N0", CultureInfo.InvariantCulture);
                Add(new UiButton(t, new UiRect(i * (bw + 4), 24, bw, 24), delegate { Set(Value + st); }));
            }
        }

        public void Set(long v) { Value = Math.Max(Min, Math.Min(Max, v)); }
        public void Reset() { Set(Min < 0 ? 0 : Min); }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect o = AbsBounds;
            c.Text(_title, new UiRect(o.X, o.Y, 120, 20), new UiTextStyle(12, UiTheme.TextDim));
            UiRect box = new UiRect(o.X + 100, o.Y, o.W - 100 - ReserveRight, 20);
            c.Fill(box, unchecked((int)0xFF0A0D12), 4);
            c.Stroke(box, unchecked((int)0xFF4A5360), 1f, 4);
            c.Text(_fmt(Value), new UiRect(box.X + 6, box.Y, box.W - 12, box.H), new UiTextStyle(13, UiTheme.Gold, UiAlign.Right, true));
        }
    }

    /// <summary>고르기 상자: 닫힌 상태는 고른 항목을 보여 주고, 누르면 목록이 펼쳐진다. 목록은 창 맨 위에 그려져야 하므로 Popup 을 창의 마지막 자식으로 붙인다.</summary>
    public sealed class UiSelectBox : UiWidget
    {
        public readonly List<string> Items = new List<string>();
        public int Selected = -1;                       // 고른 항목 번호(없으면 -1)
        public Action<int> Changed;                     // 사용자가 고르면 번호와 함께 불린다
        public string Placeholder = "선택";
        public int MaxRows = 8;
        public const float RowH = 22;
        public readonly UiSelectPopup Popup;

        public UiSelectBox(UiRect bounds) { Bounds = bounds; Popup = new UiSelectPopup(this); }
        public override bool HitSelf { get { return true; } }
        public bool IsOpen { get { return Popup.Visible; } }
        public string SelectedText { get { return Selected >= 0 && Selected < Items.Count ? Items[Selected] : null; } }

        public void Open() { if (Enabled && Items.Count > 0) Popup.Show(); }
        public void Pick(int i) { if (i < 0 || i >= Items.Count) return; Selected = i; Popup.Visible = false; if (Changed != null) Changed(i); }

        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0; }
        public override void OnPointerUp(float ax, float ay, int button) { if (button == 0 && Enabled && AbsBounds.Contains(ax, ay)) { if (IsOpen) Popup.Visible = false; else Open(); } }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            bool hot = Enabled && (IsHover(ctx) || IsOpen);
            c.Fill(r, Enabled ? unchecked((int)0xFF0A0D12) : unchecked((int)0xFF14171C), 4);
            c.Stroke(r, hot ? UiTheme.Gold : unchecked((int)0xFF4A5360), 1f, 4);
            string s = SelectedText;
            c.Text(s ?? Placeholder, new UiRect(r.X + 10, r.Y, r.W - 36, r.H), new UiTextStyle(13, !Enabled ? UiTheme.TextDim : s == null ? UiTheme.TextDim : UiTheme.Gold, UiAlign.Left, s != null));
            float cx = r.Right - 16, cy = r.CenterY; int col = Enabled ? UiTheme.Gold : UiTheme.TextDim;
            c.Line(cx - 5, cy - 2, cx, cy + 3, col, 2); c.Line(cx, cy + 3, cx + 5, cy - 2, col, 2);
        }
    }

    /// <summary>UiSelectBox 의 펼친 목록. 창 전체를 덮어 목록 밖을 누르면 닫는다(그 클릭은 삼킨다). 휠과 막대로 스크롤한다.</summary>
    public sealed class UiSelectPopup : UiWidget
    {
        private readonly UiSelectBox _o;
        private float _scroll;
        private bool _drag;
        private float _grab;
        private const float BarW = 8;

        internal UiSelectPopup(UiSelectBox owner) { _o = owner; Visible = false; }
        public override bool HitSelf { get { return true; } }

        private float Total { get { return _o.Items.Count * UiSelectBox.RowH; } }
        private float ViewH { get { return Math.Min(_o.Items.Count, _o.MaxRows) * UiSelectBox.RowH; } }
        private float MaxScroll { get { return Math.Max(0, Total - ViewH); } }

        /// <summary>펼친 목록 영역(상자 아래, 창 밖으로 나가면 위).</summary>
        public UiRect ListRect
        {
            get
            {
                UiRect b = _o.AbsBounds, me = AbsBounds; float h = ViewH + 4;
                float y = b.Bottom + 2;
                if (y + h > me.Bottom - 4) y = Math.Max(me.Y + 4, b.Y - 2 - h);
                return new UiRect(b.X, y, b.W, h);
            }
        }

        public void Show()
        {
            Visible = true;
            _scroll = Math.Max(0, Math.Min(MaxScroll, (_o.Selected < 0 ? 0 : _o.Selected - _o.MaxRows / 2) * UiSelectBox.RowH));     // 고른 항목이 가운데쯤 보이게
        }

        private UiRect Thumb()
        {
            UiRect l = ListRect; float th = Math.Max(24, ViewH * ViewH / Total);
            float f = MaxScroll > 0 ? _scroll / MaxScroll : 0;
            return new UiRect(l.Right - BarW - 2, l.Y + 2 + (ViewH - th) * f, BarW, th);
        }

        private int RowAt(float ay) { float ly = ay - ListRect.Y - 2 + _scroll; return ly < 0 ? -1 : (int)(ly / UiSelectBox.RowH) < _o.Items.Count ? (int)(ly / UiSelectBox.RowH) : -1; }

        public override bool OnPointerDown(float ax, float ay, int button)
        {
            UiRect l = ListRect;
            if (button != 0 || !l.Contains(ax, ay)) { Visible = false; return true; }
            if (MaxScroll > 0 && ax >= l.Right - BarW - 4)
            {
                UiRect t = Thumb();
                if (t.Contains(ax, ay)) { _drag = true; _grab = ay - t.Y; }
                else _scroll = Math.Max(0, Math.Min(MaxScroll, _scroll + (ay < t.Y ? -ViewH : ViewH)));
                return true;
            }
            int row = RowAt(ay);
            if (row >= 0) _o.Pick(row);
            return true;
        }

        public override void OnPointerMove(float ax, float ay)
        {
            if (!_drag) return;
            UiRect l = ListRect; float th = Thumb().H, span = ViewH - th;
            if (span > 0) _scroll = Math.Max(0, Math.Min(1, (ay - _grab - l.Y - 2) / span)) * MaxScroll;
        }

        public override void OnPointerUp(float ax, float ay, int button) { _drag = false; }
        public override bool OnWheel(float ax, float ay, int delta) { _scroll = Math.Max(0, Math.Min(MaxScroll, _scroll - delta / 120f * UiSelectBox.RowH * 3)); return true; }
        public override bool OnKeyDown(int vk) { if (Visible && vk == 27) { Visible = false; return true; } return false; }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect l = ListRect;
            c.Fill(l, unchecked((int)0xFF0A0D12), 4);
            c.Stroke(l, UiTheme.Gold, 1f, 4);
            c.PushClip(new UiRect(l.X + 1, l.Y + 2, l.W - 2, l.H - 4));
            int hover = IsHover(ctx) && l.Contains(ctx.PointerX, ctx.PointerY) ? RowAt(ctx.PointerY) : -1;
            bool bar = MaxScroll > 0;
            int first = Math.Max(0, (int)(_scroll / UiSelectBox.RowH)), last = Math.Min(_o.Items.Count - 1, (int)((_scroll + ViewH) / UiSelectBox.RowH));
            for (int i = first; i <= last; ++i)
            {
                UiRect row = new UiRect(l.X + 3, l.Y + 2 + i * UiSelectBox.RowH - _scroll, l.W - 6 - (bar ? BarW + 2 : 0), UiSelectBox.RowH - 2);
                UiDraw.Row(c, row, i, i == _o.Selected, i == hover);
                c.Text(_o.Items[i], new UiRect(row.X + 10, row.Y, row.W - 14, row.H), new UiTextStyle(12, i == _o.Selected ? UiTheme.Gold : UiTheme.Text));
            }
            c.PopClip();
            if (bar)
            {
                c.Fill(new UiRect(l.Right - BarW - 2, l.Y + 2, BarW, ViewH), unchecked((int)0x50000000), 4);
                UiRect th = Thumb();
                c.Gradient(th, _drag ? UiTheme.Gold : unchecked((int)0xFFB4BAC4), _drag ? unchecked((int)0xFFB08A30) : unchecked((int)0xFF6A717C), 4);
            }
        }
    }

    /// <summary>관리 창이 늘어놓을 재화/판다 목록. 데이터 표에서 만들고, 표가 없으면 기본값(재화 3종, 판다 5단계, 레벨 30)을 쓴다.</summary>
    public sealed class AdminCatalog
    {
        public sealed class Entry { public uint Id; public string Name = ""; }
        public readonly List<Entry> Currencies = new List<Entry>();
        public readonly List<Entry> PetTiers = new List<Entry>();
        public uint HeroMaxLevel = 50;
        public readonly List<uint> HeroExpToNext = new List<uint>();     // 레벨별 다음 레벨까지 필요 경험치(없으면 비어 있음)

        public uint PetMaxLevel = 30;
        public readonly List<uint> PetExpToNext = new List<uint>();      // 판다 레벨별 다음 레벨까지 필요 경험치(없으면 비어 있음)

        private static long Start(List<uint> t, uint level)
        {
            if (level < 1 || t.Count == 0 || t.Count < level - 1) return -1;
            long s = 0; for (int i = 0; i < level - 1; ++i) s += t[i];
            return s;
        }
        private static long Need(List<uint> t, uint level) { return level >= 1 && level <= t.Count ? t[(int)level - 1] : -1; }

        /// <summary>그 레벨에 막 올랐을 때의 누적 경험치(앞 레벨들의 ExpToNext 합). 표가 없으면 -1.</summary>
        public long StartExp(uint level) { return Start(HeroExpToNext, level); }
        public long ExpToNext(uint level) { return Need(HeroExpToNext, level); }
        /// <summary>판다 레벨의 시작 누적 경험치 / 다음 레벨까지 필요량(표가 없으면 -1).</summary>
        public long PetStartExp(uint level) { return Start(PetExpToNext, level); }
        public long PetExpToNextOf(uint level) { return Need(PetExpToNext, level); }

        public static AdminCatalog Default()
        {
            AdminCatalog c = new AdminCatalog();
            c.Currencies.Add(new Entry { Id = 1, Name = "골드" }); c.Currencies.Add(new Entry { Id = 2, Name = "블루 다이아" }); c.Currencies.Add(new Entry { Id = 3, Name = "레드 다이아" });
            string[] pets = { "아기 판다", "갈색 판다", "푸른 판다", "분홍 판다", "황금 판다" };
            for (int i = 0; i < pets.Length; ++i) c.PetTiers.Add(new Entry { Id = (uint)(i + 1), Name = pets[i] });
            return c;
        }

        public static AdminCatalog From(GameData d)
        {
            AdminCatalog c = Default();
            if (d == null) return c;
            if (d.Currencies.Count > 0) { c.Currencies.Clear(); foreach (CurrencyRow r in d.Currencies.Values) c.Currencies.Add(new Entry { Id = r.Id, Name = r.Name }); }
            if (d.PetTiers.Count > 0) { c.PetTiers.Clear(); foreach (PetTierRow r in d.PetTiers.Values) c.PetTiers.Add(new Entry { Id = r.Tier, Name = r.Name }); }
            if (d.HeroMaxLevel > 0) c.HeroMaxLevel = d.HeroMaxLevel;
            c.HeroExpToNext.AddRange(d.HeroExpToNext);
            if (d.PetMaxLevel > 0) c.PetMaxLevel = d.PetMaxLevel;
            c.PetExpToNext.AddRange(d.PetExpToNext);
            return c;
        }
    }

    /// <summary>고르는 타일: 아이콘(선택) + 글. Selected 면 금테로 강조한다. 재화/판다 단계/레벨 고르기에 쓴다.</summary>
    public sealed class UiChoiceTile : UiWidget
    {
        public string Text;
        public Action Click;
        public bool Selected;
        public UiIconKind Icon = UiIconKind.None;
        public uint IconId;
        public int FontSize = 12;

        public UiChoiceTile(string text, UiRect bounds, Action click) { Text = text; Bounds = bounds; Click = click; }
        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0; }
        public override void OnPointerUp(float ax, float ay, int button) { if (button == 0 && Enabled && AbsBounds.Contains(ax, ay) && Click != null) Click(); }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            bool hover = IsHover(ctx) && Enabled;
            int top = !Enabled ? unchecked((int)0xFF262B32) : Selected ? unchecked((int)0xFF5A4A24) : hover ? unchecked((int)0xFF454F5C) : unchecked((int)0xFF2E3640);
            int bot = !Enabled ? unchecked((int)0xFF1A1E23) : Selected ? unchecked((int)0xFF2C2410) : unchecked((int)0xFF1C2128);
            c.Fill(r.Offset(0, 1), unchecked((int)0x60000000), 5);
            c.Gradient(r, top, bot, 5);
            c.Gradient(new UiRect(r.X + 1, r.Y + 1, r.W - 2, r.H * 0.4f), unchecked((int)0x28FFFFFF), unchecked((int)0x04FFFFFF), 4);
            c.Stroke(r, !Enabled ? unchecked((int)0xFF3A3F46) : Selected ? UiTheme.Gold : unchecked((int)0xFF68727E), Selected ? 2f : 1.2f, 5);
            UiTextStyle ts = new UiTextStyle(FontSize, !Enabled ? UiTheme.Disabled : Selected ? UiTheme.Gold : UiTheme.Text, UiAlign.Center, Selected);
            if (Icon != UiIconKind.None)
            {
                float sz = Math.Min(r.W - 12f, r.H - 22f);
                c.Icon(Icon, IconId, new UiRect(r.X + (r.W - sz) / 2f, r.Y + 4f, sz, sz), 0);
                c.Text(Text, new UiRect(r.X + 2, r.Bottom - 18, r.W - 4, 16), ts);
            }
            else c.Text(Text, r, ts);
        }
    }

    public sealed class AdminWindow : UiWindow
    {
        public const string WindowId = "admin";
        private const long MaxAmount = 2000000000L;
        private static readonly string[] TabNames = { "영웅", "재화", "아이템", "판다", "기타" };
        private readonly IUiAdminSource _src;
        private readonly AdminCatalog _cat;
        private readonly UiPanel[] _pages = new UiPanel[TabNames.Length];
        private readonly UiTabBar _tabs;
        private readonly UiNumberField _amount, _itemId;
        private readonly List<UiChoiceTile> _curTiles = new List<UiChoiceTile>(), _tierTiles = new List<UiChoiceTile>();
        private readonly List<UiButton> _curActions = new List<UiButton>();
        private UiButton _petGive, _apply;
        private UiChoiceTile _petModeLevel, _petModeExp;
        private UiSelectBox _petSelect;
        private int _petSel = 1;                          // 판다 모드: 1 레벨 지정(레벨+경험치를 함께), 2 경험치 더하기/줄이기
        private UiChoiceTile _heroLevel, _heroExp;
        private UiSelectBox _heroSelect;
        private uint _heroLevelSel;                       // 고른 영웅 레벨(0 이면 없음)
        private int _heroSel = 1;                         // 영웅 모드: 1 레벨 지정(레벨+경험치를 함께), 2 경험치 더하기/줄이기
        private AdminCatalog.Entry _curSel, _tierSel;     // 고른 재화/판다 단계(없으면 null)
        private uint _petLevelSel;                        // 고른 판다 레벨(0 이면 없음)
        private string _note = "";

        public AdminWindow(IUiAdminSource source, AdminCatalog catalog = null) : base(WindowId, "관리 도구", UiWindowSize.DialogW, 510)
        {
            _src = source;
            _cat = catalog ?? AdminCatalog.Default();
            _tabs = Add(new UiTabBar(TabNames, new UiRect(16, 38, 408, 28), delegate (int i) { ShowPage(i); }));
            for (int i = 0; i < _pages.Length; ++i)
            {
                _pages[i] = Add(new UiPanel(new UiRect(16, 76, 408, 250)) { Fill = 0, Border = 0 });
                _pages[i].Visible = i == 0;
            }
            _amount = Add(new UiNumberField("값 / 수량", new UiRect(16, 334, 408, 52), 0, 2000000000L, 100, new long[] { -1000, -100, -10, 10, 100, 1000, 10000 }));
            Add(new UiButton("0", new UiRect(388, 390, 36, 22), delegate { _amount.Reset(); }));
            Add(new UiLabel("더하기는 값을 더하고, 지정은 그 값으로 맞춥니다. 빼기는 값만큼 줄입니다.", new UiRect(16, 390, 366, 22), new UiTextStyle(11, UiTheme.TextDim)));

            // 영웅: 모드(레벨 지정 / 경험치)를 고르고, 레벨 지정은 고르기 상자에서 레벨을 고르면 값/수량에 그 레벨의 시작 경험치가 들어간다. 적용은 값/수량 옆 단추
            UiPanel p = _pages[0];
            p.Add(new UiLabel("고칠 것을 고르세요.", new UiRect(0, 0, 408, 18), new UiTextStyle(12, UiTheme.TextDim)));
            _heroLevel = new UiChoiceTile("레벨 지정", new UiRect(0, 22, 200, 30), null) { FontSize = 12 };
            _heroExp = new UiChoiceTile("경험치", new UiRect(208, 22, 200, 30), null) { FontSize = 12 };
            _heroLevel.Click = delegate { SetHeroMode(1); };
            _heroExp.Click = delegate { SetHeroMode(2); };
            p.Add(_heroLevel); p.Add(_heroExp);
            p.Add(new UiLabel("레벨", new UiRect(0, 66, 60, 28), new UiTextStyle(12, UiTheme.TextDim)));
            _heroSelect = new UiSelectBox(new UiRect(60, 64, 348, 28)) { Placeholder = "레벨을 고르세요" };
            for (uint lv = 1; lv <= _cat.HeroMaxLevel; ++lv) _heroSelect.Items.Add("레벨 " + lv + (_cat.StartExp(lv) >= 0 ? "     시작 경험치 " + _cat.StartExp(lv).ToString("N0", CultureInfo.InvariantCulture) : ""));
            _heroSelect.Changed = delegate (int i) { _heroLevelSel = (uint)i + 1; long s = _cat.StartExp(_heroLevelSel); _amount.Set(s < 0 ? 0 : s); RefreshHero(); };
            p.Add(_heroSelect);
            p.Add(new UiLabel("", new UiRect(0, 104, 408, 64), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return HeroLine(); } });
            _apply = new UiButton("적용", new UiRect(16 + 408 - 92, 333, 92, 22), delegate { if (_pages[3].Visible) ApplyPet(); else ApplyHero(); }) { Style = UiButtonStyle.Primary };
            Add(_apply);
            SetHeroMode(1);

            // 재화: 있는 재화를 모두 단추로 늘어놓고, 하나를 고르면 아래 실행 단추가 켜진다
            p = _pages[1];
            p.Add(new UiLabel("재화를 고르세요.", new UiRect(0, 0, 408, 18), new UiTextStyle(12, UiTheme.TextDim)));
            float cw = (408f - 18f) / 4f;
            for (int i = 0; i < _cat.Currencies.Count && i < 12; ++i)
            {
                AdminCatalog.Entry e = _cat.Currencies[i];
                UiChoiceTile t = new UiChoiceTile(e.Name, new UiRect((i % 4) * (cw + 6f), 22f + (i / 4) * 62f, cw, 56f), null) { Icon = UiIconKind.Currency, IconId = e.Id };
                t.Click = delegate { _curSel = e; Choose(_curTiles, t); SetEnabled(_curActions, true); };
                p.Add(t); _curTiles.Add(t);
            }
            p.Add(new UiLabel("", new UiRect(0, 186, 408, 18), new UiTextStyle(12, UiTheme.Gold)) { TextFn = delegate { return _curSel == null ? "재화를 고르면 아래 단추가 켜집니다." : "선택: " + _curSel.Name; } });
            _curActions.Add(p.Add(new UiButton("더하기", new UiRect(0, 210, 126, 32), delegate { if (_curSel != null) Run(AdminOp.Currency, false, _curSel.Id, _amount.Value, "재화 " + _curSel.Name + " +" + _amount.Value); })));
            _curActions.Add(p.Add(new UiButton("빼기", new UiRect(141, 210, 126, 32), delegate { if (_curSel != null) Run(AdminOp.Currency, false, _curSel.Id, -_amount.Value, "재화 " + _curSel.Name + " -" + _amount.Value); })));
            _curActions.Add(p.Add(new UiButton("지정", new UiRect(282, 210, 126, 32), delegate { if (_curSel != null) Run(AdminOp.Currency, true, _curSel.Id, _amount.Value, "재화 " + _curSel.Name + " =" + _amount.Value); })));
            SetEnabled(_curActions, false);

            // 아이템: ID 는 단추로 만든다
            p = _pages[2];
            _itemId = p.Add(new UiNumberField("아이템 ID", new UiRect(0, 0, 408, 52), 1, 999999, 1001, new long[] { -1000, -100, -10, -1, 1, 10, 100, 1000 }));
            p.Add(new UiButton("지급(수량)", new UiRect(0, 62, 126, 32), delegate { Run(AdminOp.Item, false, (uint)_itemId.Value, _amount.Value, "아이템 " + _itemId.Value + " 지급 x" + _amount.Value); }));
            p.Add(new UiButton("회수(수량)", new UiRect(141, 62, 126, 32), delegate { Run(AdminOp.Item, false, (uint)_itemId.Value, -_amount.Value, "아이템 " + _itemId.Value + " 회수 x" + _amount.Value); }));
            p.Add(new UiButton("수량 지정", new UiRect(282, 62, 126, 32), delegate { Run(AdminOp.Item, true, (uint)_itemId.Value, _amount.Value, "아이템 " + _itemId.Value + " =" + _amount.Value); }));

            // 판다: 단계를 아이콘으로 고르고, 모드(레벨 지정 / 경험치)는 영웅 탭과 같다. 레벨 지정은 고르기 상자(1~최대)에서 레벨을 고르면 값/수량에 시작 경험치가 들어가고 값/수량 옆 [적용]이 레벨과 경험치를 함께 지정한다
            p = _pages[3];
            int n = Math.Min(_cat.PetTiers.Count, 8);
            float tw = n > 0 ? (408f - (n - 1) * 6f) / n : 70f;
            for (int i = 0; i < n; ++i)
            {
                AdminCatalog.Entry e = _cat.PetTiers[i];
                UiChoiceTile t = new UiChoiceTile(e.Name, new UiRect(i * (tw + 6f), 0, tw, 66), null) { Icon = UiIconKind.Pet, IconId = e.Id };
                t.Click = delegate { _tierSel = e; Choose(_tierTiles, t); RefreshPet(); };
                p.Add(t); _tierTiles.Add(t);
            }
            _petModeLevel = new UiChoiceTile("레벨 지정", new UiRect(0, 72, 200, 28), null) { FontSize = 12 };
            _petModeExp = new UiChoiceTile("경험치", new UiRect(208, 72, 200, 28), null) { FontSize = 12 };
            _petModeLevel.Click = delegate { SetPetMode(1); };
            _petModeExp.Click = delegate { SetPetMode(2); };
            p.Add(_petModeLevel); p.Add(_petModeExp);
            p.Add(new UiLabel("레벨", new UiRect(0, 108, 60, 28), new UiTextStyle(12, UiTheme.TextDim)));
            _petSelect = new UiSelectBox(new UiRect(60, 106, 348, 28)) { Placeholder = "레벨을 고르세요" };
            for (uint lv = 1; lv <= _cat.PetMaxLevel; ++lv) _petSelect.Items.Add("레벨 " + lv + (_cat.PetStartExp(lv) >= 0 ? "     시작 경험치 " + _cat.PetStartExp(lv).ToString("N0", CultureInfo.InvariantCulture) : ""));
            _petSelect.Changed = delegate (int i) { _petLevelSel = (uint)i + 1; long s = _cat.PetStartExp(_petLevelSel); _amount.Set(s < 0 ? 0 : s); RefreshPet(); };
            p.Add(_petSelect);
            p.Add(new UiLabel("", new UiRect(0, 142, 408, 64), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return PetLine(); } });
            _petGive = p.Add(new UiButton("지급", new UiRect(0, 210, 126, 32), delegate { if (_tierSel != null) Run(AdminOp.PetGive, false, _tierSel.Id, 0, "판다 " + _tierSel.Name + " 지급"); }));
            RefreshPet();

            // 기타
            p = _pages[4];
            p.Add(new UiLabel("오늘 상점 일일 구매 횟수를 모두 되돌립니다.", new UiRect(0, 4, 408, 22), new UiTextStyle(12, UiTheme.TextDim)));
            p.Add(new UiButton("상점 구매 초기화", new UiRect(0, 34, 160, 32), delegate { Run(AdminOp.ShopReset, true, 0, 0, "상점 구매 횟수 초기화"); }));

            Add(new UiLabel("", new UiRect(16, 418, 408, 40), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return Status(); } });
            Add(new UiButton("닫기", new UiRect(170, 466, 100, 30), Close));
            _heroSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            _petSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            Add(_petSelect.Popup);
            Add(_heroSelect.Popup);                       // 목록이 다른 위젯 위에 그려지고 클릭을 먼저 받도록 창의 마지막 자식으로 둔다
        }

        public UiTabBar Tabs { get { return _tabs; } }
        public UiNumberField Amount { get { return _amount; } }
        public UiNumberField ItemId { get { return _itemId; } }
        /// <summary>고른 재화 ID(없으면 0).</summary>
        public uint SelectedCurrency { get { return _curSel == null ? 0u : _curSel.Id; } }
        /// <summary>고른 판다 단계(없으면 0).</summary>
        public uint SelectedTier { get { return _tierSel == null ? 0u : _tierSel.Id; } }
        /// <summary>고른 판다 레벨(없으면 0).</summary>
        public uint SelectedLevel { get { return _petLevelSel; } }
        /// <summary>판다 모드: 1 레벨 지정(레벨+경험치), 2 경험치 더하기/줄이기.</summary>
        public int PetKind { get { return _petSel; } }
        public UiSelectBox PetLevelSelect { get { return _petSelect; } }
        public string Note { get { return _note; } }
        /// <summary>고른 영웅 레벨(없으면 0).</summary>
        public uint HeroLevelSel { get { return _heroLevelSel; } }
        /// <summary>영웅 모드: 1 레벨 지정(레벨+경험치), 2 경험치 더하기/줄이기.</summary>
        public int HeroKind { get { return _heroSel; } }
        public UiSelectBox LevelSelect { get { return _heroSelect; } }
        public UiButton ApplyButton { get { return _apply; } }

        private void ShowPage(int i)
        {
            for (int k = 0; k < _pages.Length; ++k) _pages[k].Visible = k == i;
            _heroSelect.Popup.Visible = false; _petSelect.Popup.Visible = false;
            ApplyAmountRules();
        }

        private static void Choose(List<UiChoiceTile> group, UiChoiceTile on) { foreach (UiChoiceTile t in group) t.Selected = t == on; }
        private static void SetEnabled(List<UiButton> bs, bool on) { foreach (UiButton b in bs) b.Enabled = on; }

        private bool OnHeroPage { get { return _pages[0].Visible; } }

        /// <summary>값/수량 칸의 규칙: 영웅/판다 탭에서만 적용 단추가 옆에 서고, 그 탭의 경험치 모드에서만 음수(줄이기)를 허용한다. 다른 탭은 0 이상.</summary>
        private void ApplyAmountRules()
        {
            bool hero = OnHeroPage, pet = _pages[3].Visible;
            _amount.ReserveRight = hero || pet ? 100 : 0;
            _amount.Min = (hero && _heroSel == 2) || (pet && _petSel == 2) ? -MaxAmount : 0;
            _amount.Set(_amount.Value);
            _apply.Visible = hero || pet;
            RefreshApply();
        }

        /// <summary>[적용] 이 켜지는 조건: 영웅은 경험치 모드거나 레벨을 골랐을 때, 판다는 단계를 고르고 경험치 모드거나 레벨을 골랐을 때.</summary>
        private void RefreshApply()
        {
            if (_pages[3].Visible) _apply.Enabled = _tierSel != null && (_petSel == 2 || _petLevelSel != 0);
            else _apply.Enabled = _heroSel == 2 || _heroLevelSel != 0;
        }

        private void SetHeroMode(int mode)
        {
            _heroSel = mode;
            _heroSelect.Popup.Visible = false;
            ApplyAmountRules();
            if (mode == 1) { long s = _heroLevelSel == 0 ? 0 : _cat.StartExp(_heroLevelSel); _amount.Set(s < 0 ? 0 : s); }
            else _amount.Set(100);
            RefreshHero();
        }

        private void RefreshHero()
        {
            _heroLevel.Selected = _heroSel == 1; _heroExp.Selected = _heroSel == 2;
            _heroSelect.Enabled = _heroSel == 1;
            _heroSelect.Selected = _heroLevelSel == 0 ? -1 : (int)_heroLevelSel - 1;
            RefreshApply();
        }

        /// <summary>레벨 모드에서 지금 값/수량이 가리키는, 그 레벨 안의 경험치(시작 경험치를 뺀 값, 0 ~ 필요량-1).</summary>
        private uint InLevelExp()
        {
            long s = _cat.StartExp(_heroLevelSel), n = _cat.ExpToNext(_heroLevelSel);
            long e = s < 0 ? _amount.Value : _amount.Value - s;
            long hi = n > 0 ? n - 1 : 0;
            return (uint)Math.Max(0, Math.Min(hi, e));
        }

        private string HeroLine()
        {
            if (_heroSel == 2) return "경험치: 값/수량을 지금 경험치에 더합니다. −버튼으로 음수를 만들면 줄입니다(지금 레벨 안에서 0 까지만, 레벨은 그대로).";
            if (_heroLevelSel == 0) return "레벨을 고르면 값/수량에 그 레벨의 시작 경험치가 들어갑니다.";
            long s = _cat.StartExp(_heroLevelSel), n = _cat.ExpToNext(_heroLevelSel);
            string r = "레벨 " + _heroLevelSel + (s >= 0 ? " 시작 경험치 " + s.ToString("N0", CultureInfo.InvariantCulture) + (n > 0 ? " (다음 레벨까지 " + n.ToString("N0", CultureInfo.InvariantCulture) + ")" : " (최대 레벨)") : "");
            return r + "\n적용하면 레벨 " + _heroLevelSel + ", 그 레벨 안 경험치 " + InLevelExp().ToString("N0", CultureInfo.InvariantCulture) + " 로 맞춥니다.";
        }

        private void ApplyHero()
        {
            if (_heroSel == 1 && _heroLevelSel != 0)
            {
                uint exp = InLevelExp();
                Run(AdminOp.HeroLevel, true, exp, _heroLevelSel, "영웅 레벨 =" + _heroLevelSel + ", 경험치 =" + exp);
            }
            else if (_heroSel == 2)
            {
                if (_amount.Value == 0) { _note = "경험치 값이 0 입니다."; return; }
                Run(AdminOp.HeroExp, false, 0, _amount.Value, "영웅 경험치 " + (_amount.Value > 0 ? "+" : "−") + Math.Abs(_amount.Value).ToString("N0", CultureInfo.InvariantCulture));
            }
        }

        private void SetPetMode(int mode)
        {
            _petSel = mode;
            _petSelect.Popup.Visible = false;
            ApplyAmountRules();
            if (mode == 1) { long s = _petLevelSel == 0 ? 0 : _cat.PetStartExp(_petLevelSel); _amount.Set(s < 0 ? 0 : s); }
            else _amount.Set(100);
            RefreshPet();
        }

        private void RefreshPet()
        {
            _petGive.Enabled = _tierSel != null;
            _petModeLevel.Selected = _petSel == 1; _petModeExp.Selected = _petSel == 2;
            _petSelect.Enabled = _petSel == 1;
            _petSelect.Selected = _petLevelSel == 0 ? -1 : (int)_petLevelSel - 1;
            RefreshApply();
        }

        /// <summary>판다 레벨 모드에서 지금 값/수량이 가리키는, 그 레벨 안의 경험치(시작 경험치를 뺀 값, 0 ~ 필요량-1).</summary>
        private uint PetInLevelExp()
        {
            long s = _cat.PetStartExp(_petLevelSel), n = _cat.PetExpToNextOf(_petLevelSel);
            long e = s < 0 ? _amount.Value : _amount.Value - s;
            long hi = n > 0 ? n - 1 : 0;
            return (uint)Math.Max(0, Math.Min(hi, e));
        }

        private string PetLine()
        {
            if (_tierSel == null) return "판다 단계를 고르세요. 고른 뒤 레벨 지정이나 경험치를 [적용]합니다.";
            if (_petSel == 2) return "선택: " + _tierSel.Name + "\n경험치: 값/수량을 지금 경험치에 더합니다. −버튼으로 음수를 만들면 줄입니다(지금 레벨 안에서 0 까지만, 레벨은 그대로).";
            if (_petLevelSel == 0) return "선택: " + _tierSel.Name + "\n레벨을 고르면 값/수량에 그 레벨의 시작 경험치가 들어갑니다.";
            long s = _cat.PetStartExp(_petLevelSel), n = _cat.PetExpToNextOf(_petLevelSel);
            string r = "선택: " + _tierSel.Name + "   레벨 " + _petLevelSel + (s >= 0 ? "   시작 경험치 " + s.ToString("N0", CultureInfo.InvariantCulture) + (n > 0 ? " (다음 레벨까지 " + n.ToString("N0", CultureInfo.InvariantCulture) + ")" : " (최대 레벨)") : "");
            return r + "\n적용하면 레벨 " + _petLevelSel + ", 그 레벨 안 경험치 " + PetInLevelExp().ToString("N0", CultureInfo.InvariantCulture) + " 로 맞춥니다.";
        }

        private void ApplyPet()
        {
            if (_tierSel == null) return;
            if (_petSel == 1 && _petLevelSel != 0)
            {
                uint exp = PetInLevelExp();
                Run(AdminOp.PetLevel, true, _tierSel.Id, (long)_petLevelSel | ((long)exp << 16), "판다 " + _tierSel.Name + " 레벨 =" + _petLevelSel + ", 경험치 =" + exp);
            }
            else if (_petSel == 2)
            {
                if (_amount.Value == 0) { _note = "경험치 값이 0 입니다."; return; }
                Run(AdminOp.PetExp, false, _tierSel.Id, _amount.Value, "판다 " + _tierSel.Name + " 경험치 " + (_amount.Value > 0 ? "+" : "−") + Math.Abs(_amount.Value).ToString("N0", CultureInfo.InvariantCulture));
            }
        }

        private void Run(AdminOp op, bool set, uint arg, long value, string note)
        {
            _note = _src.Send(op, set, arg, value) ? note + " 요청…" : "서버에 접속한 상태에서만 쓸 수 있습니다.";
        }

        private string Status()
        {
            bool ok; string r = _src.Result(out ok);
            if (r.Length == 0) return _note;
            return (_note.Length > 0 ? _note + "\n" : "") + r;
        }
    }
}
