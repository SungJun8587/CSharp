//***************************************************************************
// UiWidgets.cs : 기본 위젯 - 글자, 판, 버튼, 탭, 체크박스, 슬라이더, 수량 조절, 재화 표시.
// 목록/격자처럼 데이터가 많은 위젯은 UiLists.cs.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Core.Ui
{
    public sealed class UiLabel : UiWidget
    {
        public string Text = "";
        public Func<string> TextFn;
        public UiTextStyle Style = new UiTextStyle();
        public UiLabel() { }
        public UiLabel(string text, UiRect bounds, UiTextStyle style = null) { Text = text; Bounds = bounds; if (style != null) Style = style; }
        protected override void DrawSelf(IUiCanvas c, UiContext ctx) { c.Text(TextFn != null ? TextFn() : Text, AbsBounds, Style); }
    }

    /// <summary>배경만 있는 판(묶음 표시용).</summary>
    public sealed class UiPanel : UiWidget
    {
        public int Fill = unchecked((int)0x40000000);
        public int Border = unchecked((int)0x30FFFFFF);
        public float Radius = 6;
        public UiPanel(UiRect bounds) { Bounds = bounds; }
        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            if (UiWindow.Skinned && (Fill >> 24) != 0 && (Fill >> 24) < 0x80 && Border != 0) { UiSkin.Panel(c, r, Fill, Math.Max(Radius, 8)); return; }          // 반투명 상자 패널만(진한 바탕을 직접 정한 패널은 그대로)
            if ((Fill >> 24) != 0) c.Gradient(r, UiTheme.WithAlpha(Fill, Math.Min(255, ((Fill >> 24) & 255) + 20)), Fill, Radius);
            if (Border != 0) { c.Stroke(r, unchecked((int)0x90000000), 1.4f, Radius); c.Stroke(r.Inflate(-1.2f), Border, 1, Radius); }
        }
    }

    public enum UiButtonStyle { Normal, Primary, Danger, Flat, Close }

    public sealed class UiButton : UiWidget
    {
        public override bool WantsHand { get { return Enabled; } }
        public string Text;
        public Action Click;
        public UiButtonStyle Style = UiButtonStyle.Normal;
        /// <summary>닫기 단추의 X 가 창 틀 그림에 이미 그려져 있다: 올렸을 때의 빛만 그린다.</summary>
        public bool FrameBaked;
        /// <summary>글자 앞에 붙일 아이콘 번호(UiGlyph, 틀 그림을 쓸 때만 보인다). -1 이면 없음.</summary>
        public int Glyph = -1;
        public UiButton(string text, Action click) { Text = text; Click = click; }
        public UiButton(string text, UiRect bounds, Action click) { Text = text; Bounds = bounds; Click = click; }
        public override bool HitSelf { get { return true; } }

        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0; }
        public override void OnPointerUp(float ax, float ay, int button)
        {
            if (button == 0 && Enabled && AbsBounds.Contains(ax, ay) && Click != null) Click();
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            bool hover = IsHover(ctx) && Enabled, down = IsPressed(ctx) && hover;
            if (Style == UiButtonStyle.Close)
            {
                if (FrameBaked) { if (hover) c.Fill(r.Inflate(-1), down ? unchecked((int)0x70A01C18) : unchecked((int)0x50FF8A60), r.W / 2); return; }
                DrawClose(c, r, hover, down); return;
            }
            if (UiWindow.Skinned && (Style == UiButtonStyle.Normal || Style == UiButtonStyle.Primary || Style == UiButtonStyle.Danger))
            {
                if (Style == UiButtonStyle.Primary) UiSkin.Gold(c, r, 6, hover, down, Enabled);
                else if (Style == UiButtonStyle.Danger) UiSkin.Red(c, r, 6, hover, down, Enabled);
                else UiSkin.Steel(c, r, 6, hover, down, Enabled);
                int stx = !Enabled ? UiTheme.Disabled : unchecked((int)0xFFFFFFFF);
                UiRect tr = down ? r.Offset(0, 1) : r;
                if (Glyph >= 0 && UiSkin.GlyphOn)
                {
                    float gs = Math.Max(1, Math.Min(20, Math.Min(r.H - 8, r.W / 3)));
                    float font = UiTextMetrics.Fit(Text, 16, tr.W - gs - 13, tr.H - 4);
                    float tw = UiTextMetrics.Width(Text, font), total = gs + (Text.Length > 0 ? 5 + tw : 0), gx = tr.X + (tr.W - total) / 2f;
                    UiSkin.Glyph(c, gx, tr.Y + (tr.H - gs) / 2f, gs, Glyph);
                    if (Text.Length > 0) c.Text(Text, new UiRect(gx + gs + 5, tr.Y, tw + 4, tr.H), new UiTextStyle(font, stx, UiAlign.Left, Style != UiButtonStyle.Normal));
                    return;
                }
                c.Text(Text, tr, new UiTextStyle(UiTextMetrics.Fit(Text, 16, tr.W - 8, tr.H - 4), stx, UiAlign.Center, Style != UiButtonStyle.Normal));
                return;
            }
            int top, bot, border, txt = UiTheme.Text;
            switch (Style)
            {
                case UiButtonStyle.Primary: top = unchecked((int)0xFF947344); bot = unchecked((int)0xFF574329); border = UiTheme.SelectionGold; txt = unchecked((int)0xFFFFFFFF); break;
                case UiButtonStyle.Danger: top = unchecked((int)0xFFB4483C); bot = unchecked((int)0xFF6A201A); border = unchecked((int)0xFFE88A7E); txt = unchecked((int)0xFFFFFFFF); break;
                case UiButtonStyle.Flat: top = hover ? unchecked((int)0x40FFFFFF) : 0; bot = top; border = 0; break;
                default: top = UiTheme.SurfaceHover; bot = UiTheme.SurfaceDeep; border = UiTheme.BorderSlate; break;
            }
            if (!Enabled) { top = unchecked((int)0xFF2A2F36); bot = unchecked((int)0xFF1C2026); border = unchecked((int)0xFF3A3F46); txt = UiTheme.Disabled; }
            else if (down) { top = Darken(top); bot = Darken(bot); }
            else if (hover && Style != UiButtonStyle.Flat) { top = Lighten(top); bot = Lighten(bot); }
            if ((top >> 24) != 0)
            {
                c.Fill(r.Offset(0, 1), unchecked((int)0x60000000), 5);                                     // 아래 그림자
                c.Gradient(r, top, bot, 5);
                if (Style != UiButtonStyle.Flat && !down) c.Gradient(new UiRect(r.X + 1, r.Y + 1, r.W - 2, r.H * 0.46f), unchecked((int)0x30FFFFFF), unchecked((int)0x04FFFFFF), 4);   // 위쪽 광택
            }
            if (border != 0) c.Stroke(r, border, 1.2f, 5);
            if (Style != UiButtonStyle.Flat && Enabled) c.Stroke(r.Inflate(-1.5f), unchecked((int)0x22FFFFFF), 1, 4);
            if (hover && !down && Style != UiButtonStyle.Flat) c.Stroke(r.Inflate(-1), unchecked((int)0x60FFFFFF), 1, 4);
            c.Text(Text, down ? r.Offset(0, 1) : r, new UiTextStyle(UiTextMetrics.Fit(Text, 16, r.W - 8, r.H - 4), txt, UiAlign.Center, Style != UiButtonStyle.Normal && Style != UiButtonStyle.Flat));
        }

        /// <summary>창 오른쪽 위 닫기 단추: 둥근 금속판에 또렷한 X. 올리면 붉게 밝아지고 누르면 눌린다.</summary>
        private static void DrawClose(IUiCanvas c, UiRect r, bool hover, bool down)
        {
            float lw = Math.Max(1.7f, r.H * 0.115f), rad = Math.Max(4f, r.H * 0.28f);
            UiRect p = down ? r.Offset(0, 1) : r;
            if (!hover) { c.Gradient(p, UiTheme.SurfaceRaised, UiTheme.SurfaceInset, rad); c.Stroke(p, UiTheme.BorderMetal, 1f, rad); }
            if (hover) { c.Fill(p, down ? unchecked((int)0xB0A01C18) : unchecked((int)0x90E04A3A), rad); c.Stroke(p, unchecked((int)0x70FFD2B8), 1f, rad); }          // 올렸을 때만 반투명 붉은 판
            float cx = p.X + p.W / 2, cy = p.Y + p.H / 2, a = Math.Max(3f, Math.Min(p.W, p.H) * 0.2f);
            int xc = hover ? unchecked((int)0xFFFFFFFF) : UiTheme.TextTitle;
            c.Line(cx - a, cy - a + 1, cx + a, cy + a + 1, unchecked((int)0x70000000), lw + 0.8f);          // 얇은 그림자: 어떤 바탕에서도 읽힌다
            c.Line(cx - a, cy + a + 1, cx + a, cy - a + 1, unchecked((int)0x70000000), lw + 0.8f);
            c.Line(cx - a, cy - a, cx + a, cy + a, xc, lw);
            c.Line(cx - a, cy + a, cx + a, cy - a, xc, lw);
        }

        internal static int Lighten(int argb) { return Mix(argb, 255, 0.18f); }
        internal static int Darken(int argb) { return Mix(argb, 0, 0.25f); }
        private static int Mix(int argb, int to, float t)
        {
            int a = (argb >> 24) & 255, r = (argb >> 16) & 255, g = (argb >> 8) & 255, b = argb & 255;
            r += (int)((to - r) * t); g += (int)((to - g) * t); b += (int)((to - b) * t);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }
    }

    public sealed class UiTabBar : UiWidget
    {
        public override bool WantsHand { get { return Enabled; } }
        public string[] Tabs;
        public int Selected;
        public Action<int> Changed;
        /// <summary>이미 고른 탭을 다시 눌러도 Changed 를 부른다(위 탭을 누르면 서브탭을 처음으로 돌리는 식).</summary>
        public bool NotifyOnReselect;
        /// <summary>탭마다 붙는 알림 개수(0 이면 안 보임). 예: 안 읽은 우편 수.</summary>
        public Func<int, int> Badge;
        public UiTabBar(string[] tabs, UiRect bounds, Action<int> changed) { Tabs = tabs; Bounds = bounds; Changed = changed; }
        public override bool HitSelf { get { return true; } }

        public int TabAt(float ax)
        {
            if (Tabs == null || Tabs.Length == 0 || Bounds.W <= 0 || ax < AbsX || ax >= AbsX + Bounds.W) return -1;
            float w = Bounds.W / Tabs.Length;
            int i = (int)((ax - AbsX) / w);
            return i < 0 || i >= Tabs.Length ? -1 : i;
        }

        public void Select(int i)
        {
            if (Tabs == null || i < 0 || i >= Tabs.Length || i == Selected) return;
            Selected = i;
            if (Changed != null) Changed(i);
        }

        public override bool OnPointerDown(float ax, float ay, int button) { return Enabled && button == 0 && TabAt(ax) >= 0; }
        public override void OnPointerUp(float ax, float ay, int button) { if (Enabled && button == 0 && AbsBounds.Contains(ax, ay)) { int i = TabAt(ax); if (i >= 0) { if (i == Selected && NotifyOnReselect && Changed != null) Changed(i); else Select(i); } } }
        public override bool OnKeyDown(int vk)
        {
            if (!Enabled || Tabs == null || Tabs.Length == 0) return false;
            if (vk == 9) { Select((Selected + 1) % Tabs.Length); return true; }                       // Tab (방향키는 창 안의 목록/격자가 쓴다)
            return false;
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            if (Tabs == null || Tabs.Length == 0 || AbsBounds.W <= 0) return;
            UiRect r = AbsBounds;
            float w = r.W / Tabs.Length;
            int hoverTab = Enabled && IsHover(ctx) ? TabAt(ctx.PointerX) : -1;
            for (int i = 0; i < Tabs.Length; ++i)
            {
                UiRect t = new UiRect(r.X + i * w + 1, r.Y, w - 2, r.H);
                bool sel = i == Selected;
                if (UiWindow.Skinned)
                {
                    if (sel) UiSkin.Gold(c, t, 6, false, false, Enabled); else UiSkin.Steel(c, t, 6, hoverTab == i, false, Enabled);
                }
                else if (sel && Enabled)
                {
                    c.Gradient(t, UiTheme.WithAlpha(UiTheme.Accent, 190), UiTheme.WithAlpha(UiTheme.Accent, 50), 5);
                    c.Gradient(new UiRect(t.X + 1, t.Y + 1, t.W - 2, t.H * 0.45f), unchecked((int)0x34FFFFFF), unchecked((int)0x04FFFFFF), 4);
                    c.Stroke(t, UiTheme.WithAlpha(UiTheme.Gold, 190), 1.2f, 5);
                    c.Line(t.X + 6, t.Bottom - 1.5f, t.Right - 6, t.Bottom - 1.5f, Enabled ? UiTheme.Gold : UiTheme.Disabled, 2.5f);
                }
                else
                {
                    c.Fill(t, hoverTab == i ? unchecked((int)0x30FFFFFF) : unchecked((int)0x16FFFFFF), 5);
                    c.Stroke(t, unchecked((int)0x30FFFFFF), 1, 5);
                }
                int n = Badge != null ? Badge(i) : 0;
                UiRect label = t.Inset(3, 1, n > 0 ? 21 : 3, 1);
                c.Text(Tabs[i], label, new UiTextStyle(UiTextMetrics.Fit(Tabs[i], 16, label.W, label.H), !Enabled ? UiTheme.Disabled : sel ? unchecked((int)0xFFFFFFFF) : (UiWindow.Skinned ? unchecked((int)0xFFC9D2E0) : UiTheme.TextDim), UiAlign.Center, sel));
                if (n > 0)
                {
                    UiRect b = new UiRect(t.Right - 18, t.Y + 2, 16, 14);
                    c.Fill(b, unchecked((int)0xFFD8453A), 7);
                    c.Text(n > 99 ? "99" : n.ToString(CultureInfo.InvariantCulture), b, new UiTextStyle(10, unchecked((int)0xFFFFFFFF), UiAlign.Center, true));
                }
            }
        }
    }

    public sealed class UiCheckbox : UiWidget
    {
        public override bool WantsHand { get { return Enabled; } }
        public string Text;
        public bool Checked;
        public Action<bool> Changed;
        public UiCheckbox(string text, UiRect bounds, bool value, Action<bool> changed) { Text = text; Bounds = bounds; Checked = value; Changed = changed; }
        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0; }
        public override void OnPointerUp(float ax, float ay, int button)
        {
            if (button != 0 || !Enabled || !AbsBounds.Contains(ax, ay)) return;
            Checked = !Checked;
            if (Changed != null) Changed(Checked);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            UiRect box = new UiRect(r.X, r.Y + (r.H - 18) / 2, 18, 18);
            c.Gradient(box, Checked && Enabled ? UiTheme.SurfaceSelected : UiTheme.SurfaceInset, UiTheme.SurfaceDeep, 4);
            c.Stroke(box, !Enabled ? UiTheme.BorderSlate : Checked || IsHover(ctx) ? UiTheme.SelectionGold : UiTheme.BorderSlate, 1.5f, 4);
            if (Checked)
            {
                c.Fill(box.Inset(3, 3, 3, 3), UiTheme.WithAlpha(UiTheme.Accent, 90), 2);
                c.Line(box.X + 4, box.Y + 9.5f, box.X + 8, box.Y + 13, unchecked((int)0xFF000000), 3.5f);
                c.Line(box.X + 8, box.Y + 13, box.X + 14, box.Y + 5, unchecked((int)0xFF000000), 3.5f);
                c.Line(box.X + 4, box.Y + 9, box.X + 8, box.Y + 13, Enabled ? UiTheme.Gold : UiTheme.Disabled, 2.5f);
                c.Line(box.X + 8, box.Y + 13, box.X + 14, box.Y + 5, Enabled ? UiTheme.Gold : UiTheme.Disabled, 2.5f);
            }
            c.Text(Text, new UiRect(r.X + 26, r.Y, r.W - 26, r.H), new UiTextStyle(UiTextMetrics.Fit(Text, 15, r.W - 26, r.H - 2), Enabled ? UiTheme.Text : UiTheme.Disabled));
        }
    }

    /// <summary>값 슬라이더. 라벨 | 트랙 | 값 글자. 끄는 동안 Changed 가 계속 불린다.</summary>
    public sealed class UiSlider : UiWidget
    {
        public override bool WantsHand { get { return Enabled; } }
        public string Text;
        public int Min, Max, Step = 1, Value;
        public Action<int> Changed;
        public Func<int, string> Format;
        public float LabelW = 110, ValueW = 52;
        private bool _drag;
        public UiSlider(string text, UiRect bounds, int min, int max, int value, Action<int> changed) { Text = text; Bounds = bounds; Min = min; Max = max; Value = value; Changed = changed; }
        public override bool HitSelf { get { return true; } }

        private UiRect Track { get { UiRect r = AbsBounds; return new UiRect(r.X + LabelW, r.Y, Math.Max(12, r.W - LabelW - ValueW), r.H); } }

        public void SetValue(int v, bool notify)
        {
            if (Step > 1) v = Min + (int)Math.Round((v - Min) / (double)Step) * Step;
            v = Math.Max(Min, Math.Min(Max, v));
            if (v == Value) return;
            Value = v;
            if (notify && Changed != null) Changed(v);
        }

        private void FromX(float ax)
        {
            UiRect t = Track;
            float f = (ax - (t.X + 6)) / Math.Max(1, t.W - 12);
            SetValue(Min + (int)Math.Round(Math.Max(0, Math.Min(1, f)) * (Max - Min)), true);
        }

        public override bool OnPointerDown(float ax, float ay, int button)
        {
            if (button != 0 || !Enabled) return false;
            _drag = true; FromX(ax); return true;
        }
        public override void OnPointerMove(float ax, float ay) { if (_drag && Enabled) FromX(ax); }
        public override void OnPointerUp(float ax, float ay, int button) { _drag = false; }
        public override bool OnWheel(float ax, float ay, int delta) { if (!Enabled || delta == 0) return false; SetValue((int)Math.Clamp((long)Value + (delta > 0 ? (long)Step : -(long)Step), Min, Math.Max(Min, Max)), true); return true; }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds, t = Track;
            c.Text(Text, new UiRect(r.X, r.Y, LabelW, r.H), new UiTextStyle(UiTextMetrics.Fit(Text, 15, LabelW - 4, r.H - 2), Enabled ? UiTheme.Text : UiTheme.Disabled));
            float cy = r.CenterY;
            UiRect bar = new UiRect(t.X + 6, cy - 3, t.W - 12, 6);
            float f = Max > Min ? (float)Math.Clamp(((double)Value - Min) / ((double)Max - Min), 0, 1) : 0;
            UiDraw.Groove(c, bar, f, Enabled ? UiTheme.Gold : UiTheme.Disabled, Enabled ? UiTheme.BorderMetal : UiTheme.BorderSlate);
            float kx = bar.X + bar.W * f;
            bool hot = Enabled && (_drag || IsHover(ctx));
            c.Fill(new UiRect(kx - 7, cy - 5, 14, 14), unchecked((int)0x50000000), 7);
            c.Gradient(new UiRect(kx - 7.5f, cy - 7.5f, 15, 15), !Enabled ? UiTheme.Disabled : hot ? UiTheme.TextTitle : UiTheme.SelectionGold, Enabled ? UiTheme.BorderMetal : UiTheme.SurfaceDeep, 7.5f);
            c.Stroke(new UiRect(kx - 7.5f, cy - 7.5f, 15, 15), unchecked((int)0xFF4A3510), 1.4f, 7.5f);
            c.Fill(new UiRect(kx - 2.5f, cy - 2.5f, 5, 5), unchecked((int)0xFF5A4012), 2.5f);
            c.Text(Format != null ? Format(Value) : Value.ToString(CultureInfo.InvariantCulture), new UiRect(r.Right - ValueW, r.Y, ValueW, r.H), new UiTextStyle(13, UiTheme.TextDim, UiAlign.Right));
        }
    }

    /// <summary>수량 조절: [−] 값 [+] [최대]. Min..Max 로 자른다.</summary>
    public sealed class UiStepper : UiWidget
    {
        public override bool WantsHand { get { return Enabled; } }
        public int Min = 1, Max = 99, Value = 1;
        public Action<int> Changed;
        private readonly UiLabel _label;
        public UiStepper(float x, float y, Action<int> changed)
        {
            Bounds = new UiRect(x, y, 150, 26);
            Changed = changed;
            Add(new UiButton("−", new UiRect(0, 0, 26, 26), delegate { if (Enabled && Value > Min) Set(Value - 1); }));
            _label = Add(new UiLabel("1", new UiRect(28, 0, 40, 26), new UiTextStyle(14, UiTheme.Text, UiAlign.Center, true)));
            Add(new UiButton("+", new UiRect(70, 0, 26, 26), delegate { if (Enabled && Value < Max) Set(Value + 1); }));
            Add(new UiButton("최대", new UiRect(100, 0, 50, 26), delegate { if (Enabled) Set(Max); }));
        }

        public void SetRange(int min, int max) { Min = min; Max = Math.Max(min, max); Set(Value, false); }
        public void Set(int v) { Set(v, true); }
        private void Set(int v, bool notify)
        {
            v = Math.Max(Min, Math.Min(Max, v));
            bool changed = v != Value;
            Value = v;
            _label.Text = v.ToString(CultureInfo.InvariantCulture);
            if (changed && notify && Changed != null) Changed(v);
        }
    }

    /// <summary>아이콘 하나를 칸 모양으로 보여 준다(선택 정보, 상점 상세).</summary>
    public sealed class UiIconView : UiWidget
    {
        public UiIconKind Kind = UiIconKind.Item; public uint Id; public int Grade;
        public UiIconView(UiRect bounds) { Bounds = bounds; }
        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            bool filled = Id != 0 || Kind == UiIconKind.Equip;       // 장비의 Id 는 부위 번호(0 = 무기)
            UiDraw.SlotFrame(c, r, filled, Grade, 6);
            if (filled) c.Icon(Kind, Id, r.Inset(6, 6, 6, 6), Grade);
        }
    }

    /// <summary>재화 줄: 보유 재화를 오른쪽 정렬로 "아이콘 숫자" 칩으로 그린다.</summary>
    public sealed class UiCurrencyBar : UiWidget
    {
        public Func<IList<KeyValuePair<uint, ulong>>> Source;
        public UiCurrencyBar(UiRect bounds, Func<IList<KeyValuePair<uint, ulong>>> source) { Bounds = bounds; Source = source; }

        public static string Group(ulong v) { return v.ToString("N0", CultureInfo.InvariantCulture); }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            IList<KeyValuePair<uint, ulong>> list = Source != null ? Source() : null;
            if (list == null) return;
            UiRect r = AbsBounds;
            UiTextStyle st = new UiTextStyle(13, UiTheme.Text, UiAlign.Right, true);
            float x = r.Right;
            for (int i = list.Count - 1; i >= 0; --i)
            {
                string s = Group(list[i].Value);
                float w = UiTextMetrics.Width(s, 13) + 6;
                UiRect chip = new UiRect(x - w - 30, r.Y + 2, w + 30, r.H - 4);
                c.Gradient(chip, unchecked((int)0xFF090B10), unchecked((int)0xFF1B212B), chip.H / 2);
                c.Stroke(chip, unchecked((int)0xFF4A5360), 1, chip.H / 2);
                c.Text(s, new UiRect(x - w - 4, r.Y, w, r.H), st);
                x -= w + 2;
                c.Icon(UiIconKind.Currency, list[i].Key, new UiRect(x - 24, r.Y + (r.H - 18) / 2, 18, 18), 0);
                x -= 34;
            }
        }
    }
}
