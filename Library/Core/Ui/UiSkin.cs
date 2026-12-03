//***************************************************************************
// UiSkin.cs : 창 틀 그림(UiWindow.Skinned)과 어울리는 단추/탭/칸/패널 모양. 금빛 단추(고른 탭, 주요 단추), 강철빛 단추(고르지 않은 탭, 보통 단추),
//             붉은 단추, 은테 칸, 어두운 패널을 코드로 그린다. 그림 파일은 필요 없고, 틀 그림이 없으면 쓰이지 않는다(예전 모양).
//***************************************************************************
using System;

namespace Core.Ui
{
    /// <summary>글자 앞에 붙는 작은 아이콘 번호(Assets/ui/glyphs.png 의 칸 번호).</summary>
    public static class UiGlyph
    {
        public const int Attack = 0, Defense = 1, AttackSpeed = 2, Range = 3, Dps = 4, MoveSpeed = 5, HpRegen = 6, MpRegen = 7, Hp = 8, Mp = 9, Kills = 10, Deaths = 11,
            DamageDealt = 12, DamageTaken = 13, CombatPower = 14, Merit = 15, Potion = 16, Info = 17, Sort = 18, Expand = 19, Skill = 20, Rank = 21, Exp = 22, Bag = 23;
    }

    /// <summary>글자 아이콘 한 개를 그리는 위젯(그림이 없으면 아무것도 그리지 않는다).</summary>
    public sealed class UiGlyphView : UiWidget
    {
        public int Id;
        public UiGlyphView(UiRect bounds, int id) { Bounds = bounds; Id = id; }
        protected override void DrawSelf(IUiCanvas c, UiContext ctx) { UiRect r = AbsBounds; UiSkin.Glyph(c, r.X, r.Y, Math.Min(r.W, r.H), Id); }
    }

    public static class UiSkin
    {
        /// <summary>글자 아이콘 그림이 있는가(호스트가 정한다). 없으면 아이콘 자리를 비우지 않고 글만 그린다.</summary>
        public static bool GlyphOn;
        /// <summary>단추 바탕 그림(강철/금빛)이 있는가(호스트가 정한다). 없으면 코드로 그린 단추 모양.</summary>
        public static bool ButtonArtOn;
        /// <summary>글자 아이콘 폭(앞에 붙는 간격 포함): 아이콘이 켜져 있으면 size + 4, 아니면 0.</summary>
        public static float GlyphW(float size) { return GlyphOn ? size + 4 : 0; }
        /// <summary>(x, y) 왼쪽 위에서 size 정사각형 아이콘을 그린다.</summary>
        public static void Glyph(IUiCanvas c, float x, float y, float size, int id)
        {
            if (GlyphOn && id >= 0) c.Icon(UiIconKind.Glyph, (uint)id, new UiRect(x, y, size, size), 0);
        }
        /// <summary>틀 그림이 있는가(창이 이 값을 따른다).</summary>
        public static bool On { get { return UiWindow.Skinned; } }

