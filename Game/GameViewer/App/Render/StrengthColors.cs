//***************************************************************************
// StrengthColors.cs : 몬스터 강함 단계(MonsterStrength)를 화면 색으로 바꾼다.
//***************************************************************************
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public static class StrengthColors
    {
        /// <summary>단계 색. 단계를 모르면 fallback.</summary>
        public static Color Of(StrengthTier t, Color fallback)
        {
            int rgb = MonsterStrength.Rgb(t);
            return rgb < 0 ? fallback : Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        }

        /// <summary>
        /// 몬스터 이름 앞에 붙는 강함 마크(마름모, 가로 폭 = size). 단계는 색으로만 구분한다. 단계를 모르면 아무것도 그리지 않는다.
        /// </summary>
        public static void DrawMark(IGfx g, Resources res, StrengthTier t, float cx, float cy, float size, float alpha = 1f)
        {
            int rgb = MonsterStrength.Rgb(t);
            if (rgb < 0 || alpha <= 0.01f) return;
            int a = (int)(255 * (alpha > 1f ? 1f : alpha));
            Color fill = Color.FromArgb(a, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            Pen edge = res.Pen(Color.FromArgb((int)(220 * (a / 255f)), 12, 12, 16), 1.6f);       // 어두운 테두리: 어떤 바닥에서도 보이게
            float h = size / 2f;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            PointF[] pts = { new PointF(cx, cy - h), new PointF(cx + h, cy), new PointF(cx, cy + h), new PointF(cx - h, cy) };       // 모양은 모두 같은 마름모, 단계는 색으로만 구분
            g.DrawPolygon(edge, pts); g.FillPolygon(res.Brush(fill), pts);
            g.SmoothingMode = old;
        }
    }
}
