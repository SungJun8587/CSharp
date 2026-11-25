//***************************************************************************
// AdminWindow.cs : 운영/시험용 관리 창(치트). 영웅 / 재화 / 아이템 / 판다 / 기타 탭에서 값을 고르고 [더하기/지정] 을 누르면 서버로 관리 패킷을 보낸다.
// 재화와 아이템 탭은 값/수량 칸 오른쪽의 [더하기] [지정] 으로 실행한다: 더하기는 지금 값에 더하고(음수면 뺀다), 지정은 칸의 값으로 바로 맞춘다.
// 아이템 탭은 분류(전체/장비/소모품/재료/기타) 단추로 목록을 좁히고, 고르기 상자에서 아이템을 고른다(목록에 없는 ID 는 ID 칸으로 직접 만든다).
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
        /// <summary>우편 보내기(본인에게). 보낼 수 없으면(접속 중이 아님) false. 결과는 Result 가 알려 준다.</summary>
        bool SendMail(MailKind kind, byte days, string title, string body, IList<KeyValuePair<uint, uint>> rewards);
    }

    /// <summary>
    /// 숫자 입력 칸: 값 + 증감 단추 줄. 값 칸을 누르면 키보드로 직접 입력할 수 있다(숫자, 지우기, Enter/Tab 확정, Esc 취소, 음수가 허용되면 − 키).
    /// 글 입력 위젯이 없어서 키를 직접 받는다: 입력하는 동안은 모든 키를 이 칸이 삼켜서 게임 단축키(스킬 숫자 키 등)가 나가지 않는다.
    /// 처음 누르면 칸 전체가 선택된 상태라 첫 숫자가 기존 값을 대신한다. 입력한 값은 곧바로 Value 에 반영(범위는 Min~Max 로 맞춤)되어 [추가] 같은 단추가 바로 쓴다.
    /// 칸 밖을 누르거나(창 안 다른 위젯, 게임 화면) 증감 단추를 누르면 입력이 끝난다.
    /// </summary>
    public sealed class UiNumberField : UiWidget
    {
        public long Value, Min, Max;
        public float ReserveRight;                          // 값 칸 오른쪽에 비워 둘 폭(옆에 단추를 놓을 때)
        public const int MaxDigits = 10;
        private readonly string _title;
        private readonly Func<long, string> _fmt;
        private bool _edit, _fresh;                         // 입력 중인가 / 칸 전체가 선택된 상태인가(첫 숫자가 값을 대신한다)
        private string _buf = "";                           // 입력 중인 글(부호와 숫자만, 쉼표 없음)
        private long _before;                               // 입력을 시작할 때의 값(Esc 로 되돌린다)
        private long _now;                                  // 마지막으로 본 시각(커서 깜박임)
        private int _seenBlur;
        private static int _blurSeq;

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

        /// <summary>값을 바꾼다. 입력 중이었다면 입력은 끝난다(증감 단추나 다른 코드가 값을 정하는 경우).</summary>
        public void Set(long v) { _edit = false; Value = Math.Max(Min, Math.Min(Max, v)); }
        public void Reset() { Set(Min < 0 ? 0 : Min); }

        public string TitleOf { get { return _title; } }

        /// <summary>키보드로 입력하는 중인가.</summary>
        public bool Editing { get { return _edit; } }

        /// <summary>모든 숫자 칸의 입력을 끝낸다(게임 화면을 눌렀을 때 호출 - 창 안 클릭은 칸이 스스로 안다).</summary>
        public static void BlurAll() { ++_blurSeq; }

        private UiRect Box { get { UiRect o = AbsBounds; return new UiRect(o.X + 100, o.Y, o.W - 100 - ReserveRight, 20); } }

        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0 && Enabled && Box.Contains(ax, ay); }
        public override void OnPointerUp(float ax, float ay, int button) { if (button == 0 && Enabled && Box.Contains(ax, ay) && !_edit) BeginEdit(); }

        /// <summary>입력을 시작한다: 칸 전체가 선택된 상태에서 첫 숫자가 값을 대신한다.</summary>
        public void BeginEdit()
        {
            _edit = true; _fresh = true; _before = Value; _buf = Value.ToString(CultureInfo.InvariantCulture); _seenBlur = _blurSeq;
        }

        /// <summary>입력을 끝낸다. commit 이 아니면 시작할 때의 값으로 되돌린다.</summary>
        public void EndEdit(bool commit)
        {
            if (!_edit) return;
            _edit = false;
            if (!commit) Value = _before;
        }

        public override void OnUpdate(UiContext ctx)
        {
            _now = ctx.NowMs;
            if (!_edit) return;
            if (_blurSeq != _seenBlur || (ctx.Pressed != null && ctx.Pressed != this)) EndEdit(true);        // 칸 밖을 눌렀다
        }

        public override bool OnKeyDown(int vk)
        {
            if (!_edit) return false;
            if ((vk >= 48 && vk <= 57) || (vk >= 96 && vk <= 105))
            {
                if (_fresh) { _buf = ""; _fresh = false; }
                if (_buf == "0" || _buf == "-0") _buf = _buf.Substring(0, _buf.Length - 1);               // 앞의 0 을 없앤다
                if (Digits(_buf) < MaxDigits) _buf += (char)('0' + (vk >= 96 ? vk - 96 : vk - 48));
                Apply();
            }
            else if (vk == 8) { if (_fresh) { _buf = ""; _fresh = false; } else if (_buf.Length > 0) _buf = _buf.Substring(0, _buf.Length - 1); Apply(); }
            else if (vk == 46) { _buf = ""; _fresh = false; Apply(); }
            else if ((vk == 189 || vk == 109) && Min < 0)
            {
                if (_fresh) { _buf = ""; _fresh = false; }
                _buf = _buf.StartsWith("-") ? _buf.Substring(1) : "-" + _buf;
                Apply();
            }
            else if (vk == 13 || vk == 9) EndEdit(true);
            else if (vk == 27) EndEdit(false);
            return true;                                                                                 // 입력 중에는 다른 키가 게임으로 새지 않게 모두 삼킨다
        }

        private static int Digits(string s) { int n = 0; for (int i = 0; i < s.Length; ++i) if (s[i] >= '0' && s[i] <= '9') ++n; return n; }

        /// <summary>입력한 글을 값에 곧바로 반영한다(범위 밖이면 Min~Max 로 맞춤. 글이 비었거나 부호뿐이면 0).</summary>
        private void Apply()
        {
            long v = 0;
            string d = _buf.StartsWith("-") ? _buf.Substring(1) : _buf;
            if (d.Length > 0) long.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out v);
            if (_buf.StartsWith("-")) v = -v;
            Value = Math.Max(Min, Math.Min(Max, v));
        }

        /// <summary>입력 중에 보이는 글: 쉼표를 넣은 숫자(부호만 있으면 "−").</summary>
        public string EditText
        {
            get
            {
                bool neg = _buf.StartsWith("-");
                string d = neg ? _buf.Substring(1) : _buf;
                long v = 0;
                if (d.Length > 0) long.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out v);
                string s = d.Length == 0 ? "" : v.ToString("N0", CultureInfo.InvariantCulture);
                return (neg ? "-" : "") + s;
            }
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect o = AbsBounds, box = Box;
            c.Text(_title, new UiRect(o.X, o.Y, 120, 20), new UiTextStyle(12, UiTheme.TextDim));
            c.Fill(box, _edit ? unchecked((int)0xFF10151C) : unchecked((int)0xFF0A0D12), 4);
            c.Stroke(box, _edit ? UiTheme.Gold : (IsHover(ctx) ? unchecked((int)0xFF7C8796) : unchecked((int)0xFF4A5360)), 1f, 4);
            UiTextStyle st = new UiTextStyle(13, UiTheme.Gold, UiAlign.Right, true);
            if (!_edit)
            {
                if (IsHover(ctx)) c.Text("클릭해서 직접 입력", new UiRect(box.X + 8, box.Y, box.W * 0.5f, box.H), new UiTextStyle(11, UiTheme.TextDim));
                c.Text(_fmt(Value), new UiRect(box.X + 6, box.Y, box.W - 12, box.H), st);
                return;
            }
            string s = EditText;
            if (_fresh)                                                                                   // 칸 전체 선택: 글 뒤에 밝은 띠
            {
                float w, h; c.Measure(s, st, box.W, out w, out h);
                c.Fill(new UiRect(box.Right - 6 - w - 2, box.Y + 2, w + 4, box.H - 4), unchecked((int)0x55E8C060), 2);
            }
            c.Text(s, new UiRect(box.X + 6, box.Y, box.W - 12, box.H), st);
            if (!_fresh && ((_now / 500) & 1) == 0) c.Line(box.Right - 5, box.Y + 4, box.Right - 5, box.Bottom - 4, UiTheme.Gold, 1.5f);       // 깜박이는 커서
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
        public sealed class ItemEntry { public uint Id; public string Name = ""; public ItemKind Kind; }
        public readonly List<ItemEntry> Items = new List<ItemEntry>();      // 아이템 탭의 고르기 목록(ID 순)
        public readonly List<Entry> Packages = new List<Entry>();           // 우편 탭의 패키지 고르기 목록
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

        /// <summary>표에 분류가 없는 아이템의 분류를 ID 천 자리로 짐작한다: 1 소모품, 2 장비, 3 재료, 그 밖은 기타.</summary>
        public static ItemKind KindById(uint id) { uint k = id / 1000; return k == 1 ? ItemKind.Consumable : k == 2 ? ItemKind.Equip : k == 3 ? ItemKind.Material : ItemKind.Etc; }

        public static AdminCatalog Default()
        {
            AdminCatalog c = new AdminCatalog();
            foreach (ItemInfo i in ItemCatalog.Demo().All) c.Items.Add(new ItemEntry { Id = i.Id, Name = i.Name, Kind = i.Kind });
            c.Items.Sort(delegate (ItemEntry a, ItemEntry b) { return a.Id.CompareTo(b.Id); });
            c.Packages.Add(new Entry { Id = 1, Name = "모험가 시작 패키지" }); c.Packages.Add(new Entry { Id = 2, Name = "영웅 성장 패키지" }); c.Packages.Add(new Entry { Id = 3, Name = "판다 육성 패키지" });
            c.Currencies.Add(new Entry { Id = 1, Name = "골드" }); c.Currencies.Add(new Entry { Id = 2, Name = "블루 다이아" }); c.Currencies.Add(new Entry { Id = 3, Name = "레드 다이아" });
            string[] pets = { "아기 판다", "갈색 판다", "푸른 판다", "분홍 판다", "황금 판다" };
            for (int i = 0; i < pets.Length; ++i) c.PetTiers.Add(new Entry { Id = (uint)(i + 1), Name = pets[i] });
            return c;
        }

        /// <summary>데이터 표에 나오는 아이템(소모품 표, 상점 상품, 패키지 보상)을 모아 목록을 바꾼다. 하나도 없으면 기본(시험용) 목록을 그대로 둔다.</summary>
        private static void AddItems(AdminCatalog c, GameData d)
        {
            Dictionary<uint, ItemEntry> m = new Dictionary<uint, ItemEntry>();
            foreach (ConsumableInfoRow r in d.Consumables.Values) m[r.Id] = new ItemEntry { Id = r.Id, Name = r.Name, Kind = ItemKind.Consumable };
            List<uint> extra = new List<uint>();
            foreach (ShopProductRow p in d.ShopProducts) extra.Add(p.ItemId);
            foreach (ShopPackageRow pk in d.ShopPackages) foreach (ShopPackageRewardRow rw in pk.Rewards) if (!rw.IsCurrency) extra.Add(rw.ItemId);
            foreach (uint id in extra) if (id != 0 && !m.ContainsKey(id)) m[id] = new ItemEntry { Id = id, Name = "아이템 " + id.ToString(CultureInfo.InvariantCulture), Kind = KindById(id) };
            if (m.Count == 0) return;
            c.Items.Clear(); c.Items.AddRange(m.Values);
            c.Items.Sort(delegate (ItemEntry a, ItemEntry b) { return a.Id.CompareTo(b.Id); });
        }

        public static AdminCatalog From(GameData d)
        {
            AdminCatalog c = Default();
            if (d == null) return c;
            if (d.Currencies.Count > 0) { c.Currencies.Clear(); foreach (CurrencyRow r in d.Currencies.Values) c.Currencies.Add(new Entry { Id = r.Id, Name = r.Name }); }
            if (d.PetTiers.Count > 0) { c.PetTiers.Clear(); foreach (PetTierRow r in d.PetTiers.Values) c.PetTiers.Add(new Entry { Id = r.Tier, Name = r.Name }); }
            AddItems(c, d);
            if (d.ShopPackages.Count > 0) { c.Packages.Clear(); foreach (ShopPackageRow r in d.ShopPackages) c.Packages.Add(new Entry { Id = r.Id, Name = r.Name }); }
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
        private const float AmountY = 414f;                  // 값/수량 칸의 기본 위치(창 안 y). 다른 탭은 아래쪽, 우편 탭은 MailAmountY
        private const float MailPageY = 76f, MailPageH = 416f;
        private const float MailAmountY = MailPageY + 138f;  // 우편 탭: 보상 고르기 상자 바로 아래, 담은 보상 바로 위
        private static readonly string[] TabNames = { "영웅", "재화", "아이템", "판다", "기타", "우편" };
        private readonly IUiAdminSource _src;
        private readonly AdminCatalog _cat;
        private readonly UiPanel[] _pages = new UiPanel[TabNames.Length];
        private readonly UiTabBar _tabs;
        private readonly UiNumberField _amount, _itemId;
        private readonly List<UiChoiceTile> _curTiles = new List<UiChoiceTile>(), _tierTiles = new List<UiChoiceTile>();
        private UiButton _petGive, _apply, _add, _set;
        private static readonly string[] KindNames = { "전체", "장비", "소모품", "재료", "기타" };
        private static readonly ItemKind[] KindOf = { ItemKind.Equip, ItemKind.Equip, ItemKind.Consumable, ItemKind.Material, ItemKind.Etc };     // 0(전체)은 쓰지 않는다
        private readonly List<UiChoiceTile> _kindTiles = new List<UiChoiceTile>();
        private readonly List<AdminCatalog.ItemEntry> _shown = new List<AdminCatalog.ItemEntry>();      // 고르기 상자에 보이는 아이템(분류로 걸러낸 것)
        private UiSelectBox _itemSelect;
        private int _kindSel;                             // 아이템 분류: 0 전체, 1 장비, 2 소모품, 3 재료, 4 기타
        // 우편 탭: 종류(단품/패키지)와 기한을 단추로 고르고, 제목(미리 정한 글)과 보상을 고르기 상자로 골라 [추가]로 담은 뒤 [보내기]
        private static readonly string[][] MailPresets =
        {
            new[] { "[시험] 테스트 우편", "관리 도구에서 보낸 시험 우편입니다." },
            new[] { "[운영] 점검 보상", "이용에 불편을 드려 죄송합니다. 보상을 받아 주세요." },
            new[] { "[운영] 이벤트 보상", "이벤트에 참여해 주셔서 감사합니다. 보상을 받아 주세요." },
            new[] { "[운영] 보상 지급", "운영팀에서 보내는 보상입니다." },
        };
        private static readonly byte[] MailDayChoices = { 7, 10, 15, 30, 0 };
        private readonly List<UiChoiceTile> _mailKindTiles = new List<UiChoiceTile>();
        private readonly List<KeyValuePair<uint, uint>> _mailRewards = new List<KeyValuePair<uint, uint>>();
        private readonly List<uint> _mailPickIds = new List<uint>();       // 보상 고르기 상자의 각 항목이 가리키는 번호(아이템 번호나 패키지 번호)
        private UiSelectBox _mailTitle, _mailPick, _mailDay;           // 제목, 보상 고르기, 수령 기한 고르기
        private UiButton _zero;                                         // 값/수량 칸의 [0] 단추
        private UiLabel _amountHint;                                    // 값/수량 칸 아래 안내 글
        private UiButton _mailAdd, _mailClear, _mailSend, _mailDel;
        private UiListBox _mailList;                                      // 담은 보상 목록(번호, 이름, 개수). 줄을 눌러 고르고 [선택 삭제]
        private MailKind _mailKind = MailKind.Item;
        private int _mailDaySel = 3;                                       // MailDayChoices 의 번호(기본 30일)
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

        public AdminWindow(IUiAdminSource source, AdminCatalog catalog = null) : base(WindowId, "관리 도구", UiWindowSize.DialogW, 590)
        {
            _src = source;
            _cat = catalog ?? AdminCatalog.Default();
            _tabs = Add(new UiTabBar(TabNames, new UiRect(16, 38, 408, 28), delegate (int i) { ShowPage(i); }));
            for (int i = 0; i < _pages.Length; ++i)
            {
                _pages[i] = Add(new UiPanel(new UiRect(16, 76, 408, i == 5 ? MailPageH : 330)) { Fill = 0, Border = 0 });
                _pages[i].Visible = i == 0;
            }
            _amount = Add(new UiNumberField("값 / 수량", new UiRect(16, AmountY, 408, 52), 0, 2000000000L, 100, new long[] { -1000, -100, -10, 10, 100, 1000, 10000 }));
            _zero = Add(new UiButton("0", new UiRect(388, AmountY + 56, 36, 22), delegate { _amount.Reset(); }));
            _amountHint = Add(new UiLabel("", new UiRect(16, AmountY + 56, 366, 22), new UiTextStyle(11, UiTheme.TextDim)) { TextFn = delegate { return AmountHint(); } });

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
            _apply = new UiButton("적용", new UiRect(16 + 408 - 92, 413, 92, 22), delegate { if (_pages[3].Visible) ApplyPet(); else ApplyHero(); }) { Style = UiButtonStyle.Primary };
            Add(_apply);
            SetHeroMode(1);

            // 재화: 있는 재화를 모두 단추로 늘어놓고, 하나를 고르면 값/수량 옆 [더하기] [지정] 이 켜진다
            p = _pages[1];
            p.Add(new UiLabel(HelpText("재화", "값"), new UiRect(0, 0, 408, 34), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));
            float cw = (408f - 18f) / 4f;
            int curRows = 1;
            for (int i2 = 0; i2 < _cat.Currencies.Count && i2 < 12; ++i2)
            {
                AdminCatalog.Entry e = _cat.Currencies[i2];
                curRows = i2 / 4 + 1;
                UiChoiceTile tl = new UiChoiceTile(e.Name, new UiRect((i2 % 4) * (cw + 6f), 40f + (i2 / 4) * 62f, cw, 56f), null) { Icon = UiIconKind.Currency, IconId = e.Id };
                tl.Click = delegate { _curSel = e; Choose(_curTiles, tl); RefreshAddSet(); };
                p.Add(tl); _curTiles.Add(tl);
            }
            p.Add(new UiLabel("", new UiRect(0, 40 + curRows * 62 + 2, 408, 18), new UiTextStyle(12, UiTheme.Gold)) { TextFn = delegate { return _curSel == null ? "재화를 고르면 값/수량 옆 단추가 켜집니다." : "선택: " + _curSel.Name; } });

            // 값/수량 칸 오른쪽의 [더하기] [지정]: 재화와 아이템 탭에서 보인다
            _add = new UiButton("더하기", new UiRect(16 + 408 - 164, 413, 80, 22), delegate { AddOrSet(false); }) { Style = UiButtonStyle.Primary };
            _set = new UiButton("지정", new UiRect(16 + 408 - 80, 413, 80, 22), delegate { AddOrSet(true); }) { Style = UiButtonStyle.Primary };
            Add(_add); Add(_set);

            // 아이템: 분류 단추로 목록을 좁히고, 고르기 상자에서 아이템을 고른다. ID 칸으로 목록에 없는 ID 도 만들 수 있다
            p = _pages[2];
            p.Add(new UiLabel(HelpText("수량", "값"), new UiRect(0, 0, 408, 34), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));
            float kw = (408f - 4 * 6f) / 5f;
            for (int k = 0; k < KindNames.Length; ++k)
            {
                int kk = k;
                UiChoiceTile kt = new UiChoiceTile(KindNames[k], new UiRect(k * (kw + 6f), 40, kw, 28), null) { FontSize = 12 };
                kt.Click = delegate { SetKind(kk); };
                p.Add(kt); _kindTiles.Add(kt);
            }
            p.Add(new UiLabel("아이템", new UiRect(0, 78, 60, 28), new UiTextStyle(12, UiTheme.TextDim)));
            _itemSelect = new UiSelectBox(new UiRect(60, 76, 348, 28)) { Placeholder = "아이템을 고르세요" };
            _itemSelect.Changed = delegate (int i3) { if (i3 >= 0 && i3 < _shown.Count) _itemId.Set(_shown[i3].Id); };
            p.Add(_itemSelect);
            _itemId = p.Add(new UiNumberField("아이템 ID", new UiRect(0, 114, 408, 52), 1, 999999, 1001, new long[] { -1000, -100, -10, -1, 1, 10, 100, 1000 }));
            p.Add(new UiLabel("", new UiRect(0, 176, 408, 36), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return ItemLine(); } });
            SetKind(0);
            RefreshAddSet();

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
            _petGive = p.Add(new UiButton("지급", new UiRect(0, 210, 126, 32), delegate { if (_tierSel == null) { _note = "판다 단계를 먼저 고르세요."; return; } Run(AdminOp.PetGive, false, _tierSel.Id, 0, "판다 " + _tierSel.Name + " 지급"); }) { Style = UiButtonStyle.Primary });
            RefreshPet();

            // 기타
            p = _pages[4];
            p.Add(new UiLabel("오늘 상점 일일 구매 횟수를 모두 되돌립니다.", new UiRect(0, 4, 408, 22), new UiTextStyle(12, UiTheme.TextDim)));
            p.Add(new UiButton("상점 구매 초기화", new UiRect(0, 34, 160, 32), delegate { Run(AdminOp.ShopReset, true, 0, 0, "상점 구매 횟수 초기화"); }));

            // 우편(본인에게 보낸다): 단품은 아이템과 수량(값/수량 칸)을, 패키지는 패키지를 [추가]로 담는다. 한 통에는 둘 중 하나만 담을 수 있다
            p = _pages[5];
            p.Add(new UiLabel("단품은 아이템과 수량(값/수량 칸)을, 패키지는 패키지를 [추가]로 담습니다.\n한 통에는 둘 중 하나만 담을 수 있어 종류를 바꾸면 담은 보상이 비워집니다.", new UiRect(0, 0, 408, 34), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));
            string[] kindNames = { "단품 우편", "패키지 우편" };
            for (int k = 0; k < 2; ++k)
            {
                int kk = k;
                UiChoiceTile kt = new UiChoiceTile(kindNames[k], new UiRect(k * 208, 40, 200, 28), null) { FontSize = 12 };
                kt.Click = delegate { SetMailKind(kk == 0 ? MailKind.Item : MailKind.Package); };
                p.Add(kt); _mailKindTiles.Add(kt);
            }
            p.Add(new UiLabel("제목", new UiRect(0, 74, 44, 26), new UiTextStyle(12, UiTheme.TextDim)));
            _mailTitle = new UiSelectBox(new UiRect(44, 74, 364, 26)) { Placeholder = "제목을 고르세요" };
            foreach (string[] pr in MailPresets) _mailTitle.Items.Add(pr[0]);
            _mailTitle.Selected = 0;
            _mailTitle.Changed = delegate (int i3) { RefreshMail(); };
            p.Add(_mailTitle);
            p.Add(new UiLabel("보상", new UiRect(0, 106, 44, 26), new UiTextStyle(12, UiTheme.TextDim)));
            _mailPick = new UiSelectBox(new UiRect(44, 106, 364, 26)) { Placeholder = "보상을 고르세요" };
            _mailPick.Changed = delegate (int i3) { RefreshMail(); };
            p.Add(_mailPick);
            p.Add(new UiLabel("", new UiRect(0, 224, 220, 22), new UiTextStyle(12, UiTheme.Gold)) { TextFn = delegate { return "담은 보상 " + _mailRewards.Count + "/" + MailEntry.MaxRewards; } });
            _mailDel = p.Add(new UiButton("선택 삭제", new UiRect(236, 222, 84, 24), DeleteSelectedMailRewards));
            _mailClear = p.Add(new UiButton("비우기", new UiRect(328, 222, 80, 24), delegate { _mailRewards.Clear(); _mailList.ClearSelection(); RefreshMail(); }));
            _mailList = new UiListBox(new UiRect(0, 252, 408, 4 * UiListBox.RowH + 4)) { Empty = "(비어 있음) 보상을 고르고 [추가]를 누르세요." };
            _mailList.Changed = delegate { RefreshMail(); };
            p.Add(_mailList);
            p.Add(new UiLabel("수령 기한", new UiRect(0, 352, 64, 26), new UiTextStyle(12, UiTheme.TextDim)));          // 우편을 받은 뒤 이 기간 안에 받아야 한다
            _mailDay = new UiSelectBox(new UiRect(68, 352, 340, 26)) { Placeholder = "기한을 고르세요" };
            foreach (byte dch in MailDayChoices) _mailDay.Items.Add(dch == 0 ? "무제한" : dch + "일");
            _mailDay.Selected = _mailDaySel;
            _mailDay.Changed = delegate (int i3) { _mailDaySel = i3; };
            p.Add(_mailDay);
            _mailSend = p.Add(new UiButton("보내기", new UiRect(0, 384, 408, 30), SendMailNow) { Style = UiButtonStyle.Primary });
            _mailAdd = new UiButton("추가", new UiRect(16 + 408 - 80, MailAmountY - 1f, 80, 22), AddMailReward) { Style = UiButtonStyle.Primary };
            Add(_mailAdd);
            SetMailKind(MailKind.Item);

            Add(new UiLabel("", new UiRect(16, 498, 408, 40), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return Status(); } });
            Add(new UiButton("닫기", new UiRect(170, 546, 100, 30), Close));
            _heroSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            _petSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            _itemSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            _mailTitle.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            _mailPick.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            Add(_mailTitle.Popup);
            Add(_mailPick.Popup);
            _mailDay.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            Add(_mailDay.Popup);
            Add(_itemSelect.Popup);
            Add(_petSelect.Popup);
            Add(_heroSelect.Popup);                       // 목록이 다른 위젯 위에 그려지고 클릭을 먼저 받도록 창의 마지막 자식으로 둔다
            ShowPage(_tabs.Selected);                     // 맨 마지막에 한 번: 탭별 단추([적용] [더하기] [지정] [추가])의 보임/숨김과 값/수량 칸 자리를 맞춘다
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
        /// <summary>재화/아이템 탭의 [더하기] [지정] 단추(값/수량 칸 오른쪽).</summary>
        public UiButton AddButton { get { return _add; } }
        public UiButton SetButton { get { return _set; } }
        /// <summary>아이템 고르기 상자와 지금 고른 분류(0 전체, 1 장비, 2 소모품, 3 재료, 4 기타).</summary>
        public UiSelectBox ItemSelect { get { return _itemSelect; } }
        public int ItemKindIndex { get { return _kindSel; } }
        /// <summary>우편 탭: 보내기/추가/비우기 단추, 고른 종류와 기한(일, 0 은 무제한), 담은 보상, 제목/보상 고르기 상자.</summary>
        public UiButton MailSendButton { get { return _mailSend; } }
        public UiButton MailAddButton { get { return _mailAdd; } }
        public UiButton MailClearButton { get { return _mailClear; } }
        public UiButton MailDeleteButton { get { return _mailDel; } }
        public UiListBox MailList { get { return _mailList; } }
        public MailKind MailKindSel { get { return _mailKind; } }
        public byte MailDays { get { return MailDayChoices[_mailDaySel]; } }
        public IList<KeyValuePair<uint, uint>> MailRewards { get { return _mailRewards; } }
        public UiSelectBox MailTitleSelect { get { return _mailTitle; } }
        public UiSelectBox MailPickSelect { get { return _mailPick; } }
        public UiSelectBox MailDaySelect { get { return _mailDay; } }

        private void ShowPage(int i)
        {
            for (int k = 0; k < _pages.Length; ++k) _pages[k].Visible = k == i;
            _heroSelect.Popup.Visible = false; _petSelect.Popup.Visible = false; _itemSelect.Popup.Visible = false; _mailTitle.Popup.Visible = false; _mailPick.Popup.Visible = false; _mailDay.Popup.Visible = false;
            ApplyAmountRules();
        }

        private static void Choose(List<UiChoiceTile> group, UiChoiceTile on) { foreach (UiChoiceTile t in group) t.Selected = t == on; }

        private bool OnHeroPage { get { return _pages[0].Visible; } }

        /// <summary>값/수량 칸의 규칙: 영웅/판다 탭은 [적용], 재화/아이템 탭은 [더하기] [지정] 이 칸 옆에 선다. 음수(줄이기)는 영웅/판다의 경험치 모드와 재화/아이템 탭에서만 허용한다. 다른 탭은 0 이상.</summary>
        private void ApplyAmountRules()
        {
            bool hero = OnHeroPage, pet = _pages[3].Visible, cur = _pages[1].Visible, item = _pages[2].Visible, mail = _pages[5].Visible;
            _amount.ReserveRight = hero || pet || mail ? 100 : (cur || item ? 180 : 0);
            _amount.Min = (hero && _heroSel == 2) || (pet && _petSel == 2) || cur || item ? -MaxAmount : 0;
            _amount.Set(_amount.Value);
            _apply.Visible = hero || pet;
            if (_add != null) _add.Visible = _set.Visible = cur || item;
            if (_mailAdd != null) { _mailAdd.Visible = mail; RefreshMail(); }          // 생성 중(영웅 탭을 먼저 꾸밀 때)에는 아직 없다
            PlaceAmountRow(mail);
            RefreshApply();
            RefreshAddSet();
        }

        /// <summary>값/수량 칸(과 [0], 안내 글, [추가])의 자리: 우편 탭은 보상 고르기 바로 아래(담은 보상 위), 다른 탭은 창 아래쪽.</summary>
        private void PlaceAmountRow(bool mail)
        {
            if (_zero == null || _amountHint == null) return;
            float y = mail ? MailAmountY : AmountY;
            _amount.Bounds = new UiRect(_amount.Bounds.X, y, _amount.Bounds.W, _amount.Bounds.H);
            _zero.Bounds = new UiRect(_zero.Bounds.X, y + 56f, _zero.Bounds.W, _zero.Bounds.H);
            _amountHint.Bounds = new UiRect(_amountHint.Bounds.X, y + 56f, _amountHint.Bounds.W, _amountHint.Bounds.H);
        }

        /// <summary>[더하기] [지정]: 모든 탭에서 같은 금색으로 보이도록 늘 눌러 볼 수 있다. 재화를 안 골랐으면 누를 때 안내 글이 나온다(AddOrSet).</summary>
        private void RefreshAddSet()
        {
            if (_add == null) return;
            _add.Enabled = _set.Enabled = true;
        }

        private void SetMailKind(MailKind kind)
        {
            if (_mailKind != kind) { _mailRewards.Clear(); if (_mailList != null) _mailList.ClearSelection(); }
            _mailKind = kind;
            for (int i = 0; i < _mailKindTiles.Count; ++i) _mailKindTiles[i].Selected = (i == 0) == (kind == MailKind.Item);
            _mailPick.Items.Clear(); _mailPickIds.Clear();
            if (kind == MailKind.Item)
                foreach (AdminCatalog.ItemEntry e in _cat.Items) { _mailPickIds.Add(e.Id); _mailPick.Items.Add(e.Id.ToString(CultureInfo.InvariantCulture) + "   " + e.Name); }
            else
                foreach (AdminCatalog.Entry e in _cat.Packages) { _mailPickIds.Add(e.Id); _mailPick.Items.Add(e.Id.ToString(CultureInfo.InvariantCulture) + "   " + e.Name); }
            _mailPick.Selected = -1;
            _mailPick.Popup.Visible = false;
            RefreshMail();
        }

        /// <summary>[추가] [보내기] [비우기] 를 켜고 끈다: 추가는 보상을 골랐고 8개가 안 찼을 때, 보내기는 보상을 담았을 때.</summary>
        private void RefreshMail()
        {
            if (_mailAdd == null || _mailSend == null) return;
            _mailAdd.Enabled = _mailPick.Selected >= 0 && _mailRewards.Count < MailEntry.MaxRewards;
            _mailClear.Enabled = _mailRewards.Count != 0;
            _mailSend.Enabled = true;                                         // 금색 그대로. 보상이 없거나 제목을 안 골랐으면 누를 때 안내 글이 나온다(SendMailNow)
            List<string> left = new List<string>(_mailRewards.Count), right = new List<string>(_mailRewards.Count);
            for (int i = 0; i < _mailRewards.Count; ++i)
            {
                uint id = _mailRewards[i].Key;
                left.Add(id.ToString(CultureInfo.InvariantCulture) + "   " + MailRewardName(id));
                right.Add(_mailKind == MailKind.Item ? _mailRewards[i].Value.ToString("N0", CultureInfo.InvariantCulture) + "개" : "");
            }
            _mailList.Fill(left, right);
            _mailDel.Enabled = _mailList.SelectedCount != 0;
        }

        /// <summary>담은 보상의 이름(고르기 목록에 있는 번호만. 없으면 "(알 수 없음)").</summary>
        private string MailRewardName(uint id)
        {
            if (_mailKind == MailKind.Item) { foreach (AdminCatalog.ItemEntry e in _cat.Items) if (e.Id == id) return e.Name; }
            else foreach (AdminCatalog.Entry e in _cat.Packages) if (e.Id == id) return e.Name;
            return "(알 수 없음)";
        }

        /// <summary>목록에서 고른 보상들을 뺀다.</summary>
        private void DeleteSelectedMailRewards()
        {
            List<int> sel = _mailList.SelectedIndices();
            for (int i = sel.Count - 1; i >= 0; --i) if (sel[i] < _mailRewards.Count) _mailRewards.RemoveAt(sel[i]);
            _mailList.ClearSelection();
            _note = sel.Count == 0 ? "" : sel.Count + "개를 뺐습니다.";
            RefreshMail();
        }

        /// <summary>고른 보상을 담는다. 단품은 값/수량(1 이상)만큼, 같은 아이템이면 수량을 합친다(최대 9,999). 패키지는 한 번만 담을 수 있다.</summary>
        private void AddMailReward()
        {
            int i = _mailPick.Selected;
            if (i < 0 || i >= _mailPickIds.Count || _mailRewards.Count >= MailEntry.MaxRewards && _mailKind == MailKind.Package) return;
            uint id = _mailPickIds[i];
            int at = _mailRewards.FindIndex(x => x.Key == id);
            if (_mailKind == MailKind.Package)
            {
                if (at >= 0) { _note = "이미 담은 패키지입니다."; return; }
                _mailRewards.Add(new KeyValuePair<uint, uint>(id, 1));
            }
            else
            {
                long q = _amount.Value;
                if (q < 1) { _note = "수량은 1 이상이어야 합니다."; return; }
                if (at >= 0) _mailRewards[at] = new KeyValuePair<uint, uint>(id, (uint)Math.Min((long)MailEntry.MaxStack, _mailRewards[at].Value + q));
                else if (_mailRewards.Count >= MailEntry.MaxRewards) { _note = "보상은 8개까지 담을 수 있습니다."; return; }
                else _mailRewards.Add(new KeyValuePair<uint, uint>(id, (uint)Math.Min((long)MailEntry.MaxStack, q)));
            }
            _note = "";
            RefreshMail();
        }

        private void SendMailNow()
        {
            if (_mailRewards.Count == 0) { _note = "보상을 먼저 담으세요."; return; }
            if (_mailTitle.Selected < 0) { _note = "제목을 먼저 고르세요."; return; }
            string[] pr = MailPresets[_mailTitle.Selected];
            _note = _src.SendMail(_mailKind, MailDays, pr[0], pr[1], new List<KeyValuePair<uint, uint>>(_mailRewards)) ? "우편 보내기 요청…" : "서버에 접속한 상태에서만 쓸 수 있습니다.";
        }

        private static string HelpText(string what, string box)
        {
            return "더하기: 지금 " + what + "에 아래 " + box + "을 더합니다(음수면 뺍니다).\n지정: 지금 " + what + " 무관하게 아래 " + box + "으로 바로 맞춥니다.";
        }

        private string AmountHint()
        {
            if (_pages[1].Visible || _pages[2].Visible) return "−로 만든 값을 더하면 빼기가 됩니다. 지정은 0 이상만 됩니다.";
            if (OnHeroPage || _pages[3].Visible) return "경험치 모드에서만 −값으로 줄일 수 있습니다.";
            return "";
        }

        /// <summary>[더하기] / [지정] 실행. 재화 탭은 고른 재화, 아이템 탭은 ID 칸의 아이템이 대상이다. 지정은 0 이상 값만 보낸다.</summary>
        private void AddOrSet(bool set)
        {
            long v = _amount.Value;
            if (set && v < 0) { _note = "지정은 0 이상 값만 됩니다."; return; }
            string sign = v < 0 ? "−" : "+", mag = Math.Abs(v).ToString("N0", CultureInfo.InvariantCulture);
            if (_pages[1].Visible)
            {
                if (_curSel == null) { _note = "재화를 먼저 고르세요."; return; }
                Run(AdminOp.Currency, set, _curSel.Id, v, "재화 " + _curSel.Name + (set ? " =" + v.ToString("N0", CultureInfo.InvariantCulture) : " " + sign + mag));
            }
            else if (_pages[2].Visible)
            {
                uint id = (uint)_itemId.Value;
                Run(AdminOp.Item, set, id, v, "아이템 " + ItemName(id) + (set ? " =" + v.ToString("N0", CultureInfo.InvariantCulture) : " " + sign + mag));
            }
        }

        private string ItemName(uint id)
        {
            foreach (AdminCatalog.ItemEntry e in _cat.Items) if (e.Id == id) return e.Name + "(" + id + ")";
            return id.ToString(CultureInfo.InvariantCulture);
        }

        private string ItemLine()
        {
            uint id = (uint)_itemId.Value;
            foreach (AdminCatalog.ItemEntry e in _cat.Items)
                if (e.Id == id) return "선택: " + e.Name + " (ID " + id + ", " + ItemInfo.KindName(e.Kind) + ")";
            return "ID " + id + ": 목록에 없는 아이템입니다. ID 로 직접 지정합니다.";
        }

        /// <summary>아이템 분류를 바꾸고 고르기 상자의 목록을 그 분류로 다시 채운다. ID 칸이 가리키는 아이템이 목록에 있으면 그것을 고른 채로 둔다.</summary>
        private void SetKind(int k)
        {
            _kindSel = k;
            for (int i = 0; i < _kindTiles.Count; ++i) _kindTiles[i].Selected = i == k;
            _shown.Clear(); _itemSelect.Items.Clear();
            foreach (AdminCatalog.ItemEntry e in _cat.Items)
            {
                if (k != 0 && e.Kind != KindOf[k]) continue;
                _shown.Add(e); _itemSelect.Items.Add(e.Id.ToString(CultureInfo.InvariantCulture) + "   " + e.Name);
            }
            _itemSelect.Selected = -1;
            for (int i = 0; i < _shown.Count; ++i) if (_itemId != null && _shown[i].Id == (uint)_itemId.Value) _itemSelect.Selected = i;
            _itemSelect.Popup.Visible = false;
        }

        /// <summary>[적용]: 늘 눌러 볼 수 있다(금색 그대로). 레벨/단계를 안 골랐으면 누를 때 안내 글이 나온다(ApplyHero, ApplyPet).</summary>
        private void RefreshApply()
        {
            _apply.Enabled = true;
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
            if (_heroSel == 1 && _heroLevelSel == 0) { _note = "레벨을 먼저 고르세요."; return; }
            if (_heroSel == 1)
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
            _petGive.Enabled = true;                          // 다른 실행 단추처럼 늘 금색. 단계를 안 골랐으면 누를 때 안내 글이 나온다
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
            if (_tierSel == null) { _note = "판다 단계를 먼저 고르세요."; return; }
            if (_petSel == 1 && _petLevelSel == 0) { _note = "레벨을 먼저 고르세요."; return; }
            if (_petSel == 1)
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
