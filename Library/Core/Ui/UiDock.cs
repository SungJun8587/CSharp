//***************************************************************************
// UiDock.cs : 전투 화면 한쪽에 늘 떠 있는 창 열기 단추 줄(가방/스킬/우편/상점/설정). 단축키 없이 클릭으로 창을 연다.
// 창이 아니라 관리자가 직접 그리고 입력을 받는다(창 위로는 클릭이 가지 않고, 모달 대화상자가 떠 있으면 눌리지 않는다).
//***************************************************************************
using System;
using System.Collections.Generic;

namespace Core.Ui
{
    public sealed class UiDockItem
    {
        public string Label;
        public UiIconKind Icon; public uint IconId;
        public Func<string> Hotkey;            // 키 설정을 따라가도록 그릴 때마다 읽는다(없으면 표시 안 함)
        public Action Click;
        public Func<bool> IsOpen;              // 열려 있으면 강조
        public Func<int> Badge;                // 0 보다 크면 우상단에 숫자(안 읽은 우편 등)
        public int Accent;                     // 단추의 포인트 색(ARGB). 0 이면 금색
        public int Row;                        // 격자 배치(UiDock.Columns > 0)일 때 놓일 줄(0부터). 같은 줄에서는 넣은 순서대로 왼쪽부터
    }

    public sealed class UiDock
    {
        public const float Size = 48, Gap = 6, Margin = 12;
        public readonly List<UiDockItem> Items = new List<UiDockItem>();
        public float Top = 10;                 // 화면 위에서의 거리(맨 위 줄. 재화와 도움말 칩은 이 아래에 쌓는다: HudRenderer.WalletTop)
        public bool Visible = true;
        // Opt-in: the game menu uses labeled cards; other consumers retain the legacy dock.
        public bool LabeledCards;
        public bool QuickMenu;
        public readonly List<int> QuickIndices = new List<int>();
        private bool QuickVisible(int i) { return (!_collapsed && _slide <= 0f) || QuickIndices.Contains(i); }
        public readonly List<int> MenuOrder = new List<int>();
        private int ExtraIndex(int i) {
            int n = 0;
            foreach (int k in MenuOrder) { if (k == i) return n; if (!QuickIndices.Contains(k)) n++; }
            for (int k = 0; k < Items.Count; k++) { if (MenuOrder.Contains(k)) continue; if (k == i) return n; if (!QuickIndices.Contains(k)) n++; }
            return n;
        }
        private float QuickX(float sw) { return sw - Margin - QuickPad - GridWidth(); }
        private int ExtraRows() { return (Items.Count - QuickIndices.Count + Columns - 1) / Columns; }
        private void QuickFrame(IUiCanvas c, UiRect r) {
            c.Fill(r.Offset(0,3), unchecked((int)0x90000000), 8);
            c.Gradient(r, unchecked((int)0xFFE4C384), unchecked((int)0xFF72502B), 8);
            c.Gradient(r.Inset(3,3,3,3), unchecked((int)0xFF30333B), unchecked((int)0xFF111820), 6);
            c.Stroke(r.Inset(4,4,4,4), unchecked((int)0xFF8D7046), 1, 5);
        }
        private bool Cards { get { return LabeledCards && Grid() && !Skinned; } }
        private const float CardH = 58f, GroupH = 18f;
        private const float QuickH = 60f, QuickPad = 9f, QuickHeader = 36f, QuickGap = 10f;
        private float QuickOffset() { return -12f * Eased(); }
        private UiRect QuickPanel(float sw) { return new UiRect(QuickX(sw)-QuickPad, Top+QuickH+QuickGap+QuickOffset(), GridWidth()+2*QuickPad, QuickHeader+ExtraRows()*(QuickH+Gap)-Gap+QuickPad); }
        public bool QuickContains(float x,float y,float sw) { return QuickMenu && (HandleRect(sw).Contains(x,y) || IndexAt(x,y,sw)>=0 || (!_collapsed && QuickPanel(sw).Contains(x,y))); }
        private float CardY(int row) { return Top + GroupH + row * (CardH + Gap + GroupH); }
        private static string GroupName(int row) { switch (row) { case 0: return "캐릭터"; case 1: return "성장 및 콘텐츠"; case 2: return "편의 기능"; case 3: return "장비 및 월드"; default: return "기타"; } }
        // ---- 격자 + 접기: Columns > 0 이면 단추를 UiDockItem.Row 줄마다 모아 한 장의 받침 판 위에 격자(줄마다 왼쪽부터, 최대 Columns 칸)로 놓는다.
        // Collapsible 이면 오른쪽 끝에 접기/펴기 손잡이가 생기고, Toggle 하면 격자 전체가 오른쪽으로 미끄러져 사라졌다 돌아온다. 둘 다 기본은 꺼짐이라 한 줄 배치 그대로다.
        public const float HandleW = 20, HandleGap = 8, TrayPad = 5, SlideMs = 260;
        public bool Collapsible;
        public int Columns;
        public string HandleHotkey = "";                   // 손잡이 말풍선에 보일 단축키 이름(없으면 비운다)
        public bool Collapsed { get { return _collapsed; } }
        public void Toggle() { if (Collapsible) { SetCollapsed(!_collapsed); if (OnToggle != null) OnToggle(_collapsed); } }

        // 소리와 효과를 붙이는 쪽(앱)이 받는 알림: 마우스가 단추에 올라감 / 누름 / 눌렀다 떼서 실행됨 / 접기·펴기
        public Action<int> OnHover, OnPress, OnClick;
        public Action<bool> OnToggle;
        private readonly Dictionary<int, long> _burstAt = new Dictionary<int, long>(), _hoverAt = new Dictionary<int, long>();
        public const long BurstMs = 460, SweepMs = 380;
        private int _lastHover = -1;

        /// <summary>마우스가 올라간 단추가 바뀌었는지 보고 알린다(UiManager 가 마우스가 움직일 때 부른다).</summary>
        internal void NoteHover(long nowMs)
        {
            if (Hover != _lastHover)
            {
                _lastHover = Hover;
                if (Hover >= 0) { _hoverAt[Hover] = nowMs; if (OnHover != null) OnHover(Hover); }
            }
        }

