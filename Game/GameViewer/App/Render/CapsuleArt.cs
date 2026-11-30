//***************************************************************************
// CapsuleArt.cs : 순간이동 캡슐 그림. 똑바로 선 알약 모양 - 위쪽은 푸른 빛이 소용돌이치는 유리, 아래쪽은 어두운 금속에 금띠와 룬 점.
// 뒤에는 청록 빛 번짐과 포털 고리, 주변에 반짝이는 별이 있다(모두 천천히 숨 쉰다). 바닥 아이템, 줍기 연출, 획득 알림(ItemGlyph)과 가방/상점 칸(GdiUiCanvas)이 같은 그림을 쓴다. (cx, cy) 가운데, r 은 기준 크기.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class CapsuleArt
    {
        public const uint Id = 1201;
        public static bool Is(uint id) { return id == Id; }

        private static void Star(IGfx g, Resources res, float x, float y, float s, int a)
        {
            PointF[] p = { new PointF(x, y - s), new PointF(x + s * 0.22f, y - s * 0.22f), new PointF(x + s, y), new PointF(x + s * 0.22f, y + s * 0.22f),
                           new PointF(x, y + s), new PointF(x - s * 0.22f, y + s * 0.22f), new PointF(x - s, y), new PointF(x - s * 0.22f, y - s * 0.22f) };
            g.FillPolygon(res.Brush(a, 235, 255, 255), p);
        }

        public static void Draw(IGfx g, Resources res, float cx, float cy, float r, long now)
        {
            float pulse = 0.5f + 0.5f * (float)Math.Sin(now / 380.0);
            g.FillEllipse(res.Brush(70, 0, 0, 0), cx - r * 0.5f, cy + r * 0.84f, r * 1.0f, r * 0.18f);
            for (int k = 0; k < 4; ++k)                                                                  // 청록 빛 번짐
            {
                float hr = r * (1.0f - 0.16f * k);
                g.FillEllipse(res.Brush((int)((14 + 10 * k) * (0.7f + 0.6f * pulse)), 90, 235, 230), cx - hr, cy - hr, hr * 2f, hr * 2f);
            }
            g.DrawEllipse(res.Pen((int)(90 + 80 * pulse), 130, 240, 235, 1.2f), cx - r * 0.56f, cy + r * 0.62f, r * 1.12f, r * 0.34f);      // 포털 고리(캡슐 아래에 누운 타원)

            GfxState st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(90f);
            using (GraphicsPath body = P.RoundPath(-r * 0.82f, -r * 0.37f, r * 1.64f, r * 0.74f, r * 0.37f))
            {
                g.SetClip(body, CombineMode.Intersect);
                // 오른쪽 금속
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(0f, -r * 0.4f, r * 0.9f, r * 0.8f + 1f), Color.FromArgb(255, 84, 98, 140), Color.FromArgb(255, 18, 24, 52), LinearGradientMode.Vertical))
                    g.FillRectangle(br, 0f, -r * 0.4f, r * 0.9f, r * 0.8f);
                for (int i = 0; i < 3; ++i)                                                              // 금빛 룬 점
                    g.FillEllipse(res.Brush(230, 255, 214, 110), r * (0.26f + i * 0.17f) - r * 0.035f, -r * 0.035f, r * 0.07f, r * 0.07f);
                // 왼쪽 유리 + 소용돌이 빛
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(-r * 0.9f, -r * 0.4f, r * 0.9f, r * 0.8f + 1f), Color.FromArgb(255, 170, 246, 255), Color.FromArgb(255, 30, 130, 206), LinearGradientMode.Vertical))
                    g.FillRectangle(br, -r * 0.9f, -r * 0.4f, r * 0.9f, r * 0.8f);
                float gr = r * (0.2f + 0.05f * pulse);
                g.FillEllipse(res.Brush(150, 255, 255, 255), -r * 0.42f - gr, -gr, gr * 2f, gr * 2f);
                g.FillEllipse(res.Brush(120, 120, 255, 240), -r * 0.42f - gr * 0.6f, -gr * 0.6f, gr * 1.2f, gr * 1.2f);
                g.DrawArc(res.Pen(210, 255, 255, 255, 1.4f), -r * 0.42f - r * 0.24f, -r * 0.24f, r * 0.48f, r * 0.48f, 20f + (now / 6 % 360), 230f);
                g.DrawArc(res.Pen(150, 200, 255, 250, 1.1f), -r * 0.42f - r * 0.15f, -r * 0.15f, r * 0.3f, r * 0.3f, 200f + (now / 4 % 360), 200f);
                // 금띠
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(-r * 0.07f, -r * 0.4f, r * 0.16f, r * 0.8f + 1f), Color.FromArgb(255, 255, 238, 150), Color.FromArgb(255, 176, 120, 36), LinearGradientMode.Horizontal))
                    g.FillRectangle(br, -r * 0.07f, -r * 0.4f, r * 0.16f, r * 0.8f);
                // 윗면 하이라이트
                g.FillRectangle(res.Brush(96, 255, 255, 255), -r * 0.7f, r * 0.18f, r * 1.4f, r * 0.11f);
                g.FillRectangle(res.Brush(60, 0, 0, 20), -r * 0.82f, -r * 0.4f, r * 1.64f, r * 0.2f);
            }
            g.Restore(st);
            st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(90f);
            using (GraphicsPath body = P.RoundPath(-r * 0.82f, -r * 0.37f, r * 1.64f, r * 0.74f, r * 0.37f))
                g.DrawPath(res.Pen(240, 14, 22, 44, 1.5f), body);
            g.Restore(st);

            for (int i = 0; i < 3; ++i)                                                                  // 반짝이는 별
            {
                float ph = (float)(((now / 700.0) + i * 0.37) % 1.0), tw = (float)Math.Sin(ph * Math.PI);
                float[] ox = { -0.62f, 0.6f, 0.46f }, oy = { -0.78f, -0.4f, 0.5f }, sz = { 0.17f, 0.13f, 0.11f };
                Star(g, res, cx + r * ox[i], cy + r * oy[i], r * sz[i] * (0.5f + 0.5f * tw), (int)(60 + 190 * tw));
            }
        }
    }
}
