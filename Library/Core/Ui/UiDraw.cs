//***************************************************************************
// UiDraw.cs : 여러 위젯/창이 함께 쓰는 그리기 도우미(칸 틀, 목록 행, 홈 막대). IUiCanvas 기본 도형만 쓰므로 어느 렌더러에서나 같게 보인다.
//***************************************************************************
using System;

namespace Core.Ui
{
    public static class UiDraw
    {
        /// <summary>아이템/스킬 칸의 틀. 빈 칸은 안쪽이 파인 느낌, 찬 칸은 등급색 안쪽 빛과 모서리 광택.</summary>
        public static void SlotFrame(IUiCanvas c, UiRect r, bool filled, int grade, float radius = 5)
        {
            if (UiWindow.Skinned) { UiSkin.Slot(c, r, filled, grade, radius); return; }
            c.Fill(r.Offset(0, 1), unchecked((int)0x50000000), radius);
            c.Gradient(r, unchecked((int)0xFF0A0D12), unchecked((int)0xFF191F28), radius);                // 파인 바탕(위가 더 어둡다)
            if (filled)
            {
                int g = UiTheme.Grade(grade);
                c.Gradient(r.Inset(1, 1, 1, 1), UiTheme.WithAlpha(g, 80), UiTheme.WithAlpha(g, 10), radius - 1);
                c.Stroke(r, UiTheme.WithAlpha(g, 235), 1.6f, radius);
                c.Stroke(r.Inflate(-2), UiTheme.WithAlpha(g, 60), 1, radius - 1);
                if (grade >= 3) c.Stroke(r.Inflate(1.5f), UiTheme.WithAlpha(g, 70), 2, radius + 1);        // 높은 등급은 바깥 빛
            }
            else
            {
                c.Stroke(r, unchecked((int)0xFF3A424C), 1.4f, radius);
                c.Line(r.X + 3, r.Y + 1.5f, r.Right - 3, r.Y + 1.5f, unchecked((int)0x60000000), 1.5f);
            }
        }

        /// <summary>목록 행 하나의 바탕(선택/올림/줄무늬).</summary>
        public static void Row(IUiCanvas c, UiRect r, int index, bool selected, bool hover)
        {
            if (selected)
            {
                c.Gradient(r, UiTheme.WithAlpha(UiTheme.Accent, 110), UiTheme.WithAlpha(UiTheme.Accent, 30), 4);
                c.Stroke(r, UiTheme.WithAlpha(UiTheme.Gold, 230), 1.4f, 4);
                c.Fill(new UiRect(r.X + 1, r.Y + 3, 3, r.H - 6), UiTheme.Gold, 1.5f);                       // 왼쪽 강조 막대
                return;
            }
            c.Fill(r, (index & 1) == 0 ? UiTheme.Row : UiTheme.RowAlt, 4);
            if (hover) { c.Fill(r, UiTheme.Hover, 4); c.Stroke(r, UiTheme.WithAlpha(UiTheme.Gold, 90), 1, 4); }
        }

        /// <summary>안쪽이 파인 막대(슬라이더 홈, 진행 막대).</summary>
        public static void Groove(IUiCanvas c, UiRect bar, float fill01, int top, int bottom)
        {
            float rad = bar.H / 2;
            c.Fill(bar, unchecked((int)0xFF080A0E), rad);
            if (fill01 > 0) c.Gradient(new UiRect(bar.X, bar.Y, Math.Max(bar.H, bar.W * fill01), bar.H), top, bottom, rad);
            c.Gradient(new UiRect(bar.X, bar.Y, bar.W, bar.H * 0.5f), unchecked((int)0x30FFFFFF), 0, rad);
            c.Stroke(bar, unchecked((int)0xFF3A424C), 1, rad);
        }

        /// <summary>구분선(가운데가 밝은 금속 줄).</summary>
        public static void Divider(IUiCanvas c, float x1, float x2, float y)
        {
            c.Line(x1, y, x2, y, unchecked((int)0x60000000), 1);
            c.Line(x1, y + 1, x2, y + 1, unchecked((int)0x28FFFFFF), 1);
        }
    }
}