        /// <summary>단추를 눌러 실행했다: 퍼지는 고리 효과를 시작하고 알린다.</summary>
        internal void NoteClick(int index, long nowMs) { _burstAt[index] = nowMs; if (OnClick != null) OnClick(index); if (QuickMenu && !QuickIndices.Contains(index)) SetCollapsed(true); }
        public void SetCollapsed(bool v) { if (Collapsible) { _collapsed = v; if (QuickMenu) { if (_lastMs == long.MinValue) _slide = v ? 1f : 0f; Hover = -1; Down = -1; } } }
        /// <summary>미끄러짐 진행도 0(펴짐)..1(접힘). 목표를 향해 Draw 가 움직인다.</summary>
        public float Slide { get { return _slide; } }
        public bool HandleHover; internal bool HandleDown;
        private bool _collapsed; private float _slide;
        public int Hover = -1;                 // 마우스가 올라간 단추(없으면 -1)
        internal int Down = -1;

        public const long FlashMs = 650;
        private readonly Dictionary<int, long> _flashAt = new Dictionary<int, long>();
        private readonly Dictionary<int, int> _flashArgb = new Dictionary<int, int>();

        /// <summary>단추 하나를 잠깐 반짝이게 한다(예: 아이템이 가방으로 들어갈 때). argb 는 반짝이는 색.</summary>
        public void Flash(int index, long nowMs, int argb)
        {
            if (index < 0 || index >= Items.Count) return;
            _flashAt[index] = nowMs; _flashArgb[index] = argb;
        }

        /// <summary>지금 반짝임의 세기 0..1 (없으면 0).</summary>
        public float FlashLevel(int index, long nowMs)
        {
            long at;
            if (!_flashAt.TryGetValue(index, out at)) return 0f;
            long age = nowMs - at;
            if (age < 0 || age >= FlashMs) return 0f;
            return 1f - (float)age / FlashMs;
        }

        public UiDockItem Add(string label, UiIconKind icon, Action click, Func<string> hotkey = null, Func<bool> isOpen = null, Func<int> badge = null, uint iconId = 0)
        {
            UiDockItem it = new UiDockItem { Label = label, Icon = icon, IconId = iconId, Click = click, Hotkey = hotkey, IsOpen = isOpen, Badge = badge };
            Items.Add(it);
            return it;
        }

        private bool Grid() { return Columns > 0; }
        private int RowCount() { int r = 0; for (int i = 0; i < Items.Count; ++i) r = Math.Max(r, Items[i].Row + 1); return r; }
        private int ColOf(int i) { int c = 0; for (int k = 0; k < i; ++k) if (Items[k].Row == Items[i].Row) ++c; return c; }
        /// <summary>단추 영역의 크기(받침 판 여백 빼고).</summary>
        // ---- 그림 틀(skin): 호스트가 UiIconKind.DockFrame 으로 그려 주는 틀 그림(583x408)에 격자 칸과 접기 손잡이를 맞춘다. 좌표는 틀 그림 기준.
        public bool Skinned;                       // true 면 칸 자리/판/손잡이를 틀 그림 기준으로 계산한다(기본 false: 예전 코드 그림 판)
        public float SkinScale = 0.5f;             // 틀 그림을 화면에 놓는 배율
        private const float SkW = 583f, SkH = 408f, SkX0 = 59f, SkY0 = 69f, SkPX = 91.75f, SkPY = 96f, SkCell = 76f;   // 틀 크기, 첫 칸 위치, 칸 간격, 칸 한 변
        private const float SkTrX = 521f, SkTrY = 51f, SkTrW = 32f, SkTrH = 308f, SkKnX = 540f, SkKnY = 212f, SkKnR = 23f;   // 오른쪽 홈(손잡이 영역)과 그 안의 금 단추
        private float PanelX(float sw) { return sw - Margin - SkW * SkinScale; }
        private float SkinAway() { return Collapsible ? Eased() * (SkW * SkinScale + Margin + 6f) : 0f; }     // 접히면 판 전체가 화면 밖으로 미끄러진다(손잡이는 화면 가장자리의 코드 그림 막대가 맡는다)

        public float GridWidth() { int n = Grid() ? Columns : Items.Count; return n * Size + Math.Max(0, n - 1) * Gap; }
        public float GridHeight() { if (QuickMenu) return QuickH + (_collapsed ? 0 : QuickGap + QuickHeader + ExtraRows() * (QuickH + Gap) - Gap + QuickPad); if (Skinned) return SkH * SkinScale; int r = Grid() ? Math.Max(1, RowCount()) : 1; return Cards ? r * (CardH + GroupH) + (r - 1) * Gap : r * Size + (r - 1) * Gap; }
        private float RowWidth() { return GridWidth(); }
        private float RightEdge(float sw) { return sw - Margin - (Collapsible ? HandleW + HandleGap : 0f); }
        private float Eased() { float s = _slide; return s * s * (3f - 2f * s); }

        /// <summary>펴진 상태에서 단추 줄(받침 판 포함)의 왼쪽 끝. 접기/펴기 미끄러짐과 상관없이 같은 값이라 재화 줄 같은 옆 요소가 흔들리지 않는다.</summary>
        public float LeftEdge(float screenWidth) { if (QuickMenu) return QuickX(screenWidth) - TrayPad; if (Skinned) return PanelX(screenWidth); return RightEdge(screenWidth) - RowWidth() - (Grid() ? TrayPad : 0f); }

        public UiRect RectOf(int i, float screenWidth)
        {
            if (QuickMenu) {
                int q = QuickIndices.IndexOf(i), n = ExtraIndex(i);
                return new UiRect(QuickX(screenWidth) + (q >= 0 ? q : n % Columns) * (Size + Gap), q >= 0 ? Top : Top + QuickH + QuickGap + QuickHeader + QuickOffset() + n / Columns * (QuickH + Gap), Size, QuickH);
            }
            if (Skinned)
            {
                float k = SkinScale;
                return new UiRect(PanelX(screenWidth) + SkinAway() + (SkX0 + ColOf(i) * SkPX) * k, Top + (SkY0 + Items[i].Row * SkPY) * k, SkCell * k, SkCell * k);
            }
            int col = Grid() ? ColOf(i) : i, row = Grid() ? Items[i].Row : 0;
            float x = RightEdge(screenWidth) - RowWidth() + col * (Size + Gap);
            float away = Collapsible ? Eased() * (RowWidth() + Margin + HandleW + HandleGap + 2 * TrayPad) : 0f;     // 완전히 접히면 화면 밖(손잡이만 남는다)
            return new UiRect(x + away, Cards ? CardY(row) : Top + row * (Size + Gap), Size, Cards ? CardH : Size);
        }

