//***************************************************************************
// NpcRenderer.cs : 월드의 NPC. 종류마다 다른 모습(NpcRow.Look: 죽림 노인 / 상인 / 교관 / 약초꾼, 그림은 NpcArt.cs)을 숨 쉬듯 움직이며 그린다.
// 발밑에는 종류 색의 빛 고리와 천천히 도는 표식, 마우스를 올리면 금빛 고리. 머리 위에는 이름과 칭호를 담은 이름표,
// 그 위에 할 일을 알리는 표식(받을 선물/진급 = 오르내리는 느낌표와 반짝임, 레벨 부족 = 흐린 점 셋, 상인 = 금화, 이야기꾼 = 말풍선).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core.Data;

namespace GameViewer.App.Render
{
    public sealed class NpcRenderer
    {
        public const float Height = 4.6f;            // 머리 위(삿갓/모자 끝)까지의 높이(월드 단위)
        private const float Side = 5.0f;             // 그림 정사각형의 한 변(월드 단위)
        private readonly Resources _res;
        public NpcRenderer(Resources res) { _res = res; }

        /// <summary>종류 색: 판다 선물 금색, 상점 주황, 진급 파랑, 이야기 연초록.</summary>
        public static Color Accent(NpcRow n)
        {
            return Color.FromArgb(n.AccentArgb);
        }

        public void DrawFigure(IGfx g, ViewState v, NpcRow n, long now, bool hover)
        {
            float sx = v.ToScreenX(n.X), sy = v.ToScreenY(n.Y), u = v.Px(1f);
            if (sx < -u * 4 || sy < -u * 4 || sx > v.Width + u * 4 || sy > v.Height + u * 6) return;
            Color ac = Accent(n);
            float ru = u * 1.64f;
            // 발밑: 부드러운 그림자와 종류 색의 빛 고리(그 위로 작은 표식 여섯 개가 천천히 돈다)
            int sr, sg, sb; float strength, length;
            ShadowStyle.Lit(out sr, out sg, out sb, out strength, out length);
            int ambient = (int)Math.Clamp(48f * strength, 0f, 255f);
            int contact = (int)Math.Clamp(105f * strength, 0f, 255f);
            g.FillEllipse(_res.Brush(ambient, sr, sg, sb), sx - u * 1.12f, sy - u * 0.30f, u * 2.24f, u * 0.60f);
            g.FillEllipse(_res.Brush(26, ac.R, ac.G, ac.B), sx - ru * 1.45f, sy - ru * 0.5f, ru * 2.9f, ru * 1.0f);
            g.DrawEllipse(_res.Pen(hover ? 230 : 110, ac.R, ac.G, ac.B, hover ? 2f : 1.2f), sx - ru * 1.45f, sy - ru * 0.5f, ru * 2.9f, ru * 1.0f);
            double spin = now / 2200.0 + n.Id;
            for (int k = 0; k < 6; ++k)
            {
                double a = spin + k * Math.PI / 3.0;
                float px = sx + (float)Math.Cos(a) * ru * 1.45f, py = sy + (float)Math.Sin(a) * ru * 0.5f, r = Math.Max(1.4f, ru * 0.07f);
                g.FillEllipse(_res.Brush(hover ? 230 : 140, ac.R, ac.G, ac.B), px - r, py - r, r * 2f, r * 2f);
            }
            if (hover) g.DrawEllipse(_res.Pen(90, 255, 240, 170, 5f), sx - ru * 1.45f, sy - ru * 0.5f, ru * 2.9f, ru * 1.0f);

            // 접지 그림자는 선택 고리와 분리하여 발 바로 아래에 표시한다.
            g.FillEllipse(_res.Brush(contact, sr, sg, sb), sx - u * 0.68f, sy - u * 0.16f, u * 1.36f, u * 0.32f);
            float side = u * Side, bob = (float)Math.Sin(now / 650.0 + n.Id * 1.7) * 0.007f;
            new DockIcons(g).DrawNpc(n.Look, new RectangleF(sx - side / 2f, sy - side * 0.94f, side, side), bob);
        }

