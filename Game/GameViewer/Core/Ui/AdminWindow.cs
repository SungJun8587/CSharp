//***************************************************************************
// AdminWindow.cs : 운영/시험용 관리 창(치트). 영웅(레벨/경험치/계급/공적치) / 재화 / 아이템 / 판다 / 기타 / 우편 / 전투력 탭에서 값을 고르고 [더하기/지정] 을 누르면 서버로 관리 패킷을 보낸다.
// 재화와 아이템 탭은 값/수량 칸 오른쪽의 [더하기] [지정] 으로 실행한다: 더하기는 지금 값에 더하고(음수면 뺀다), 지정은 칸의 값으로 바로 맞춘다.
// 아이템 탭은 분류(전체/장비/소모품/재료/기타) 단추로 목록을 좁히고, 고르기 상자에서 아이템을 고른다(목록에 없는 ID 는 ID 칸으로 직접 만든다).
// 재화와 판다는 데이터 표(Currency, PetTier, PetLevel)에 있는 것을 모두 단추(아이콘)로 늘어놓고, 고르면 실행 단추가 켜진다.
// 전투력 탭은 레벨/판다/계급/스킬 수와 가중치를 바꿔 가며 전투력 계산 과정을 서버에서 시험한다(읽기 전용: 캐릭터는 바뀌지 않는다).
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
        /// <summary>전투력 시험을 요청한다(읽기 전용). 보낼 수 없으면(접속 중이 아님) false.</summary>
        bool SendCombatSim(CombatSimInput q);
        /// <summary>마지막 전투력 시험 결과(없으면 null)와 그 번호(새 결과가 올 때마다 늘어난다).</summary>
        ZcCombatSimRes CombatSim(out int seq);
    }

    /// <summary>서버 설정 탭이 읽는 창구(선택): 접속한 서버의 설정과 상태를 요청하고 마지막 결과를 읽는다. IUiAdminSource 를 구현한 클래스가 함께 구현하면 탭이 쓰고, 아니면 "받을 수 없음" 으로 보인다.</summary>
    public interface IUiServerInfoSource
    {
        /// <summary>서버 설정 보기를 요청한다(읽기 전용). 보낼 수 없으면(접속 중이 아님) false.</summary>
        bool SendServerInfo();
        /// <summary>마지막 서버 설정 결과(없으면 null)와 그 번호(새 결과가 올 때마다 늘어난다).</summary>
        ZcServerInfoRes ServerInfo(out int seq);
    }

    /// <summary>서버 설정 탭의 서버 고르기가 읽는 창구(선택): Gateway 의 설정/상태와 연결된 존 서버의 주소/상태. 구현하지 않으면 접속한 존 하나만 보인다.</summary>
    public interface IUiServerListSource
    {
        /// <summary>서버 목록을 요청한다(읽기 전용). 보낼 수 없으면(접속 중이 아님) false.</summary>
        bool SendServerList();
        /// <summary>마지막 서버 목록 결과(없으면 null)와 그 번호(새 결과가 올 때마다 늘어난다).</summary>
        GwServerListRes ServerList(out int seq);
        /// <summary>클라이언트가 접속한 Gateway 주소("host:port"). 모르면 빈 글.</summary>
        string ConnectedAddress { get; }
        /// <summary>지금 들어가 있는(들어가려는) 존 번호.</summary>
        uint MyZoneId { get; }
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
        private Func<long, string> _fmt;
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
            float bw = steps.Length == 0 ? 0 : (bounds.W - 4 * (steps.Length - 1)) / steps.Length;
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

        /// <summary>값을 보여 줄 글을 바꾼다(기본은 천 단위 쉼표 정수).</summary>
        public Func<long, string> Format { set { _fmt = value ?? _fmt; } }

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
        public sealed class Entry { public uint Id; public string Name = ""; public uint Max; }      // Max: 재화의 보유 상한(0 이면 모름)
        public readonly List<Entry> Currencies = new List<Entry>();
        public readonly List<Entry> PetTiers = new List<Entry>();
        public sealed class ItemEntry { public uint Id; public string Name = ""; public ItemKind Kind; }
        public readonly List<ItemEntry> Items = new List<ItemEntry>();      // 아이템 탭의 고르기 목록(ID 순)
        public readonly List<Entry> Packages = new List<Entry>();           // 우편 탭의 패키지 고르기 목록
        public sealed class RankEntry { public uint Id; public string Name = ""; public uint MinLevel, Merit; }
        public readonly List<RankEntry> Ranks = new List<RankEntry>();     // 계급 고르기 목록(번호 순. 없으면 비어 있다)
        public GameViewer.Core.Logic.AccessoryTable Accessories = new GameViewer.Core.Logic.AccessoryTable();          // 전투력 시험에서 고를 수 있는 장신구 칸(Accessory.json. 없으면 비어 있어 '안 낌'만 고른다)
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
            c.Currencies.Add(new Entry { Id = 1, Name = "골드", Max = 999999999 }); c.Currencies.Add(new Entry { Id = 2, Name = "블루 다이아", Max = 999999 }); c.Currencies.Add(new Entry { Id = 3, Name = "레드 다이아", Max = 999999 });
            string[] pets = { "아기 판다", "초록 판다", "푸른 판다", "보라 판다", "황금 판다" };
            for (int i = 0; i < pets.Length; ++i) c.PetTiers.Add(new Entry { Id = (uint)(i + 1), Name = pets[i] });
            return c;
        }

        /// <summary>데이터 표에 나오는 아이템(소모품 표, 상점 상품, 패키지 보상)을 모아 목록을 바꾼다. 하나도 없으면 기본(시험용) 목록을 그대로 둔다.</summary>
        private static void AddItems(AdminCatalog c, GameData d)
        {
            Dictionary<uint, ItemEntry> m = new Dictionary<uint, ItemEntry>();
            foreach (ConsumableInfoRow r in d.Consumables.Values) m[r.Id] = new ItemEntry { Id = r.Id, Name = r.Name, Kind = r.Material ? ItemKind.Material : ItemKind.Consumable };
            List<uint> extra = new List<uint>();
            foreach (ShopProductRow p in d.ShopProducts) extra.Add(p.ItemId);
            foreach (EnhanceLevelRow lv in d.EnhanceLevels) { extra.Add(lv.StoneItemId); extra.Add(lv.ProtectItemId); }          // 강화석/보호권과 승급 조각: 표에 쓰인 아이템은 우편 보상으로도 고를 수 있다
            foreach (EquipUpgradeRow up in d.EquipUpgrades) extra.Add(up.PieceItemId);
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
            if (d.Currencies.Count > 0) { c.Currencies.Clear(); foreach (CurrencyRow r in d.Currencies.Values) c.Currencies.Add(new Entry { Id = r.Id, Name = r.Name, Max = r.MaxAmount }); }
            if (d.PetTiers.Count > 0) { c.PetTiers.Clear(); foreach (PetTierRow r in d.PetTiers.Values) c.PetTiers.Add(new Entry { Id = r.Tier, Name = r.Name }); }
            AddItems(c, d);
            if (d.ShopPackages.Count > 0) { c.Packages.Clear(); foreach (ShopPackageRow r in d.ShopPackages) c.Packages.Add(new Entry { Id = r.Id, Name = r.Name }); }
            foreach (RankRow r in d.Ranks) c.Ranks.Add(new RankEntry { Id = r.Rank, Name = r.Name, MinLevel = r.MinLevel, Merit = r.Merit });
            c.Accessories = d.Accessories;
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
            int top = !Enabled ? unchecked((int)0xFF262B32) : Selected ? UiTheme.SurfaceSelected : hover ? UiTheme.SurfaceHover : UiTheme.SurfaceRaised;
            int bot = !Enabled ? unchecked((int)0xFF1A1E23) : Selected ? unchecked((int)0xFF302A23) : UiTheme.SurfaceDeep;
            c.Fill(r.Offset(0, 1), unchecked((int)0x60000000), 5);
            c.Gradient(r, top, bot, 5);
            c.Gradient(new UiRect(r.X + 1, r.Y + 1, r.W - 2, r.H * 0.4f), unchecked((int)0x28FFFFFF), unchecked((int)0x04FFFFFF), 4);
            c.Stroke(r, !Enabled ? unchecked((int)0xFF3A3F46) : Selected || hover ? UiTheme.Gold : unchecked((int)0xFF68727E), Selected ? 2f : 1.2f, 5);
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
        public const float AmountY = 414f + Dy;                  // 값/수량 칸의 기본 위치(창 안 y). 다른 탭은 아래쪽, 우편 탭은 MailAmountY
        /// <summary>페이지 안쪽 가로 폭과 창이 기본(Dialog)보다 더 크게 쓰는 높이. 운영자만 쓰는 창이라 글자와 칸이 잘 보이게 크게 잡는다.</summary>
        private const float PageW = 528f, Dy = 70f;
        public const float WinW = PageW + 32f, WinH = 590f + Dy;
        private const float MailPageY = 76f, MailPageH = 416f, ItemPageH = 380f;
        private const float MailAmountY = MailPageY + 138f;  // 우편 탭: 보상 고르기 상자 바로 아래, 담은 보상 바로 위
        private static readonly string[] TabNames = { "영웅", "재화", "아이템", "판다", "기타", "우편", "시험", "서버 설정" };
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
        private UiLabel _itemLabel, _itemLine;
        private UiPanel _equipPanel;                      // 아이템 탭의 "장비" 분류를 고르면 보이는 부위 슬롯/가방 칸
        private IUiHeroSource _hero;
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
        private UiChoiceTile _heroLevel, _heroExp, _heroRank, _heroMerit, _meritAlign;
        private UiSelectBox _rankSelect;
        private UiLabel _heroSelLabel;
        private int _rankSel = -1;                        // 고른 계급 번호(-1 이면 없음)
        private bool _alignMerit = true;                  // 계급을 바꿀 때 공적치도 그 계급의 필요치로 맞춘다
        private UiSelectBox _heroSelect;
        private uint _heroLevelSel;                       // 고른 영웅 레벨(0 이면 없음)
        private int _heroSel = 1;                         // 영웅 모드: 1 레벨 지정(레벨+경험치를 함께), 2 경험치 더하기/줄이기, 3 계급, 4 공적치
        private AdminCatalog.Entry _curSel, _tierSel;     // 고른 재화/판다 단계(없으면 null)
        private uint _petLevelSel;                        // 고른 판다 레벨(0 이면 없음)
        private string _note = "";

        public AdminWindow(IUiAdminSource source, AdminCatalog catalog = null) : base(WindowId, "관리 도구", WinW, WinH)
        {
            _src = source;
            _cat = catalog ?? AdminCatalog.Default();
            _tabs = Add(new UiTabBar(TabNames, new UiRect(16, 38, PageW, 28), delegate (int i) { ShowPage(i); }));
            for (int i = 0; i < _pages.Length; ++i)
            {
                _pages[i] = Add(new UiPanel(new UiRect(16, 76, PageW, i == MailPage ? MailPageH : i == SimPage ? MailPageH + Dy : i == ItemPage ? ItemPageH : i == ServerPage ? 400f : 330)) { Fill = 0, Border = 0 });
                _pages[i].Visible = i == 0;
            }
            _amount = Add(new UiNumberField("값 / 수량", new UiRect(16, AmountY, PageW, 52), 0, 2000000000L, 100, new long[] { -1000, -100, -10, 10, 100, 1000, 10000 }));
            _zero = Add(new UiButton("0", new UiRect(16 + PageW - 36, AmountY + 56, 36, 22), delegate { _amount.Reset(); }));
            _amountHint = Add(new UiLabel("", new UiRect(16, AmountY + 56, PageW - 42, 22), new UiTextStyle(11, UiTheme.TextDim)) { TextFn = delegate { return AmountHint(); } });

            // 영웅: 모드(레벨 지정 / 경험치)를 고르고, 레벨 지정은 고르기 상자에서 레벨을 고르면 값/수량에 그 레벨의 시작 경험치가 들어간다. 적용은 값/수량 옆 단추
            UiPanel p = _pages[0];
            p.Add(new UiHeroNow(delegate { return _hero == null ? null : _hero.Get(); }, delegate { return _heroSel; }, new UiRect(0, 0, PageW, 58)));      // 지금 값(레벨/경험치/계급/공적치)을 위쪽에 크게 보인다
            p.Add(new UiLabel("고칠 것을 고르세요.", new UiRect(0, 66, PageW, 18), new UiTextStyle(12, UiTheme.TextDim)));
            float mw = (PageW - 3 * 6f) / 4f;
            _heroLevel = new UiChoiceTile("레벨 지정", new UiRect(0, 88, mw, 30), null) { FontSize = 12 };
            _heroExp = new UiChoiceTile("경험치", new UiRect(mw + 6, 88, mw, 30), null) { FontSize = 12 };
            _heroRank = new UiChoiceTile("계급", new UiRect(2 * (mw + 6), 88, mw, 30), null) { FontSize = 12 };
            _heroMerit = new UiChoiceTile("공적치", new UiRect(3 * (mw + 6), 88, mw, 30), null) { FontSize = 12 };
            _heroLevel.Click = delegate { SetHeroMode(1); };
            _heroExp.Click = delegate { SetHeroMode(2); };
            _heroRank.Click = delegate { SetHeroMode(3); };
            _heroMerit.Click = delegate { SetHeroMode(4); };
            p.Add(_heroLevel); p.Add(_heroExp); p.Add(_heroRank); p.Add(_heroMerit);
            _heroSelLabel = p.Add(new UiLabel("레벨", new UiRect(0, 132, 60, 28), new UiTextStyle(12, UiTheme.TextDim))) as UiLabel;
            _heroSelect = new UiSelectBox(new UiRect(60, 130, PageW - 60, 28)) { Placeholder = "레벨을 고르세요" };
            for (uint lv = 1; lv <= _cat.HeroMaxLevel; ++lv) _heroSelect.Items.Add("레벨 " + lv + (_cat.StartExp(lv) >= 0 ? "     시작 경험치 " + _cat.StartExp(lv).ToString("N0", CultureInfo.InvariantCulture) : ""));
            _heroSelect.Changed = delegate (int i) { _heroLevelSel = (uint)i + 1; long s2 = _cat.StartExp(_heroLevelSel); _amount.Set(s2 < 0 ? 0 : s2); RefreshHero(); };
            _rankSelect = new UiSelectBox(new UiRect(60, 130, PageW - 60, 28)) { Placeholder = _cat.Ranks.Count == 0 ? "계급표가 없습니다 (뷰어 GameData 폴더에 Rank.json 이 있어야 합니다)" : "계급을 고르세요", Visible = false };
            foreach (AdminCatalog.RankEntry rk in _cat.Ranks) _rankSelect.Items.Add(rk.Id + "  " + rk.Name + "     레벨 " + rk.MinLevel + ", 공적치 " + rk.Merit.ToString("N0", CultureInfo.InvariantCulture));
            _rankSelect.Changed = delegate (int i) { _rankSel = i < _cat.Ranks.Count ? (int)_cat.Ranks[i].Id : -1; RefreshHero(); };
            p.Add(_rankSelect);
            _meritAlign = new UiChoiceTile("", new UiRect(0, 238, PageW, 28), null) { FontSize = 12, Visible = false };
            _meritAlign.Click = delegate { _alignMerit = !_alignMerit; RefreshHero(); };
            p.Add(_meritAlign);
            p.Add(_heroSelect);
            p.Add(new UiLabel("", new UiRect(0, 170, PageW, 64), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return HeroLine(); } });
            _apply = new UiButton("적용", new UiRect(16 + PageW - 92, AmountY - 1f, 92, 22), delegate { if (_pages[PetPage].Visible) ApplyPet(); else ApplyHero(); }) { Style = UiButtonStyle.Primary };
            Add(_apply);
            SetHeroMode(1);

            // 재화: 있는 재화를 모두 단추로 늘어놓고, 하나를 고르면 값/수량 옆 [더하기] [지정] 이 켜진다
            p = _pages[1];
            p.Add(new UiLabel(HelpText("재화", "값"), new UiRect(0, 0, PageW, 34), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));
            float cw = (PageW - 18f) / 4f;
            int curRows = 1;
            for (int i2 = 0; i2 < _cat.Currencies.Count && i2 < 12; ++i2)
            {
                AdminCatalog.Entry e = _cat.Currencies[i2];
                curRows = i2 / 4 + 1;
                UiChoiceTile tl = new UiChoiceTile(e.Name, new UiRect((i2 % 4) * (cw + 6f), 40f + (i2 / 4) * 62f, cw, 56f), null) { Icon = UiIconKind.Currency, IconId = e.Id };
                tl.Click = delegate { _curSel = e; Choose(_curTiles, tl); RefreshAddSet(); };
                p.Add(tl); _curTiles.Add(tl);
            }
            p.Add(new UiLabel("", new UiRect(0, 40 + curRows * 62 + 2, PageW, 18), new UiTextStyle(12, UiTheme.Gold)) { TextFn = delegate { return _curSel == null ? "재화를 고르면 값/수량 옆 단추가 켜집니다." : "선택: " + _curSel.Name; } });

            // 값/수량 칸 오른쪽의 [더하기] [지정]: 재화와 아이템 탭에서 보인다
            _add = new UiButton("더하기", new UiRect(16 + PageW - 164, AmountY - 1f, 80, 22), delegate { AddOrSet(false); }) { Style = UiButtonStyle.Primary };
            _set = new UiButton("지정", new UiRect(16 + PageW - 80, AmountY - 1f, 80, 22), delegate { AddOrSet(true); }) { Style = UiButtonStyle.Primary };
            Add(_add); Add(_set);

            // 아이템: 분류 단추로 목록을 좁히고, 고르기 상자에서 아이템을 고른다. ID 칸으로 목록에 없는 ID 도 만들 수 있다
            p = _pages[ItemPage];
            p.Add(new UiLabel(HelpText("수량", "값"), new UiRect(0, 0, PageW, 34), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)) { TextFn = delegate { return _kindSel == 1 ? "장비: 부위 슬롯을 고르고 [지급]을 누를 때마다 그 부위 장비가 한 개씩 늘어납니다(낮은 단계부터 차례로, 단계는 직접 고를 수도 있습니다)." : HelpText("수량", "값"); } });
            float kw = (PageW - 4 * 6f) / 5f;
            for (int k = 0; k < KindNames.Length; ++k)
            {
                int kk = k;
                UiChoiceTile kt = new UiChoiceTile(KindNames[k], new UiRect(k * (kw + 6f), 40, kw, 28), null) { FontSize = 12 };
                kt.Click = delegate { SetKind(kk); };
                p.Add(kt); _kindTiles.Add(kt);
            }
            _itemLabel = p.Add(new UiLabel("아이템", new UiRect(0, 78, 60, 28), new UiTextStyle(12, UiTheme.TextDim))) as UiLabel;
            _itemSelect = new UiSelectBox(new UiRect(60, 76, PageW - 60, 28)) { Placeholder = "아이템을 고르세요" };
            _itemSelect.Changed = delegate (int i3) { if (i3 >= 0 && i3 < _shown.Count) _itemId.Set(_shown[i3].Id); };
            p.Add(_itemSelect);
            _itemId = p.Add(new UiNumberField("아이템 ID", new UiRect(0, 114, PageW, 24), 1, 999999, 1001, new long[0]));          // 값은 고르기 상자로 고르거나 칸을 눌러 직접 입력한다(증감 단추 없음)
            _itemLine = p.Add(new UiLabel("", new UiRect(0, 148, PageW, 36), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return ItemLine(); } }) as UiLabel;
            SetKind(0);
            RefreshAddSet();

            // 판다: 단계를 아이콘으로 고르고, 모드(레벨 지정 / 경험치)는 영웅 탭과 같다. 레벨 지정은 고르기 상자(1~최대)에서 레벨을 고르면 값/수량에 시작 경험치가 들어가고 값/수량 옆 [적용]이 레벨과 경험치를 함께 지정한다
            p = _pages[PetPage];
            int n = Math.Min(_cat.PetTiers.Count, 8);
            float tw = n > 0 ? (PageW - (n - 1) * 6f) / n : 70f;
            for (int i = 0; i < n; ++i)
            {
                AdminCatalog.Entry e = _cat.PetTiers[i];
                UiChoiceTile t = new UiChoiceTile(e.Name, new UiRect(i * (tw + 6f), 0, tw, 66), null) { Icon = UiIconKind.Pet, IconId = e.Id };
                t.Click = delegate { _tierSel = e; Choose(_tierTiles, t); RefreshPet(); };
                p.Add(t); _tierTiles.Add(t);
            }
            _petModeLevel = new UiChoiceTile("레벨 지정", new UiRect(0, 72, (PageW - 8f) / 2f, 28), null) { FontSize = 12 };
            _petModeExp = new UiChoiceTile("경험치", new UiRect((PageW - 8f) / 2f + 8f, 72, (PageW - 8f) / 2f, 28), null) { FontSize = 12 };
            _petModeLevel.Click = delegate { SetPetMode(1); };
            _petModeExp.Click = delegate { SetPetMode(2); };
            p.Add(_petModeLevel); p.Add(_petModeExp);
            p.Add(new UiLabel("레벨", new UiRect(0, 108, 60, 28), new UiTextStyle(12, UiTheme.TextDim)));
            _petSelect = new UiSelectBox(new UiRect(60, 106, PageW - 60, 28)) { Placeholder = "레벨을 고르세요" };
            for (uint lv = 1; lv <= _cat.PetMaxLevel; ++lv) _petSelect.Items.Add("레벨 " + lv + (_cat.PetStartExp(lv) >= 0 ? "     시작 경험치 " + _cat.PetStartExp(lv).ToString("N0", CultureInfo.InvariantCulture) : ""));
            _petSelect.Changed = delegate (int i) { _petLevelSel = (uint)i + 1; long s = _cat.PetStartExp(_petLevelSel); _amount.Set(s < 0 ? 0 : s); RefreshPet(); };
            p.Add(_petSelect);
            p.Add(new UiLabel("", new UiRect(0, 142, PageW, 64), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return PetLine(); } });
            _petGive = p.Add(new UiButton("지급", new UiRect(0, 210, 126, 32), delegate { if (_tierSel == null) { _note = "판다 단계를 먼저 고르세요."; return; } Run(AdminOp.PetGive, false, _tierSel.Id, 0, "판다 " + _tierSel.Name + " 지급"); }) { Style = UiButtonStyle.Primary });
            RefreshPet();

            // 기타
            p = _pages[OtherPage];
            p.Add(new UiLabel("오늘 상점 일일 구매 횟수를 모두 되돌립니다.", new UiRect(0, 4, PageW, 22), new UiTextStyle(12, UiTheme.TextDim)));
            p.Add(new UiButton("상점 구매 초기화", new UiRect(0, 34, 160, 32), delegate { Run(AdminOp.ShopReset, true, 0, 0, "상점 구매 횟수 초기화"); }) { Style = UiButtonStyle.Danger });

            // 우편(본인에게 보낸다): 단품은 아이템과 수량(값/수량 칸)을, 패키지는 패키지를 [추가]로 담는다. 한 통에는 둘 중 하나만 담을 수 있다
            p = _pages[MailPage];
            p.Add(new UiLabel("단품은 아이템과 수량(값/수량 칸)을, 패키지는 패키지를 [추가]로 담습니다.\n한 통에는 둘 중 하나만 담을 수 있어 종류를 바꾸면 담은 보상이 비워집니다.", new UiRect(0, 0, PageW, 34), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));
            string[] kindNames = { "단품 우편", "패키지 우편" };
            for (int k = 0; k < 2; ++k)
            {
                int kk = k;
                UiChoiceTile kt = new UiChoiceTile(kindNames[k], new UiRect(k * ((PageW - 8f) / 2f + 8f), 40, (PageW - 8f) / 2f, 28), null) { FontSize = 12 };
                kt.Click = delegate { SetMailKind(kk == 0 ? MailKind.Item : MailKind.Package); };
                p.Add(kt); _mailKindTiles.Add(kt);
            }
            p.Add(new UiLabel("제목", new UiRect(0, 74, 44, 26), new UiTextStyle(12, UiTheme.TextDim)));
            _mailTitle = new UiSelectBox(new UiRect(44, 74, PageW - 44, 26)) { Placeholder = "제목을 고르세요" };
            foreach (string[] pr in MailPresets) _mailTitle.Items.Add(pr[0]);
            _mailTitle.Selected = 0;
            _mailTitle.Changed = delegate (int i3) { RefreshMail(); };
            p.Add(_mailTitle);
            p.Add(new UiLabel("보상", new UiRect(0, 106, 44, 26), new UiTextStyle(12, UiTheme.TextDim)));
            _mailPick = new UiSelectBox(new UiRect(44, 106, PageW - 44, 26)) { Placeholder = "보상을 고르세요" };
            _mailPick.Changed = delegate (int i3) { RefreshMail(); };
            p.Add(_mailPick);
            p.Add(new UiLabel("", new UiRect(0, 224, 220, 22), new UiTextStyle(12, UiTheme.Gold)) { TextFn = delegate { return "담은 보상 " + _mailRewards.Count + "/" + MailEntry.MaxRewards; } });
            _mailDel = p.Add(new UiButton("선택 삭제", new UiRect(PageW - 172, 222, 84, 24), DeleteSelectedMailRewards));
            _mailClear = p.Add(new UiButton("비우기", new UiRect(PageW - 80, 222, 80, 24), delegate { _mailRewards.Clear(); _mailList.ClearSelection(); RefreshMail(); }));
            _mailList = new UiListBox(new UiRect(0, 252, PageW, 4 * UiListBox.RowH + 4)) { Empty = "(비어 있음) 보상을 고르고 [추가]를 누르세요." };
            _mailList.Changed = delegate { RefreshMail(); };
            p.Add(_mailList);
            p.Add(new UiLabel("수령 기한", new UiRect(0, 352, 64, 26), new UiTextStyle(12, UiTheme.TextDim)));          // 우편을 받은 뒤 이 기간 안에 받아야 한다
            _mailDay = new UiSelectBox(new UiRect(68, 352, PageW - 68, 26)) { Placeholder = "기한을 고르세요" };
            foreach (byte dch in MailDayChoices) _mailDay.Items.Add(dch == 0 ? "무제한" : dch + "일");
            _mailDay.Selected = _mailDaySel;
            _mailDay.Changed = delegate (int i3) { _mailDaySel = i3; };
            p.Add(_mailDay);
            _mailSend = p.Add(new UiButton("보내기", new UiRect(0, 384, PageW, 30), SendMailNow) { Style = UiButtonStyle.Primary });
            _mailAdd = new UiButton("추가", new UiRect(16 + PageW - 80, MailAmountY - 1f, 80, 22), AddMailReward) { Style = UiButtonStyle.Primary };
            Add(_mailAdd);
            SetMailKind(MailKind.Item);

            Add(new UiLabel("", new UiRect(16, 498 + Dy, PageW, 40), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true)) { TextFn = delegate { return Status(); } });
            Add(new UiButton("닫기", new UiRect((WinW - 100f) / 2f, 546 + Dy, 100, 30), Close));
            _heroSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            _rankSelect.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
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
            Add(_rankSelect.Popup);
            Add(_heroSelect.Popup);                       // 목록이 다른 위젯 위에 그려지고 클릭을 먼저 받도록 창의 마지막 자식으로 둔다
            BuildEquipPanel();
            _eqTier.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            Add(_eqTier.Popup);
            BuildSimPage();
            BuildServerPage();
            _simBox.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            Add(_simBox.Popup);
            _srvBox.Popup.Bounds = new UiRect(0, 0, Bounds.W, Bounds.H);
            Add(_srvBox.Popup);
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
        /// <summary>영웅 모드: 1 레벨 지정(레벨+경험치), 2 경험치 더하기/줄이기, 3 계급, 4 공적치.</summary>
        public int HeroKind { get { return _heroSel; } }
        public UiSelectBox LevelSelect { get { return _heroSelect; } }
        /// <summary>계급 모드: 계급 고르기 상자, 고른 계급 번호(없으면 -1), 공적치 맞춤 단추와 그 값.</summary>
        public UiSelectBox RankSelect { get { return _rankSelect; } }
        public int RankSel { get { return _rankSel; } }
        public UiChoiceTile MeritAlignTile { get { return _meritAlign; } }
        public bool AlignMerit { get { return _alignMerit; } }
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
            if (i == SimPage) OnSimOpen();
            if (i == ServerPage && _srvHead != null) RequestServerInfo(true);
            if (_equipPanel != null) _equipPanel.Visible = EquipMode;
            _heroSelect.Popup.Visible = false; _rankSelect.Popup.Visible = false; _petSelect.Popup.Visible = false; _itemSelect.Popup.Visible = false; _mailTitle.Popup.Visible = false; _mailPick.Popup.Visible = false; _mailDay.Popup.Visible = false; _simBox.Popup.Visible = false; _eqTier.Popup.Visible = false;
            ApplyAmountRules();
        }

        private static void Choose(List<UiChoiceTile> group, UiChoiceTile on) { foreach (UiChoiceTile t in group) t.Selected = t == on; }

        private bool OnHeroPage { get { return _pages[0].Visible; } }
        /// <summary>아이템 탭에서 "장비" 분류를 고른 상태(부위 슬롯/가방 칸이 보이고 ID/수량 칸은 숨는다).</summary>
        public bool EquipMode { get { return _pages != null && _pages[ItemPage].Visible && _kindSel == 1; } }
        /// <summary>영웅 탭 위쪽의 지금 값(레벨/경험치/계급/공적치)을 읽을 원본. 없으면 "-" 로 보인다.</summary>
        public IUiHeroSource HeroSource { get { return _hero; } set { _hero = value; } }

        /// <summary>값/수량 칸의 규칙: 영웅/판다 탭은 [적용], 재화/아이템 탭은 [더하기] [지정] 이 칸 옆에 선다. 음수(줄이기)는 영웅/판다의 경험치 모드와 재화/아이템 탭에서만 허용한다. 다른 탭은 0 이상.</summary>
        private void ApplyAmountRules()
        {
            bool eq = EquipMode;
            bool hero = OnHeroPage, pet = _pages[PetPage].Visible, cur = _pages[1].Visible, item = _pages[ItemPage].Visible && !eq, mail = _pages[MailPage].Visible, sim = _pages[SimPage].Visible || _pages[ServerPage].Visible || eq;
            if (_equipPanel != null) _equipPanel.Visible = eq;
            bool merit = hero && _heroSel == 4, rankMode = hero && _heroSel == 3;
            _amount.ReserveRight = (hero && !merit) || pet || mail ? 100 : (cur || item || merit ? 180 : 0);
            _amount.Min = (hero && _heroSel == 2) || (pet && _petSel == 2) || cur || item || merit ? -MaxAmount : 0;
            _amount.Set(_amount.Value);
            _apply.Visible = (hero && !merit) || pet;
            if (_add != null) _add.Visible = _set.Visible = cur || item || merit;
            if (_mailAdd != null) { _mailAdd.Visible = mail; RefreshMail(); }          // 생성 중(영웅 탭을 먼저 꾸밀 때)에는 아직 없다
            _amount.Visible = !sim && !rankMode;                                        // 전투력 탭은 자기 입력 칸을 쓰고, 계급 모드는 값을 쓰지 않는다
            if (_zero != null) _zero.Visible = _amount.Visible;
            if (_amountHint != null) _amountHint.Visible = _amount.Visible;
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
            {
                foreach (AdminCatalog.ItemEntry e in _cat.Items) { _mailPickIds.Add(e.Id); _mailPick.Items.Add(e.Id.ToString(CultureInfo.InvariantCulture) + "   " + e.Name); }
                foreach (AdminCatalog.Entry e in _cat.Currencies) { _mailPickIds.Add(MailEntry.CurrencyKey(e.Id)); _mailPick.Items.Add("[재화]   " + e.Name); }       // 골드, 다이아도 단품 보상으로 같이 담을 수 있다(아이템 뒤)
            }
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
                bool cur = _mailKind == MailKind.Item && MailEntry.IsCurrencyKey(id);
                left.Add(cur ? "[재화]   " + MailRewardName(id) : id.ToString(CultureInfo.InvariantCulture) + "   " + MailRewardName(id));
                right.Add(_mailKind == MailKind.Item ? _mailRewards[i].Value.ToString("N0", CultureInfo.InvariantCulture) + (cur ? "" : "개") : "");
            }
            _mailList.Fill(left, right);
            _mailDel.Enabled = _mailList.SelectedCount != 0;
        }

        /// <summary>담은 보상의 이름(고르기 목록에 있는 번호만. 없으면 "(알 수 없음)").</summary>
        private string MailRewardName(uint id)
        {
            if (_mailKind == MailKind.Item && MailEntry.IsCurrencyKey(id)) { foreach (AdminCatalog.Entry e in _cat.Currencies) if (e.Id == MailEntry.CurrencyOf(id)) return e.Name; }
            else if (_mailKind == MailKind.Item) { foreach (AdminCatalog.ItemEntry e in _cat.Items) if (e.Id == id) return e.Name; }
            else foreach (AdminCatalog.Entry e in _cat.Packages) if (e.Id == id) return e.Name;
            return "(알 수 없음)";
        }

        /// <summary>단품 보상 한 종류의 최대 수량: 아이템은 9,999개, 재화는 그 재화의 보유 상한(모르면 골드 상한).</summary>
        private long MailRewardMax(uint key)
        {
            if (!MailEntry.IsCurrencyKey(key)) return MailEntry.MaxStack;
            foreach (AdminCatalog.Entry e in _cat.Currencies) if (e.Id == MailEntry.CurrencyOf(key) && e.Max != 0) return e.Max;
            return 999999999L;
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
                long cap = MailRewardMax(id);                                        // 아이템은 9,999개, 재화는 그 재화의 보유 상한
                if (at >= 0) _mailRewards[at] = new KeyValuePair<uint, uint>(id, (uint)Math.Min(cap, _mailRewards[at].Value + q));
                else if (_mailRewards.Count >= MailEntry.MaxRewards) { _note = "보상은 8개까지 담을 수 있습니다."; return; }
                else _mailRewards.Add(new KeyValuePair<uint, uint>(id, (uint)Math.Min(cap, q)));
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
            if (_pages[1].Visible || _pages[ItemPage].Visible) return "−로 만든 값을 더하면 빼기가 됩니다. 지정은 0 이상만 됩니다.";
            if (OnHeroPage && _heroSel == 4) return "−로 만든 값을 더하면 빼기가 됩니다. 지정은 0 이상만 됩니다.";
            if (OnHeroPage || _pages[PetPage].Visible) return "경험치 모드에서만 −값으로 줄일 수 있습니다.";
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
            else if (OnHeroPage && _heroSel == 4)
                Run(AdminOp.Merit, set, 0, v, "공적치 " + (set ? "=" + v.ToString("N0", CultureInfo.InvariantCulture) : sign + mag));
            else if (_pages[ItemPage].Visible)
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
            if (_itemLabel != null) { bool eq = k == 1; _itemLabel.Visible = _itemSelect.Visible = _itemId.Visible = _itemLine.Visible = !eq; ApplyAmountRules(); }
        }

        /// <summary>[적용]: 늘 눌러 볼 수 있다(금색 그대로). 레벨/단계를 안 골랐으면 누를 때 안내 글이 나온다(ApplyHero, ApplyPet).</summary>
        private void RefreshApply()
        {
            _apply.Enabled = true;
        }

        private void SetHeroMode(int mode)
        {
            _heroSel = mode;
            _heroSelect.Popup.Visible = false; _rankSelect.Popup.Visible = false;
            ApplyAmountRules();
            if (mode == 1) { long s = _heroLevelSel == 0 ? 0 : _cat.StartExp(_heroLevelSel); _amount.Set(s < 0 ? 0 : s); }
            else _amount.Set(100);
            RefreshHero();
        }

        private void RefreshHero()
        {
            _heroLevel.Selected = _heroSel == 1; _heroExp.Selected = _heroSel == 2; _heroRank.Selected = _heroSel == 3; _heroMerit.Selected = _heroSel == 4;
            bool rank = _heroSel == 3;
            _heroSelect.Visible = _heroSel == 1; _rankSelect.Visible = rank; _meritAlign.Visible = rank;          // 레벨 고르기는 레벨 지정 모드에서만, 경험치/공적치 모드는 값/수량만 쓴다
            _heroSelLabel.Visible = _heroSel == 1 || rank;
            _heroSelLabel.Text = rank ? "계급" : "레벨";
            _heroSelect.Enabled = _heroSel == 1;
            _heroSelect.Selected = _heroLevelSel == 0 ? -1 : (int)_heroLevelSel - 1;
            _rankSelect.Selected = -1;
            for (int i = 0; i < _cat.Ranks.Count; ++i) if ((int)_cat.Ranks[i].Id == _rankSel) _rankSelect.Selected = i;
            _meritAlign.Text = "공적치도 그 계급의 필요치로 맞춤: " + (_alignMerit ? "켬" : "끔");
            _meritAlign.Selected = _alignMerit;
            RefreshApply();
        }

        private AdminCatalog.RankEntry RankEntryOf(int id)
        {
            foreach (AdminCatalog.RankEntry e in _cat.Ranks) if ((int)e.Id == id) return e;
            return null;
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
            if (_heroSel == 4) return "공적치: 값/수량을 지금 공적치에 더하거나(−는 빼기) 그 값으로 맞춥니다. 계급은 바뀌지 않습니다.";
            if (_heroSel == 3)
            {
                AdminCatalog.RankEntry re = RankEntryOf(_rankSel);
                if (re == null) return "계급을 고르세요. 레벨/공적치 조건 없이 그 계급으로 바꿉니다(강등도 됩니다).";
                return "적용하면 계급을 " + re.Name + "(" + re.Id + ")로 바꿉니다. 필요 레벨 " + re.MinLevel + ", 필요 공적치 " + re.Merit.ToString("N0", CultureInfo.InvariantCulture)
                    + (_alignMerit ? "\n공적치도 " + re.Merit.ToString("N0", CultureInfo.InvariantCulture) + " 으로 맞춥니다." : "\n공적치는 그대로 둡니다.");
            }
            if (_heroSel == 2) return "경험치: 값/수량을 지금 경험치에 더합니다. −버튼으로 음수를 만들면 줄입니다(지금 레벨 안에서 0 까지만, 레벨은 그대로).";
            if (_heroLevelSel == 0) return "레벨을 고르면 값/수량에 그 레벨의 시작 경험치가 들어갑니다.";
            long s = _cat.StartExp(_heroLevelSel), n = _cat.ExpToNext(_heroLevelSel);
            string r = "레벨 " + _heroLevelSel + (s >= 0 ? " 시작 경험치 " + s.ToString("N0", CultureInfo.InvariantCulture) + (n > 0 ? " (다음 레벨까지 " + n.ToString("N0", CultureInfo.InvariantCulture) + ")" : " (최대 레벨)") : "");
            return r + "\n적용하면 레벨 " + _heroLevelSel + ", 그 레벨 안 경험치 " + InLevelExp().ToString("N0", CultureInfo.InvariantCulture) + " 로 맞춥니다.";
        }

        private void ApplyHero()
        {
            if (_heroSel == 3)
            {
                AdminCatalog.RankEntry re = RankEntryOf(_rankSel);
                if (re == null) { _note = "계급을 먼저 고르세요."; return; }
                Run(AdminOp.Rank, true, _alignMerit ? 1u : 0u, re.Id, "계급 =" + re.Name + "(" + re.Id + ")" + (_alignMerit ? ", 공적치 =" + re.Merit.ToString("N0", CultureInfo.InvariantCulture) : ""));
                return;
            }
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

        // ---- 서버 설정 탭: 접속한 Gateway 와 거기에 연결된 존 서버들의 주소/상태를 고르고, 접속한 존 서버의 설정(zoneserver_config.json)과 지금 상태는 읽기 전용으로 자세히 보인다 ----
        private UiLabel _srvHead, _srvNote;
        private UiSelectBox _srvBox;
        private ZcServerInfoRes _srv;
        private GwServerListRes _lst;
        private int _srvSeen, _lstSeen;
        private bool _srvSent, _srvDirty = true, _srvPicked;
        private long _srvAskMs = long.MinValue;
        private uint _srvKey;                                           // 고른 서버: 0 = Gateway, 그 밖은 존 번호
        private readonly List<uint> _srvKeys = new List<uint>();        // 고르기 상자 항목마다의 키
        private readonly List<string[]> _srvLeft = new List<string[]>(), _srvRight = new List<string[]>();     // {이름, 값} 줄(왼쪽/오른쪽 열)
        private const int ServerRows = 11;
        public const long ServerRefreshMs = 2000;                       // 서버 설정 탭을 보는 동안 상태(인원, 몬스터 수, 가동 시간)를 다시 받는 간격

        private void BuildServerPage()
        {
            UiPanel p = _pages[ServerPage];
            _srvBox = new UiSelectBox(new UiRect(0, 0, PageW - 128, 28)) { Placeholder = "서버를 기다리는 중", MaxRows = 8 };
            _srvBox.Changed = delegate (int i) { if (i >= 0 && i < _srvKeys.Count) { _srvKey = _srvKeys[i]; _srvPicked = true; _srvDirty = true; } };
            p.Add(_srvBox);
            p.Add(new UiButton("새로 고침", new UiRect(PageW - 120, 2, 120, 24), delegate { RequestServerInfo(true); }));
            _srvHead = new UiLabel("", new UiRect(0, 34, PageW, 20), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, false, true));
            _srvHead.TextFn = delegate { return ServerHead(); };
            p.Add(_srvHead);
            float y0 = 60f, pitch = 26f, half = PageW / 2f;
            for (int i = 0; i < ServerRows; ++i) { AddServerRow(p, 0f, y0 + i * pitch, half - 8f, i, true); AddServerRow(p, half + 8f, y0 + i * pitch, half - 8f, i, false); }
            _srvNote = new UiLabel("", new UiRect(0, y0 + ServerRows * pitch + 4f, PageW, 34), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Left, false, true));
            _srvNote.TextFn = delegate { return ServerNote(); };
            p.Add(_srvNote);
            BuildServerRows();
        }

        private void AddServerRow(UiPanel p, float x, float y, float w, int i, bool left)
        {
            p.Add(new UiPanel(new UiRect(x, y, w, 24)) { Fill = i % 2 == 0 ? UiTheme.SurfaceAlternate : UiTheme.Surface, Border = UiTheme.BorderSlate, Radius = 3 });
            UiLabel n = new UiLabel("", new UiRect(x, y, 112, 24), new UiTextStyle(12, UiTheme.TextDim));
            n.TextFn = delegate { return ServerRowText(left, i, 0); };
            p.Add(n);
            UiLabel v = new UiLabel("", new UiRect(x + 112, y, w - 112, 24), new UiTextStyle(13, UiTheme.Text, UiAlign.Left, true));
            v.TextFn = delegate { return ServerRowText(left, i, 1); };
            p.Add(v);
        }

        private string ServerRowText(bool left, int i, int k) { List<string[]> l = left ? _srvLeft : _srvRight; return i < l.Count ? l[i][k] : ""; }

        private static void Row(List<string[]> l, string name, string value) { l.Add(new[] { name, value }); }
        private static string OnOff(bool on) { return on ? "켜짐" : "꺼짐"; }
        private static string F0(float v) { return v.ToString("0.#", CultureInfo.InvariantCulture); }
        private static string ZoneKindName(byte k) { return k == 1 ? "필드" : k == 2 ? "마을" : k == 3 ? "던전" : k.ToString(CultureInfo.InvariantCulture); }
        private static string ServerTime(ulong unix) { return unix == 0 ? "-" : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        private static string Addr(string ip, uint port) { return string.IsNullOrEmpty(ip) ? "-" : ip + ":" + port.ToString(CultureInfo.InvariantCulture); }
        private static string Ms(uint us) { return (us / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " ms"; }

        /// <summary>가동 시간 글: 1일 2시간 3분 4초(앞의 0 단위는 생략).</summary>
        public static string Uptime(uint sec)
        {
            uint d = sec / 86400, h = sec / 3600 % 24, m = sec / 60 % 60, s = sec % 60;
            string t = d > 0 ? d + "일 " + h + "시간 " + m + "분 " + s + "초" : h > 0 ? h + "시간 " + m + "분 " + s + "초" : m > 0 ? m + "분 " + s + "초" : s + "초";
            return t;
        }

        private GwServerListRes ListOk { get { return _lst != null && _lst.Ok ? _lst : null; } }
        private ZcServerInfoRes ZoneOk { get { return _srv != null && _srv.Ok ? _srv : null; } }

        /// <summary>지금 들어가 있는 존 번호: 서버 목록 창구가 알면 그 값, 아니면 존 서버가 알려 준 번호.</summary>
        private uint MyZone
        {
            get
            {
                IUiServerListSource ls = _src as IUiServerListSource;
                if (ls != null && ls.MyZoneId != 0) return ls.MyZoneId;
                return ZoneOk != null ? ZoneOk.ZoneId : 0;
            }
        }

        /// <summary>고르기 상자의 항목과 고른 서버를 최신 결과에 맞춘다. 사용자가 고른 적이 없으면 접속한 존을 고른다.</summary>
        private void RebuildServerItems()
        {
            GwServerListRes L = ListOk; ZcServerInfoRes Z = ZoneOk;
            IUiServerListSource ls = _src as IUiServerListSource;
            uint mine = MyZone;
            _srvKeys.Clear(); _srvBox.Items.Clear();
            if (L != null)
            {
                string addr = ls != null ? ls.ConnectedAddress : "";
                _srvKeys.Add(0); _srvBox.Items.Add("게이트웨이   " + (string.IsNullOrEmpty(addr) ? Addr(L.ClientIp, L.ClientPort) : addr));
                foreach (GwServerListEntry z in L.Zones)
                {
                    _srvKeys.Add(z.ZoneId);
                    _srvBox.Items.Add("존 " + z.ZoneId + "   " + z.Name + "   (" + ZoneKindName(z.Kind) + ")   " + Addr(z.Ip, z.Port) + (z.ZoneId == mine ? "   ◀ 접속 중" : ""));
                }
            }
            else if (Z != null) { _srvKeys.Add(Z.ZoneId); _srvBox.Items.Add("존 " + Z.ZoneId + "   " + Z.Name + "   (" + ZoneKindName(Z.Kind) + ")   ◀ 접속 중"); }
            int idx = _srvPicked ? _srvKeys.IndexOf(_srvKey) : -1;
            if (idx < 0) idx = _srvKeys.IndexOf(mine);
            if (idx < 0 && _srvKeys.Count > 0) idx = 0;
            _srvBox.Selected = idx;
            _srvKey = idx >= 0 ? _srvKeys[idx] : 0;
            _srvBox.Placeholder = _lst == null && _srv == null ? "서버를 기다리는 중" : "서버 정보를 받을 수 없습니다";
        }

        /// <summary>고른 서버의 {이름, 값} 줄을 만든다. 받은 것이 없으면 접속한 존의 줄 이름만 "-" 값으로 보인다.</summary>
        private void BuildServerRows()
        {
            _srvLeft.Clear(); _srvRight.Clear();
            GwServerListRes L = ListOk; ZcServerInfoRes Z = ZoneOk;
            if (L != null && _srvKey == 0)
            {
                IUiServerListSource ls = _src as IUiServerListSource;
                string conn = ls != null ? ls.ConnectedAddress : "";
                Row(_srvLeft, "서버", L.Name); Row(_srvLeft, "접속한 주소", string.IsNullOrEmpty(conn) ? "-" : conn);
                Row(_srvLeft, "클라이언트 포트", Addr(L.ClientIp, L.ClientPort)); Row(_srvLeft, "존 서버 포트", Addr(L.ZoneIp, L.ZonePort));
                Row(_srvLeft, "접속 클라이언트", L.Clients + " / " + L.MaxClients); Row(_srvLeft, "연결된 존 서버", L.ZoneSessions + " / " + L.MaxZoneSessions);
                Row(_srvLeft, "가동 시간", Uptime(L.UptimeSec)); Row(_srvLeft, "서버 시각(UTC)", ServerTime(L.ServerUnix));
                Row(_srvRight, "계정 인증", OnOff(L.Has(GwServerListRes.FlagAccountAuth))); Row(_srvRight, "존 서버 인증", OnOff(L.Has(GwServerListRes.FlagZoneAuth)));
                Row(_srvRight, "하트비트 제한", L.HeartbeatTimeoutMs + " ms"); Row(_srvRight, "클라 초당 패킷", L.ClientMaxPacketsPerSec == 0 ? "제한 없음" : L.ClientMaxPacketsPerSec.ToString(CultureInfo.InvariantCulture));
                return;
            }
            uint key = L == null && Z != null ? Z.ZoneId : _srvKey;
            GwServerListEntry e = L != null && key != 0 ? L.Zone(key) : null;
            ZcServerInfoRes d = Z != null && Z.ZoneId == key ? Z : null;
            if (d != null || e == null)
            {
                // 접속한 존: 설정과 지금 상태 전부. 받은 것이 없으면 이름만 보인다.
                Row(_srvLeft, "서버 이름", d != null ? d.Name : "-"); Row(_srvLeft, "존", d != null ? d.ZoneId + "  (" + ZoneKindName(d.Kind) + ")" : "-");
                if (e != null) Row(_srvLeft, "주소", Addr(e.Ip, e.Port));
                Row(_srvLeft, "접속 인원", d != null ? d.Players + " / " + (d.Capacity == 0 ? "제한 없음" : d.Capacity.ToString(CultureInfo.InvariantCulture)) : "-");
                Row(_srvLeft, "몬스터 수", d != null ? d.Monsters + " / 최대 " + d.MaxMonsters : "-"); Row(_srvLeft, "가동 시간", d != null ? Uptime(d.UptimeSec) : "-");
                Row(_srvLeft, "서버 시각(UTC)", d != null ? ServerTime(d.ServerUnix) : "-");
                Row(_srvLeft, "입장 최소 레벨", d != null ? (d.EntryMinLevel == 0 ? "제한 없음" : d.EntryMinLevel.ToString(CultureInfo.InvariantCulture)) : "-");
                Row(_srvLeft, "영역", d != null ? F0(d.MinX) + "," + F0(d.MinY) + " ~ " + F0(d.MaxX) + "," + F0(d.MaxY) : "-");
                Row(_srvLeft, "시작 위치", d != null ? F0(d.SpawnX) + ", " + F0(d.SpawnY) : "-");
                Row(_srvRight, "틱 간격", d != null ? d.TickMs + " ms" : "-"); Row(_srvRight, "몬스터 판단 간격", d != null ? d.MonsterThinkMs + " ms" : "-");
                Row(_srvRight, "AOI 칸 크기", d != null ? F0(d.CellSize) : "-"); Row(_srvRight, "부활 대기", d != null ? d.RespawnDelayMs + " ms" : "-");
                Row(_srvRight, "부활 무적", d != null ? d.RespawnInvulnMs + " ms" : "-");
                Row(_srvRight, "메트릭 주기", d != null ? (d.MetricsMs == 0 ? "남기지 않음" : d.MetricsMs + " ms") : "-");
                Row(_srvRight, "자유 PvP", d != null ? OnOff(d.Has(ZcServerInfoRes.FlagPvp)) : "-"); Row(_srvRight, "결투 신청", d != null ? OnOff(d.Has(ZcServerInfoRes.FlagDuel)) : "-");
                Row(_srvRight, "요청 빈도 제한", d != null ? OnOff(d.Has(ZcServerInfoRes.FlagGuard)) : "-"); Row(_srvRight, "관리 명령", d != null ? OnOff(d.Has(ZcServerInfoRes.FlagAdmin)) : "-");
                return;
            }
            // 다른 존(또는 설정을 못 받은 접속 존): Gateway 가 아는 것만
            Row(_srvLeft, "서버 이름", e.Name); Row(_srvLeft, "존", e.ZoneId + "  (" + ZoneKindName(e.Kind) + ")"); Row(_srvLeft, "주소", Addr(e.Ip, e.Port));
            Row(_srvLeft, "접속 인원", e.Active + " / " + (e.Capacity == 0 ? "제한 없음" : e.Capacity.ToString(CultureInfo.InvariantCulture))); Row(_srvLeft, "보고 인원", e.Reported.ToString(CultureInfo.InvariantCulture));
            Row(_srvRight, "마지막 틱", Ms(e.LastTickUs)); Row(_srvRight, "최대 틱", Ms(e.MaxTickUs));
            Row(_srvRight, "하트비트", (e.HeartbeatAgeMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "초 전");
        }

        private string ServerHead()
        {
            IUiServerInfoSource src = _src as IUiServerInfoSource;
            if (src == null) return "이 창구는 서버 설정을 받을 수 없습니다";
            GwServerListRes L = ListOk; ZcServerInfoRes Z = ZoneOk;
            if (_srv == null && _lst == null) return _srvSent ? "서버에 물어보는 중…" : "서버에 연결되어 있지 않습니다";
            if (L == null && Z == null) return "이 서버는 관리 명령이 꺼져 있어 설정을 보여 주지 않습니다 (AdminCommands)";
            if (L != null && _srvKey == 0) return "게이트웨이  (연결된 존 서버 " + L.ZoneSessions + "곳)";
            if (Z != null && Z.ZoneId == (L == null ? Z.ZoneId : _srvKey)) return "접속한 서버: " + Z.Name + "  (존 " + Z.ZoneId + ")";
            GwServerListEntry e = L != null ? L.Zone(_srvKey) : null;
            return e != null ? "존 " + e.ZoneId + "  " + e.Name + (e.ZoneId == MyZone ? "  (접속 중, 설정은 관리 명령이 꺼져 있어 숨김)" : "  (Gateway 가 아는 정보만)") : "";
        }

        private string ServerNote()
        {
            string a = "서버의 관리 명령(AdminCommands)이 켜져 있어야 볼 수 있습니다(Gateway 목록은 Gateway 설정, 존 설정은 존 서버 설정). 비밀값(AuthSecret)은 보내지 않습니다.";
            if (ListOk == null) return a;
            return a + "\n존 서버 주소는 Gateway 가 본 연결 주소(포트는 존 서버가 연결한 쪽 포트)입니다. 다른 존의 설정은 그 존에 들어가야 볼 수 있습니다.";
        }

        /// <summary>서버 설정을 다음 프레임에 바로 다시 요청하게 한다(탭을 열 때, [새로 고침]).</summary>
        private void RequestServerInfo(bool now) { _srvAskMs = long.MinValue; }

        /// <summary>서버 설정 탭의 매 프레임 일: 새 결과를 받고, 보는 동안 2 초마다 다시 요청한다.</summary>
        public void ServerTick(long now)
        {
            IUiServerInfoSource src = _src as IUiServerInfoSource;
            if (src == null) return;
            IUiServerListSource ls = _src as IUiServerListSource;
            int seq; ZcServerInfoRes r = src.ServerInfo(out seq);
            if (seq != _srvSeen) { _srvSeen = seq; _srv = r; _srvDirty = true; }
            if (ls != null) { int q; GwServerListRes l = ls.ServerList(out q); if (q != _lstSeen) { _lstSeen = q; _lst = l; _srvDirty = true; } }
            if (_srvAskMs == long.MinValue || now - _srvAskMs >= ServerRefreshMs)
            {
                bool a = src.SendServerInfo(), b = ls != null && ls.SendServerList();
                _srvSent = a || b; _srvAskMs = now;
            }
            if (_srvDirty) { _srvDirty = false; RebuildServerItems(); BuildServerRows(); }
        }

        /// <summary>서버 설정 탭 시험용 접근: 마지막으로 받은 서버 설정/목록(없으면 null), 머리 글, 고르기 상자.</summary>
        public ZcServerInfoRes ServerInfoShown { get { return _srv; } }
        public GwServerListRes ServerListShown { get { return _lst; } }
        public string ServerHeadText { get { return ServerHead(); } }
        public UiSelectBox ServerSelect { get { return _srvBox; } }

        // ---- 전투력 탭: 입력(레벨/판다/계급/스킬 수/가중치)을 고르고 값을 바꾸면 서버가 계산 과정을 돌려준다(읽기 전용) ----
        private const int ItemPage = 2, PetPage = 3, OtherPage = 4, MailPage = 5, SimPage = 6, ServerPage = 7;      // 탭 순서(TabNames)와 같다. 장비는 따로 탭이 없고 아이템 탭의 "장비" 분류가 쓴다
        private int _eqSlotSel;
        private int _eqItem;                                                       // 가방에서 고른 장비의 단계(0 = 고르지 않음)
        private UiSelectBox _eqTier;
        private UiEquipBag _eqBag;
        private readonly UiEquipSlot[] _eqSlots = new UiEquipSlot[EquipNames.Slots];
        private IUiEquipSource _equip;
        private static readonly UiEquipInfo _noEquip = new UiEquipInfo();
        /// <summary>장비 탭의 슬롯과 가방이 읽는 장비 현황(없으면 빈 슬롯과 빈 가방이 보인다).</summary>
        public IUiEquipSource EquipSource { get { return _equip; } set { _equip = value; } }
        private UiEquipInfo EquipInfo() { return _equip == null ? _noEquip : _equip.Get(); }
        public UiEquipSlot EquipSlotAt(int i) { return _eqSlots[i]; }
        public UiEquipBag EquipBag { get { return _eqBag; } }
        /// <summary>아이템 탭의 장비 분류에서 고른 부위(0~4).</summary>
        public int EquipSlotSel { get { return _eqSlotSel; } }
        private UiButton _eqGive, _eqWear, _eqOff;
        public UiButton EquipGiveButton { get { return _eqGive; } }
        public UiButton EquipWearButton { get { return _eqWear; } }
        public UiButton EquipOffButton { get { return _eqOff; } }
        public UiSelectBox EquipTierBox { get { return _eqTier; } }

        private void ChooseEquipItem(int tier) { _eqItem = tier; if (_eqBag != null) _eqBag.Selected = tier; }

        private void SelectEquipSlot(int sel)
        {
            _eqSlotSel = sel;
            _eqItem = 0;
            for (int i = 0; i < _eqSlots.Length; ++i) _eqSlots[i].Selected = sel == i;
            if (_eqBag != null) _eqBag.Selected = 0;
        }

        /// <summary>
        /// 아이템 탭의 "장비" 분류: 위에서 아래로 부위 슬롯 5칸(입은 장비 아이콘) - 지급할 단계와 [지급] - 갖고 있는 장비 가방 - [장착] [해제].
        /// 부위를 고르고 [지급]을 누를 때마다 그 부위 장비가 한 개씩(낮은 단계부터) 늘어난다. 단계를 직접 고르면 그 단계를 지급한다.
        /// 가방에서 하나를 골라 [장착]하면 그 부위에 입고 있던 장비는 벗겨지고 그것으로 바뀐다.
        /// </summary>
        private void BuildEquipPanel()
        {
            UiPanel p = _equipPanel = _pages[ItemPage].Add(new UiPanel(new UiRect(0, 76, PageW, 296)) { Fill = 0, Border = 0 });
            for (int i = 0; i < EquipNames.Slots; ++i)                       // 부위 슬롯: 입은 장비의 아이콘으로 채워지고, 누르면 그 부위가 골라진다
            {
                int k = i;
                _eqSlots[i] = new UiEquipSlot(i, new UiRect(i * ((PageW - 96f) / 4f + 0f), 0, 96, 78), delegate { return EquipInfo(); }) { Click = delegate { SelectEquipSlot(k); } };
                p.Add(_eqSlots[i]);
            }
            p.Add(new UiLabel("단계", new UiRect(0, 90, 44, 28), new UiTextStyle(12, UiTheme.TextDim)));
            _eqTier = new UiSelectBox(new UiRect(44, 88, PageW - 152f, 28)) { Placeholder = "단계를 고르세요" };
            _eqTier.Items.Add("자동 (다음 단계)");
            for (int t = 0; t < EquipNames.Tiers; ++t) _eqTier.Items.Add((t + 1) + "  " + EquipNames.Tier[t]);
            _eqTier.Selected = 0;
            p.Add(_eqTier);
            _eqGive = p.Add(new UiButton("지급", new UiRect(PageW - 100f, 84, 100, 36), delegate
            {
                int tier = (int)EquipTierArg();
                if (tier == 0) { _note = EquipNames.SlotName(_eqSlotSel) + "은(는) 모든 단계를 이미 갖고 있습니다."; return; }
                ChooseEquipItem(tier);                                        // 지급한 것을 바로 장착할 수 있게 골라 둔다
                Run(AdminOp.EquipGive, true, (uint)_eqSlotSel, tier, EquipSlotText() + " " + EquipTierText() + " 지급");
            })) as UiButton;
            _eqGive.Style = UiButtonStyle.Primary;

            p.Add(new UiLabel("", new UiRect(0, 128, PageW, 20), new UiTextStyle(12, UiTheme.Accent, UiAlign.Left, true)) { TextFn = delegate { return EquipBagHead(); } });
            _eqBag = new UiEquipBag(new UiRect(0, 150, PageW, 82), delegate { return EquipInfo(); }, delegate { return _eqSlotSel; });
            _eqBag.Click = delegate (int tier) { ChooseEquipItem(tier); };
            p.Add(_eqBag);

            float bw = (PageW - 8f) / 2f;
            _eqWear = p.Add(new UiButton("장착", new UiRect(0, 244, bw, 44), delegate
            {
                if (_eqItem == 0) { _note = "가방에서 장착할 장비를 먼저 고르세요."; return; }
                Run(AdminOp.Equip, true, (uint)_eqSlotSel, _eqItem, EquipSlotText() + " " + EquipNames.TierName(_eqItem) + "(" + _eqItem + ") 장착");
            })) as UiButton;
            _eqWear.Style = UiButtonStyle.Primary;
            _eqOff = p.Add(new UiButton("해제", new UiRect(bw + 8, 244, bw, 44), delegate { Run(AdminOp.Equip, true, (uint)_eqSlotSel, 0, EquipSlotText() + " 해제"); })) as UiButton;
            p.Visible = false;
            SelectEquipSlot(0);
        }

        private string EquipBagHead()
        {
            UiEquipInfo i = EquipInfo();
            int worn = i.Known ? i.Worn[_eqSlotSel] : 0;
            return "갖고 있는 " + EquipNames.SlotName(_eqSlotSel) + (worn != 0 ? "   (입고 있음: " + EquipNames.ItemName(_eqSlotSel, worn) + ")" : "");
        }

        /// <summary>그 부위에서 아직 없는 가장 낮은 단계(모두 갖고 있으면 0, 현황을 모르면 1).</summary>
        private int NextEquipTier(int slot)
        {
            UiEquipInfo i = EquipInfo();
            if (!i.Known) return 1;
            for (int t = 1; t <= EquipNames.Tiers; ++t) if ((i.Owned[slot] & (1 << t)) == 0) return t;
            return 0;
        }

        /// <summary>[지급]이 줄 단계: 단계를 직접 골랐으면 그것, "자동"이면 다음 단계.</summary>
        private long EquipTierArg() { int i = _eqTier.Selected; return i > 0 ? i : NextEquipTier(_eqSlotSel); }
        private string EquipSlotText() { return EquipNames.SlotName(_eqSlotSel); }
        private string EquipTierText() { return EquipNames.TierName((int)EquipTierArg()) + "(" + EquipTierArg() + ")"; }

        private const int SimInputs = 18, SimWeights = 6;                        // 입력 18칸: 레벨, 판다 단계, 판다 레벨, 계급, 스킬 수, 가중치 6(5~10), 장비 단계 5(11~15), 장신구 종류(16), 장신구 단계(17)
        private const int SimW0 = 5, SimW1 = 10, SimEq0 = 11, SimAccKind = 16, SimAccTier = 17;
        private const int SimCols = 5;                                            // 입력 칸 단추는 한 줄에 5개
        private static readonly string[] SimNames = { "레벨", "판다 단계", "판다 레벨", "계급", "스킬 수", "공격 가중치", "방어 가중치", "체력 가중치", "MP 가중치", "회복 가중치", "스킬 가중치", "무기 단계", "갑옷 단계", "투구 단계", "신발 단계", "장갑 단계", "장신구 종류", "장신구 단계" };
        private static readonly string[] SimShort = { "레벨", "판다 단계", "판다 레벨", "계급", "스킬 수", "공격 ×", "방어 ×", "체력 ×", "MP ×", "회복 ×", "스킬 ×", "무기", "갑옷", "투구", "신발", "장갑", "장신구", "장신구" };
        private static readonly string[] TermNames = { "공격(초당)", "방어", "체력", "MP", "회복", "스킬", "합계" };
        private const long SimWeightScale = 100;                                  // 가중치 칸의 값은 0.01 단위 정수(50 = 0.5)
        private readonly long[] _simVal = new long[SimInputs];
        private readonly long[] _wBase = new long[SimWeights];                    // 서버가 알려 준 원래 가중치(0.01 단위). 다르게 바꾼 가중치만 덮어쓰기로 보낸다
        private bool _wBaseKnown;
        private readonly List<UiChoiceTile> _simTiles = new List<UiChoiceTile>();
        private readonly List<UiLabel> _deltaCells = new List<UiLabel>();
        private UiNumberField _simField;
        private UiSelectBox _simBox;                                               // 값이 정해진 입력(레벨/판다 단계/판다 레벨/계급)은 고르기 상자로 고른다
        private readonly List<long> _simOpt = new List<long>();                     // 고르기 상자 항목별 실제 값
        private UiLabel _simFieldLabel, _simHead;
        private int _simSel;
        private int _simSeen;
        private bool _simInitPending, _simDirty;
        private long _simLastSent;
        private ZcCombatSimRes _simRes;

        private long SimMin(int i) { return i == 0 ? 1 : 0; }
        private long SimMax(int i)
        {
            switch (i)
            {
                case 0: return Math.Max(1, _cat.HeroMaxLevel);
                case 1: { long m = 0; foreach (AdminCatalog.Entry e in _cat.PetTiers) m = Math.Max(m, e.Id); return Math.Max(m, 1); }
                case 2: return Math.Max(1, _cat.PetMaxLevel);
                case 3: return _cat.Ranks.Count == 0 ? 99 : _cat.Ranks.Count - 1;
                case 4: return 1000;
                default: return 1000000L * SimWeightScale;
            }
        }

        private static string SimNumber(int i, long v)
        {
            if (i >= SimW0 && i <= SimW1) return (v / (double)SimWeightScale).ToString("0.##", CultureInfo.InvariantCulture);
            return v.ToString("N0", CultureInfo.InvariantCulture);
        }

        private string SimTileText(int i)
        {
            long v = _simVal[i];
            if (i == 1 && v == 0) return SimShort[i] + " 없음";
            if (i == 2 && _simVal[1] == 0) return SimShort[i] + " -";
            if (i >= SimEq0 && i < SimEq0 + ZcEquipNotify.Slots) return SimShort[i] + " " + (v == 0 ? "없음" : EquipNames.TierName((int)v));
            if (i == SimAccKind) return _simVal[SimAccTier] == 0 ? "종류 -" : "종류 " + AccessoryNames.KindName((int)v);
            if (i == SimAccTier) return SimShort[i] + " " + (v == 0 ? "없음" : EquipNames.TierName((int)v));
            return SimShort[i] + " " + SimNumber(i, v);
        }

        private const float SimRowH = 14f;                                        // 전투력 탭 표의 줄 높이

        private UiLabel Cell(UiPanel p, float x, float y, float w, Func<string> fn, UiAlign align, int argb)
        {
            UiLabel l = new UiLabel("", new UiRect(x, y, w, SimRowH), new UiTextStyle(11, argb, align));
            l.TextFn = fn;
            p.Add(l);
            return l;
        }

        private static string Num(double v) { return v.ToString("N1", CultureInfo.InvariantCulture); }
        private static string Signed(double v) { return v == 0 ? "0" : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("N1", CultureInfo.InvariantCulture); }

        /// <summary>시험 탭의 입력 묶음: 이름과 그 묶음에 드는 입력 번호(SimNames 순서). 한 묶음이 한 줄이다.</summary>
        private static readonly string[] SimGroupNames = { "기본", "판다", "가중치", "장비", "장신구" };
        private static readonly int[][] SimGroups = { new[] { 0, 3, 4 }, new[] { 1, 2 }, new[] { 5, 6, 7, 8, 9, 10 }, new[] { 11, 12, 13, 14, 15 }, new[] { 16, 17 } };

        /// <summary>점수 차이의 색(늘면 초록, 줄면 빨강, 그대로면 합계는 금색/나머지는 글자색).</summary>
        private int SimDeltaColor(int row)
        {
            double d = _simRes == null || _simRes.Result != 0 ? 0 : row == 6 ? (double)_simRes.Simulated.Total - _simRes.Current.Total : _simRes.Simulated.Terms[row] - _simRes.Current.Terms[row];
            return d > 0 ? UiTheme.Good : d < 0 ? UiTheme.Bad : row == 6 ? UiTheme.Gold : UiTheme.Text;
        }

        private void BuildSimPage()
        {
            UiPanel p = _pages[SimPage];
            // 맨 위: 시험한 최종 전투력을 크게(지금 값과 차이를 옆에)
            p.Add(new UiSimBanner(new UiRect(0, 0, PageW, 72), delegate { return SimCell(6, true); }, delegate { return SimCell(6, false); }, delegate { return SimDelta(6); }, delegate { return SimDeltaColor(6); }));
            _simHead = new UiLabel("", new UiRect(0, 78, PageW - 128, 18), new UiTextStyle(11, UiTheme.TextDim));
            _simHead.TextFn = delegate { return SimHead(); };
            p.Add(_simHead);
            p.Add(new UiButton("현재 값으로", new UiRect(PageW - 120, 76, 120, 22), delegate { InitSim(); }));

            // 입력 단추를 묶음(기본 / 판다 / 가중치 / 장비 / 장신구)별로 한 줄씩. 단추 번호(= SimTiles 의 번호)는 입력 번호 그대로다
            float gy = 104f, th = 28f, pitch = 34f, lw = 70f;
            UiChoiceTile[] tiles = new UiChoiceTile[SimInputs];
            for (int g = 0; g < SimGroups.Length; ++g)
            {
                int[] ids = SimGroups[g];
                p.Add(new UiLabel(SimGroupNames[g], new UiRect(0, gy + g * pitch + 5f, lw - 6f, 18), new UiTextStyle(12, UiTheme.Accent, UiAlign.Left, true)));
                float tw = (PageW - lw - (ids.Length - 1) * 4f) / ids.Length;
                for (int j = 0; j < ids.Length; ++j)
                {
                    int k = ids[j];
                    tiles[k] = new UiChoiceTile(SimShort[k], new UiRect(lw + j * (tw + 4f), gy + g * pitch, tw, th), delegate { SelectSim(k); }) { FontSize = 12 };
                }
            }
            for (int i = 0; i < SimInputs; ++i) { p.Add(tiles[i]); _simTiles.Add(tiles[i]); }

            float fy = gy + SimGroups.Length * pitch + 4f;                          // 고른 입력의 이름 / 값 칸
            _simFieldLabel = new UiLabel("", new UiRect(0, fy, PageW, 16), new UiTextStyle(12, UiTheme.Gold));
            _simFieldLabel.TextFn = delegate { return SimFieldText(); };
            p.Add(_simFieldLabel);
            _simField = new UiNumberField("값", new UiRect(0, fy + 18f, PageW, 52), 0, 100, 0, new long[] { -100, -10, -1, 1, 10, 100 });
            p.Add(_simField);
            _simBox = new UiSelectBox(new UiRect(0, fy + 30f, PageW, 28)) { Visible = false };
            _simBox.Changed = delegate (int i) { if (i >= 0 && i < _simOpt.Count && !_simInitPending) { _simVal[_simSel] = _simOpt[i]; _simDirty = true; } };
            p.Add(_simBox);

            // 아래: 왼쪽에 항목별 점수(시험 / 지금 / 차이), 오른쪽에 단계별 능력치
            float y = fy + 18f + 52f + 10f;
            float[] lx = { 0, 92, 150, 208 }, lwid = { 90, 56, 56, 56 };
            string[] lcols = { "항목(점수)", "시험", "지금", "차이" };
            for (int c = 0; c < 4; ++c) { int cc = c; Cell(p, lx[c], y, lwid[c], delegate { return lcols[cc]; }, c == 0 ? UiAlign.Left : UiAlign.Right, UiTheme.TextDim); }
            for (int r = 0; r < 7; ++r)
            {
                int row = r;
                float ry = y + SimRowH * (r + 1);
                int c0 = r == 6 ? UiTheme.Gold : UiTheme.Text;
                Cell(p, lx[0], ry, lwid[0], delegate { return TermNames[row]; }, UiAlign.Left, c0);
                Cell(p, lx[1], ry, lwid[1], delegate { return SimCell(row, true); }, UiAlign.Right, c0);
                Cell(p, lx[2], ry, lwid[2], delegate { return SimCell(row, false); }, UiAlign.Right, c0);
                _deltaCells.Add(Cell(p, lx[3], ry, lwid[3], delegate { return SimDelta(row); }, UiAlign.Right, c0));
            }

            string[] cols = { "단계", "체력", "공격", "방어", "MP" };
            float rx0 = 260f;
            float[] cx = { rx0, rx0 + 92, rx0 + 136, rx0 + 180, rx0 + 224 }, cw = { 90, 44, 44, 44, 44 };
            for (int c = 0; c < 5; ++c) { int cc = c; Cell(p, cx[c], y, cw[c], delegate { return cols[cc]; }, c == 0 ? UiAlign.Left : UiAlign.Right, UiTheme.TextDim); }
            string[] rows = { "기본", "레벨 배율", "+ 판다", "+ 장비·장신구", "+ 계급 = 최종" };
            for (int r = 0; r < rows.Length; ++r)
                for (int c = 0; c < 5; ++c)
                {
                    int rr = r, cc = c;
                    Cell(p, cx[c], y + SimRowH * (r + 1), cw[c], delegate { return cc == 0 ? rows[rr] : StageCell(rr, cc); }, c == 0 ? UiAlign.Left : UiAlign.Right, r == rows.Length - 1 ? UiTheme.Gold : UiTheme.Text);
                }

            for (int i = 0; i < SimInputs; ++i) _simVal[i] = i == 0 ? 1 : 0;
            SelectSim(0);
        }

        private string SimHead()
        {
            if (_simRes != null && _simRes.Result != 0) return "서버: " + ZcAdminRes.Text(_simRes.Result);
            if (_simInitPending) return "영웅의 현재 값을 받는 중…";
            return "입력을 고르고 값을 바꾸면 바로 다시 계산합니다(읽기 전용: 캐릭터는 바뀌지 않습니다).";
        }

        private string SimFieldText()
        {
            string s = SimNames[_simSel];
            if (_simSel == 3)
            {
                AdminCatalog.RankEntry e = RankEntryOf((int)_simVal[3]);
                if (e != null) s += " = " + e.Name;
            }
            else if (_simSel == 1 && _simVal[1] != 0)
                foreach (AdminCatalog.Entry e in _cat.PetTiers) if (e.Id == (uint)_simVal[1]) s += " = " + e.Name;
            else if (_simSel >= SimEq0 && _simSel < SimEq0 + ZcEquipNotify.Slots && _simVal[_simSel] != 0)
                s += " = " + EquipNames.ItemName(_simSel - SimEq0, (int)_simVal[_simSel]);
            else if (_simSel == SimAccKind && _simVal[SimAccTier] != 0)
                s += " = " + AccessoryNames.KindName((int)_simVal[SimAccKind]);
            else if (_simSel == SimAccTier && _simVal[SimAccTier] != 0)
                s += " = " + AccessoryNames.ItemName((int)_simVal[SimAccKind], (int)_simVal[SimAccTier]);
            if (_simSel == 2) s += "   (단계가 없으면 쓰지 않음)";
            if (_simSel >= SimW0 && _simSel <= SimW1) s += "   (0.01 단위 정수: 50 = 0.5)";
            if (_simSel == SimAccKind) s += "   (장신구 단계가 없음이면 쓰지 않음)";
            return s;
        }

        /// <summary>정해진 값 중에서 고르는 입력(레벨/판다 단계/판다 레벨/계급/장비 단계/장신구 종류·단계)인가.</summary>
        private bool SimIsChoice(int i) { return (i >= 0 && i <= 3 && !(i == 3 && _cat.Ranks.Count == 0)) || i >= SimEq0; }     // 계급표가 없으면 계급도 숫자 칸으로 쓴다

        /// <summary>고르기 상자의 항목을 입력 i 에 맞게 채운다(항목 글, 실제 값). 값이 없는 표(계급표 없음 등)면 비워 둔다.</summary>
        private void FillSimOptions(int i)
        {
            _simBox.Items.Clear(); _simOpt.Clear(); _simBox.Selected = -1;
            switch (i)
            {
                case 0:
                    _simBox.Placeholder = "레벨을 고르세요";
                    for (uint lv = 1; lv <= Math.Max(1, _cat.HeroMaxLevel); ++lv) { _simBox.Items.Add("레벨 " + lv); _simOpt.Add(lv); }
                    break;
                case 1:
                    _simBox.Placeholder = "판다 단계를 고르세요";
                    _simBox.Items.Add("없음 (장착 안 함)"); _simOpt.Add(0);
                    foreach (AdminCatalog.Entry e in _cat.PetTiers) { _simBox.Items.Add(e.Id + "  " + e.Name); _simOpt.Add(e.Id); }
                    break;
                case 2:
                    _simBox.Placeholder = "판다 레벨을 고르세요";
                    for (uint lv = 1; lv <= Math.Max(1, _cat.PetMaxLevel); ++lv) { _simBox.Items.Add("판다 레벨 " + lv); _simOpt.Add(lv); }
                    break;
                case 3:
                    _simBox.Placeholder = "계급을 고르세요";
                    foreach (AdminCatalog.RankEntry rk in _cat.Ranks) { _simBox.Items.Add(rk.Id + "  " + rk.Name + "     레벨 " + rk.MinLevel + ", 공적치 " + rk.Merit.ToString("N0", CultureInfo.InvariantCulture)); _simOpt.Add(rk.Id); }
                    break;
            }
            if (i >= SimEq0 && i < SimEq0 + ZcEquipNotify.Slots)
            {
                _simBox.Placeholder = EquipNames.SlotName(i - SimEq0) + " 단계를 고르세요";
                _simBox.Items.Add("없음 (안 입음)"); _simOpt.Add(0);
                for (uint t = 1; t <= EquipNames.Tiers; ++t) { _simBox.Items.Add(t + "  " + EquipNames.ItemName(i - SimEq0, (int)t)); _simOpt.Add(t); }
            }
            else if (i == SimAccKind)
            {
                _simBox.Placeholder = _cat.Accessories.Enabled ? "장신구 종류를 고르세요" : "장신구표가 없습니다 (뷰어 GameData 폴더에 Accessory.json 이 있어야 합니다)";
                for (int k = 0; k < GameViewer.Core.Logic.AccessoryTable.Kinds; ++k) if (_cat.Accessories.HasKind(k)) { _simBox.Items.Add(k + "  " + AccessoryNames.KindName(k)); _simOpt.Add((uint)k); }
            }
            else if (i == SimAccTier)
            {
                _simBox.Placeholder = "장신구 단계를 고르세요";
                _simBox.Items.Add("없음 (안 낌)"); _simOpt.Add(0);
                if (_cat.Accessories.Enabled)
                    for (uint t = 1; t <= EquipNames.Tiers; ++t) { _simBox.Items.Add(t + "  " + EquipNames.TierName((int)t)); _simOpt.Add(t); }
            }
            SyncSimBox();
        }

        /// <summary>현재 입력 값에 맞는 항목을 고른 것으로 표시한다(목록에 없는 값이면 고른 것 없음).</summary>
        private void SyncSimBox()
        {
            if (!SimIsChoice(_simSel)) return;
            int at = -1;
            for (int k = 0; k < _simOpt.Count; ++k) if (_simOpt[k] == _simVal[_simSel]) { at = k; break; }
            _simBox.Selected = at;
        }

        private void SelectSim(int i)
        {
            _simSel = i;
            for (int k = 0; k < _simTiles.Count; ++k) _simTiles[k].Selected = k == i;
            bool choice = SimIsChoice(i);
            _simBox.Visible = choice; _simField.Visible = !choice; _simBox.Popup.Visible = false;
            if (choice) { FillSimOptions(i); return; }
            _simField.Min = SimMin(i); _simField.Max = SimMax(i);
            _simField.Format = i >= SimW0 && i <= SimW1 ? (Func<long, string>)delegate (long v) { return SimNumber(SimW0, v); } : delegate (long v) { return SimNumber(0, v); };
            _simField.Set(_simVal[i]);
        }

        private string SimCell(int row, bool simulated)
        {
            ZcCombatSimRes r = _simRes;
            if (r == null || r.Result != 0) return "-";
            CombatSimTerms t = simulated ? r.Simulated : r.Current;
            return row == 6 ? t.Total.ToString("N0", CultureInfo.InvariantCulture) : Num(t.Terms[row]);
        }

        private string SimDelta(int row)
        {
            ZcCombatSimRes r = _simRes;
            if (r == null || r.Result != 0) return "-";
            return row == 6 ? Signed((double)r.Simulated.Total - r.Current.Total) : Signed(r.Simulated.Terms[row] - r.Current.Terms[row]);
        }

        private string StageCell(int row, int col)
        {
            ZcCombatSimRes r = _simRes;
            if (r == null || r.Result != 0) return "-";
            CombatSimStage s = row == 0 ? r.Base : row == 1 ? r.Scaled : row == 2 ? r.WithPet : row == 3 ? r.WithEquip : r.Final;
            int v = col == 1 ? s.MaxHp : col == 2 ? s.Attack : col == 3 ? s.Defense : s.MaxMp;
            return v.ToString("N0", CultureInfo.InvariantCulture);
        }

        /// <summary>전투력 탭을 열 때: 영웅의 현재 값(지금 전투력을 만든 입력과 가중치)을 서버에서 받아 입력 칸의 기본값으로 채운다.</summary>
        private void OnSimOpen()
        {
            if (_simField == null) return;                      // 생성 중
            InitSim();
        }

        private void InitSim()
        {
            int seq; _src.CombatSim(out seq);
            _simSeen = seq;                                      // 이 번호 이전의 결과(지난번 것)로 채우지 않는다
            _simDirty = false;
            CombatSimInput q = new CombatSimInput { UseCurrent = true };
            if (_src.SendCombatSim(q)) { _simInitPending = true; _note = ""; }
            else { _simInitPending = false; _note = "서버에 접속한 상태에서만 쓸 수 있습니다."; }
        }

        private void FillSimFrom(ZcCombatSimRes r)
        {
            _simVal[0] = r.Level; _simVal[1] = r.PetTier; _simVal[2] = r.PetLevel; _simVal[3] = r.Rank; _simVal[4] = r.SkillCount;
            for (int i = 0; i < ZcEquipNotify.Slots; ++i) _simVal[SimEq0 + i] = r.Equip[i];
            _simVal[SimAccKind] = r.AccKind; _simVal[SimAccTier] = r.AccTier;
            for (int i = 0; i < SimWeights; ++i) { _simVal[SimW0 + i] = (long)Math.Round(r.Weights[i] * SimWeightScale); _wBase[i] = _simVal[SimW0 + i]; }
            _wBaseKnown = true;
            _simField.Set(_simVal[_simSel]);
            SyncSimBox();
        }

        private void SendSim(long now)
        {
            CombatSimInput q = new CombatSimInput { Level = (uint)Math.Max(1, _simVal[0]), PetTier = (uint)_simVal[1], Rank = (uint)_simVal[3], SkillCount = (uint)_simVal[4] };
            q.PetLevel = q.PetTier == 0 ? 0u : (uint)Math.Max(1, _simVal[2]);
            for (int i = 0; i < ZcEquipNotify.Slots; ++i) q.Equip[i] = (uint)_simVal[SimEq0 + i];
            q.AccTier = (uint)_simVal[SimAccTier];
            q.AccKind = q.AccTier == 0 ? 0u : (uint)_simVal[SimAccKind];
            bool changed = false;
            if (_wBaseKnown) for (int i = 0; i < SimWeights; ++i) if (_simVal[SimW0 + i] != _wBase[i]) changed = true;
            if (changed)
            {
                q.Weights = new double[SimWeights];
                for (int i = 0; i < SimWeights; ++i) q.Weights[i] = _simVal[SimW0 + i] / (double)SimWeightScale;
            }
            _simLastSent = now;
            if (!_src.SendCombatSim(q)) _note = "서버에 접속한 상태에서만 쓸 수 있습니다.";
        }

        public override void OnOpen()
        {
            base.OnOpen();
            if (_pages[SimPage].Visible) OnSimOpen();
        }

        public override void OnUpdate(UiContext ctx)
        {
            base.OnUpdate(ctx);
            if (_pages != null && _srvHead != null && _pages[ServerPage].Visible) ServerTick(ctx.NowMs);
            if (_pages == null || _simField == null || !_pages[SimPage].Visible) return;
            SimTick(ctx.NowMs);
        }

        /// <summary>전투력 탭의 매 프레임 일: 새 결과를 받고, 입력 칸의 편집을 값에 반영하고, 바뀌었으면(200ms 간격으로) 다시 요청한다.</summary>
        public void SimTick(long now)
        {
            int seq; ZcCombatSimRes r = _src.CombatSim(out seq);
            if (seq != _simSeen)
            {
                _simSeen = seq;
                _simRes = r;
                if (r != null && _simInitPending) { if (r.Result == 0) FillSimFrom(r); _simInitPending = false; }
            }
            if (!_simInitPending && !SimIsChoice(_simSel) && _simField.Value != _simVal[_simSel]) { _simVal[_simSel] = _simField.Value; _simDirty = true; }
            _simBox.Enabled = !(_simSel == 2 && _simVal[1] == 0);                    // 판다를 안 낀 채로는 판다 레벨을 쓰지 않는다
            for (int i = 0; i < _simTiles.Count; ++i) _simTiles[i].Text = SimTileText(i);
            if (_simDirty && !_simInitPending && now - _simLastSent >= 200) { _simDirty = false; SendSim(now); }
            for (int i = 0; i < _deltaCells.Count; ++i)
            {
                double d = _simRes == null || _simRes.Result != 0 ? 0 : i == 6 ? (double)_simRes.Simulated.Total - _simRes.Current.Total : _simRes.Simulated.Terms[i] - _simRes.Current.Terms[i];
                _deltaCells[i].Style = _deltaCells[i].Style.With(d > 0 ? UiTheme.Good : d < 0 ? UiTheme.Bad : i == 6 ? UiTheme.Gold : UiTheme.Text);
            }
        }

        /// <summary>전투력 탭 시험용 접근: 입력 칸 값(레벨, 판다 단계, 판다 레벨, 계급, 스킬 수, 가중치 6 x 0.01 단위), 고르기, 최근 결과.</summary>
        public long SimValue(int i) { return _simVal[i]; }
        public UiNumberField SimField { get { return _simField; } }
        public UiSelectBox SimBox { get { return _simBox; } }
        public void SimSelect(int i) { SelectSim(i); }
        public ZcCombatSimRes SimResult { get { return _simRes; } }
        public bool SimInitPending { get { return _simInitPending; } }
        public IList<UiChoiceTile> SimTiles { get { return _simTiles; } }

        private void Run(AdminOp op, bool set, uint arg, long value, string note)
        {
            _note = _src.Send(op, set, arg, value) ? note + " 요청…" : "서버에 접속한 상태에서만 쓸 수 있습니다.";
        }

        private string Status()
        {
            bool ok; string r = _src.Result(out ok);
            if (OnHeroPage && ok)                                                    // 영웅 탭은 바뀐 값을 위쪽 현재값 카드가 보이므로 성공 결과를 아래에 따로 적지 않는다
                return _note.EndsWith("요청…", StringComparison.Ordinal) ? "" : _note;
            if (r.Length == 0) return _note;
            return (_note.Length > 0 ? _note + "\n" : "") + r;
        }
    }

    /// <summary>
    /// 전투력 시험의 맨 위 카드: 시험한 최종 전투력을 크게, 영웅의 지금 전투력과 그 차이를 옆에 보인다. 차이는 늘면 초록, 줄면 빨강.
    /// </summary>
    public sealed class UiSimBanner : UiWidget
    {
        private readonly Func<string> _sim, _cur, _delta;
        private readonly Func<int> _deltaColor;
        private static readonly UiTextStyle Cap = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Left, false);
        private static readonly UiTextStyle Huge = new UiTextStyle(34, UiTheme.Gold, UiAlign.Left, true);
        private static readonly UiTextStyle Mid = new UiTextStyle(20, UiTheme.Text, UiAlign.Left, true);

        public UiSimBanner(UiRect bounds, Func<string> sim, Func<string> cur, Func<string> delta, Func<int> deltaColor) { Bounds = bounds; _sim = sim; _cur = cur; _delta = delta; _deltaColor = deltaColor; }

        /// <summary>시험용: 카드가 보이는 글(시험 전투력, 지금 전투력, 차이).</summary>
        public string[] Values() { return new[] { _sim(), _cur(), _delta() }; }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect o = AbsBounds;
            c.Gradient(o, unchecked((int)0xFF34332E), UiTheme.SurfaceDeep, 10);
            c.Stroke(o, unchecked((int)0xFFC8AA75), 1.6f, 10);
            c.Text("최종 전투력 (시험)", new UiRect(o.X + 18, o.Y + 7, 240, 14), Cap);
            c.Text(_sim(), new UiRect(o.X + 18, o.Y + 22, o.W * 0.5f - 24, 44), Huge);
            float x = o.X + o.W * 0.52f, w = (o.W - (x - o.X) - 16) / 2f;
            c.Fill(new UiRect(x - 14, o.Y + 12, 1, o.H - 24), unchecked((int)0x40FFFFFF), 0);
            c.Text("지금 전투력", new UiRect(x, o.Y + 10, w, 14), Cap);
            c.Text(_cur(), new UiRect(x, o.Y + 28, w, 30), Mid);
            c.Text("차이", new UiRect(x + w, o.Y + 10, w, 14), Cap);
            c.Text(_delta(), new UiRect(x + w, o.Y + 28, w, 30), Mid.With(_deltaColor()));
        }
    }


    /// <summary>영웅 탭 위쪽의 "지금 값" 카드: 레벨 / 경험치 / 계급(휘장) / 공적치를 큰 글씨로 보이고, 고쳐 볼 항목은 테두리를 밝힌다.</summary>
    public sealed class UiHeroNow : UiWidget
    {
        private readonly Func<UiHeroInfo> _info;
        private readonly Func<int> _sel;
        private static readonly UiTextStyle Cap = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Left, false);
        private static readonly UiTextStyle Big = new UiTextStyle(18, UiTheme.Gold, UiAlign.Left, true);
        private static readonly UiTextStyle Sub = new UiTextStyle(10, UiTheme.TextDim, UiAlign.Left, false);

        public UiHeroNow(Func<UiHeroInfo> info, Func<int> sel, UiRect bounds) { _info = info; _sel = sel; Bounds = bounds; }

        /// <summary>시험용: 카드가 보이는 글(레벨, 경험치, 계급, 공적치).</summary>
        public string[] Values()
        {
            UiHeroInfo h = _info();
            if (h == null) return new string[] { "-", "-", "-", "-" };
            return new string[]
            {
                "Lv " + h.Level.ToString(CultureInfo.InvariantCulture) + (h.MaxLevel ? " (최대)" : ""),
                h.Exp.ToString("N0", CultureInfo.InvariantCulture),
                h.RankName.Length > 0 ? h.RankName : "-",
                h.Merit.ToString("N0", CultureInfo.InvariantCulture),
            };
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect o = AbsBounds;
            UiHeroInfo h = _info();
            string[] v = Values();
            string[] cap = { "레벨", "경험치", "계급", "공적치" };
            int sel = _sel();                                                              // 1 레벨, 2 경험치, 3 계급, 4 공적치
            float cw = (o.W - 3 * 6f) / 4f;
            for (int i = 0; i < 4; ++i)
            {
                UiRect r = new UiRect(o.X + i * (cw + 6f), o.Y, cw, o.H);
                bool on = sel == i + 1 || (sel == 1 && i == 0);
                c.Gradient(r, on ? UiTheme.SurfaceSelected : UiTheme.SurfaceRaised, UiTheme.SurfaceDeep, 6);
                c.Stroke(r, on ? UiTheme.Gold : unchecked((int)0xFF3A4350), on ? 1.5f : 1f, 6);
                c.Text(cap[i], new UiRect(r.X + 8, r.Y + 5, r.W - 16, 14), Cap);
                float tx = r.X + 8;
                if (i == 2 && h != null && h.RankName.Length > 0)
                {
                    UiRect ic = new UiRect(r.X + 6, r.Y + 22, 30, 30);
                    c.Icon(UiIconKind.Rank, (uint)Math.Max(0, h.Rank), ic, 0);
                    tx = r.X + 40;
                }
                c.Text(v[i], new UiRect(tx, r.Y + 22, r.Right - tx - 4, 24), i == 2 ? new UiTextStyle(15, UiTheme.Gold, UiAlign.Left, true) : Big);
                if (i == 1 && h != null && h.ExpToNext > 0) c.Text("/ " + h.ExpToNext.ToString("N0", CultureInfo.InvariantCulture), new UiRect(r.X + 8, r.Y + 42, r.W - 16, 13), Sub);
                if (i == 3 && h != null && h.NextRankName.Length > 0) c.Text("다음 " + h.NextRankMerit.ToString("N0", CultureInfo.InvariantCulture), new UiRect(r.X + 8, r.Y + 42, r.W - 16, 13), Sub);
            }
        }
    }
}