        private static int Mix(int argb, int to, float t)
        {
            int a = (argb >> 24) & 255, r = (argb >> 16) & 255, g = (argb >> 8) & 255, b = argb & 255, ta = (to >> 24) & 255;
            r += (int)((((to >> 16) & 255) - r) * t); g += (int)((((to >> 8) & 255) - g) * t); b += (int)(((to & 255) - b) * t);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        /// <summary>색 한 벌: 위/아래 바탕, 바깥 윤곽, 안쪽 테두리(밝은 선).</summary>
        private static void Face(IUiCanvas c, UiRect r, int top, int bot, int edge, int rim, float rad, bool hover, bool down, bool enabled)
        {
            if (!enabled) { top = Mix(top, unchecked((int)0xFF20242A), 0.65f); bot = Mix(bot, unchecked((int)0xFF14171B), 0.65f); rim = Mix(rim, unchecked((int)0xFF30353C), 0.7f); }
            else if (down) { top = Mix(top, 0, 0.22f); bot = Mix(bot, 0, 0.22f); }
            else if (hover) { top = Mix(top, unchecked((int)0xFFFFFFFF), 0.16f); bot = Mix(bot, unchecked((int)0xFFFFFFFF), 0.12f); }
            UiRect p = down ? r.Offset(0, 1) : r;
            c.Fill(p.Offset(0, 1.5f), unchecked((int)0x70000000), rad);                          // 아래 그림자
            c.Gradient(p, top, bot, rad);
            c.Gradient(new UiRect(p.X + 1.5f, p.Y + 1.5f, p.W - 3, p.H * 0.45f), unchecked((int)0x3CFFFFFF), unchecked((int)0x04FFFFFF), Math.Max(2, rad - 1.5f));   // 윗면 광택
            c.Stroke(p, edge, 1.5f, rad);
            c.Stroke(p.Inflate(-1.5f), rim, 1f, Math.Max(2, rad - 1.5f));
        }

        /// <summary>단추 바탕 그림(kind 0 강철, 1 금빛)을 그리고 올림/누름/꺼짐은 위에 덧칠한다.</summary>
        private static void Art(IUiCanvas c, UiRect r, int kind, float rad, bool hover, bool down, bool enabled)
        {
            UiRect p = down ? r.Offset(0, 1) : r;
            c.Icon(UiIconKind.ButtonFace, (uint)kind, p, 0);
            if (!enabled) c.Fill(p.Inflate(-1), unchecked((int)0x90101418), rad);
            else if (down) c.Fill(p.Inflate(-1), unchecked((int)0x40000000), rad);
            else if (hover) c.Fill(p.Inflate(-1), unchecked((int)0x30FFFFFF), rad);
        }

        /// <summary>금빛 단추(고른 탭, 주요 단추).</summary>
        public static void Gold(IUiCanvas c, UiRect r, float rad, bool hover, bool down, bool enabled = true)
        {
            if (ButtonArtOn) { Art(c, r, 1, rad, hover, down, enabled); return; }
            Face(c, r, unchecked((int)0xFFF0BC48), unchecked((int)0xFFB06E14), unchecked((int)0xFF4A2C06), unchecked((int)0xB0FFE9A0), rad, hover, down, enabled);
        }

        /// <summary>강철빛 단추(고르지 않은 탭, 보통 단추).</summary>
        public static void Steel(IUiCanvas c, UiRect r, float rad, bool hover, bool down, bool enabled = true)
        {
            if (ButtonArtOn) { Art(c, r, 0, rad, hover, down, enabled); return; }
            Face(c, r, unchecked((int)0xFF475469), unchecked((int)0xFF252E3D), unchecked((int)0xFF0E141C), unchecked((int)0x707F8EA6), rad, hover, down, enabled);
        }

        /// <summary>붉은 단추(위험한 동작).</summary>
        public static void Red(IUiCanvas c, UiRect r, float rad, bool hover, bool down, bool enabled = true)
        {
            Face(c, r, unchecked((int)0xFFD2493A), unchecked((int)0xFF7C1E18), unchecked((int)0xFF3A0A08), unchecked((int)0xA0FFB0A0), rad, hover, down, enabled);
        }

        /// <summary>칸 틀(은테). 빈 칸은 어두운 바탕에 은빛 테두리, 찬 칸은 등급색 안쪽 빛과 테두리.</summary>
        public static void Slot(IUiCanvas c, UiRect r, bool filled, int grade, float radius)
        {
            float rad = Math.Max(radius, 7);
            c.Fill(r.Offset(0, 1.5f), unchecked((int)0x60000000), rad);
            c.Gradient(r, unchecked((int)0xFF141922), unchecked((int)0xFF1E2430), rad);
            if (filled)
            {
                int g = UiTheme.Grade(grade);
                c.Gradient(r.Inset(1, 1, 1, 1), UiTheme.WithAlpha(g, 70), UiTheme.WithAlpha(g, 8), rad - 1);
                c.Stroke(r, UiTheme.WithAlpha(g, 235), 1.6f, rad);
                c.Stroke(r.Inflate(-2), UiTheme.WithAlpha(g, 60), 1, rad - 1);
                if (grade >= 3) c.Stroke(r.Inflate(1.5f), UiTheme.WithAlpha(g, 70), 2, rad + 1);
            }
            else
            {
                c.Stroke(r, unchecked((int)0xFF05080C), 1.6f, rad);
                c.Stroke(r.Inflate(-1.3f), unchecked((int)0x90939CAA), 1f, rad - 1);
                c.Line(r.X + rad, r.Y + 2.3f, r.Right - rad, r.Y + 2.3f, unchecked((int)0x30FFFFFF), 1f);
            }
        }

        /// <summary>패널 바탕: 어두운 남빛 바탕에 가는 테두리.</summary>
        public static void Panel(IUiCanvas c, UiRect r, int fill, float rad)
        {
            c.Gradient(r, unchecked((int)0xB0121A26), unchecked((int)0xB00C121B), rad);
            c.Stroke(r, unchecked((int)0xB0050810), 1.4f, rad);
            c.Stroke(r.Inflate(-1.2f), unchecked((int)0x50657489), 1f, rad);
        }
    }
}
