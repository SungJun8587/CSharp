//***************************************************************************
// ItemArt.cs : 아이템 그림 중 바닥 드랍/줍기 연출/획득 알림에서 쓰는 귀환 주문서와 검. (cx, cy) 가운데, r 반지름.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class ItemArt
    {
        private static void Poly(IGfx g, Resources res, PointF[] p, Color c0, Color c1, Color edge, float edgeW)
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (PointF q in p) { minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X); minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y); }
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(minX, minY, Math.Max(1f, maxX - minX), Math.Max(1f, maxY - minY) + 1f), c0, c1, 45f)) g.FillPolygon(br, p);
            g.DrawPolygon(res.Pen(edge, edgeW), p);
        }

        /// <summary>귀환 주문서: 양끝이 말린 양피지, 붉은 끈과 밀랍 도장, 청록으로 빛나는 마법진(천천히 숨 쉰다).</summary>
        public static void Scroll(IGfx g, Resources res, float cx, float cy, float r, long now)
        {
            g.FillEllipse(res.Brush(70, 0, 0, 0), cx - r * 0.62f, cy + r * 0.84f, r * 1.24f, r * 0.2f);
            RectangleF sh = new RectangleF(cx - r * 0.52f, cy - r * 0.78f, r * 1.04f, r * 1.56f);
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(sh.X, sh.Y, sh.Width, sh.Height + 1f), Color.FromArgb(255, 255, 247, 218), Color.FromArgb(255, 208, 178, 120), 90f)) g.FillRectangle(br, sh.X, sh.Y, sh.Width, sh.Height);
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(sh.X - 1f, sh.Y, sh.Width * 0.22f + 1f, sh.Height), Color.FromArgb(90, 120, 80, 30), Color.FromArgb(0, 120, 80, 30), 0f)) g.FillRectangle(br, sh.X, sh.Y, sh.Width * 0.22f, sh.Height);
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(sh.Right - sh.Width * 0.22f, sh.Y, sh.Width * 0.22f + 1f, sh.Height), Color.FromArgb(0, 120, 80, 30), Color.FromArgb(90, 120, 80, 30), 0f)) g.FillRectangle(br, sh.Right - sh.Width * 0.22f, sh.Y, sh.Width * 0.22f, sh.Height);
            g.DrawRectangle(res.Pen(230, 84, 56, 26, 1.2f), sh.X, sh.Y, sh.Width, sh.Height);
            for (int k = 0; k < 2; ++k)                                                                  // 말린 위/아래 막대: 원통 느낌의 세로 그라데이션 + 금색 마개
            {
                float ry = k == 0 ? sh.Y - r * 0.15f : sh.Bottom - r * 0.1f;
                RectangleF rod = new RectangleF(sh.X - r * 0.16f, ry, sh.Width + r * 0.32f, r * 0.26f);
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(rod.X, rod.Y, rod.Width, rod.Height + 1f), Color.FromArgb(255, 196, 128, 76), Color.FromArgb(255, 110, 66, 34), 90f)) g.FillRectangle(br, rod.X, rod.Y, rod.Width, rod.Height);
                g.FillRectangle(res.Brush(110, 255, 230, 190), rod.X + 2f, rod.Y + 1f, rod.Width - 4f, rod.Height * 0.28f);
                g.DrawRectangle(res.Pen(235, 40, 22, 8, 1f), rod.X, rod.Y, rod.Width, rod.Height);
                g.FillEllipse(res.Brush(255, 240, 200, 90), rod.X - r * 0.07f, rod.Y + rod.Height * 0.1f, r * 0.16f, rod.Height * 0.8f);
                g.FillEllipse(res.Brush(255, 240, 200, 90), rod.Right - r * 0.09f, rod.Y + rod.Height * 0.1f, r * 0.16f, rod.Height * 0.8f);
            }
            // 마법진
            float mr = r * 0.3f, pulse = 0.5f + 0.5f * (float)Math.Sin(now / 420.0);
            for (int k = 0; k < 4; ++k)
            {
                float hr = mr * (1.7f - 0.3f * k);
                g.FillEllipse(res.Brush((int)((16 + 12 * k) * (0.7f + 0.5f * pulse)), 90, 235, 205), cx - hr, cy - hr, hr * 2f, hr * 2f);
            }
            g.DrawEllipse(res.Pen(235, 16, 120, 112, 1.3f), cx - mr, cy - mr, mr * 2f, mr * 2f);
            g.DrawEllipse(res.Pen(190, 16, 120, 112, 1f), cx - mr * 0.66f, cy - mr * 0.66f, mr * 1.32f, mr * 1.32f);
            for (int t = 0; t < 2; ++t)                                                                  // 육망성
            {
                PointF[] tri = new PointF[3];
                for (int i = 0; i < 3; ++i) { double a = -Math.PI / 2 + t * Math.PI / 3 + i * 2 * Math.PI / 3; tri[i] = new PointF(cx + (float)Math.Cos(a) * mr * 0.66f, cy + (float)Math.Sin(a) * mr * 0.66f); }
                g.DrawPolygon(res.Pen(220, 20, 150, 140, 1f), tri);
            }
            g.FillEllipse(res.Brush(255, 220, 255, 246), cx - 1.6f, cy - 1.6f, 3.2f, 3.2f);
            // 끈과 밀랍 도장
            g.DrawLine(res.Pen(255, 176, 40, 52, Math.Max(2f, r * 0.12f)), sh.X - r * 0.04f, cy + r * 0.52f, sh.Right + r * 0.04f, cy + r * 0.52f);
            float sr = r * 0.17f, sx = cx, sy = cy + r * 0.52f;
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(sx - sr, sy - sr, sr * 2f, sr * 2f), Color.FromArgb(255, 255, 128, 104), Color.FromArgb(255, 150, 22, 28), 45f)) g.FillEllipse(br, sx - sr, sy - sr, sr * 2f, sr * 2f);
            g.DrawEllipse(res.Pen(240, 90, 12, 16, 1f), sx - sr, sy - sr, sr * 2f, sr * 2f);
            g.FillEllipse(res.Brush(170, 255, 255, 255), sx - sr * 0.6f, sy - sr * 0.7f, sr * 0.55f, sr * 0.4f);
        }

        /// <summary>검: 중앙에 홈이 있는 강철 날, 보석 박은 금빛 가드, 가죽 감은 손잡이와 마개. 날 위로 빛이 한 번씩 훑고 지나간다.</summary>
        public static void Sword(IGfx g, Resources res, float cx, float cy, float r, long now)
        {
            g.FillEllipse(res.Brush(60, 0, 0, 0), cx - r * 0.7f, cy + r * 0.92f, r * 1.4f, r * 0.2f);
            // 대각선(왼쪽 아래 → 오른쪽 위)으로 눕힌 좌표계: u 는 칼끝 방향, v 는 수직
            float ux = 0.62f, uy = -0.78f, vx = 0.78f, vy = 0.62f;
            Func<float, float, PointF> P = delegate (float u, float v) { return new PointF(cx + r * (ux * u + vx * v), cy + r * (uy * u + vy * v)); };
            PointF[] blade = { P(-0.12f, -0.17f), P(1.0f, -0.17f), P(1.2f, 0f), P(1.0f, 0.17f), P(-0.12f, 0.17f) };
            Poly(g, res, blade, Color.FromArgb(255, 244, 248, 255), Color.FromArgb(255, 118, 130, 156), Color.FromArgb(240, 24, 30, 46), 1.3f);
            PointF[] shade = { P(-0.12f, 0f), P(1.1f, 0f), P(1.0f, 0.17f), P(-0.12f, 0.17f) };              // 아랫면은 어둡게(능선)
            g.FillPolygon(res.Brush(70, 20, 30, 70), shade);
            PointF h0 = P(-0.05f, -0.05f), h1 = P(1.05f, -0.05f);
            g.DrawLine(res.Pen(210, 255, 255, 255, 1.2f), h0.X, h0.Y, h1.X, h1.Y);                           // 홈의 하이라이트
            float ph = (now % 2600) / 2600f;                                                                  // 빛이 훑고 지나감
            if (ph < 0.5f) { float u = -0.1f + 1.2f * (ph / 0.5f); PointF a = P(u, -0.17f), b = P(u + 0.08f, 0.17f); g.DrawLine(res.Pen((int)(200 * Math.Sin(ph / 0.5f * Math.PI)), 255, 255, 255, 2.2f), a.X, a.Y, b.X, b.Y); }
            PointF[] guard = { P(-0.12f, -0.46f), P(-0.02f, -0.5f), P(0.04f, -0.46f), P(0.04f, 0.46f), P(-0.02f, 0.5f), P(-0.12f, 0.46f), P(-0.17f, 0.3f), P(-0.17f, -0.3f) };
            Poly(g, res, guard, Color.FromArgb(255, 255, 238, 130), Color.FromArgb(255, 184, 124, 28), Color.FromArgb(255, 96, 58, 8), 1.2f);
            PointF gm = P(-0.06f, 0f); float gr = r * 0.075f;                                                 // 가드 한가운데 보석
            g.FillEllipse(res.Brush(255, 220, 50, 70), gm.X - gr, gm.Y - gr, gr * 2f, gr * 2f);
            g.FillEllipse(res.Brush(190, 255, 220, 220), gm.X - gr * 0.5f, gm.Y - gr * 0.7f, gr * 0.7f, gr * 0.6f);
            g.DrawEllipse(res.Pen(235, 96, 10, 24, 1f), gm.X - gr, gm.Y - gr, gr * 2f, gr * 2f);
            PointF[] grip = { P(-0.17f, -0.075f), P(-0.62f, -0.075f), P(-0.62f, 0.075f), P(-0.17f, 0.075f) };   // 손잡이(감은 가죽) + 마개
            Poly(g, res, grip, Color.FromArgb(255, 150, 92, 52), Color.FromArgb(255, 76, 44, 22), Color.FromArgb(255, 40, 22, 10), 1.1f);
            for (int k = 1; k < 5; ++k) { PointF a = P(-0.17f - 0.09f * k, -0.075f), b = P(-0.17f - 0.09f * k + 0.04f, 0.075f); g.DrawLine(res.Pen(170, 36, 20, 8, 1f), a.X, a.Y, b.X, b.Y); }
            PointF pm = P(-0.7f, 0f); float pr = r * 0.11f;
            g.FillEllipse(res.Brush(255, 236, 190, 70), pm.X - pr, pm.Y - pr, pr * 2f, pr * 2f);
            g.DrawEllipse(res.Pen(235, 96, 58, 8, 1f), pm.X - pr, pm.Y - pr, pr * 2f, pr * 2f);
            g.FillEllipse(res.Brush(170, 255, 255, 235), pm.X - pr * 0.6f, pm.Y - pr * 0.7f, pr * 0.7f, pr * 0.55f);
        }
    }
}