        /// <summary>머리 위 이름표(이름 + 칭호)와 할 일 표식. gift = 지금 받을 선물/진급이 있다, tooLow = 아직 레벨이 모자란다.</summary>
        public void DrawPlate(IGfx g, ViewState v, NpcRow n, long now, bool gift, bool hover, bool tooLow = false)
        {
            float sx = v.ToScreenX(n.X), sy = v.ToScreenY(n.Y) - v.Px(Height + 0.3f);
            if (sx < -140 || sy < -90 || sx > v.Width + 140 || sy > v.Height + 80) return;
            Color ac = Accent(n);
            Font font = _res.Bold;
            string title = n.TitleShown;
            float tw = g.MeasureString(n.Name, font).Width, sw = g.MeasureString(title, _res.Small).Width;
            float w = Math.Max(70f, Math.Max(tw, sw) + 38f), h = 34f, x = sx - w / 2f, y = sy - h / 2f;
            using (GraphicsPath pl = P.RoundPath(x, y, w, h, 9f))
            {
                using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(x, y - 1, w, h + 2), Color.FromArgb(hover ? 215 : 185, 30, 36, 46), Color.FromArgb(hover ? 230 : 200, 8, 10, 16), 90f))
                    g.FillPath(bg, pl);
                g.DrawPath(_res.Pen(230, 20, 16, 12, 2.4f), pl);
                g.DrawPath(_res.Pen(hover ? 255 : 190, ac.R, ac.G, ac.B, 1.2f), pl);
            }
            g.FillRectangle(_res.Brush(200, ac.R, ac.G, ac.B), x + 6f, y + h - 7f, w - 12f, 1.2f);       // 이름과 칭호 사이가 아니라 아래쪽 장식선
            DrawKindChip(g, n, x + 13f, y + 11f, ac);
            _res.OutlinedText(g, n.Name, font, Color.FromArgb(246, 244, 232), sx + 5f, y + 11f, _res.Center);
            _res.OutlinedText(g, title, _res.Small, Color.FromArgb(230, ac.R, ac.G, ac.B), sx + 5f, y + 24f, _res.Center);
            DrawMarker(g, n, now, gift, tooLow, sx, y - 6f, ac);
        }

        /// <summary>이름 앞의 종류 표시 점(작은 마름모).</summary>
        private void DrawKindChip(IGfx g, NpcRow n, float cx, float cy, Color ac)
        {
            PointF[] d = { new PointF(cx, cy - 5f), new PointF(cx + 4.5f, cy), new PointF(cx, cy + 5f), new PointF(cx - 4.5f, cy) };
            g.FillPolygon(_res.Brush(255, ac.R, ac.G, ac.B), d);
            g.DrawPolygon(_res.Pen(230, 20, 16, 12, 1.2f), d);
        }

        private void DrawMarker(IGfx g, NpcRow n, long now, bool gift, bool tooLow, float cx, float baseY, Color ac)
        {
            if (gift)
            {
                float bob = (float)Math.Sin(now / 260.0) * 3.5f, cy = baseY - 15f + bob, r = 11.5f;
                float pulse = 0.5f + 0.5f * (float)Math.Sin(now / 320.0);
                g.FillEllipse(_res.Brush((int)(60 + 60 * pulse), ac.R, ac.G, ac.B), cx - r - 7f, cy - r - 7f, (r + 7f) * 2f, (r + 7f) * 2f);
                g.FillEllipse(_res.Brush(255, ac.R, ac.G, ac.B), cx - r, cy - r, r * 2f, r * 2f);
                g.DrawEllipse(_res.Pen(255, 70, 40, 6, 1.8f), cx - r, cy - r, r * 2f, r * 2f);
                g.FillEllipse(_res.Brush(120, 255, 255, 255), cx - r * 0.7f, cy - r * 0.85f, r * 0.9f, r * 0.55f);
                if (n.IsPromote)
                {
                    PointF[] arrow = { new PointF(cx, cy - 7f), new PointF(cx + 6.5f, cy + 0.5f), new PointF(cx + 2.4f, cy + 0.5f), new PointF(cx + 2.4f, cy + 7f), new PointF(cx - 2.4f, cy + 7f), new PointF(cx - 2.4f, cy + 0.5f), new PointF(cx - 6.5f, cy + 0.5f) };
                    g.FillPolygon(_res.Brush(255, 255, 255, 255), arrow); g.DrawPolygon(_res.Pen(220, 20, 50, 110, 1.2f), arrow);
                }
                else _res.OutlinedText(g, "!", _res.Bold, Color.FromArgb(110, 50, 8), cx, cy, _res.Center);
                for (int k = 0; k < 3; ++k)                                                                  // 둘레를 도는 반짝임
                {
                    double a = now / 700.0 + k * 2.094;
                    float sx2 = cx + (float)Math.Cos(a) * (r + 9f), sy2 = cy + (float)Math.Sin(a) * (r + 9f), q = 2.6f + 1.2f * (float)Math.Sin(now / 200.0 + k);
                    g.FillPolygon(_res.Brush(230, 255, 248, 210), new PointF[] { new PointF(sx2, sy2 - q), new PointF(sx2 + q * 0.3f, sy2 - q * 0.3f), new PointF(sx2 + q, sy2), new PointF(sx2 + q * 0.3f, sy2 + q * 0.3f), new PointF(sx2, sy2 + q), new PointF(sx2 - q * 0.3f, sy2 + q * 0.3f), new PointF(sx2 - q, sy2), new PointF(sx2 - q * 0.3f, sy2 - q * 0.3f) });
                }
            }
            else if (tooLow)
            {
                float cy = baseY - 11f, r = 9f;
                g.FillEllipse(_res.Brush(170, 60, 66, 78), cx - r, cy - r, r * 2f, r * 2f);
                g.DrawEllipse(_res.Pen(200, 150, 156, 170, 1.4f), cx - r, cy - r, r * 2f, r * 2f);
                for (int k = -1; k <= 1; ++k) g.FillEllipse(_res.Brush(230, 214, 220, 232), cx + k * 4.6f - 1.4f, cy - 1.4f, 2.8f, 2.8f);
            }
            else if (n.IsShop)
            {
                float bob = (float)Math.Sin(now / 520.0) * 2f, cy = baseY - 12f + bob, r = 9f;
                g.FillEllipse(_res.Brush(255, 255, 214, 90), cx - r, cy - r, r * 2f, r * 2f);
                g.DrawEllipse(_res.Pen(255, 130, 84, 10, 1.6f), cx - r, cy - r, r * 2f, r * 2f);
                g.DrawEllipse(_res.Pen(170, 190, 120, 20, 1.2f), cx - r * 0.62f, cy - r * 0.62f, r * 1.24f, r * 1.24f);
                g.FillRectangle(_res.Brush(235, 150, 96, 14), cx - 1.2f, cy - r * 0.5f, 2.4f, r);
            }
            else if (!n.IsPetGift && !n.IsPromote)
            {
                float bob = (float)Math.Sin(now / 640.0) * 1.6f, cy = baseY - 13f + bob;
                using (GraphicsPath b = P.RoundPath(cx - 12f, cy - 8f, 24f, 15f, 6f))
                {
                    g.FillPath(_res.Brush(235, 250, 252, 248), b); g.DrawPath(_res.Pen(230, 40, 60, 50, 1.4f), b);
                }
                g.FillPolygon(_res.Brush(235, 250, 252, 248), new PointF[] { new PointF(cx - 4f, cy + 6.5f), new PointF(cx + 1f, cy + 6.5f), new PointF(cx - 3f, cy + 11f) });
                for (int k = -1; k <= 1; ++k) g.FillEllipse(_res.Brush(255, 70, 100, 84), cx + k * 5f - 1.5f, cy - 1.5f, 3f, 3f);
            }
        }
    }
}
