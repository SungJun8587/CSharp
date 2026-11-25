//***************************************************************************
// ExpPotionArt.cs : 경험치 물약 그림. 영웅 경험치 물약(1101)은 황금빛 액체와 별, 판다 경험치 물약(1102)은 비취빛 액체와 발바닥.
// 체력/마나 물약(BarArt.Bottle)의 길쭉한 병과 달리 둥근 플라스크로 그려 한눈에 구분된다.
// 바닥 아이템, 줍기 연출, 획득 알림(ItemGlyph)과 가방/상점 칸(GdiUiCanvas)이 같은 그림을 쓴다. (cx, cy) 가운데, r 은 기준 크기.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class ExpPotionArt
    {
        public const uint HeroId = 1101, PetId = 1102;
        public static bool Is(uint id) { return id == HeroId || id == PetId; }

        /// <summary>병 몸통+목 윤곽. 둥근 몸통(중심 (cx,by), 반지름 br)에 좁은 목이 이어지고 입구가 살짝 벌어진다.</summary>
        private static GraphicsPath Flask(float cx, float by, float br, float nw, float nTop, float lip)
        {
            List<PointF> pts = new List<PointF>();
            float s = (float)Math.Sqrt(Math.Max(0.0001f, br * br - nw * nw));
            float t0 = (float)Math.Atan2(-s, -nw), t1 = (float)Math.Atan2(-s, nw);
            pts.Add(new PointF(cx - nw - lip, nTop));
            pts.Add(new PointF(cx - nw - lip, nTop + lip * 0.8f));
            pts.Add(new PointF(cx - nw, nTop + lip * 1.7f));
            const int N = 44;
            for (int i = 0; i <= N; ++i)
            {
                float t = t0 + (t1 - t0 - 2f * (float)Math.PI) * i / N;
                pts.Add(new PointF(cx + br * (float)Math.Cos(t), by + br * (float)Math.Sin(t)));
            }
            pts.Add(new PointF(cx + nw, nTop + lip * 1.7f));
            pts.Add(new PointF(cx + nw + lip, nTop + lip * 0.8f));
            pts.Add(new PointF(cx + nw + lip, nTop));
            GraphicsPath p = new GraphicsPath();
            p.AddPolygon(pts.ToArray());
            return p;
        }

        private static void Sparkle(IGfx g, Resources res, float x, float y, float u, int alpha, Color c)
        {
            if (alpha <= 0) return;
            g.DrawLine(res.Pen(alpha, c.R, c.G, c.B, 1.5f), x - u, y, x + u, y);
            g.DrawLine(res.Pen(alpha, c.R, c.G, c.B, 1.5f), x, y - u, x, y + u);
            g.DrawLine(res.Pen(alpha * 2 / 3, 255, 255, 255, 1f), x - u * 0.55f, y - u * 0.55f, x + u * 0.55f, y + u * 0.55f);
            g.DrawLine(res.Pen(alpha * 2 / 3, 255, 255, 255, 1f), x - u * 0.55f, y + u * 0.55f, x + u * 0.55f, y - u * 0.55f);
        }

        private static PointF[] Star(float cx, float cy, float ro, float ri)
        {
            PointF[] s = new PointF[10];
            for (int i = 0; i < 10; ++i)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rr = (i % 2 == 0) ? ro : ri;
                s[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
            }
            return s;
        }

        /// <summary>판다 발바닥: 큰 바닥 패드 하나와 발가락 패드 넷.</summary>
        private static void Paw(IGfx g, Resources res, float cx, float cy, float u, int alpha)
        {
            g.FillEllipse(res.Brush(alpha, 20, 40, 34), cx - u * 1.05f, cy - u * 0.15f, u * 2.1f, u * 1.6f);
            float[] tx = { -1.45f, -0.5f, 0.5f, 1.45f }, ty = { -0.55f, -1.35f, -1.35f, -0.55f }, tw = { 0.62f, 0.7f, 0.7f, 0.62f }, th = { 0.8f, 0.9f, 0.9f, 0.8f };
            for (int i = 0; i < 4; ++i)
                g.FillEllipse(res.Brush(alpha, 20, 40, 34), cx + tx[i] * u - tw[i] * u * 0.5f, cy + ty[i] * u - th[i] * u * 0.5f, tw[i] * u, th[i] * u);
        }

        public static void Draw(IGfx g, Resources res, uint id, float cx, float cy, float r, long now)
        {
            bool hero = id == HeroId;
            Color liquid = hero ? Color.FromArgb(255, 250, 178, 30) : Color.FromArgb(255, 36, 196, 132);
            Color spark = hero ? Color.FromArgb(255, 255, 238, 150) : Color.FromArgb(255, 170, 255, 216);
            float br = r * 0.68f, by = cy + r * 0.28f, nw = r * 0.2f, nTop = cy - r * 0.62f, lip = r * 0.07f;

            g.FillEllipse(res.Brush(80, 0, 0, 0), cx - r * 0.66f, cy + r * 0.92f, r * 1.32f, r * 0.2f);           // 바닥 그림자
            using (GraphicsPath gp = P.EllipsePath(cx, by, r * 0.98f, r * 0.8f))                                  // 병 뒤의 은은한 발광(숨 쉰다)
            using (PathGradientBrush pb = new PathGradientBrush(gp))
            {
                float pulse = 0.5f + 0.5f * (float)Math.Sin(now / 520.0);
                pb.CenterColor = Color.FromArgb((int)(60 + 40 * pulse), liquid.R, liquid.G, liquid.B);
                pb.SurroundColors = new Color[] { Color.FromArgb(0, liquid.R, liquid.G, liquid.B) };
                g.FillPath(pb, gp);
            }

            using (GraphicsPath fp = Flask(cx, by, br, nw, nTop, lip))
            {
                using (LinearGradientBrush gb = GfxBrush.Linear(new RectangleF(cx - br, nTop, br * 2f, by + br - nTop + 1f), Color.FromArgb(235, 150, 168, 198), Color.FromArgb(235, 34, 42, 62), LinearGradientMode.Vertical))
                    g.FillPath(gb, fp);
                GfxState st = g.Save();
                g.SetClip(fp, CombineMode.Intersect);

                // 액체: 출렁이는 수면 아래를 위가 밝고 아래가 짙은 그라디언트로
                float ly = by - br * 0.28f, amp = r * 0.035f;
                double ph = now / 700.0;
                PointF[] top = new PointF[9];
                for (int i = 0; i < 9; ++i) top[i] = new PointF(cx - br - 1f + (br * 2f + 2f) * i / 8f, ly + (float)Math.Sin(i * 1.15 + ph) * amp);
                using (GraphicsPath lp = new GraphicsPath())
                {
                    lp.AddCurve(top, 0.5f);
                    lp.AddLine(cx + br + 1f, ly, cx + br + 1f, by + br + 1f);
                    lp.AddLine(cx - br - 1f, by + br + 1f, cx - br - 1f, ly);
                    lp.CloseFigure();
                    using (LinearGradientBrush lb = GfxBrush.Linear(new RectangleF(cx - br, ly - amp, br * 2f, by + br - ly + amp + 1f), Col.Light(liquid, 0.5f), Col.Dark(liquid, 0.55f), LinearGradientMode.Vertical))
                        g.FillPath(lb, lp);
                }
                g.DrawCurve(res.Pen(230, 255, 255, 255, 1.4f), top, 0.5f);                                         // 수면 반짝임

                // 액체 속 소용돌이 두 줄
                float sw = (float)Math.Sin(now / 900.0) * r * 0.05f;
                g.DrawBezier(res.Pen(120, 255, 255, 255, 1.3f), cx - br * 0.7f, ly + br * 0.5f, cx - br * 0.3f + sw, ly + br * 0.1f, cx + br * 0.2f - sw, ly + br * 0.75f, cx + br * 0.62f, ly + br * 0.34f);
                g.DrawBezier(res.Pen(80, 255, 255, 255, 1.1f), cx - br * 0.5f, ly + br * 0.95f, cx - br * 0.1f - sw, ly + br * 0.62f, cx + br * 0.3f + sw, ly + br * 1.1f, cx + br * 0.7f, ly + br * 0.78f);

                // 둥근 몸통의 가장자리 음영(구체감)과 바닥의 밝은 반사
                using (GraphicsPath ep = P.EllipsePath(cx, by, br * 0.98f, br * 0.98f))
                using (PathGradientBrush eb = new PathGradientBrush(ep))
                {
                    eb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                    eb.SurroundColors = new Color[] { Color.FromArgb(125, 6, 8, 18) };
                    g.FillPath(eb, ep);
                }
                g.FillEllipse(res.Brush(80, 255, 255, 255), cx - br * 0.45f, by + br * 0.62f, br * 0.9f, br * 0.2f);

                // 표식: 영웅은 별, 판다는 발바닥(액체 안에서 위아래로 살짝 떠다닌다)
                float ey = by + br * 0.2f + (float)Math.Sin(now / 640.0) * r * 0.025f;
                if (hero)
                {
                    PointF[] star = Star(cx, ey, r * 0.3f, r * 0.13f);
                    g.FillPolygon(res.Brush(255, 255, 248, 200), star);
                    g.DrawPolygon(res.Pen(230, 160, 96, 8, 1.2f), star);
                    g.FillEllipse(res.Brush(160, 255, 255, 255), cx - r * 0.1f, ey - r * 0.2f, r * 0.12f, r * 0.1f);
                }
                else Paw(g, res, cx, ey, r * 0.15f, 225);

                // 병 안 공기층에서 올라가는 기포와 반짝이
                for (int k = 0; k < 3; ++k)
                {
                    float p = (float)(((now / 1700.0) + k / 3.0) % 1.0);
                    float bx = cx + (k - 1) * br * 0.42f + (float)Math.Sin(p * 6.0 + k) * r * 0.05f, bY = by + br * 0.55f - p * br * 1.2f, bu = r * (0.05f + 0.02f * k);
                    g.DrawEllipse(res.Pen((int)(190 * (1f - p * 0.6f)), 255, 255, 255, 1f), bx - bu, bY - bu, bu * 2f, bu * 2f);
                }
                g.Restore(st);

                // 유리 광택: 왼쪽의 길게 휜 줄 + 오른쪽 작은 점 + 목의 안쪽 선
                using (GraphicsPath gl = new GraphicsPath())
                {
                    gl.AddBezier(cx - br * 0.78f, by + br * 0.2f, cx - br * 0.86f, by - br * 0.35f, cx - br * 0.6f, by - br * 0.7f, cx - nw * 1.7f, by - br * 0.92f);
                    using (Pen gpn = new Pen(Color.FromArgb(160, 255, 255, 255), Math.Max(1.5f, r * 0.09f))) { gpn.StartCap = LineCap.Round; gpn.EndCap = LineCap.Round; g.DrawPath(gpn, gl); }
                }
                g.FillEllipse(res.Brush(180, 255, 255, 255), cx + br * 0.62f, by - br * 0.05f, r * 0.08f, r * 0.08f);
                g.DrawLine(res.Pen(110, 255, 255, 255, 1f), cx - nw + 1.5f, nTop + lip * 2f, cx - nw + 1.5f, by - br * 0.85f);
                g.DrawPath(res.Pen(245, 10, 10, 18, 1.6f), fp);
            }

            // 목 장식: 영웅은 붉은 리본 매듭, 판다는 대나무 잎
            float ny = nTop + r * 0.22f;
            if (hero)
            {
                g.FillRectangle(res.Brush(255, 206, 44, 52), cx - nw - lip * 0.7f, ny, nw * 2f + lip * 1.4f, r * 0.1f);
                g.DrawRectangle(res.Pen(240, 90, 10, 18, 1f), cx - nw - lip * 0.7f, ny, nw * 2f + lip * 1.4f, r * 0.1f);
                PointF[] l = { new PointF(cx, ny + r * 0.05f), new PointF(cx - r * 0.27f, ny - r * 0.04f), new PointF(cx - r * 0.24f, ny + r * 0.2f) };
                PointF[] rr = { new PointF(cx, ny + r * 0.05f), new PointF(cx + r * 0.27f, ny - r * 0.04f), new PointF(cx + r * 0.24f, ny + r * 0.2f) };
                g.FillPolygon(res.Brush(255, 226, 64, 72), l); g.FillPolygon(res.Brush(255, 226, 64, 72), rr);
                g.DrawPolygon(res.Pen(235, 90, 10, 18, 1f), l); g.DrawPolygon(res.Pen(235, 90, 10, 18, 1f), rr);
                g.FillEllipse(res.Brush(255, 244, 96, 104), cx - r * 0.06f, ny - r * 0.01f, r * 0.12f, r * 0.12f);
            }
            else
            {
                g.FillRectangle(res.Brush(255, 120, 150, 70), cx - nw - lip * 0.7f, ny, nw * 2f + lip * 1.4f, r * 0.1f);
                g.DrawRectangle(res.Pen(240, 40, 62, 22, 1f), cx - nw - lip * 0.7f, ny, nw * 2f + lip * 1.4f, r * 0.1f);
                for (int k = 0; k < 2; ++k)
                {
                    float sgn = k == 0 ? -1f : 1f;
                    GraphicsPath leaf = new GraphicsPath();
                    leaf.AddBezier(cx + sgn * nw * 0.6f, ny + r * 0.06f, cx + sgn * r * 0.2f, ny - r * 0.12f, cx + sgn * r * 0.4f, ny - r * 0.02f, cx + sgn * r * 0.46f, ny + r * 0.2f);
                    leaf.AddBezier(cx + sgn * r * 0.46f, ny + r * 0.2f, cx + sgn * r * 0.26f, ny + r * 0.22f, cx + sgn * r * 0.1f, ny + r * 0.16f, cx + sgn * nw * 0.6f, ny + r * 0.06f);
                    using (leaf)
                    {
                        g.FillPath(res.Brush(255, 70, 176, 96), leaf);
                        g.DrawPath(res.Pen(235, 20, 80, 40, 1f), leaf);
                        g.DrawLine(res.Pen(170, 190, 255, 200, 1f), cx + sgn * nw * 0.7f, ny + r * 0.08f, cx + sgn * r * 0.4f, ny + r * 0.12f);
                    }
                }
            }

            // 마개: 영웅은 금속 금색, 판다는 대나무 마디
            RectangleF cap = new RectangleF(cx - nw - lip * 0.5f, nTop - r * 0.2f, nw * 2f + lip, r * 0.26f);
            Color c1 = hero ? Color.FromArgb(255, 255, 232, 130) : Color.FromArgb(255, 196, 214, 120);
            Color c2 = hero ? Color.FromArgb(255, 168, 108, 24) : Color.FromArgb(255, 92, 120, 44);
            using (GraphicsPath cp = P.RoundPath(cap.X, cap.Y, cap.Width, cap.Height, 3f))
            {
                using (LinearGradientBrush cb = GfxBrush.Linear(new RectangleF(cap.X, cap.Y, cap.Width, cap.Height + 1f), c1, c2, LinearGradientMode.Vertical)) g.FillPath(cb, cp);
                GfxState sc = g.Save();
                g.SetClip(cp, CombineMode.Intersect);
                if (hero) for (int i = 1; i < 4; ++i) g.DrawLine(res.Pen(70, 90, 50, 8, 1f), cap.X + cap.Width * i / 4f, cap.Y, cap.X + cap.Width * i / 4f, cap.Bottom);
                else g.DrawLine(res.Pen(150, 40, 66, 20, 1.3f), cap.X, cap.Y + cap.Height * 0.52f, cap.Right, cap.Y + cap.Height * 0.52f);
                g.FillRectangle(res.Brush(110, 255, 255, 255), cap.X + 1f, cap.Y + 1f, cap.Width - 2f, Math.Max(1f, cap.Height * 0.22f));
                g.Restore(sc);
                g.DrawPath(res.Pen(245, 12, 10, 18, 1.3f), cp);
            }

            // 병 위로 피어오르는 반짝이
            for (int k = 0; k < 3; ++k)
            {
                float p = (float)(((now / 1900.0) + k / 3.0) % 1.0);
                float sx = cx + (k - 1) * r * 0.5f + (float)Math.Sin(p * 5.0 + k * 2) * r * 0.08f, sy = cy - r * 0.55f - p * r * 0.5f;
                Sparkle(g, res, sx, sy, r * (0.1f + 0.04f * (k % 2)), (int)(230 * Math.Sin(p * Math.PI)), spark);
            }
        }
    }
}
