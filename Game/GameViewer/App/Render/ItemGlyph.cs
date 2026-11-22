//***************************************************************************
// ItemGlyph.cs : 아이템 종류별 작은 그림(물약 병 / 귀환 주문서 / 장비 / 등급 색 보석).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class ItemGlyph
    {
        /// <summary>아이템 종류별 그림(물약 병/주문서/장비/보석). (cx, cy)가 그림의 가운데, r 은 기준 크기. 바닥 아이템, 줍기 연출, 획득 알림이 같이 쓴다.</summary>
        public static void Draw(IGfx g, Resources _res, uint id, GameViewer.Core.Ui.ItemInfo info, int grade, float cx, float cy, float r)
        {
            if (id == 1001 || id == 1002 || id == 1003 || id == 1005)
            {
                bool hp = id == 1001 || id == 1003, grand = id == 1003 || id == 1005;
                Color liquid = hp ? Color.FromArgb(232, 70, 80) : Color.FromArgb(86, 132, 244);
                BarArt.Bottle(g, _res, cx - r * 0.72f, cy - r * 1.0f, r * 1.44f, r * 1.8f, liquid, grand, hp);
                return;
            }
            if (id == 1004)       // 귀환 주문서
            {
                RectangleF p = new RectangleF(cx - r * 0.5f, cy - r * 0.85f, r * 1.0f, r * 1.5f);
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(p.X, p.Y, p.Width, p.Height + 1f), Color.FromArgb(255, 252, 242, 208), Color.FromArgb(255, 206, 176, 118), LinearGradientMode.Vertical))
                    g.FillRectangle(br, p);
                g.DrawRectangle(_res.Pen(230, 84, 56, 26, 1.2f), p.X, p.Y, p.Width, p.Height);
                for (int k = 0; k < 2; ++k)
                {
                    float ry = k == 0 ? p.Y - r * 0.12f : p.Bottom - r * 0.1f;
                    g.FillRectangle(_res.Brush(255, 150, 92, 52), p.X - r * 0.14f, ry, p.Width + r * 0.28f, r * 0.22f);
                    g.DrawRectangle(_res.Pen(230, 40, 22, 8, 1f), p.X - r * 0.14f, ry, p.Width + r * 0.28f, r * 0.22f);
                }
                g.FillEllipse(_res.Brush(150, 90, 235, 205), cx - r * 0.3f, cy - r * 0.3f, r * 0.6f, r * 0.6f);
                g.DrawEllipse(_res.Pen(240, 16, 110, 104, 1.4f), cx - r * 0.3f, cy - r * 0.3f, r * 0.6f, r * 0.6f);
                g.FillEllipse(_res.Brush(255, 200, 40, 50), cx - r * 0.13f, cy + r * 0.3f, r * 0.26f, r * 0.26f);
                return;
            }
            Color gcol = Color.FromArgb(255, (global::Core.Ui.UiTheme.Grade(grade) >> 16) & 255, (global::Core.Ui.UiTheme.Grade(grade) >> 8) & 255, global::Core.Ui.UiTheme.Grade(grade) & 255);
            if (info != null && info.Kind == GameViewer.Core.Ui.ItemKind.Equip)      // 장비: 칼날 + 가드 + 손잡이
            {
                PointF[] blade = { new PointF(cx + r * 0.7f, cy - r * 1.0f), new PointF(cx + r * 0.85f, cy - r * 0.7f), new PointF(cx - r * 0.1f, cy + r * 0.2f), new PointF(cx - r * 0.3f, cy) };
                using (LinearGradientBrush bb = GfxBrush.Linear(new RectangleF(cx - r * 0.3f, cy - r, r * 1.2f, r * 1.3f), Color.FromArgb(255, 236, 242, 252), Color.FromArgb(255, 120, 132, 156), LinearGradientMode.ForwardDiagonal))
                    g.FillPolygon(bb, blade);
                g.DrawPolygon(_res.Pen(240, 20, 24, 40, 1.4f), blade);
                PointF[] guard = { new PointF(cx - r * 0.5f, cy + r * 0.05f), new PointF(cx - r * 0.05f, cy + r * 0.5f), new PointF(cx - r * 0.2f, cy + r * 0.62f), new PointF(cx - r * 0.66f, cy + r * 0.18f) };
                g.FillPolygon(_res.Brush(255, 240, 196, 80), guard);
                g.DrawPolygon(_res.Pen(240, 90, 56, 10, 1.2f), guard);
                g.DrawLine(_res.Pen(255, 120, 74, 40, 3.2f), cx - r * 0.4f, cy + r * 0.4f, cx - r * 0.8f, cy + r * 0.8f);
                g.FillEllipse(_res.Brush(gcol), cx - r * 0.92f, cy + r * 0.72f, r * 0.3f, r * 0.3f);
                return;
            }
            // 그 밖: 등급 색 보석(윗면/좌/우 면으로 나눈 다이아몬드)
            PointF top = new PointF(cx, cy - r * 0.95f), rt = new PointF(cx + r * 0.8f, cy - r * 0.25f), bt = new PointF(cx, cy + r * 0.95f), lf = new PointF(cx - r * 0.8f, cy - r * 0.25f);
            g.FillPolygon(_res.Brush(Col.Dark(gcol, 0.25f)), new PointF[] { top, rt, bt, lf });
            g.FillPolygon(_res.Brush(Col.Light(gcol, 0.45f)), new PointF[] { top, rt, new PointF(cx, cy - r * 0.1f), lf });
            g.FillPolygon(_res.Brush(gcol), new PointF[] { lf, new PointF(cx, cy - r * 0.1f), bt });
            g.DrawLine(_res.Pen(120, 255, 255, 255, 1f), lf.X, lf.Y, rt.X, rt.Y);
            g.DrawPolygon(_res.Pen(240, 16, 18, 30, 1.4f), new PointF[] { top, rt, bt, lf });
            g.FillEllipse(_res.Brush(150, 255, 255, 255), cx - r * 0.35f, cy - r * 0.7f, r * 0.3f, r * 0.2f);
        }
    }
}