        /// <summary>접기/펴기 손잡이 자리(Collapsible 일 때만 의미 있다).</summary>
        public UiRect HandleRect(float screenWidth)
        {
            if (QuickMenu) return new UiRect(QuickX(screenWidth) + QuickIndices.Count * (Size + Gap), Top, Size, QuickH);
            if (Skinned && _slide <= 0f) { float k = SkinScale; return new UiRect(PanelX(screenWidth) + SkTrX * k - 2f, Top + SkTrY * k, SkTrW * k + 4f, SkTrH * k); }       // 펴진 판: 그림의 오른쪽 홈이 손잡이
            if (Skinned) { float k = SkinScale; return new UiRect(screenWidth - Margin - (SkTrW + 12f) * k, Top + (SkTrY - 6f) * k, (SkTrW + 12f) * k, (SkTrH + 12f) * k); }       // 미끄러지는 중/접힌 상태: 같은 홈 그림을 화면 가장자리에 놓는다
            return new UiRect(screenWidth - Margin - HandleW, Top, HandleW, GridHeight()); }
        public bool HandleAt(float x, float y, float screenWidth) { return Visible && Collapsible && HandleRect(screenWidth).Contains(x, y); }

        public int IndexAt(float x, float y, float screenWidth)
        {
            if (!Visible || (!QuickMenu && Collapsible && _slide > 0f)) return -1;                    // 틀 그림 판은 접히면 칸이 화면 가장자리에 걸쳐 있어서 누름 판정을 끈다
            for (int i = 0; i < Items.Count; ++i) if ((!QuickMenu || QuickVisible(i)) && RectOf(i, screenWidth).Contains(x, y)) return i;
            return -1;
        }

        private readonly List<float> _hov = new List<float>();   // 단추별 호버 세기 0..1 (부드럽게 따라간다)
        private long _lastMs = long.MinValue;

        private static int Mix(int a, int b, float t)
        {
            if (t <= 0f) return a; if (t >= 1f) return b;
            int aa = (int)(((a >> 24) & 255) * (1 - t) + ((b >> 24) & 255) * t), ar = (int)(((a >> 16) & 255) * (1 - t) + ((b >> 16) & 255) * t);
            int ag = (int)(((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t), ab = (int)((a & 255) * (1 - t) + (b & 255) * t);
            return (aa << 24) | (ar << 16) | (ag << 8) | ab;
        }

        private void DrawTrays(IUiCanvas c, float screenWidth)
        {
            if (QuickMenu) {
                if (!_collapsed || _slide < 1f) {
                    UiRect panel = QuickPanel(screenWidth);
                    float y = panel.Y;
                    c.PushClip(new UiRect(panel.X, Top+QuickH+QuickGap, panel.W, Math.Max(0.01f, (panel.H+QuickOffset())*(1f-Eased()))));
                    QuickFrame(c, panel);
                    c.Fill(new UiRect(panel.X + QuickPad, y + QuickHeader - 5, panel.W - 2 * QuickPad, 1), unchecked((int)0xFF806A48));
                    c.Text("전체 메뉴  ·  우클릭으로 편집", new UiRect(QuickX(screenWidth)+4,y+8,GridWidth()-8,22),new UiTextStyle(12,UiTheme.TextTitle,UiAlign.Left,true));
                    c.PopClip();
                }
                return;
            }
            if (Skinned)                                                          // 틀 그림 판: 호스트가 그린다(접혀도 오른쪽 홈은 화면 가장자리에 남는다)
            {
                if (!Grid() || Items.Count == 0) return;
                c.Icon(UiIconKind.DockFrame, 0, new UiRect(PanelX(screenWidth) + SkinAway(), Top, SkW * SkinScale, SkH * SkinScale), 0);
                return;
            }
            if (!Grid() || Items.Count == 0 || _slide >= 1f) return;
            float x = RightEdge(screenWidth) - RowWidth() + Eased() * (RowWidth() + Margin + HandleW + HandleGap + 2 * TrayPad);
            UiRect t = new UiRect(x - TrayPad, Top - TrayPad, RowWidth() + 2 * TrayPad, GridHeight() + 2 * TrayPad);
            if (Cards)
            {
                c.Fill(t.Offset(0, 3), unchecked((int)0x90000000), 9);
                c.Gradient(t, unchecked((int)0xFF263442), unchecked((int)0xFF101820), 9);
                c.Stroke(t, unchecked((int)0xFFB99658), 1.5f, 9);
                c.Stroke(t.Inset(3,3,3,3), unchecked((int)0xFF544837), 1f, 6);
                for (int row = 0; row < RowCount(); ++row)
                {
                    float y = CardY(row) - GroupH;
                    c.Text(GroupName(row), new UiRect(x + 5, y, RowWidth() - 10, GroupH), new UiTextStyle(11, UiTheme.TextTitle, UiAlign.Left, true));
                    c.Line(x + 4, y + GroupH - 2, x + RowWidth() - 4, y + GroupH - 2, unchecked((int)0x807E6845), 1f);
                }
                return;
            }
            int gold = unchecked((int)0xFFE2B85C), goldDim = unchecked((int)0xFF8A6A2A);
            // 그림자와 금속 틀: 바깥은 짙은 테두리, 그 안에 금빛 테 두 겹
            c.Fill(t.Offset(0, 4f), unchecked((int)0x48000000), 14);
            c.Fill(t.Offset(0, 2f), unchecked((int)0x70000000), 13);
            c.Gradient(t, unchecked((int)0xF2343330), unchecked((int)0xF2111113), 12);
            c.Gradient(new UiRect(t.X + 2, t.Y + 2, t.W - 4, t.H * 0.30f), unchecked((int)0x2CFFFFFF), unchecked((int)0x02FFFFFF), 10);
            c.Stroke(t, unchecked((int)0xFF07090E), 2f, 12);
            c.Stroke(t.Inset(1.5f, 1.5f, 1.5f, 1.5f), gold, 1.2f, 10.5f);
            c.Stroke(t.Inset(3.5f, 3.5f, 3.5f, 3.5f), UiTheme.WithAlpha(goldDim, 200), 1f, 8.5f);
            // 안쪽 바닥: 푸른 슬레이트 판(위는 어둡고 아래로 갈수록 은은히 밝다) + 가는 사선 무늬 + 가장자리 그늘(비네트) + 아래쪽 푸른 빛
            UiRect well = t.Inset(4.5f, 4.5f, 4.5f, 4.5f);
            c.Gradient(well, unchecked((int)0xFF19191B), unchecked((int)0xFF292622), 8);
            c.PushClip(well);
            for (float dx = -well.H; dx < well.W; dx += 9f)
                c.Line(well.X + dx, well.Bottom, well.X + dx + well.H, well.Y, unchecked((int)0x0CFFFFFF), 1f);
            c.Gradient(new UiRect(well.X, well.Bottom - well.H * 0.45f, well.W, well.H * 0.45f), 0, unchecked((int)0x306E542D), 0);
            c.Gradient(new UiRect(well.X, well.Y, well.W, 10f), unchecked((int)0x80000000), 0, 0);
            c.Gradient(new UiRect(well.X, well.Y, 8f, well.H), unchecked((int)0x40000000), 0, 0);
            c.Gradient(new UiRect(well.Right - 8f, well.Y, 8f, well.H), 0, unchecked((int)0x40000000), 0);
            c.PopClip();
            c.Stroke(well, unchecked((int)0xFF05070B), 1.2f, 8);
            c.Stroke(well.Inset(1f, 1f, 1f, 1f), unchecked((int)0x24FFFFFF), 1f, 7);
            // 빈 단추 자리: 단추가 없는 칸도 파인 홈으로 보여 준다(단추가 그 위에 놓인다)
            int rowsN = Math.Max(1, RowCount());
            for (int rr = 0; rr < rowsN; ++rr)
                for (int cc = 0; cc < Columns; ++cc)
                {
                    UiRect sk = new UiRect(x + cc * (Size + Gap), Top + rr * (Size + Gap), Size, Size);
                    c.Gradient(sk, unchecked((int)0x50060910), unchecked((int)0x28101828), 9);
                    c.Stroke(sk, unchecked((int)0x40000000), 1.4f, 9);
                    c.Stroke(sk.Inset(1f, 1f, 1f, 1f), unchecked((int)0x14FFFFFF), 1f, 8);
                }
            // 네 모서리의 금빛 장식 알과 윗변 가운데의 작은 보석
            float st = 5.5f;
            for (int q = 0; q < 4; ++q)
            {
                float qx = (q & 1) == 0 ? t.X - 1.5f : t.Right - st + 1.5f, qy = (q & 2) == 0 ? t.Y - 1.5f : t.Bottom - st + 1.5f;
                c.Fill(new UiRect(qx, qy + 1f, st, st), unchecked((int)0x90000000), st / 2f);
                c.Gradient(new UiRect(qx, qy, st, st), unchecked((int)0xFFFFE9A8), goldDim, st / 2f);
                c.Stroke(new UiRect(qx, qy, st, st), unchecked((int)0xFF3A2A0C), 0.8f, st / 2f);
            }
            UiRect gem = new UiRect(t.CenterX - 9, t.Y - 2.5f, 18, 5);
            c.Fill(gem.Offset(0, 1), unchecked((int)0x90000000), 2.5f);
            c.Gradient(gem, unchecked((int)0xFFFFE9A8), goldDim, 2.5f);
            c.Stroke(gem, unchecked((int)0xFF3A2A0C), 0.8f, 2.5f);
        }

        /// <summary>색의 투명도에 k(0..1)를 곱한다.</summary>
        private static int Fade(int argb, float k)
        {
            if (k >= 1f) return argb;
            int a = (int)(((argb >> 24) & 255) * (k < 0f ? 0f : k));
            return (a << 24) | (argb & 0xFFFFFF);
        }

        private void DrawHandle(IUiCanvas c, float screenWidth, long nowMs)
        {
            UiRect r = HandleRect(screenWidth);
            float hv = HandleHover ? 1f : 0f;
            if (QuickMenu) {
                QuickFrame(c,r);
                
                if (_collapsed) c.Icon(UiIconKind.Gear, 0xD0Fu, new UiRect(r.CenterX-18,r.Y+3,36,36),0);
                else { c.Line(r.CenterX-10,r.Y+10,r.CenterX+10,r.Y+30,UiTheme.Gold,2.5f); c.Line(r.CenterX+10,r.Y+10,r.CenterX-10,r.Y+30,UiTheme.Gold,2.5f); }
                c.Text(_collapsed ? "메뉴" : "닫기",new UiRect(r.X,r.Bottom-18,r.W,16),new UiTextStyle(11,UiTheme.TextTitle,UiAlign.Center,true));
                int total=0; for(int j=0;j<Items.Count;j++) if(!QuickIndices.Contains(j)&&Items[j].Badge!=null) total=Math.Min(100,total+Math.Max(0,Math.Min(100,Items[j].Badge())));
                if(total>0) { UiRect b=new UiRect(r.Right-19,r.Y,19,16); c.Fill(b,unchecked((int)0xFFD03C35),7); c.Icon(UiIconKind.DockFrame,25u,b,0); c.Text(total>99?"99+":total.ToString(),b,new UiTextStyle(9,unchecked((int)0xFFFFFFFF),UiAlign.Center,true)); }
                float flash = 0f;
                for (int j = 0; j < Items.Count; j++) if (!QuickIndices.Contains(j) && (_collapsed || _slide > 0f)) flash = Math.Max(flash, FlashLevel(j, nowMs));
                if (flash > 0f) c.Stroke(r, UiTheme.WithAlpha(UiTheme.Gold, (int)(255 * flash)), 2f, 6);
                if (HandleHover) {
                    UiRect tip = new UiRect(Math.Max(4, r.Right-204), r.Bottom+4, 204, 24);
                    c.Fill(tip, unchecked((int)0xF2182029), 5);
                    c.Text("우클릭: 핵심 메뉴 설정", tip, new UiTextStyle(12, UiTheme.Text, UiAlign.Center));
                }
                return;
            }
            bool baked = Skinned && _slide <= 0f;                            // 펴진 틀 그림 판: 홈과 테두리는 판 그림에 있고, 금 단추만 코드가 그린다
            float fa = 1f;
            if (Skinned && !baked) c.Icon(UiIconKind.DockFrame, 1, r, 0);    // 미끄러지는 중/접힌 상태: 판 그림의 홈과 같은 그림(id 1)을 화면 가장자리에 그린다. 모양이 펴진 상태와 똑같다
            else if (!Skinned)
            {
                c.Fill(r.Offset(0, 3f), unchecked((int)0x60000000), 8);
                c.Gradient(r, Mix(unchecked((int)0xF23A3731), unchecked((int)0xF25A4B34), hv), Mix(unchecked((int)0xF2121214), unchecked((int)0xF22B251E), hv), 8);
                c.Gradient(new UiRect(r.X + 2, r.Y + 2, r.W - 4, r.H * 0.4f), unchecked((int)0x34FFFFFF), unchecked((int)0x04FFFFFF), 6);
                c.Stroke(r, unchecked((int)0xFF07090E), 2f, 8);
                c.Stroke(r.Inset(1.5f, 1.5f, 1.5f, 1.5f), HandleHover ? UiTheme.Gold : unchecked((int)0xFFB8924A), 1.2f, 6.5f);
            }
            // 가운데 둥근 금 단추(그 안에 화살표): 펴져 있으면 오른쪽(밀어 넣기), 접혀 있으면 왼쪽(꺼내기). 접혀 있을 땐 살짝 숨 쉬어 눈에 띈다.
            float dir = _collapsed ? -1f : 1f, cx = r.CenterX, cy = r.CenterY;
            if (baked) { cx = PanelX(screenWidth) + SkKnX * SkinScale; cy = Top + SkKnY * SkinScale; }
            else if (Skinned) { cx = r.X + (SkKnX - (SkTrX - 6f)) * SkinScale; cy = Top + SkKnY * SkinScale; }
            float breath = _collapsed ? 0.5f + 0.5f * (float)Math.Sin(_lastMs / 350.0) : 0f;
            float d = Skinned ? SkKnR * SkinScale * 2f : 16f; UiRect kn = new UiRect(cx - d / 2, cy - d / 2, d, d);
            if (_collapsed) c.Fill(new UiRect(kn.X - 3, kn.Y - 3, d + 6, d + 6), Fade(UiTheme.WithAlpha(UiTheme.Gold, (int)(30 + 60 * breath)), fa), d / 2 + 3);
            c.Fill(kn.Offset(0, 1.5f), Fade(unchecked((int)0x90000000), fa), d / 2);
            c.Gradient(kn, Fade(HandleHover ? unchecked((int)0xFFFFF0B8) : unchecked((int)0xFFF0CC70), fa), Fade(unchecked((int)0xFF9A7428), fa), d / 2);
            c.Stroke(kn, Fade(unchecked((int)0xFF3A2A0C), fa), 1f, d / 2);
            float ah = 4.6f, aw = 2.8f;
            c.Line(cx - dir * aw + dir * 0.8f, cy - ah, cx + dir * aw + dir * 0.8f, cy, Fade(unchecked((int)0xFF2A1C06), fa), 2.2f);
            c.Line(cx + dir * aw + dir * 0.8f, cy, cx - dir * aw + dir * 0.8f, cy + ah, Fade(unchecked((int)0xFF2A1C06), fa), 2.2f);
            if (HandleHover)
            {
                string label = _collapsed ? "창 버튼 펴기" : "창 버튼 접기", hk = HandleHotkey ?? "";
                float lw = UiTextMetrics.Width(label, 12), kw = hk.Length > 0 ? Math.Max(15f, UiTextMetrics.Width(hk, 9) + 9) : 0f, w = lw + 18 + (kw > 0 ? kw + 6 : 0);
                UiRect tr = new UiRect(Math.Max(4, r.X - w - 6f), r.Bottom + 5f, w, 24);          // 손잡이 왼쪽, 손잡이 높이의 가운데
                c.Fill(tr.Offset(0, 2), unchecked((int)0x70000000), 6);
                c.Gradient(tr, unchecked((int)0xF22B2720), unchecked((int)0xF2101012), 6);
                c.Stroke(tr, UiTheme.WithAlpha(UiTheme.Gold, 150), 1, 6);
                c.Text(label, new UiRect(tr.X + 9, tr.Y + 1, lw + 2, tr.H), new UiTextStyle(12, UiTheme.Text, UiAlign.Left));
                if (kw > 0)
                {
                    UiRect kr = new UiRect(tr.Right - kw - 6, tr.Y + 5.5f, kw, 13);
                    c.Fill(kr, unchecked((int)0xFF0A0D13), 4);
                    c.Stroke(kr, UiTheme.WithAlpha(UiTheme.Gold, 170), 1, 4);
                    c.Text(hk, kr, new UiTextStyle(9, UiTheme.TextTitle, UiAlign.Center, true));
                }
            }
        }

        private void DrawLabeledCard(IUiCanvas c, UiDockItem it, UiRect r, bool open, bool hot, bool down, float hv, float fl, int badge, int acc)
        {
            int border = open ? UiTheme.Gold : Mix(unchecked((int)0xFF766344), unchecked((int)0xFFE6C58A), hv);
            c.Fill(r.Offset(0, 2), unchecked((int)0x90000000), 6);
            c.Gradient(r, Mix(unchecked((int)0xFF263849), unchecked((int)0xFF42556A), hv), unchecked((int)0xFF111A25), 6);
            if (down) c.Fill(r, unchecked((int)0x50000000), 6);
            c.Stroke(r, border, open ? 2f : 1f, 6);
            
            c.Stroke(r.Inset(2,2,2,2), unchecked((int)0x405D7890), 1f, 4);
            
            UiRect ir = new UiRect(r.CenterX - 18, r.Y + 3 + (down ? 1 : 0), 36, 36);
            c.Icon(it.Icon, it.IconId, ir, 0);
            string label = it.Label ?? "";
            bool pending = label.Contains("(준비 중)");
            if (pending) label = label.Replace(" (준비 중)", "");
            UiRect lr = new UiRect(r.X + 2, r.Bottom - 17, r.W - 4, 15);
            c.Fill(lr, unchecked((int)0xD00A111A), 3);
            c.Text(label, lr, new UiTextStyle(label.Length > 3 ? 11 : 12, pending ? UiTheme.TextDim : UiTheme.Text, UiAlign.Center, true));
            c.Fill(new UiRect(r.X + 9, r.Bottom - 2, r.W - 18, 1), UiTheme.WithAlpha(acc, open ? 255 : 145), 0);
            if (pending) c.Fill(new UiRect(r.X + 4, r.Y + 4, 5, 5), unchecked((int)0xFF9098A3), 2.5f);
            if (fl > 0) c.Stroke(r, UiTheme.WithAlpha(acc, (int)(255 * fl)), 2f, 6);
            if (badge > 0)
            {
                string bs = badge > 99 ? "99+" : badge.ToString();
                float bw = bs.Length > 2 ? 23 : 17;
                UiRect br = new UiRect(r.Right - bw - 2, r.Y + 2, bw, 15);
                c.Fill(br, unchecked((int)0xFFD03C35), 7);
                c.Stroke(br, unchecked((int)0xFFFFD9A4), 1f, 7);
                if (QuickMenu) c.Icon(UiIconKind.DockFrame, 25u, br, 0);
                c.Text(bs, br, new UiTextStyle(10, unchecked((int)0xFFFFFFFF), UiAlign.Center, true));
            }
        }

        internal void Draw(IUiCanvas c, float screenWidth, long nowMs)
        {
            if (!Visible) return;
            float dt = _lastMs == long.MinValue ? 0f : Math.Max(0, Math.Min(100, nowMs - _lastMs)); _lastMs = nowMs;
            while (_hov.Count < Items.Count) _hov.Add(0f);
            if (Collapsible)
            {
                float step = dt / (QuickMenu ? (_collapsed ? 140f : 180f) : SlideMs), goal = _collapsed ? 1f : 0f;
                _slide = _slide < goal ? Math.Min(goal, _slide + step) : Math.Max(goal, _slide - step);
                DrawTrays(c, screenWidth);
                DrawHandle(c, screenWidth, nowMs);
                if (!QuickMenu && _slide >= 1f) return;                                    // 완전히 접힘: 단추는 화면 밖
            }
            for (int i = 0; i < Items.Count; ++i)
            {
                if (QuickMenu && !QuickIndices.Contains(i) && _collapsed && _slide >= 1f) continue;
                UiDockItem it = Items[i];
                UiRect r = RectOf(i, screenWidth);
                bool open = it.IsOpen != null && it.IsOpen(), hot = i == Hover, down = i == Down && hot;
                float hv = _hov[i] + (hot ? dt : -dt) / 120f; hv = hv < 0f ? 0f : (hv > 1f ? 1f : hv); _hov[i] = hv;
                int acc = it.Accent != 0 ? it.Accent : UiTheme.Gold;
                float fl = FlashLevel(i, nowMs);
                int badge = it.Badge != null ? it.Badge() : 0;

                if (Cards)
                {
                    bool extra = QuickMenu && !QuickIndices.Contains(i);
                    if (extra) { UiRect p = QuickPanel(screenWidth); c.PushClip(new UiRect(p.X, Top+QuickH+QuickGap, p.W, Math.Max(0.01f,(p.H+QuickOffset())*(1f-Eased())))); }
                    DrawLabeledCard(c, it, r, open, hot, down, hv, fl, badge, acc);
                    if (extra) c.PopClip();
                    continue;
                }
                // 그림자(바닥에 깔리는 두 겹)
                c.Fill(r.Offset(0, 3.5f), unchecked((int)0x40000000), 10);
                c.Fill(r.Offset(0, 2f), unchecked((int)0x70000000), 9);
                // 몸통: 위는 밝고 아래는 어두운 금속 판. 호버하면 밝아지고 누르면 눌린 듯 어두워진다.
                int top = Mix(unchecked((int)0xF03A3731), unchecked((int)0xF0544938), hv), bot = Mix(unchecked((int)0xF0171719), unchecked((int)0xF0272420), hv);
                if (down) { top = unchecked((int)0xF01E1C19); bot = unchecked((int)0xF00F1011); }
                c.Gradient(r, top, bot, 9);
                // 아래쪽 포인트 색 빛(항상 은은하게, 호버/열림에서 강해짐)
                float glow = 0.35f + 0.65f * hv + (open ? 0.5f : 0f); if (glow > 1f) glow = 1f;
                c.Gradient(new UiRect(r.X + 2, r.Y + r.H * 0.5f, r.W - 4, r.H * 0.5f - 2), UiTheme.WithAlpha(acc, 0), UiTheme.WithAlpha(acc, (int)(70 * glow)), 7);
                // 윗면 포인트 색 테두리 빛과 아랫면 어두운 받침(금속 판의 두께)
                c.Gradient(new UiRect(r.X + 4, r.Y + 1.5f, r.W - 8, 1.6f), UiTheme.WithAlpha(acc, (int)(40 + 110 * (hv > 0f || open ? 1f : 0.55f))), UiTheme.WithAlpha(acc, 0), 0.8f);
                c.Fill(new UiRect(r.X + 4, r.Bottom - 3f, r.W - 8, 1.4f), unchecked((int)0x60000000), 0.7f);
                // 위쪽 유리 광택
                c.Gradient(new UiRect(r.X + 2, r.Y + 2, r.W - 4, r.H * 0.40f), unchecked((int)0x38FFFFFF), unchecked((int)0x04FFFFFF), 7);
                // 안쪽 홈(어두운 선 + 밝은 선)으로 입체감
                c.Stroke(r.Inset(1.5f, 1.5f, 1.5f, 1.5f), unchecked((int)0x50000000), 1f, 7.5f);
                c.Stroke(r.Inset(2.5f, 2.5f, 2.5f, 2.5f), unchecked((int)0x1CFFFFFF), 1f, 6.5f);
                float rv = 2.2f; int rvL = unchecked((int)0x66FFFFFF), rvD = unchecked((int)0x70000000);     // 네 모서리의 작은 리벳
                for (int q = 0; q < 4; ++q)
                {
                    float qx = (q & 1) == 0 ? r.X + 4f : r.Right - 4f - rv, qy = (q & 2) == 0 ? r.Y + 4f : r.Bottom - 4f - rv;
                    c.Fill(new UiRect(qx, qy + 0.7f, rv, rv), rvD, rv / 2f);
                    c.Fill(new UiRect(qx, qy, rv, rv), rvL, rv / 2f);
                }
                if (open) c.Fill(r.Inset(3, 3, 3, 3), UiTheme.WithAlpha(UiTheme.Gold, 34), 6);
                else if (hv > 0f) c.Fill(r.Inset(3, 3, 3, 3), UiTheme.WithAlpha(acc, (int)(26 * hv)), 6);
                // 바깥 테두리
                c.Stroke(r, open ? UiTheme.Gold : Mix(unchecked((int)0xC0090C12), UiTheme.WithAlpha(acc, 230), hv), open ? 2f : 1.5f, 9);
                if (open)                                                    // 열려 있는 창: 위쪽에 금색 표식
                {
                    c.Fill(new UiRect(r.CenterX - 9, r.Y - 1.5f, 18, 4), UiTheme.WithAlpha(UiTheme.Gold, 70), 2);
                    c.Fill(new UiRect(r.CenterX - 7, r.Y - 0.5f, 14, 2.5f), UiTheme.Gold, 1.2f);
                }
                long hat;                                                    // 호버 시작 직후 한 번 훑고 지나가는 빛(소리와 함께)
                if (_hoverAt.TryGetValue(i, out hat) && nowMs - hat >= 0 && nowMs - hat < SweepMs)
                {
                    float t = (nowMs - hat) / (float)SweepMs, sx = r.X - 8f + (r.W + 16f) * t, al = (float)Math.Sin(t * Math.PI);
                    c.PushClip(r.Inset(2.5f, 2.5f, 2.5f, 2.5f));
                    c.Line(sx - 6f, r.Bottom, sx + 8f, r.Y, UiTheme.WithAlpha(unchecked((int)0xFFFFFFFF), (int)(90 * al)), 7f);
                    c.PopClip();
                }
                long bat;                                                    // 클릭 효과: 안쪽 번쩍임 + 퍼지는 두 겹 고리 + 튀는 불꽃
                if (_burstAt.TryGetValue(i, out bat) && nowMs - bat >= 0 && nowMs - bat < BurstMs)
                {
                    float t = (nowMs - bat) / (float)BurstMs, e = 1f - (1f - t) * (1f - t), a = 1f - t;
                    c.Fill(r.Inset(1, 1, 1, 1), UiTheme.WithAlpha(unchecked((int)0xFFFFFFFF), (int)(120 * a * a)), 8);
                    float g1 = e * 14f, g2 = e * 24f;
                    c.Stroke(new UiRect(r.X - g1, r.Y - g1, r.W + g1 * 2, r.H + g1 * 2), UiTheme.WithAlpha(acc, (int)(230 * a)), 2.4f * (1f - t * 0.6f), 9 + g1);
                    c.Stroke(new UiRect(r.X - g2, r.Y - g2, r.W + g2 * 2, r.H + g2 * 2), UiTheme.WithAlpha(unchecked((int)0xFFFFE9A8), (int)(130 * a)), 1.4f, 9 + g2);
                    for (int sp = 0; sp < 8; ++sp)                           // 모서리에서 바깥으로 튀는 불꽃 8개
                    {
                        double ang = sp * Math.PI / 4.0 + 0.4;
                        float dist = 6f + e * 20f, px = r.CenterX + (float)Math.Cos(ang) * (r.W * 0.5f + dist - 6f), py = r.CenterY + (float)Math.Sin(ang) * (r.H * 0.5f + dist - 6f), sz = 3.2f * a + 0.8f;
                        c.Fill(new UiRect(px - sz / 2f, py - sz / 2f, sz, sz), UiTheme.WithAlpha(sp % 2 == 0 ? unchecked((int)0xFFFFE9A8) : acc, (int)(255 * a)), sz / 2f);
                    }
                }
                if (fl > 0f)                                                 // 반짝임: 안쪽이 환해지고 바깥으로 고리가 번진다
                {
                    int fc = _flashArgb[i];
                    float grow = (1f - fl) * 9f;
                    c.Fill(r.Inset(1, 1, 1, 1), UiTheme.WithAlpha(fc, (int)(110 * fl)), 8);
                    c.Stroke(new UiRect(r.X - grow, r.Y - grow, r.W + grow * 2, r.H + grow * 2), UiTheme.WithAlpha(fc, (int)(230 * fl)), 2.2f, 9 + grow);
                    c.Stroke(r, UiTheme.WithAlpha(fc, (int)(255 * fl)), 2.4f, 9);
                }

                // 아이콘: 호버하면 살짝 커지고, 누르면 작아지며, 반짝일 때 튄다. 안 읽은 우편이 있으면 주기적으로 통통 튄다.
                float sc = 1f + 0.045f * hv - (down ? 0.07f : 0f) + 0.08f * fl;
                float bob = 0f;
                if (badge > 0) { float ph = (nowMs % 2600) / 2600f; if (ph < 0.22f) bob = -(float)Math.Abs(Math.Sin(ph / 0.22f * Math.PI * 2)) * 2.6f; }
                bool hasHk = it.Hotkey != null && !string.IsNullOrEmpty(it.Hotkey());
                // 아이콘 받침: 포인트 색이 은은하게 도는 원형 메달리온(호버/열림에서 밝아진다)
                UiRect mr = r.Inset(3.5f, 3.5f, 3.5f, hasHk ? 8f : 3.5f); float md = Math.Min(mr.W, mr.H); mr = new UiRect(mr.CenterX - md / 2, mr.CenterY - md / 2, md, md);
                float mg = 0.45f + 0.55f * hv + (open ? 0.4f : 0f); if (mg > 1f) mg = 1f;
                c.Gradient(mr, UiTheme.WithAlpha(acc, (int)(74 * mg)), UiTheme.WithAlpha(acc, (int)(8 * mg)), md / 2);
                c.Stroke(mr, UiTheme.WithAlpha(acc, (int)(70 + 120 * mg)), 1f, md / 2);
                c.Stroke(mr.Inset(1.5f, 1.5f, 1.5f, 1.5f), unchecked((int)0x1EFFFFFF), 1f, md / 2);
                UiRect ir = (hasHk ? r.Inset(4.5f, 3, 4.5f, 8) : r.Inset(3.5f, 3.5f, 3.5f, 3.5f)).Offset(0, bob + (down ? 1f : 0f));
                c.PushScale(sc, ir.CenterX, ir.CenterY);
                c.Icon(it.Icon, it.IconId, ir, 0);
                c.PopScale();

                // 가끔 훑고 지나가는 비스듬한 빛줄기(단추마다 시간이 어긋난다)
                {
                    float cyc = 4200f, ph = ((nowMs + i * 530L) % (long)cyc) / cyc;
                    if ((hot || open) && ph < 0.2f)
                    {
                        float t = ph / 0.2f, sx = r.X - 6f + (r.W + 12f) * t, al = (float)Math.Sin(t * Math.PI);
                        c.PushClip(r.Inset(2.5f, 2.5f, 2.5f, 2.5f));
                        c.Line(sx - 5f, r.Bottom, sx + 7f, r.Y, UiTheme.WithAlpha(unchecked((int)0xFFFFFFFF), (int)(34 * al)), 6f);
                        c.Line(sx + 1f, r.Bottom, sx + 6f, r.Y + r.H * 0.5f, UiTheme.WithAlpha(unchecked((int)0xFFFFFFFF), (int)(26 * al)), 2f);
                        c.PopClip();
                    }
                }
                // 단축키: 단추 아래 가장자리에 걸친 작은 키캡
                string hk = it.Hotkey != null ? it.Hotkey() : null;
                if (!string.IsNullOrEmpty(hk))
                {
                    float kw = Math.Max(15f, UiTextMetrics.Width(hk, 9) + 9);
                    UiRect kr = new UiRect(r.CenterX - kw / 2, r.Bottom - 8.5f, kw, 13);
                    c.Fill(kr.Offset(0, 1.5f), unchecked((int)0x80000000), 4);
                    c.Gradient(kr, unchecked((int)0xF02A3140), unchecked((int)0xF00E1219), 4);
                    c.Stroke(kr, Mix(unchecked((int)0x90A0A8B4), UiTheme.WithAlpha(acc, 230), hv), 1f, 4);
                    c.Text(hk, kr, new UiTextStyle(9, Mix(UiTheme.Text, UiTheme.TextTitle, hv), UiAlign.Center, true));
                }
                // 안 읽은 알림 배지: 흰 테두리의 붉은 구슬, 숨 쉬듯 살짝 커졌다 작아진다
                if (badge > 0)
                {
                    string bs = badge > 99 ? "99+" : badge.ToString();
                    float bw = bs.Length >= 3 ? 25f : (bs.Length == 2 ? 20f : 17f);
                    UiRect br = new UiRect(r.Right - bw + 1, r.Y - 2, bw, 17);
                    float pul = 1f + 0.025f * (float)Math.Sin(nowMs / 260.0);
                    c.PushScale(pul, br.CenterX, br.CenterY);
                    c.Fill(br.Offset(0, 1.5f), unchecked((int)0x90000000), 8.5f);
                    c.Gradient(br, unchecked((int)0xFFFF7A68), unchecked((int)0xFFC3241C), 8.5f);
                    c.Gradient(new UiRect(br.X + 2, br.Y + 1.5f, br.W - 4, br.H * 0.42f), unchecked((int)0x70FFFFFF), unchecked((int)0x08FFFFFF), 6);
                    c.Stroke(br, unchecked((int)0xFFFFFFFF), 1.6f, 8.5f);
                    c.Text(bs, br.Offset(0, 0.5f), new UiTextStyle(10, unchecked((int)0xFFFFFFFF), UiAlign.Center, true));
                    c.PopScale();
                }
            }
            if ((QuickMenu || _slide <= 0f) && Hover >= 0 && Hover < Items.Count && (!QuickMenu || QuickVisible(Hover)))
            {
                UiDockItem hi = Items[Hover];
                int acc = hi.Accent != 0 ? hi.Accent : UiTheme.Gold;
                string hk = hi.Hotkey != null ? hi.Hotkey() : null;
                bool hasKey = !string.IsNullOrEmpty(hk);
                float lw = UiTextMetrics.Width(hi.Label, 12), kw = hasKey ? Math.Max(15f, UiTextMetrics.Width(hk, 9) + 9) : 0f;
                float w = lw + 18 + (hasKey ? kw + 6 : 0);
                UiRect r = RectOf(Hover, screenWidth);
                float tx = Math.Min(Math.Max(4, r.CenterX - w / 2), screenWidth - w - 4);
                UiRect tr = Cards ? new UiRect(Math.Max(4, LeftEdge(screenWidth) - w - 6), r.Y, w, 24) : new UiRect(tx, r.Bottom + 5f, w, 24);          // 아이콘을 가리지 않도록 아래에 표시한다
                c.Fill(tr.Offset(0, 2), unchecked((int)0x70000000), 6);
                c.Gradient(tr, unchecked((int)0xF22B2720), unchecked((int)0xF2101012), 6);
                c.Gradient(new UiRect(tr.X + 1, tr.Y + 1, tr.W - 2, 2), UiTheme.WithAlpha(acc, 200), UiTheme.WithAlpha(acc, 40), 1);   // 위쪽 포인트 색 줄
                c.Stroke(tr, UiTheme.WithAlpha(acc, 150), 1, 6);
                c.Text(hi.Label, new UiRect(tr.X + 9, tr.Y + 1, lw + 2, tr.H), new UiTextStyle(12, UiTheme.Text, UiAlign.Left));
                if (hasKey)
                {
                    UiRect kr = new UiRect(tr.Right - kw - 6, tr.Y + 5.5f, kw, 13);
                    c.Fill(kr, unchecked((int)0xFF0A0D13), 4);
                    c.Stroke(kr, UiTheme.WithAlpha(acc, 170), 1, 4);
                    c.Text(hk, kr, new UiTextStyle(9, UiTheme.TextTitle, UiAlign.Center, true));
                }
            }
        }
    }
}
